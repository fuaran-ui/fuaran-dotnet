using Microsoft.CodeAnalysis;

namespace Fuaran.UI.Analyzers;

/// <summary>
/// The FUARAN* diagnostic descriptors — the same code numbers the F# validator
/// uses, so a diagnostic reads identically whether the tree was authored in F#,
/// C#, or (Phase 315) VB. Only the rules with a real veneer call-site surface are
/// ported; see each descriptor's remark for the F# provenance.
/// </summary>
internal static class DiagnosticDescriptors
{
    private const string Category = "Fuaran.UI";

    /// <summary>FUARAN001 — NodeId uniqueness (Error). Mirrors <c>NodeIdCheck.fs</c>.</summary>
    public static readonly DiagnosticDescriptor NodeIdUniqueness = new(
        id: "FUARAN001",
        title: "Duplicate NodeId",
        messageFormat: "Duplicate NodeId \"{0}\" — every NodeId in a Fuaran tree must be unique (§4g op-target stability)",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Every NodeId inside one Fuaran tree must be unique so tree-ops can target nodes stably (§4g).");

    /// <summary>FUARAN150 — unknown Fuaran XML element (VB XML-literal authoring, Phase 315;
    /// renumbered from FUARAN060 by Phase 1646 — see the remark on
    /// <see cref="MalformedStateBinding"/>).</summary>
    public static readonly DiagnosticDescriptor UnknownElement = new(
        id: "FUARAN150",
        title: "Unknown Fuaran element",
        messageFormat: "Unknown Fuaran element <{0}> — not a recognised node kind{1}",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "A VB XML-literal element name must map to a shipped Fuaran node kind.");

    /// <summary>FUARAN151 — unknown attribute on a Fuaran XML element (VB XML-literal authoring,
    /// Phase 315; renumbered from FUARAN061 by Phase 1646 — see the remark on
    /// <see cref="MalformedStateBinding"/>).</summary>
    public static readonly DiagnosticDescriptor UnknownAttribute = new(
        id: "FUARAN151",
        title: "Unknown Fuaran attribute",
        messageFormat: "Attribute '{0}' is not recognised on a Fuaran <{1}> element",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A VB XML-literal attribute should map to a spec field of its element's kind.");

    /// <summary>FUARAN010 — Binding.Query name resolution (Warning). Mirrors <c>BindingResolution.fs</c>.</summary>
    public static readonly DiagnosticDescriptor QueryResolution = new(
        id: "FUARAN010",
        title: "Unresolved Binding.Query",
        messageFormat: "Unresolved Binding.Query \"{0}\" — name is not in the manifest queries list",
        category: Category,
        // Warning (not Error): the F# rule is silent when the manifest is absent; a
        // warning avoids failing a build that simply hasn't wired a manifest yet.
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A Binding.Query name should resolve against the module's fuaran-validator.manifest.json queries list.");

    /// <summary>
    /// FUARAN117 — malformed state binding in a VB XML literal (Phase 1154).
    /// </summary>
    /// <remarks>
    /// Allocated at the top of the band rather than in the low 06x range this analyzer
    /// used to sit in: those numbers COLLIDED with the F# source walker's own — FUARAN060
    /// is the extra-attribute allowlist rule there and FUARAN061 the currency-code
    /// coherence rule — so one code named two defects depending on which tool reported it,
    /// and minting a third into the same range would have deepened that. 117 was the next
    /// free number at the time: 115 and 116 were claimed by the embed rules while that
    /// phase was in flight.
    /// <para>Phase 1646 repaired the collision itself rather than leaving this remark to
    /// describe it: the two analyzer codes were renumbered to FUARAN150 / FUARAN151, past
    /// every code any of the three registries held, and
    /// <c>scripts/fuaran-codes.ps1</c> now allocates the next free code and fails the gate
    /// on a fresh collision. Both were <c>AnalyzerReleases.Unshipped.md</c> entries, so the
    /// renumber withdrew nothing a release had published.</para>
    /// </remarks>
    public static readonly DiagnosticDescriptor MalformedStateBinding = new(
        id: "FUARAN117",
        title: "Malformed state binding",
        messageFormat: "'{0}' names no state key — the writable-state spelling is \"$state.<key>\", as in open=\"$state.panelOpen\". A bare \"$name\" is a host-fed query binding.",
        category: Category,
        // Error, unlike FUARAN010: this is a translation FAILURE, not a resolution
        // doubt. FuaranXml.Translate throws on it with or without a manifest, so a
        // warning would understate what happens at run time.
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "A \"$state\" attribute value must carry a key: \"$state.<key>\". A bare \"$name\" is a host-fed query binding.");

    /// <summary>FUARAN223 — constant-string NodeId inside a loop or projection body (Phase 3351).</summary>
    public static readonly DiagnosticDescriptor LoopConstantNodeId = new(
        id: "FUARAN223",
        title: "Constant NodeId inside loop or projection",
        messageFormat: "Constant NodeId \"{0}\" inside a loop or projection collides on iteration >= 2 — derive a per-item NodeId (§4g op-target stability)",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A Fuaran node constructed inside a loop (for/foreach/while/do) or LINQ projection (Select/SelectMany) must not use a constant-string NodeId literal because iteration >= 2 produces duplicate NodeIds (§4g).");

    /// <summary>FUARAN224 — unnamed interactive control lacking both visible label and Accessibility.Label (Phase 3351).</summary>
    public static readonly DiagnosticDescriptor UnnamedInteractiveControl = new(
        id: "FUARAN224",
        title: "Unnamed interactive control",
        messageFormat: "Interactive {0} \"{1}\" has no accessible name — provide a non-empty Label or Accessibility.Label (Tooltip maps to aria-describedby and is not a substitute for an accessible name)",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Interactive Button and Link controls must provide a non-empty visible Label or an explicit Accessibility.Label so assistive technology can announce the control. Tooltip maps to aria-describedby and does not satisfy the accessible name requirement.");
}
