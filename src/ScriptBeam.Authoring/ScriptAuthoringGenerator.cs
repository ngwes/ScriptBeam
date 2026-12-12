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
/// generator gives every script class a private member for each public member of <c>TContext</c>, with the same name
/// and type. They are never executed: they exist so that names bind, complete and show their type in the IDE. Being
/// members of the class, they win over imported types of the same name, exactly as context members do in a script.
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

        context.RegisterSourceOutput(scriptClasses, static (output, scriptClass) =>
        {
            foreach (var diagnostic in scriptClass.Diagnostics)
            {
                output.ReportDiagnostic(diagnostic.ToDiagnostic());
            }

            if (scriptClass.Source is not null)
            {
                output.AddSource(scriptClass.HintName, SourceText.From(scriptClass.Source, Encoding.UTF8));
            }
        });
    }
}
