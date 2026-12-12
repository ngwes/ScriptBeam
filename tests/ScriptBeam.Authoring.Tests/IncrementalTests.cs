using System.Collections;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ScriptBeam.Authoring.Tests.Fixtures;

namespace ScriptBeam.Authoring.Tests;

// The generator runs on every edit in the IDE. When a script class and its context have not changed, the outputs of
// the previous run are reused instead of being generated again.
public class IncrementalTests
{
    private const string Discount = """
        using Shop;

        partial class Discount : Script<DiscountContext, decimal>
        {
            protected override decimal Run() => Order.Total * 0.10m;
        }
        """;

    private const string OtherScriptClasses = """
        using Shop;

        partial class Pricing : Script<DiscountContext, decimal>
        {
            protected override decimal Run() => 1m;
        }

        class Checkout : Script<DiscountContext, decimal>
        {
            protected override decimal Run() => 0m;
        }
        """;

    [Fact]
    public void A_second_run_on_the_same_compilation_reuses_every_output()
    {
        var first = GeneratorRun.For(Shop.EngineImports, Shop.Domain, Discount, OtherScriptClasses);

        var second = first.RunAgain(first.Input);

        Assert.All(ScriptClassOutputs(second), output => Assert.Equal(IncrementalStepRunReason.Cached, output.Reason));
        Assert.All(SourceOutputs(second), output => Assert.Equal(IncrementalStepRunReason.Cached, output.Reason));
        Assert.Equal(3, ScriptClassOutputs(second).Count);
    }

    [Fact]
    public void A_second_run_after_an_unrelated_edit_reuses_the_outputs_of_the_script_classes()
    {
        var first = GeneratorRun.For(Shop.EngineImports, Shop.Domain, Discount, OtherScriptClasses);
        var edited = first.Input.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText("namespace Shop { public class Coupon { public string Code { get; init; } = \"\"; } }", GeneratorRun.ParseOptions, "Coupon.cs"));

        var second = first.RunAgain(edited);

        // The script classes are described again on the new compilation; the descriptions compare equal to the previous
        // ones, so nothing downstream runs again.
        Assert.All(
            ScriptClassOutputs(second),
            output => Assert.Contains(output.Reason, new[] { IncrementalStepRunReason.Cached, IncrementalStepRunReason.Unchanged }));
        Assert.All(SourceOutputs(second), output => Assert.Equal(IncrementalStepRunReason.Cached, output.Reason));
        Assert.Equal(3, ScriptClassOutputs(second).Count);
        Assert.Empty(second.CompilationProblems);
    }

    [Fact]
    public void A_second_run_after_an_edit_of_the_body_of_Run_reuses_the_outputs()
    {
        var first = GeneratorRun.For(Shop.EngineImports, Shop.Domain, Discount, OtherScriptClasses);
        var script = first.Input.SyntaxTrees.ElementAt(2);
        var edited = first.Input.ReplaceSyntaxTree(
            script,
            CSharpSyntaxTree.ParseText(
                Discount.Replace("Order.Total * 0.10m", "Order.Total > 1000m ? Order.Total * 0.15m : 0m"),
                GeneratorRun.ParseOptions,
                script.FilePath));

        var second = first.RunAgain(edited);

        Assert.All(
            ScriptClassOutputs(second),
            output => Assert.Contains(output.Reason, new[] { IncrementalStepRunReason.Cached, IncrementalStepRunReason.Unchanged }));
        Assert.All(SourceOutputs(second), output => Assert.Equal(IncrementalStepRunReason.Cached, output.Reason));
        Assert.Equal(3, ScriptClassOutputs(second).Count);
        Assert.Empty(second.CompilationProblems);
    }

    [Fact]
    public void A_second_run_after_a_change_of_the_context_generates_the_context_file_again()
    {
        var first = GeneratorRun.For(Shop.EngineImports, Shop.Domain, Discount);
        var domain = first.Input.SyntaxTrees.ElementAt(1);
        var edited = first.Input.ReplaceSyntaxTree(
            domain,
            CSharpSyntaxTree.ParseText(
                Shop.Domain.Replace("public CancellationToken Cancellation { get; init; }", "public CancellationToken Cancellation { get; init; }\n\npublic string Channel { get; init; } = \"\";"),
                GeneratorRun.ParseOptions,
                domain.FilePath));

        var second = first.RunAgain(edited);

        Assert.Equal(IncrementalStepRunReason.Modified, Assert.Single(ScriptClassOutputs(second)).Reason);
        Assert.Contains("private string Channel { get => throw null!; }", second.Source("Discount.Context.g.cs"));
    }

    [Fact]
    public void The_pipeline_carries_no_symbols_syntax_or_compilations()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, Discount, OtherScriptClasses);

        foreach (var step in run.Result.TrackedSteps[ScriptAuthoringGenerator.ScriptClassesStep])
        {
            foreach (var (value, _) in step.Outputs)
            {
                AssertHoldsOnlyValues(value, depth: 0);
            }
        }
    }

    private static IReadOnlyList<(object Value, IncrementalStepRunReason Reason)> ScriptClassOutputs(GeneratorRun run) =>
        run.Result.TrackedSteps[ScriptAuthoringGenerator.ScriptClassesStep].SelectMany(step => step.Outputs).ToArray();

    private static IReadOnlyList<(object Value, IncrementalStepRunReason Reason)> SourceOutputs(GeneratorRun run) =>
        run.Result.TrackedOutputSteps.SelectMany(pair => pair.Value).SelectMany(step => step.Outputs).ToArray();

    private static readonly Type[] Forbidden =
        [typeof(ISymbol), typeof(SyntaxNode), typeof(SyntaxTree), typeof(SemanticModel), typeof(Compilation), typeof(Location)];

    private static void AssertHoldsOnlyValues(object? value, int depth)
    {
        if (value is null || value is string || value.GetType().IsPrimitive || value.GetType().IsEnum || value is DiagnosticDescriptor)
        {
            return;
        }

        Assert.True(depth < 10, $"The model is nested too deeply at {value.GetType()}.");
        Assert.DoesNotContain(Forbidden, forbidden => forbidden.IsInstanceOfType(value));

        if (value is IEnumerable items)
        {
            foreach (var item in items)
            {
                AssertHoldsOnlyValues(item, depth + 1);
            }

            return;
        }

        foreach (var property in value.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (property.GetIndexParameters().Length == 0)
            {
                AssertHoldsOnlyValues(property.GetValue(value), depth + 1);
            }
        }
    }
}
