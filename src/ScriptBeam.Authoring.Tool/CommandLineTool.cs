using System.Runtime.CompilerServices;
using System.Security;

namespace ScriptBeam.Authoring.Tool;

/// <summary>
/// The whole tool: reads the command line, generates a <c>.csx</c> script from every <c>.cs</c> file of the input
/// folder, and checks that each one compiles as the engine compiles it.
/// </summary>
/// <remarks>
/// Every problem is written to standard output as one line in the compiler's format,
/// <c>file(line,column): error CODE: message</c>, pointing at the <c>.cs</c> file; <c>assembly: error CODE: message</c>
/// for a problem of the assembly of the scripts; or <c>path: error: message</c> for a file that could not be read or
/// written. When any script has a problem, nothing is written and nothing is
/// deleted. Otherwise the <c>.csx</c> files of the output folder become exactly those of this run (see
/// <see cref="OutputFolder"/>). A failure of the file system is one error line, never a stack trace.
/// </remarks>
internal static class CommandLineTool
{
    /// <summary>Runs the tool.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="output">Receives the problems found and the progress lines.</param>
    /// <param name="error">Receives the usage errors.</param>
    /// <returns>
    /// 0 when every script was generated and checked, or the usage was asked for; 1 when a script has a problem or
    /// the work failed; 2 for a problem with the arguments.
    /// </returns>
    public static int Run(string[] args, TextWriter output, TextWriter error) => Run(args, output, error, beforeTemporaryWrite: null);

    /// <summary>Runs the tool, calling a hook before each temporary file of the output folder is written.</summary>
    internal static int Run(string[] args, TextWriter output, TextWriter error, Action<string>? beforeTemporaryWrite)
    {
        try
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

            return new OutputFolder(options.Output, beforeTemporaryWrite).Update(scripts, output);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
        {
            output.WriteLine($"ScriptBeam.Authoring.Tool: error: {exception.Message}");
            return 1;
        }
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
            List<(string Path, string Relative)> sources;
            try
            {
                sources = Directory.EnumerateFiles(options.Input, "*", SearchOption.AllDirectories)
                    .Where(path => Paths.Comparer.Equals(Path.GetExtension(path), ".cs"))
                    .Select(path => (Path: path, Relative: Path.GetRelativePath(options.Input, path).Replace('\\', '/')))
                    .OrderBy(source => source.Relative, StringComparer.Ordinal)
                    .ToList();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                output.WriteLine($"{options.Input}: error: The input folder could not be read: {exception.Message}");
                output.WriteLine($"Nothing was written to '{options.Output}'.");
                return (null, null);
            }

            var failed = 0;
            var scripts = new List<GeneratedScript>();
            var used = new List<(Type Context, Type Result)>();
            foreach (var (path, relative) in sources)
            {
                var target = Path.ChangeExtension(relative, ".csx");
                var (text, types) = Generate(checker, path, relative, target, output);
                if (types is { } found)
                {
                    used.Add(found);
                }

                if (text is not null)
                {
                    scripts.Add(new GeneratedScript(relative, target, text));
                }
                else
                {
                    failed++;
                }
            }

            var unseen = checker.UnseenTypes(used);
            foreach (var name in unseen)
            {
                output.WriteLine(
                    $"{options.Assembly}: error SBT013: '{checker.AssemblyFileName}' declares the type '{name}' outside any namespace, " +
                    "and it is not a script class: a script cannot see it, so a name that means this type in a class could mean " +
                    "another type in the script. Move it to an assembly the engine references");
            }

            if (failed > 0 || unseen.Count > 0)
            {
                var assemblyProblems = unseen.Count switch
                {
                    0 => "",
                    1 => $", and 1 problem with '{checker.AssemblyFileName}'",
                    _ => $", and {unseen.Count} problems with '{checker.AssemblyFileName}'",
                };
                output.WriteLine($"{sources.Count} script(s): {failed} failed{assemblyProblems}. Nothing was written to '{options.Output}'.");
                return (null, null);
            }

            return (scripts, null);
        }
    }

    /// <summary>
    /// Generates and checks one script. Returns its text, or null after writing its problems; and its context and
    /// result types when they were found.
    /// </summary>
    private static (string? Text, (Type Context, Type Result)? Types) Generate(ScriptChecker checker, string path, string relative, string target, TextWriter output)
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
            return (null, null);
        }

        foreach (var problem in problems)
        {
            Report(output, path, problem.Line, problem.Column, problem.Code, problem.Message);
        }

        if (script is null)
        {
            return (null, null);
        }

        if (checker.TypesOf(script.ClassName, out var typeProblem) is not { } types)
        {
            Report(output, path, script.ClassLine, script.ClassColumn, "SBT007", typeProblem!);
            return (null, null);
        }

        return (Check(checker, script, types, path, target, output), types);
    }

    /// <summary>Checks the types and the compilation of one script. Returns its text, or null after writing its problems.</summary>
    private static string? Check(ScriptChecker checker, ScriptFile script, (Type Context, Type Result) types, string path, string target, TextWriter output)
    {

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

    private static void Report(TextWriter output, string path, int line, int column, string code, string message) =>
        output.WriteLine($"{path}({line},{column}): error {code}: {message}");

    private static int UsageError(TextWriter error, string problem)
    {
        error.WriteLine(problem);
        error.WriteLine();
        error.WriteLine(ToolOptions.Usage);
        return 2;
    }
}
