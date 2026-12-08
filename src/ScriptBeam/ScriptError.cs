namespace ScriptBeam;

/// <summary>
/// A compile error in a script.
/// </summary>
/// <param name="Line">The line of the error in the script text, starting at 1.</param>
/// <param name="Column">The column of the error in its line, starting at 1.</param>
/// <param name="Id">The compiler's identifier of the error, such as <c>CS0103</c>.</param>
/// <param name="Message">The compiler's description of the error.</param>
public sealed record ScriptError(int Line, int Column, string Id, string Message);
