using Microsoft.CodeAnalysis;
using ScriptBeam.Authoring.Tests.Fixtures;

namespace ScriptBeam.Authoring.Tests;

public class BaseClassTests
{
    [Fact]
    public void The_base_classes_are_added_to_a_project_without_scripts()
    {
        var run = GeneratorRun.For("class Unrelated { }");

        Assert.Equal(["ScriptBeam.Authoring.g.cs"], run.HintNames);
        run.AssertCompilesCleanly();
    }

    [Theory]
    [InlineData("Script")]
    [InlineData("AsyncScript")]
    public void A_base_class_is_internal_abstract_generic_over_a_class_context_in_the_authoring_namespace(string name)
    {
        var run = GeneratorRun.For("class Unrelated { }");

        var type = run.Output.GetTypeByMetadataName($"ScriptBeam.Authoring.{name}`2");

        Assert.NotNull(type);
        Assert.Equal(Accessibility.Internal, type.DeclaredAccessibility);
        Assert.True(type.IsAbstract);
        Assert.True(type.TypeParameters[0].HasReferenceTypeConstraint);
        Assert.Equal(["TContext", "TResult"], type.TypeParameters.Select(parameter => parameter.Name));
    }

    [Fact]
    public void Run_of_Script_is_protected_abstract_and_returns_the_result()
    {
        var run = GeneratorRun.For("class Unrelated { }");

        var method = run.Output.GetTypeByMetadataName("ScriptBeam.Authoring.Script`2")!.GetMembers("Run").OfType<IMethodSymbol>().Single();

        Assert.Equal(Accessibility.Protected, method.DeclaredAccessibility);
        Assert.True(method.IsAbstract);
        Assert.Empty(method.Parameters);
        Assert.Equal("TResult", method.ReturnType.ToDisplayString());
    }

    [Fact]
    public void Run_of_AsyncScript_is_protected_abstract_and_returns_a_task_of_the_result()
    {
        var run = GeneratorRun.For("class Unrelated { }");

        var method = run.Output.GetTypeByMetadataName("ScriptBeam.Authoring.AsyncScript`2")!.GetMembers("Run").OfType<IMethodSymbol>().Single();

        Assert.Equal(Accessibility.Protected, method.DeclaredAccessibility);
        Assert.True(method.IsAbstract);
        Assert.Empty(method.Parameters);
        Assert.Equal("System.Threading.Tasks.Task<TResult>", method.ReturnType.ToDisplayString());
    }

    [Fact]
    public void A_class_deriving_from_Script_compiles()
    {
        var run = GeneratorRun.For(Shop.Domain, Shop.EngineImports, """
            using Shop;

            partial class Discount : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => 0m;
            }
            """);

        run.AssertCompilesCleanly();
    }

    [Fact]
    public void A_class_deriving_from_AsyncScript_compiles()
    {
        var run = GeneratorRun.For(Shop.Domain, Shop.EngineImports, """
            using Shop;

            partial class CheckedDiscount : AsyncScript<DiscountContext, decimal>
            {
                protected override async Task<decimal> Run()
                {
                    await Task.Yield();
                    return 0m;
                }
            }
            """);

        run.AssertCompilesCleanly();
    }

    [Fact]
    public void The_base_classes_need_no_using_directive_of_the_project()
    {
        var run = GeneratorRun.For("""
            partial class Discount : ScriptBeam.Authoring.AsyncScript<string, int>
            {
                protected override System.Threading.Tasks.Task<int> Run() => System.Threading.Tasks.Task.FromResult(0);
            }
            """);

        run.AssertCompilesCleanly();
    }
}
