using System.Reflection;
using System.Text.RegularExpressions;

namespace ScriptBeam.Tests.Fixtures;

// Names the documentation example that a test mirrors.
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class DocExampleAttribute(string name) : Attribute
{
    public string Name => name;
}

// Kind: "example", "script" or "none".
internal sealed record DocBlock(string Kind, string Name, string Code);

internal static class DocExamples
{
    private const string Fence = "```";

    private static readonly Regex Marker = new(@"^<!--\s*(?<kind>example|script)\s*:\s*(?<name>[A-Za-z0-9/-]+)\s*-->$");

    // One DocBlock per ```csharp fence, and per fence of another language that is marked. The nearest non-blank line
    // before the fence must be <!-- example: NAME -->, <!-- script: NAME --> or <!-- example: none --> (white space
    // optional); NAME is letters, digits, '-' and '/'. A csharp fence without such a line throws InvalidDataException;
    // a fence of another language without one is not a block.
    public static IReadOnlyList<DocBlock> BlocksInText(string markdown)
    {
        var lines = markdown.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
        var blocks = new List<DocBlock>();

        for (var i = 0; i < lines.Length; i++)
        {
            var opening = lines[i].Trim();
            if (!opening.StartsWith(Fence, StringComparison.Ordinal))
            {
                continue;
            }

            var close = i + 1;
            while (close < lines.Length && lines[close].Trim() != Fence)
            {
                close++;
            }

            if (close == lines.Length)
            {
                throw new InvalidDataException($"The code block opened on line {i + 1} is not closed.");
            }

            var language = opening[Fence.Length..].Trim().Split(' ', 2)[0];
            if (language == "csharp" || HasMarkerBefore(lines, i))
            {
                var (kind, name) = MarkerBefore(lines, i);
                blocks.Add(new DocBlock(kind, name, string.Join("\n", lines[(i + 1)..close])));
            }

            i = close;
        }

        return blocks;
    }

    public static IReadOnlyList<DocBlock> BlocksIn(string relativePath) => BlocksInText(Repo.Read(relativePath));

    // Code of the "script" block with that name.
    public static string Script(string relativePath, string name) => Code(relativePath, "script", name);

    // Code of the "example" block with that name.
    public static string Example(string relativePath, string name) => Code(relativePath, "example", name);

    private static string Code(string relativePath, string kind, string name)
    {
        var matches = BlocksIn(relativePath).Where(block => block.Kind == kind && block.Name == name).ToList();
        return matches.Count == 1
            ? matches[0].Code
            : throw new InvalidDataException($"{relativePath} has {matches.Count} {kind} blocks named '{name}', expected one.");
    }

    // Every [DocExample] name on the methods of testClass.
    public static IReadOnlyList<string> TestedIn(Type testClass) =>
        testClass
            .GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .SelectMany(method => method.GetCustomAttributes<DocExampleAttribute>())
            .Select(attribute => attribute.Name)
            .ToList();

    private static bool HasMarkerBefore(string[] lines, int fence) => LineBefore(lines, fence).Success;

    private static Match LineBefore(string[] lines, int fence)
    {
        var previous = fence - 1;
        while (previous >= 0 && string.IsNullOrWhiteSpace(lines[previous]))
        {
            previous--;
        }

        return previous >= 0 ? Marker.Match(lines[previous].Trim()) : Match.Empty;
    }

    private static (string Kind, string Name) MarkerBefore(string[] lines, int fence)
    {
        var match = LineBefore(lines, fence);
        if (!match.Success)
        {
            throw new InvalidDataException(
                $"The csharp code block on line {fence + 1} has no <!-- example: NAME -->, <!-- script: NAME --> or <!-- example: none --> line before it.");
        }

        var kind = match.Groups["kind"].Value;
        var name = match.Groups["name"].Value;
        return kind == "example" && name == "none" ? ("none", "none") : (kind, name);
    }
}
