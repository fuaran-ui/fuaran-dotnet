using System.Collections.Generic;
using System.Linq;
using FsFactory = global::Fuaran.UI.Fuaran;
using FsTypes = Fuaran.UI.Types;
using FsGen = Fuaran.UI.Generated;

namespace Fuaran.UI.CSharp;

// Phase 305 — the remaining Display kinds (Heading / Markdown / Metric ship in the
// foundation). Badge / Sparkline / Spacer have no F# smart constructor, so they
// build bare (their ARIA default is `none`, so bare == smart-ctor output == corpus).
//
// SPEC-CONSTRUCTION-TRIPWIRE — the `new FsGen.<X>(…)` calls below are positional on
// purpose, and must stay so. C# has no copy-and-update over an F# record, so an
// additive spec slot lands here as CS7036 — at the one site that has to decide
// whether the veneer exposes the new slot or passes the F# default explicitly (see
// Link's LinkProtection). That is the mechanism, not churn to be routed around; the
// VB tier authors through this veneer, so it is the tripwire for both languages.
// Pinned in both directions, this marker included, by
// src/Fuaran.UI.Tests/SpecConstructionTests.fs ("The C# authoring veneer").
public static partial class Fuaran
{
    /// <summary>A badge / pill. (Built bare — no F# smart ctor; ARIA default is none.)</summary>
    public static FuaranNode Badge(BadgeOptions options) =>
        BuildBare(
            options.Id,
            // Phase 692 — the category wrapper is gone; the kind factories are flat.
            // NodeKind's declaring type is Fuaran.UI.Generated since the 4b swap
            // (the Types.fs name is an erased abbreviation, invisible to C#).
            FsGen.NodeKind<object>.NewBadge(new FsGen.BadgeSpec(options.Label.Inner)));

    /// <summary>A sparkline. (Built bare — no F# smart ctor.)</summary>
    public static FuaranNode Sparkline(SparklineOptions options) =>
        BuildBare(
            options.Id,
            FsGen.NodeKind<object>.NewSparkline(
                new FsGen.SparklineSpec(
                    // Generated SparklineSpec.Source binds an F# `float list` — re-type the
                    // facade's IEnumerable binding at the seam.
                    Fs.MapBinding(
                        (options.Source ?? Binding.Static(Enumerable.Empty<double>())).Inner,
                        xs => Fs.List(xs)))));

    // Phase 459 — Spacer retired: inter-child space is now a Box layout `Gap`
    // (see BoxOptions), not a node.

    /// <summary>A callout / banner.</summary>
    public static FuaranNode Callout(CalloutOptions options) =>
        new(FsFactory.callout<object>(
            options.Id,
            // Generated CalloutSpec ctor is Generated.fs declaration order (Body,
            // Dismissable, Heading, Icon, OnDismiss).
            new FsGen.CalloutSpec<object>(
                options.Body.Inner,
                options.Dismissable,
                options.Heading is { } h ? Fs.Some(h.Inner) : Fs.None<FsGen.TextSource>(),
                Icon(options.Icon),
                options.OnDismiss is { } act ? Fs.Some(act.Inner) : Fs.None<FsGen.Action<object>>())));

    /// <summary>A progress indicator.</summary>
    public static FuaranNode Progress(ProgressOptions options) =>
        new(FsFactory.progress<object>(
            options.Id,
            // Generated ProgressSpec ctor is Generated.fs declaration order (Fraction,
            // Indeterminate, Label, Caveat).
            new FsGen.ProgressSpec(
                (options.Fraction ?? 0.0).Inner,
                options.Indeterminate,
                options.Label is { } l ? Fs.Some(l.Inner) : Fs.None<FsGen.TextSource>(),
                options.Caveat is { } c ? Fs.Some(c.Inner) : Fs.None<FsGen.TextSource>())));

    /// <summary>A loading-skeleton placeholder of <c>Rows</c> rows.</summary>
    public static FuaranNode Skeleton(SkeletonOptions options) =>
        new(FsFactory.skeleton<object>(options.Id, options.Rows));

    /// <summary>A standalone icon (Phase 821) — decorative by default
    /// (no <c>Label</c> → <c>aria-hidden</c>); meaningful with a <c>Label</c>
    /// (<c>role="img"</c> + <c>aria-label</c>).</summary>
    public static FuaranNode Icon(IconOptions options) =>
        new(FsFactory.iconSpec<object>(
            options.Id,
            // Generated IconSpec ctor is Generated.fs declaration order
            // (Icon, Size, Label).
            new FsGen.IconSpec(
                options.Icon,
                options.Size.ToFs(),
                Icon(options.Label))));

    /// <summary>A single label-left / value-right row.</summary>
    public static FuaranNode LabelValueRow(LabelValueRowOptions options) =>
        new(FsFactory.labelValueRow<object>(
            options.Id,
            // Generated LabelValueRowSpec ctor is Generated.fs declaration order
            // (Format, Label, Value, Help).
            new FsGen.LabelValueRowSpec(
                options.Format.Inner,
                options.Label.Inner,
                options.Value.Inner,
                options.Help is { } h ? Fs.Some(h.Inner) : Fs.None<FsGen.TextSource>())));

    /// <summary>A labeled TEXT fact tile — the complementary kind to the numeric
    /// <see cref="Fuaran.Metric"/> (0.2.0 wave: text values belong in Fact, not a
    /// Metric's numeric value slot).</summary>
    public static FuaranNode Fact(FactOptions options) =>
        new(FsFactory.factSpec<object>(
            options.Id,
            // Generated FactSpec ctor is Generated.fs declaration order (Help,
            // Icon, Label, Value, Reference).
            new FsGen.FactSpec(
                options.Help is { } h ? Fs.Some(h.Inner) : Fs.None<FsGen.TextSource>(),
                Icon(options.Icon),
                options.Label.Inner,
                options.Value.Inner,
                options.Reference is { } r ? Fs.Some(r) : Fs.None<string>())));

    /// <summary>A crawlable hyperlink (a real <c>&lt;a href&gt;</c>).</summary>
    public static FuaranNode Link(LinkOptions options) =>
        new(FsFactory.linkSpec<object>(
            options.Id,
            // Generated LinkSpec ctor is Generated.fs declaration order (Href, Label,
            // Download, Rel, Target) — Download moved ahead of Rel/Target.
            new FsGen.LinkSpec(
                options.Href.Inner,
                options.Label.Inner,
                options.Download,
                Fs.OptStr(options.Rel),
                Fs.OptStr(options.Target),
                // Phase 812 — email protection stays opt-in via the F# surface for
                // now; the veneer emits the unprotected default.
                Microsoft.FSharp.Core.FSharpOption<FsGen.LinkProtection>.None)));

    /// <summary>A standalone image.</summary>
    public static FuaranNode Image(ImageOptions options) =>
        new(FsFactory.imageSpec<object>(
            options.Id,
            // Generated ImageSpec ctor is Generated.fs declaration order (Alt, Src,
            // Variant, then the Phase 1077 presentation slots) — Alt leads, the old
            // hand order led with Src.
            new FsGen.ImageSpec(
                options.Alt.Inner,
                options.Src.Inner,
                options.Variant.ToFs(),
                options.Fit.ToFs(),
                options.AspectRatio.ToFs(),
                options.Loading.ToFs(),
                Fs.List((options.SrcSet ?? Enumerable.Empty<SrcSetEntry>())
                    .Select(e => new FsGen.SrcSetEntry(e.Src.Inner, e.Width))),
                options.Expandable,
                options.Caption is { } cap ? Fs.Some(cap.Inner) : Fs.None<FsGen.TextSource>())));

    /// <summary>A video playback surface. Autoplay never renders without a muted
    /// attribute — the pairing is what the declaration means, not a default.</summary>
    public static FuaranNode Video(VideoOptions options) =>
        new(FsFactory.mediaSpec<object>(
            options.Id,
            // Generated MediaSpec ctor is Generated.fs declaration order
            // (Controls, Kind, Label, Loop, Src).
            new FsGen.MediaSpec(
                options.Controls,
                FsGen.MediaKind.NewVideo(
                    options.Autoplay,
                    options.Poster is { } poster ? Fs.Some(poster.Inner) : Fs.None<FsGen.Binding<string>>()),
                options.Label.Inner,
                options.Loop,
                options.Src.Inner,
                ToFsTracks(options.Tracks),
                options.Transcript is { } vt ? Fs.Some(vt.Inner) : Fs.None<FsGen.TextSource>())));

    /// <summary>An audio playback surface. There is deliberately no autoplay option:
    /// the wire case carries no such slot, so a page cannot begin making sound
    /// unbidden.</summary>
    public static FuaranNode Audio(AudioOptions options) =>
        new(FsFactory.mediaSpec<object>(
            options.Id,
            new FsGen.MediaSpec(
                options.Controls,
                FsGen.MediaKind.Audio,
                options.Label.Inner,
                options.Loop,
                options.Src.Inner,
                ToFsTracks(options.Tracks),
                options.Transcript is { } at ? Fs.Some(at.Inner) : Fs.None<FsGen.TextSource>())));

    /// <summary>Lower the veneer's track records onto the generated ones, preserving
    /// authored order. Shared by <see cref="Video"/> and <see cref="Audio"/>: the slot
    /// lives on the spec, not on the video case, so both surfaces carry it.</summary>
    private static Microsoft.FSharp.Collections.FSharpList<FsGen.TrackEntry> ToFsTracks(
        IEnumerable<TrackEntry>? tracks) =>
        Fs.List((tracks ?? Enumerable.Empty<TrackEntry>())
            .Select(t => new FsGen.TrackEntry(t.Default, t.Kind.ToFs(), t.Label.Inner, t.Src.Inner, t.SrcLang)));

    /// <summary>A sandboxed external URL or inline-HTML embed (Phase 1111, extended Phase 3179 D80).
    /// External URL embeds pass <see cref="EmbedOptions.Src"/> through the <c>embed</c>
    /// egress class (<c>https</c> only); inline-document embeds pass <see cref="EmbedOptions.SrcDoc"/>
    /// and are strictly locked to <c>sandbox=""</c>.</summary>
    public static FuaranNode Embed(EmbedOptions options) =>
        new(FsFactory.embedSpec<object>(
            options.Id,
            // Generated EmbedSpec ctor is Generated.fs declaration order
            // (AspectRatio, Permissions, Src, SrcDoc, Title).
            new FsGen.EmbedSpec(
                options.AspectRatio.ToFs(),
                // Phase 2346 — EmbedPermission.None (the zero value) maps to no case
                // and is dropped: the wire's no-grant form is absence.
                Fs.List(
                    (options.Permissions ?? Enumerable.Empty<EmbedPermission>())
                        .Select(p => p.ToFs())
                        .OfType<FsGen.EmbedPermission>()),
                options.Src is { } src
                    ? Fs.Some(src.Inner)
                    : Fs.None<FsGen.Binding<string>>(),
                options.SrcDoc is { } srcDoc
                    ? Fs.Some(srcDoc)
                    : Fs.None<string>(),
                options.Title.Inner)));

    /// <summary>Phase 1120 — lower one authored row and its whole subtree onto the
    /// generated record. Recursive, because the row type is: a `TreeItem` holds
    /// `TreeItem`s, and the veneer has no reason to flatten what the wire nests.</summary>
    private static FsGen.TreeItem ToFsTreeItem(TreeItemOptions item) =>
        // Generated TreeItem ctor is Generated.fs declaration order
        // (Children, Icon, Id, Label).
        new(Fs.List((item.Children ?? Enumerable.Empty<TreeItemOptions>()).Select(ToFsTreeItem)),
            item.Icon is null
                ? Microsoft.FSharp.Core.FSharpOption<string>.None
                : Microsoft.FSharp.Core.FSharpOption<string>.Some(item.Icon),
            item.Id,
            item.Label.Inner);

    /// <summary>A hierarchy the reader walks with one focus — the WAI-ARIA tree
    /// pattern, with roving tabindex and arrow-key traversal owned by the renderer.
    /// Naming <see cref="TreeOptions.ExpandedStateKey"/> is what makes the rows
    /// open and close; a tree that names it not renders fully expanded and static.
    /// There is deliberately no <c>Expandable</c> flag — the key IS the affordance.</summary>
    public static FuaranNode Tree(TreeOptions options) =>
        new(FsFactory.treeSpec<object>(
            options.Id,
            // Generated TreeSpec ctor is Generated.fs declaration order
            // (ExpandedStateKey, Items, OnSelect, SelectionStateKey). The handler is
            // never authorable from this veneer — the C# surface exposes no Action
            // vocabulary at all — so it is always None here, and a C#-authored tree
            // reports selection through SelectionStateKey, which is the wire-survivable
            // route in any case.
            new FsGen.TreeSpec<object>(
                options.ExpandedStateKey is null
                    ? Microsoft.FSharp.Core.FSharpOption<string>.None
                    : Microsoft.FSharp.Core.FSharpOption<string>.Some(options.ExpandedStateKey),
                Fs.List((options.Items ?? Enumerable.Empty<TreeItemOptions>()).Select(ToFsTreeItem)),
                Microsoft.FSharp.Core.FSharpOption<
                    Microsoft.FSharp.Core.FSharpFunc<string, FsGen.Action<object>>>.None,
                options.SelectionStateKey is null
                    ? Microsoft.FSharp.Core.FSharpOption<string>.None
                    : Microsoft.FSharp.Core.FSharpOption<string>.Some(options.SelectionStateKey))));

    /// <summary>A structured item list.</summary>
    public static FuaranNode List(ListOptions options) =>
        new(FsFactory.listSpec<object>(
            options.Id,
            new FsGen.ListSpec(
                Fs.List((options.Items ?? Enumerable.Empty<Text>()).Select(t => t.Inner)),
                options.Ordered)));

    /// <summary>A separator rule (<see cref="FsGen.DividerSpec"/>) with optional orientation and centred caption.</summary>
    public static FuaranNode Divider(DividerOptions options) =>
        new(FsFactory.dividerSpec<object>(
            options.Id,
            new FsGen.DividerSpec(
                options.Label is { } label ? Fs.Some(label.Inner) : Fs.None<FsGen.TextSource>(),
                options.Orientation.ToFs())));

    /// <summary>A transient in-tree toast notification.</summary>
    public static FuaranNode Toast(ToastOptions options) =>
        new(FsFactory.toast<object>(
            options.Id,
            // Generated ToastSpec ctor is Generated.fs declaration order (Dismissable,
            // Message, Open).
            new FsGen.ToastSpec(options.Dismissable, options.Message.Inner, (options.Open ?? false).Inner)));

    /// <summary>A deterministic code block.</summary>
    public static FuaranNode CodeBlock(CodeBlockOptions options) =>
        new(FsFactory.codeBlockSpec<object>(
            options.Id,
            // Generated CodeBlockSpec ctor is Generated.fs declaration order (Code,
            // Copyable, HighlightLines, Language, LineNumbers), not the old hand order.
            new FsGen.CodeBlockSpec(
                options.Code,
                options.Copyable,
                Fs.List(options.HighlightLines ?? Enumerable.Empty<int>()),
                options.Language,
                options.LineNumbers)));

    /// <summary>A LaTeX math block.</summary>
    public static FuaranNode Math(MathOptions options) =>
        new(FsFactory.mathSpec<object>(
            options.Id,
            new FsGen.MathSpec(options.Source, options.Display.ToFs())));

    private static Microsoft.FSharp.Core.FSharpOption<FsGen.DrawingAxisBinding> MapDrawingAxis(DrawingAxisBindingOptions? axis) =>
        axis is null
            ? Fs.None<FsGen.DrawingAxisBinding>()
            : Fs.Some(new FsGen.DrawingAxisBinding(
                axis.Initial.HasValue ? Fs.Some(axis.Initial.Value) : Fs.None<double>(),
                axis.Max.HasValue ? Fs.Some(axis.Max.Value) : Fs.None<double>(),
                axis.Min.HasValue ? Fs.Some(axis.Min.Value) : Fs.None<double>(),
                axis.Sensitivity.HasValue ? Fs.Some(axis.Sensitivity.Value) : Fs.None<double>(),
                axis.StateKey,
                axis.Step.HasValue ? Fs.Some(axis.Step.Value) : Fs.None<double>()));

    private static Microsoft.FSharp.Core.FSharpOption<FsGen.DrawingManipulation> MapDrawingManipulation(DrawingManipulationOptions? manipulation) =>
        manipulation is null
            ? Fs.None<FsGen.DrawingManipulation>()
            : Fs.Some(new FsGen.DrawingManipulation(
                MapDrawingAxis(manipulation.PanX),
                MapDrawingAxis(manipulation.PanY),
                manipulation.Reset,
                MapDrawingAxis(manipulation.X),
                MapDrawingAxis(manipulation.Y),
                MapDrawingAxis(manipulation.Zoom)));

    private static Microsoft.FSharp.Core.FSharpOption<FsGen.RangePair> MapDrawingBounds(DrawingHandleBoundsOptions? bounds) =>
        bounds is null
            ? Fs.None<FsGen.RangePair>()
            // Generated RangePair declares (Max, Min) — ctor is declaration order.
            : Fs.Some(new FsGen.RangePair(bounds.Max, bounds.Min));

    private static Microsoft.FSharp.Core.FSharpOption<FsGen.DrawingScale> MapDrawingScale(DrawingScale? scale) =>
        scale is { } s ? Fs.Some(s.Inner) : Fs.None<FsGen.DrawingScale>();

    private static FsGen.DrawingHandle MapDrawingHandle(DrawingHandleOptions handle) =>
        // Generated DrawingHandle declares (HitRadius, Id, Label, Step, X, XBounds, XScale,
        // XStateKey, Y, YBounds, YScale, YStateKey) — ctor is declaration order.
        new FsGen.DrawingHandle(
            handle.HitRadius.HasValue ? Fs.Some(handle.HitRadius.Value) : Fs.None<double>(),
            handle.Id,
            handle.Label.Inner,
            handle.Step.HasValue ? Fs.Some(handle.Step.Value) : Fs.None<double>(),
            handle.X.HasValue ? Fs.Some(handle.X.Value) : Fs.None<double>(),
            MapDrawingBounds(handle.XBounds),
            MapDrawingScale(handle.XScale),
            handle.XStateKey is null ? Fs.None<string>() : Fs.Some(handle.XStateKey),
            handle.Y.HasValue ? Fs.Some(handle.Y.Value) : Fs.None<double>(),
            MapDrawingBounds(handle.YBounds),
            MapDrawingScale(handle.YScale),
            handle.YStateKey is null ? Fs.None<string>() : Fs.Some(handle.YStateKey));

    /// <summary>A bounded, typed vector-graphics drawing (Phase 524) — the shared
    /// render target charts lower to and the substrate for maps/diagrams. The
    /// closed <c>Shape</c> DU carries no raw SVG. This low-level veneer takes a
    /// viewBox + F# <c>Shape</c> values; the root style defaults to inherited.</summary>
    public static FuaranNode Drawing(DrawingOptions options) =>
        new(FsFactory.drawingSpec<object>(
            options.Id,
            // Generated DrawingSpec ctor is Generated.fs declaration order (Description,
            // Handles, Manipulation, Shapes, Style, Title, ViewBox), not the old hand order (ViewBox-first).
            new FsGen.DrawingSpec(
                options.Description is { } dsc ? Fs.Some(dsc.Inner) : Fs.None<FsGen.TextSource>(),
                Fs.List((options.Handles ?? Enumerable.Empty<DrawingHandleOptions>()).Select(MapDrawingHandle)),
                MapDrawingManipulation(options.Manipulation),
                Fs.List(options.Shapes ?? Enumerable.Empty<FsGen.Shape>()),
                // Generated DrawStyle declaration order: Emphasis, FactId (Phase 3126 —
                // inherited default: none), Fill, FontFamily, FontSize,
                // MarkId (Phase 642 — inherited default: none), Opacity, Rotation (Phase 877 —
                // Label text rotation in degrees; inherited default: upright), Stroke,
                // StrokeDash (Phase 3126 — inherited default: solid), StrokeWidth, TextAnchor, Tip (Phase 883 — the hover readout emitted as an SVG
                // <title> child; inherited default: untipped).
                new FsGen.DrawStyle(
                    Fs.None<FsGen.Emphasis>(),
                    Fs.None<string>(),
                    Fs.None<global::Fuaran.UI.Generated.Binding<string>>(),
                    Fs.None<string>(),
                    Fs.None<double>(),
                    Fs.None<string>(),
                    Fs.None<global::Fuaran.UI.Generated.Binding<double>>(),
                    Fs.None<double>(),
                    Fs.None<global::Fuaran.UI.Generated.Binding<string>>(),
                    Fs.None<Microsoft.FSharp.Collections.FSharpList<double>>(),
                    Fs.None<global::Fuaran.UI.Generated.Binding<double>>(),
                    Fs.None<FsGen.TextAnchor>(),
                    Fs.None<FsGen.TextSource>()),
                options.Title is { } t ? Fs.Some(t.Inner) : Fs.None<FsGen.TextSource>(),
                // Generated ViewBox declares (Height, MinX, MinY, Width) — ctor is declaration order.
                new FsGen.ViewBox(options.Height, options.MinX, options.MinY, options.Width))));
}

/// <summary>Options for <see cref="Fuaran.Badge"/>.</summary>
public sealed record BadgeOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The badge label.</summary>
    public required Text Label { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Sparkline"/>.</summary>
public sealed record SparklineOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The bound data series.</summary>
    public Binding<IEnumerable<double>>? Source { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Callout"/>.</summary>
public sealed record CalloutOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The callout body.</summary>
    public required Text Body { get; init; }

    /// <summary>An optional heading.</summary>
    public Text? Heading { get; init; }

    /// <summary>An optional leading icon name.</summary>
    public string? Icon { get; init; }

    /// <summary>Whether a dismiss affordance is shown.</summary>
    public bool Dismissable { get; init; }

    /// <summary>Optional action dispatched through the runtime gate when the dismiss button is activated.</summary>
    public FuaranAction? OnDismiss { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Progress"/>.</summary>
public sealed record ProgressOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The completion fraction 0..1 (bound; default 0).</summary>
    public Binding<double>? Fraction { get; init; }

    /// <summary>An optional label.</summary>
    public Text? Label { get; init; }

    /// <summary>An optional caveat (for indeterminate progress).</summary>
    public Text? Caveat { get; init; }

    /// <summary>Whether progress is indeterminate.</summary>
    public bool Indeterminate { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Icon(IconOptions)"/>.</summary>
public sealed record IconOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The glyph name from the icon vocabulary (the <c>data-icon</c> hook).</summary>
    public required string Icon { get; init; }

    /// <summary>Display size (default <see cref="IconSize.Medium"/>).</summary>
    public IconSize Size { get; init; } = IconSize.Medium;

    /// <summary>Accessible label — omit for a decorative icon.</summary>
    public string? Label { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Skeleton"/>.</summary>
public sealed record SkeletonOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The number of skeleton rows (default 3).</summary>
    public int Rows { get; init; } = 3;
}

/// <summary>Options for <see cref="Fuaran.LabelValueRow"/>.</summary>
public sealed record LabelValueRowOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The row label.</summary>
    public required Text Label { get; init; }

    /// <summary>The row value (bound).</summary>
    public required Binding<double> Value { get; init; }

    /// <summary>Value display format.</summary>
    public CellFormat Format { get; init; } = CellFormat.None;

    /// <summary>Optional help text under the label.</summary>
    public Text? Help { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Fact"/>.</summary>
public sealed record FactOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The fact label ("Patient").</summary>
    public required Text Label { get; init; }

    /// <summary>The fact's TEXT value ("Alice Smith") — literal, bound, or i18n.</summary>
    public required Text Value { get; init; }

    /// <summary>The reference naming the Fact this figure cites; renderers stamp it as
    /// <c>data-fact</c>. Opaque to the language.</summary>
    public string? Reference { get; init; }

    /// <summary>Optional leading icon name.</summary>
    public string? Icon { get; init; }

    /// <summary>Optional help text under the label.</summary>
    public Text? Help { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Link"/>.</summary>
public sealed record LinkOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The destination href (bound or literal).</summary>
    public required Binding<string> Href { get; init; }

    /// <summary>The link label.</summary>
    public required Text Label { get; init; }

    /// <summary>Optional <c>rel</c> attribute.</summary>
    public string? Rel { get; init; }

    /// <summary>Optional <c>target</c> attribute.</summary>
    public string? Target { get; init; }

    /// <summary>Whether to emit a <c>download</c> attribute.</summary>
    public bool Download { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Image"/>.</summary>
public sealed record ImageOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The image source (bound or literal).</summary>
    public required Binding<string> Src { get; init; }

    /// <summary>The alt text (the accessibility floor — mandatory).</summary>
    public required Text Alt { get; init; }

    /// <summary>The presentation variant (default plain).</summary>
    public ImageVariant Variant { get; init; } = ImageVariant.Default;

    /// <summary>How the pixels fill the box (default <c>Natural</c> — no <c>object-fit</c> rule).</summary>
    public ImageFit Fit { get; init; } = ImageFit.Natural;

    /// <summary>The box reserved before the image loads (default <c>Natural</c> — no reservation).</summary>
    public ImageAspect AspectRatio { get; init; } = ImageAspect.Natural;

    /// <summary>Fetch timing (default <c>Eager</c> — the browser default, no attribute emitted).</summary>
    public ImageLoading Loading { get; init; } = ImageLoading.Eager;

    /// <summary>An optional caption. Present, the image renders inside a
    /// <c>&lt;figure&gt;</c> with the text in a <c>&lt;figcaption&gt;</c>; absent, the
    /// emission is the bare <c>&lt;img&gt;</c>.</summary>
    public Text? Caption { get; init; }

    /// <summary>Alternate renditions of the same picture at declared pixel widths.
    /// Empty (the default) emits no <c>srcset</c> at all. The renderers order the
    /// emitted candidates ascending by width, so the authored order here is free.</summary>
    public IEnumerable<SrcSetEntry>? SrcSet { get; init; }

    /// <summary>Whether the full-size asset is reachable from the rendered image
    /// (default <c>false</c>). Set, the renderers wrap the <c>&lt;img&gt;</c> in a real
    /// <c>&lt;a href&gt;</c> to the source and mark it <c>data-fuaran-expandable</c>; the
    /// link works with no script at all, and an enhancement tier upgrades it in place
    /// into an in-page overlay. Nothing crosses the dispatch gate — the expansion is
    /// presentation, so it declares no action.</summary>
    public bool Expandable { get; init; }
}

/// <summary>One candidate rendition in <see cref="ImageOptions.SrcSet"/>.</summary>
/// <param name="Src">The candidate's source (bound or literal). It passes the same
/// URL-scheme and egress floor the primary source does; a candidate that fails it is
/// dropped from the emitted list rather than served.</param>
/// <param name="Width">The candidate's intrinsic pixel width — the <c>w</c>
/// descriptor. Must be positive; the wire refuses zero and negative widths.</param>
public sealed record SrcSetEntry(Binding<string> Src, int Width);

/// <summary>Options for <see cref="Fuaran.Video"/>.</summary>
public sealed record VideoOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The media source (bound or literal). It passes the render-time
    /// URL-scheme and egress floor.</summary>
    public required Binding<string> Src { get; init; }

    /// <summary>The accessible name, emitted as <c>aria-label</c>. Mandatory, and
    /// unlike an image's alt text there is no decorative case: a transport is always
    /// an interactive control, so an unnamed one is announced as "video" and nothing
    /// more.</summary>
    public required Text Label { get; init; }

    /// <summary>Whether the browser's own transport is shown (default <c>true</c> —
    /// the accessible value; switching it off is the deviation).</summary>
    public bool Controls { get; init; } = true;

    /// <summary>Whether playback repeats (default <c>false</c>).</summary>
    public bool Loop { get; init; }

    /// <summary>Whether playback starts by itself (default <c>false</c>). Set, the
    /// renderers emit <c>autoplay</c> together with <c>muted</c>, always — there is no
    /// separate muted option because the pairing is not a default to override.</summary>
    public bool Autoplay { get; init; }

    /// <summary>An optional poster frame. It passes the same URL floor the source
    /// does, and a refused one is dropped rather than emitted — a video with no poster
    /// shows its first frame, which is a working rendering.</summary>
    public Binding<string>? Poster { get; init; }

    /// <summary>Timed-text tracks — captions, subtitles, descriptions, chapters.
    /// Empty (the default) emits no <c>&lt;track&gt;</c> children at all. The renderers
    /// emit them in the order authored HERE, unlike an image's srcSet: a reader picks
    /// a track from a menu the user agent builds in document order.</summary>
    public IEnumerable<TrackEntry>? Tracks { get; init; }

    /// <summary>An optional transcript. Present, the renderers emit a disclosure
    /// BESIDE the player carrying the media's own label as its accessible name;
    /// absent, the emission is the bare element. It cannot be a child of the media
    /// element, where a browser would treat it as fallback content and never show
    /// it.</summary>
    public Text? Transcript { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Audio"/>. Note what is ABSENT: there is no
/// autoplay and no poster, because <c>MediaKind.Audio</c> carries neither slot.</summary>
public sealed record AudioOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The media source (bound or literal).</summary>
    public required Binding<string> Src { get; init; }

    /// <summary>The accessible name, emitted as <c>aria-label</c>. Mandatory.</summary>
    public required Text Label { get; init; }

    /// <summary>Whether the browser's own transport is shown (default <c>true</c>).</summary>
    public bool Controls { get; init; } = true;

    /// <summary>Whether playback repeats (default <c>false</c>).</summary>
    public bool Loop { get; init; }

    /// <summary>Timed-text tracks. An audio surface carries them for the same reason a
    /// video one does — a chapters or descriptions track is not a picture — and the
    /// slot lives on the spec rather than the video case for exactly that reason.</summary>
    public IEnumerable<TrackEntry>? Tracks { get; init; }

    /// <summary>An optional transcript. This is the audio accessibility FLOOR: a
    /// recording with no visual channel has nowhere else to put its words, so where a
    /// video can be served by captions an audio surface usually cannot.</summary>
    public Text? Transcript { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Embed"/>.</summary>
public sealed record EmbedOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The external document to embed (bound or literal), mutually exclusive with
    /// <see cref="SrcDoc"/>. Passes the <c>embed</c> egress class, which admits <c>https</c>
    /// and nothing else. A refused source omits the attribute entirely.</summary>
    public Binding<string>? Src { get; init; }

    /// <summary>An inline HTML document rendered via <c>srcdoc</c> with a strictly locked
    /// <c>sandbox=""</c> posture (Phase 3179, D80). Mutually exclusive with <see cref="Src"/>
    /// and incompatible with non-empty <see cref="Permissions"/>.</summary>
    public string? SrcDoc { get; init; }

    /// <summary>The frame's accessible name, emitted as <c>title</c>. Mandatory, and for
    /// the same reason a media label is: a frame is a focus container a reader tabs into,
    /// so there is no decorative case, and an unnamed one is announced as "frame" and
    /// nothing more. FUARAN114 refuses the empty literal.</summary>
    public required Text Title { get; init; }

    /// <summary>The box the frame reserves. <c>Natural</c> (the default) reserves none
    /// and leaves the sizing to the host stylesheet. The vocabulary is the image one
    /// because a ratio is a ratio; the emitted CLASSES are the embed's own.</summary>
    public ImageAspect AspectRatio { get; init; } = ImageAspect.Natural;

    /// <summary>The relaxations granted to the framed document. Empty (the default) is
    /// TOTAL DENIAL — the frame is emitted with an empty sandbox declaration, which is
    /// the maximally-restrictive value. Every relaxation is something declared by name;
    /// nothing is granted by omission, and nothing by a zero value:
    /// <see cref="EmbedPermission.None"/> contributes no relaxation.</summary>
    public IEnumerable<EmbedPermission>? Permissions { get; init; }
}

/// <summary>One timed-text track of a media surface.</summary>
/// <param name="Kind">What the track carries. Captions transcribe dialogue AND the
/// non-speech sound a reader who cannot hear it would lose; subtitles translate
/// dialogue for a reader who can hear but not follow the language.</param>
/// <param name="Src">The track file (bound or literal). It passes the same URL-scheme
/// and egress floor the primary source does; a track that fails it is dropped rather
/// than emitted at the refusal URL.</param>
/// <param name="SrcLang">The track's language tag. Required for every kind, where HTML
/// asks for it only on subtitles: it is what orders the user agent's track menu,
/// drives pronunciation, and tells two same-labelled tracks apart.</param>
/// <param name="Label">The entry a user agent puts in its track menu. Never empty —
/// FUARAN113 refuses an empty literal, because a track nobody can pick out of the menu
/// is a track nobody can select.</param>
/// <param name="Default">Whether this track is elected as the one shown without asking.
/// At most one track per kind may be: the renderers honour the FIRST election of a kind
/// and emit later ones without the attribute.</param>
public sealed record TrackEntry(
    TrackKind Kind,
    Binding<string> Src,
    string SrcLang,
    Text Label,
    bool Default = false);

/// <summary>Options for <see cref="Fuaran.List"/>.</summary>
public sealed record ListOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The list items.</summary>
    public IEnumerable<Text>? Items { get; init; }

    /// <summary>Whether the list is ordered (<c>&lt;ol&gt;</c>).</summary>
    public bool Ordered { get; init; }
}

/// <summary>One row of a <see cref="Fuaran.Tree"/>. Recursive: a row holds rows.</summary>
public sealed record TreeItemOptions
{
    /// <summary>The row's identity, and it is not decoration: it is what the tree's
    /// two State keys NAME — the expanded set is a set of these, and the selection
    /// is one of these. FUARAN126 refuses a tree that repeats one.</summary>
    public required string Id { get; init; }

    /// <summary>The row's text. FUARAN127 refuses an empty literal, on the media
    /// label's argument: a row's label is the only thing a reader walking the
    /// hierarchy has, so an unnamed one is announced as its level and its position
    /// and nothing else.</summary>
    public required Text Label { get; init; }

    /// <summary>The rows beneath this one. Empty (the default) makes this a leaf, and
    /// a leaf carries no <c>children</c> key on the wire at all.</summary>
    public IEnumerable<TreeItemOptions>? Children { get; init; }

    /// <summary>An optional icon name. Presentational — a host with no icon set
    /// renders the row without one and loses nothing a reader needs.</summary>
    public string? Icon { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Tree"/>.</summary>
public sealed record TreeOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The root rows.</summary>
    public required IEnumerable<TreeItemOptions> Items { get; init; }

    /// <summary>The State key holding the open rows, as an array of row ids. Naming it
    /// is what makes the tree open and close: the key IS the affordance, and there is
    /// no separate flag that could be set without one. Left unnamed, the tree renders
    /// FULLY EXPANDED and static — a legitimate shape, on the same reading that lets a
    /// grid declare an initial order without offering interactive sorting.</summary>
    public string? ExpandedStateKey { get; init; }

    /// <summary>The State key holding the selected row id. Naming it is what makes the
    /// tree selectable, and what makes <c>aria-selected</c> appear at all.</summary>
    public string? SelectionStateKey { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Divider"/>.</summary>
public sealed record DividerOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The rule orientation (default horizontal).</summary>
    public Orientation Orientation { get; init; } = Orientation.Horizontal;

    /// <summary>An optional centred caption.</summary>
    public Text? Label { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Toast"/>.</summary>
public sealed record ToastOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The toast message.</summary>
    public required Text Message { get; init; }

    /// <summary>The controlled visibility (bound; default hidden).</summary>
    public Binding<bool>? Open { get; init; }

    /// <summary>Whether a dismiss affordance is shown (default true).</summary>
    public bool Dismissable { get; init; } = true;
}

/// <summary>Options for <see cref="Fuaran.CodeBlock"/>.</summary>
public sealed record CodeBlockOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The raw source code.</summary>
    public required string Code { get; init; }

    /// <summary>The language hint (default "text").</summary>
    public string Language { get; init; } = "text";

    /// <summary>Whether to show a line-number gutter.</summary>
    public bool LineNumbers { get; init; }

    /// <summary>1-based line numbers to highlight.</summary>
    public IEnumerable<int>? HighlightLines { get; init; }

    /// <summary>Whether to show a copy affordance (default true).</summary>
    public bool Copyable { get; init; } = true;
}

/// <summary>Options for <see cref="Fuaran.Math"/>.</summary>
public sealed record MathOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The LaTeX source.</summary>
    public required string Source { get; init; }

    /// <summary>Inline or block display (default block).</summary>
    public MathDisplay Display { get; init; } = MathDisplay.Block;
}

/// <summary>Options for <see cref="Fuaran.Drawing"/> (Phase 524).</summary>
public sealed record DrawingOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>ViewBox min-x (user-space coordinate origin).</summary>
    public double MinX { get; init; }

    /// <summary>ViewBox min-y (user-space coordinate origin).</summary>
    public double MinY { get; init; }

    /// <summary>ViewBox width (user-space; default 100).</summary>
    public double Width { get; init; } = 100.0;

    /// <summary>ViewBox height (user-space; default 100).</summary>
    public double Height { get; init; } = 100.0;

    /// <summary>The ordered draw list (F# <c>Shape</c> DU values); empty when null.</summary>
    public IEnumerable<FsGen.Shape>? Shapes { get; init; }

    /// <summary>Optional accessible name (rendered as <c>&lt;title&gt;</c> in Phase 525).</summary>
    public Text? Title { get; init; }

    /// <summary>Optional long description (rendered as <c>&lt;desc&gt;</c> in Phase 525).</summary>
    public Text? Description { get; init; }

    /// <summary>Optional declarative 2D surface manipulation binding drag/pan/zoom/reset channels to state keys (Phase 3076).</summary>
    public DrawingManipulationOptions? Manipulation { get; init; }

    /// <summary>Optional bounded list (max 64) of named draggable 2D control points inside the viewBox (Phase 3077).</summary>
    public IEnumerable<DrawingHandleOptions>? Handles { get; init; }
}

/// <summary>Inclusive <c>[Min, Max]</c> bounds for a <see cref="DrawingHandleOptions"/> axis (Phase 3077).</summary>
public sealed record DrawingHandleBoundsOptions
{
    /// <summary>Inclusive finite lower bound in viewBox units.</summary>
    public required double Min { get; init; }

    /// <summary>Inclusive finite upper bound in viewBox units.</summary>
    public required double Max { get; init; }
}

/// <summary>One named draggable 2D control point on <see cref="DrawingOptions"/> (Phase 3077).</summary>
public sealed record DrawingHandleOptions
{
    /// <summary>Required non-empty identifier unique within the owning drawing's handles list.</summary>
    public required string Id { get; init; }

    /// <summary>Required accessible name emitted as <c>aria-label</c> (empty literal refused).</summary>
    public required Text Label { get; init; }

    /// <summary>Optional reactive state key outside <c>host.</c> for the X coordinate (at least one of XStateKey/YStateKey required).</summary>
    public string? XStateKey { get; init; }

    /// <summary>Optional reactive state key outside <c>host.</c> for the Y coordinate (at least one of XStateKey/YStateKey required).</summary>
    public string? YStateKey { get; init; }

    /// <summary>Optional finite baseline X coordinate in viewBox units.</summary>
    public double? X { get; init; }

    /// <summary>Optional finite baseline Y coordinate in viewBox units.</summary>
    public double? Y { get; init; }

    /// <summary>Optional inclusive X clamp bounds in viewBox units.</summary>
    public DrawingHandleBoundsOptions? XBounds { get; init; }

    /// <summary>Optional inclusive Y clamp bounds in viewBox units.</summary>
    public DrawingHandleBoundsOptions? YBounds { get; init; }

    /// <summary>What a place along X means, for a handle that holds a value instead of a place
    /// (Phase 3129). <see cref="X"/>, <see cref="XBounds"/> and <see cref="Step"/> are then in
    /// that value's units.</summary>
    public DrawingScale? XScale { get; init; }

    /// <summary>What a place along Y means, as <see cref="XScale"/> does for X.</summary>
    public DrawingScale? YScale { get; init; }

    /// <summary>Optional finite strictly-positive keyboard nudge step in viewBox units.</summary>
    public double? Step { get; init; }

    /// <summary>Optional finite strictly-positive pointer hit-target radius in viewBox units.</summary>
    public double? HitRadius { get; init; }
}

/// <summary>One numeric surface manipulation channel on <see cref="DrawingManipulationOptions"/> (Phase 3076).</summary>
public sealed record DrawingAxisBindingOptions
{
    /// <summary>Required non-empty reactive state key outside the host-reserved <c>host.</c> prefix.</summary>
    public required string StateKey { get; init; }

    /// <summary>Optional finite baseline value used when state is unset and on reset.</summary>
    public double? Initial { get; init; }

    /// <summary>Optional finite inclusive lower clamp bound (strictly positive for zoom).</summary>
    public double? Min { get; init; }

    /// <summary>Optional finite inclusive upper clamp bound.</summary>
    public double? Max { get; init; }

    /// <summary>Optional finite non-zero conversion factor (negative values invert axis direction).</summary>
    public double? Sensitivity { get; init; }

    /// <summary>Optional finite strictly-positive keyboard step increment.</summary>
    public double? Step { get; init; }
}

/// <summary>Declarative 2D surface manipulation options for <see cref="DrawingOptions"/> (Phase 3076).</summary>
public sealed record DrawingManipulationOptions
{
    /// <summary>Optional primary horizontal 2D drag channel.</summary>
    public DrawingAxisBindingOptions? X { get; init; }

    /// <summary>Optional primary vertical 2D drag channel.</summary>
    public DrawingAxisBindingOptions? Y { get; init; }

    /// <summary>Optional secondary horizontal 2D pan channel.</summary>
    public DrawingAxisBindingOptions? PanX { get; init; }

    /// <summary>Optional secondary vertical 2D pan channel.</summary>
    public DrawingAxisBindingOptions? PanY { get; init; }

    /// <summary>Optional bounded strictly-positive scalar zoom channel.</summary>
    public DrawingAxisBindingOptions? Zoom { get; init; }

    /// <summary>When true, enables double-click and <c>0</c>/<c>Home</c> reset of declared channels.</summary>
    public bool Reset { get; init; }
}
