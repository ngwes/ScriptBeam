using System.Security;
using ScriptBeam.Authoring.Package.Tests.Fixtures;

namespace ScriptBeam.Authoring.Package.Tests;

[Trait("Category", "Package")]
public class PathTests
{
    // Characters that the shell Exec runs the command with would expand: cmd.exe expands %NAME% on Windows, even
    // inside double quotes; sh expands $NAME and `command` elsewhere.
    private static readonly string Special = OperatingSystem.IsWindows() ? "50%off x%PATH%y" : "a$HOME b`id`c %PATH%";

    [Fact]
    public void Paths_with_characters_the_shell_expands_reach_the_tool_unchanged()
    {
        // The project folder, so the folder of the scripts and the assembly; the packages folder, so the tool; the
        // output folder; and a reference.
        using var solution = new TestSolution(folder: "solution " + Special, ownPackages: true);
        solution.WriteScriptsProject(
            properties: $"<ScriptBeamOutputFolder>{SecurityElement.Escape(@"..\out " + Special)}</ScriptBeamOutputFolder>",
            items: """<ScriptBeamReference Include="$(OutDir)Shop.Pricing.dll" />""");
        solution.WriteScript("BookDiscount.cs", """
            using Shop;

            partial class BookDiscount : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => Order.Total * Prices.DiscountRate("book");
            }
            """);

        var build = solution.Build();

        build.AssertExitCode(0);
        Assert.Equal(["BookDiscount.csx"], TestSolution.Files(Path.Combine(solution.Root, "out " + Special)));
        Assert.Contains(Path.Combine(solution.Packages, "scriptbeam.authoring"), Directory.GetDirectories(solution.Packages));
    }
}
