; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
FUARAN001 | Fuaran.UI | Error | NodeId uniqueness (op-target stability)
FUARAN010 | Fuaran.UI | Warning | Binding.Query name resolves against the manifest
FUARAN117 | Fuaran.UI | Error | A "$state" attribute value carries no state key (VB XML-literal authoring)
FUARAN150 | Fuaran.UI | Error | Unknown Fuaran XML element (VB XML-literal authoring)
FUARAN151 | Fuaran.UI | Warning | Unknown attribute on a Fuaran XML element (VB XML-literal authoring)
FUARAN223 | Fuaran.UI | Warning | Constant-string NodeId literal inside a loop or projection body
FUARAN224 | Fuaran.UI | Warning | Unnamed interactive control (Button/Link with empty label and unset Accessibility.Label)
