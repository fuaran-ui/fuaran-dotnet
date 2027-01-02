using System;
using System.Collections.Generic;
using System.Linq;
using FsFactory = global::Fuaran.UI.Fuaran;
using FsColumn = global::Fuaran.UI.Column;
using FsTypes = Fuaran.UI.Types;
using FsGen = Fuaran.UI.Generated;
using FsAction = Fuaran.UI.Generated.Action<object>;
// fuaran#665 — the typed row: the wire-expressible name→value map the rows
// slot carries (`Fuaran.Core.Row` = FSharpMap<string, obj> on the F# side).
using FsRow = Microsoft.FSharp.Collections.FSharpMap<string, object>;

namespace Fuaran.UI.CSharp;

// Phase 305 — the Visualisation kinds. DataGrid is generic over the row type;
// fuaran#665: its REQUIRED `ToRow` projects each row to the wire-expressible
// name→value map, and column accessors read that projected row by name (the
// same shape the F# facade takes — `'row` survives only at the source seam).
//
// SPEC-CONSTRUCTION-TRIPWIRE — the `new FsGen.<X>(…)` calls below are positional on
// purpose. An additive spec slot lands here as CS7036, at the one site that decides
// whether the veneer exposes it or passes the F# default; that is the mechanism, not
// churn. See src/Fuaran.UI.Tests/SpecConstructionTests.fs ("The C# authoring veneer").
public static partial class Fuaran
{
    /// <summary>A chart. <c>Source</c> binds a typed row sequence (name→value maps);
    /// <c>XField</c>/<c>YFields</c> name the plotted keys.</summary>
    public static FuaranNode Chart(ChartOptions options) =>
        new(FsFactory.chart<object>(
            options.Id,
            // Generated ChartSpec ctor is Generated.fs declaration order (Kind,
            // Source, Stacked, XField, YFields, Title, ValueFormat, XTitle,
            // YTitle, Subtitle, LegendPosition, DataLabels, XScale,
            // Annotations, Scale, OnPointClick), not the old Source-first hand order.
            new FsGen.ChartSpec<object>(
                options.Kind.ToFs(),
                (options.Source ?? Binding.Static(Enumerable.Empty<FsRow>())).Inner,
                options.Stacked,
                options.XField,
                Fs.List(options.YFields ?? Enumerable.Empty<string>()),
                options.Title is { } t ? Fs.Some(t.Inner) : Fs.None<FsGen.TextSource>(),
                options.ValueFormat is { } vf ? Fs.Some(vf.Inner) : Fs.None<FsGen.Format>(),
                options.XTitle is { } xt ? Fs.Some(xt.Inner) : Fs.None<FsGen.TextSource>(),
                options.YTitle is { } yt ? Fs.Some(yt.Inner) : Fs.None<FsGen.TextSource>(),
                options.Subtitle is { } st ? Fs.Some(st.Inner) : Fs.None<FsGen.TextSource>(),
                options.LegendPosition is { } lp
                    ? Fs.Some(lp.ToFs())
                    : Fs.None<FsGen.ChartLegendPosition>(),
                options.DataLabels is { } dl
                    ? Fs.Some(dl.ToFs())
                    : Fs.None<FsGen.ChartDataLabels>(),
                options.XScale is { } xs
                    ? Fs.Some(xs.ToFs())
                    : Fs.None<FsGen.ChartXScale>(),
                // Phase 1490 — ABSENT and EMPTY are different documents, and the
                // veneer keeps them apart: a null `Annotations` omits the slot
                // (the pre-1490 wire, byte for byte), an empty enumerable emits
                // `"annotations":[]`, which is what an author who declared a list
                // and then removed its last member wrote.
                options.Annotations is { } anns
                    ? Fs.Some(Fs.List(anns.Select(a => a.Inner)))
                    : Fs.None<Microsoft.FSharp.Collections.FSharpList<FsGen.ChartAnnotation>>(),
                // Phase 2655 — a heatmap's or a map's declared colour scale.
                options.Scale is { } scale ? Fs.Some(scale.Inner) : Fs.None<FsGen.ChartScale>(),
                // Phase 2809 — the withheld flag column.
                options.WithheldField is { } wf ? Fs.Some(wf) : Fs.None<string>(),
                // Phase 2654 — the mark channels: interval, size, sort, path.
                options.Interval is { } iv ? Fs.Some(iv.Inner) : Fs.None<FsGen.ChartInterval>(),
                options.SizeField is { } sz ? Fs.Some(sz) : Fs.None<string>(),
                options.SortBy is { } sb ? Fs.Some(sb.Inner) : Fs.None<FsGen.ChartSort>(),
                options.PathField is { } pf ? Fs.Some(pf) : Fs.None<string>(),
                // Phase 2843 — the layout members: a Bar's orientation, the facet column.
                options.Orientation.ToFs(),
                options.FacetField is { } ff ? Fs.Some(ff) : Fs.None<string>(),
                // Phase 2768 — the reader may take the plotted values as a CSV.
                options.Exportable,
                // Phase 3126 — the series stated one by one, and what reads them. A
                // null `Series` omits the slot; an empty one is a document the
                // validator refuses, so the two stay apart here.
                options.Series is { } series
                    ? Fs.Some(Fs.List(series.Select(s => s.Inner)))
                    : Fs.None<Microsoft.FSharp.Collections.FSharpList<FsGen.ChartSeriesSpec>>(),
                options.Normalized,
                options.Y2Title is { } y2t ? Fs.Some(y2t.Inner) : Fs.None<FsGen.TextSource>(),
                options.Y2Format is { } y2f ? Fs.Some(y2f.Inner) : Fs.None<FsGen.Format>(),
                options.FactField is { } fact ? Fs.Some(fact) : Fs.None<string>(),
                // Phase 3127 — the value scales, the line's shape, a donut's hole and
                // a histogram's second column.
                options.YScale is { } ys ? Fs.Some(ys.Inner) : Fs.None<FsGen.ChartYScale>(),
                options.Y2Scale is { } y2s ? Fs.Some(y2s.Inner) : Fs.None<FsGen.ChartYScale>(),
                options.Curve is { } curve ? Fs.Some(curve.ToFs()) : Fs.None<FsGen.CurveMethod>(),
                options.Markers,
                options.InnerRadius is { } ir ? Fs.Some(ir) : Fs.None<double>(),
                options.CentreLabel is { } cl ? Fs.Some(cl.Inner) : Fs.None<FsGen.TextSource>(),
                options.BinEndField is { } be ? Fs.Some(be) : Fs.None<string>(),
                // Phase 3128 — where a reader's window and selection are held.
                options.ViewportStateKey is { } vk ? Fs.Some(vk) : Fs.None<string>(),
                options.BrushStateKey is { } bk ? Fs.Some(bk) : Fs.None<string>(),
                options.ShowNavigator,
                // Phase 3129 — the values a reader drags.
                Fs.List((options.Handles ?? Enumerable.Empty<ChartHandle>()).Select(h => h.Inner)),
                // Phase 3130 — a box plot's outliers and a treemap's groups.
                options.OutlierField is { } of ? Fs.Some(of) : Fs.None<string>(),
                options.GroupField is { } gf ? Fs.Some(gf) : Fs.None<string>(),
                // Phase 3131 — the outlines a map colours.
                Fs.List((options.Regions ?? Enumerable.Empty<ChartRegion>()).Select(r => r.Inner)),
                // Phase 2656 — statistical and comparison chart members (D106).
                options.Series2 is { } s2 ? Fs.Some(s2) : Fs.None<string>(),
                options.Stages is { } stg
                    ? Fs.Some(Fs.List(stg))
                    : Fs.None<Microsoft.FSharp.Collections.FSharpList<string>>(),
                options.FunnelBase is { } fb ? Fs.Some(fb.ToFs()) : Fs.None<FsGen.FunnelBase>(),
                options.Steps is { } stp
                    ? Fs.Some(Fs.List(stp.Select(s => s.Inner)))
                    : Fs.None<Microsoft.FSharp.Collections.FSharpList<FsGen.WaterfallStep>>(),
                options.MoverThreshold is { } mt ? Fs.Some(mt) : Fs.None<double>(),
                options.RowField is { } rf ? Fs.Some(rf) : Fs.None<string>(),
                options.ColumnField is { } cf ? Fs.Some(cf) : Fs.None<string>(),
                options.Inertia is { } ine
                    ? Fs.Some(Fs.List(ine))
                    : Fs.None<Microsoft.FSharp.Collections.FSharpList<double>>(),
                Fs.None<Microsoft.FSharp.Core.FSharpFunc<FsRow, FsAction>>())));

    /// <summary>A static (non-data-bound) HTML table.</summary>
    public static FuaranNode Table(TableOptions options) =>
        new(FsFactory.table<object>(
            options.Id,
            new FsTypes.TableSpec<object>(
                Fs.List((options.Headers ?? Enumerable.Empty<Text>()).Select(t => t.Inner)),
                Fs.List((options.Rows ?? Enumerable.Empty<IEnumerable<Text>>())
                    .Select(r => Fs.List(r.Select(t => t.Inner)))),
                Fs.None<Microsoft.FSharp.Core.FSharpFunc<int, FsAction>>(),
                // Phase 801's declarative sort-intent slots, surfaced here by Phase 873.
                // No §11 step-6 gate pins them — Coverage.cs reflects NodeKind cases and
                // the VB analyzer pins Vocabulary.Kinds, so a payload-FIELD addition binds
                // neither veneer and nothing was red while they were absent. That is what
                // made surfacing them a deliberate act rather than an automatic one.
                options.Sortable is { } tSortable ? Fs.Some(tSortable) : Fs.None<bool>(),
                options.DefaultSort is { } tSort ? Fs.Some(tSort.Inner) : Fs.None<FsGen.DefaultSort>(),
                Fs.List((options.Citations ?? Enumerable.Empty<TableCitation>())
                    .Select(c => new FsGen.TableCitation(
                        c.Column,
                        c.Label is { } l ? Fs.Some(l.Inner) : Fs.None<FsGen.TextSource>(),
                        c.Reference,
                        c.Row))),
                options.RowAction is { } rowActions
                    ? Fs.Some(Fs.List(rowActions.Select(ra => new FsGen.RowAction<object>(ra.Action.Inner, ra.Label.Inner))))
                    : Fs.None<Microsoft.FSharp.Collections.FSharpList<FsGen.RowAction<object>>>())));

    /// <summary>A marker map.</summary>
    public static FuaranNode Map(MapOptions options) =>
        new(FsFactory.map<object>(
            options.Id,
            // Generated MapSpec ctor is Generated.fs declaration order (CentreLatitude,
            // CentreLongitude, Source, Zoom, OnMarkerClick), not the old Source-first
            // hand order; Source now binds an F# `MapMarker list`.
            new FsGen.MapSpec<object>(
                options.CentreLatitude,
                options.CentreLongitude,
                global::Fuaran.UI.Generated.Binding<Microsoft.FSharp.Collections.FSharpList<FsGen.MapMarker>>.NewStatic(
                    Fs.Some(
                        Fs.List(
                            (options.Markers ?? Enumerable.Empty<(double, double, string)>())
                                // Generated MapMarker declares (Label, Latitude, Longitude); Label is a
                                // TextSource (Phase 2811) and this facade writes the literal form.
                                .Select(m => new FsGen.MapMarker(FsGen.TextSource.NewLiteral(m.Item3), m.Item1, m.Item2))))),
                options.Zoom,
                Fs.None<Microsoft.FSharp.Core.FSharpFunc<FsGen.MapMarker, FsAction>>())));

    /// <summary>A data-bound grid over rows of type <typeparamref name="TRow"/>.
    /// The REQUIRED <c>ToRow</c> (fuaran#665) projects each row to the
    /// wire-expressible name→value map, so a static/state rows payload survives
    /// canonical encoding instead of collapsing to <c>"&lt;opaque&gt;"</c>.</summary>
    public static FuaranNode DataGrid<TRow>(DataGridOptions<TRow> options) =>
        new(FsFactory.grid<TRow, object>(
            options.Id,
            Fs.Func<TRow, FsRow>(r => Fs.Map(options.ToRow(r))),
            // GridSpecOf's ctor is declaration order (Source, RowKey, Columns,
            // OnRowClick, Editable, SortStateKey, DefaultSort, PageSize,
            // PageStateKey, EditStateKey) — the five behaviour slots were added to
            // the typed facade by Phase 873, so the veneer no longer has to reach
            // past it to author them.
            new FsTypes.GridSpecOf<TRow, object>(
                (options.Source ?? Binding.Static(Enumerable.Empty<TRow>())).Inner,
                Fs.Func<FsRow, string>(row => (options.RowKey ?? (_ => ""))(row)),
                Fs.List((options.Columns ?? Enumerable.Empty<Column>()).Select(c => c.Inner)),
                Fs.None<Microsoft.FSharp.Core.FSharpFunc<FsRow, FsAction>>(),
                options.Editable,
                Fs.OptStr(options.SortStateKey),
                options.DefaultSort is { } ds ? Fs.Some(ds.Inner) : Fs.None<FsGen.DefaultSort>(),
                options.PageSize is { } ps ? Fs.Some(ps) : Fs.None<int>(),
                Fs.OptStr(options.PageStateKey),
                Fs.OptStr(options.EditStateKey),
                // Phase 1473 — the two print-break declarations, APPENDED to the
                // typed facade so no earlier ctor position moved.
                options.KeepRowsTogether,
                options.RepeatHeader,
                // Phase 1123 — the cross-container transfer pair, appended for
                // the same reason. `null` is the F# `None`: no key is emitted and
                // the grid exchanges rows with nothing, which is what every grid
                // written before this release says.
                Fs.OptStr(options.TransferOutKey),
                Fs.OptStr(options.TransferInKey),
                // Phase 1125 — the export affordance.
                options.Exportable,
                // Phase 934's row reorder and Phase 425's declarative row-key
                // field, appended to the typed facade by Phase 1646 — LAST for
                // the reason every slot above was appended: this ctor is
                // positional, so a slot inserted anywhere but the end silently
                // moves an existing argument.
                options.Reorderable,
                Fs.OptStr(options.RowKeyField),
                // Phase 1892 — the row window and its declared total, appended
                // for the same reason. `null` is the F# `None` for both: no
                // window key and no total, the pre-1892 grid byte for byte.
                Fs.OptStr(options.WindowStateKey),
                options.RowTotal is { } rt ? Fs.Some(rt.Inner) : Fs.None<FsGen.Binding<int>>(),
                // Phase 2750 — the edit record key, appended last for the same
                // reason. `null` is the F# `None`: no record is written, the
                // pre-2750 grid byte for byte.
                Fs.OptStr(options.EditOpKey),
                // Phase 3340 (D117) — hierarchical treegrid parent-key column
                // and expanded-rows state key, appended last per positional
                // GridSpecOf construction.
                Fs.OptStr(options.ParentKeyField),
                Fs.OptStr(options.ExpandedStateKey))));
}

/// <summary>A data-grid column. Accessors read the PROJECTED row (fuaran#665 —
/// the name→value map <c>ToRow</c> produced), so a column is row-type-free
/// exactly as on the F# author surface.</summary>
public sealed class Column
{
    internal FsTypes.Column<object> Inner { get; }

    private Column(FsTypes.Column<object> inner) => Inner = inner;

    /// <summary>A text column reading <paramref name="value"/> from each projected row.</summary>
    public static Column Text(string label, Func<IReadOnlyDictionary<string, object>, string> value) =>
        new(FsColumn.text<object>(label, Fs.Func<FsRow, string>(row => value(row))));

    /// <summary>A numeric column reading <paramref name="value"/> from each projected row.</summary>
    public static Column Numeric(string label, Func<IReadOnlyDictionary<string, object>, double> value) =>
        new(FsColumn.numeric<object>(label, Fs.Func<FsRow, double>(row => value(row))));

    /// <summary>A boolean column reading <paramref name="value"/> from each projected row.</summary>
    public static Column Bool(string label, Func<IReadOnlyDictionary<string, object>, bool> value) =>
        new(FsColumn.@bool<object>(label, Fs.Func<FsRow, bool>(row => value(row))));

    /// <summary>A date column reading <paramref name="value"/> from each projected row.</summary>
    public static Column Date(string label, Func<IReadOnlyDictionary<string, object>, DateTimeOffset> value) =>
        new(FsColumn.date<object>(label, Fs.Func<FsRow, DateTimeOffset>(row => value(row))));

    /// <summary>
    /// A single row-varying action button column (Phase 3363, D107). Action columns carry no data
    /// <c>field</c> (<c>FUARAN163</c>).
    /// </summary>
    public static Column RowButton(string label, RowButton button) =>
        new(FsColumn.rowButton<object>(label, button.ToFs()));

    /// <summary>
    /// A row-varying action button-group column (Phase 3363, D107). Action columns carry no data
    /// <c>field</c> (<c>FUARAN163</c>).
    /// </summary>
    public static Column RowButtons(string label, IEnumerable<RowButton> buttons) =>
        new(FsColumn.rowButtons<object>(label, Fs.List(buttons.Select(b => b.ToFs()))));

    /// <summary>
    /// Render this column's value as a tone-bearing pill whose tone comes from a declared
    /// value&#8594;tone map (Phase 750). <paramref name="field"/> is the ROW PROPERTY name that
    /// supplies both the pill's text and the map key; <paramref name="defaultTone"/> tones a value
    /// the map does not mention.
    /// </summary>
    /// <remarks>
    /// This is the only interactive-looking cell kind the fluent facade can offer, and that is not
    /// an accident of scope: every other one (<c>Editable</c>, <c>Checkbox</c>, <c>Button</c>,
    /// <c>Link</c>, <c>Pill</c>, <c>Progress</c>) is defined by a closure over the row, which the
    /// facade has no way to model and the wire has no way to carry. A declared mapping has neither
    /// problem, so it is expressible here and it survives serialisation intact.
    /// </remarks>
    public Column WithTonedPill(
        string field,
        IEnumerable<KeyValuePair<string, Tone>> toneMap,
        Tone defaultTone = Tone.Default) =>
        new(FsColumn.withTonedPill<object>(
            field,
            Fs.Map(toneMap.Select(kv => new KeyValuePair<string, FsGen.ToneVariant>(kv.Key, kv.Value.ToFs()))),
            defaultTone.ToFs(),
            Inner));

    /// <summary>
    /// NARROW this column's sortability (Phase 861). Sorting is a GRID-level
    /// behaviour — <see cref="DataGridOptions{TRow}.SortStateKey"/> is what turns
    /// the header affordance on — and a column flag only ever narrows it:
    /// <c>false</c> opts this column out. <c>true</c> restates the inherited
    /// default and is REFUSED (FUARAN094) under a grid declaring no
    /// <c>SortStateKey</c>, because a column cannot turn on a behaviour whose
    /// state key does not exist.
    /// </summary>
    public Column Sortable(bool sortable) =>
        new(new FsTypes.Column<object>(
            Inner.Label,
            Inner.Value,
            Inner.Format,
            Inner.Kind,
            Inner.Width,
            Fs.Some(sortable),
            Inner.Editable));

    /// <summary>
    /// NARROW this column's editability (Phase 863) — the same rule on the write
    /// side. <c>false</c> makes this column read-only under a grid-level
    /// <see cref="DataGridOptions{TRow}.Editable"/>, which is the declaration
    /// "read-only implied by omission" could not express. <c>true</c> is refused
    /// where the grid is not editable: a column narrows, never widens.
    /// </summary>
    public Column Editable(bool editable) =>
        new(new FsTypes.Column<object>(
            Inner.Label,
            Inner.Value,
            Inner.Format,
            Inner.Kind,
            Inner.Width,
            Inner.Sortable,
            Fs.Some(editable)));
}

/// <summary>
/// One declarative row-varying action button in a <see cref="Column.RowButton"/> or
/// <see cref="Column.RowButtons"/> cell (Phase 3363, D107).
/// </summary>
public sealed record RowButton
{
    /// <summary>The fallback button label.</summary>
    public required Text Label { get; init; }

    /// <summary>Optional click handler invoked with the projected row (omitted on wire as declarative button).</summary>
    public Func<IReadOnlyDictionary<string, object>, FuaranAction>? OnClick { get; init; }

    /// <summary>Optional row property name controlling visibility (boolean <c>true</c>, or scalar equality with <see cref="WhenEquals"/>).</summary>
    public string? WhenField { get; init; }

    /// <summary>Optional expected scalar string paired with <see cref="WhenField"/> (ordinal comparison).</summary>
    public string? WhenEquals { get; init; }

    /// <summary>Optional row property name disabling the button when boolean <c>true</c>.</summary>
    public string? DisabledField { get; init; }

    /// <summary>Optional row property name overriding <see cref="Label"/> when a non-empty string.</summary>
    public string? LabelField { get; init; }

    /// <summary>Create a row button with a literal label and optional click handler.</summary>
    public static RowButton Create(string label, Func<IReadOnlyDictionary<string, object>, FuaranAction>? onClick = null) =>
        new() { Label = label, OnClick = onClick };

    /// <summary>Show this button only when <paramref name="field"/> is boolean <c>true</c>.</summary>
    public RowButton WithWhenTrue(string field) => this with { WhenField = field, WhenEquals = null };

    /// <summary>Show this button only when <paramref name="field"/> matches <paramref name="expected"/>.</summary>
    public RowButton WithWhenEquals(string field, string expected) =>
        this with { WhenField = field, WhenEquals = expected };

    /// <summary>Disable this button when <paramref name="field"/> is boolean <c>true</c>.</summary>
    public RowButton WithDisabledBy(string field) => this with { DisabledField = field };

    /// <summary>Override this button's label when <paramref name="field"/> is a non-empty string.</summary>
    public RowButton WithLabelBy(string field) => this with { LabelField = field };

    internal FsGen.ButtonGroupItem<object> ToFs()
    {
        var onClick = OnClick is { } fn
            ? Fs.Some(Fs.Func<FsRow, FsAction>(row => fn(row).Inner))
            : Fs.None<Microsoft.FSharp.Core.FSharpFunc<FsRow, FsAction>>();
        return new FsGen.ButtonGroupItem<object>(
            Label.Inner,
            onClick,
            Fs.OptStr(WhenField),
            WhenEquals is not null ? Fs.Some(WhenEquals) : Fs.None<string>(),
            Fs.OptStr(DisabledField),
            Fs.OptStr(LabelField));
    }
}

/// <summary>Options for <see cref="Fuaran.Chart"/>.</summary>
public sealed record ChartOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The bound row source — a sequence of name→value maps (fuaran#665).</summary>
    public Binding<IEnumerable<FsRow>>? Source { get; init; }

    /// <summary>The chart kind (default line).</summary>
    public ChartKind Kind { get; init; } = ChartKind.Line;

    /// <summary>The x-axis field key.</summary>
    public string XField { get; init; } = "";

    /// <summary>The y-axis field keys.</summary>
    public IEnumerable<string>? YFields { get; init; }

    /// <summary>
    /// The chart's series stated one by one (Phase 3126), each with its own mark,
    /// axis, stack, interval, role and fact column. A chart uses this or
    /// <see cref="YFields"/>, never both. Read by bar, line and area charts.
    /// </summary>
    public IEnumerable<ChartSeriesSpec>? Series { get; init; }

    /// <summary>
    /// Draw each stack as shares of its category's total, on an axis that reads 0%
    /// to 100% (Phase 3126). Needs stacked bars or areas and no negative value.
    /// </summary>
    public bool Normalized { get; init; }

    /// <summary>
    /// The right axis's title (Phase 3126). Absent falls back to the name of the
    /// first series read against it.
    /// </summary>
    public Text? Y2Title { get; init; }

    /// <summary>The right axis's number format (Phase 3126), as <see cref="ValueFormat"/>
    /// is the left axis's.</summary>
    public LocaleFormat? Y2Format { get; init; }

    /// <summary>
    /// The column whose text identifies the fact each mark draws (Phase 3126),
    /// emitted as <c>data-fuaran-fact</c> on a bar, a scatter point, a pie or donut
    /// slice, a histogram bar or a heatmap cell.
    /// </summary>
    public string? FactField { get; init; }

    /// <summary>
    /// How the value axis is scaled (Phase 3127). Unset runs it from zero; any other
    /// scale is for a chart of lines or of scatter points.
    /// </summary>
    public ChartYScale? YScale { get; init; }

    /// <summary>How the right axis is scaled (Phase 3127), as <see cref="YScale"/> is
    /// the left one's.</summary>
    public ChartYScale? Y2Scale { get; init; }

    /// <summary>How a line, or an area's edge, runs between its points (Phase 3127).
    /// Unset means straight.</summary>
    public CurveMethod? Curve { get; init; }

    /// <summary>Draw a marker at every point of a line or an area (Phase 3127). A point
    /// with no neighbour is marked either way.</summary>
    public bool Markers { get; init; }

    /// <summary>The hole of a donut chart as a share of its radius, above 0 and below 1
    /// (Phase 3127). Unset takes the host style's default.</summary>
    public double? InnerRadius { get; init; }

    /// <summary>What a donut's total measures, written in its hole over that total
    /// (Phase 3127). Unset leaves the hole empty.</summary>
    public Text? CentreLabel { get; init; }

    /// <summary>The column holding where each bin of a histogram ends (Phase 3127);
    /// <see cref="XField"/> holds where it starts. The rows are already binned.</summary>
    public string? BinEndField { get; init; }

    /// <summary>The State key a reader's zoom along the x axis is held under (Phase 3128),
    /// at <c>.from</c> and <c>.to</c>. Charts naming one key share a window. Unset means
    /// the chart does not zoom.</summary>
    public string? ViewportStateKey { get; init; }

    /// <summary>The State key a reader's selection along the x axis is held under
    /// (Phase 3128), for other nodes to filter by. Unset means nothing is selected.</summary>
    public string? BrushStateKey { get; init; }

    /// <summary>Draw the whole axis small below the plot, with the zoomed window on it
    /// (Phase 3128). Needs <see cref="ViewportStateKey"/>.</summary>
    public bool ShowNavigator { get; init; }

    /// <summary>What a reader can drag on the chart (Phase 3129): threshold lines, markers and
    /// single plotted values, each holding its value under a State key other nodes can read.</summary>
    public IEnumerable<ChartHandle>? Handles { get; init; }

    /// <summary>The column holding a box plot's outliers (Phase 3130), one a row, each under
    /// its own group's name.</summary>
    public string? OutlierField { get; init; }

    /// <summary>The column a treemap's tiles are grouped by (Phase 3130): one level, each
    /// group its own colour. Unset groups none.</summary>
    public string? GroupField { get; init; }

    /// <summary>The regions a <see cref="ChartKind.Choropleth"/> colours (Phase 3131), in the
    /// order a reader walks them.</summary>
    public IEnumerable<ChartRegion>? Regions { get; init; }

    /// <summary>The second paired or mirrored value column (Phase 2656): required on
    /// <see cref="ChartKind.Fan"/>, <see cref="ChartKind.Dumbbell"/> and
    /// <see cref="ChartKind.Slope"/>, and optional on <see cref="ChartKind.NestedFunnel"/>.</summary>
    public string? Series2 { get; init; }

    /// <summary>The ordered stage ladder of a <see cref="ChartKind.NestedFunnel"/> (Phase 2656).</summary>
    public IEnumerable<string>? Stages { get; init; }

    /// <summary>Denominator mode of a <see cref="ChartKind.NestedFunnel"/> (Phase 2656).</summary>
    public FunnelBase? FunnelBase { get; init; }

    /// <summary>Step role declarations of a <see cref="ChartKind.Waterfall"/> (Phase 2656).</summary>
    public IEnumerable<WaterfallStep>? Steps { get; init; }

    /// <summary>Non-negative absolute delta threshold highlighting movers on a
    /// <see cref="ChartKind.Slope"/> chart (Phase 2656).</summary>
    public double? MoverThreshold { get; init; }

    /// <summary>Row-entity label column of a <see cref="ChartKind.CorrespondenceMap"/> (Phase 2656).</summary>
    public string? RowField { get; init; }

    /// <summary>Column-entity label column of a <see cref="ChartKind.CorrespondenceMap"/> (Phase 2656).</summary>
    public string? ColumnField { get; init; }

    /// <summary>Two-element explained-inertia shares <c>[dim1, dim2]</c> of a
    /// <see cref="ChartKind.CorrespondenceMap"/> (Phase 2656).</summary>
    public IEnumerable<double>? Inertia { get; init; }

    /// <summary>The colour scale of a heatmap's or a map's values. Unset is sequential, over
    /// the values drawn.</summary>
    public ChartScale? Scale { get; init; }

    /// <summary>The column that marks a row as withheld: where it is <c>true</c> the row's value
    /// is drawn nowhere and named nowhere, and the reader is told so.</summary>
    public string? WithheldField { get; init; }

    /// <summary>
    /// An interval on the single series (Phase 2654): the columns holding each
    /// datum's low and high ends. Read by bar, line, area and scatter charts.
    /// </summary>
    public ChartInterval? Interval { get; init; }

    /// <summary>The column that sizes each scatter point by area (Phase 2654).</summary>
    public string? SizeField { get; init; }

    /// <summary>The declared row order before layout (Phase 2654).</summary>
    public ChartSort? SortBy { get; init; }

    /// <summary>The column ordering a scatter series' points along a path (Phase 2654).</summary>
    public string? PathField { get; init; }

    /// <summary>
    /// How a bar chart's frame is laid out (Phase 2843): <see cref="Orientation.Vertical"/>
    /// (the default; bars rising) or <see cref="Orientation.Horizontal"/> (categories
    /// down the left, bars extending right). Read by bar charts only.
    /// </summary>
    public Orientation Orientation { get; init; } = Orientation.Vertical;

    /// <summary>
    /// The column whose distinct values each draw one panel of the chart, under
    /// shared scales and one legend (Phase 2843). Read by bar, line, area and
    /// scatter charts.
    /// </summary>
    public string? FacetField { get; init; }

    /// <summary>
    /// Offer the reader a control that downloads the values the chart plotted as a
    /// CSV file (Phase 2768), as <see cref="DataGridOptions{TRow}.Exportable"/> does for a
    /// grid. The control and the file are the renderer's.
    /// </summary>
    public bool Exportable { get; init; }

    /// <summary>An optional chart title.</summary>
    public Text? Title { get; init; }

    /// <summary>
    /// The value axis's number format (Phase 876) — reuses the same bounded
    /// <see cref="LocaleFormat"/> vocabulary <see cref="Binding.Format"/> takes.
    /// Absent leaves the lowering's canonical default rendering (thousands
    /// separators + decimals derived from the tick step).
    /// </summary>
    public LocaleFormat? ValueFormat { get; init; }

    /// <summary>
    /// The x-axis title (Phase 878). Absent falls back to the capitalised
    /// <see cref="XField"/> name — the axis is never left nameless.
    /// </summary>
    public Text? XTitle { get; init; }

    /// <summary>
    /// The y-axis title (Phase 878), rendered rotated alongside the axis.
    /// Absent falls back to the capitalised first <see cref="YFields"/> entry.
    /// </summary>
    public Text? YTitle { get; init; }

    /// <summary>
    /// A muted subtitle under the chart title (Phase 878) — the natural home
    /// for a units statement. Declaring one suppresses the lowering's own
    /// display-unit label, so the units are stated once.
    /// </summary>
    public Text? Subtitle { get; init; }

    /// <summary>
    /// Which edge the legend occupies (Phase 880), or
    /// <see cref="ChartLegendPosition.None"/> to suppress it. Unset takes the
    /// host style's default — a vertical column on the right — which is not the
    /// same thing as no legend at all.
    /// </summary>
    public ChartLegendPosition? LegendPosition { get; init; }

    /// <summary>
    /// Whether the chart writes its values onto the picture (Phase 881).
    /// <see cref="ChartDataLabels.Ends"/> labels bar caps and line endpoints
    /// only — a stacked bar's total, never its interior segments. Unset means
    /// <see cref="ChartDataLabels.Off"/>, which is also the default.
    /// </summary>
    public ChartDataLabels? DataLabels { get; init; }

    /// <summary>
    /// What the x column means (Phase 882). <see cref="ChartXScale.Temporal"/>
    /// declares canonical ISO-8601 date cells and puts the axis on a continuous
    /// day-scale — calendar-aligned ticks, granularity-adaptive labels, and no
    /// default axis title (a date axis names itself). Unset means
    /// <see cref="ChartXScale.Category"/>, which is also the default.
    /// </summary>
    public ChartXScale? XScale { get; init; }

    /// <summary>
    /// The chart's data-addressed annotations (Phase 1490) — reference lines
    /// today, further members on the same closed union. Each names a place in
    /// the data's own coordinates and, optionally, a label; none of them carries
    /// geometry or ink, both of which belong to the lowering and the host style.
    /// Unset omits the slot entirely, which draws the picture a chart with no
    /// annotations has always drawn.
    /// </summary>
    public IEnumerable<ChartAnnotation>? Annotations { get; init; }

    /// <summary>Whether bar/area series stack.</summary>
    public bool Stacked { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Table"/>.</summary>
public sealed record TableOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The header cells.</summary>
    public IEnumerable<Text>? Headers { get; init; }

    /// <summary>The body rows (each a sequence of cells).</summary>
    public IEnumerable<IEnumerable<Text>>? Rows { get; init; }

    /// <summary>Whether the reader may re-sort the table by clicking a header
    /// (Phase 801). Absent leaves the pre-801 wire byte-for-byte.</summary>
    public bool? Sortable { get; init; }

    /// <summary>The order the table OPENS in (Phase 801) — configuration, not
    /// data movement. <c>Column</c> indexes <see cref="Headers"/>.</summary>
    public DefaultSort? DefaultSort { get; init; }

    /// <summary>The cells whose figures name their Facts (Phase 2592), by zero-based row
    /// and column into <see cref="Rows"/>; omitted on the wire when empty.</summary>
    public IEnumerable<TableCitation>? Citations { get; init; }

    /// <summary>Optional per-row action buttons (one entry per row in <see cref="Rows"/>),
    /// rendered as the table's trailing column (Phase 2549, D105). Absent leaves the pre-2549
    /// wire and markup byte-identical.</summary>
    public IEnumerable<RowAction>? RowAction { get; init; }
}

/// <summary>One per-row action button on a static table (Phase 2549, D105).</summary>
/// <param name="Label">The text shown on the row's action button.</param>
/// <param name="Action">The wire-serialisable action dispatched when the button is activated.</param>
public sealed record RowAction(Text Label, FuaranAction Action);

/// <summary>One cell of a static table that cites its figure (Phase 2592).</summary>
/// <param name="Row">The cited cell's zero-based row.</param>
/// <param name="Column">The cited cell's zero-based column.</param>
/// <param name="Reference">The reference naming the Fact; renderers stamp it as
/// <c>data-fact</c> on the cell. Opaque to the language.</param>
/// <param name="Label">What the figure is, for a screen reader; never printed.</param>
public sealed record TableCitation(int Row, int Column, string Reference, Text? Label = null);

/// <summary>Options for <see cref="Fuaran.Map"/>.</summary>
public sealed record MapOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The markers as (latitude, longitude, label) triples.</summary>
    public IEnumerable<(double Latitude, double Longitude, string Label)>? Markers { get; init; }

    /// <summary>The map centre latitude.</summary>
    public double CentreLatitude { get; init; }

    /// <summary>The map centre longitude.</summary>
    public double CentreLongitude { get; init; }

    /// <summary>The zoom level (default 4).</summary>
    public int Zoom { get; init; } = 4;
}

/// <summary>Options for <see cref="Fuaran.DataGrid{TRow}"/>.</summary>
/// <typeparam name="TRow">The row type.</typeparam>
public sealed record DataGridOptions<TRow>
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>REQUIRED (fuaran#665): projects each row to the wire-expressible
    /// name→value cells. Deliberately not defaultable — the only candidate
    /// defaults silently produce empty rows, the exact loss the typed rows slot
    /// exists to end. A source whose rows are already name→value pairs passes
    /// them through.</summary>
    public required Func<TRow, IEnumerable<KeyValuePair<string, object>>> ToRow { get; init; }

    /// <summary>The bound row source.</summary>
    public Binding<IEnumerable<TRow>>? Source { get; init; }

    /// <summary>A stable per-row key selector over the PROJECTED row.</summary>
    public Func<IReadOnlyDictionary<string, object>, string>? RowKey { get; init; }

    /// <summary>The columns (row-type-free; accessors read the projected row).</summary>
    public IEnumerable<Column>? Columns { get; init; }

    /// <summary>Whether cells are editable. Narrow it per column with
    /// <see cref="Column.Editable(bool)"/>.</summary>
    public bool Editable { get; init; }

    /// <summary>
    /// The State key carrying the sort descriptor
    /// <c>{"column": &lt;index&gt;, "direction": "asc"|"desc"}</c> (Phase 861).
    /// Declaring it IS the header affordance — a grid without it renders no
    /// sortable headers, so a "sortable" grid that names no key is prose, not a
    /// declaration.
    /// </summary>
    public string? SortStateKey { get; init; }

    /// <summary>
    /// The order the grid OPENS in (Phase 861) — the same record and wire
    /// spelling a static table uses. It applies while
    /// <see cref="SortStateKey"/> carries nothing; once the user has sorted,
    /// the state wins. Legal with no <see cref="SortStateKey"/> at all.
    /// </summary>
    public DefaultSort? DefaultSort { get; init; }

    /// <summary>
    /// How many rows a page holds (Phase 862). Paging is on only when this and
    /// <see cref="PageStateKey"/> are BOTH set. The pager itself is
    /// renderer-owned, which is what makes a decorative pager unauthorable.
    /// This is not a filter: paging chooses which WINDOW of the rows shows, a
    /// filter chooses which rows exist.
    /// </summary>
    public int? PageSize { get; init; }

    /// <summary>The State key carrying <c>{"page": &lt;1-based int&gt;}</c>
    /// (Phase 862), both written and read by the grid.</summary>
    public string? PageStateKey { get; init; }

    /// <summary>
    /// The DECLARED edit destination (Phase 863): the State key an edited cell's
    /// whole updated rows value commits to. Absent keeps the shipped default —
    /// write back to <see cref="Source"/> when that source is a direct state
    /// binding, display-only otherwise. Naming it is what lets a DECODED grid
    /// say where its edits land.
    /// </summary>
    public string? EditStateKey { get; init; }

    /// <summary>
    /// The edit RECORD key (Phase 2750): the State key to which each committed cell
    /// edit is written as its <c>GridEdit</c> payload, beside the whole-rows write to
    /// <see cref="EditStateKey"/>, which does not change. Written only where the edit
    /// destination is the grid's own state source. <c>null</c> writes no record.
    /// </summary>
    public string? EditOpKey { get; init; }

    /// <summary>
    /// A ROW is one thing (Phase 1473): when the rendering is paged, no row is
    /// split across the page boundary, so a wrapped cell does not leave half its
    /// lines on one page and half on the next. This is the print-break half no
    /// wrapper reaches — a box around the grid keeps the WHOLE grid together, but
    /// nothing outside the grid knows where a row ends.
    /// </summary>
    public bool KeepRowsTogether { get; init; }

    /// <summary>
    /// Repeat the column headers at the top of every page the grid continues onto
    /// (Phase 1473), so a reader meeting the middle of a long grid still knows
    /// what each column is. The header row group is projected as a table header
    /// group, which makes the repetition the paged formatter's own job rather
    /// than script's — it holds with no JavaScript at all.
    /// </summary>
    public bool RepeatHeader { get; init; }

    /// <summary>
    /// This grid's rows are the reader's to take (Phase 1125): the renderer draws
    /// an export control and, on activation, serialises the rows the client holds
    /// to RFC 4180 CSV. Nothing is written back to the tree, so unlike every
    /// other grid behaviour this names no State key.
    /// <para>What is exported is what the CLIENT HOLDS — the resolved, sorted set,
    /// not the page on screen — and where the host pages that set is one page, which
    /// the control's accessible name says. A full-dataset export over a paged query
    /// is host chrome.</para>
    /// <para>Declaring it on a grid holding neither static rows nor a
    /// client-resolvable source is a dead control and is reported pre-emit
    /// (FUARAN131).</para>
    /// </summary>
    public bool Exportable { get; init; }
    /// <summary>Phase 1123 — this grid may RELEASE rows onto the named State key.
    /// Pair it with <see cref="TransferInKey"/> on the grid rows should arrive at (the same key
    /// name), and a reader can drag or keyboard-move a row from here to there. Leave it
    /// <c>null</c> (the default) and the grid exchanges rows with nothing.
    /// <para>Declaring a key no other grid accepts from is a dead handle and is reported pre-emit
    /// (FUARAN129); the moved row is identified through <see cref="RowKeyField"/>, so declare that
    /// too (FUARAN130).</para></summary>
    public string? TransferOutKey { get; init; }

    /// <summary>Phase 1123 — this grid ACCEPTS rows arriving on the named State key; see
    /// <see cref="TransferOutKey"/> for the releasing side. A grid declaring both with one key
    /// does each, which is the ordinary board column; declaring only this one is the archive
    /// column that accepts and never releases.
    /// <para>The drop writes <c>{"itemId","from","to","index"}</c> to the key AND commits each
    /// half through that end's own edit destination — the renderer owes the application, not only
    /// the gesture.</para></summary>
    public string? TransferInKey { get; init; }

    /// <summary>
    /// Whether the reader may drag rows into a new order (Phase 934). The reordered rows commit
    /// to <see cref="EditStateKey"/> — a reorder IS a write of the whole updated rows value, so it
    /// declares no destination of its own.
    /// </summary>
    public bool Reorderable { get; init; }

    /// <summary>
    /// The row property that identifies a row (Phase 425) — the declarative floor beside
    /// <see cref="RowKey"/>, which is the closure override. A key derived from a named field
    /// survives the wire; a closure does not, so a DECODED grid has stable row identity only when
    /// this is declared.
    /// <para>A grid declaring either half of the transfer pair needs it: the moved row is
    /// identified by this field, and one that declares neither is reported pre-emit
    /// (FUARAN130).</para>
    /// </summary>
    public string? RowKeyField { get; init; }

    /// <summary>
    /// The row window (Phase 1892): the State key carrying <c>{"offset": N, "count": M}</c>,
    /// which the renderer writes as the viewport moves and the grid reads back, presenting that
    /// slice of its sorted rows. Where <see cref="Source"/> is a query whose <c>dependsOn</c>
    /// names this key the HOST returns the window and the grid slices nothing.
    /// Leave it <c>null</c> (the default) and the grid presents every row.
    /// </summary>
    public string? WindowStateKey { get; init; }

    /// <summary>
    /// The declared size of the whole result set (Phase 1892), read only where the host slices —
    /// a query whose <c>dependsOn</c> names the window or the page key. It lets the pager state a
    /// page count and the window a scroll extent; a grid holding its whole set counts its own rows.
    /// </summary>
    public Binding<int>? RowTotal { get; init; }

    /// <summary>
    /// The row property naming each row's parent's <see cref="RowKeyField"/> (Phase 3340, D117),
    /// turning the grid into a hierarchical WAI-ARIA <c>role="treegrid"</c> with cycle-safe
    /// pre-order level derivation and lead-column indentation. Requires <see cref="RowKeyField"/>
    /// and must differ from it. Leave <c>null</c> (the default) for a flat grid.
    /// </summary>
    public string? ParentKeyField { get; init; }

    /// <summary>
    /// The non-<c>host.</c> State key holding the JSON string array of currently expanded parent
    /// row keys on a hierarchical <c>DataGrid</c> (Phase 3340, D117). When present, client
    /// renderers emit interactive expand/collapse chevrons and <c>ArrowRight</c>/<c>ArrowLeft</c>
    /// keyboard handlers; when absent or unset in state, all parent rows render statically expanded.
    /// </summary>
    public string? ExpandedStateKey { get; init; }
}
