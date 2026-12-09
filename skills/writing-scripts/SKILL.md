---
name: writing-scripts
description: Use when writing, generating, reviewing or fixing the C# text that ScriptBeam runs (the code argument of ScriptEngine.RunAsync, such as a discount rule or an eligibility condition), when a script must use a namespace beyond the defaults, or when reporting a script's compile errors to its author.
---

A ScriptBeam script is C# in script form: no class around it and no `Main`. It reads the public members of the context object by name, may `await`, and produces one value of the result type the host asked for (`TResult`).

The scripts below run against a context with `Order` (`Total`, and `Lines`, each with `Sku` and `Quantity`), `Customer` (`Id`, `Country`), `RateFor(country)` returning `decimal`, and `IsBlockedAsync(customerId)` returning `Task<bool>`.

## The three shapes of a script

**One expression.** Its value is the result. Here `TResult` is `bool`:

<!-- script: writing-scripts/expression -->
```csharp
Customer.Country == "IT" && Order.Total > 500m
```

**Statements with `return`.** Write them as in a method body:

<!-- script: writing-scripts/statements -->
```csharp
var rate = RateFor(Customer.Country);
if (Order.Total < 100m)
    return 0m;
return Math.Round(Order.Total * rate, 2);
```

**Statements that end with an expression.** The final expression, with no semicolon, is the result:

<!-- script: writing-scripts/final-expression -->
```csharp
var quantity = Order.Lines.Sum(line => line.Quantity);
quantity >= 10 ? 0.10m : 0m
```

Do not end that last line with `;`: `Order.Total * rate;` is not a statement and fails with `CS0201`. A script that ends with neither `return` nor a final expression compiles and yields `default(TResult)` (`0`, `false`, `null`), which silently hides a forgotten `return`.

## Awaiting

`await` works at the top level of a script and in `async` functions it declares. A context member that returns a task is awaited like any method:

<!-- script: writing-scripts/await -->
```csharp
if (await IsBlockedAsync(Customer.Id))
    return 0m;
return Order.Total * RateFor(Customer.Country);
```

## Helper functions and classes

A script may declare its own functions and classes and use them:

<!-- script: writing-scripts/helpers -->
```csharp
decimal RateForTotal(decimal total) => total switch
{
    >= 1000m => 0.10m,
    >= 100m => 0.05m,
    _ => 0m,
};

return Order.Total * RateForTotal(Order.Total);
```

Return data, not these: a returned lambda or an instance of a class the script declares keeps the script's code loaded (`memory-and-lifetime`).

## The result type

- The script's value converts to `TResult` by C#'s implicit conversions: `1` works for a `decimal` result. A value with no implicit conversion, such as a string for an `int` result, is a compile error (`CS0029`).
- `null` is a valid result when `TResult` is a reference type.

## Namespaces

Every script starts with `System`, `System.Collections.Generic`, `System.Linq` and `System.Threading.Tasks` imported. To give all scripts another namespace, add it to `Imports` when you build the engine:

<!-- example: writing-scripts/imports -->
```csharp
var engine = new ScriptEngine(new ScriptEngineOptions { Imports = { "System.Globalization" } });

string label = await engine.RunAsync<DiscountContext, string>(
    "Order.Total.ToString(\"0.00\", CultureInfo.InvariantCulture)", context);
```

For one script, put `using` directives at its top:

<!-- script: writing-scripts/using-directive -->
```csharp
using System.Text;

var label = new StringBuilder(Customer.Country);
foreach (var line in Order.Lines)
    label.Append('/').Append(line.Sku);
return label.ToString();
```

A namespace is usable only if its assembly is referenced: the shared .NET framework, the assemblies of the context and result types, and the engine's `References` (`context-design`).

## Not supported

| Written in a script | Compile error | Instead |
|---|---|---|
| `#r "SomeAssembly"` | `CS7099` | Add the assembly to `ScriptEngineOptions.References` |
| `#load "other.csx"` | `CS8099` | Give shared logic to the script through the context |

## Compile errors

There is no separate compile step: `RunAsync` compiles, and a script that does not compile fails the returned task with `ScriptCompilationException`. Its `Errors` lists every error with a 1-based `Line` and `Column` counted in the script text, the compiler `Id` and the `Message`; warnings are left out. Show them to whoever wrote the script:

<!-- example: writing-scripts/compile-errors -->
```csharp
try
{
    await engine.RunAsync<DiscountContext, decimal>("var rate = 0.05m;\nreturn Order.Totl * rate;", context);
}
catch (ScriptCompilationException ex)
{
    foreach (var error in ex.Errors)
        Console.WriteLine($"line {error.Line}, column {error.Column}: {error.Id} {error.Message}");
    // line 2, column 14: CS1061 'Order' does not contain a definition for 'Totl' ...
}
```

To check a script before saving it, run it against a sample context whose delegates have no side effects.

## Read next

- `context-design`: what the context exposes, and how its delegates behave.
- `memory-and-lifetime`: what a script must not return or leave running.
- `troubleshooting`: a compile error id you do not recognise.
