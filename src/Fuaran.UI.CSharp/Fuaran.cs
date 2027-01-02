using System.Collections.Generic;
using System.Linq;
using FsFactory = global::Fuaran.UI.Fuaran;
using FsTypes = Fuaran.UI.Types;
using FsGen = Fuaran.UI.Generated;
using FsNode = Fuaran.UI.Generated.Node<object>;

namespace Fuaran.UI.CSharp;

// ============================================================================
//  Fuaran — the C# authoring surface. Static factory + options-object per node
//  kind (matching the TS/Python hosts), each calling the corresponding F# smart
//  constructor (`Fuaran.metric`, …) so the veneer inherits `Defaults` +
//  per-component ARIA by construction — the smart-ctor coupling is an internal
//  detail, never on the public surface.
//
//  This file carries the foundation set (Phase 304). Phase 305 completes the
//  ~40-shape vocabulary under Factories/ by extending this same partial class.
//
//  SPEC-CONSTRUCTION-TRIPWIRE — the `new FsGen.<X>(…)` calls below are positional
//  on purpose. C# has no copy-and-update over an F# record, so an additive spec
//  slot lands here as CS7036, at the one site that has to decide whether the
//  veneer exposes the new slot or passes the F# default explicitly. That is the
//  mechanism, not churn to be routed around. Pinned in both directions, this
//  marker included, by src/Fuaran.UI.Tests/SpecConstructionTests.fs
//  ("The C# authoring veneer").
// ============================================================================

/// <summary>The C# authoring entry points for Fuaran UI trees.</summary>
public static partial class Fuaran
{
    // ─── Internal helpers (the FSharp.Core-facing seam stays here) ──────────

    internal static Microsoft.FSharp.Collections.FSharpList<FsNode> Kids(IEnumerable<FuaranNode>? children) =>
        Fs.List((children ?? Enumerable.Empty<FuaranNode>()).Select(c => c.Inner));

    // Phase 692/694 swap: the generated spec records carry `Icon: string option`
    // directly (no `IconSource` wrap).
    internal static Microsoft.FSharp.Core.FSharpOption<string> Icon(string? icon) =>
        icon is null
            ? Microsoft.FSharp.Core.FSharpOption<string>.None
            : Microsoft.FSharp.Core.FSharpOption<string>.Some(icon);

    // The three display kinds without an F# smart constructor (Badge / Sparkline /
    // Spacer) are built directly here with the same defaults `buildNode` applies —
    // Accessibility=None (their smart-ctor default would be `none` anyway), so the
    // output is byte-identical to what a smart ctor would produce (and to the bare
    // corpus). Every other kind couples to its smart ctor.
    // Generated Node ctor is Generated.fs declaration order (Id, Kind,
    // Accessibility, ExtraAttributes, Motion, State, Style, Tooltip); `Id` is a
    // bare string, and `State = None` / `Style = None` are the canonical
    // empty-state / default-style shapes since the swap. `Tooltip = None` is
    // the trait's absence (Phase 1112) — attached afterwards, if at all, by
    // `FuaranNode.WithTooltip`, because a hint is a decoration on a built node
    // rather than a parameter of building one. `Visible = None` (Phase 1535)
    // follows the same rule and the same reasoning — attached, if at all, by
    // `FuaranNode.WithVisible`.
    internal static FuaranNode BuildBare(string id, FsGen.NodeKind<object> kind) =>
        new(new FsNode(
            id,
            kind,
            Fs.None<FsGen.Accessibility>(),
            Fs.None<Microsoft.FSharp.Collections.FSharpMap<string, string>>(),
            Fs.None<FsGen.Node<object>>(),
            global::Fuaran.UI.HostPrelude.KeptMembersModule.empty,
            Fs.None<FsGen.Motion>(),
            Fs.None<FsGen.StateBehaviour<object>>(),
            Fs.None<FsGen.SemanticStyle>(),
            Fs.None<FsGen.TextSource>(),
            Fs.None<FsGen.Binding<bool>>()));

    // ─── Layout ─────────────────────────────────────────────────────────────

    /// <summary>The unified container (Phase 390) — layout mode + semantic role.
    /// <see cref="Stack"/> / <see cref="Grid"/> / <see cref="Dashboard"/> /
    /// <see cref="Card"/> are Box-emitting conveniences over this.</summary>
    public static FuaranNode Box(BoxOptions options)
    {
        // BoxLayout cases are positional since the swap: Flex(direction, wrap, gap)
        // / Grid(cols, templateColumns, gap) — the FlexLayout / GridTemplate
        // payload records are retired.
        FsGen.BoxLayout layout = options.Layout switch
        {
            BoxLayoutMode.Grid => FsGen.BoxLayout.NewGrid(options.Cols, Fs.None<string>(), Fs.None<int>()),
            BoxLayoutMode.Auto => FsGen.BoxLayout.Auto,
            _ => FsGen.BoxLayout.NewFlex(options.Orientation.ToFs(), options.Wrap, Fs.None<int>()),
        };

        FsGen.BoxRole role = options.Role switch
        {
            BoxRoleKind.Section => FsGen.BoxRole.Section,
            BoxRoleKind.Main => FsGen.BoxRole.Main,
            BoxRoleKind.Navigation => FsGen.BoxRole.Navigation,
            BoxRoleKind.Aside => FsGen.BoxRole.Aside,
            BoxRoleKind.Header => FsGen.BoxRole.Header,
            BoxRoleKind.Footer => FsGen.BoxRole.Footer,
            _ => FsGen.BoxRole.Group,
        };

        var heading = options.Heading is { } h ? Fs.Some(h.Inner) : Fs.None<FsGen.TextSource>();

        var themeScope = options.ThemeScope is { Count: > 0 } ts
            ? Fs.Some(Fs.Map(ts))
            : Fs.None<Microsoft.FSharp.Collections.FSharpMap<string, string>>();

        var keyBindings = options.KeyBindings is { } kbs
            ? Fs.List(System.Linq.Enumerable.Select(kbs, static k => k.Inner))
            : Fs.Empty<FsGen.KeyBinding<object>>();

        // Generated BoxSpec ctor is Generated.fs declaration order (Children,
        // Heading, Layout, Role, KeepTogether, BreakBefore, ThemeScope, KeyBindings).
        return new(FsFactory.box<object>(
            options.Id,
            new FsGen.BoxSpec<object>(
                Kids(options.Children),
                heading,
                layout,
                role,
                options.KeepTogether,
                options.BreakBefore,
                themeScope,
                keyBindings)));
    }

    // The F# convenience records these four lower through are obsolete (Phase 2055)
    // in favour of building the Box directly. The F# constructors that take them are
    // not, and they carry each convenience's accessibility default, so the veneer keeps
    // calling them and names the record only here.
#pragma warning disable CS0618
    /// <summary>A dashboard — a thematic section region with responsive auto-tile layout.</summary>
    public static FuaranNode Dashboard(DashboardOptions options) =>
        new(FsFactory.dashboard<object>(options.Id, new FsTypes.DashboardSpec<object>(Kids(options.Children))));

    /// <summary>A semantic section container with responsive auto-tile layout and auto surface/appearance.</summary>
    public static FuaranNode Section(string id, IEnumerable<FuaranNode> children) =>
        new(FsFactory.section<object>(id, Kids(children)));

    /// <summary>A vertical (or horizontal) stack of children.</summary>
    public static FuaranNode Stack(StackOptions options) =>
        new(FsFactory.stack<object>(
            options.Id,
            new FsTypes.StackSpec<object>(options.Orientation.ToFs(), Kids(options.Children), options.Wrap)));

    /// <summary>A CSS-grid layout of children.</summary>
    public static FuaranNode Grid(GridOptions options) =>
        new(FsFactory.gridLayout<object>(
            options.Id,
            new FsTypes.GridLayoutSpec<object>(
                options.Cols,
                Kids(options.Children),
                Microsoft.FSharp.Core.FSharpOption<string>.None)));

    /// <summary>A card container with an optional heading.</summary>
    public static FuaranNode Card(CardOptions options) =>
        new(FsFactory.card<object>(
            options.Id,
            new FsTypes.CardSpec<object>(
                options.Heading is { } h ? Fs.Some(h.Inner) : Fs.None<FsGen.TextSource>(),
                Kids(options.Children))));
#pragma warning restore CS0618

    // ─── Display ──────────────────────────────────────────────────────────────

    /// <summary>A labelled numeric metric.</summary>
    public static FuaranNode Metric(MetricOptions options) =>
        new(FsFactory.metric<object>(
            options.Id,
            // Generated MetricSpec ctor is Generated.fs declaration order (Label, Value,
            // Format, Trend, TrendFormat, TrendPolarity, Comparisons, Icon, Subtext).
            new FsGen.MetricSpec(
                options.Label.Inner,
                options.Value.Inner,
                options.Format.Inner,
                options.Trend is { } t ? Fs.Some(t.Inner) : Fs.None<global::Fuaran.UI.Generated.Binding<double>>(),
                options.TrendFormat is { } tf ? Fs.Some(tf.Inner) : Fs.None<FsGen.CellFormat>(),
                options.TrendPolarity.ToFs(),
                Fs.List((options.Comparisons ?? Enumerable.Empty<MetricComparison>())
                    .Select(c => new FsGen.MetricComparison(
                        c.Label.Inner,
                        c.Value.Inner,
                        (c.Format ?? CellFormat.None).Inner,
                        c.Polarity.ToFs()))),
                Icon(options.Icon),
                options.Subtext is { } s ? Fs.Some(s.Inner) : Fs.None<FsGen.TextSource>())));

    /// <summary>A heading (<c>&lt;h1&gt;</c>…<c>&lt;h6&gt;</c>).</summary>
    public static FuaranNode Heading(HeadingOptions options) =>
        new(FsFactory.heading<object>(
            options.Id,
            new FsGen.HeadingSpec(options.Level, options.Text.Inner)));

    /// <summary>A markdown block.</summary>
    public static FuaranNode Markdown(MarkdownOptions options) =>
        new(FsFactory.markdownSpec<object>(options.Id, new FsGen.MarkdownSpec(
            Fs.List((options.Citations ?? Enumerable.Empty<MarkdownCitation>())
                .Select(c => new FsGen.MarkdownCitation(
                    c.Label is { } l ? Fs.Some(l.Inner) : Fs.None<FsGen.TextSource>(),
                    c.Name,
                    c.Reference))),
            options.Text.Inner)));

    /// <summary>Running text exactly as written (Phase 2536): escaped into one inline
    /// container and never parsed. Use <see cref="Markdown"/> when the text carries formatting.</summary>
    public static FuaranNode Text(TextOptions options) =>
        new(FsFactory.textSpec<object>(options.Id, new FsGen.TextSpec(options.Text.Inner)));

    // ─── Input ────────────────────────────────────────────────────────────────

    internal static Microsoft.FSharp.Collections.FSharpList<FsGen.ButtonMenuItem<object>> MenuItems(
        IEnumerable<ButtonMenuItemOptions>? items) =>
        Fs.List((items ?? Enumerable.Empty<ButtonMenuItemOptions>()).Select(m =>
            // Generated ButtonMenuItem ctor is Generated.fs declaration order
            // (Action, Disabled, Icon, Label, Tone).
            new FsGen.ButtonMenuItem<object>(
                (m.Action ?? FuaranAction.Empty).Inner,
                m.Disabled,
                Icon(m.Icon),
                m.Label.Inner,
                m.Tone.ToFs())));

    /// <summary>A button. <c>OnClick</c> takes a wire-representable
    /// <see cref="FuaranAction"/> (Phase 1153); when <c>Menu</c> is empty or unset,
    /// unset <c>OnClick</c> defaults to <see cref="FuaranAction.Empty"/>, whereas
    /// when <c>Menu</c> is non-empty, unset <c>OnClick</c> omits <c>onClick</c>
    /// (pure action-menu button; Phase 3341, D118).</summary>
    public static FuaranNode Button(ButtonOptions options)
    {
        var hasMenu = options.Menu is { Count: > 0 };
        var onClickOpt =
            options.OnClick is not null
                ? Fs.Some(options.OnClick.Inner)
                : hasMenu
                    ? Fs.None<FsGen.Action<object>>()
                    : Fs.Some(FuaranAction.Empty.Inner);

        return new(FsFactory.button<object>(
            options.Id,
            // Generated ButtonSpec ctor is Generated.fs declaration order (Label,
            // OnClick, Icon, Tooltip, Disabled, Affordance, Menu).
            new FsGen.ButtonSpec<object>(
                options.Label.Inner,
                onClickOpt,
                Icon(options.Icon),
                Fs.None<FsGen.TextSource>(),
                Fs.None<global::Fuaran.UI.Generated.Binding<bool>>(),
                Fs.None<FsGen.Affordance>(),
                MenuItems(options.Menu))));
    }

    /// <summary>A pure secondary action-menu button (<c>onClick</c> omitted; Phase 3341, D118).</summary>
    public static FuaranNode MenuButton(string id, Text label, IReadOnlyList<ButtonMenuItemOptions> menu, string? icon = null) =>
        Button(new ButtonOptions { Id = id, Label = label, Icon = icon, Menu = menu });

    /// <summary>A split primary-plus-chevron button (<c>onClick</c> + <c>menu</c>; Phase 3341, D118).</summary>
    public static FuaranNode SplitButton(
        string id,
        Text label,
        FuaranAction onClick,
        IReadOnlyList<ButtonMenuItemOptions> menu,
        string? icon = null) =>
        Button(new ButtonOptions { Id = id, Label = label, Icon = icon, OnClick = onClick, Menu = menu });

    /// <summary>An ergonomic primary button (<c>Tone = Brand</c>, <c>Appearance = Solid</c>).</summary>
    public static FuaranNode PrimaryButton(ButtonOptions options) =>
        Button(options).WithTone(Tone.Brand).WithAppearance(Appearance.Solid);

    /// <summary>An ergonomic secondary button (<c>Appearance = Outline</c>).</summary>
    public static FuaranNode SecondaryButton(ButtonOptions options) =>
        Button(options).WithAppearance(Appearance.Outline);

    /// <summary>An ergonomic tertiary button (<c>Tone = Brand</c>, <c>Appearance = Plain</c>).</summary>
    public static FuaranNode TertiaryButton(ButtonOptions options) =>
        Button(options).WithTone(Tone.Brand).WithAppearance(Appearance.Plain);

    /// <summary>An ergonomic destructive button (<c>Tone = Critical</c>, <c>Appearance = Solid</c>).</summary>
    public static FuaranNode DestructiveButton(ButtonOptions options) =>
        Button(options).WithTone(Tone.Critical).WithAppearance(Appearance.Solid);
}
