using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Options;
using ScriptBeam.Internal;
using ScriptBeam.Tests.Fixtures;
using StackExchange.Redis;
using Testcontainers.Redis;
using Xunit.Abstractions;
using Order = ScriptBeam.Tests.Fixtures.Order;

namespace ScriptBeam.Tests.Redis;

// The cache against a real Redis server, through RedisCache, the IDistributedCache that applications use with Redis.
// "Another application" is a second engine with its own RedisCache, so its own connection to the server: it shares
// nothing in memory with the first. Every test uses its own instance name, so tests never see each other's entries.
[Collection(MemoryCollection.Name)]
[Trait("Category", "Redis")]
public sealed class RedisCacheTests(RedisCacheTests.Server redis, ITestOutputHelper output)
    : IClassFixture<RedisCacheTests.Server>, IDisposable
{
    private const string Key = "discount:v1";
    private const string Doubled = "Order.Total * 2";
    private const string NotCSharp = "this is not C#";
    private const string ThrowsOnLine2 = "var a = 1;\nthrow new InvalidOperationException(\"boom\");";

    // Bounds a call or a wait that is expected to finish, so a regression fails the test instead of hanging the run.
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);

    // How long Redis and the client get for what they do in their own time: expire a key, resume after a pause.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    // How long the loaded scripts may take to go once a test ends. Only a failing test waits that long.
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(30);

    private readonly List<RedisCache> caches = [];

    private readonly string instanceName = $"scriptbeam-tests:{Guid.NewGuid():N}:";

    [Fact]
    public async Task A_compiled_script_is_stored_in_Redis_and_run_from_there_by_another_application()
    {
        var first = App();
        var second = App();

        Assert.Equal(20m, await RunAsync(first, Doubled, Key));

        Assert.True(await redis.Database.KeyExistsAsync(instanceName + Key));
        var watch = Stopwatch.StartNew();
        Assert.Equal(20m, await RunAsync(second, NotCSharp, Key));
        output.WriteLine($"A first call of the second application, which connects and runs the stored code: {watch.Elapsed.TotalMilliseconds:F1} ms.");
        Assert.Empty(first.CacheErrors);
        Assert.Empty(second.CacheErrors);
        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
    }

    [Fact]
    public async Task The_configured_expiry_reaches_Redis()
    {
        var expiry = TimeSpan.FromSeconds(10);
        var app = App(options => options.CacheEntryOptions = new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = expiry });
        Assert.Equal(20m, await RunAsync(app, Doubled, Key));

        var timeToLive = await redis.Database.KeyTimeToLiveAsync(instanceName + Key);
        Assert.NotNull(timeToLive);
        Assert.InRange(timeToLive.Value, TimeSpan.FromTicks(1), expiry);

        // Until the key expires, the stored code runs whatever the text.
        Assert.Equal(20m, await RunAsync(app, "Order.Total * 3", Key));
        Assert.True(await WaitUntilAsync(async () => !await redis.Database.KeyExistsAsync(instanceName + Key), Patience));

        Assert.Equal(30m, await RunAsync(app, "Order.Total * 3", Key));
        Assert.True(await redis.Database.KeyExistsAsync(instanceName + Key));
        Assert.Empty(app.CacheErrors);
        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
    }

    [Fact]
    public async Task An_unreadable_entry_is_replaced()
    {
        var first = App();
        var second = App();
        await first.Cache.SetAsync(Key, [1, 2, 3]);

        Assert.Equal(20m, await RunAsync(first, Doubled, Key));

        Assert.True(CacheEntrySerializer.TryDeserialize((await first.Cache.GetAsync(Key))!, out _));
        Assert.Equal(20m, await RunAsync(second, NotCSharp, Key));
        Assert.Empty(first.CacheErrors);
        Assert.Empty(second.CacheErrors);
        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
    }

    [Fact]
    public async Task A_stored_entry_of_other_types_is_refused()
    {
        var first = App();
        var second = App();
        Assert.Equal(20m, await RunAsync(first, Doubled, Key));

        Assert.Equal(Key, await MismatchedKeyAsync(second, Key));

        Assert.Empty(second.CacheErrors);
        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
    }

    [Fact]
    public async Task A_server_that_stops_answering_costs_the_cache_timeout_and_the_call_succeeds()
    {
        // The client's own timeout is two minutes, far beyond the guard: only the engine's CacheTimeout can release the call.
        var app = App(options => options.CacheTimeout = TimeSpan.FromSeconds(1), redis.Configuration(asyncTimeout: TimeSpan.FromMinutes(2)));

        // Connects while the server answers, so that the call below sends on an open connection that gets no reply.
        Assert.Equal(20m, await RunAsync(app, Doubled, "warm-up"));
        app.CacheErrors.Clear();

        await redis.PauseAsync();
        try
        {
            var watch = Stopwatch.StartNew();
            var result = await RunAsync(app, Doubled, Key).WaitAsync(Guard);
            output.WriteLine($"A call while the server is paused: {watch.Elapsed.TotalMilliseconds:F0} ms.");

            // Still paused here: the call completed without an answer from Redis, released by CacheTimeout.
            Assert.Equal(20m, result);
            Assert.IsType<TimeoutException>(Assert.Single(app.CacheErrors));
        }
        finally
        {
            await redis.UnpauseAsync();
        }

        // The client may take a moment to resume: repeat the call until it reads and writes without a cache error.
        Assert.True(await WaitUntilAsync(
            async () =>
            {
                app.CacheErrors.Clear();
                return await RunAsync(app, Doubled, Key).WaitAsync(Guard) == 20m && app.CacheErrors.IsEmpty;
            },
            Patience));

        Assert.Equal(20m, await RunAsync(app, NotCSharp, Key));
        Assert.Empty(app.CacheErrors);
        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
    }

    [Fact]
    public async Task A_server_that_cannot_be_reached_does_not_fail_the_call()
    {
        var configuration = new ConfigurationOptions { EndPoints = { { "127.0.0.1", UnusedPort() } }, AbortOnConnectFail = false };
        var app = App(options => options.CacheTimeout = TimeSpan.FromSeconds(1), configuration);

        var watch = Stopwatch.StartNew();
        Assert.Equal(20m, await RunAsync(app, Doubled, Key).WaitAsync(Guard));
        output.WriteLine($"A call while the server cannot be reached: {watch.Elapsed.TotalMilliseconds:F0} ms.");

        Assert.NotEmpty(app.CacheErrors);
        output.WriteLine($"Reported: {string.Join(", ", app.CacheErrors.Select(error => error.GetType().FullName))}.");
        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
    }

    [Fact]
    public async Task Many_calls_at_once_on_two_applications_all_succeed_and_leave_valid_entries()
    {
        const int Calls = 300;
        const int Keys = 5;

        // No cache timeout: with hundreds of compilations queued on the thread pool, timeouts are not what this test is
        // about. The guard around the whole workload keeps a regression from hanging the run.
        var first = App(options => options.CacheTimeout = Timeout.InfiniteTimeSpan);
        var second = App(options => options.CacheTimeout = Timeout.InfiniteTimeSpan);
        var reader = App();

        Assert.Equal(Calls, await RunManyAsync(first, second, Calls, Keys).WaitAsync(TimeSpan.FromMinutes(2)));

        for (var key = 0; key < Keys; key++)
        {
            Assert.Equal(10m + key, await RunAsync(reader, NotCSharp, $"order:{key}"));
        }

        Assert.Empty(first.CacheErrors);
        Assert.Empty(second.CacheErrors);
        Assert.Empty(reader.CacheErrors);
        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
    }

    [Fact]
    public async Task Debug_information_travels_through_Redis()
    {
        var writer = App(options => options.EmitDebugInformation = true);
        var reader = App();
        Assert.Equal("boom", (await CaptureAsync(writer, ThrowsOnLine2, Key)).Message);

        var info = await CaptureAsync(reader, NotCSharp, Key);

        Assert.Equal("boom", info.Message);
        Assert.Contains("script.csx:line 2", info.StackTrace, StringComparison.Ordinal);
        Assert.Empty(writer.CacheErrors);
        Assert.Empty(reader.CacheErrors);
        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
    }

    public void Dispose()
    {
        foreach (var cache in caches)
        {
            cache.Dispose();
        }
    }

    private AppUnderTest App(Action<ScriptEngineOptions>? configure = null, ConfigurationOptions? configuration = null)
    {
        var cache = new RedisCache(Options.Create(new RedisCacheOptions
        {
            ConfigurationOptions = configuration ?? redis.Configuration(),
            InstanceName = instanceName,
        }));
        caches.Add(cache);
        var errors = new ConcurrentQueue<Exception>();
        // A generous timeout by default: a fresh RedisCache connects inside its first call, and a slow connection is not
        // what most tests are about. The tests about the timeout set their own.
        var options = new ScriptEngineOptions { Cache = cache, OnCacheError = errors.Enqueue, CacheTimeout = Guard };
        configure?.Invoke(options);
        return new AppUnderTest(new ScriptEngine(options), cache, errors);
    }

    private static async Task<bool> WaitUntilAsync(Func<Task<bool>> condition, TimeSpan limit)
    {
        var started = Stopwatch.StartNew();
        while (!await condition())
        {
            if (started.Elapsed >= limit)
            {
                return false;
            }

            await Task.Delay(100);
        }

        return true;
    }

    private static int UnusedPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Task<decimal> RunAsync(AppUnderTest app, string code, string key, decimal total = 10m) =>
        app.Engine.RunAsync<OrderContext, decimal>(code, new OrderContext { Order = new Order { Total = total } }, key);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Task<ThrownInfo> CaptureAsync(AppUnderTest app, string code, string key) =>
        Thrown.CaptureAsync(() => app.Engine.RunAsync<OrderContext, int>(code, new OrderContext(), key));

    // Reads with a string result what was stored with a decimal result, and returns the key the exception names.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<string> MismatchedKeyAsync(AppUnderTest app, string key)
    {
        var exception = await Assert.ThrowsAsync<ScriptCacheMismatchException>(() =>
            app.Engine.RunAsync<OrderContext, string>(Doubled, new OrderContext(), key));
        return exception.CacheKey;
    }

    // Runs `Order.Total + key` with a total of i for every i below calls, all at once, alternating between the two
    // applications and spreading the calls over the keys. Returns how many results were right.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> RunManyAsync(AppUnderTest first, AppUnderTest second, int calls, int keys)
    {
        var right = await Task.WhenAll(Enumerable.Range(0, calls).Select(i => Task.Run(async () =>
        {
            var key = i % keys;
            return await RunAsync(i % 2 == 0 ? first : second, $"Order.Total + {key}", $"order:{key}", total: i) == i + key;
        })));
        return right.Count(isRight => isRight);
    }

    // An application that uses the server: an engine, its own RedisCache and the cache errors reported to it.
    private sealed record AppUnderTest(ScriptEngine Engine, RedisCache Cache, ConcurrentQueue<Exception> CacheErrors);

    // One Redis server in a container for all the tests of the class, removed when they end.
    public sealed class Server : IAsyncLifetime
    {
        private const string Image = "redis:8.12.2-alpine";

        private RedisContainer? container;
        private ConnectionMultiplexer? connection;

        // A direct connection, to look at what the engines stored without going through them.
        public IDatabase Database => connection!.GetDatabase();

        public ConfigurationOptions Configuration(TimeSpan? asyncTimeout = null)
        {
            var configuration = ConfigurationOptions.Parse(container!.GetConnectionString());
            if (asyncTimeout is { } timeout)
            {
                configuration.AsyncTimeout = (int)timeout.TotalMilliseconds;
            }

            return configuration;
        }

        // While paused, the server keeps its connections open but answers nothing.
        public Task PauseAsync() => container!.PauseAsync();

        public Task UnpauseAsync() => container!.UnpauseAsync();

        public async Task InitializeAsync()
        {
            try
            {
                container = new RedisBuilder(Image).Build();
                await container.StartAsync();
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    "The Redis tests start a Redis server in a container and need a running Docker engine, which could not be used. " +
                    "Start Docker, or leave these tests out with --filter \"Category!=Redis\".",
                    exception);
            }

            connection = await ConnectionMultiplexer.ConnectAsync(container.GetConnectionString());
        }

        public async Task DisposeAsync()
        {
            connection?.Dispose();
            if (container is not null)
            {
                await container.DisposeAsync();
            }
        }
    }
}
