namespace ScriptBeam.Authoring.Package.Tests.Fixtures;

internal static class Repo
{
    // The nearest ancestor of the test output folder that contains the solution file.
    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "ScriptBeam.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException($"No folder above '{AppContext.BaseDirectory}' contains ScriptBeam.slnx.");
    }
}
