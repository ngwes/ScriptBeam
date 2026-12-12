using ScriptBeam.Authoring.Tool.Tests.Fixtures;

namespace ScriptBeam.Authoring.Tool.Tests;

public class CompileCheckTests
{
    [Fact]
    public void A_script_that_uses_the_members_of_the_context_compiles()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", """
            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run()
                {
                    Log($"customer {Customer.Id}");
                    return Customer.IsVip ? Order.Total * 0.15m : Order.Total * 0.10m;
                }
            }
            """);

        AssertGenerated(workspace.Run());
    }

    [Fact]
    public void The_default_imports_of_the_engine_are_available()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", """
            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run()
                {
                    var quantities = new List<int>(Order.Lines.Select(line => line.Quantity));
                    Task<int> pending = Task.FromResult(quantities.Sum());
                    return Math.Round(Order.Total * 0.10m, 2) + pending.Result;
                }
            }
            """);

        AssertGenerated(workspace.Run());
    }

    [Fact]
    public void An_async_script_can_await()
    {
        using var workspace = new Workspace().Build(new ScriptClass("CheckedDiscount", Base: "AsyncScript"));
        workspace.Write("checked-discount.cs", """
            partial class CheckedDiscount : AsyncScript<Shop.DiscountContext, decimal>
            {
                protected override async Task<decimal> Run()
                {
                    if (await IsBlockedAsync(Customer.Id))
                    {
                        return 0m;
                    }

                    return Order.Total * 0.10m;
                }
            }
            """);

        AssertGenerated(workspace.Run());
    }

    [Fact]
    public void A_result_of_a_type_of_the_application_compiles()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Decision", Result: "Shop.DiscountDecision"));
        workspace.Write("decision.cs", """
            using Shop;

            partial class Decision : Script<DiscountContext, DiscountDecision>
            {
                protected override DiscountDecision Run() =>
                    Order.Total > 1000m
                        ? new DiscountDecision(Order.Total * 0.10m, "large order")
                        : new DiscountDecision(0m, "small order");
            }
            """);

        AssertGenerated(workspace.Run());
    }

    [Fact]
    public void A_throw_expression_body_compiles()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", """
            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() => throw new InvalidOperationException("not available");
            }
            """);

        AssertGenerated(workspace.Run());
    }

    [Fact]
    public void A_wrong_return_type_is_an_error()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        var path = workspace.Write("discount.cs", """
            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() => Customer.Id;
            }
            """);

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(
            [
                $"{path}(3,41): error CS0029: Cannot implicitly convert type 'string' to 'decimal' [the generated script does not compile: discount.csx, line 2]",
                $"1 script(s): 1 failed. Nothing was written to '{workspace.Output}'.",
            ],
            result.Lines);
    }

    [Fact]
    public void The_result_type_comes_from_the_assembly_and_not_from_the_text_of_the_class()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount", Result: "string"));
        var path = workspace.Write("discount.cs", """
            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() => Order.Total;
            }
            """);

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith($"{path}(3,41): error CS0029: Cannot implicitly convert type 'decimal' to 'string'", result.Lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_member_is_an_error()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        var path = workspace.Write("discount.cs", """
            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() => Order.Price;
            }
            """);

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith($"{path}(3,47): error CS1061: 'Order' does not contain a definition for 'Price'", result.Lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void An_import_makes_a_namespace_available()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Note", Result: "string"));
        var path = workspace.Write("note.cs", """
            partial class Note : Script<Shop.DiscountContext, string>
            {
                protected override string Run() => new StringBuilder("total ").Append(Order.Total).ToString();
            }
            """);

        var without = workspace.Run();
        var with = workspace.Run("--import", "System.Text");

        Assert.Equal(1, without.ExitCode);
        Assert.StartsWith($"{path}(3,44): error CS0246: The type or namespace name 'StringBuilder' could not be found", without.Lines[0], StringComparison.Ordinal);
        AssertGenerated(with);
    }

    [Fact]
    public void Without_the_default_imports_only_the_given_imports_are_available()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        var path = workspace.Write("discount.cs", """
            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() => new List<int> { 1, 2 }.Count;
            }
            """);

        var without = workspace.Run("--no-default-imports");
        var with = workspace.Run("--no-default-imports", "--import", "System.Collections.Generic");

        Assert.Equal(1, without.ExitCode);
        Assert.StartsWith($"{path}(3,45): error CS0246: The type or namespace name 'List<>' could not be found", without.Lines[0], StringComparison.Ordinal);
        AssertGenerated(with);
    }

    [Fact]
    public void Several_imports_can_be_given()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Note", Result: "string"));
        workspace.Write("note.cs", """
            partial class Note : Script<Shop.DiscountContext, string>
            {
                protected override string Run() =>
                    new StringBuilder().Append(Order.Total.ToString(CultureInfo.InvariantCulture)).ToString();
            }
            """);

        AssertGenerated(workspace.Run("--import", "System.Text", "--import", "System.Globalization"));
    }

    [Fact]
    public void A_reference_makes_an_assembly_available()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Tax"));
        var pricing = ShopAssemblies.BuildPricing(Path.Combine(workspace.Root, "lib"));
        var path = workspace.Write("tax.cs", """
            partial class Tax : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() => Order.Total * Shop.Pricing.Vat.Rate(Customer.Country);
            }
            """);

        var without = workspace.Run();
        var with = workspace.Run("--reference", pricing);

        Assert.Equal(1, without.ExitCode);
        Assert.StartsWith($"{path}(3,55): error CS0234: The type or namespace name 'Pricing' does not exist in the namespace 'Shop'", without.Lines[0], StringComparison.Ordinal);
        AssertGenerated(with);
    }

    [Fact]
    public void A_reference_that_is_also_a_dependency_of_the_scripts_is_accepted()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", """
            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() => Order.Total;
            }
            """);

        AssertGenerated(workspace.Run("--reference", Path.Combine(workspace.Bin, "Shop.dll")));
    }

    [Fact]
    public void A_reference_that_is_not_an_assembly_is_a_usage_error()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        var reference = Path.Combine(workspace.Root, "notes.dll");
        File.WriteAllText(reference, "not an assembly");

        var result = workspace.Run("--reference", reference);

        Assert.Equal(2, result.ExitCode);
        Assert.StartsWith($"The reference '{reference}' could not be loaded: ", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void SBT008_a_context_type_not_visible_outside_its_assembly()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount", Context: "Shop.HiddenContext"));
        var path = workspace.Write("discount.cs", """
            partial class Discount : Script<Shop.HiddenContext, decimal>
            {
                protected override decimal Run() => 1m;
            }
            """);

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(
            [
                $"{path}(1,15): error SBT008: The context type 'Shop.HiddenContext' is not visible outside its assembly, so the engine cannot run the script: make it and the types it is built from public",
                $"1 script(s): 1 failed. Nothing was written to '{workspace.Output}'.",
            ],
            result.Lines);
    }

    [Fact]
    public void SBT008_a_result_type_not_visible_outside_its_assembly()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Decision", Result: "System.Collections.Generic.List<Shop.HiddenContext>"));
        var path = workspace.Write("decision.cs", """
            partial class Decision : Script<Shop.DiscountContext, List<Shop.HiddenContext>>
            {
                protected override List<Shop.HiddenContext> Run() => new();
            }
            """);

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(
            $"{path}(1,15): error SBT008: The result type 'System.Collections.Generic.List`1[Shop.HiddenContext]' is not visible outside its assembly, so the engine cannot run the script: make it and the types it is built from public",
            result.Lines[0]);
    }

    [Fact]
    public void Every_compile_error_of_a_script_is_reported()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        var path = workspace.Write("discount.cs", """
            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run()
                {
                    var rate = Customer.Rate;
                    return Order.Price * rate;
                }
            }
            """);

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(3, result.Lines.Length);
        Assert.StartsWith($"{path}(5,29): error CS1061: 'Customer' does not contain a definition for 'Rate'", result.Lines[0], StringComparison.Ordinal);
        Assert.StartsWith($"{path}(6,22): error CS1061: 'Order' does not contain a definition for 'Price'", result.Lines[1], StringComparison.Ordinal);
    }

    internal static void AssertGenerated(ToolResult result)
    {
        Assert.True(result.ExitCode == 0, result.Output + result.Error);
        Assert.Matches(@"^1 script\(s\) generated and checked\.$", result.Lines[^1]);
    }
}
