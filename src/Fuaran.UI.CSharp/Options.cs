using System.Collections.Generic;

namespace Fuaran.UI.CSharp;

// ============================================================================
//  Options records — one per node kind. `required` init-only members make a
//  missing mandatory field a COMPILE error ("you forgot Id / Label"); optional
//  members default so the author writes only what differs (the same
//  emit-only-what-differs discipline the F# `Defaults.X` records give).
//  C# 12 collection expressions author `Children = [a, b]`.
//
//  Foundation set (Phase 304); Phase 305 adds the remaining kinds' records.
// ============================================================================

// ─── Layout ─────────────────────────────────────────────────────────────────

/// <summary>Options for <see cref="Fuaran.Dashboard"/>.</summary>
public sealed record DashboardOptions
{
    /// <summary>The node id (must be unique within the tree).</summary>
    public required string Id { get; init; }

    /// <summary>The child nodes.</summary>
    public IEnumerable<FuaranNode>? Children { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Stack"/>.</summary>
public sealed record StackOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>Stacking axis (default vertical).</summary>
    public Orientation Orientation { get; init; } = Orientation.Vertical;

    /// <summary>Whether children wrap at narrow widths.</summary>
    public bool Wrap { get; init; }

    /// <summary>The child nodes.</summary>
    public IEnumerable<FuaranNode>? Children { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Grid"/>.</summary>
public sealed record GridOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>Column count (default 12).</summary>
    public int Cols { get; init; } = 12;

    /// <summary>The child nodes.</summary>
    public IEnumerable<FuaranNode>? Children { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Card"/>.</summary>
public sealed record CardOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>An optional card heading.</summary>
    public Text? Heading { get; init; }

    /// <summary>The child nodes.</summary>
    public IEnumerable<FuaranNode>? Children { get; init; }
}

/// <summary>Layout mode for <see cref="Fuaran.Box"/> (Phase 390).</summary>
public enum BoxLayoutMode
{
    /// <summary>Flex flow (the retired Stack) — uses <c>Orientation</c> + <c>Wrap</c>.</summary>
    Flex,
    /// <summary>Explicit grid (the retired GridLayout) — uses <c>Cols</c>.</summary>
    Grid,
    /// <summary>Responsive auto-tile (the retired Dashboard).</summary>
    Auto,
}

/// <summary>Semantic landmark role for <see cref="Fuaran.Box"/> (Phase 3159, D78) — selects
/// the HTML landmark element orthogonally to <see cref="BoxLayoutMode"/>.</summary>
public enum BoxRoleKind
{
    /// <summary>Plain grouping container (<c>&lt;div&gt;</c>); omitted on wire.</summary>
    Group,
    /// <summary>Thematic section landmark (<c>&lt;section&gt;</c>).</summary>
    Section,
    /// <summary>Primary document content landmark (<c>&lt;main&gt;</c>); at most one non-hidden instance per scope.</summary>
    Main,
    /// <summary>Navigation link group landmark (<c>&lt;nav&gt;</c>).</summary>
    Navigation,
    /// <summary>Complementary or marginalia landmark (<c>&lt;aside&gt;</c>).</summary>
    Aside,
    /// <summary>Introductory header landmark (<c>&lt;header&gt;</c>).</summary>
    Header,
    /// <summary>Trailing footer landmark (<c>&lt;footer&gt;</c>).</summary>
    Footer,
}

/// <summary>Options for <see cref="Fuaran.Box"/> — the unified container
/// (Phase 390). <see cref="Fuaran.Stack"/> / <see cref="Fuaran.Grid"/> /
/// <see cref="Fuaran.Dashboard"/> / <see cref="Fuaran.Card"/> remain as
/// Box-emitting conveniences over this.</summary>
public sealed record BoxOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>Layout mode (default Flex).</summary>
    public BoxLayoutMode Layout { get; init; } = BoxLayoutMode.Flex;

    /// <summary>Semantic role (default Group).</summary>
    public BoxRoleKind Role { get; init; } = BoxRoleKind.Group;

    /// <summary>Flex axis (default vertical) — used when <c>Layout = Flex</c>.</summary>
    public Orientation Orientation { get; init; } = Orientation.Vertical;

    /// <summary>Flex wrap at narrow widths — used when <c>Layout = Flex</c>.</summary>
    public bool Wrap { get; init; }

    /// <summary>Grid column count (default 12) — used when <c>Layout = Grid</c>.</summary>
    public int Cols { get; init; } = 12;

    /// <summary>Optional container heading (typically for <c>Role = Card</c>).</summary>
    public Text? Heading { get; init; }

    /// <summary>The child nodes.</summary>
    public IEnumerable<FuaranNode>? Children { get; init; }

    /// <summary>
    /// Keep this box and everything under it on ONE page when the rendering is
    /// paged (Phase 1473). It declares the one fact a host cannot recover from a
    /// rendering — <em>this subtree is one thing</em> — and says nothing about the
    /// medium: no page size, no margin, no sheet number, no running header.
    /// Realised in CSS inside a print media block, so it holds with no script and
    /// a screen rendering is unchanged.
    /// </summary>
    public bool KeepTogether { get; init; }

    /// <summary>
    /// Start this box at the top of a fresh page when the rendering is paged
    /// (Phase 1473). There is deliberately no break-after counterpart: a break
    /// after this box is a break before the next one.
    /// </summary>
    public bool BreakBefore { get; init; }

    /// <summary>
    /// Optional container-scoped <c>--fuaran-*</c> CSS custom-property overrides
    /// (Phase 3179, D80). Applied directly on the box's container element so its
    /// subtree inherits the overrides without leaking to ancestors or siblings.
    /// </summary>
    public IReadOnlyDictionary<string, string>? ThemeScope { get; init; }

    /// <summary>
    /// Optional bounded keyboard bindings mapping closed <see cref="BoxKey"/>
    /// values to typed actions routed through default-deny <c>CanDispatch</c>
    /// on a focusable container (Phase 3180, D81).
    /// </summary>
    public IEnumerable<KeyBinding>? KeyBindings { get; init; }
}

// ─── Display ────────────────────────────────────────────────────────────────

/// <summary>Options for <see cref="Fuaran.Metric"/>.</summary>
public sealed record MetricOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The metric label.</summary>
    public required Text Label { get; init; }

    /// <summary>The metric value (bind a literal or a data source).</summary>
    public required Binding<double> Value { get; init; }

    /// <summary>Display format for the value.</summary>
    public CellFormat Format { get; init; } = CellFormat.None;

    /// <summary>An optional trend value.</summary>
    public Binding<double>? Trend { get; init; }

    /// <summary>Display format for the trend value.</summary>
    public CellFormat? TrendFormat { get; init; }

    /// <summary>
    /// Which DIRECTION of movement is good (Phase 867). The default,
    /// <see cref="TrendPolarity.HigherIsBetter"/>, is omitted on the wire.
    /// <see cref="TrendPolarity.LowerIsBetter"/> inverts the SENTIMENT only —
    /// sentiment = sign(trend) × polarity — so a falling error rate reads as an
    /// improvement while the numeric text and its sign are untouched. This is
    /// NOT <see cref="FuaranNode.WithTone"/>: tone says how the metric stands NOW, polarity
    /// says which way is better. One slot could never have said both.
    /// </summary>
    public TrendPolarity TrendPolarity { get; init; } = TrendPolarity.HigherIsBetter;

    /// <summary>
    /// Further comparisons (Phase 2472), each rendered as one more trend line under
    /// <see cref="Trend"/> with its own label, glyph and sentiment — a figure against
    /// last week AND last year at once. Empty (the default) is omitted on the wire.
    /// </summary>
    public IEnumerable<MetricComparison>? Comparisons { get; init; }

    /// <summary>An optional leading icon name.</summary>
    public string? Icon { get; init; }

    /// <summary>Optional supporting subtext.</summary>
    public Text? Subtext { get; init; }
}

/// <summary>One further comparison on a <see cref="Fuaran.Metric"/> (Phase 2472).</summary>
/// <param name="Label">What the figure is compared against ("vs same day last year"),
/// rendered after the figure. Required: an unlabelled second comparison is ambiguous
/// against the first.</param>
/// <param name="Value">The comparison's signed value.</param>
/// <param name="Format">Display format for the value; <c>null</c> is
/// <see cref="CellFormat.None"/>, omitted on the wire.</param>
/// <param name="Polarity">Which direction of movement is good, exactly as
/// <see cref="MetricOptions.TrendPolarity"/>; the default is omitted on the wire.</param>
public sealed record MetricComparison(
    Text Label,
    Binding<double> Value,
    CellFormat? Format = null,
    TrendPolarity Polarity = TrendPolarity.HigherIsBetter);

/// <summary>One figure a markdown text cites (Phase 2591).</summary>
/// <param name="Name">What the text's <c>cite:name</c> link destination says: letters,
/// digits, <c>-</c> and <c>_</c>, unique in the list.</param>
/// <param name="Reference">The reference naming the Fact; renderers stamp it as
/// <c>data-fact</c>. Opaque to the language.</param>
/// <param name="Label">What the figure is, for a screen reader; never printed.</param>
public sealed record MarkdownCitation(string Name, string Reference, Text? Label = null);

/// <summary>Options for <see cref="Fuaran.Heading"/>.</summary>
public sealed record HeadingOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The heading text.</summary>
    public required Text Text { get; init; }

    /// <summary>The heading level 1..6 (default 2).</summary>
    public int Level { get; init; } = 2;
}

/// <summary>Options for <see cref="Fuaran.Markdown"/>.</summary>
public sealed record MarkdownOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The markdown source text.</summary>
    public required Text Text { get; init; }

    /// <summary>The figures the text cites (Phase 2591), each placed by a link whose
    /// destination is <c>cite:name</c>; omitted on the wire when empty.</summary>
    public IEnumerable<MarkdownCitation>? Citations { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Text"/>.</summary>
public sealed record TextOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The text, rendered literally (never parsed as markdown).</summary>
    public required Text Text { get; init; }
}

// ─── Input ──────────────────────────────────────────────────────────────────

/// <summary>One secondary action item in <see cref="ButtonOptions.Menu"/> (Phase 3341, D118).</summary>
public sealed record ButtonMenuItemOptions
{
    /// <summary>Required non-empty visible and accessible item label.</summary>
    public required Text Label { get; init; }

    /// <summary>The action dispatched through default-deny <c>CanDispatch</c> when activated.</summary>
    public FuaranAction? Action { get; init; }

    /// <summary>Optional non-empty leading icon identifier.</summary>
    public string? Icon { get; init; }

    /// <summary>Whether this individual menu item is disabled (omitted on the wire at <c>false</c>).</summary>
    public bool Disabled { get; init; }

    /// <summary>Semantic tone styling for the menu item (omitted on the wire at <c>Tone.Default</c>).</summary>
    public Tone Tone { get; init; } = Tone.Default;
}

/// <summary>Options for <see cref="Fuaran.Button"/>.</summary>
public sealed record ButtonOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The button label.</summary>
    public required Text Label { get; init; }

    /// <summary>An optional leading icon name.</summary>
    public string? Icon { get; init; }

    /// <summary>
    /// What the button raises when clicked (Phase 1153). When <see cref="Menu"/> is
    /// empty or unset, unset <c>OnClick</c> defaults to <see cref="FuaranAction.Empty"/>
    /// (preserving pre-3341 single-button wire bytes). When <see cref="Menu"/> is
    /// non-empty, unset <c>OnClick</c> omits <c>onClick</c> (pure action-menu button)
    /// and a present <c>OnClick</c> produces a split primary-plus-chevron button.
    /// </summary>
    public FuaranAction? OnClick { get; init; }

    /// <summary>Optional bounded secondary action items (at most 32 items; Phase 3341, D118).</summary>
    public System.Collections.Generic.IReadOnlyList<ButtonMenuItemOptions>? Menu { get; init; }
}
