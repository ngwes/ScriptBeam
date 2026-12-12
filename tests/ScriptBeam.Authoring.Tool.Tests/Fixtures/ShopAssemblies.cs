using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ScriptBeam.Authoring.Tool.Tests.Fixtures;

/// <summary>
/// A class of the compiled assembly of the scripts. With a base class, it derives from
/// <c>ScriptBeam.Authoring.&lt;Base&gt;&lt;Context, Result&gt;</c>; without one, it is a plain class.
/// </summary>
public sealed record ScriptClass(string FullName, string? Base = "Script", string Context = "Shop.DiscountContext", string Result = "decimal");

/// <summary>Builds, with the compiler, the assemblies a project of scripts would produce.</summary>
public static class ShopAssemblies
{
    /// <summary>The types of the shop: the contexts and results the scripts use.</summary>
    public const string ShopSource = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;

        [assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Shop.Scripts")]

        namespace Shop;

        public class Order
        {
            public decimal Total { get; set; }

            public string Currency { get; set; } = "EUR";

            public List<OrderLine> Lines { get; init; } = new();
        }

        public class OrderLine
        {
            public string Product { get; init; } = "";

            public int Quantity { get; init; }
        }

        public class Customer
        {
            public string Id { get; set; } = "";

            public bool IsVip { get; set; }

            public string Country { get; set; } = "";
        }

        public class DiscountContext
        {
            public Order Order { get; init; } = new();

            public Customer Customer { get; init; } = new();

            public Func<string, Task<bool>> IsBlockedAsync { get; init; } = _ => Task.FromResult(false);

            public Action<string> Log { get; init; } = _ => { };
        }

        public sealed record DiscountDecision(decimal Amount, string Reason);

        internal class HiddenContext
        {
        }
        """;

    /// <summary>A library that neither the shop nor the scripts reference.</summary>
    public const string PricingSource = """
        namespace Shop.Pricing;

        public static class Vat
        {
            public static decimal Rate(string country) => country == "DE" ? 0.19m : 0.20m;
        }
        """;

    /// <summary>The two base classes, as the project of the scripts gets them.</summary>
    public const string BaseClassesSource = """
        namespace ScriptBeam.Authoring
        {
            internal abstract class Script<TContext, TResult>
                where TContext : class
            {
                protected abstract TResult Run();
            }

            internal abstract class AsyncScript<TContext, TResult>
                where TContext : class
            {
                protected abstract System.Threading.Tasks.Task<TResult> Run();
            }
        }
        """;

    /// <summary>
    /// Writes <c>Shop.dll</c> and <c>Shop.Scripts.dll</c>, which references it and the further references, to a
    /// folder. Returns the path of <c>Shop.Scripts.dll</c>.
    /// </summary>
    /// <param name="folder">The folder of the assemblies.</param>
    /// <param name="classes">The classes of <c>Shop.Scripts.dll</c>.</param>
    /// <param name="references">The further references of <c>Shop.Scripts.dll</c>.</param>
    /// <param name="source">Further source of <c>Shop.Scripts.dll</c>.</param>
    public static string BuildScripts(string folder, IEnumerable<ScriptClass> classes, IEnumerable<string> references, string source = "")
    {
        var shop = Compile(folder, "Shop", ShopSource);
        return Compile(folder, "Shop.Scripts", BaseClassesSource + "\n" + string.Concat(classes.Select(SourceOf)) + source, [shop, .. references]);
    }

    /// <summary>Writes <c>Shop.Pricing.dll</c> to a folder and returns its path.</summary>
    public static string BuildPricing(string folder) => Compile(folder, "Shop.Pricing", PricingSource);

    /// <summary>Compiles a library into a folder and returns the path of the assembly.</summary>
    public static string Compile(string folder, string name, string source, params string[] references)
    {
        Directory.CreateDirectory(folder);
        var compilation = CSharpCompilation.Create(
            name,
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest))],
            FrameworkPaths.Value.Concat(references).Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var path = Path.Combine(folder, name + ".dll");
        using (var stream = File.Create(path))
        {
            var result = compilation.Emit(stream);
            if (!result.Success)
            {
                throw new InvalidOperationException(
                    $"The fixture '{name}' does not compile:\n" + string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
            }
        }

        return path;
    }

    private static readonly Lazy<string[]> FrameworkPaths = new(() =>
    {
        var folder = Path.GetDirectoryName(typeof(object).Assembly.Location);
        return ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(path => string.Equals(Path.GetDirectoryName(path), folder, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    });

    private static string SourceOf(ScriptClass script)
    {
        var dot = script.FullName.LastIndexOf('.');
        var name = script.FullName[(dot + 1)..];
        var body = script.Base switch
        {
            null => $"internal class {name} {{ }}",
            "AsyncScript" => $"internal partial class {name} : global::ScriptBeam.Authoring.AsyncScript<{script.Context}, {script.Result}> " +
                $"{{ protected override System.Threading.Tasks.Task<{script.Result}> Run() => throw null!; }}",
            _ => $"internal partial class {name} : global::ScriptBeam.Authoring.{script.Base}<{script.Context}, {script.Result}> " +
                $"{{ protected override {script.Result} Run() => throw null!; }}",
        };

        return dot < 0 ? body + "\n" : $"namespace {script.FullName[..dot]} {{ {body} }}\n";
    }
}
