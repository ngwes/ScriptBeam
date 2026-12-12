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

        var result = workspace.RunHooked((step, _) =>
        {
            if (step == OutputStep.WriteTemporary && ++writes == 3)
            {
                throw new IOException("The disk is full.");
            }
        });

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(
            [
                $"{Path.Combine(workspace.Output, "zz", "rounding.csx")}: error: The script could not be written beside its target: The disk is full.",
                $"3 script(s) generated and checked, but the output folder cannot be updated. Nothing was written to '{workspace.Output}'.",
            ],
            result.Lines);
        Assert.Equal("", result.Error);
        Assert.Equal(before, workspace.Snapshot());
        Assert.Equal(folders, workspace.Folders());
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 3)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    public void A_failure_while_replacing_or_removing_leaves_the_output_folder_as_it_was(bool replacing, int at)
    {
        var failing = replacing ? OutputStep.Replace : OutputStep.Remove;
        using var workspace = ThreeScripts();
        var before = workspace.Snapshot();
        var folders = workspace.Folders();
        var count = 0;
        string? failed = null;

        var result = workspace.RunHooked((step, path) =>
        {
            if (step == failing && ++count == at)
            {
                failed = path;
                throw new IOException("The file is in use.");
            }
        });

        Assert.Equal(1, result.ExitCode);
        var what = failing == OutputStep.Replace ? "The script could not be put in place" : "The file could not be removed";
        Assert.Equal(
            [
                $"{failed}: error: {what}: The file is in use.",
                $"3 script(s) generated and checked, but the output folder cannot be updated. Nothing was written to '{workspace.Output}'.",
            ],
            result.Lines);
        Assert.Equal(before, workspace.Snapshot());
        Assert.Equal(folders, workspace.Folders());
    }

    [FactOnWindows]
    public void A_script_held_open_by_another_program_leaves_the_output_folder_as_it_was()
    {
        using var workspace = ThreeScripts();
        var locked = Path.Combine(workspace.Output, "seasonal", "winter.csx");
        var before = workspace.Snapshot();

        ToolResult result;
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            result = workspace.Run();
        }

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith($"{locked}: error: This file cannot be replaced: ", result.Lines[0], StringComparison.Ordinal);
        Assert.Equal(2, result.Lines.Length);
        Assert.Equal(before, workspace.Snapshot());
    }

    [FactOnWindows]
    public void A_file_to_remove_held_open_by_another_program_leaves_the_output_folder_as_it_was()
    {
        using var workspace = ThreeScripts();
        var locked = Path.Combine(workspace.Output, "old", "stale.csx");
        var before = workspace.Snapshot();

        ToolResult result;
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            result = workspace.Run();
        }

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith($"{locked}: error: This file cannot be removed: ", result.Lines[0], StringComparison.Ordinal);
        Assert.Equal(before, workspace.Snapshot());
    }

    [FactOnWindows]
    public void A_script_locked_while_the_scripts_are_replaced_leaves_the_output_folder_as_it_was()
    {
        using var workspace = ThreeScripts();
        var locked = Path.Combine(workspace.Output, "seasonal", "winter.csx");
        var before = workspace.Snapshot();
        var folders = workspace.Folders();
        FileStream? held = null;

        ToolResult result;
        try
        {
            result = workspace.RunHooked((step, path) =>
            {
                if (step == OutputStep.Replace && path == locked)
                {
                    held = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read);
                }
            });
        }
        finally
        {
            held?.Dispose();
        }

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith($"{locked}: error: The file could not be replaced: ", result.Lines[0], StringComparison.Ordinal);
        Assert.Equal(
            $"3 script(s) generated and checked, but the output folder cannot be updated. Nothing was written to '{workspace.Output}'.",
            result.Lines[1]);
        Assert.Equal(before, workspace.Snapshot());
        Assert.Equal(folders, workspace.Folders());
    }

    [Fact]
    public void A_file_to_remove_that_is_already_gone_is_not_an_error()
    {
        using var workspace = ThreeScripts();
        var stale = Path.Combine(workspace.Output, "old", "stale.csx");

        var result = workspace.RunHooked((step, path) =>
        {
            if (step == OutputStep.Remove && path == stale)
            {
                File.Delete(stale);
            }
        });

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(
            [
                "first.csx (removed: no .cs file generates it)",
                "discount.cs -> discount.csx (written)",
                "seasonal/winter.cs -> seasonal/winter.csx (written)",
                "zz/rounding.cs -> zz/rounding.csx (written)",
                "3 script(s) generated and checked, 1 removed.",
            ],
            result.Lines);
        Assert.False(Directory.Exists(Path.Combine(workspace.Output, "old")));
    }

    [Fact]
    public void A_folder_to_remove_that_is_already_gone_is_not_an_error()
    {
        using var workspace = ThreeScripts();
        var old = Path.Combine(workspace.Output, "old");

        var result = workspace.RunHooked((step, path) =>
        {
            if (step == OutputStep.Remove && Path.GetFileName(path) == "first.csx")
            {
                Directory.Delete(old, recursive: true);
            }
        });

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("3 script(s) generated and checked, 1 removed.", result.Lines[^1]);
        Assert.Equal(["discount.csx", "seasonal/winter.csx", "zz/rounding.csx"], workspace.Snapshot().Keys);
        Assert.Equal(["seasonal", "zz"], workspace.Folders());
    }

    [Fact]
    public void Temporary_files_and_backups_left_by_a_stopped_run_are_removed()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", RunTests.Source("Discount"));
        workspace.WriteOutput("discount.csx.0123456789abcdef0123456789abcdef.tmp", "return 0m;\n");
        workspace.WriteOutput("old/rule.csx.fedcba9876543210fedcba9876543210.bak", "return 0m;\n");
        workspace.WriteOutput("notes.tmp", "kept");
        workspace.WriteOutput("rule.csx.backup.bak", "kept");

        var result = workspace.Run();

        Assert.Equal(
            [
                "discount.csx.0123456789abcdef0123456789abcdef.tmp (removed: left over from a run that was stopped)",
                "old/rule.csx.fedcba9876543210fedcba9876543210.bak (removed: left over from a run that was stopped)",
                "discount.cs -> discount.csx (written)",
                "1 script(s) generated and checked.",
            ],
            result.Lines);
        Assert.Equal(["discount.csx", "notes.tmp", "rule.csx.backup.bak"], workspace.Snapshot().Keys);
    }

    [FactOnCaseInsensitiveFileSystem]
    public void A_script_renamed_only_in_case_is_kept_where_names_are_compared_with_case()
    {
        // As on a file system that ignores case, mounted where names are usually compared with case.
        using var folder = new TempFolder();
        File.WriteAllText(Path.Combine(folder.Path, "discount.csx"), "return 0m;\n");
        using var output = new StringWriter();

        var exitCode = new OutputFolder(folder.Path, names: StringComparer.Ordinal)
            .Update([new GeneratedScript("Discount.cs", "Discount.csx", "return 1m;\n")], output);

        Assert.Equal(0, exitCode);
        Assert.Equal(["Discount.csx"], Directory.GetFiles(folder.Path).Select(Path.GetFileName));
        Assert.Equal("return 1m;\n", File.ReadAllText(Path.Combine(folder.Path, "Discount.csx")));
    }

    [FactOnCaseInsensitiveFileSystem]
    public void A_failure_after_a_script_renamed_only_in_case_puts_back_the_previous_name()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"), new ScriptClass("Winter"));
        var source = workspace.Write("Discount.cs", RunTests.Source("Discount"));
        workspace.Run();
        File.Move(source, source + ".renaming");
        File.Move(source + ".renaming", Path.Combine(workspace.Input, "discount.cs"));
        workspace.Write("winter.cs", RunTests.Source("Winter"));
        var before = workspace.Snapshot();

        var result = workspace.RunHooked((step, path) =>
        {
            if (step == OutputStep.Replace && Path.GetFileName(path) == "winter.csx")
            {
                throw new IOException("The file is in use.");
            }
        });

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(["Discount.csx"], before.Keys);
        Assert.Equal(before, workspace.Snapshot());
    }

    // Three scripts: two replace older versions, one is new; and two .csx files that no script generates.
    private static Workspace ThreeScripts()
    {
        var workspace = new Workspace().Build(new ScriptClass("Discount"), new ScriptClass("Winter"), new ScriptClass("Rounding"));
        workspace.Write("discount.cs", RunTests.Source("Discount"));
        workspace.Write("seasonal/winter.cs", RunTests.Source("Winter"));
        workspace.Write("zz/rounding.cs", RunTests.Source("Rounding"));
        workspace.WriteOutput("discount.csx", "// an older version\nreturn 0m;\n");
        workspace.WriteOutput("seasonal/winter.csx", "// an older version\nreturn 0m;\n");
        workspace.WriteOutput("first.csx", "return 1m;\n");
        workspace.WriteOutput("old/stale.csx", "return 2m;\n");
        return workspace;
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
