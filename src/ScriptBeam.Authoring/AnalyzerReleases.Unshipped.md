; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
SBA001 | ScriptBeam.Authoring | Error | A script class must be a top-level, non-generic, partial class
SBA002 | ScriptBeam.Authoring | Warning | A context member cannot be used by name in this script class
