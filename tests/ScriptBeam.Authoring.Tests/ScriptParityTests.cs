using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ScriptBeam.Authoring.Tests.Fixtures;

namespace ScriptBeam.Authoring.Tests;

// What compiles as a script against a context compiles in Run, and what a script rejects, Run rejects: each test
// compiles the same code both ways.
public class ScriptParityTests
{
    private const string Pointers = """
        namespace Shop
        {
            public unsafe class BufferContext
            {
                public int* Cursor;

                public delegate*<int, void> Callback;

                public int* Current => Cursor;

                public void Write(char* text, int length)
                {
                }

                public int Count { get; init; } = 3;
            }
        }
        """;

    [Fact]
    public void Members_with_pointer_types_are_left_out()
    {
        var both = ScriptAndClass.Compile(Pointers, "Shop.BufferContext", typeof(int), "return Count;");

        both.AssertBothCompile();
        Assert.DoesNotContain("Cursor", both.GeneratedSource);
        Assert.DoesNotContain("Callback", both.GeneratedSource);
        Assert.DoesNotContain("Current", both.GeneratedSource);
        Assert.DoesNotContain("Write", both.GeneratedSource);
    }

    [Fact]
    public void A_framework_context_with_pointer_overloads_compiles()
    {
        var run = GeneratorRun.For(Shop.EngineImports, """
            partial class Builder : Script<System.Text.StringBuilder, int>
            {
                protected override int Run() => Append('a').Append("b", 0, 1).Length;
            }
            """);

        run.AssertCompilesCleanly();
    }

    private const string Fields = """
        namespace Shop
        {
            public struct Point
            {
                public int X;

                public int Y;
            }

            public class CounterContext
            {
                public const int Max = 5;

                public const decimal Rate = 0.25m;

                public const string Label = "orders";

                public int Counter;

                public Point Position;

                public readonly decimal Ceiling = 500m;

                public static readonly string Currency = "EUR";

                public static int Created;

                public string Note = "";
            }
        }
        """;

    [Theory]
    [InlineData("switch (Counter) { case Max: return 1; default: return 0; }")]
    [InlineData("const decimal twice = Rate * 2; return (int)twice + Label.Length;")]
    [InlineData("System.Threading.Interlocked.Increment(ref Counter); return Counter;")]
    [InlineData("Position.X = 1; Position.Y += 2; return Position.X;")]
    [InlineData("Created++; Note = \"checked\"; return Created + Note.Length + Currency.Length + (int)Ceiling;")]
    [InlineData("ref int counter = ref Counter; counter = 2; return Counter;")]
    public void Fields_and_constants_bind_as_fields_and_constants(string body)
    {
        var both = ScriptAndClass.Compile(Fields, "Shop.CounterContext", typeof(int), body);

        both.AssertBothCompile();
    }

    [Theory]
    [InlineData("Ceiling = 1m; return 0;")]
    [InlineData("Currency = \"USD\"; return 0;")]
    [InlineData("Max = 1; return 0;")]
    public void Readonly_fields_and_constants_cannot_be_assigned(string body)
    {
        var both = ScriptAndClass.Compile(Fields, "Shop.CounterContext", typeof(int), body);

        both.AssertBothFail();
    }

    [Fact]
    public void Fields_and_constants_are_written_as_fields_and_constants()
    {
        var both = ScriptAndClass.Compile(Fields, "Shop.CounterContext", typeof(int), "return 0;");

        var source = both.GeneratedSource;
        Assert.Contains("private const int Max = 5;", source);
        Assert.Contains("private const decimal Rate = 0.25m;", source);
        Assert.Contains("private const string Label = \"orders\";", source);
        Assert.Contains("private int Counter;", source);
        Assert.Contains("private global::Shop.Point Position;", source);
        Assert.Contains("private readonly decimal Ceiling;", source);
        Assert.Contains("private static readonly string Currency = default!;", source);
        Assert.Contains("private static int Created;", source);
        Assert.Contains("private string Note = default!;", source);
    }

    private const string Nullable = """
        namespace Shop
        {
            public class LookupContext
            {
                public string? Name { get; set; }

                [AllowNull]
                public string Label { get; set; } = "";

                [DisallowNull]
                public string? Code { get; set; }

                [MaybeNull]
                public string Maybe { get; init; } = "";

                [NotNull]
                public string? Ensured { get; set; } = "";

                [MemberNotNullWhen(true, nameof(Name))]
                public bool HasName => Name is not null;

                public bool TryGet(string key, [NotNullWhen(true)] out string? value)
                {
                    value = key;
                    return true;
                }

                public bool TryFind(string key, [MaybeNullWhen(false)] out string value)
                {
                    value = key;
                    return true;
                }

                [return: NotNullIfNotNull(nameof(text))]
                public string? Trim(string? text) => text?.Trim();

                [MemberNotNull(nameof(Name))]
                public void Load() => Name = "loaded";

                [DoesNotReturn]
                public void Fail() => throw new InvalidOperationException();

                public void Check([DoesNotReturnIf(false)] bool condition)
                {
                }

                public void Fill([NotNull] ref string? text) => text ??= "";
            }
        }
        """;

    [Theory]
    [InlineData("if (TryGet(\"a\", out var value)) return value.Length; return 0;")]
    [InlineData("if (TryFind(\"a\", out var value)) return value.Length; return 0;")]
    [InlineData("return Trim(\"a\").Length;")]
    [InlineData("string? text = Name; if (text is null) Fail(); return text.Length;")]
    [InlineData("string? text = Name; Check(text is not null); return text.Length;")]
    [InlineData("string? text = null; Fill(ref text); return text.Length;")]
    [InlineData("Label = null; return Label.Length;")]
    [InlineData("return Ensured.Length;")]
    public void Nullable_attributes_of_the_context_drive_the_flow_analysis_as_in_a_script(string body)
    {
        var both = ScriptAndClass.Compile(Nullable, "Shop.LookupContext", typeof(int), body);

        both.AssertBothCompile();
    }

    // A script does not follow these attributes through the members of its context, so the class is the more lenient
    // of the two here; what matters is that code which is correct does not warn in the class.
    [Theory]
    [InlineData("Load(); return Name.Length;")]
    [InlineData("return HasName ? Name.Length : 0;")]
    public void Member_nullability_attributes_of_the_context_drive_the_flow_analysis_in_the_class(string body)
    {
        var both = ScriptAndClass.Compile(Nullable, "Shop.LookupContext", typeof(int), body);

        Assert.Empty(both.ClassErrors);
    }

    [Theory]
    [InlineData("Code = null; return 0;")]
    [InlineData("return Maybe.Length;")]
    [InlineData("return Name.Length;")]
    public void Nullable_warnings_are_reported_in_the_class_as_in_a_script(string body)
    {
        var both = ScriptAndClass.Compile(Nullable, "Shop.LookupContext", typeof(int), body);

        both.AssertBothFailWithSameErrors();
    }

    [Fact]
    public void A_context_compiled_without_nullable_annotations_stays_oblivious()
    {
        var both = ScriptAndClass.Compile(
            """
            namespace Shop
            {
                public class LegacyContext
                {
                    public string Name { get; set; } = "";

                    public string Code = "";

                    public List<string> Tags { get; set; } = new List<string>();

                    public string Find(string key) => key;

                    public event EventHandler Changed;

                    public dynamic Data { get; set; }
                }
            }
            """,
            "Shop.LegacyContext",
            typeof(int),
            "Name = null; Code = null; Data = null; Tags.Add(null); Changed += null; return Find(null).Length;",
            contextOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Disable));

        both.AssertBothCompile();
    }

    private const string Covariant = """
        namespace Shop
        {
            public class SourceBase
            {
                public virtual object Get() => "";

                public virtual object Value => "";

                public virtual object? Tag { get; set; }
            }

            public class SourceContext : SourceBase
            {
                public override string Get() => "";

                public override string Value => "";

                public override object? Tag { get => base.Tag; }
            }
        }
        """;

    [Theory]
    [InlineData("return Get().Length + Value.Length;")]
    [InlineData("Tag = 1; return Tag is null ? 0 : 1;")]
    public void An_override_exposes_its_most_derived_type_and_keeps_inherited_accessors(string body)
    {
        var both = ScriptAndClass.Compile(Covariant, "Shop.SourceContext", typeof(int), body);

        both.AssertBothCompile();
    }

    // C# binds a call to the member that an override overrides, so Obsolete and Conditional come from there; nullable
    // analysis reads the member as declared in the type of the receiver, so the nullable attributes come from the override.
    private const string Overrides = """
        namespace Shop
        {
            public class RulesBase
            {
                public virtual int Count() => 0;

                [AllowNull]
                public virtual string Name { get; set; } = "";

                public virtual bool TryGet(string key, [NotNullWhen(true)] out string? value)
                {
                    value = key;
                    return true;
                }

                [Conditional("NEVER_DEFINED")]
                public virtual void Log(string message)
                {
                }

                public virtual string Label { get; set; } = "";
            }

            public class RulesContext : RulesBase
            {
                [Obsolete("Do not count.", true)]
                public override int Count() => 1;

                public override string Name { get; set; } = "";

                public override bool TryGet(string key, out string? value)
                {
                    value = key;
                    return true;
                }

                public override void Log(string message)
                {
                }

                [AllowNull]
                public override string Label { get; set; } = "";
            }
        }
        """;

    [Fact]
    public void An_override_marked_obsolete_is_used_as_the_member_it_overrides()
    {
        var both = ScriptAndClass.Compile(Overrides, "Shop.RulesContext", typeof(int), "return Count();");

        both.AssertBothCompile();
    }

    [Fact]
    public void A_nullable_attribute_added_by_an_override_applies()
    {
        var both = ScriptAndClass.Compile(Overrides, "Shop.RulesContext", typeof(int), "Label = null; return 0;");

        both.AssertBothCompile();
    }

    [Theory]
    [InlineData("Name = null; return 0;")]
    [InlineData("if (TryGet(\"a\", out var value)) return value.Length; return 0;")]
    public void The_nullable_attributes_of_an_override_are_its_own(string body)
    {
        var both = ScriptAndClass.Compile(Overrides, "Shop.RulesContext", typeof(int), body);

        both.AssertBothFailWithSameErrors();
    }

    [Fact]
    public void A_conditional_member_stays_conditional_when_it_is_overridden()
    {
        var both = ScriptAndClass.Compile(Overrides, "Shop.RulesContext", typeof(int), "Action<string> log = Log; return 0;");

        both.AssertBothFailWithSameErrors();
    }

    private const string Attributes = """
        namespace Shop
        {
            [InterpolatedStringHandler]
            public ref struct LevelHandler
            {
                public LevelHandler(int literalLength, int formattedCount, int level, out bool enabled)
                {
                    enabled = level > 0;
                }

                public void AppendLiteral(string text)
                {
                }

                public void AppendFormatted<T>(T value)
                {
                }
            }

            public class AttributeContext
            {
                [Obsolete("Use Total.", true)]
                public decimal Sum { get; init; }

                [Obsolete("Use Total.")]
                public decimal Old { get; init; }

                [Obsolete("Use Total.", DiagnosticId = "SHOP001")]
                public decimal Older;

                public decimal Total { get; init; }

                [OverloadResolutionPriority(1)]
                public int Pick(object value) => 1;

                public string Pick(string value) => value;

                [Conditional("NEVER_DEFINED")]
                public void Trace(string message)
                {
                }

                public void Log(int level, [InterpolatedStringHandlerArgument("level")] ref LevelHandler handler)
                {
                }
            }
        }
        """;

    [Theory]
    [InlineData("return (int)Sum;")]
    [InlineData("return (int)Old;")]
    [InlineData("return (int)Older;")]
    [InlineData("Action<string> trace = Trace; return 0;")]
    public void Obsolete_and_conditional_members_are_reported_in_the_class_as_in_a_script(string body)
    {
        var both = ScriptAndClass.Compile(Attributes, "Shop.AttributeContext", typeof(int), body);

        both.AssertBothFailWithSameErrors();
    }

    [Theory]
    [InlineData("int picked = Pick(\"a\"); return picked;")]
    [InlineData("Log(1, $\"total {Total}\"); Trace(\"done\"); return (int)Total;")]
    public void Overload_priority_and_interpolated_string_handler_arguments_bind_as_in_a_script(string body)
    {
        var both = ScriptAndClass.Compile(Attributes, "Shop.AttributeContext", typeof(int), body);

        both.AssertBothCompile();
    }

    [Fact]
    public void A_member_whose_type_became_obsolete_as_an_error_does_not_break_the_generated_file()
    {
        var legacy = Emit("Legacy", "namespace Legacy { public class Voucher { public int Code { get; init; } } }", []);
        var context = Emit(
            "Context",
            "namespace Shop { public class VoucherContext { public Legacy.Voucher Voucher { get; init; } = new(); public int Count { get; init; } } }",
            [MetadataReference.CreateFromImage(legacy)]);
        var obsoleteLegacy = Emit("Legacy", "namespace Legacy { [System.Obsolete(\"Gone.\", true)] public class Voucher { public int Code { get; init; } } }", []);

        var run = GeneratorRun.For(
            [Shop.EngineImports, """
            partial class Vouchers : Script<Shop.VoucherContext, int>
            {
                protected override int Run() => Count;
            }
            """],
            [MetadataReference.CreateFromImage(context), MetadataReference.CreateFromImage(obsoleteLegacy)]);

        run.AssertCompilesCleanly();
    }

    [Fact]
    public void A_member_whose_type_is_in_an_assembly_that_is_not_referenced_is_left_out()
    {
        var extras = Emit("Extras", "namespace Extras { public class Coupon { } }", []);
        var context = Emit(
            "Context",
            """
            namespace Shop
            {
                public class CouponContext
                {
                    public Extras.Coupon? Coupon { get; init; }

                    public List<Extras.Coupon> Coupons { get; init; } = new();

                    public bool Apply(Extras.Coupon coupon) => true;

                    public int Count { get; init; }
                }
            }
            """,
            [MetadataReference.CreateFromImage(extras)]);

        var run = GeneratorRun.For(
            [Shop.EngineImports, """
            partial class Coupons : Script<Shop.CouponContext, int>
            {
                protected override int Run() => Count;
            }
            """],
            [MetadataReference.CreateFromImage(context)]);

        run.AssertCompilesCleanly();
        var source = run.Source("Coupons.Context.g.cs");
        Assert.DoesNotContain("Coupon ", source);
        Assert.DoesNotContain("Apply", source);
    }

    private const string Events = """
        namespace Shop
        {
            public class CartContext
            {
                public event EventHandler? Changed;

                public static event Action? Reset;

                public event Action<decimal> TotalChanged
                {
                    add { }
                    remove { }
                }

                public void Touch()
                {
                    Changed?.Invoke(this, EventArgs.Empty);
                    Reset?.Invoke();
                }
            }
        }
        """;

    [Fact]
    public void Events_of_the_context_are_subscribed_by_name()
    {
        var both = ScriptAndClass.Compile(
            Events,
            "Shop.CartContext",
            typeof(int),
            "EventHandler handler = (_, _) => { }; Changed += handler; Changed -= handler; Reset += () => { }; TotalChanged += _ => { }; return 0;");

        both.AssertBothCompile();
        Assert.Contains("private event global::System.EventHandler? Changed { add { } remove { } }", both.GeneratedSource);
        Assert.Contains("private static event global::System.Action? Reset { add { } remove { } }", both.GeneratedSource);
    }

    [Fact]
    public void An_event_of_the_context_cannot_be_raised_by_name()
    {
        var both = ScriptAndClass.Compile(Events, "Shop.CartContext", typeof(int), "Changed?.Invoke(null, EventArgs.Empty); return 0;");

        both.AssertBothFail();
    }

    private static byte[] Emit(string name, string source, MetadataReference[] references)
    {
        var compilation = CSharpCompilation.Create(
            name,
            [CSharpSyntaxTree.ParseText("global using System; global using System.Collections.Generic;\n" + source, GeneratorRun.ParseOptions)],
            GeneratorRun.FrameworkReferences.Concat(references),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
        return image.ToArray();
    }
}
