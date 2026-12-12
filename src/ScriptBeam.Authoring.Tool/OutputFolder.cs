using System.Text;
using System.Text.RegularExpressions;

namespace ScriptBeam.Authoring.Tool;

/// <summary>A script ready to be written.</summary>
/// <param name="Source">The path of the <c>.cs</c> file, relative to the input folder, with <c>/</c>.</param>
/// <param name="Target">The path of the <c>.csx</c> file, relative to the output folder, with <c>/</c>.</param>
/// <param name="Text">The text of the script.</param>
internal sealed record GeneratedScript(string Source, string Target, string Text);

/// <summary>A step of the update of the output folder that changes the disk.</summary>
internal enum OutputStep
{
    /// <summary>A script is written to a temporary file beside its target.</summary>
    WriteTemporary,

    /// <summary>A script is put in place of its target.</summary>
    Replace,

    /// <summary>A <c>.csx</c> file that no script generates is set aside, to be deleted at the end.</summary>
    Remove,
}

/// <summary>
/// Makes the <c>.csx</c> files of the output folder exactly the scripts of a run, all or nothing.
/// </summary>
/// <remarks>
/// <para>
/// Everything that can be checked is checked before the disk is touched: among others, that every file to replace or
/// to remove can be opened for writing, which finds files that are read-only, locked or denied. Then every script
/// that changes is written to a temporary file beside its target. Then each target is replaced: the file there now
/// is renamed to a backup beside it, and the temporary file takes its place; the <c>.csx</c> files that no script
/// generates are renamed to backups the same way. When any of these steps fails, the backups are put back and the
/// new files removed, so that the output folder is as it was. Only when every step has succeeded are the backups
/// deleted, with the folders the removals leave empty.
/// </para>
/// <para>
/// Temporary files and backups are named <c>name.csx.&lt;32 hexadecimal digits&gt;.tmp</c> and <c>.bak</c>. Those left
/// by a run that was stopped are removed by the next run that gets to write. Links (symbolic links, junctions and
/// other reparse points) are never followed, written through or removed. Files that are not <c>.csx</c> files, or
/// such leftovers, are never touched.
/// </para>
/// </remarks>
internal sealed partial class OutputFolder
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string root;
    private readonly Action<OutputStep, string>? hook;
    private readonly StringComparer names;

    /// <param name="root">The full path of the output folder, which may not exist yet.</param>
    /// <param name="hook">Called with each step and its path before the step changes the disk.</param>
    /// <param name="names">
    /// Compares the paths of the scripts with those of the files there now; by default with the case sensitivity
    /// the file system usually has on the platform.
    /// </param>
    public OutputFolder(string root, Action<OutputStep, string>? hook = null, StringComparer? names = null)
    {
        this.root = root;
        this.hook = hook;
        this.names = names ?? Paths.Comparer;
    }

    /// <summary>Writes the scripts and removes the other <c>.csx</c> files. Returns the exit code of the run.</summary>
    public int Update(IReadOnlyList<GeneratedScript> scripts, TextWriter output)
    {
        var plans = scripts.Select(PlanFor).ToList();
        var targets = plans.Select(plan => plan.Path).ToHashSet(names);

        // A file there now that a script replaces is not stale, whatever the case of its name.
        var replaced = plans.Where(plan => plan.Existing is not null).Select(plan => plan.Existing!).ToHashSet(StringComparer.Ordinal);
        var files = Directory.Exists(root) ? Files(new DirectoryInfo(root)).ToList() : [];
        var stale = files
            .Where(file => Paths.Comparer.Equals(file.Extension, ".csx") && !targets.Contains(file.FullName) && !replaced.Contains(file.FullName))
            .OrderBy(file => Relative(file.FullName), StringComparer.Ordinal)
            .ToList();
        var leftovers = files.Where(file => IsLeftover(file.Name)).OrderBy(file => Relative(file.FullName), StringComparer.Ordinal).ToList();

        var problems = plans.Where(plan => plan.Changed).SelectMany(Problems)
            .Concat(stale.SelectMany(file => RemovalProblems(file)))
            .ToList();
        if (problems.Count > 0)
        {
            foreach (var (path, message) in problems)
            {
                output.WriteLine($"{path}: error: {message}");
            }

            return NothingWritten(scripts.Count, output);
        }

        foreach (var leftover in leftovers)
        {
            if (TryDelete(leftover.FullName, out var problem))
            {
                output.WriteLine($"{Relative(leftover.FullName)} (removed: left over from a run that was stopped)");
            }
            else
            {
                output.WriteLine($"{leftover.FullName}: warning: This file is left over from a run that was stopped, and it could not be removed: {problem}");
            }
        }

        var changes = new Changes(this, output);
        return changes.Stage(plans.Where(plan => plan.Changed))
            && changes.Replace()
            && changes.Remove(stale)
            ? Finish(plans, changes, output)
            : changes.Undo(scripts.Count);
    }

    private int Finish(List<ScriptPlan> plans, Changes changes, TextWriter output)
    {
        foreach (var backup in changes.Backups)
        {
            if (!TryDelete(backup, out var problem))
            {
                output.WriteLine($"{backup}: warning: This copy of the previous version could not be deleted; the next run removes it: {problem}");
            }
        }

        // The folders of the stale files, removed by this run or already gone, go when they are left empty.
        foreach (var folder in changes.StaleFolders)
        {
            RemoveEmptyFolders(folder, output);
        }

        foreach (var file in changes.Removed)
        {
            output.WriteLine($"{Relative(file)} (removed: no .cs file generates it)");
        }

        foreach (var plan in plans)
        {
            output.WriteLine($"{plan.Script.Source} -> {plan.Script.Target} ({(plan.Changed ? "written" : "unchanged")})");
        }

        var removed = changes.Removed.Count;
        output.WriteLine($"{plans.Count} script(s) generated and checked" + (removed > 0 ? $", {removed} removed." : "."));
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

    /// <summary>Why a script cannot be written to its target, found without changing the disk.</summary>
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
            else if (OpenProblem(existing) is { } problem)
            {
                yield return (existing, $"This file cannot be replaced: {problem}");
            }
        }
    }

    /// <summary>Why a stale file cannot be removed, found without changing the disk.</summary>
    private static IEnumerable<(string Path, string Message)> RemovalProblems(FileInfo file)
    {
        if (file.IsReadOnly)
        {
            yield return (file.FullName, "This file is read-only, so it cannot be removed");
        }
        else if (OpenProblem(file.FullName) is { } problem)
        {
            yield return (file.FullName, $"This file cannot be removed: {problem}");
        }
    }

    /// <summary>
    /// Why a file cannot be opened for writing with no one else using it, or null when it can or is gone. This finds
    /// files that another program holds open or that the access rules do not let the tool change.
    /// </summary>
    private static string? OpenProblem(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return null;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return exception.Message;
        }
    }

    /// <summary>The files under a folder, without going into links and without the links.</summary>
    private static IEnumerable<FileInfo> Files(DirectoryInfo folder)
    {
        foreach (var entry in folder.EnumerateFileSystemInfos())
        {
            if (Paths.IsLink(entry))
            {
                continue;
            }

            if (entry is DirectoryInfo subfolder)
            {
                foreach (var file in Files(subfolder))
                {
                    yield return file;
                }
            }
            else if (entry is FileInfo file)
            {
                yield return file;
            }
        }
    }

    /// <summary>Whether a file name is that of a temporary file or a backup of the tool.</summary>
    private static bool IsLeftover(string name) => Leftover().IsMatch(name);

    [GeneratedRegex(@"\.csx\.[0-9a-f]{32}\.(tmp|bak)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Leftover();

    /// <summary>
    /// The path of the file at a path, with the case of its name on disk; null when there is no file. When the file
    /// system finds a file whose name differs only in case, that file is the one there.
    /// </summary>
    private static string? ExistingFile(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var name = Path.GetFileName(path);
        var files = new DirectoryInfo(Path.GetDirectoryName(path)!).EnumerateFiles().ToList();
        var match = files.FirstOrDefault(file => string.Equals(file.Name, name, StringComparison.Ordinal))
            ?? files.FirstOrDefault(file => string.Equals(file.Name, name, StringComparison.OrdinalIgnoreCase));
        return match?.FullName ?? path;
    }

    /// <summary>Whether the folder of a file lists an entry with exactly its name.</summary>
    private static bool IsListed(string path)
    {
        var name = Path.GetFileName(path);
        try
        {
            return Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(path)!)
                .Any(entry => string.Equals(Path.GetFileName(entry), name, StringComparison.Ordinal));
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
    }

    // Folders left empty by a removal go too, up to but not including the output folder. A folder that is already
    // gone is fine. Links are never removed.
    private void RemoveEmptyFolders(string folder, TextWriter output)
    {
        for (var info = new DirectoryInfo(folder); info is not null && !Paths.Comparer.Equals(info.FullName, root); info = info.Parent)
        {
            try
            {
                info.Refresh();
                if (!info.Exists)
                {
                    continue;
                }

                if (Paths.IsLink(info) || info.EnumerateFileSystemInfos().Any())
                {
                    return;
                }

                info.Delete();
            }
            catch (DirectoryNotFoundException)
            {
                // Already gone.
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                output.WriteLine($"{info.FullName}: warning: This empty folder could not be removed: {exception.Message}");
                return;
            }
        }
    }

    private string Relative(string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private static bool TryDelete(string path, out string? problem)
    {
        problem = null;
        try
        {
            File.Delete(path);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            // Already gone, with its folder.
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            problem = exception.Message;
            return false;
        }
    }

    private static string NewName(string path, string extension) => $"{path}.{Guid.NewGuid():N}.{extension}";

    /// <summary>How one script is written.</summary>
    /// <param name="Script">The script.</param>
    /// <param name="Path">The full path of its target.</param>
    /// <param name="Bytes">Its content, as written.</param>
    /// <param name="Existing">The file at the target now, with the case of its name on disk, or null.</param>
    /// <param name="Changed">Whether the target must be written.</param>
    private sealed record ScriptPlan(GeneratedScript Script, string Path, byte[] Bytes, string? Existing, bool Changed);

    /// <summary>The changes of one update, each of which can be undone until the backups are deleted.</summary>
    private sealed class Changes(OutputFolder folder, TextWriter output)
    {
        private readonly List<string> createdFolders = [];
        private readonly List<(ScriptPlan Plan, string Temporary)> staged = [];
        private readonly List<string> temporaries = [];
        private readonly List<(string Path, string? Backup)> undo = [];
        private (string Path, string What) failing;

        /// <summary>The backups to delete when the update succeeds.</summary>
        public List<string> Backups { get; } = [];

        /// <summary>The stale files removed.</summary>
        public List<string> Removed { get; } = [];

        /// <summary>The folders of the stale files.</summary>
        public HashSet<string> StaleFolders { get; } = new(StringComparer.Ordinal);

        /// <summary>Writes every changed script to a temporary file beside its target.</summary>
        public bool Stage(IEnumerable<ScriptPlan> plans) => Try(() =>
        {
            CreateFolders(folder.root);
            foreach (var plan in plans)
            {
                CreateFolders(Path.GetDirectoryName(plan.Path)!);
                var temporary = NewName(plan.Path, "tmp");
                Failing(plan.Path, "The script could not be written beside its target");
                folder.hook?.Invoke(OutputStep.WriteTemporary, temporary);
                temporaries.Add(temporary);
                File.WriteAllBytes(temporary, plan.Bytes);
                staged.Add((plan, temporary));
            }
        });

        /// <summary>Puts every temporary file in place of its target, keeping the file there as a backup.</summary>
        public bool Replace() => Try(() =>
        {
            foreach (var (plan, temporary) in staged)
            {
                Failing(plan.Path, "The script could not be put in place");
                folder.hook?.Invoke(OutputStep.Replace, plan.Path);
                if (plan.Existing is { } existing)
                {
                    Failing(existing, "The file could not be replaced");
                    SetAside(existing);
                }

                Failing(plan.Path, "The script could not be put in place");
                File.Move(temporary, plan.Path);
                temporaries.Remove(temporary);
                undo.Add((plan.Path, null));
            }
        });

        /// <summary>
        /// Sets aside every stale file the folder still lists under exactly its name. One already gone, or that was
        /// the same file as a target under a name differing only in case, is left alone.
        /// </summary>
        public bool Remove(IEnumerable<FileInfo> stale) => Try(() =>
        {
            foreach (var file in stale.Select(file => file.FullName))
            {
                StaleFolders.Add(Path.GetDirectoryName(file)!);
                if (!IsListed(file))
                {
                    continue;
                }

                Failing(file, "The file could not be removed");
                folder.hook?.Invoke(OutputStep.Remove, file);
                if (SetAside(file))
                {
                    Removed.Add(file);
                }
            }
        });

        /// <summary>
        /// Undoes every change made so far and writes what failed. Returns the exit code of the run.
        /// </summary>
        public int Undo(int count)
        {
            var whole = true;
            for (var index = undo.Count - 1; index >= 0; index--)
            {
                var (path, backup) = undo[index];
                try
                {
                    if (backup is null)
                    {
                        File.Delete(path);
                    }
                    else
                    {
                        File.Move(backup, path);
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    whole = false;
                    output.WriteLine(backup is null
                        ? $"{path}: error: The new script could not be taken away again: {exception.Message}"
                        : $"{path}: error: The previous version could not be put back; it is kept as '{backup}': {exception.Message}");
                }
            }

            foreach (var temporary in temporaries)
            {
                TryDelete(temporary, out _);
            }

            for (var index = createdFolders.Count - 1; index >= 0; index--)
            {
                try
                {
                    if (!Directory.EnumerateFileSystemEntries(createdFolders[index]).Any())
                    {
                        Directory.Delete(createdFolders[index]);
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Left behind, empty: a folder holds no script.
                }
            }

            if (whole)
            {
                return folder.NothingWritten(count, output);
            }

            output.WriteLine($"The output folder '{folder.root}' was only partly updated: fix the problem, then run the tool again.");
            return 1;
        }

        private void Failing(string path, string what) => failing = (path, what);

        // Runs the steps; on a failure, writes it, naming the file, and returns false.
        private bool Try(Action steps)
        {
            try
            {
                steps();
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                output.WriteLine($"{failing.Path}: error: {failing.What}: {exception.Message}");
                return false;
            }
        }

        // Renames a file to a backup beside it. Returns false when the file is already gone.
        private bool SetAside(string path)
        {
            var backup = NewName(path, "bak");
            try
            {
                File.Move(path, backup);
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                return false;
            }

            undo.Add((path, backup));
            Backups.Add(backup);
            return true;
        }

        // Creates a folder and the missing folders above it, and notes each one created, from the outside in.
        private void CreateFolders(string path)
        {
            if (Directory.Exists(path))
            {
                return;
            }

            if (Path.GetDirectoryName(path) is { } parent)
            {
                CreateFolders(parent);
            }

            Failing(path, "The folder could not be created");
            Directory.CreateDirectory(path);
            createdFolders.Add(path);
        }
    }
}
