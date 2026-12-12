using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ScriptBeam.Authoring.Tests.Fixtures;

namespace ScriptBeam.Authoring.Tests;

// Each test writes a script class whose Run uses members of the context by bare name, and checks that the project
// compiles with nullable enabled and every warning an error.
public class ContextMemberTests
{
    [Fact]
    public void Properties_of_the_context_are_used_by_name()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, """
            using Shop;

            partial class Discount : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => Order.Total > 1000m && Customer.Country == "IT" ? Order.Total * 0.10m : 0m;
            }
            """);

        run.AssertCompilesCleanly();
    }

    [Fact]
    public void Delegate_properties_of_the_context_are_called_like_methods()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, """
            using Shop;

            partial class CheckedDiscount : AsyncScript<DiscountContext, decimal>
            {
                protected override async Task<decimal> Run()
                {
                    if (await IsBlockedAsync(Customer.Id))
                    {
                        Log($"customer {Customer.Id} is blocked");
                        return 0m;
                    }

                    Cancellation.ThrowIfCancellationRequested();
                    return Order.Total * RateFor(Customer.Country);
                }
            }
            """);

        run.AssertCompilesCleanly();
    }

    [Fact]
    public void Static_members_of_the_context_are_used_by_name()
    {
        var run = GeneratorRun.For(Shop.EngineImports, """
            namespace Shop
            {
                public class PricingContext
                {
                    public const int MaxLines = 100;

                    public static readonly string DefaultCurrency = "EUR";

                    public static decimal VatRate { get; set; } = 0.22m;

                    public static decimal Round(decimal amount) => Math.Round(amount, 2);
                }
            }
            """, """
            using Shop;

            partial class Vat : Script<Shop.PricingContext, decimal>
            {
                protected override decimal Run()
                {
                    VatRate = 0.20m;
                    return Round(MaxLines * VatRate) + DefaultCurrency.Length;
                }
            }
            """);

        run.AssertCompilesCleanly();
        var source = run.Source("Vat.Context.g.cs");
        Assert.Contains("private const int MaxLines = 100;", source);
        Assert.Contains("private static readonly string DefaultCurrency = default!;", source);
        Assert.Contains("private static decimal VatRate { get => throw null!; set { } }", source);
        Assert.Contains("private static decimal Round(decimal amount) => throw null!;", source);
    }

    [Fact]
    public void Inherited_members_of_the_context_are_used_by_name()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, """
            namespace Shop
            {
                public abstract class ContextBase<TSubject>
                {
                    public TSubject Subject { get; init; } = default!;

                    public string Channel { get; init; } = "web";

                    public virtual decimal Rate() => 0.1m;
                }

                public class OrderRules : ContextBase<Order>
                {
                    public override decimal Rate() => 0.2m;

                    public int Attempt { get; init; }
                }
            }
            """, """
            using Shop;

            partial class Discount : Script<OrderRules, decimal>
            {
                protected override decimal Run() => Subject.Total * Rate() + Attempt + Channel.Length;
            }
            """);

        run.AssertCompilesCleanly();
        var source = run.Source("Discount.Context.g.cs");
        Assert.Contains("private global::Shop.Order Subject { get => throw null!; }", source);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(source, @"decimal Rate\(\)"));
    }

    [Fact]
    public void Members_of_base_interfaces_are_used_by_name_when_the_context_is_an_interface()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, """
            namespace Shop
            {
                public interface IHasOrder
                {
                    Order Order { get; }
                }

                public interface IHasCustomer
                {
                    Customer Customer { get; }

                    bool IsBlocked(string customerId);
                }

                public interface IDiscountContext : IHasOrder, IHasCustomer
                {
                    decimal Ceiling { get; set; }
                }
            }
            """, """
            using Shop;

            partial class Discount : Script<IDiscountContext, decimal>
            {
                protected override decimal Run()
                {
                    Ceiling = 50m;
                    return IsBlocked(Customer.Id) ? 0m : Math.Min(Order.Total * 0.1m, Ceiling);
                }
            }
            """);

        run.AssertCompilesCleanly();
    }

    [Fact]
    public void Generic_methods_keep_their_type_parameters_and_constraints()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, """
            namespace Shop
            {
                public class LookupContext
                {
                    public T Load<T>(string id) where T : class, new() => new T();

                    public TOut Convert<TIn, TOut>(TIn value, Func<TIn, TOut> convert) where TIn : notnull => convert(value);

                    public T Largest<T>(T left, T right) where T : struct, IComparable<T> => left.CompareTo(right) >= 0 ? left : right;

                    public int SizeOf<T>() where T : unmanaged => 0;
                }
            }
            """, """
            using Shop;

            partial class Lookup : Script<LookupContext, decimal>
            {
                protected override decimal Run()
                {
                    var order = Load<Order>("A-1");
                    var text = Convert(order.Total, total => total.ToString());
                    return Largest(order.Total, 10m) + text.Length + SizeOf<int>();
                }
            }
            """);

        run.AssertCompilesCleanly();
        var source = run.Source("Lookup.Context.g.cs");
        Assert.Contains("private T Load<T>(string id) where T : class, new() => throw null!;", source);
        Assert.Contains("where TIn : notnull", source);
        Assert.Contains("where T : struct, global::System.IComparable<T>", source);
        Assert.Contains("where T : unmanaged", source);
    }

    [Fact]
    public void A_generic_method_whose_constraint_breaks_is_rejected_as_in_a_script()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, """
            namespace Shop
            {
                public class LookupContext
                {
                    public T Load<T>(string id) where T : class, new() => new T();
                }
            }
            """, """
            using Shop;

            partial class Lookup : Script<LookupContext, int>
            {
                protected override int Run() => Load<int>("A-1");
            }
            """);

        Assert.Contains("CS0452", run.ErrorIds);
    }

    [Fact]
    public void Parameters_keep_ref_out_in_params_and_default_values()
    {
        var run = GeneratorRun.For(Shop.EngineImports, """
            using System.Threading;

            namespace Shop
            {
                public enum Tier { Standard, Gold }

                public class RateContext
                {
                    public bool TryGetRate(string country, out decimal rate)
                    {
                        rate = 0m;
                        return false;
                    }

                    public void Bump(ref int counter) => counter++;

                    public decimal Apply(in decimal amount) => amount;

                    public decimal Sum(params decimal[] amounts) => amounts.Sum();

                    public string Format(
                        decimal amount,
                        string currency = "EUR",
                        int digits = 2,
                        decimal factor = 1.5m,
                        double scale = 0.25,
                        char separator = ',',
                        bool rounded = true,
                        Tier tier = Tier.Gold,
                        string? note = null,
                        CancellationToken cancellation = default) => "";
                }
            }
            """, """
            using Shop;

            partial class Rates : Script<RateContext, decimal>
            {
                protected override decimal Run()
                {
                    var counter = 0;
                    Bump(ref counter);
                    var amount = 10m;
                    var text = Format(amount) + Format(amount, "USD", tier: Tier.Standard);
                    return TryGetRate("IT", out var rate) ? Apply(in amount) * rate : Sum(1m, 2m, counter) + text.Length;
                }
            }
            """);

        run.AssertCompilesCleanly();
        var source = run.Source("Rates.Context.g.cs");
        Assert.Contains("private bool TryGetRate(string country, out decimal rate) => throw null!;", source);
        Assert.Contains("private void Bump(ref int counter) => throw null!;", source);
        Assert.Contains("private decimal Apply(in decimal amount) => throw null!;", source);
        Assert.Contains("private decimal Sum(params decimal[] amounts) => throw null!;", source);
        Assert.Contains(
            "private string Format(decimal amount, string currency = \"EUR\", int digits = 2, decimal factor = 1.5m, double scale = 0.25d, " +
            "char separator = ',', bool rounded = true, global::Shop.Tier tier = (global::Shop.Tier)(1), string? note = default, " +
            "global::System.Threading.CancellationToken cancellation = default) => throw null!;",
            source);
    }

    [Fact]
    public void Default_values_of_a_context_from_a_referenced_assembly_are_kept()
    {
        var domain = CSharpCompilation.Create(
            "Shop",
            [CSharpSyntaxTree.ParseText("""
                namespace Shop
                {
                    public enum Tier : byte { Standard, Gold }

                    public class RateContext
                    {
                        public string Format(
                            decimal factor = -1.25m,
                            float weight = 0.5f,
                            long big = 5000000000,
                            uint small = 7,
                            Tier tier = Tier.Gold,
                            Tier? maybe = null,
                            int? limit = 3,
                            string text = "a \"quoted\"\nline") => "";
                    }
                }
                """, GeneratorRun.ParseOptions)],
            GeneratorRun.FrameworkReferences,
            GeneratorRun.CompilationOptions);
        using var image = new MemoryStream();
        Assert.True(domain.Emit(image).Success);

        var run = GeneratorRun.For(
            [Shop.EngineImports, """
            using Shop;

            partial class Rates : Script<RateContext, int>
            {
                protected override int Run() => Format().Length + Format(tier: Tier.Standard).Length;
            }
            """],
            [MetadataReference.CreateFromImage(image.ToArray())]);

        run.AssertCompilesCleanly();
        Assert.Contains(
            "private string Format(decimal factor = -1.25m, float weight = 0.5f, long big = 5000000000L, uint small = 7U, " +
            "global::Shop.Tier tier = (global::Shop.Tier)(1), global::Shop.Tier? maybe = default, int? limit = 3, " +
            "string text = \"a \\\"quoted\\\"\\nline\") => throw null!;",
            run.Source("Rates.Context.g.cs"));
    }

    [Fact]
    public void Default_values_that_are_not_numbers_or_infinite_are_written_as_named_constants()
    {
        var both = ScriptAndClass.Compile(
            """
            namespace Shop
            {
                public class ScaleContext
                {
                    public double Scale(
                        double factor = double.NaN,
                        double high = double.PositiveInfinity,
                        double low = double.NegativeInfinity,
                        float weight = float.NaN,
                        float top = float.PositiveInfinity,
                        float bottom = float.NegativeInfinity) => factor;
                }
            }
            """,
            "Shop.ScaleContext",
            typeof(double),
            "return Scale() + Scale(1d, top: 2f);");

        both.AssertBothCompile();
        Assert.Contains(
            "private double Scale(double factor = double.NaN, double high = double.PositiveInfinity, double low = double.NegativeInfinity, " +
            "float weight = float.NaN, float top = float.PositiveInfinity, float bottom = float.NegativeInfinity) => throw null!;",
            both.GeneratedSource);
    }

    [Fact]
    public void Scoped_and_ref_readonly_parameters_are_kept()
    {
        var both = ScriptAndClass.Compile(
            """
            namespace Shop
            {
                public class SpanContext
                {
                    public int Sum(scoped ReadOnlySpan<int> values) => values.Length;

                    public int Peek(ref readonly int value) => value;

                    public void Fill(scoped ref Span<int> target)
                    {
                    }
                }
            }
            """,
            "Shop.SpanContext",
            typeof(int),
            "ReadOnlySpan<int> values = [1, 2]; Span<int> target = stackalloc int[2]; Fill(ref target); var x = 1; return Sum(values) + Peek(in x) + Peek(ref x);");

        both.AssertBothCompile();
        Assert.Contains("private int Sum(scoped global::System.ReadOnlySpan<int> values) => throw null!;", both.GeneratedSource);
        Assert.Contains("private int Peek(ref readonly int value) => throw null!;", both.GeneratedSource);
        Assert.Contains("private void Fill(scoped ref global::System.Span<int> target) => throw null!;", both.GeneratedSource);
    }

    [Fact]
    public void Static_abstract_and_static_virtual_interface_members_are_left_out()
    {
        var run = GeneratorRun.For(Shop.EngineImports, """
            namespace Shop
            {
                public interface IPricing
                {
                    static abstract decimal BaseRate { get; }

                    static virtual decimal Surcharge() => 0m;

                    decimal Total { get; }
                }
            }
            """, """
            using Shop;

            partial class Pricing : Script<IPricing, decimal>
            {
                protected override decimal Run() => Total;
            }
            """);

        // Such an interface cannot be a type argument; that is the only error, and the generated file adds none.
        Assert.Equal(["CS8920"], run.ErrorIds);
        var source = run.Source("Pricing.Context.g.cs");
        Assert.Contains("private decimal Total { get => throw null!; }", source);
        Assert.DoesNotContain("BaseRate", source);
        Assert.DoesNotContain("Surcharge", source);
    }

    [Fact]
    public void Members_of_any_type_shape_are_written_so_that_they_compile()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, """
            namespace Shop
            {
                public class ReportContext
                {
                    private decimal total;

                    public (int Count, string Name) Summary { get; init; }

                    public int? Limit { get; init; }

                    public Order[] History { get; init; } = [];

                    public Dictionary<string, List<Order?>> ByCustomer { get; init; } = new();

                    public Settings Options { get; init; } = new();

                    public ref decimal Total => ref total;

                    public ref readonly decimal Frozen => ref total;

                    public ref decimal Find(string id) => ref total;

                    public class Settings
                    {
                        public bool Verbose { get; init; }
                    }
                }
            }
            """, """
            using Shop;

            partial class Report : Script<ReportContext, decimal>
            {
                protected override decimal Run()
                {
                    Total = 10m;
                    Find("A-1") += 1m;
                    var (count, name) = Summary;
                    ReportContext.Settings options = Options;
                    return count + name.Length + (Limit ?? 0) + History.Length + ByCustomer.Count + (options.Verbose ? 1 : 0) + Frozen;
                }
            }
            """);

        run.AssertCompilesCleanly();
    }

    [Fact]
    public void A_record_context_is_used_by_name()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, """
            namespace Shop
            {
                public record CheckoutContext(Order Order, Customer Customer)
                {
                    public decimal Rate { get; init; } = 0.1m;
                }
            }
            """, """
            using Shop;

            partial class Checkout : Script<CheckoutContext, decimal>
            {
                protected override decimal Run() => Customer.IsVip ? Order.Total * Rate : 0m;
            }
            """);

        run.AssertCompilesCleanly();
    }

    [Fact]
    public void A_member_hidden_by_a_member_of_a_derived_context_type_is_left_out()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, """
            namespace Shop
            {
                public class BaseContext
                {
                    public object Subject { get; init; } = new();

                    public decimal Rate(string country) => 0m;

                    public decimal Rate(string country, Customer customer) => 0m;
                }

                public class OrderContext : BaseContext
                {
                    public new Order Subject { get; init; } = new();

                    public new decimal Rate(string country) => 1m;
                }
            }
            """, """
            using Shop;

            partial class Discount : Script<OrderContext, decimal>
            {
                protected override decimal Run() => Subject.Total * Rate("IT") + Rate("IT", new Customer());
            }
            """);

        run.AssertCompilesCleanly();
        var source = run.Source("Discount.Context.g.cs");
        Assert.Contains("private global::Shop.Order Subject", source);
        Assert.DoesNotContain("private object Subject", source);
        Assert.Contains("private decimal Rate(string country) => throw null!;", source);
        Assert.Contains("private decimal Rate(string country, global::Shop.Customer customer) => throw null!;", source);
    }

    [Fact]
    public void Nullable_annotations_of_the_context_are_kept()
    {
        var run = GeneratorRun.For(Shop.EngineImports, """
            namespace Shop
            {
                public class NoteContext
                {
                    public string? Note { get; init; }

                    public string Name { get; init; } = "";

                    public List<string?> Tags { get; init; } = [];

                    public string? Find(string? key) => key;
                }
            }
            """, """
            using Shop;

            partial class Notes : Script<NoteContext, int>
            {
                protected override int Run() => (Note?.Length ?? 0) + Name.Length + Tags.Count + (Find(null)?.Length ?? 0);
            }
            """);

        run.AssertCompilesCleanly();
        var source = run.Source("Notes.Context.g.cs");
        Assert.Contains("private string? Note { get => throw null!; }", source);
        Assert.Contains("private global::System.Collections.Generic.List<string?> Tags { get => throw null!; }", source);
        Assert.Contains("private string? Find(string? key) => throw null!;", source);
    }

    [Fact]
    public void Dereferencing_a_nullable_context_member_is_a_nullable_warning()
    {
        var run = GeneratorRun.For(Shop.EngineImports, """
            namespace Shop
            {
                public class NoteContext
                {
                    public string? Note { get; init; }
                }
            }
            """, """
            using Shop;

            partial class Notes : Script<NoteContext, int>
            {
                protected override int Run() => Note.Length;
            }
            """);

        Assert.Equal(["CS8602"], run.ErrorIds);
    }

    [Fact]
    public void Members_whose_names_are_keywords_are_escaped()
    {
        var run = GeneratorRun.For(Shop.EngineImports, """
            namespace Shop
            {
                public class KeywordContext
                {
                    public int @checked { get; set; }

                    public string @default() => "";
                }
            }
            """, """
            using Shop;

            partial class Keywords : Script<KeywordContext, int>
            {
                protected override int Run() => @checked + @default().Length;
            }
            """);

        run.AssertCompilesCleanly();
    }

    [Fact]
    public void A_context_from_a_referenced_assembly_is_used_by_name()
    {
        var domain = CSharpCompilation.Create(
            "Shop",
            [CSharpSyntaxTree.ParseText(Shop.Domain, GeneratorRun.ParseOptions)],
            GeneratorRun.FrameworkReferences,
            GeneratorRun.CompilationOptions);
        using var image = new MemoryStream();
        var emitted = domain.Emit(image);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));

        var run = GeneratorRun.For(
            [Shop.EngineImports, """
            using Shop;

            partial class CheckedDiscount : AsyncScript<DiscountContext, decimal>
            {
                protected override async Task<decimal> Run()
                {
                    if (await IsBlockedAsync(Customer.Id))
                    {
                        Log("blocked");
                        return 0m;
                    }

                    return Order.Total * RateFor(Customer.Country);
                }
            }
            """],
            [MetadataReference.CreateFromImage(image.ToArray())]);

        run.AssertCompilesCleanly();
    }
}
