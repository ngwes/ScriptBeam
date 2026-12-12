using ScriptBeam.Authoring.Tool.Tests.Fixtures;

namespace ScriptBeam.Authoring.Tool.Tests;

public class EngineTests
{
    private const string Fixtures = "ScriptBeam.Authoring.Tool.Tests.Fixtures";

    [Fact]
    public async Task A_generated_script_runs_in_the_engine()
    {
        using var workspace = new Workspace().Build(
            [typeof(CheckoutContext).Assembly.Location],
            new ScriptClass("Decision", Context: $"{Fixtures}.CheckoutContext", Result: $"{Fixtures}.CheckoutDecision"));
        workspace.Write("decision.cs", $$"""
            using {{Fixtures}};

            partial class Decision : Script<CheckoutContext, CheckoutDecision>
            {
                protected override CheckoutDecision Run()
                {
                    var rate = Buyer.IsVip ? 0.15m : 0.10m;
                    return new CheckoutDecision(Basket.Total * rate, Buyer.IsVip ? "vip" : "standard");
                }
            }
            """);
        Assert.Equal(0, workspace.Run().ExitCode);

        var decision = await new ScriptEngine().RunAsync<CheckoutContext, CheckoutDecision>(
            workspace.ReadOutput("decision.csx"),
            new CheckoutContext { Basket = new Basket { Total = 200m }, Buyer = new Buyer { IsVip = true } });

        Assert.Equal(new CheckoutDecision(30.00m, "vip"), decision);
    }

    [Fact]
    public async Task A_generated_async_script_runs_in_the_engine()
    {
        using var workspace = new Workspace().Build(
            [typeof(CheckoutContext).Assembly.Location],
            new ScriptClass("CheckedDiscount", Base: "AsyncScript", Context: $"{Fixtures}.CheckoutContext"));
        workspace.Write("checked-discount.cs", $$"""
            using {{Fixtures}};

            partial class CheckedDiscount : AsyncScript<CheckoutContext, decimal>
            {
                protected override async Task<decimal> Run() =>
                    await IsBlockedAsync()
                        ? 0m
                        : Basket.Total * 0.10m;
            }
            """);
        Assert.Equal(0, workspace.Run().ExitCode);
        var script = workspace.ReadOutput("checked-discount.csx");
        var engine = new ScriptEngine();

        var open = await engine.RunAsync<CheckoutContext, decimal>(script, new CheckoutContext { Basket = new Basket { Total = 50m } });
        var blocked = await engine.RunAsync<CheckoutContext, decimal>(
            script,
            new CheckoutContext { Basket = new Basket { Total = 50m }, IsBlockedAsync = () => Task.FromResult(true) });

        Assert.Equal(5.00m, open);
        Assert.Equal(0m, blocked);
    }
}
