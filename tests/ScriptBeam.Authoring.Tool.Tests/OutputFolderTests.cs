using ScriptBeam.Authoring.Tool.Tests.Fixtures;

namespace ScriptBeam.Authoring.Tool.Tests;

public class OutputFolderTests
{
    [Fact]
    public void A_linked_folder_in_the_output_folder_is_neither_followed_nor_removed()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", RunTests.Source("Discount"));
        var outside = Path.Combine(workspace.Root, "ext");
        var precious = Path.Combine(outside, "deep", "precious.csx");
        Directory.CreateDirectory(Path.GetDirectoryName(precious)!);
        File.WriteAllText(precious, "return 1m;\n");
        workspace.WriteOutput("stale.csx", "return 2m;\n");
        var link = Path.Combine(workspace.Output, "link");
        Links.LinkFolder(link, outside);

        var result = workspace.Run();

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(
            [
                "stale.csx (removed: no .cs file generates it)",
                "discount.cs -> discount.csx (written)",
                "1 script(s) generated and checked, 1 removed.",
            ],
            result.Lines);
        Assert.True(File.Exists(precious));
        Assert.True(Paths.IsLink(new DirectoryInfo(link)));
    }

    [Fact]
    public void A_folder_that_holds_only_a_link_is_not_removed()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", RunTests.Source("Discount"));
        var outside = Path.Combine(workspace.Root, "ext");
        Directory.CreateDirectory(outside);
        workspace.WriteOutput("old/rule.csx", "return 2m;\n");
        var link = Path.Combine(workspace.Output, "old", "link");
        Links.LinkFolder(link, outside);

        var result = workspace.Run();

        Assert.Equal(0, result.ExitCode);
        Assert.True(Directory.Exists(link));
        Assert.True(Directory.Exists(outside));
    }

    [FactWhenFileLinksCanBeMade]
    public void A_linked_csx_file_is_neither_followed_nor_removed()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", RunTests.Source("Discount"));
        var outside = Path.Combine(workspace.Root, "ext.csx");
        File.WriteAllText(outside, "return 1m;\n");
        Directory.CreateDirectory(workspace.Output);
        var link = Path.Combine(workspace.Output, "linked.csx");
        File.CreateSymbolicLink(link, outside);

        var result = workspace.Run();

        Assert.Equal(0, result.ExitCode);
        Assert.True(File.Exists(link));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void A_script_is_never_written_through_a_linked_folder()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("link/discount.cs", RunTests.Source("Discount"));
        var outside = Path.Combine(workspace.Root, "ext");
        Directory.CreateDirectory(outside);
        var link = Path.Combine(workspace.Output, "link");
        Links.LinkFolder(link, outside);

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal($"{link}: error: This folder is a link: the tool does not write through links", result.Lines[0]);
        Assert.Empty(Directory.GetFileSystemEntries(outside));
    }

    [Fact]
    public void A_read_only_script_leaves_the_output_folder_as_it_was()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"), new ScriptClass("Winter"));
        workspace.Write("discount.cs", RunTests.Source("Discount"));
        workspace.Write("winter.cs", RunTests.Source("Winter"));
        var locked = workspace.WriteOutput("winter.csx", "// an older version\nreturn 0m;\n");
        workspace.WriteOutput("stale.csx", "return 2m;\n");
        File.SetAttributes(locked, FileAttributes.ReadOnly);
        var before = workspace.Snapshot();

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(
            [
                $"{locked}: error: This file is read-only, so the script cannot be written",
                $"2 script(s) generated and checked, but the output folder cannot be updated. Nothing was written to '{workspace.Output}'.",
            ],
            result.Lines);
        Assert.Equal("", result.Error);
        Assert.Equal(before, workspace.Snapshot());
    }

    [Fact]
    public void A_read_only_file_to_remove_leaves_the_output_folder_as_it_was()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", RunTests.Source("Discount"));
        var locked = workspace.WriteOutput("stale.csx", "return 2m;\n");
        File.SetAttributes(locked, FileAttributes.ReadOnly);
        var before = workspace.Snapshot();

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal($"{locked}: error: This file is read-only, so it cannot be removed", result.Lines[0]);
        Assert.Equal(before, workspace.Snapshot());
    }

    [Fact]
    public void A_file_where_a_folder_is_needed_leaves_the_output_folder_as_it_was()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"), new ScriptClass("Winter"));
        workspace.Write("discount.cs", RunTests.Source("Discount"));
        workspace.Write("seasonal/winter.cs", RunTests.Source("Winter"));
        var file = workspace.WriteOutput("seasonal", "not a folder");
        var before = workspace.Snapshot();

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal($"{file}: error: A folder is needed here for 'seasonal/winter.csx', but this is a file", result.Lines[0]);
        Assert.Equal(before, workspace.Snapshot());
    }

    [Fact]
    public void A_folder_where_a_script_goes_leaves_the_output_folder_as_it_was()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", RunTests.Source("Discount"));
        var folder = Path.Combine(workspace.Output, "discount.csx");
        Directory.CreateDirectory(folder);
        workspace.WriteOutput("stale.csx", "return 2m;\n");
        var before = workspace.Snapshot();

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal($"{folder}: error: The script goes here, but this is a folder", result.Lines[0]);
        Assert.Equal(before, workspace.Snapshot());
    }

    [Fact]
    public void A_failure_while_writing_leaves_the_output_folder_as_it_was()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"), new ScriptClass("Winter"), new ScriptClass("Rounding"));
        workspace.Write("discount.cs", RunTests.Source("Discount"));
        workspace.Write("seasonal/winter.cs", RunTests.Source("Winter"));
        workspace.Write("zz/rounding.cs", RunTests.Source("Rounding"));
        workspace.WriteOutput("discount.csx", "// an older version\nreturn 0m;\n");
        workspace.WriteOutput("stale.csx", "return 2m;\n");
        var before = workspace.Snapshot();
        var folders = workspace.Folders();
        var writes = 0;

        var result = workspace.RunFailing(temporary =>
        {
            if (++writes == 3)
            {
                throw new IOException("The disk is full.");
            }
        });

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(
            [
                $"{workspace.Output}: error: The output folder could not be updated: The disk is full.",
                $"3 script(s) generated and checked, but the output folder cannot be updated. Nothing was written to '{workspace.Output}'.",
            ],
            result.Lines);
        Assert.Equal("", result.Error);
        Assert.Equal(before, workspace.Snapshot());
        Assert.Equal(folders, workspace.Folders());
    }

    [FactOnCaseInsensitiveFileSystem]
    public void A_source_renamed_only_in_case_renames_its_script()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        var source = workspace.Write("Discount.cs", RunTests.Source("Discount"));
        workspace.Run();
        File.Move(source, source + ".renaming");
        File.Move(source + ".renaming", Path.Combine(workspace.Input, "discount.cs"));

        var result = workspace.Run();

        Assert.Equal(["discount.cs -> discount.csx (written)", "1 script(s) generated and checked."], result.Lines);
        Assert.Equal(["discount.csx"], Directory.GetFiles(workspace.Output).Select(Path.GetFileName));
    }
}
