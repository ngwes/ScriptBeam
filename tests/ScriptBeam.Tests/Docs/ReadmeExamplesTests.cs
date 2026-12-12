using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Extensions.Options;
using ScriptBeam.Internal;
using ScriptBeam.Tests.Cache;
using ScriptBeam.Tests.Fixtures;

namespace ScriptBeam.Tests.Docs;

// Proves the C# blocks of README.md: every script block is read from the README and run, and every example block is
// mirrored here and checked against the result the README states.
[Collection(MemoryCollection.Name)]
public class ReadmeExamplesTests
{
    private const string Readme = "README.md";

    // The start of the names of the README blocks that the tests of the package prove.
    private const string PackageBlocks = "package/";

    private static readonly TimeSpan SignalTimeout = TimeSpan.FromSeconds(30);

    [Fact]
    public void Every_marked_block_has_a_test_and_every_test_a_block()
    {
        var all = DocExamples.BlocksIn(Readme).Where(b => b.Kind != "none").Select(b => b.Name).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());

        // The blocks named package/... need the packed package; the package tests prove them and check that each one
        // has a test there.
        var marked = all.Where(name => !name.StartsWith(PackageBlocks, StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(marked);

        // The blocks on scripts written as C# classes are proved by ReadmeScriptClassTests.
        var tested = DocExamples.TestedIn(typeof(ReadmeExamplesTests)).Concat(DocExamples.TestedIn(typeof(ReadmeScriptClassTests)));
        Assert.Equal(marked.Order(), tested.Order());
    }

    [Theory]
    [DocExample("quick-start")]
    [DocExample("quick-start-script")]
    [InlineData(1200, 120)]
    [InlineData(800, 0)]
    public async Task Quick_start(int total, int expected)
    {
        var engine = new ScriptEngine();
        var script = DocExamples.Script(Readme, "quick-start-script");
        var context = new DiscountContext
        {
            Order = new Order { Id = "o-1", Total = total },
            Customer = new Customer { Id = "c-42", Country = "IT" },
        };

        decimal discount = await engine.RunAsync<DiscountContext, decimal>(script, context);

        Assert.Equal(expected, discount);
    }

    [Theory]
    [DocExample("script-statements")]
    [InlineData(1200, "IT", false, "120")]
    [InlineData(1000, "FR", false, "80")]
    [InlineData(1000, "DE", false, "50")]
    [InlineData(50, "IT", false, "0")]
    [InlineData(1200, "IT", true, "0")]
    public async Task Script_statements(int total, string country, bool blocked, string expected)
    {
        var context = new DiscountContext
        {
            Order = new Order { Id = "o-1", Total = total },
            Customer = new Customer { Id = "c-42", Country = country },
            IsBlockedAsync = async _ =>
            {
                await Task.Yield();
                return blocked;
            },
        };

        var discount = await new ScriptEngine().RunAsync<DiscountContext, decimal>(DocExamples.Script(Readme, "script-statements"), context);

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), discount);
    }

    [Theory]
    [DocExample("script-final-expression")]
    [InlineData("IT", 120)]
    [InlineData("DE", 60)]
    public async Task Script_final_expression(string country, int expected)
    {
        var context = new DiscountContext
        {
            Order = new Order { Id = "o-1", Total = 1200m },
            Customer = new Customer { Id = "c-42", Country = country },
        };

        var result = await new ScriptEngine().RunAsync<DiscountContext, decimal>(DocExamples.Script(Readme, "script-final-expression"), context);

        Assert.Equal(expected, result);
    }

    [Theory]
    [DocExample("context-delegates")]
    [DocExample("context-delegates-script")]
    [InlineData("c-42", 120)]
    [InlineData("c-13", 0)]
    public async Task Context_delegates(string customerId, int expected)
    {
        var engine = new ScriptEngine();
        var script = DocExamples.Script(Readme, "context-delegates-script");
        var rates = new Dictionary<string, decimal> { ["IT"] = 0.10m, ["FR"] = 0.08m };
        var blocked = new HashSet<string> { "c-13" };
        var log = new List<string>();

        var context = new DiscountContext
        {
            Order = new Order { Id = "o-1", Total = 1200m },
            Customer = new Customer { Id = customerId, Country = "IT" },
            RateFor = country => rates.GetValueOrDefault(country),
            IsBlockedAsync = async id =>
            {
                await Task.Yield();
                return blocked.Contains(id);
            },
            Log = log.Add,
        };

        decimal discount = await engine.RunAsync<DiscountContext, decimal>(script, context);

        Assert.Equal(expected, discount);
        Assert.Equal(["Discount for order o-1"], log);
    }

    [Theory]
    [DocExample("result-types")]
    [InlineData(1200, "120", "large order")]
    [InlineData(800, "0", "none")]
    public async Task Result_types(int total, string amount, string reason)
    {
        var engine = new ScriptEngine(new ScriptEngineOptions
        {
            // The README imports the namespace of DiscountDecision; here the type is nested in this class, which is
            // imported in the same way.
            Imports = { typeof(ReadmeExamplesTests).FullName! },
        });

        DiscountDecision decision = await engine.RunAsync<DiscountContext, DiscountDecision>(
            """
            if (Order.Total > 1000m)
                return new DiscountDecision(Order.Total * 0.10m, "large order");
            return new DiscountDecision(0m, "none");
            """,
            new DiscountContext { Order = new Order { Total = total } });

        Assert.Equal(new DiscountDecision(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), reason), decision);
    }

    [Fact]
    [DocExample("caching")]
    public async Task Caching()
    {
        var cache = new RecordingCache();
        var script = DocExamples.Script(Readme, "quick-start-script");
        var context = ItalianOrder();

        var engine = new ScriptEngine(new ScriptEngineOptions
        {
            Cache = cache,
        });

        decimal first = await engine.RunAsync<DiscountContext, decimal>(script, context, cacheKey: "discount:v1");
        decimal second = await engine.RunAsync<DiscountContext, decimal>(script, context, cacheKey: "discount:v1");

        Assert.Equal(120m, first);
        Assert.Equal(120m, second);
        Assert.Equal(2, cache.Gets);
        Assert.Equal(1, cache.Sets);
    }

    [Fact]
    [DocExample("cache-version-in-key")]
    public async Task Cache_version_in_key()
    {
        var cache = new RecordingCache();
        var engine = new ScriptEngine(new ScriptEngineOptions { Cache = cache });
        var context = ItalianOrder();

        Assert.Equal(120m, await engine.RunAsync<DiscountContext, decimal>("Order.Total * 0.10m", context, cacheKey: "discount:v1"));
        Assert.Equal(120m, await engine.RunAsync<DiscountContext, decimal>("Order.Total * 0.20m", context, cacheKey: "discount:v1"));
        Assert.Equal(240m, await engine.RunAsync<DiscountContext, decimal>("Order.Total * 0.20m", context, cacheKey: "discount:v2"));
        Assert.Equal(2, cache.Sets);
    }

    [Fact]
    [DocExample("cache-mismatch")]
    public async Task Cache_mismatch()
    {
        var cache = new RecordingCache();
        var engine = new ScriptEngine(new ScriptEngineOptions { Cache = cache });
        var context = ItalianOrder();

        await engine.RunAsync<DiscountContext, decimal>(DocExamples.Script(Readme, "quick-start-script"), context, cacheKey: "discount:v1");

        var ex = await Assert.ThrowsAsync<ScriptCacheMismatchException>(() =>
            engine.RunAsync<DiscountContext, string>("Customer.Country", context, cacheKey: "discount:v1"));

        Assert.Equal("discount:v1", ex.CacheKey);
        Assert.Equal(1, cache.Sets);
    }

    [Fact]
    [DocExample("cache-fallback")]
    public async Task Cache_fallback()
    {
        var failure = new InvalidOperationException("The cache server is down.");
        var cache = new RecordingCache { ThrowOnGet = failure };
        var reported = new List<Exception>();

        var engine = new ScriptEngine(new ScriptEngineOptions
        {
            Cache = cache,
            CacheTimeout = TimeSpan.FromMilliseconds(500),
            OnCacheError = reported.Add,
        });

        decimal discount = await engine.RunAsync<DiscountContext, decimal>(
            DocExamples.Script(Readme, "quick-start-script"), ItalianOrder(), cacheKey: "discount:v1");

        Assert.Equal(120m, discount);
        Assert.Same(failure, Assert.Single(reported));
        Assert.Equal(0, cache.Sets);
    }

    [Fact]
    [DocExample("compile-error")]
    public async Task Compile_error()
    {
        var engine = new ScriptEngine();
        var lines = new List<string>();

        try
        {
            await engine.RunAsync<DiscountContext, decimal>("var rate = 0.10m;\nreturn Order.Totl * rate;", ItalianOrder());
        }
        catch (ScriptCompilationException ex)
        {
            foreach (var error in ex.Errors)
            {
                lines.Add($"{error.Id} at line {error.Line}, column {error.Column}: {error.Message}");
            }
        }

        var line = Assert.Single(lines);
        Assert.StartsWith("CS1061 at line 2, column 14: ", line, StringComparison.Ordinal);
        Assert.Contains("does not contain a definition for 'Totl'", line, StringComparison.Ordinal);
    }

    [Fact]
    [DocExample("cancellation-cooperative")]
    [DocExample("cancellation-cooperative-script")]
    public async Task Cancellation_cooperative()
    {
        var heldLoadContext = new object?[1];
        await RunCooperativeScriptAndCancelAsync(new ScriptEngine(), DocExamples.Script(Readme, "cancellation-cooperative-script"), heldLoadContext);

        // The script was running when the token was cancelled, and it ended because it honoured the token. Now that
        // nothing holds its load context, its code is unloaded.
        heldLoadContext[0] = null;
        Assert.True(await Memory.WaitForNoScriptsAsync(SignalTimeout));
    }

    [Fact]
    [DocExample("debug-information")]
    [DocExample("debug-information-script")]
    public async Task Debug_information()
    {
        var engine = new ScriptEngine(new ScriptEngineOptions { EmitDebugInformation = true });
        var context = new DiscountContext
        {
            Order = new Order { Total = 1200m },
            Customer = new Customer { Country = "XX" },
            RateFor = _ => 0m,
        };

        var logged = await LogTextOfFailureAsync(engine, DocExamples.Script(Readme, "debug-information-script"), context);

        Assert.StartsWith("System.InvalidOperationException: No rate for XX.", logged, StringComparison.Ordinal);
        Assert.Contains("script.csx:line 4", logged, StringComparison.Ordinal);

        // Only the text was kept, so the script's code can go.
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    [DocExample("references")]
    public async Task References()
    {
        var context = new PricingContext { Order = new Order { Total = 1200m } };
        const string Script = "Order.Total * Settings.Value.Rate";

        var engine = new ScriptEngine();
        IReadOnlyList<ScriptError> errors = [];
        try
        {
            await engine.RunAsync<PricingContext, decimal>(Script, context);
        }
        catch (ScriptCompilationException ex)
        {
            errors = ex.Errors;
        }

        Assert.Contains(errors, error =>
            error.Id == "CS0012" && error.Message.Contains("'Microsoft.Extensions.Options, ", StringComparison.Ordinal));

        var fixedEngine = new ScriptEngine(new ScriptEngineOptions
        {
            References = { typeof(IOptions<>).Assembly },
        });
        Assert.Equal(120m, await fixedEngine.RunAsync<PricingContext, decimal>(Script, context));
    }

    private static DiscountContext ItalianOrder() => new()
    {
        Order = new Order { Id = "o-1", Total = 1200m },
        Customer = new Customer { Id = "c-42", Country = "IT" },
    };

    // Mirrors the catch block of the debug example: only the text of the exception leaves this method.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<string> LogTextOfFailureAsync(ScriptEngine engine, string script, DiscountContext context)
    {
        var logged = "";
        try
        {
            await engine.RunAsync<DiscountContext, decimal>(script, context);
        }
        catch (InvalidOperationException ex)
        {
            logged = ex.ToString();
        }

        return logged;
    }

    // Runs the script as the README does, with one token given to the call and to the context, cancels that token once
    // the script has read it from its context, that is, once the script is running, and waits until the script has
    // ended. The engine unloads a script's load context when the script's task completes, and the README's script can
    // complete only by observing the token. The load context is kept in heldLoadContext[0] meanwhile, so that it can
    // only be unloaded by the engine, not collected with an abandoned script. What the call throws may come from the
    // script, so it does not leave this method.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task RunCooperativeScriptAndCancelAsync(ScriptEngine engine, string script, object?[] heldLoadContext)
    {
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        AssemblyLoadEventHandler onLoad = (_, e) =>
        {
            if (e.LoadedAssembly.GetName().Name?.StartsWith(ScriptCompiler.AssemblyNamePrefix, StringComparison.Ordinal) == true)
            {
                var loadContext = AssemblyLoadContext.GetLoadContext(e.LoadedAssembly)!;
                loadContext.Unloading += _ => ended.TrySetResult();
                heldLoadContext[0] = loadContext;
            }
        };
        using var timeout = new CancellationTokenSource();
        var context = new SignallingDiscountContext
        {
            Order = new Order { Id = "o-1", Total = 1200m },
            Cancellation = timeout.Token, // the same token as the call's
            TokenRead = () => running.TrySetResult(),
        };

        AppDomain.CurrentDomain.AssemblyLoad += onLoad;
        Task<decimal> call;
        try
        {
            call = engine.RunAsync<SignallingDiscountContext, decimal>(script, context, cancellationToken: timeout.Token);
            await running.Task.WaitAsync(SignalTimeout);
        }
        finally
        {
            AppDomain.CurrentDomain.AssemblyLoad -= onLoad;
        }

        Assert.NotNull(heldLoadContext[0]);
        timeout.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        await ended.Task.WaitAsync(SignalTimeout);
    }

    public class Order
    {
        public string Id { get; init; } = "";

        public decimal Total { get; init; }
    }

    public class Customer
    {
        public string Id { get; init; } = "";

        public string Country { get; init; } = "";
    }

    public class DiscountContext
    {
        public Order Order { get; init; } = new();

        public Customer Customer { get; init; } = new();

        public Func<string, decimal> RateFor { get; init; } = _ => 0m;

        public Func<string, Task<bool>> IsBlockedAsync { get; init; } = _ => Task.FromResult(false);

        public Action<string> Log { get; init; } = _ => { };

        public CancellationToken Cancellation { get; init; }
    }

    // The README's context, whose token reports when a script reads it, so that a test knows the script is running.
    public class SignallingDiscountContext : DiscountContext
    {
        private readonly CancellationToken cancellation;

        public Action TokenRead { get; init; } = () => { };

        public new CancellationToken Cancellation
        {
            get
            {
                TokenRead();
                return cancellation;
            }

            init => cancellation = value;
        }
    }

    public record DiscountDecision(decimal Amount, string Reason);

    public class PricingSettings
    {
        public decimal Rate { get; set; } = 0.10m;
    }

    public class PricingContext
    {
        public Order Order { get; init; } = new();

        public IOptions<PricingSettings> Settings { get; init; } = Options.Create(new PricingSettings());
    }
}
