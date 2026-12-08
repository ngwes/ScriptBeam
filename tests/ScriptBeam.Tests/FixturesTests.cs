using System.Runtime.CompilerServices;
using ScriptBeam.Tests.Fixtures;

namespace ScriptBeam.Tests;

[Collection(MemoryCollection.Name)]
public class FixturesTests
{
    [Fact]
    public async Task Helper_compiles_and_runs_a_script()
    {
        var script = TestScripts.Compile<OrderContext, decimal>("Order.Total * 2");
        Assert.Equal(20m, await TestScripts.RunAsync<decimal>(script, new OrderContext { Order = new Order { Total = 10m } }));
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public void Helper_emits_a_pdb_only_when_asked()
    {
        Assert.Null(TestScripts.Compile<OrderContext, int>("1").Pdb);
        Assert.NotEmpty(TestScripts.Compile<OrderContext, int>("1", debug: true).Pdb!);
    }

    // Calibration: the instrument sees code that is still loaded after Unload().
    [Fact]
    public async Task Loaded_scripts_counts_code_kept_alive_by_a_result()
    {
        var holder = new object[1];
        await HoldLambdaAsync(holder);
        Assert.Equal(1, Memory.LoadedScripts());
        holder[0] = null!;
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task Thrown_captures_plain_data_and_releases_the_code()
    {
        var script = TestScripts.Compile<OrderContext, int>("throw new InvalidOperationException(\"boom\");");
        var info = await Thrown.CaptureAsync(() => TestScripts.RunAsync<int>(script, new OrderContext()));
        Assert.Equal("System.InvalidOperationException", info.TypeName);
        Assert.Equal("boom", info.Message);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public void Blocks_are_read_with_their_markers()
    {
        var blocks = DocExamples.BlocksInText("x\n<!-- example: a -->\n```csharp\nvar a = 1;\n```\n<!--script:caching/b-2-->\n\n```csharp\nreturn 1;\n```\n<!-- example: none -->\n```csharp\nskip\n```\n```json\n{}\n```\n");
        Assert.Equal([new DocBlock("example", "a", "var a = 1;"), new DocBlock("script", "caching/b-2", "return 1;"), new DocBlock("none", "none", "skip")], blocks);
    }

    [Fact]
    public void Blocks_are_read_from_text_with_crlf_line_endings()
    {
        var blocks = DocExamples.BlocksInText("x\r\n<!-- script: a -->\r\n\r\n```csharp\r\nvar a = 1;\r\nreturn a;\r\n```\r\n");
        Assert.Equal([new DocBlock("script", "a", "var a = 1;\nreturn a;")], blocks);
    }

    [Fact]
    public void A_csharp_block_without_a_marker_is_rejected() =>
        Assert.Throws<InvalidDataException>(() => DocExamples.BlocksInText("text\n```csharp\nvar a = 1;\n```\n"));

    [Fact]
    public void Repo_root_holds_the_solution() => Assert.True(File.Exists(Path.Combine(Repo.Root, "ScriptBeam.slnx")));

    // Keeps the script-defined lambda only in holder[0], so the caller decides when the code can go.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task HoldLambdaAsync(object[] holder)
    {
        var script = TestScripts.Compile<OrderContext, Func<int, int>>("return x => x + 1;");
        holder[0] = await TestScripts.RunAsync<Func<int, int>>(script, new OrderContext());
    }
}
