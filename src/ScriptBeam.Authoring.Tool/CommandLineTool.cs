using System.Runtime.CompilerServices;
using System.Text;

namespace ScriptBeam.Authoring.Tool;

/// <summary>
/// The whole tool: reads the command line, generates a <c>.csx</c> script from every <c>.cs</c> file of the input
/// folder, and checks that each one compiles as the engine compiles it.
/// </summary>
/// <remarks>
/// Every problem is written to standard output as one line in the compiler's format,
/// <c>file(line,column): error CODE: message</c>, pointing at the <c>.cs</c> file. When any script has a problem,
/// nothing is written and nothing is deleted. Otherwise the <c>.csx</c> files of the output folder become exactly
/// those of this run: any other <c>.csx</c> file there is deleted, and files that are not <c>.csx</c> are not touched.
/// </remarks>
internal static class CommandLineTool
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    // File names compare as the file system usually does on the platform.
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Runs the tool.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="output">Receives the problems found and the progress lines.</param>
    /// <param name="error">Receives the usage errors.</param>
    /// <returns>0 when every script was generated and checked, 1 when at least one was not, 2 for a usage error.</returns>
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        var (options, problem) = ToolOptions.Parse(args);
        if (options is null && problem is null)
        {
            output.WriteLine(ToolOptions.Usage);
            return 0;
        }

        if (options is null)
        {
            return UsageError(error, problem!);
        }

        var (scripts, loadProblem) = Generate(options, output);
        if (scripts is null)
        {
            return loadProblem is null ? 1 : UsageError(error, loadProblem);
        }

        Write(options.Output, scripts, output);
        return 0;
    }

    /// <summary>
    /// Generates and checks every script. Returns the scripts when all of them are good; null and no problem when
    /// one is not; null and a problem when a file of the command line could not be loaded.
    /// </summary>
    // Not inlined, so that nothing of the load context outlives the call and it can be collected.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (List<GeneratedScript>? Scripts, string? Problem) Generate(ToolOptions options, TextWriter output)
    {
        var (checker, problem) = ScriptChecker.Open(options.Assembly, options.References, options.Imports);
        if (checker is null)
        {
            return (null, problem);
        }

        using (checker)
        {
            var sources = Directory.EnumerateFiles(options.Input, "*", SearchOption.AllDirectories)
                .Where(path => PathComparer.Equals(Path.GetExtension(path), ".cs"))
                .Select(path => (Path: path, Relative: Path.GetRelativePath(options.Input, path).Replace('\\', '/')))
                .OrderBy(source => source.Relative, StringComparer.Ordinal)
                .ToList();

            var failed = 0;
            var scripts = new List<GeneratedScript>();
            foreach (var (path, relative) in sources)
            {
                var target = Path.ChangeExtension(relative, ".csx");
                if (Generate(checker, path, relative, target, output) is { } text)
                {
                    scripts.Add(new GeneratedScript(relative, target, text));
                }
                else
                {
                    failed++;
                }
            }

            if (failed > 0)
            {
                output.WriteLine($"{sources.Count} script(s): {failed} failed. Nothing was written to '{options.Output}'.");
                return (null, null);
            }

            return (scripts, null);
        }
    }

    /// <summary>Generates and checks one script. Returns its text, or null after writing its problems.</summary>
    private static string? Generate(ScriptChecker checker, string path, string relative, string target, TextWriter output)
    {
        ScriptFile? script;
        IReadOnlyList<Problem> problems;
        try
        {
            (script, problems) = ScriptFile.Read(path, relative);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            output.WriteLine($"{path}: error: The file could not be read: {exception.Message}");
            return null;
        }

        foreach (var problem in problems)
        {
            Report(output, path, problem.Line, problem.Column, problem.Code, problem.Message);
        }

        if (script is null)
        {
            return null;
        }

        if (checker.TypesOf(script.ClassName, out var typeProblem) is not { } types)
        {
            Report(output, path, script.ClassLine, script.ClassColumn, "SBT007", typeProblem!);
            return null;
        }

        // The engine refuses these types before it compiles anything.
        var hidden = new[] { ("context", types.Context), ("result", types.Result) }.Where(type => !type.Item2.IsVisible).ToList();
        foreach (var (role, type) in hidden)
        {
            Report(output, path, script.ClassLine, script.ClassColumn, "SBT008",
                $"The {role} type '{type}' is not visible outside its assembly, so the engine cannot run the script: " +
                "make it and the types it is built from public");
        }

        if (hidden.Count > 0)
        {
            return null;
        }

        var errors = checker.Check(script.Text, types.Context, types.Result);
        foreach (var error in errors)
        {
            var (line, column) = script.ToSource(error.Line, error.Column);
            Report(output, path, line, column, error.Id,
                $"{error.Message} [the generated script does not compile: {target}, line {error.Line}]");
        }

        return errors.Count == 0 ? script.Text : null;
    }

    /// <summary>
    /// Makes the <c>.csx</c> files of the output folder those of this run: removes the others, then writes each
    /// script whose content differs from the file on disk. The output folder exists afterwards, even with no script.
    /// </summary>
    private static void Write(string outputFolder, List<GeneratedScript> scripts, TextWriter output)
    {
        var removed = 0;
        if (!Directory.Exists(outputFolder))
        {
            Directory.CreateDirectory(outputFolder);
        }
        else
        {
            var current = scripts.Select(script => FullPath(outputFolder, script.Target)).ToHashSet(PathComparer);
            var stale = Directory.EnumerateFiles(outputFolder, "*", SearchOption.AllDirectories)
                .Where(path => PathComparer.Equals(Path.GetExtension(path), ".csx") && !current.Contains(path))
                .Select(path => (Path: path, Relative: Path.GetRelativePath(outputFolder, path).Replace('\\', '/')))
                .OrderBy(file => file.Relative, StringComparer.Ordinal)
                .ToList();
            foreach (var (path, relative) in stale)
            {
                File.Delete(path);
                removed++;
                output.WriteLine($"{relative} (removed: no .cs file generates it)");

                // Folders left empty by the removal go too, up to but not including the output folder.
                for (var folder = Path.GetDirectoryName(path);
                     folder is not null && !PathComparer.Equals(folder, outputFolder) && !Directory.EnumerateFileSystemEntries(folder).Any();
                     folder = Path.GetDirectoryName(folder))
                {
                    Directory.Delete(folder);
                }
            }
        }

        foreach (var script in scripts)
        {
            var path = FullPath(outputFolder, script.Target);
            var bytes = Utf8.GetBytes(script.Text);
            var unchanged = File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes);
            if (!unchanged)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, bytes);
            }

            output.WriteLine($"{script.Source} -> {script.Target} ({(unchanged ? "unchanged" : "written")})");
        }

        output.WriteLine($"{scripts.Count} script(s) generated and checked" + (removed > 0 ? $", {removed} removed." : "."));
    }

    // The full path of a file of the output folder, with the separators of the platform.
    private static string FullPath(string outputFolder, string target) => Path.GetFullPath(Path.Combine(outputFolder, target));

    private static void Report(TextWriter output, string path, int line, int column, string code, string message) =>
        output.WriteLine($"{path}({line},{column}): error {code}: {message}");

    private static int UsageError(TextWriter error, string problem)
    {
        error.WriteLine(problem);
        error.WriteLine();
        error.WriteLine(ToolOptions.Usage);
        return 2;
    }

    /// <summary>A script ready to be written.</summary>
    /// <param name="Source">The path of the <c>.cs</c> file, relative to the input folder, with <c>/</c>.</param>
    /// <param name="Target">The path of the <c>.csx</c> file, relative to the output folder, with <c>/</c>.</param>
    /// <param name="Text">The text of the script.</param>
    private sealed record GeneratedScript(string Source, string Target, string Text);
}
