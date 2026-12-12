using ScriptBeam.Authoring.Tests.Fixtures;

namespace ScriptBeam.Authoring.Tests;

// Only a class whose base class is one of the two generated base classes is a script class.
public class DetectionTests
{
    [Fact]
    public void A_class_that_does_not_derive_from_a_base_class_gets_no_context_file()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, """
            using Shop;

            partial class Discount : IComparable<Discount>
            {
                public int CompareTo(Discount? other) => 0;
            }

            partial class Pricing
            {
            }

            partial class Checkout : DiscountContext
            {
            }
            """);

        run.AssertCompilesCleanly();
        Assert.Equal(["ScriptBeam.Authoring.g.cs"], run.HintNames);
    }

    [Theory]
    [InlineData("Script")]
    [InlineData("AsyncScript")]
    public void A_class_deriving_from_another_type_of_the_same_name_gets_no_context_file(string name)
    {
        var run = GeneratorRun.For(Shop.Domain, $$"""
            namespace Shop.Jobs
            {
                public abstract class {{name}}<TContext, TResult>
                {
                    public abstract TResult Run();
                }

                public partial class Discount : {{name}}<DiscountContext, decimal>
                {
                    public override decimal Run() => 0m;
                }
            }
            """);

        run.AssertCompilesCleanly();
        Assert.Equal(["ScriptBeam.Authoring.g.cs"], run.HintNames);
    }

    [Fact]
    public void A_class_deriving_from_a_script_class_gets_no_context_file()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, """
            using Shop;

            abstract partial class DiscountBase : Script<DiscountContext, decimal>
            {
            }

            partial class Discount : DiscountBase
            {
                protected override decimal Run() => 0m;
            }
            """);

        run.AssertCompilesCleanly();
        Assert.Equal(["ScriptBeam.Authoring.g.cs", "DiscountBase.Context.g.cs"], run.HintNames);
    }

    // Authoring is an alias of the namespace, not of the base class: the base class is still written by its own name.
    [Theory]
    [InlineData("Script<DiscountContext, decimal>")]
    [InlineData("ScriptBeam.Authoring.Script<DiscountContext, decimal>")]
    [InlineData("global::ScriptBeam.Authoring.Script<DiscountContext, decimal>")]
    [InlineData("Authoring.Script<DiscountContext, decimal>")]
    [InlineData("Authoring::Script<DiscountContext, decimal>")]
    public void A_base_class_written_plain_qualified_or_alias_qualified_makes_a_script_class(string baseClass)
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, $$"""
            using Shop;
            using Authoring = ScriptBeam.Authoring;

            partial class Discount : {{baseClass}}
            {
                protected override decimal Run() => Order.Total;
            }
            """);

        run.AssertCompilesCleanly();
        Assert.Equal(["ScriptBeam.Authoring.g.cs", "Discount.Context.g.cs"], run.HintNames);
    }

    // By design: the rule is read on syntax, and an alias of the whole constructed base class hides its name.
    [Fact]
    public void A_class_whose_base_is_an_alias_of_the_whole_base_class_is_not_a_script_class()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, """
            using Shop;
            using DiscountScript = ScriptBeam.Authoring.Script<Shop.DiscountContext, decimal>;

            partial class Discount : DiscountScript
            {
                protected override decimal Run() => 0m;
            }
            """);

        run.AssertCompilesCleanly();
        Assert.Equal(["ScriptBeam.Authoring.g.cs"], run.HintNames);
    }

    [Fact]
    public void A_script_class_with_an_unknown_context_type_gets_no_context_file_and_no_generator_diagnostic()
    {
        var run = GeneratorRun.For(Shop.EngineImports, """
            partial class Discount : Script<MissingContext, decimal>
            {
                protected override decimal Run() => 0m;
            }
            """);

        Assert.Empty(run.GeneratorDiagnostics);
        Assert.Equal(["ScriptBeam.Authoring.g.cs"], run.HintNames);
        Assert.Equal(["CS0246"], run.ErrorIds);
    }
}
