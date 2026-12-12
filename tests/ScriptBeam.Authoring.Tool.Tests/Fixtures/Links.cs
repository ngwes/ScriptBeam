using System.Diagnostics;

namespace ScriptBeam.Authoring.Tool.Tests.Fixtures;

/// <summary>Links on the file system, made the way that needs no privilege.</summary>
public static class Links
{
    /// <summary>
    /// Makes a link to a folder: a junction on Windows, a symbolic link elsewhere. Neither needs a privilege, so a
    /// failure fails the test.
    /// </summary>
    public static void LinkFolder(string link, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        using var process = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"The junction '{link}' could not be made: {output}");
        }
    }

    /// <summary>
    /// Whether a symbolic link to a file can be made here: on Windows, that needs a privilege or the developer mode.
    /// </summary>
    public static readonly Lazy<bool> CanLinkFiles = new(() =>
    {
        using var folder = new TempFolder();
        var target = Path.Combine(folder.Path, "target.txt");
        File.WriteAllText(target, "");
        try
        {
            File.CreateSymbolicLink(Path.Combine(folder.Path, "link.txt"), target);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    });

    /// <summary>Whether the file system of the temporary folder tells names apart that differ only in case.</summary>
    public static readonly Lazy<bool> CaseSensitive = new(() =>
    {
        using var folder = new TempFolder();
        File.WriteAllText(Path.Combine(folder.Path, "name.txt"), "");
        return !File.Exists(Path.Combine(folder.Path, "NAME.txt"));
    });
}

/// <summary>A test that runs only where a symbolic link to a file can be made; elsewhere it is reported as skipped.</summary>
public sealed class FactWhenFileLinksCanBeMadeAttribute : FactAttribute
{
    public FactWhenFileLinksCanBeMadeAttribute()
    {
        if (!Links.CanLinkFiles.Value)
        {
            Skip = "Not run: a symbolic link to a file cannot be made here (on Windows, it needs a privilege or the developer mode).";
        }
    }
}

/// <summary>A test that runs only on Windows; elsewhere it is reported as skipped.</summary>
public sealed class FactOnWindowsAttribute : FactAttribute
{
    public FactOnWindowsAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Not run: it needs Windows.";
        }
    }
}

/// <summary>
/// A test that runs only where the file system of the temporary folder ignores case in names; elsewhere it is
/// reported as skipped.
/// </summary>
public sealed class FactOnCaseInsensitiveFileSystemAttribute : FactAttribute
{
    public FactOnCaseInsensitiveFileSystemAttribute()
    {
        if (Links.CaseSensitive.Value)
        {
            Skip = "Not run: the file system here tells apart names that differ only in case.";
        }
    }
}
