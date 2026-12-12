using Microsoft.CodeAnalysis.CSharp;

namespace ScriptBeam.Authoring.Tool;

/// <summary>
/// The settings of one run of the tool, read from the command line. Every path is full.
/// </summary>
internal sealed class ToolOptions
{
    /// <summary>The usage, written to standard error after every usage error, and to standard output on request.</summary>
    public static readonly string Usage = string.Join(
        Environment.NewLine,
        "Usage: ScriptBeam.Authoring.Tool --input <folder> --output <folder> --assembly <path> [--import <namespace>]... [--reference <path>]... [--no-default-imports]",
        "  --input               folder with the scripts written as .cs files; subfolders included",
        "  --output              folder for the generated .csx files; the same subfolders are created in it, and every other",
        "                        .csx file under it is deleted, so it must be a folder of its own",
        "  --assembly            compiled assembly of the project the .cs files belong to",
        "  --import              namespace the engine imports in addition to its defaults; may be repeated",
        "  --reference           assembly the engine references; may be repeated",
        "  --no-default-imports  the engine imports only the --import namespaces, not its defaults",
        "  --help, -h, -?        shows this text");

    private const string OwnFolder =
        "the output folder must be a folder of its own, because every .csx file under it that the run does not generate is deleted.";

    private static readonly string[] Help = ["--help", "-h", "-?"];

    private ToolOptions(string input, string output, string assembly, IReadOnlyList<string> imports, IReadOnlyList<string> references)
    {
        Input = input;
        Output = output;
        Assembly = assembly;
        Imports = imports;
        References = references;
    }

    /// <summary>The folder of the <c>.cs</c> files.</summary>
    public string Input { get; }

    /// <summary>The folder of the <c>.csx</c> files.</summary>
    public string Output { get; }

    /// <summary>The compiled assembly that holds the script classes.</summary>
    public string Assembly { get; }

    /// <summary>
    /// Every namespace the engine imports: its defaults, unless <c>--no-default-imports</c> is given, then the
    /// <c>--import</c> namespaces.
    /// </summary>
    public IReadOnlyList<string> Imports { get; }

    /// <summary>The assemblies the engine references.</summary>
    public IReadOnlyList<string> References { get; }

    /// <summary>
    /// Reads the command line. Returns the options; or the reason they are not usable; or neither when the usage
    /// was asked for.
    /// </summary>
    public static (ToolOptions? Options, string? Problem) Parse(IReadOnlyList<string> args)
    {
        string? input = null, output = null, assembly = null;
        var defaultImports = true;
        var imports = new List<string>();
        var references = new List<string>();
        for (var index = 0; index < args.Count; index++)
        {
            var option = args[index];
            if (Help.Contains(option, StringComparer.Ordinal))
            {
                return (null, null);
            }

            if (option == "--no-default-imports")
            {
                defaultImports = false;
                continue;
            }

            if (option is not ("--input" or "--output" or "--assembly" or "--import" or "--reference"))
            {
                return (null, $"Unexpected argument '{option}'.");
            }

            if (index + 1 >= args.Count || args[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                return (null, $"Missing value for the option '{option}'.");
            }

            var value = args[++index];
            if (option == "--import")
            {
                if (!IsNamespaceName(value))
                {
                    return (null, $"The value '{value}' of the option '--import' is not a namespace name.");
                }

                imports.Add(value);
                continue;
            }

            if (FullPath(value) is not { } path)
            {
                return (null, $"The value '{value}' of the option '{option}' is not a valid path.");
            }

            switch (option)
            {
                case "--reference":
                    references.Add(path);
                    break;
                case "--input" when input is null:
                    input = path;
                    break;
                case "--output" when output is null:
                    output = path;
                    break;
                case "--assembly" when assembly is null:
                    assembly = path;
                    break;
                default:
                    return (null, $"The option '{option}' is given more than once.");
            }
        }

        if (input is null || output is null || assembly is null)
        {
            return (null, "--input, --output and --assembly are all required.");
        }

        if (!Directory.Exists(input))
        {
            return (null, $"The input folder '{input}' does not exist.");
        }

        if (OutputProblem(input, output) is { } outputProblem)
        {
            return (null, outputProblem);
        }

        if (!File.Exists(assembly))
        {
            return (null, $"The assembly '{assembly}' does not exist: build the project of the scripts first.");
        }

        if (references.FirstOrDefault(reference => !File.Exists(reference)) is { } missing)
        {
            return (null, $"The reference '{missing}' does not exist.");
        }

        // The engine's default imports come first, then the configured ones, as in ScriptEngineOptions.Imports.
        var allImports = (defaultImports ? new ScriptEngineOptions().Imports : []).Concat(imports).Distinct(StringComparer.Ordinal).ToArray();
        return (new ToolOptions(input, output, assembly, allImports, references), null);
    }

    /// <summary>
    /// Why a folder cannot be the output folder, or null when it can: every <c>.csx</c> file under the output folder
    /// that the run does not generate is deleted, so it must not hold anything else that matters. The folders are
    /// compared as the file system resolves them, through links.
    /// </summary>
    private static string? OutputProblem(string input, string output)
    {
        if (File.Exists(output))
        {
            return $"The output folder '{output}' is a file.";
        }

        var resolvedOutput = Paths.Resolve(output);
        var resolvedInput = Paths.Resolve(input);
        if (Paths.Comparer.Equals(Path.GetPathRoot(resolvedOutput), resolvedOutput))
        {
            return $"The output folder '{output}' is the root of a drive or file system: {OwnFolder}";
        }

        if (Paths.IsSameOrInside(resolvedOutput, resolvedInput) || Paths.IsSameOrInside(resolvedInput, resolvedOutput))
        {
            return $"The output folder '{output}' must not be the input folder, be inside it or contain it: " +
                "every .csx file under the output folder that the run does not generate is deleted.";
        }

        if (Directory.Exists(output))
        {
            // Anywhere under the output folder, except through links, which the tool never goes into.
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            var marker = new DirectoryInfo(output).EnumerateFileSystemInfos("*", options)
                .FirstOrDefault(entry => Paths.Comparer.Equals(entry.Name, ".git") || (entry is FileInfo && IsSolutionOrProject(entry.Name)));
            if (marker is not null)
            {
                return $"The output folder '{output}' holds '{Path.GetRelativePath(output, marker.FullName).Replace('\\', '/')}': {OwnFolder}";
            }
        }

        return null;
    }

    private static bool IsSolutionOrProject(string name)
    {
        var extension = Path.GetExtension(name);
        return extension.Equals(".sln", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".slnx", StringComparison.OrdinalIgnoreCase)
            || extension.EndsWith("proj", StringComparison.OrdinalIgnoreCase);
    }

    // Identifiers separated by dots, as in a using directive.
    private static bool IsNamespaceName(string value) =>
        value.Split('.').All(part => SyntaxFacts.IsValidIdentifier(part) && SyntaxFacts.GetKeywordKind(part) == SyntaxKind.None);

    // The full path without a trailing separator, or null when the text is not a path.
    private static string? FullPath(string value)
    {
        try
        {
            return value.Length == 0 ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}
