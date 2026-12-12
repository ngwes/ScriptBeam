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

    /// <summary>Runs <c>dotnet</c> with these arguments in a folder, and waits for it to end.</summary>
    public static CommandResult Run(string workingFolder, params string[] arguments)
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

        // The test host runs inside a build of its own; none of the settings of that build may reach this one.
        foreach (var name in Environment.GetEnvironmentVariables().Keys.Cast<string>())
        {
            if (name.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("NUGET_", StringComparison.OrdinalIgnoreCase)
                || name.Equals("DOTNET_HOST_PATH", StringComparison.OrdinalIgnoreCase))
            {
                start.Environment.Remove(name);
            }
        }

        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";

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
