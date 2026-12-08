namespace ScriptBeam;

/// <summary>
/// Thrown when the text of a script does not compile.
/// </summary>
public sealed class ScriptCompilationException : Exception
{
    internal ScriptCompilationException(IReadOnlyList<ScriptError> errors)
        : base(FormatMessage(errors))
    {
        Errors = errors.ToArray();
    }

    /// <summary>
    /// The compile errors of the script, in the order the compiler reported them.
    /// </summary>
    public IReadOnlyList<ScriptError> Errors { get; }

    private static string FormatMessage(IReadOnlyList<ScriptError> errors)
    {
        if (errors.Count == 0)
        {
            return "The script has 0 compile error(s).";
        }

        var first = errors[0];
        return $"The script has {errors.Count} compile error(s). First: {first.Id} at line {first.Line}, column {first.Column}: {first.Message}";
    }
}
