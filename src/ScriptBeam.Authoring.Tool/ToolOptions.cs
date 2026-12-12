namespace ScriptBeam.Authoring.Tool;

/// <summary>
/// The settings of one run of the tool, read from the command line. Every path is full.
/// </summary>
internal sealed class ToolOptions
{
    /// <summary>The usage, written to standard error after every usage error.</summary>
    public static readonly string Usage = string.Join(
        Environment.NewLine,
        "Usage: ScriptBeam.Authoring.Tool --input <folder> --output <folder> --assembly <path> [--import <namespace>]... [--reference <path>]...",
        "  --input      folder with the scripts written as .cs files; subfolders included",
        "  --output     folder for the generated .csx files; the same subfolders are created in it",
        "  --assembly   compiled assembly of the project the .cs files belong to",
        "  --import     namespace the engine imports in addition to its defaults; may be repeated",
        "  --reference  assembly the engine references; may be repeated");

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

    /// <summary>The namespaces the engine imports in addition to its defaults.</summary>
    public IReadOnlyList<string> Imports { get; }

    /// <summary>The assemblies the engine references.</summary>
    public IReadOnlyList<string> References { get; }

    /// <summary>Reads the command line. Returns the options, or the reason they are not usable.</summary>
    public static (ToolOptions? Options, string? Problem) Parse(IReadOnlyList<string> args)
    {
        string? input = null, output = null, assembly = null;
        var imports = new List<string>();
        var references = new List<string>();
        for (var index = 0; index < args.Count; index++)
        {
            var option = args[index];
            if (option is not ("--input" or "--output" or "--assembly" or "--import" or "--reference"))
            {
                return (null, $"Unexpected argument '{option}'.");
            }

            if (index + 1 >= args.Count)
            {
                return (null, $"The option '{option}' needs a value.");
            }

            var value = args[++index];
            if (option == "--import")
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    return (null, $"The value '{value}' of the option '--import' is not a namespace.");
                }

                imports.Add(value.Trim());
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

        if (!File.Exists(assembly))
        {
            return (null, $"The assembly '{assembly}' does not exist: build the project of the scripts first.");
        }

        if (references.FirstOrDefault(reference => !File.Exists(reference)) is { } missing)
        {
            return (null, $"The reference '{missing}' does not exist.");
        }

        return (new ToolOptions(input, output, assembly, imports, references), null);
    }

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
