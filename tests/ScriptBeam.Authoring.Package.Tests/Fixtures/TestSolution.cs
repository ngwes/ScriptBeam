using System.Security;
using System.Text;

namespace ScriptBeam.Authoring.Package.Tests.Fixtures;

/// <summary>
/// A small solution under the system temporary folder: the shop library, the library it depends on, and a project of
/// script classes that references the packed <c>ScriptBeam.Authoring</c> package. Its only package source is the
/// test feed, and its packages go to the packages folder of the feed, or to one of its own.
/// </summary>
public sealed class TestSolution : IDisposable
{
    /// <summary>The output folder of the default project of the scripts, as the project writes it.</summary>
    public const string DefaultOutputSetting = @"..\Shop.App\scripts";

    public static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly TempFolder root = new();

    /// <summary>Writes the solution.</summary>
    /// <param name="folder">The name of the folder of the solution, under the temporary folder of the test.</param>
    /// <param name="ownPackages">Whether the packages go to a folder of the solution rather than to that of the feed.</param>
    public TestSolution(string folder = "solution", bool ownPackages = false)
    {
        Root = Path.Combine(root.FullPath, folder);
        Packages = ownPackages ? Path.Combine(Root, "packages") : PackageFeed.Instance.Packages;
        Write("nuget.config", $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="test-feed" value="{SecurityElement.Escape(PackageFeed.Instance.Feed)}" />
              </packageSources>
              <fallbackPackageFolders>
                <clear />
              </fallbackPackageFolders>
              <packageSourceMapping>
                <clear />
              </packageSourceMapping>
              <auditSources>
                <clear />
              </auditSources>
            </configuration>
            """);

        // Also stop the search for these files in the folders above. The packages folder is given as a property only:
        // NuGet would expand the environment variables in a value of nuget.config.
        Write("Directory.Build.props", $"""
            <Project>
              <PropertyGroup>
                <RestorePackagesPath>{SecurityElement.Escape(Packages)}</RestorePackagesPath>
                <NuGetAudit>false</NuGetAudit>
                <Nullable>enable</Nullable>
              </PropertyGroup>
            </Project>
            """);
        Write("Directory.Build.targets", "<Project />");
        Write("Directory.Packages.props", """
            <Project>
              <PropertyGroup>
                <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
              </PropertyGroup>
            </Project>
            """);

        Write("Shop.Pricing/Shop.Pricing.csproj", ShopSources.LibraryProject);
        Write("Shop.Pricing/Pricing.cs", ShopSources.Pricing);
        Write("Shop/Shop.csproj", ShopSources.ShopProject);
        Write("Shop/Shop.cs", ShopSources.Shop);
        WriteScriptsProject();
        Directory.CreateDirectory(ScriptsFolder);
    }

    /// <summary>The folder of the solution.</summary>
    public string Root { get; }

    /// <summary>The packages folder of the solution.</summary>
    public string Packages { get; }

    /// <summary>The folder created for the test, which holds the solution and is deleted on dispose.</summary>
    public string TestFolder => root.FullPath;

    public string ScriptsProjectFolder => Path.Combine(Root, "Shop.Scripts");

    public string ScriptsProject => Path.Combine(ScriptsProjectFolder, "Shop.Scripts.csproj");

    /// <summary>The default folder of the script classes.</summary>
    public string ScriptsFolder => Path.Combine(ScriptsProjectFolder, "Scripts");

    /// <summary>The folder the default project of the scripts generates into.</summary>
    public string OutputFolder => Path.Combine(Root, "Shop.App", "scripts");

    /// <summary>The folder of the built assembly of the scripts.</summary>
    public string ScriptsBin => Path.Combine(ScriptsProjectFolder, "bin", "Debug", "net10.0");

    /// <summary>
    /// Writes the project of the scripts: a .NET 10 class library that references the package and the shop, with these
    /// properties and items.
    /// </summary>
    /// <param name="properties">The ScriptBeam properties; by default, only the output folder.</param>
    /// <param name="items">Further items, as the content of an item group.</param>
    /// <param name="implicitUsings">Whether the SDK adds its implicit global usings.</param>
    public void WriteScriptsProject(string? properties = null, string items = "", bool implicitUsings = false)
    {
        properties ??= $"<ScriptBeamOutputFolder>{DefaultOutputSetting}</ScriptBeamOutputFolder>";
        Write("Shop.Scripts/Shop.Scripts.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <ImplicitUsings>{(implicitUsings ? "enable" : "disable")}</ImplicitUsings>
                {properties}
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="{PackageFeed.AuthoringId}" Version="{PackageFeed.Instance.Version}" PrivateAssets="all" />
                <ProjectReference Include="..\Shop\Shop.csproj" />
              </ItemGroup>
              <ItemGroup>
                {items}
              </ItemGroup>
            </Project>
            """);
    }

    /// <summary>Writes a file of the solution, given by its path relative to the root.</summary>
    public string Write(string relativePath, string text)
    {
        var path = Path.GetFullPath(Path.Combine(Root, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, Utf8);
        return path;
    }

    /// <summary>Writes a script class under the default folder of the script classes, and returns its full path.</summary>
    public string WriteScript(string relativePath, string text) => Write(Path.Combine("Shop.Scripts", "Scripts", relativePath), text);

    /// <summary>Builds the project of the scripts, and what it references.</summary>
    public CommandResult Build(params string[] extra) =>
        DotNet.Run(Root, ["build", ScriptsProject, "--disable-build-servers", "-nologo", "-tl:off", "-v:minimal", .. extra]);

    /// <summary>Reads a generated script, given by its path relative to the output folder.</summary>
    public string ReadOutput(string relativePath) => File.ReadAllText(Path.Combine(OutputFolder, relativePath), Utf8);

    /// <summary>Every file under a folder, by path relative to it with <c>/</c>, with its bytes and its time of last write.</summary>
    public static SortedDictionary<string, (byte[] Bytes, DateTime Written)> Snapshot(string folder)
    {
        var files = new SortedDictionary<string, (byte[], DateTime)>(StringComparer.Ordinal);
        if (Directory.Exists(folder))
        {
            foreach (var path in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            {
                files[Path.GetRelativePath(folder, path).Replace('\\', '/')] = (File.ReadAllBytes(path), File.GetLastWriteTimeUtc(path));
            }
        }

        return files;
    }

    /// <summary>The paths of the files under a folder, relative to it with <c>/</c>, in ordinal order.</summary>
    public static string[] Files(string folder) => Snapshot(folder).Keys.ToArray();

    public void Dispose() => root.Dispose();
}
