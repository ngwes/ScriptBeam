namespace ScriptBeam.Tests;

public class PublicApiTests
{
    [Fact]
    public void Option_defaults()
    {
        var o = new ScriptEngineOptions();
        Assert.Empty(o.References);
        Assert.Equal(["System", "System.Collections.Generic", "System.Linq", "System.Threading.Tasks"], o.Imports);
        Assert.Null(o.Cache);
        Assert.Null(o.CacheEntryOptions);
        Assert.Null(o.OnCacheError);
        Assert.False(o.EmitDebugInformation);
        Assert.Equal(TimeSpan.FromSeconds(1), o.CacheTimeout);
    }

    [Fact]
    public void Engine_can_be_constructed_without_options() => _ = new ScriptEngine();

    [Fact]
    public void Compilation_exception_message()
    {
        var ex = new ScriptCompilationException([new ScriptError(2, 8, "CS0103", "The name 'y' does not exist"), new ScriptError(3, 1, "CS1002", "; expected")]);
        Assert.Equal("The script has 2 compile error(s). First: CS0103 at line 2, column 8: The name 'y' does not exist", ex.Message);
        Assert.Equal(2, ex.Errors.Count);
    }

    [Fact]
    public void Mismatch_exception_message()
    {
        var ex = new ScriptCacheMismatchException("k", "A, X", "B, X", "C, X", "D, X");
        Assert.Equal("k", ex.CacheKey);
        Assert.Equal("The cache entry 'k' was compiled for context 'A, X' and result 'B, X', but the call asked for context 'C, X' and result 'D, X'.", ex.Message);
    }
}
