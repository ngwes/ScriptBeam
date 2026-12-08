using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.Extensions.Caching.Distributed;
using ScriptBeam.Internal;
using ScriptBeam.Tests.Fixtures;

namespace ScriptBeam.Tests.Compilation;

public class ScriptCompilerTests
{
    private static readonly string[] DefaultImports = ["System", "System.Collections.Generic", "System.Linq", "System.Threading.Tasks"];

    private static OrderContext Ctx() => new() { Order = new Order { Total = 10m } };

    [Fact]
    public async Task Single_expression() =>
        Assert.Equal(20m, await Run<OrderContext, decimal>("Order.Total * 2", Ctx()));

    [Fact]
    public async Task Statements_with_return() =>
        Assert.Equal("big", await Run<OrderContext, string>("var t = Order.Total;\nif (t > 5) return \"big\";\nreturn \"small\";", Ctx()));

    [Fact]
    public async Task Await() =>
        Assert.Equal(7, await Run<OrderContext, int>("await Task.Delay(1);\nreturn 7;", Ctx()));

    [Fact]
    public async Task Default_imports() =>
        Assert.Equal(6, await Run<OrderContext, int>("new List<int> { 1, 2, 3 }.Sum()", Ctx()));

    [Fact]
    public async Task Added_import() =>
        Assert.Equal("ab", await Run<OrderContext, string>("new StringBuilder(\"a\").Append(\"b\").ToString()", Ctx(), extraImports: ["System.Text"]));

    [Fact]
    public async Task Missing_import()
    {
        var ex = await Assert.ThrowsAsync<ScriptCompilationException>(() =>
            Run<OrderContext, string>("new StringBuilder(\"a\").Append(\"b\").ToString()", Ctx()));

        var error = Assert.Single(ex.Errors);
        Assert.Equal("CS0246", error.Id);
        Assert.Equal(1, error.Line);
        Assert.Equal(5, error.Column);
    }

    [Fact]
    public async Task Script_level_using_and_caller_type()
    {
        var customer = await Run<OrderContext, Customer>("using ScriptBeam.Tests.Fixtures;\nreturn new Customer { Id = \"c1\" };", Ctx());

        Assert.Equal("c1", customer.Id);
    }

    [Fact]
    public async Task Missing_reference()
    {
        var ex = await Assert.ThrowsAsync<ScriptCompilationException>(() =>
            Run<CacheHolderContext, bool>("Cache == null", new CacheHolderContext()));

        Assert.Contains(ex.Errors, error =>
            error.Id == "CS0012" && error.Message.Contains("Microsoft.Extensions.Caching.Abstractions", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Reference_added() =>
        Assert.True(await Run<CacheHolderContext, bool>("Cache == null", new CacheHolderContext(), references: [typeof(IDistributedCache).Assembly]));

    [Fact]
    public async Task Generic_context() =>
        Assert.Equal(3m, await Run<Box<Order>, decimal>("Value.Total", new Box<Order> { Value = new Order { Total = 3m } }));

    [Fact]
    public async Task Error_position()
    {
        var ex = await Assert.ThrowsAsync<ScriptCompilationException>(() => Run<OrderContext, int>("var x = 1;\nreturn y;", Ctx()));

        var error = Assert.Single(ex.Errors);
        Assert.Equal(2, error.Line);
        Assert.Equal(8, error.Column);
        Assert.Equal("CS0103", error.Id);
        Assert.Contains("y", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Warnings_ignored() =>
        Assert.Equal(1, await Run<OrderContext, int>("#warning check\n1", Ctx()));

    [Fact]
    public async Task Warnings_left_out_of_errors()
    {
        var ex = await Assert.ThrowsAsync<ScriptCompilationException>(() => Run<OrderContext, int>("#warning check\nreturn y;", Ctx()));

        Assert.Equal("CS0103", Assert.Single(ex.Errors).Id);
    }

    [Fact]
    public async Task Conversion_widens() =>
        Assert.Equal(1m, await Run<OrderContext, decimal>("1", Ctx()));

    [Fact]
    public async Task Conversion_fails()
    {
        var ex = await Assert.ThrowsAsync<ScriptCompilationException>(() => Run<OrderContext, int>("\"text\"", Ctx()));

        Assert.Equal("CS0029", Assert.Single(ex.Errors).Id);
    }

    [Fact]
    public async Task No_result_expression() =>
        Assert.Equal(0, await Run<OrderContext, int>("var x = 1;", Ctx()));

    [Fact]
    public async Task Null_result() =>
        Assert.Null(await Run<OrderContext, string>("return null;", Ctx()));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Non_ascii(bool debug) =>
        Assert.Equal("héllo ✓", await Run<OrderContext, string>("\"héllo ✓\"", Ctx(), debug: debug));

    [Fact]
    public void Debug_off() => Assert.Null(Compile("1").Pdb);

    [Fact]
    public void Debug_on() => Assert.NotEmpty(Compile("1", debug: true).Pdb!);

    [Fact]
    public void Entry_names()
    {
        var script = Compile("1");

        Assert.NotEmpty(script.EntryTypeName);
        Assert.NotEmpty(script.EntryMethodName);
    }

    [Fact]
    public void Assembly_name()
    {
        var first = AssemblyNameOf(Compile("1").Assembly);
        var second = AssemblyNameOf(Compile("1").Assembly);

        Assert.StartsWith(ScriptCompiler.AssemblyNamePrefix, first, StringComparison.Ordinal);
        Assert.StartsWith(ScriptCompiler.AssemblyNamePrefix, second, StringComparison.Ordinal);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Cancelled()
    {
        var compiler = new ScriptCompiler(new ReferenceSet([]), DefaultImports, emitDebugInformation: false);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            compiler.Compile("1", typeof(OrderContext), typeof(int), new CancellationToken(canceled: true)));
    }

    private static CompiledScript Compile(string code, bool debug = false) =>
        new ScriptCompiler(new ReferenceSet([]), DefaultImports, debug)
            .Compile(code, typeof(OrderContext), typeof(int), CancellationToken.None);

    // Reads the name from the metadata without loading the assembly into the process.
    private static string AssemblyNameOf(byte[] assembly)
    {
        using var pe = new PEReader(ImmutableArray.Create(assembly));
        var metadata = pe.GetMetadataReader();
        return metadata.GetString(metadata.GetAssemblyDefinition().Name);
    }

    private static async Task<TResult> Run<TContext, TResult>(
        string code,
        TContext context,
        string[]? extraImports = null,
        Assembly[]? references = null,
        bool debug = false)
    {
        var compiler = new ScriptCompiler(
            new ReferenceSet(references ?? []),
            DefaultImports.Concat(extraImports ?? []),
            debug);
        var script = compiler.Compile(code, typeof(TContext), typeof(TResult), CancellationToken.None);
        return await TestScripts.RunAsync<TResult>(script, context!);
    }
}
