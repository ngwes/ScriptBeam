using System.IO.Compression;
using System.Reflection;
using System.Xml.Linq;

namespace ScriptBeam.Authoring.Package.Tests.Fixtures;

/// <summary>
/// The packages of the repository, packed once per test run into a folder that serves as the only package source of
/// the test solutions, with a packages folder of its own, so that the packed version never reaches the packages
/// folder of the machine.
/// </summary>
/// <remarks>
/// Shared by every test class, so that the classes can run in parallel. The folder is deleted when the test process
/// ends.
/// </remarks>
public sealed class PackageFeed
{
    public const string AuthoringId = "ScriptBeam.Authoring";

    public const string EngineId = "ScriptBeam";

    private static readonly Lazy<PackageFeed> Shared = new(() => new PackageFeed(), LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly TempFolder root = new();
    private readonly Lazy<string> enginePackage;

    private PackageFeed()
    {
        TempFolder.RemoveStale();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => root.Dispose();
        Directory.CreateDirectory(Feed);
        Directory.CreateDirectory(Packages);
        AuthoringPackage = Pack(PackedProjects[0], Feed, AuthoringId);
        Version = Nuspec.Metadata(ReadNuspec(AuthoringPackage), "version")!;
        enginePackage = new(() => Pack(PackedProjects[1], Path.Combine(root.FullPath, "engine"), EngineId));
    }

    /// <summary>The packages, packed on first use.</summary>
    public static PackageFeed Instance => Shared.Value;

    /// <summary>The folder that holds the packed <c>ScriptBeam.Authoring</c> package: the package source of the tests.</summary>
    public string Feed => Path.Combine(root.FullPath, "feed");

    /// <summary>The packages folder of the test solutions.</summary>
    public string Packages => Path.Combine(root.FullPath, "packages");

    /// <summary>The packed <c>ScriptBeam.Authoring</c> package.</summary>
    public string AuthoringPackage { get; }

    /// <summary>The packed <c>ScriptBeam</c> package, outside the feed.</summary>
    public string EnginePackage => enginePackage.Value;

    /// <summary>The version of the packages.</summary>
    public string Version { get; }

    /// <summary>The nuspec of a package.</summary>
    public static XDocument ReadNuspec(string package)
    {
        using var archive = ZipFile.OpenRead(package);
        var entry = archive.Entries.Single(entry => !entry.FullName.Contains('/') && entry.FullName.EndsWith(".nuspec", StringComparison.Ordinal));
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }

    /// <summary>The full names of the entries of a package, in ordinal order.</summary>
    public static string[] Entries(string package)
    {
        using var archive = ZipFile.OpenRead(package);
        return archive.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary>The bytes of one entry of a package.</summary>
    public static byte[] ReadEntry(string package, string name)
    {
        using var archive = ZipFile.OpenRead(package);
        using var stream = archive.GetEntry(name)!.Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    /// <summary>The projects the tests pack, relative to the root of the repository.</summary>
    public static readonly string[] PackedProjects = ["src/ScriptBeam.Authoring/ScriptBeam.Authoring.csproj", "src/ScriptBeam/ScriptBeam.csproj"];

    /// <summary>
    /// Whether the tests were built in Release. The packages are always packed in Release, where the paths of the
    /// machine are mapped; when the tests were built in Release too, the projects they reference for that purpose
    /// are already built, and are packed without building them again.
    /// </summary>
    public static bool PacksWhatIsBuilt { get; } =
        typeof(PackageFeed).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration == "Release";

    private static string Pack(string project, string output, string id)
    {
        string[] arguments = ["pack", Path.Combine(Repo.Root, project), "-c", "Release", "-o", output, "--disable-build-servers", "-nologo", "-tl:off"];
        var result = DotNet.RunInRepository(Repo.Root, PacksWhatIsBuilt ? [.. arguments, "--no-build"] : arguments);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"The package {id} could not be packed. {result}");
        }

        // ScriptBeam.<version>.nupkg, not ScriptBeam.Authoring.<version>.nupkg.
        return Directory.GetFiles(output, $"{id}.*.nupkg")
            .SingleOrDefault(path => char.IsDigit(Path.GetFileName(path)[(id.Length + 1)..][0]))
            ?? throw new InvalidOperationException($"Packing made no {id} package. {result}");
    }
}

/// <summary>Reads a nuspec, whatever the version of its schema.</summary>
public static class Nuspec
{
    /// <summary>The metadata element of a nuspec.</summary>
    public static XElement MetadataElement(XDocument nuspec) => nuspec.Root!.Elements().Single(element => element.Name.LocalName == "metadata");

    /// <summary>The value of a metadata element, or null when there is none.</summary>
    public static string? Metadata(XDocument nuspec, string name) =>
        MetadataElement(nuspec).Elements().SingleOrDefault(element => element.Name.LocalName == name)?.Value;
}
