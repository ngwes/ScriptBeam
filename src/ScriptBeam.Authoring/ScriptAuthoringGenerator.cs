using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace ScriptBeam.Authoring;

/// <summary>
/// Lets a script be written as an ordinary C# class, so that the IDE helps while writing it.
/// </summary>
/// <remarks>
/// <para>
/// The generator adds two base classes to the project, <c>Script&lt;TContext, TResult&gt;</c> and
/// <c>AsyncScript&lt;TContext, TResult&gt;</c>. A script is a partial class deriving from one of them, with its code
/// in the <c>Run</c> method.
/// </para>
/// <para>
/// A script uses the public members of its context by bare name. For the code in <c>Run</c> to do the same, the
/// generator gives every script class a private stub for each public property, field, constant, event and ordinary
/// method of <c>TContext</c> (with its base types, or its base interfaces when it is an interface), of the same kind,
/// name and type. The stubs are never executed: they exist so that names bind, complete and show their type in the
/// IDE. Being members of the class, they win over imported types of the same name, exactly as context members do in a
/// script.
/// </para>
/// <para>
/// Not exposed, as a script cannot use them by name either: indexers, operators, conversions, constructors, members
/// that are not public, and static abstract or static virtual interface members. Also left out: overrides of the
/// members of <see cref="object"/>, and members whose signature uses a pointer, a type that cannot be resolved, or a
/// type that is obsolete as an error. A context member whose name the script class already uses is reported with
/// <c>SBA002</c> and left out.
/// </para>
/// </remarks>
[Generator(LanguageNames.CSharp)]
public sealed class ScriptAuthoringGenerator : IIncrementalGenerator
{
    /// <summary>The name of the pipeline step that describes the script classes, for tests of incremental runs.</summary>
    internal const string ScriptClassesStep = "ScriptClasses";

    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterPostInitializationOutput(static output =>
            output.AddSource(BaseClasses.HintName, SourceText.From(BaseClasses.Source, Encoding.UTF8)));

        var scriptClasses = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => ScriptClassReader.CanBeScriptClass(node),
                static (syntax, cancellation) => ScriptClassReader.Read(syntax, cancellation))
            .Where(static scriptClass => scriptClass is not null)
            .Select(static (scriptClass, _) => scriptClass!)
            .WithTrackingName(ScriptClassesStep);

        // Collected, because the hint names of all the files must be unique without regard to case.
        context.RegisterSourceOutput(scriptClasses.Collect(), static (output, classes) =>
        {
            foreach (var diagnostic in classes.SelectMany(scriptClass => scriptClass.Diagnostics))
            {
                output.ReportDiagnostic(diagnostic.ToDiagnostic());
            }

            foreach (var (scriptClass, hintName) in WithHintNames(classes.Where(scriptClass => scriptClass.Source is not null)))
            {
                output.AddSource(hintName, SourceText.From(scriptClass.Source!, Encoding.UTF8));
            }
        });
    }

    /// <summary>
    /// The hint name of the context file of each class: <c>&lt;Namespace&gt;.&lt;Class&gt;.Context.g.cs</c>. Classes whose
    /// names differ only in case are numbered from the second one in ordinal order, so that the names are unique without
    /// regard to case and do not depend on the order of the files.
    /// </summary>
    internal static IEnumerable<(ScriptClass ScriptClass, string HintName)> WithHintNames(IEnumerable<ScriptClass> classes) =>
        classes
            .GroupBy(scriptClass => scriptClass.FullName, StringComparer.OrdinalIgnoreCase)
            .SelectMany(group => group
                .OrderBy(scriptClass => scriptClass.FullName, StringComparer.Ordinal)
                .Select((scriptClass, index) => (scriptClass, scriptClass.FullName + (index == 0 ? "" : "." + (index + 1)) + ".Context.g.cs")));
}
