using ScriptBeam.Internal;
using ScriptBeam.Tests.Fixtures;

namespace ScriptBeam.Tests.Cache;

public class TypeIdentityTests
{
    [Fact]
    public void A_plain_type_is_its_full_name_and_simple_assembly_name() =>
        Assert.Equal("ScriptBeam.Tests.Fixtures.Order, ScriptBeam.Tests", TypeIdentity.Of(typeof(Order)));

    [Fact]
    public void A_framework_type_names_its_defining_assembly() =>
        Assert.Equal("System.Int32, System.Private.CoreLib", TypeIdentity.Of(typeof(int)));

    [Fact]
    public void A_generic_type_carries_the_identity_of_its_arguments() =>
        Assert.Equal(
            "ScriptBeam.Tests.Fixtures.Box`1[[ScriptBeam.Tests.Fixtures.Order, ScriptBeam.Tests]], ScriptBeam.Tests",
            TypeIdentity.Of(typeof(Box<Order>)));

    [Fact]
    public void An_array_type_is_its_element_name_with_brackets() =>
        Assert.Equal("ScriptBeam.Tests.Fixtures.Order[], ScriptBeam.Tests", TypeIdentity.Of(typeof(Order[])));

    [Fact]
    public void A_nested_generic_type_carries_no_assembly_version() =>
        Assert.DoesNotContain("Version=", TypeIdentity.Of(typeof(Dictionary<string, List<Order>>)));

    [Fact]
    public void Generic_types_with_different_arguments_differ() =>
        Assert.NotEqual(TypeIdentity.Of(typeof(Box<Order>)), TypeIdentity.Of(typeof(Box<Customer>)));
}
