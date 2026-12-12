using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ScriptBeam.Authoring.Tests.Fixtures;

namespace ScriptBeam.Authoring.Tests;

public class DiagnosticTests
{
    [Theory]
    [InlineData("class Discount : Script<DiscountContext, decimal>")]
    [InlineData("file partial class Discount : Script<DiscountContext, decimal>")]
    [InlineData("partial class Discount<TResult> : Script<DiscountContext, TResult>")]
    public void SBA001_is_reported_on_a_script_class_that_is_not_partial_or_is_file_local_or_generic(string declaration)
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, $$"""
            using Shop;

            {{declaration}}
            {
                protected override decimal Run() => 0m;
            }
            """.Replace("override decimal", declaration.Contains("<TResult>") ? "override TResult" : "override decimal")
               .Replace("=> 0m", declaration.Contains("<TResult>") ? "=> default!" : "=> 0m"));

        var diagnostic = Assert.Single(run.GeneratorDiagnostics);
        AssertDiagnostic(diagnostic, "SBA001", DiagnosticSeverity.Error, ClassIdentifier(run, "Discount"));
        Assert.Equal(
            "The script class 'Discount' must be a top-level, non-generic class declared 'partial' and not 'file', so that the members of its context can be added to it",
            diagnostic.GetMessage());
        Assert.Equal(["ScriptBeam.Authoring.g.cs"], run.HintNames);
    }

    [Fact]
    public void SBA001_is_reported_on_a_nested_script_class()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, """
            using Shop;

            partial class Rules
            {
                partial class Discount : Script<DiscountContext, decimal>
                {
                    protected override decimal Run() => 0m;
                }
            }
            """);

        var diagnostic = Assert.Single(run.GeneratorDiagnostics);
        AssertDiagnostic(diagnostic, "SBA001", DiagnosticSeverity.Error, ClassIdentifier(run, "Discount"));
        Assert.Equal(["ScriptBeam.Authoring.g.cs"], run.HintNames);
    }

    [Fact]
    public void SBA002_is_reported_for_a_context_member_named_like_the_script_class()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, """
            namespace Rules;

            partial class Customer : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() => Order.Total;
            }
            """);

        var diagnostic = Assert.Single(run.GeneratorDiagnostics);
        AssertDiagnostic(diagnostic, "SBA002", DiagnosticSeverity.Warning, ClassIdentifier(run, "Customer"));
        Assert.Equal(
            "The context member 'Customer' cannot be used by name in the script class 'Customer' because the name is taken by the class itself",
            diagnostic.GetMessage());

        var source = run.Source("Rules.Customer.Context.g.cs");
        Assert.DoesNotContain(" Customer {", source);
        Assert.Contains(" Order {", source);
        Assert.Empty(run.CompilationProblems);
    }

    [Fact]
    public void SBA002_is_reported_for_a_context_member_named_Run()
    {
        var run = GeneratorRun.For(Shop.EngineImports, """
            namespace Shop
            {
                public class JobContext
                {
                    public bool Run { get; init; }

                    public int Attempt { get; init; }
                }
            }
            """, """
            using Shop;

            partial class Job : Script<JobContext, int>
            {
                protected override int Run() => Attempt;
            }
            """);

        var diagnostic = Assert.Single(run.GeneratorDiagnostics);
        AssertDiagnostic(diagnostic, "SBA002", DiagnosticSeverity.Warning, ClassIdentifier(run, "Job"));
        Assert.Equal(
            "The context member 'Run' cannot be used by name in the script class 'Job' because the name is taken by the class itself",
            diagnostic.GetMessage());
        Assert.Empty(run.CompilationProblems);
    }

    [Fact]
    public void SBA002_is_reported_for_a_parameterless_context_method_named_Run()
    {
        var run = GeneratorRun.For(Shop.EngineImports, """
            namespace Shop
            {
                public class JobContext
                {
                    public int Run() => 0;
                }
            }
            """, """
            using Shop;

            partial class Job : Script<JobContext, int>
            {
                protected override int Run() => 1;
            }
            """);

        Assert.Equal("SBA002", Assert.Single(run.GeneratorDiagnostics).Id);
        Assert.Empty(run.CompilationProblems);
    }

    [Fact]
    public void A_context_method_named_Run_with_parameters_is_an_overload_and_is_used_by_name()
    {
        var run = GeneratorRun.For(Shop.EngineImports, """
            namespace Shop
            {
                public class JobContext
                {
                    public int Run(string step) => step.Length;
                }
            }
            """, """
            using Shop;

            partial class Job : Script<JobContext, int>
            {
                protected override int Run() => Run("pack");
            }
            """);

        run.AssertCompilesCleanly();
    }

    [Fact]
    public void SBA002_is_reported_once_for_a_context_method_with_overloads_named_like_the_script_class()
    {
        var run = GeneratorRun.For(Shop.EngineImports, """
            namespace Shop
            {
                public class JobContext
                {
                    public int Pack(string sku) => 0;

                    public int Pack(string sku, int quantity) => quantity;
                }
            }
            """, """
            using Shop;

            partial class Pack : Script<JobContext, int>
            {
                protected override int Run() => 1;
            }
            """);

        Assert.Equal("SBA002", Assert.Single(run.GeneratorDiagnostics).Id);
        Assert.Empty(run.CompilationProblems);
    }

    [Fact]
    public void SBA002_is_reported_for_a_context_member_whose_name_the_class_declares_itself()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, """
            using Shop;

            partial class Discount : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => Order.Total * RateFor;

                private decimal RateFor => 0.1m;
            }
            """);

        var diagnostic = Assert.Single(run.GeneratorDiagnostics);
        AssertDiagnostic(diagnostic, "SBA002", DiagnosticSeverity.Warning, ClassIdentifier(run, "Discount"));
        Assert.Contains("'RateFor'", diagnostic.GetMessage());
        Assert.Empty(run.CompilationProblems);
    }

    // The script class is declared in the last source of the run.
    [Theory]
    [InlineData("public bool Has((int a, int b) pair) => true;", "private bool Has((int c, int d) other) => false;")]
    [InlineData("public void Put(object value) { }", "private void Put(dynamic value) { }")]
    [InlineData("public void Put(List<(string Sku, int Quantity)> lines) { }", "private void Put(List<(string, int)> items) { }")]
    [InlineData("public void Put(nint value) { }", "private void Put(System.IntPtr value) { }")]
    [InlineData("public void Put(string? value) { }", "private void Put(string value) { }")]
    public void SBA002_is_reported_for_a_context_method_with_the_same_signature_as_a_method_of_the_class(string contextMethod, string classMethod)
    {
        var run = GeneratorRun.For(Shop.EngineImports, $$"""
            namespace Shop
            {
                public class StockContext
                {
                    {{contextMethod}}
                }
            }
            """, $$"""
            using Shop;

            partial class Stock : Script<StockContext, int>
            {
                protected override int Run() => 0;

                {{classMethod}}
            }
            """);

        Assert.Equal("SBA002", Assert.Single(run.GeneratorDiagnostics).Id);
        Assert.Empty(run.CompilationProblems);
    }

    [Fact]
    public void A_context_method_that_overloads_a_method_of_the_class_is_exposed()
    {
        var run = GeneratorRun.For(Shop.EngineImports, """
            namespace Shop
            {
                public class StockContext
                {
                    public int Put(string sku) => 1;
                }
            }
            """, """
            using Shop;

            partial class Stock : Script<StockContext, int>
            {
                protected override int Run() => Put("A-1") + Put(2);

                private int Put(int quantity) => quantity;
            }
            """);

        run.AssertCompilesCleanly();
    }

    private static Location ClassIdentifier(GeneratorRun run, string name) =>
        run.Input.SyntaxTrees.Last()
            .GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(declaration => declaration.Identifier.ValueText == name)
            .Identifier.GetLocation();

    private static void AssertDiagnostic(Diagnostic diagnostic, string id, DiagnosticSeverity severity, Location expected)
    {
        Assert.Equal(id, diagnostic.Id);
        Assert.Equal(severity, diagnostic.DefaultSeverity);
        Assert.Equal(expected.SourceSpan, diagnostic.Location.SourceSpan);
        Assert.Equal(expected.GetLineSpan(), diagnostic.Location.GetLineSpan());
    }
}
