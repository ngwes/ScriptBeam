using System.Text;

namespace ScriptBeam.Authoring.Tool;

/// <summary>A script ready to be written.</summary>
/// <param name="Source">The path of the <c>.cs</c> file, relative to the input folder, with <c>/</c>.</param>
/// <param name="Target">The path of the <c>.csx</c> file, relative to the output folder, with <c>/</c>.</param>
/// <param name="Text">The text of the script.</param>
internal sealed record GeneratedScript(string Source, string Target, string Text);

/// <summary>
/// Makes the <c>.csx</c> files of the output folder exactly the scripts of a run, as safely as the file system
/// allows.
/// </summary>
/// <remarks>
/// <para>
/// Everything that can be checked is checked before the disk is touched. Then every script that changes is written
/// to a temporary file beside its target; only when all are written are they moved over their targets; the
/// <c>.csx</c> files that no script generates are deleted last, with the folders this leaves empty. A failure before
/// the moves removes the temporary files and the folders created for them, and leaves the output folder as it was.
/// </para>
/// <para>
/// Links (symbolic links, junctions and other reparse points) are never followed, written through or removed.
/// Files that are not <c>.csx</c> are never touched.
/// </para>
/// </remarks>
internal sealed class OutputFolder
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string root;
    private readonly Action<string>? beforeTemporaryWrite;

    /// <param name="root">The full path of the output folder, which may not exist yet.</param>
    /// <param name="beforeTemporaryWrite">Called with the path of each temporary file before it is written.</param>
    public OutputFolder(string root, Action<string>? beforeTemporaryWrite = null)
    {
        this.root = root;
        this.beforeTemporaryWrite = beforeTemporaryWrite;
    }

    /// <summary>Writes the scripts and removes the other <c>.csx</c> files. Returns the exit code of the run.</summary>
    public int Update(IReadOnlyList<GeneratedScript> scripts, TextWriter output)
    {
        var plans = scripts.Select(PlanFor).ToList();
        var current = plans.Select(plan => plan.Path).ToHashSet(Paths.Comparer);
        var stale = Directory.Exists(root)
            ? CsxFiles(new DirectoryInfo(root)).Where(file => !current.Contains(file.FullName)).OrderBy(file => Relative(file.FullName), StringComparer.Ordinal).ToList()
            : [];

        var problems = plans.Where(plan => plan.Changed).SelectMany(Problems)
            .Concat(stale.Where(file => file.IsReadOnly).Select(file => (file.FullName, "This file is read-only, so it cannot be removed")))
            .ToList();
        if (problems.Count > 0)
        {
            foreach (var (path, message) in problems)
            {
                output.WriteLine($"{path}: error: {message}");
            }

            return NothingWritten(scripts.Count, output);
        }

        var created = new List<string>();
        var staged = new List<(ScriptPlan Plan, string Temporary)>();
        try
        {
            CreateFolders(root, created);
            foreach (var plan in plans.Where(plan => plan.Changed))
            {
                CreateFolders(Path.GetDirectoryName(plan.Path)!, created);
                var path = $"{plan.Path}.{Guid.NewGuid():N}.tmp";
                beforeTemporaryWrite?.Invoke(path);
                staged.Add((plan, path));
                File.WriteAllBytes(path, plan.Bytes);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            foreach (var (_, path) in staged)
            {
                TryDelete(path);
            }

            for (var index = created.Count - 1; index >= 0; index--)
            {
                TryDeleteEmptyFolder(created[index]);
            }

            output.WriteLine($"{root}: error: The output folder could not be updated: {exception.Message}");
            return NothingWritten(scripts.Count, output);
        }

        var moved = 0;
        try
        {
            foreach (var (plan, path) in staged)
            {
                if (plan.Existing is { } existing && !string.Equals(existing, plan.Path, StringComparison.Ordinal))
                {
                    // The name differs only in case: the file goes, so that the script takes the new name.
                    File.Delete(existing);
                }

                File.Move(path, plan.Path, overwrite: true);
                moved++;
            }

            foreach (var file in stale)
            {
                file.Delete();
                RemoveEmptyFolders(file.Directory!);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            foreach (var (_, path) in staged.Skip(moved))
            {
                TryDelete(path);
            }

            output.WriteLine($"{root}: error: The output folder could not be updated: {exception.Message}");
            output.WriteLine($"The output folder '{root}' was only partly updated: fix the problem, then run the tool again.");
            return 1;
        }

        foreach (var file in stale)
        {
            output.WriteLine($"{Relative(file.FullName)} (removed: no .cs file generates it)");
        }

        foreach (var plan in plans)
        {
            output.WriteLine($"{plan.Script.Source} -> {plan.Script.Target} ({(plan.Changed ? "written" : "unchanged")})");
        }

        output.WriteLine($"{scripts.Count} script(s) generated and checked" + (stale.Count > 0 ? $", {stale.Count} removed." : "."));
        return 0;
    }

    private int NothingWritten(int count, TextWriter output)
    {
        output.WriteLine($"{count} script(s) generated and checked, but the output folder cannot be updated. Nothing was written to '{root}'.");
        return 1;
    }

    /// <summary>What writing a script means for its target: whether it changes, and the file there now.</summary>
    private ScriptPlan PlanFor(GeneratedScript script)
    {
        var path = Path.GetFullPath(Path.Combine(root, script.Target));
        var bytes = Utf8.GetBytes(script.Text);
        var existing = ExistingFile(path);
        var changed = existing is null
            || !string.Equals(existing, path, StringComparison.Ordinal)
            || !File.ReadAllBytes(existing).AsSpan().SequenceEqual(bytes);
        return new ScriptPlan(script, path, bytes, existing, changed);
    }

    /// <summary>Why a script cannot be written to its target, found without touching the disk.</summary>
    private IEnumerable<(string Path, string Message)> Problems(ScriptPlan plan)
    {
        // The folders between the output folder and the target, from the outside in.
        var folders = new List<string>();
        for (var folder = Path.GetDirectoryName(plan.Path); folder is not null && !Paths.Comparer.Equals(folder, root); folder = Path.GetDirectoryName(folder))
        {
            folders.Insert(0, folder);
        }

        foreach (var folder in folders)
        {
            if (File.Exists(folder))
            {
                yield return (folder, $"A folder is needed here for '{plan.Script.Target}', but this is a file");
                yield break;
            }

            var info = new DirectoryInfo(folder);
            if (!info.Exists)
            {
                break;
            }

            if (Paths.IsLink(info))
            {
                yield return (folder, "This folder is a link: the tool does not write through links");
                yield break;
            }
        }

        if (Directory.Exists(plan.Path))
        {
            yield return (plan.Path, "The script goes here, but this is a folder");
        }
        else if (plan.Existing is { } existing)
        {
            var file = new FileInfo(existing);
            if (Paths.IsLink(file))
            {
                yield return (existing, "This file is a link: the tool does not write through links");
            }
            else if (file.IsReadOnly)
            {
                yield return (existing, "This file is read-only, so the script cannot be written");
            }
        }
    }

    /// <summary>The <c>.csx</c> files under a folder, without going into links.</summary>
    private static IEnumerable<FileInfo> CsxFiles(DirectoryInfo folder)
    {
        foreach (var entry in folder.EnumerateFileSystemInfos())
        {
            if (Paths.IsLink(entry))
            {
                continue;
            }

            if (entry is DirectoryInfo subfolder)
            {
                foreach (var file in CsxFiles(subfolder))
                {
                    yield return file;
                }
            }
            else if (entry is FileInfo file && Paths.Comparer.Equals(file.Extension, ".csx"))
            {
                yield return file;
            }
        }
    }

    /// <summary>The path of the file at a path, with the case of its name on disk; null when there is no file.</summary>
    private static string? ExistingFile(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var name = Path.GetFileName(path);
        var files = new DirectoryInfo(Path.GetDirectoryName(path)!).EnumerateFiles().ToList();
        var match = files.FirstOrDefault(file => string.Equals(file.Name, name, StringComparison.Ordinal))
            ?? files.FirstOrDefault(file => Paths.Comparer.Equals(file.Name, name));
        return match?.FullName ?? path;
    }

    // Creates a folder and the missing folders above it, and notes each one created, from the outside in.
    private static void CreateFolders(string folder, List<string> created)
    {
        if (Directory.Exists(folder))
        {
            return;
        }

        if (Path.GetDirectoryName(folder) is { } parent)
        {
            CreateFolders(parent, created);
        }

        Directory.CreateDirectory(folder);
        created.Add(folder);
    }

    // Folders left empty by a removal go too, up to but not including the output folder. Links are never removed.
    private void RemoveEmptyFolders(DirectoryInfo folder)
    {
        for (var info = folder;
             info is not null && !Paths.Comparer.Equals(info.FullName, root) && !Paths.IsLink(info) && !info.EnumerateFileSystemInfos().Any();
             info = info.Parent)
        {
            info.Delete();
        }
    }

    private string Relative(string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Left behind: its name does not end with .csx, so no later run takes it for a script.
        }
    }

    private static void TryDeleteEmptyFolder(string folder)
    {
        try
        {
            if (!Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Left behind, empty.
        }
    }

    /// <summary>How one script is written.</summary>
    /// <param name="Script">The script.</param>
    /// <param name="Path">The full path of its target.</param>
    /// <param name="Bytes">Its content, as written.</param>
    /// <param name="Existing">The file at the target now, with the case of its name on disk, or null.</param>
    /// <param name="Changed">Whether the target must be written.</param>
    private sealed record ScriptPlan(GeneratedScript Script, string Path, byte[] Bytes, string? Existing, bool Changed);
}
