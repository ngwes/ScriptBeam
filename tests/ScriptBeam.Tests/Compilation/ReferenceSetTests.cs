using System.Reflection;
using System.Reflection.Emit;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Caching.Distributed;
using ScriptBeam.Internal;
using ScriptBeam.Tests.Fixtures;

namespace ScriptBeam.Tests.Compilation;

public class ReferenceSetTests
{
    [Fact]
    public void Includes_the_framework_and_the_assembly_of_the_context()
    {
        var paths = Paths(new ReferenceSet([]).For(typeof(OrderContext), typeof(decimal)));

        Assert.Contains(paths, path => path.EndsWith("System.Runtime.dll", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(paths, path => path.EndsWith("System.Linq.dll", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(paths, path => path.EndsWith("ScriptBeam.Tests.dll", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Includes_an_assembly_outside_the_framework_only_when_configured()
    {
        const string memoryCache = "Microsoft.Extensions.Caching.Memory.dll";

        var without = Paths(new ReferenceSet([]).For(typeof(OrderContext), typeof(decimal)));
        var with = Paths(new ReferenceSet([typeof(MemoryDistributedCache).Assembly]).For(typeof(OrderContext), typeof(decimal)));

        Assert.DoesNotContain(without, path => path.EndsWith(memoryCache, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(with, path => path.EndsWith(memoryCache, StringComparison.OrdinalIgnoreCase));
    }

    // The types below come from an assembly that neither the framework nor the context type brings in.
    [Fact]
    public void Follows_type_arguments() =>
        Assert.Contains(MemoryCachePath, Paths(new ReferenceSet([]).For(typeof(Box<MemoryDistributedCache[]>), typeof(int))), StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Follows_array_element_types() =>
        Assert.Contains(MemoryCachePath, Paths(new ReferenceSet([]).For(typeof(Box<MemoryDistributedCache>[]), typeof(int))), StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Includes_the_assembly_of_the_result_type() =>
        Assert.Contains(MemoryCachePath, Paths(new ReferenceSet([]).For(typeof(OrderContext), typeof(MemoryDistributedCache))), StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Reuses_references_and_lists_each_path_once()
    {
        var set = new ReferenceSet([typeof(MemoryDistributedCache).Assembly, typeof(OrderContext).Assembly]);

        var first = set.For(typeof(OrderContext), typeof(Customer));
        var second = set.For(typeof(OrderContext), typeof(Customer));

        Assert.Equal(first.Count, second.Count);
        for (var i = 0; i < first.Count; i++)
        {
            Assert.Same(first[i], second[i]);
        }

        var paths = Paths(first);
        Assert.Equal(paths.Length, paths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Rejects_a_configured_assembly_without_a_file()
    {
        var dynamic = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Dyn"), AssemblyBuilderAccess.Run);

        var ex = Assert.Throws<NotSupportedException>(() => new ReferenceSet([dynamic]));

        Assert.Contains("Dyn", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Rejects_a_context_type_whose_assembly_has_no_file()
    {
        var dynamic = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("DynContext"), AssemblyBuilderAccess.Run);
        var type = dynamic.DefineDynamicModule("DynContext").DefineType("Context", TypeAttributes.Public).CreateType();

        var ex = Assert.Throws<NotSupportedException>(() => new ReferenceSet([]).For(type, typeof(int)));

        Assert.Contains("DynContext", ex.Message, StringComparison.Ordinal);
    }

    private static string MemoryCachePath => typeof(MemoryDistributedCache).Assembly.Location;

    private static string[] Paths(IReadOnlyList<MetadataReference> references) =>
        references.Select(reference => reference.Display ?? "").ToArray();
}
