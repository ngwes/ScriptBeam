using System.Xml.Linq;
using ScriptBeam.Authoring.Package.Tests.Fixtures;

namespace ScriptBeam.Authoring.Package.Tests;

// The fixtures the Package tests rely on.
public class FixtureTests
{
    [Fact]
    public void The_tests_are_built_after_every_project_they_pack()
    {
        // So that the tests never pack a project while the build that runs them still builds it.
        var folder = Path.Combine(Repo.Root, "tests", "ScriptBeam.Authoring.Package.Tests");
        var references = XDocument.Load(Path.Combine(folder, "ScriptBeam.Authoring.Package.Tests.csproj")).Descendants("ProjectReference")
            .Select(reference => Path.GetFullPath(Path.Combine(folder, reference.Attribute("Include")!.Value.Replace('\\', Path.DirectorySeparatorChar))))
            .ToList();

        Assert.All(PackageFeed.PackedProjects, project => Assert.Contains(Path.GetFullPath(Path.Combine(Repo.Root, project)), references));
    }

    [Fact]
    public void A_test_solution_is_built_without_the_settings_of_the_build_that_runs_the_tests()
    {
        var environment = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["PATH"] = "/usr/bin",
            ["NUGET_PACKAGES"] = "/packages",
            ["MSBuildExtensionsPath"] = "/sdk",
            ["MSBUILD_EXE_PATH"] = "/sdk/MSBuild.dll",
            ["VSTEST_HOST_DEBUG"] = "0",
            ["DOTNET_HOST_PATH"] = "/dotnet",
        };

        DotNet.Isolate(environment);

        Assert.Equal("/usr/bin", environment["PATH"]);
        Assert.All(new[] { "NUGET_PACKAGES", "MSBuildExtensionsPath", "MSBUILD_EXE_PATH", "VSTEST_HOST_DEBUG", "DOTNET_HOST_PATH" }, name => Assert.False(environment.ContainsKey(name), name));
        Assert.Equal("1", environment["MSBUILDDISABLENODEREUSE"]);
    }

    [Fact]
    public void The_repository_is_packed_in_the_environment_of_the_tests_as_it_is()
    {
        // NUGET_PACKAGES among others: the packages of the repository come from where the machine keeps them.
        var expected = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => (string?)entry.Value);

        var start = DotNet.StartInfo(Repo.Root, isolated: false, ["pack"]);

        Assert.Equal(expected.OrderBy(entry => entry.Key, StringComparer.Ordinal), start.Environment.OrderBy(entry => entry.Key, StringComparer.Ordinal));
    }
}
