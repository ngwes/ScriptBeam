using System.Diagnostics;
using System.Text;

namespace ScriptBeam.Authoring.Package.Tests.Fixtures;

/// <summary>What one run of the <c>dotnet</c> command returned and printed.</summary>
public sealed record CommandResult(string Command, int ExitCode, string Output)
{
    /// <summary>The lines printed, standard output and standard error together.</summary>
    public string[] Lines => Output.ReplaceLineEndings("\n").Split('\n');

    /// <summary>Fails, showing everything printed, unless the command ended with this exit code.</summary>
    public void AssertExitCode(int expected) => Assert.True(ExitCode == expected, $"Expected exit code {expected}. {this}");

    /// <summary>Fails, showing everything printed, unless the command failed.</summary>
    public void AssertFailed() => Assert.True(ExitCode != 0, $"Expected a failure. {this}");

    /// <summary>Fails, showing everything printed, unless a line printed matches.</summary>
    public void AssertLine(Func<string, bool> match) => Assert.True(Lines.Any(match), $"No line printed is as expected. {this}");

    /// <summary>The command and everything it printed, for the message of a failed assertion.</summary>
    public override string ToString() => $"{Command} exited with code {ExitCode}:{Environment.NewLine}{Output}";
}

/// <summary>Runs the <c>dotnet</c> command in a separate process.</summary>
public static class DotNet
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    /// <summary>The <c>dotnet</c> host that runs the tests, or the one on the path.</summary>
    public static string Host { get; } = FindHost();

    /// <summary>
    /// Runs <c>dotnet</c> on a test solution, in an environment cleared of the settings of the build that runs the
    /// tests (see <see cref="Isolate"/>), and waits for it to end.
    /// </summary>
    public static CommandResult Run(string workingFolder, params string[] arguments) => Run(workingFolder, isolated: true, arguments);

    /// <summary>Runs <c>dotnet</c> on the repository, in the environment of the tests as it is, and waits for it to end.</summary>
    public static CommandResult RunInRepository(string workingFolder, params string[] arguments) => Run(workingFolder, isolated: false, arguments);

    /// <summary>
    /// Clears an environment of what would make a build of a test solution depend on the machine or on the build
    /// that runs the tests: the MSBuild, test platform and NuGet variables, and the dotnet host of that build. Adds
    /// settings that keep the output plain, in English, and leave no build server running.
    /// </summary>
    public static void Isolate(IDictionary<string, string?> environment)
    {
        foreach (var name in environment.Keys.ToList())
        {
            if (name.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("NUGET_", StringComparison.OrdinalIgnoreCase)
                || name.Equals("DOTNET_HOST_PATH", StringComparison.OrdinalIgnoreCase))
            {
                environment.Remove(name);
            }
        }

        environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        environment["DOTNET_NOLOGO"] = "1";
        environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
        environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        environment["MSBUILDDISABLENODEREUSE"] = "1";
    }

    /// <summary>How <c>dotnet</c> is started: isolated for a test solution, in the environment of the tests for the repository.</summary>
    public static ProcessStartInfo StartInfo(string workingFolder, bool isolated, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(Host)
        {
            WorkingDirectory = workingFolder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        if (isolated)
        {
            Isolate(start.Environment);
        }

        return start;
    }

    private static CommandResult Run(string workingFolder, bool isolated, string[] arguments)
    {
        var start = StartInfo(workingFolder, isolated, arguments);

        var output = new StringBuilder();
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, line) => Append(output, line.Data);
        process.ErrorDataReceived += (_, line) => Append(output, line.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (!process.WaitForExit(Timeout))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"dotnet {string.Join(' ', arguments)} did not end within {Timeout}:{Environment.NewLine}{output}");
        }

        // Waits for the end of the redirected output.
        process.WaitForExit();
        lock (output)
        {
            return new CommandResult($"dotnet {string.Join(' ', arguments)}", process.ExitCode, output.ToString());
        }
    }

    private static void Append(StringBuilder output, string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (output)
        {
            output.AppendLine(line);
        }
    }

    private static string FindHost()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return !string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet";
    }
}
