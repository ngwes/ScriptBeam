namespace ScriptBeam.Authoring.Tool.Tests.Fixtures;

// Types of the test assembly itself, for scripts that the tests also run in the engine.

public class Basket
{
    public decimal Total { get; set; }
}

public class Buyer
{
    public bool IsVip { get; set; }
}

public class CheckoutContext
{
    public Basket Basket { get; init; } = new();

    public Buyer Buyer { get; init; } = new();

    public Func<Task<bool>> IsBlockedAsync { get; init; } = () => Task.FromResult(false);
}

public sealed record CheckoutDecision(decimal Amount, string Reason);
