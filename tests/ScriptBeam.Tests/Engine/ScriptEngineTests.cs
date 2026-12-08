using System.Reflection;
using System.Reflection.Emit;
using Microsoft.Extensions.Caching.Distributed;
using ScriptBeam.Tests.Cache;
using ScriptBeam.Tests.Fixtures;

namespace ScriptBeam.Tests.Engine;

public class ScriptEngineTests
{
    private const string DiscountScript =
        "Log(\"start\");\nif (await IsBlockedAsync(Customer.Id)) return 0m;\nreturn Order.Total > 1000 ? RateFor(Customer.Country) : 0m;";

    private readonly ScriptEngine engine = new();

    private static OrderContext Ctx() => new() { Order = new Order { Total = 10m } };

    [Fact]
    public async Task Runs_a_single_expression() =>
        Assert.Equal(20m, await engine.RunAsync<OrderContext, decimal>("Order.Total * 2", Ctx()));

    [Theory]
    [InlineData("ok", "0.10")]
    [InlineData("bad", "0")]
    public async Task Calls_and_awaits_the_delegates_of_the_context(string customerId, string expected)
    {
        var log = new List<string>();
        var context = new OrderContext
        {
            Order = new Order { Total = 2000m },
            Customer = new Customer { Id = customerId, Country = "IT" },
            RateFor = c => c == "IT" ? 0.10m : 0m,
            IsBlockedAsync = id => Task.FromResult(id == "bad"),
            Log = log.Add,
        };

        var result = await engine.RunAsync<OrderContext, decimal>(DiscountScript, context);

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), result);
        Assert.Equal(["start"], log);
    }

    [Fact]
    public async Task An_exception_thrown_by_a_context_delegate_reaches_the_caller_unchanged()
    {
        var thrown = new InvalidOperationException("no rate");
        var context = new OrderContext { RateFor = _ => throw thrown };

        var caught = await Assert.ThrowsAsync<InvalidOperationException>(() => engine.RunAsync<OrderContext, decimal>("RateFor(\"IT\")", context));

        Assert.Same(thrown, caught);
    }

    [Fact]
    public async Task A_script_may_return_null() =>
        Assert.Null(await engine.RunAsync<OrderContext, string?>("return null;", Ctx()));

    [Fact]
    public async Task Options_are_read_when_the_engine_is_constructed()
    {
        var options = new ScriptEngineOptions();
        var configured = new ScriptEngine(options);
        options.Imports.Add("System.Text");

        var ex = await Assert.ThrowsAsync<ScriptCompilationException>(() =>
            configured.RunAsync<OrderContext, string>("new StringBuilder(\"a\").ToString()", Ctx()));

        Assert.Equal("CS0246", Assert.Single(ex.Errors).Id);
    }

    [Fact]
    public async Task Uses_the_configured_references()
    {
        var ex = await Assert.ThrowsAsync<ScriptCompilationException>(() =>
            engine.RunAsync<CacheHolderContext, bool>("Cache == null", new CacheHolderContext()));
        Assert.Contains(ex.Errors, error => error.Id == "CS0012");

        var options = new ScriptEngineOptions { References = { typeof(IDistributedCache).Assembly } };

        Assert.True(await new ScriptEngine(options).RunAsync<CacheHolderContext, bool>("Cache == null", new CacheHolderContext()));
    }

    [Fact]
    public void Rejects_a_configured_reference_without_a_file()
    {
        var dynamic = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("DynReference"), AssemblyBuilderAccess.Run);
        var options = new ScriptEngineOptions { References = { dynamic } };

        var ex = Assert.Throws<NotSupportedException>(() => new ScriptEngine(options));

        Assert.Contains("DynReference", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Null_code_is_rejected() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => engine.RunAsync<OrderContext, int>(null!, Ctx()));

    [Theory]
    [InlineData("")]
    [InlineData("  \n")]
    public async Task Empty_code_is_rejected(string code)
    {
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => engine.RunAsync<OrderContext, int>(code, Ctx()));

        Assert.Equal("code", ex.ParamName);
    }

    [Fact]
    public async Task A_null_context_is_rejected() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => engine.RunAsync<OrderContext, int>("1", null!));

    [Fact]
    public void Argument_errors_are_thrown_by_the_call_itself() =>
        Assert.Throws<ArgumentNullException>(() => { _ = engine.RunAsync<OrderContext, int>("1", null!); });

    [Fact]
    public async Task An_empty_cache_key_is_rejected()
    {
        var cached = new ScriptEngine(new ScriptEngineOptions { Cache = new RecordingCache() });

        var ex = await Assert.ThrowsAsync<ArgumentException>(() => cached.RunAsync<OrderContext, int>("1", Ctx(), cacheKey: ""));

        Assert.Equal("cacheKey", ex.ParamName);
    }

    [Fact]
    public async Task A_cache_key_without_a_cache_is_rejected() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.RunAsync<OrderContext, int>("1", Ctx(), cacheKey: "k"));

    [Fact]
    public async Task A_context_type_not_visible_outside_its_assembly_is_rejected()
    {
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => engine.RunAsync<HiddenContext, int>("1", new HiddenContext()));

        Assert.Contains(nameof(HiddenContext), ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_result_type_not_visible_outside_its_assembly_is_rejected()
    {
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => engine.RunAsync<OrderContext, Box<HiddenContext>>("null", Ctx()));

        Assert.Contains(nameof(HiddenContext), ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_compile_error_gives_its_position()
    {
        var ex = await Assert.ThrowsAsync<ScriptCompilationException>(() => engine.RunAsync<OrderContext, int>("var x = 1;\nreturn y;", Ctx()));

        var error = Assert.Single(ex.Errors);
        Assert.Equal(2, error.Line);
        Assert.Equal(8, error.Column);
        Assert.Equal("CS0103", error.Id);
        Assert.Contains("y", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_token_that_is_already_cancelled_stops_the_call_before_the_cache_is_read()
    {
        var cache = new RecordingCache();
        var cached = new ScriptEngine(new ScriptEngineOptions { Cache = cache });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cached.RunAsync<OrderContext, int>("1", Ctx(), cacheKey: "k", cancellationToken: new CancellationToken(canceled: true)));

        Assert.Equal(0, cache.Gets);
    }

    [Fact]
    public async Task Stack_traces_show_script_lines_with_debug_information()
    {
        var debug = new ScriptEngine(new ScriptEngineOptions { EmitDebugInformation = true });

        var info = await Thrown.CaptureAsync(() =>
            debug.RunAsync<OrderContext, int>("var a = 1;\nthrow new InvalidOperationException(\"boom\");", Ctx()));

        Assert.Contains("script.csx:line 2", info.StackTrace, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stack_traces_do_not_name_the_script_by_default()
    {
        var info = await Thrown.CaptureAsync(() =>
            engine.RunAsync<OrderContext, int>("var a = 1;\nthrow new InvalidOperationException(\"boom\");", Ctx()));

        Assert.DoesNotContain("script.csx", info.StackTrace, StringComparison.Ordinal);
    }
}
