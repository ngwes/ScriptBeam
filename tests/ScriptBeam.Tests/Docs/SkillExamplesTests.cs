using System.Collections;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ScriptBeam.Tests.Cache;
using ScriptBeam.Tests.Fixtures;

namespace ScriptBeam.Tests.Docs;

// Proves the code of the agent skills: a script block is read from its skill and run, an example block is mirrored by
// the test that carries its name. The class is in the memory collection because some examples are about unloading.
[Collection(MemoryCollection.Name)]
public class SkillExamplesTests
{
    private static readonly TimeSpan SignalTimeout = TimeSpan.FromSeconds(30);

    public static TheoryData<string> Skills =>
        new("scriptbeam", "writing-scripts", "context-design", "caching", "memory-and-lifetime", "troubleshooting");

    [Theory]
    [MemberData(nameof(Skills))]
    public void Every_code_block_of_a_skill_is_tested(string skill)
    {
        var blocks = DocExamples.BlocksIn(PathOf(skill)).Where(block => block.Kind != "none").Select(block => block.Name).ToList();
        var tested = DocExamples.TestedIn(typeof(SkillExamplesTests))
            .Where(name => name.StartsWith(skill + "/", StringComparison.Ordinal))
            .Distinct()
            .Order(StringComparer.Ordinal);

        Assert.Equal(blocks.Count, blocks.Distinct().Count());
        Assert.Equal(tested, blocks.Order(StringComparer.Ordinal));
        Assert.True(blocks.Count >= 2, $"{skill} has {blocks.Count} tested code blocks, expected at least two.");
    }

    [Theory]
    [MemberData(nameof(Skills))]
    public void A_skill_starts_with_its_front_matter_and_stays_under_200_lines(string skill)
    {
        var lines = Repo.Read(PathOf(skill)).TrimEnd('\n', '\r').Split('\n').Select(line => line.TrimEnd('\r')).ToArray();

        Assert.Equal("---", lines[0]);
        Assert.Equal($"name: {skill}", lines[1]);
        Assert.StartsWith("description: Use when ", lines[2], StringComparison.Ordinal);
        Assert.Equal("---", lines[3]);
        Assert.True(lines.Length < 200, $"{skill} has {lines.Length} lines.");
    }

    // scriptbeam

    [Fact]
    [DocExample("scriptbeam/quick-start")]
    public async Task Quick_start()
    {
        var engine = new ScriptEngine();

        string rule = "Order.Total >= 100m ? Order.Total * 0.05m : 0m";
        var context = new DiscountContext { Order = new Order { Total = 250m } };

        decimal discount = await engine.RunAsync<DiscountContext, decimal>(rule, context);

        Assert.Equal(12.50m, discount);
    }

    [Fact]
    [DocExample("scriptbeam/shared-engine")]
    public async Task One_engine_serves_concurrent_calls()
    {
        const string rule = "Order.Total >= 100m ? Order.Total * 0.05m : 0m";

        var engine = new ScriptEngine();
        decimal[] totals = [50m, 250m, 1000m];

        decimal[] discounts = await Task.WhenAll(totals.Select(total => Task.Run(() =>
            engine.RunAsync<DiscountContext, decimal>(rule, new DiscountContext { Order = new Order { Total = total } }))));

        Assert.Equal([0m, 12.50m, 50m], discounts);
    }

    // A call compiles before it returns its task, whether or not it has a token: a compile error is already in the task.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_call_compiles_on_the_calling_thread_before_it_returns(bool cancellable)
    {
        using var cancellation = new CancellationTokenSource();

        var call = Engine.RunAsync<DiscountContext, decimal>(
            "return y;", Italian(1m), cancellationToken: cancellable ? cancellation.Token : CancellationToken.None);

        Assert.True(call.IsFaulted);
        Assert.IsType<ScriptCompilationException>(call.Exception!.InnerException);
    }

    // writing-scripts

    [Fact]
    [DocExample("writing-scripts/expression")]
    public async Task A_single_expression_is_the_result()
    {
        var script = SkillScript("writing-scripts", "expression");

        Assert.True(await Engine.RunAsync<DiscountContext, bool>(script, Italian(600m)));
        Assert.False(await Engine.RunAsync<DiscountContext, bool>(script, Italian(400m)));
    }

    [Fact]
    [DocExample("writing-scripts/statements")]
    public async Task Statements_return_the_result()
    {
        var script = SkillScript("writing-scripts", "statements");

        Assert.Equal(25.00m, await Engine.RunAsync<DiscountContext, decimal>(script, Italian(250m)));
        Assert.Equal(0m, await Engine.RunAsync<DiscountContext, decimal>(script, Italian(50m)));
    }

    [Fact]
    [DocExample("writing-scripts/final-expression")]
    public async Task A_final_expression_without_a_semicolon_is_the_result()
    {
        var script = SkillScript("writing-scripts", "final-expression");
        var many = new DiscountContext { Order = new Order { Lines = [new OrderLine { Sku = "A", Quantity = 4 }, new OrderLine { Sku = "B", Quantity = 6 }] } };
        var few = new DiscountContext { Order = new Order { Lines = [new OrderLine { Sku = "A", Quantity = 2 }] } };

        Assert.Equal(0.10m, await Engine.RunAsync<DiscountContext, decimal>(script, many));
        Assert.Equal(0m, await Engine.RunAsync<DiscountContext, decimal>(script, few));
    }

    [Fact]
    [DocExample("writing-scripts/await")]
    public async Task A_script_awaits_a_delegate_of_the_context()
    {
        var script = SkillScript("writing-scripts", "await");
        var blocked = new DiscountContext
        {
            Order = new Order { Total = 200m },
            Customer = new Customer { Id = "c-13", Country = "IT" },
            RateFor = _ => 0.10m,
            IsBlockedAsync = id => Task.FromResult(id == "c-13"),
        };

        Assert.Equal(20m, await Engine.RunAsync<DiscountContext, decimal>(script, Italian(200m)));
        Assert.Equal(0m, await Engine.RunAsync<DiscountContext, decimal>(script, blocked));
    }

    [Fact]
    [DocExample("writing-scripts/helpers")]
    public async Task A_script_declares_its_own_functions()
    {
        var script = SkillScript("writing-scripts", "helpers");

        Assert.Equal(100m, await Engine.RunAsync<DiscountContext, decimal>(script, Italian(1000m)));
        Assert.Equal(10m, await Engine.RunAsync<DiscountContext, decimal>(script, Italian(200m)));
        Assert.Equal(0m, await Engine.RunAsync<DiscountContext, decimal>(script, Italian(50m)));
    }

    [Fact]
    [DocExample("writing-scripts/imports")]
    public async Task Imports_are_added_for_every_script()
    {
        var context = Italian(1234.5m);

        var engine = new ScriptEngine(new ScriptEngineOptions { Imports = { "System.Globalization" } });

        string label = await engine.RunAsync<DiscountContext, string>(
            "Order.Total.ToString(\"0.00\", CultureInfo.InvariantCulture)", context);

        Assert.Equal("1234.50", label);
    }

    [Fact]
    [DocExample("writing-scripts/using-directive")]
    public async Task A_script_imports_a_namespace_with_a_using_directive()
    {
        var script = SkillScript("writing-scripts", "using-directive");
        var context = new DiscountContext
        {
            Customer = new Customer { Country = "IT" },
            Order = new Order { Lines = [new OrderLine { Sku = "A1" }, new OrderLine { Sku = "B2" }] },
        };

        Assert.Equal("IT/A1/B2", await Engine.RunAsync<DiscountContext, string>(script, context));
    }

    [Fact]
    [DocExample("writing-scripts/compile-errors")]
    public async Task Compile_errors_give_their_position_in_the_script_text()
    {
        var engine = Engine;
        var context = Italian(100m);
        var report = new List<string>();
        var errors = new List<ScriptError>();

        try
        {
            await engine.RunAsync<DiscountContext, decimal>("var rate = 0.05m;\nreturn Order.Totl * rate;", context);
        }
        catch (ScriptCompilationException ex)
        {
            foreach (var error in ex.Errors)
            {
                report.Add($"line {error.Line}, column {error.Column}: {error.Id} {error.Message}");
            }

            errors.AddRange(ex.Errors);
        }

        var single = Assert.Single(errors);
        Assert.Equal((2, 14, "CS1061"), (single.Line, single.Column, single.Id));
        Assert.StartsWith("line 2, column 14: CS1061 ", Assert.Single(report), StringComparison.Ordinal);
        Assert.Contains("'Totl'", single.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("var rate = 0.05m;\nOrder.Total * rate;", "CS0201")]
    [InlineData("#r \"System.Text.Json\"\nreturn 1m;", "CS7099")]
    [InlineData("#load \"rates.csx\"\nreturn 1m;", "CS8099")]
    public async Task Unsupported_script_forms_do_not_compile(string code, string id)
    {
        var ex = await Assert.ThrowsAsync<ScriptCompilationException>(() => Engine.RunAsync<DiscountContext, decimal>(code, Italian(100m)));

        Assert.Contains(ex.Errors, error => error.Id == id);
    }

    [Fact]
    public async Task A_script_may_declare_a_class() =>
        Assert.Equal(15m, await Engine.RunAsync<DiscountContext, decimal>(
            "class Tier { public decimal Rate => 0.05m; }\nreturn Order.Total * new Tier().Rate;", Italian(300m)));

    // context-design

    [Fact]
    [DocExample("context-design/context-type")]
    [DocExample("context-design/discount-rule")]
    public async Task The_script_uses_the_data_and_the_delegates_of_the_context()
    {
        var engine = Engine;
        var script = SkillScript("context-design", "discount-rule");
        var log = new List<string>();

        var rates = new Dictionary<string, decimal> { ["IT"] = 0.10m };
        var blocked = new HashSet<string> { "c-13" };
        var context = new DiscountContext
        {
            Order = new Order { Total = 2000m },
            Customer = new Customer { Id = "c-7", Country = "IT" },
            RateFor = country => rates.GetValueOrDefault(country),
            IsBlockedAsync = id => Task.FromResult(blocked.Contains(id)),
            Log = log.Add,
        };

        decimal discount = await engine.RunAsync<DiscountContext, decimal>(script, context);

        Assert.Equal(200m, discount);
        Assert.Empty(log);

        var blockedContext = new DiscountContext
        {
            Order = context.Order,
            Customer = new Customer { Id = "c-13", Country = "IT" },
            RateFor = context.RateFor,
            IsBlockedAsync = context.IsBlockedAsync,
            Log = log.Add,
        };
        Assert.Equal(0m, await engine.RunAsync<DiscountContext, decimal>(script, blockedContext));
        Assert.Equal(["c-13 is blocked"], log);
    }

    [Fact]
    public async Task Scripts_see_public_members_only()
    {
        var context = new MemberContext();

        Assert.Equal(3m, await Engine.RunAsync<MemberContext, decimal>("Price", context));
        Assert.Equal(6m, await Engine.RunAsync<MemberContext, decimal>("Twice(Price)", context));
        var ex = await Assert.ThrowsAsync<ScriptCompilationException>(() => Engine.RunAsync<MemberContext, decimal>("Cost", context));
        Assert.Equal("CS0103", Assert.Single(ex.Errors).Id);
    }

    // Where a script starts: on the caller's thread with no token and no key, on the thread pool with a token that can be
    // cancelled or after a cache read that did not complete at once. It never sees the caller's synchronization
    // context, stays on its thread after an await that had already completed, and is on the thread pool after one that had not.
    [Theory]
    [InlineData("no token, no key")]
    [InlineData("no token, asynchronous cache")]
    [InlineData("token")]
    public async Task Where_a_script_starts_and_continues(string mode)
    {
        const string Code = "Log(\"start\");\nawait IsBlockedAsync(Customer.Id);\nLog(\"after a completed await\");\nawait Task.Delay(1);\nLog(\"after a pending await\");\nreturn 1m;";
        var seen = new Dictionary<string, (int Thread, bool Pool, bool NoContext)>();
        var context = new DiscountContext
        {
            Log = step => seen[step] = (Environment.CurrentManagedThreadId, Thread.CurrentThread.IsThreadPoolThread, SynchronizationContext.Current is null),
        };
        var engine = mode == "no token, asynchronous cache" ? new ScriptEngine(new ScriptEngineOptions { Cache = new AsynchronousCache() }) : Engine;
        using var cancellation = new CancellationTokenSource();
        Task<decimal>? call = null;
        var caller = 0;

        // The call is made from a dedicated thread, which is not a thread-pool thread, so that a script found on the
        // thread pool did not start on the caller's thread.
        var callingThread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
            caller = Environment.CurrentManagedThreadId;
            call = engine.RunAsync<DiscountContext, decimal>(
                Code,
                context,
                cacheKey: mode == "no token, asynchronous cache" ? "k" : null,
                cancellationToken: mode == "token" ? cancellation.Token : CancellationToken.None);
        });
        callingThread.Start();
        Assert.True(callingThread.Join(SignalTimeout));

        Assert.Equal(1m, await call!.WaitAsync(SignalTimeout));
        Assert.All(seen.Values, step => Assert.True(step.NoContext));
        Assert.Equal(seen["start"].Thread, seen["after a completed await"].Thread);
        Assert.True(seen["after a pending await"].Pool);
        if (mode == "no token, no key")
        {
            Assert.Equal(caller, seen["start"].Thread);
        }
        else
        {
            Assert.True(seen["start"].Pool);
            Assert.NotEqual(caller, seen["start"].Thread);
        }
    }

    [Fact]
    [DocExample("context-design/references")]
    public async Task References_and_imports_open_a_type_from_another_assembly()
    {
        var logger = new RecordingLogger();
        var order = new Order { Total = 40m };
        const string Script = "Logger.LogInformation(\"Order total {Total}\", Order.Total);\nreturn Order.Total;";
        var context = new AuditedContext { Order = order, Logger = logger };

        var engine = new ScriptEngine(new ScriptEngineOptions
        {
            References = { typeof(ILogger).Assembly },
            Imports = { "Microsoft.Extensions.Logging" },
        });

        decimal total = await engine.RunAsync<AuditedContext, decimal>(
            "Logger.LogInformation(\"Order total {Total}\", Order.Total);\nreturn Order.Total;",
            new AuditedContext { Order = order, Logger = logger });

        Assert.Equal(40m, total);
        Assert.Equal(["Order total 40"], logger.Messages);

        var withoutReference = await Assert.ThrowsAsync<ScriptCompilationException>(() =>
            new ScriptEngine().RunAsync<AuditedContext, decimal>(Script, context));
        Assert.Contains(withoutReference.Errors, error =>
            error.Id == "CS0012" && error.Message.Contains("Microsoft.Extensions.Logging.Abstractions", StringComparison.Ordinal));

        var withoutImport = await Assert.ThrowsAsync<ScriptCompilationException>(() =>
            new ScriptEngine(new ScriptEngineOptions { References = { typeof(ILogger).Assembly } }).RunAsync<AuditedContext, decimal>(Script, context));
        Assert.Equal("CS1061", Assert.Single(withoutImport.Errors).Id);
    }

    [Fact]
    [DocExample("context-design/cancellation")]
    [DocExample("context-design/cancellable-script")]
    public async Task A_script_that_reads_the_token_of_its_context_stops_when_it_is_cancelled()
    {
        var engine = Engine;
        var script = SkillScript("context-design", "cancellable-script");
        IReadOnlyList<Order> orders = [new Order { Total = 10m }, new Order { Total = 15m }];

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var context = new BatchContext { Orders = orders, Cancellation = cancellation.Token };

        decimal total = await engine.RunAsync<BatchContext, decimal>(script, context, cancellationToken: cancellation.Token);

        Assert.Equal(25m, total);

        Assert.True(await Memory.WaitForNoScriptsAsync());
        await CancelEndlessBatchAsync(engine, script);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    // caching

    [Fact]
    [DocExample("caching/wiring")]
    public async Task A_configured_cache_stores_the_compiled_script()
    {
        IDistributedCache cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

        var engine = new ScriptEngine(new ScriptEngineOptions
        {
            Cache = cache,
            CacheEntryOptions = new DistributedCacheEntryOptions { SlidingExpiration = TimeSpan.FromDays(7) },
            CacheTimeout = TimeSpan.FromMilliseconds(500),
            OnCacheError = error => Console.Error.WriteLine($"Script cache failed, compiling instead: {error.Message}"),
        });

        Assert.Equal(12.50m, await engine.RunAsync<DiscountContext, decimal>("Order.Total * 0.05m", Italian(250m), cacheKey: "discount/k"));
        Assert.NotNull(await cache.GetAsync("discount/k"));
        Assert.Equal(12.50m, await engine.RunAsync<DiscountContext, decimal>("Order.Total * 0.05m", Italian(250m), cacheKey: "discount/k"));
    }

    [Fact]
    [DocExample("caching/key")]
    public async Task A_key_from_the_text_and_the_build_makes_a_changed_script_take_effect()
    {
        var cache = new RecordingCache();
        var context = Italian(200m);

        static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

        var options = new ScriptEngineOptions { Cache = cache, References = { typeof(Order).Assembly } };
        var engine = new ScriptEngine(options);

        string build = Hash(string.Join(",", options.References
            .Append(typeof(DiscountContext).Assembly)
            .Distinct()
            .Select(assembly => assembly.ManifestModule.ModuleVersionId)));

        async Task<(string Key, decimal Discount)> RunAsync(string code)
        {
            string key = $"discount/{build}/{Hash(code)}";
            decimal discount = await engine.RunAsync<DiscountContext, decimal>(code, context, cacheKey: key);
            return (key, discount);
        }

        var first = await RunAsync("Order.Total * 0.05m");
        var again = await RunAsync("Order.Total * 0.05m");
        Assert.Equal((first.Key, 10m), again);
        Assert.Equal(1, cache.Sets);

        var edited = await RunAsync("Order.Total * 0.10m");
        Assert.NotEqual(first.Key, edited.Key);
        Assert.Equal(20m, edited.Discount);
        Assert.Equal(2, cache.Sets);

        // The build changes with any of the assemblies: another reference gives another build.
        string otherBuild = Hash(string.Join(",", new[] { typeof(ILogger).Assembly }
            .Append(typeof(DiscountContext).Assembly)
            .Distinct()
            .Select(assembly => assembly.ManifestModule.ModuleVersionId)));
        Assert.NotEqual(build, otherBuild);
    }

    // memory-and-lifetime

    [Fact]
    [DocExample("memory-and-lifetime/return-data")]
    public async Task A_returned_delegate_keeps_the_script_loaded_and_returned_data_does_not()
    {
        Assert.True(await Memory.WaitForNoScriptsAsync());
        var holder = new object[1];

        await HoldReturnedDelegateAsync(holder);

        Assert.Equal(1, Memory.LoadedScripts());
        holder[0] = null!;
        Assert.True(await Memory.WaitForNoScriptsAsync());

        Assert.Equal(20m, await DiscountFromReturnedRateAsync());
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task A_returned_instance_of_a_class_the_script_declares_keeps_the_script_loaded()
    {
        Assert.True(await Memory.WaitForNoScriptsAsync());
        var holder = new object[1];

        await HoldScriptObjectAsync(holder);

        Assert.Equal(1, Memory.LoadedScripts());
        holder[0] = null!;
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    [DocExample("memory-and-lifetime/exceptions")]
    public async Task Keeping_the_text_of_an_exception_lets_the_script_go()
    {
        var failure = await FailureTextAsync();

        Assert.Contains("System.InvalidOperationException: no rate for IT", failure, StringComparison.Ordinal);
        Assert.True(await Memory.WaitForNoScriptsAsync());

        // The exception object itself, thrown by a delegate of the context while the script ran, keeps the script loaded.
        var holder = new object[1];
        await HoldFailureAsync(holder);
        Assert.Equal(1, Memory.LoadedScripts());
        holder[0] = null!;
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    [DocExample("memory-and-lifetime/cancellation")]
    public async Task A_cancelled_call_returns_while_the_script_runs_on()
    {
        Assert.True(await Memory.WaitForNoScriptsAsync());
        var release = new TaskCompletionSource<bool>();

        Assert.Null(await CancelWhileBlockedAsync(release));

        Assert.Equal(1, Memory.LoadedScripts());
        release.SetResult(false);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    [DocExample("memory-and-lifetime/background-work")]
    public async Task Work_a_script_leaves_running_keeps_it_loaded_until_the_work_ends()
    {
        Assert.True(await Memory.WaitForNoScriptsAsync());
        var release = new TaskCompletionSource<bool>();
        var log = new List<string>();

        Assert.Equal(5m, await StartBackgroundWorkAsync(release, log));

        Assert.Equal(1, Memory.LoadedScripts());
        release.SetResult(false);
        Assert.True(await Memory.WaitForNoScriptsAsync());
        Assert.Equal(["blocked: False"], log);
    }

    [Fact]
    [DocExample("memory-and-lifetime/count-loaded")]
    public async Task The_count_of_the_skill_sees_held_code_and_its_release()
    {
        Assert.True(await LoadedScriptsReachZeroAsync());
        var holder = new object[1];

        await HoldReturnedDelegateAsync(holder);

        Assert.Equal(1, LoadedScripts());
        holder[0] = null!;
        Assert.True(await LoadedScriptsReachZeroAsync());
    }

    // troubleshooting

    [Fact]
    [DocExample("troubleshooting/mismatch")]
    public async Task Removing_a_mismatched_entry_lets_the_next_call_compile()
    {
        var cache = new RecordingCache();
        var engine = new ScriptEngine(new ScriptEngineOptions { Cache = cache });
        var context = Italian(10m);
        const string key = "rules/label";
        await engine.RunAsync<DiscountContext, decimal>("Order.Total", context, cacheKey: key);
        const string code = "Customer.Country";
        string label;
        var mismatches = 0;

        try
        {
            label = await engine.RunAsync<DiscountContext, string>(code, context, cacheKey: key);
        }
        catch (ScriptCacheMismatchException ex)
        {
            mismatches++;
            await cache.RemoveAsync(ex.CacheKey);
            label = await engine.RunAsync<DiscountContext, string>(code, context, cacheKey: key);
        }

        Assert.Equal(1, mismatches);
        Assert.Equal("IT", label);
        Assert.Equal(2, cache.Sets);
    }

    [Fact]
    [DocExample("troubleshooting/argument-errors")]
    public async Task An_async_lambda_turns_an_argument_error_into_a_faulted_task()
    {
        var engine = Engine;
        var order = new Order { Total = 200m };
        string[] rules = ["Order.Total * 0.05m", ""];

        Assert.Throws<ArgumentException>(() =>
        {
            _ = Task.WhenAll(rules.Select(rule => engine.RunAsync<DiscountContext, decimal>(rule, new DiscountContext { Order = order })));
        });

        var all = Task.WhenAll(rules.Select(async rule =>
            await engine.RunAsync<DiscountContext, decimal>(rule, new DiscountContext { Order = order })));

        await Assert.ThrowsAsync<ArgumentException>(() => all);
    }

    [Fact]
    [DocExample("troubleshooting/debug-information")]
    public async Task Debug_information_puts_the_script_line_in_the_stack_trace()
    {
        var context = Italian(10m);

        var engine = new ScriptEngine(new ScriptEngineOptions { EmitDebugInformation = true });

        var info = await Thrown.CaptureAsync(() =>
            engine.RunAsync<DiscountContext, decimal>("var rate = RateFor(Customer.Country);\nthrow new InvalidOperationException(\"no rate\");", context));

        Assert.Equal("no rate", info.Message);
        Assert.Contains("script.csx:line 2", info.StackTrace, StringComparison.Ordinal);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    private static ScriptEngine Engine { get; } = new();

    private static string PathOf(string skill) => $"skills/{skill}/SKILL.md";

    private static string SkillScript(string skill, string name) => DocExamples.Script(PathOf(skill), $"{skill}/{name}");

    private static DiscountContext Italian(decimal total) => new()
    {
        Order = new Order { Total = total },
        Customer = new Customer { Id = "c-7", Country = "IT" },
        RateFor = country => country == "IT" ? 0.10m : 0m,
    };

    // The skill's own count of loaded script code, as an application test would write it.
    private static int LoadedScripts()
    {
        for (var i = 0; i < 10; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        return AppDomain.CurrentDomain.GetAssemblies()
            .Count(assembly => assembly.GetName().Name?.StartsWith("script_", StringComparison.Ordinal) == true);
    }

    private static async Task<bool> LoadedScriptsReachZeroAsync()
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (LoadedScripts() == 0)
            {
                return true;
            }

            await Task.Delay(50);
        }

        return false;
    }

    // Runs a script that reads a token from its context over orders that never end, and cancels that token after a
    // few orders. What the call throws may come from the script, so it does not leave this method.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task CancelEndlessBatchAsync(ScriptEngine engine, string script)
    {
        using var cancellation = new CancellationTokenSource();
        var context = new BatchContext { Orders = new EndlessOrders(cancellation, cancelAfter: 3), Cancellation = cancellation.Token };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            engine.RunAsync<BatchContext, decimal>(script, context, cancellationToken: cancellation.Token).WaitAsync(SignalTimeout));
    }

    // Keeps the delegate returned by the script only in holder[0].
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task HoldReturnedDelegateAsync(object[] holder)
    {
        var engine = Engine;
        var context = Italian(200m);

        Func<decimal, decimal> apply = await engine.RunAsync<DiscountContext, Func<decimal, decimal>>(
            "total => total * RateFor(Customer.Country)", context);

        Assert.Equal(20m, apply(200m));
        holder[0] = apply;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task HoldScriptObjectAsync(object[] holder) =>
        holder[0] = await Engine.RunAsync<DiscountContext, object>("class Quote { public decimal Rate => 0.05m; }\nreturn new Quote();", Italian(1m));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<decimal> DiscountFromReturnedRateAsync()
    {
        var engine = Engine;
        var order = new Order { Total = 200m };
        var context = new DiscountContext { Order = order, Customer = new Customer { Country = "IT" }, RateFor = _ => 0.10m };

        decimal rate = await engine.RunAsync<DiscountContext, decimal>("RateFor(Customer.Country)", context);
        decimal discount = order.Total * rate;

        return discount;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<string?> FailureTextAsync()
    {
        var engine = Engine;
        const string rule = "var rate = RateFor(Customer.Country);\nreturn Order.Total * rate;";
        var context = new DiscountContext { Customer = new Customer { Country = "IT" }, RateFor = country => throw new InvalidOperationException($"no rate for {country}") };
        decimal discount = 0m;

        string? failure = null;
        try
        {
            discount = await engine.RunAsync<DiscountContext, decimal>(rule, context);
        }
        catch (Exception ex)
        {
            failure = ex.ToString();
        }

        Assert.Equal(0m, discount);
        return failure;
    }

    // Keeps the exception of a failed call only in holder[0].
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task HoldFailureAsync(object[] holder)
    {
        var context = new DiscountContext { RateFor = country => throw new InvalidOperationException($"no rate for {country}") };
        try
        {
            await Engine.RunAsync<DiscountContext, decimal>("var rate = RateFor(Customer.Country);\nreturn Order.Total * rate;", context);
        }
        catch (InvalidOperationException exception)
        {
            holder[0] = exception;
        }
    }

    // Starts a script that waits on a blocklist which answers only when release completes, cancels the call once the
    // script is waiting, and returns what the skill's method returned.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<decimal?> CancelWhileBlockedAsync(TaskCompletionSource<bool> release)
    {
        var engine = Engine;
        const string rule = "if (await IsBlockedAsync(Customer.Id))\n    return 0m;\nreturn Order.Total * 0.05m;";
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var context = new DiscountContext
        {
            IsBlockedAsync = _ =>
            {
                entered.TrySetResult();
                return release.Task;
            },
        };
        using var cancellation = new CancellationTokenSource();

        async Task<decimal?> DiscountOrNullAsync(string rule, DiscountContext context, CancellationToken cancellationToken)
        {
            try
            {
                return await engine.RunAsync<DiscountContext, decimal>(rule, context, cancellationToken: cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }

        var call = DiscountOrNullAsync(rule, context, cancellation.Token);
        await entered.Task.WaitAsync(SignalTimeout);
        cancellation.Cancel();
        return await call.WaitAsync(SignalTimeout);
    }

    // Runs the skill's script that leaves work running, and waits until that work is inside the blocklist call.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<decimal> StartBackgroundWorkAsync(TaskCompletionSource<bool> release, List<string> log)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var context = new DiscountContext
        {
            Order = new Order { Total = 100m },
            IsBlockedAsync = _ =>
            {
                entered.TrySetResult();
                return release.Task;
            },
            Log = message =>
            {
                lock (log)
                {
                    log.Add(message);
                }
            },
        };

        var result = await Engine.RunAsync<DiscountContext, decimal>(SkillScript("memory-and-lifetime", "background-work"), context);
        await entered.Task.WaitAsync(SignalTimeout);
        return result;
    }

    public class DiscountContext
    {
        public Order Order { get; init; } = new();

        public Customer Customer { get; init; } = new();

        public Func<string, decimal> RateFor { get; init; } = _ => 0m;

        public Func<string, Task<bool>> IsBlockedAsync { get; init; } = _ => Task.FromResult(false);

        public Action<string> Log { get; init; } = _ => { };
    }

    public class Order
    {
        public decimal Total { get; init; }

        public List<OrderLine> Lines { get; init; } = [];
    }

    public class OrderLine
    {
        public string Sku { get; init; } = "";

        public int Quantity { get; init; }
    }

    public class Customer
    {
        public string Id { get; init; } = "";

        public string Country { get; init; } = "";
    }

    public class AuditedContext
    {
        public Order Order { get; init; } = new();

        public ILogger Logger { get; init; } = NullLogger.Instance;
    }

    public class BatchContext
    {
        public IReadOnlyList<Order> Orders { get; init; } = [];

        public CancellationToken Cancellation { get; init; }
    }

    public class MemberContext
    {
        public decimal Price = 3m;

        internal decimal Cost { get; init; } = 1m;

        public decimal Twice(decimal value) => value * 2;
    }

    // Orders that never end; cancels the source once the given number of orders has been read.
    private sealed class EndlessOrders(CancellationTokenSource source, int cancelAfter) : IReadOnlyList<Order>
    {
        public int Count => int.MaxValue;

        public Order this[int index] => new() { Total = 1m };

        public IEnumerator<Order> GetEnumerator()
        {
            for (var read = 1; ; read++)
            {
                if (read > cancelAfter)
                {
                    source.Cancel();
                }

                yield return new Order { Total = 1m };
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // A cache whose reads complete later, on the thread pool, and find nothing.
    private sealed class AsynchronousCache : IDistributedCache
    {
        public byte[]? Get(string key) => null;

        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) =>
            Task.Run(async () =>
            {
                await Task.Delay(10).ConfigureAwait(false);
                return (byte[]?)null;
            });

        public void Set(string key, byte[] value, DistributedCacheEntryOptions options)
        {
        }

        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) => Task.CompletedTask;

        public void Refresh(string key)
        {
        }

        public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask;

        public void Remove(string key)
        {
        }

        public Task RemoveAsync(string key, CancellationToken token = default) => Task.CompletedTask;
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
