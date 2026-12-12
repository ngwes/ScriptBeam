namespace ScriptBeam.Authoring.Package.Tests.Fixtures;

/// <summary>
/// A unique folder under the system temporary folder, outside the repository, so that nothing built in it sees the
/// files of the repository. Deleted on dispose as far as the file system allows.
/// </summary>
public sealed class TempFolder : IDisposable
{
    private static readonly string Parent = Path.Combine(Path.GetTempPath(), "ScriptBeam.Authoring.Package.Tests");

    public TempFolder()
    {
        FullPath = Path.Combine(Parent, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(FullPath);
    }

    public string FullPath { get; }

    /// <summary>
    /// Deletes, as far as the file system allows, the folders that earlier test runs could not delete because their
    /// files were still in use: those not written to for a day.
    /// </summary>
    public static void RemoveStale()
    {
        if (!Directory.Exists(Parent))
        {
            return;
        }

        foreach (var folder in new DirectoryInfo(Parent).EnumerateDirectories())
        {
            if (folder.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1))
            {
                Delete(folder.FullName, attempts: 1);
            }
        }
    }

    public void Dispose() => Delete(FullPath, attempts: 5);

    private static void Delete(string folder, int attempts)
    {
        // An assembly loaded from the folder keeps its file locked on Windows as long as it is loaded.
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            try
            {
                if (Directory.Exists(folder))
                {
                    // Read-only files cannot be deleted on Windows. Links are not followed.
                    var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
                    foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options))
                    {
                        file.Attributes &= ~FileAttributes.ReadOnly;
                    }

                    Directory.Delete(folder, recursive: true);
                }

                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }

        // What is still locked stays in the temporary folder: a failed cleanup is not a failed test.
    }
}
