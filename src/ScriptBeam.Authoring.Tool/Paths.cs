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

    /// <summary>
    /// The path that a full path leads to on the file system: without the <c>\\?\</c> prefix, and with every link
    /// along it, at any level, replaced by the folder or file it finally points at. The part of the path that does not
    /// exist is kept as it is.
    /// </summary>
    /// <param name="path">A full path.</param>
    public static string Resolve(string path) => Resolve(path, depth: 0);

    private static string Resolve(string path, int depth)
    {
        path = WithoutLongPathPrefix(path);
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root))
        {
            return path;
        }

        var parts = path[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        var current = root;
        for (var index = 0; index < parts.Length; index++)
        {
            var next = Path.Combine(current, parts[index]);
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(next);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Not there, or not readable: the rest of the path is taken as it is written.
                return Path.Combine([current, .. parts[index..]]);
            }

            // A chain of links that does not end, or a link that points at itself, is left as it is.
            if ((attributes & FileAttributes.ReparsePoint) != 0 && depth < 64)
            {
                FileSystemInfo link = (attributes & FileAttributes.Directory) != 0 ? new DirectoryInfo(next) : new FileInfo(next);
                try
                {
                    if (link.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                    {
                        next = Resolve(Path.TrimEndingDirectorySeparator(target.FullName), depth + 1);
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Kept as it is.
                }
            }

            current = next;
        }

        return current;
    }

    // \\?\C:\folder is C:\folder, and \\?\UNC\server\share is \\server\share; the same with \\.\.
    private static string WithoutLongPathPrefix(string path)
    {
        if (!OperatingSystem.IsWindows() || !(path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal)))
        {
            return path;
        }

        return path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + path[8..] : path[4..];
    }
}
