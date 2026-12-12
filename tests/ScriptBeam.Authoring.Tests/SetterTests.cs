using ScriptBeam.Authoring.Tests.Fixtures;

namespace ScriptBeam.Authoring.Tests;

// A property of the context can be assigned in Run exactly when it can be assigned in a script. Fields and constants
// are covered with the other member kinds in ScriptParityTests.
public class SetterTests
{
    private const string Context = """
        namespace Shop
        {
            public class CartContext
            {
                public decimal Total { get; set; }

                public string Coupon { get; init; } = "";

                public int Lines { get; private set; }

                public int Attempts { get; protected set; }

                public int Visits { get; internal set; }

                public decimal Limit { set { } }

                public decimal Rate { get; }
            }
        }
        """;

    [Theory]
    [InlineData("Total")]
    [InlineData("Limit")]
    public void A_publicly_settable_property_can_be_assigned(string member)
    {
        var both = ScriptAndClass.Compile(Context, "Shop.CartContext", typeof(int), $"{member} = 1; return 0;");

        both.AssertBothCompile();
    }

    [Theory]
    [InlineData("Coupon", "\"SPRING\"")]
    [InlineData("Lines", "1")]
    [InlineData("Attempts", "1")]
    [InlineData("Visits", "1")]
    [InlineData("Rate", "1")]
    public void A_property_that_cannot_be_publicly_set_cannot_be_assigned(string member, string value)
    {
        var both = ScriptAndClass.Compile(Context, "Shop.CartContext", typeof(int), $"{member} = {value}; return 0;");

        both.AssertBothFail();
        Assert.Equal(["CS0200"], both.ClassErrors);
    }

    [Fact]
    public void A_property_without_a_public_getter_cannot_be_read()
    {
        var both = ScriptAndClass.Compile(Context, "Shop.CartContext", typeof(int), "return (int)Limit;");

        both.AssertBothFailWithSameErrors();
    }

    [Fact]
    public void Only_publicly_settable_properties_get_a_setter()
    {
        var both = ScriptAndClass.Compile(Context, "Shop.CartContext", typeof(int), "return 0;");
        var source = both.GeneratedSource;

        Assert.Contains("private decimal Total { get => throw null!; set { } }", source);
        Assert.Contains("private string Coupon { get => throw null!; }", source);
        Assert.Contains("private int Lines { get => throw null!; }", source);
        Assert.Contains("private int Attempts { get => throw null!; }", source);
        Assert.Contains("private int Visits { get => throw null!; }", source);
        Assert.Contains("private decimal Limit { set { } }", source);
        Assert.Contains("private decimal Rate { get => throw null!; }", source);
    }
}
