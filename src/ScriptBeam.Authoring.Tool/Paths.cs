namespace ScriptBeam.Authoring.Tool;

/// <summary>Comparisons of full paths, with the case sensitivity the file system usually has on the platform.</summary>
internal static class Paths
{
    /// <summary>Compares file and folder names.</summary>
    public static readonly StringComparer Comparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>The comparison that <see cref="Comparer"/> makes.</summary>
    public static readonly StringComparison Comparison =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>Whether a full path is a folder or the path of something inside it.</summary>
    /// <param name="path">A full path, without a trailing separator unless it is a root.</param>
    /// <param name="folder">A full path, without a trailing separator unless it is a root.</param>
    public static bool IsSameOrInside(string path, string folder)
    {
        if (Comparer.Equals(path, folder))
        {
            return true;
        }

        var prefix = Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, Comparison);
    }

    /// <summary>Whether a file or folder is a symbolic link, a junction or another reparse point.</summary>
    public static bool IsLink(FileSystemInfo entry) => (entry.Attributes & FileAttributes.ReparsePoint) != 0;
}
