using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ScriptBeam.Authoring.Package.Tests.Fixtures;

namespace ScriptBeam.Authoring.Package.Tests;

[Trait("Category", "Package")]
public partial class PackageContentTests
{
    private const string Tool = "tools/net10.0/any/";

    private const string Notices = "THIRD-PARTY-NOTICES.txt";

    [Fact]
    public void The_authoring_package_holds_the_generator_the_tool_and_the_build_files()
    {
        var entries = WithoutCoreProperties(PackageFeed.Entries(PackageFeed.Instance.AuthoringPackage));

        Assert.Equal(
            [
                "NOTICE",
                "README.md",
                "ScriptBeam.Authoring.nuspec",
                "THIRD-PARTY-NOTICES.txt",
                "[Content_Types].xml",
                "_rels/.rels",
                "analyzers/dotnet/cs/ScriptBeam.Authoring.dll",
                "build/ScriptBeam.Authoring.props",
                "build/ScriptBeam.Authoring.targets",
                "package/services/metadata/core-properties/*.psmdcp",
                Tool + "Microsoft.CodeAnalysis.CSharp.dll",
                Tool + "Microsoft.CodeAnalysis.dll",
                Tool + "Microsoft.Extensions.Caching.Abstractions.dll",
                Tool + "Microsoft.Extensions.Primitives.dll",
                Tool + "ScriptBeam.Authoring.Tool.deps.json",
                Tool + "ScriptBeam.Authoring.Tool.dll",
                Tool + "ScriptBeam.Authoring.Tool.runtimeconfig.json",
                Tool + "ScriptBeam.dll",
            ],
            entries);
    }

    [Fact]
    public void The_tool_of_the_package_carries_english_resources_only()
    {
        var entries = PackageFeed.Entries(PackageFeed.Instance.AuthoringPackage);

        Assert.DoesNotContain(entries, entry => entry.StartsWith(Tool, StringComparison.Ordinal) && entry[Tool.Length..].Contains('/'));
        Assert.DoesNotContain(entries, entry => entry.EndsWith(".resources.dll", StringComparison.Ordinal));
        var deps = Encoding.UTF8.GetString(PackageFeed.ReadEntry(PackageFeed.Instance.AuthoringPackage, Tool + "ScriptBeam.Authoring.Tool.deps.json"));
        Assert.DoesNotContain("resources.dll", deps);
    }

    [Fact]
    public void The_authoring_package_is_a_development_dependency_without_dependencies()
    {
        var feed = PackageFeed.Instance;
        var nuspec = PackageFeed.ReadNuspec(feed.AuthoringPackage);

        Assert.Equal(PackageFeed.AuthoringId, Nuspec.Metadata(nuspec, "id"));
        Assert.Equal("true", Nuspec.Metadata(nuspec, "developmentDependency"));
        Assert.Null(Nuspec.Metadata(nuspec, "dependencies"));
        Assert.Equal("README.md", Nuspec.Metadata(nuspec, "readme"));
        Assert.Equal("Apache-2.0", Nuspec.Metadata(nuspec, "license"));
        Assert.False(string.IsNullOrWhiteSpace(Nuspec.Metadata(nuspec, "description")));
    }

    [Fact]
    public void Both_packages_have_the_same_version_and_the_same_metadata()
    {
        var feed = PackageFeed.Instance;
        var authoring = PackageFeed.ReadNuspec(feed.AuthoringPackage);
        var engine = PackageFeed.ReadNuspec(feed.EnginePackage);

        foreach (var name in new[] { "version", "authors", "license", "readme", "projectUrl" })
        {
            Assert.Equal(Nuspec.Metadata(engine, name), Nuspec.Metadata(authoring, name));
        }

        Assert.Equal(Repository(engine), Repository(authoring));
        Assert.Equal(feed.Version, Nuspec.Metadata(engine, "version"));
    }

    [Fact]
    public void The_authoring_package_carries_the_readme_and_the_notice_of_the_repository()
    {
        var package = PackageFeed.Instance.AuthoringPackage;

        Assert.Equal(File.ReadAllBytes(Path.Combine(Repo.Root, "README.md")), PackageFeed.ReadEntry(package, "README.md"));
        Assert.Equal(File.ReadAllBytes(Path.Combine(Repo.Root, "NOTICE")), PackageFeed.ReadEntry(package, "NOTICE"));
    }

    [Fact]
    public void The_engine_package_holds_exactly_the_engine()
    {
        var feed = PackageFeed.Instance;
        var package = feed.EnginePackage;

        Assert.Equal(
            [
                "NOTICE",
                "README.md",
                "ScriptBeam.nuspec",
                "[Content_Types].xml",
                "_rels/.rels",
                "lib/net10.0/ScriptBeam.dll",
                "lib/net10.0/ScriptBeam.xml",
                "package/services/metadata/core-properties/*.psmdcp",
            ],
            WithoutCoreProperties(PackageFeed.Entries(package)));

        var nuspec = PackageFeed.ReadNuspec(package);
        Assert.Equal(PackageFeed.EngineId, Nuspec.Metadata(nuspec, "id"));
        Assert.Null(Nuspec.Metadata(nuspec, "developmentDependency"));
        var groups = Nuspec.MetadataElement(nuspec).Elements().Single(element => element.Name.LocalName == "dependencies").Elements().ToList();
        var group = Assert.Single(groups);
        Assert.Equal("net10.0", group.Attribute("targetFramework")?.Value);
        // Which packages the engine depends on is fixed here; their versions are the ones the project declares, so an
        // update of a dependency does not need this test to change, and a dependency added or lost still fails it.
        var declared = XDocument.Load(Path.Combine(Repo.Root, "src", "ScriptBeam", "ScriptBeam.csproj"))
            .Descendants("PackageReference")
            .Select(reference => (Id: reference.Attribute("Include")?.Value, Version: reference.Attribute("Version")?.Value))
            .ToList();
        Assert.Equal(
            ["Microsoft.CodeAnalysis.CSharp", "Microsoft.Extensions.Caching.Abstractions"],
            declared.Select(reference => reference.Id).Order(StringComparer.Ordinal));
        Assert.Equal(
            declared.Select(reference => $"{reference.Id} {reference.Version}").Order(StringComparer.Ordinal),
            group.Elements().Select(dependency => $"{dependency.Attribute("id")?.Value} {dependency.Attribute("version")?.Value}").Order(StringComparer.Ordinal));
        Assert.Equal(File.ReadAllBytes(Path.Combine(Repo.Root, "README.md")), PackageFeed.ReadEntry(package, "README.md"));
    }

    [Fact]
    public void No_assembly_built_by_the_repository_carries_the_path_of_the_repository()
    {
        // The packages are packed in Release, where paths under the repository are mapped.
        var feed = PackageFeed.Instance;
        // A path is written in UTF-8 in some places of an assembly, and in UTF-16 in others.
        var root = Path.TrimEndingDirectorySeparator(Repo.Root);
        var forms = new[] { Encoding.UTF8.GetBytes(root), Encoding.Unicode.GetBytes(root) };
        var assemblies = new[]
        {
            (feed.AuthoringPackage, "analyzers/dotnet/cs/ScriptBeam.Authoring.dll"),
            (feed.AuthoringPackage, Tool + "ScriptBeam.Authoring.Tool.dll"),
            (feed.AuthoringPackage, Tool + "ScriptBeam.dll"),
            (feed.EnginePackage, "lib/net10.0/ScriptBeam.dll"),
        };

        foreach (var (package, entry) in assemblies)
        {
            var bytes = PackageFeed.ReadEntry(package, entry);
            foreach (var form in forms)
            {
                Assert.True(bytes.AsSpan().IndexOf(form) < 0, $"{entry} contains {Repo.Root}.");
            }
        }
    }

    [Fact]
    public void Every_assembly_bundled_with_the_tool_is_named_in_the_third_party_notices()
    {
        var package = PackageFeed.Instance.AuthoringPackage;
        var notices = Encoding.UTF8.GetString(PackageFeed.ReadEntry(package, Notices));
        var bundled = PackageFeed.Entries(package)
            .Where(entry => entry.StartsWith(Tool, StringComparison.Ordinal) && entry.EndsWith(".dll", StringComparison.Ordinal))
            .Select(entry => entry[Tool.Length..])
            .Where(name => !name.StartsWith("ScriptBeam.", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(bundled);
        Assert.All(bundled, name => Assert.Contains(name, notices, StringComparison.Ordinal));
        Assert.Equal(File.ReadAllBytes(Path.Combine(Repo.Root, Notices)), PackageFeed.ReadEntry(package, Notices));
    }

    [Fact]
    public void The_default_global_usings_of_the_package_are_the_default_imports_of_the_engine()
    {
        var targets = XDocument.Load(new MemoryStream(PackageFeed.ReadEntry(PackageFeed.Instance.AuthoringPackage, "build/ScriptBeam.Authoring.targets")));
        var defaults = targets.Root!.Elements("ItemGroup")
            .Where(group => (group.Attribute("Condition")?.Value ?? "").Contains("ScriptBeamDefaultImports", StringComparison.Ordinal))
            .SelectMany(group => group.Elements("Using"))
            .Select(@using => @using.Attribute("Include")!.Value);

        Assert.Equal(new ScriptEngineOptions().Imports, defaults);
    }

    private static string? Repository(XDocument nuspec) =>
        Nuspec.MetadataElement(nuspec).Elements().SingleOrDefault(element => element.Name.LocalName == "repository")?.Attribute("url")?.Value;

    private static string[] WithoutCoreProperties(string[] entries) =>
        entries.Select(entry => CoreProperties().Replace(entry, "$1*.psmdcp")).ToArray();

    [GeneratedRegex(@"^(package/services/metadata/core-properties/)[^/]+\.psmdcp$")]
    private static partial Regex CoreProperties();
}
