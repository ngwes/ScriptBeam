namespace ScriptBeam.Authoring.Tool.Tests.Fixtures;

/// <summary>A unique folder under the temporary folder, deleted on dispose as far as the file system allows.</summary>
public sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ScriptBeam.Authoring.Tool.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        // An assembly loaded from the folder keeps its file locked on Windows until its load context is collected.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            try
            {
                if (Directory.Exists(Path))
                {
                    // Read-only files cannot be deleted on Windows. Links are not followed.
                    foreach (var file in new DirectoryInfo(Path).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                    {
                        file.Attributes &= ~FileAttributes.ReadOnly;
                    }

                    Directory.Delete(Path, recursive: true);
                }

                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }

        // What is still locked stays in the temporary folder: a failed cleanup is not a failed test.
    }
}
