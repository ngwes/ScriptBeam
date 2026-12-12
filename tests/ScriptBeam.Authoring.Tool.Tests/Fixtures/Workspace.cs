using System.Text;

namespace ScriptBeam.Authoring.Tool.Tests.Fixtures;

/// <summary>What one run of the tool returned and wrote.</summary>
public sealed record ToolResult(int ExitCode, string Output, string Error)
{
    /// <summary>The lines of the standard output.</summary>
    public string[] Lines => Output.Length == 0 ? [] : Output.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
}

/// <summary>
/// A folder of <c>.cs</c> scripts, an output folder, and the compiled assembly of the scripts, all in one temporary
/// folder; the tool runs on them in-process.
/// </summary>
public sealed class Workspace : IDisposable
{
    public static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly TempFolder root = new();

    public Workspace()
    {
        Directory.CreateDirectory(Input);
    }

    public string Root => root.Path;

    public string Input => Path.Combine(Root, "Scripts");

    public string Output => Path.Combine(Root, "out");

    public string Bin => Path.Combine(Root, "bin");

    public string AssemblyPath => Path.Combine(Bin, "Shop.Scripts.dll");

    /// <summary>Writes a script source under the input folder and returns its full path.</summary>
    public string Write(string relativePath, string text)
    {
        var path = Path.GetFullPath(Path.Combine(Input, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, Utf8);
        return path;
    }

    /// <summary>Writes a file under the output folder and returns its full path.</summary>
    public string WriteOutput(string relativePath, string text)
    {
        var path = Path.Combine(Output, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, Utf8);
        return path;
    }

    public string ReadOutput(string relativePath) => File.ReadAllText(Path.Combine(Output, relativePath), Utf8);

    /// <summary>Builds the assembly of the scripts with these classes.</summary>
    public Workspace Build(params ScriptClass[] classes) => Build([], classes);

    /// <summary>Builds the assembly of the scripts with these classes, referencing further assemblies.</summary>
    public Workspace Build(string[] references, params ScriptClass[] classes)
    {
        ShopAssemblies.BuildScripts(Bin, classes, references);
        return this;
    }

    /// <summary>Builds the assembly of the scripts with these classes and further source.</summary>
    public Workspace Build(string source, string[] references, params ScriptClass[] classes)
    {
        ShopAssemblies.BuildScripts(Bin, classes, references, source);
        return this;
    }

    /// <summary>Runs the tool on the workspace, with further arguments after the three required ones.</summary>
    public ToolResult Run(params string[] extra) =>
        RunWith(["--input", Input, "--output", Output, "--assembly", AssemblyPath, .. extra]);

    /// <summary>Runs the tool with exactly these arguments.</summary>
    public static ToolResult RunWith(params string[] args) => RunWith(args, beforeTemporaryWrite: null);

    /// <summary>Runs the tool on the workspace, calling a hook before each temporary file is written.</summary>
    public ToolResult RunFailing(Action<string> beforeTemporaryWrite) =>
        RunWith(["--input", Input, "--output", Output, "--assembly", AssemblyPath], beforeTemporaryWrite);

    private static ToolResult RunWith(string[] args, Action<string>? beforeTemporaryWrite)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = CommandLineTool.Run(args, output, error, beforeTemporaryWrite);
        return new ToolResult(exitCode, output.ToString(), error.ToString());
    }

    /// <summary>Every file under the output folder, by relative path, with its bytes.</summary>
    public SortedDictionary<string, byte[]> Snapshot()
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        if (Directory.Exists(Output))
        {
            foreach (var path in Directory.GetFiles(Output, "*", SearchOption.AllDirectories))
            {
                files[Path.GetRelativePath(Output, path).Replace('\\', '/')] = File.ReadAllBytes(path);
            }
        }

        return files;
    }

    /// <summary>Every folder under the output folder, by relative path.</summary>
    public string[] Folders() =>
        Directory.Exists(Output)
            ? Directory.GetDirectories(Output, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(Output, path).Replace('\\', '/'))
                .Order(StringComparer.Ordinal)
                .ToArray()
            : [];

    public void Dispose() => root.Dispose();
}
