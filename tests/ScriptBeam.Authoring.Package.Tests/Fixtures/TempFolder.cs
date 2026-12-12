namespace ScriptBeam.Authoring.Package.Tests.Fixtures;

/// <summary>
/// A unique folder under the system temporary folder, outside the repository, so that nothing built in it sees the
/// files of the repository. Deleted on dispose, with the parent folder of the test folders once it is empty.
/// </summary>
public sealed class TempFolder : IDisposable
{
    private static readonly string Parent = Path.Combine(Path.GetTempPath(), "ScriptBeam.Authoring.Package.Tests");

    public TempFolder()
    {
        FullPath = Path.Combine(Parent, Guid.NewGuid().ToString("N"));
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.CreateDirectory(FullPath);
                return;
            }
            catch (DirectoryNotFoundException) when (attempt < 3)
            {
                // Another test deleted the parent folder, empty, between the two steps of the creation.
            }
        }
    }

    public string FullPath { get; }

    public void Dispose()
    {
        Delete(FullPath);
        try
        {
            if (Directory.Exists(Parent) && !Directory.EnumerateFileSystemEntries(Parent).Any())
            {
                Directory.Delete(Parent);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Another test created a folder in it meanwhile.
        }
    }

    private static void Delete(string folder)
    {
        // A process that has just ended, or a scanner of the file system, can hold a file for a moment on Windows.
        for (var attempt = 0; attempt < 5; attempt++)
        {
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
                Thread.Sleep(200);
            }
        }

        // What is still in use stays in the temporary folder: a failed clean-up is not a failed test.
    }
}
