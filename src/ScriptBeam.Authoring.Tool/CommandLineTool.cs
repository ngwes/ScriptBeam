namespace ScriptBeam.Authoring.Tool;

/// <summary>
/// The whole tool: reads the command line, generates the <c>.csx</c> scripts and checks them.
/// </summary>
internal static class CommandLineTool
{
    /// <summary>Runs the tool.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="output">Receives the problems found and the progress lines.</param>
    /// <param name="error">Receives the usage errors.</param>
    /// <returns>0 when every script was generated and checked, 1 when at least one was not, 2 for a usage error.</returns>
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        var (options, problem) = ToolOptions.Parse(args);
        if (options is null)
        {
            return UsageError(error, problem!);
        }

        throw new NotImplementedException();
    }

    private static int UsageError(TextWriter error, string problem)
    {
        error.WriteLine(problem);
        error.WriteLine();
        error.WriteLine(ToolOptions.Usage);
        return 2;
    }
}
