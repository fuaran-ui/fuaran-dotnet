using System.Linq;
using Fuaran.UI.Charts3D;

namespace Fuaran.UI.CSharp.Conformance.Tests;

// Phase 873 — the §11 step-6 follow-up Phase 801 named. The gap-closure wave
// (861–867) added spec-record FIELDS, and Coverage.cs reflects NodeKind CASES, so
// nothing in this suite could fail while the veneer could not author them. That is
// the whole reason these checks are written by hand: they assert what no reflection
// over the kind set can notice.
//
// The assertion is on the ENCODED WIRE SPELLING rather than on a corpus fixture,
// deliberately. The wave's grid fixtures are decoded-path shapes (`field` /
// `rowKeyField`), where a C#-authored grid carries the closure overrides the
// options records take, and the Metric fixture is bare where the smart ctor injects
// ARIA — so byte-parity against those fixtures would be a claim about the fixtures'
// authoring path, not about this veneer's. Every check below carries a negative
// control, so none can pass vacuously.
internal static class GapClosureSlots
{
    public static void Run(Harness h)
    {
        // ── Phase 861 — sortStateKey, bound defaultSort, per-column sortable ──
        var sorted = Fuaran.DataGrid(new DataGridOptions<Row>
        {
            Id = "fleet",
            ToRow = r => r.Cells,
            SortStateKey = "fleet-sort",
            DefaultSort = new DefaultSort { Column = 4, Direction = SortDirection.Asc },
            Columns = [Column.Text("Van", _ => ""), Column.Text("Notes", _ => "").Sortable(false)],
        }).Encode();

        h.Check("861: sortStateKey reaches the wire", sorted.Contains("\"sortStateKey\":\"fleet-sort\""), sorted);
        h.Check("861: bound defaultSort reaches the wire", sorted.Contains("\"defaultSort\":{\"column\":4,\"direction\":\"asc\"}"), sorted);
        h.Check("861: a column narrows itself out of sorting", sorted.Contains("\"sortable\":false"), sorted);

        // Negative control: a grid that declares none of it says none of it. The
        // narrowing flags in particular must be ABSENT rather than `false`, or every
        // unstated column would read as an explicit opt-out.
        var plain = Fuaran.DataGrid(new DataGridOptions<Row>
        {
            Id = "fleet",
            ToRow = r => r.Cells,
            Columns = [Column.Text("Van", _ => "")],
        }).Encode();

        h.Check("861 control: no sortStateKey when undeclared", !plain.Contains("sortStateKey"), plain);
        h.Check("861 control: no sortable when undeclared", !plain.Contains("sortable"), plain);
        h.Check("861 control: no defaultSort when undeclared", !plain.Contains("defaultSort"), plain);

        // ── Phase 862 — pageSize + pageStateKey ───────────────────────────────
        var paged = Fuaran.DataGrid(new DataGridOptions<Row>
        {
            Id = "members",
            ToRow = r => r.Cells,
            PageSize = 20,
            PageStateKey = "members-page",
            Columns = [Column.Text("Month", _ => "")],
        }).Encode();

        h.Check("862: pageSize reaches the wire", paged.Contains("\"pageSize\":20"), paged);
        h.Check("862: pageStateKey reaches the wire", paged.Contains("\"pageStateKey\":\"members-page\""), paged);
        h.Check("862 control: no paging when undeclared", !plain.Contains("pageSize") && !plain.Contains("pageStateKey"), plain);

        // ── Phase 863 — editStateKey + per-column editable ────────────────────
        var editable = Fuaran.DataGrid(new DataGridOptions<Row>
        {
            Id = "stock",
            ToRow = r => r.Cells,
            Editable = true,
            EditStateKey = "stock-adjustments",
            Columns = [Column.Text("Month", _ => ""), Column.Text("Note", _ => "").Editable(false)],
        }).Encode();

        h.Check("863: editStateKey reaches the wire", editable.Contains("\"editStateKey\":\"stock-adjustments\""), editable);
        h.Check("863: a column narrows itself read-only", editable.Contains("\"editable\":false"), editable);
        h.Check("863 control: no editStateKey when undeclared", !plain.Contains("editStateKey"), plain);

        // ── Phase 801 — the static table's declared sort intent ───────────────
        var table = Fuaran.Table(new TableOptions
        {
            Id = "prices",
            Headers = [(Text)"Item", (Text)"Price"],
            Rows = [[(Text)"Widget", (Text)"4.00"]],
            Sortable = true,
            DefaultSort = new DefaultSort { Column = 1, Direction = SortDirection.Desc },
        }).Encode();

        h.Check("801: static sortable reaches the wire", table.Contains("\"sortable\":true"), table);
        h.Check("801: static defaultSort reaches the wire", table.Contains("\"defaultSort\":{\"column\":1,\"direction\":\"desc\"}"), table);

        var bareTable = Fuaran.Table(new TableOptions { Id = "prices", Headers = [(Text)"Item"] }).Encode();
        h.Check("801 control: no sort intent when undeclared", !bareTable.Contains("sortable") && !bareTable.Contains("defaultSort"), bareTable);

        // ── Phase 864 — FormField.rule, all four shapes plus the message ──────
        var form = Fuaran.Form(new FormOptions
        {
            Id = "hire",
            Fields =
            [
                FormField.Text("work-email", "Work email", required: true, rule: new FieldRule { Format = TextFormat.Email }),
                FormField.Text("postcode", "Postcode", rule: new FieldRule
                {
                    Pattern = "[A-Z]{1,2}[0-9][A-Z0-9]?",
                    Message = "Enter a UK postcode",
                }),
                FormField.Text("username", "Username", rule: new FieldRule { MinLength = 3, MaxLength = 24 }),
                FormField.Text("end-date", "End date", rule: new FieldRule
                {
                    Compare = CompareRule.AgainstField("start-date", CompareOp.Gte),
                }),
            ],
        }).Encode();

        h.Check("864: format rule reaches the wire", form.Contains("\"rule\":{\"format\":\"email\"}"), form);
        h.Check("864: pattern + message reach the wire", form.Contains("\"pattern\":\"[A-Z]{1,2}[0-9][A-Z0-9]?\"") && form.Contains("Enter a UK postcode"), form);
        h.Check("864: length bounds reach the wire", form.Contains("\"maxLength\":24") && form.Contains("\"minLength\":3"), form);
        h.Check(
            "864: cross-field compare reaches the wire",
            form.Contains("\"compare\":{\"against\":{\"$type\":\"State\",\"key\":\"start-date\"},\"op\":\"gte\"}"),
            form);

        var ruleless = Fuaran.Form(new FormOptions
        {
            Id = "hire",
            Fields = [FormField.Text("work-email", "Work email", required: true)],
        }).Encode();
        h.Check("864 control: no rule when undeclared", !ruleless.Contains("\"rule\""), ruleless);

        // ── Phase 867 — trendPolarity ─────────────────────────────────────────
        var inverted = Fuaran.Metric(new MetricOptions
        {
            Id = "wait",
            Label = "Avg wait",
            Value = 80.0,
            Trend = -0.0734,
            TrendPolarity = TrendPolarity.LowerIsBetter,
        }).WithTone(Tone.Warning).Encode();

        h.Check("867: trendPolarity reaches the wire", inverted.Contains("\"trendPolarity\":\"LowerIsBetter\""), inverted);

        // Negative control, and it is the one that matters most here: the DEFAULT is
        // omitted, so a veneer that hard-coded the enum would look identical on a
        // default tile and differ only on the inverted one.
        var ordinary = Fuaran.Metric(new MetricOptions { Id = "rev", Label = "Revenue", Value = 1.0, Trend = 0.07 }).Encode();
        h.Check("867 control: HigherIsBetter is omitted at default", !ordinary.Contains("trendPolarity"), ordinary);

        // And polarity must not disturb `style.tone` — one slot could never have said both.
        h.Check("867: tone survives an inverted polarity", inverted.Contains("\"tone\":\"Warning\""), inverted);

        // ── Phase 3130 — the four kinds read by position, and what is theirs alone ──
        foreach (var (kind, options, said) in new[]
        {
            ("BoxPlot", new ChartOptions { Id = "c", Kind = ChartKind.BoxPlot, XField = "team", YFields = ["low", "q1", "mid", "q3", "high"], OutlierField = "beyond" },
                "\"outlierField\":\"beyond\""),
            ("RangeBar", new ChartOptions { Id = "c", Kind = ChartKind.RangeBar, XField = "task", YFields = ["from", "to"], YScale = ChartYScale.Temporal },
                "\"yScale\":{\"$type\":\"Temporal\"}"),
            ("RangeBar", new ChartOptions { Id = "c", Kind = ChartKind.RangeBar, XField = "job", YFields = ["from", "to"], YScale = ChartYScale.Instant },
                "\"yScale\":{\"$type\":\"Instant\"}"),
            ("Treemap", new ChartOptions { Id = "c", Kind = ChartKind.Treemap, XField = "product", YFields = ["sales"], GroupField = "range" },
                "\"groupField\":\"range\""),
            ("Sankey", new ChartOptions { Id = "c", Kind = ChartKind.Sankey, XField = "from", YFields = ["to", "amount"] },
                "\"yFields\":[\"to\",\"amount\"]"),
        })
        {
            var chart = Fuaran.Chart(options).Encode();
            h.Check($"3130: {kind} reaches the wire", chart.Contains($"\"kind\":\"{kind}\"") && chart.Contains(said), chart);
        }

        var bars = Fuaran.Chart(new ChartOptions { Id = "c", Kind = ChartKind.Bar, XField = "x", YFields = ["y"] }).Encode();
        h.Check("3130 control: neither member when undeclared", !bars.Contains("outlierField") && !bars.Contains("groupField"), bars);

        // ── Phase 3131 — a map: its outlines, its scale and what is withheld from it ──
        var map = Fuaran.Chart(new ChartOptions
        {
            Id = "c",
            Kind = ChartKind.Choropleth,
            XField = "ward",
            YFields = ["rate"],
            Regions = [new("N", [[0, 0, 10, 0, 10, 8], [2, 1, 4, 1, 4, 2.5]], "North", (6, 3)), new("S", [[0, 0, 10, 8, 0, 8]])],
            Scale = ChartScale.Diverging(midpoint: 0, max: 5),
            WithheldField = "off",
        }).Encode();
        h.Check("3131: a map's regions reach the wire", map.Contains("\"kind\":\"Choropleth\"")
            && map.Contains("\"outline\":[[0,0,10,0,10,8],[2,1,4,1,4,2.5]]") && map.Contains("\"labelAt\":{\"x\":6,\"y\":3}")
            && map.Contains("{\"key\":\"S\",\"outline\":[[0,0,10,8,0,8]]}"), map);
        h.Check("3131: and its scale", map.Contains("\"scale\":{\"$type\":\"Diverging\",\"max\":5,\"midpoint\":0}"), map);
        h.Check("3131: and what is withheld", map.Contains("\"withheldField\":\"off\""), map);
        h.Check("3131 control: none of the three when undeclared",
            !bars.Contains("regions") && !bars.Contains("\"scale\"") && !bars.Contains("withheldField"), bars);

        // ── Phase 3131 — a chart with three real axes, called from C# with no veneer ──
        var hill = Chart3DSpec.Titled("Yield", "Water", "Nitrogen", "t/ha").WithTurning("view");
        var surface = Chart3D.Create(hill, Data3D.SurfaceOf([0, 1, 2], [0, 1], [[1, 2, double.NaN], [3, 5, 4]]));
        h.Check("3131: a surface is drawn", surface.Problem is null && surface.Drawing.Shapes.Count() > 5, surface.Summary);

        // ── Phase 2656 — six statistical and comparison chart kinds (D106) ──
        foreach (var (kind, options, said) in new (string, ChartOptions, string)[]
        {
            ("Fan", new ChartOptions { Id = "c", Kind = ChartKind.Fan, XField = "segment", YFields = ["wave1"], Series2 = "wave2" },
                "\"series2\":\"wave2\""),
            ("NestedFunnel", new ChartOptions { Id = "c", Kind = ChartKind.NestedFunnel, XField = "stage", YFields = ["reach"], Stages = ["Aware", "Trial", "Repeat"], FunnelBase = FunnelBase.Conversion, Series2 = "peer" },
                "\"funnelBase\":\"Conversion\""),
            ("Dumbbell", new ChartOptions { Id = "c", Kind = ChartKind.Dumbbell, XField = "attribute", YFields = ["groupA"], Series2 = "groupB" },
                "\"series2\":\"groupB\""),
            ("Waterfall", new ChartOptions { Id = "c", Kind = ChartKind.Waterfall, XField = "step", YFields = ["delta"], Steps = [new("Opening", WaterfallStepKind.Start), new("Closing", WaterfallStepKind.Total)] },
                "\"steps\":[{\"key\":\"Opening\",\"kind\":\"Start\"},{\"key\":\"Closing\",\"kind\":\"Total\"}]"),
            ("Slope", new ChartOptions { Id = "c", Kind = ChartKind.Slope, XField = "entity", YFields = ["q1"], Series2 = "q2", MoverThreshold = 4.5 },
                "\"moverThreshold\":4.5"),
            ("CorrespondenceMap", new ChartOptions { Id = "c", Kind = ChartKind.CorrespondenceMap, XField = "dim1", YFields = ["dim2"], RowField = "brand", ColumnField = "trait", Inertia = [0.62, 0.24] },
                "\"inertia\":[0.62,0.24]"),
        })
        {
            var chart = Fuaran.Chart(options).Encode();
            h.Check($"2656: {kind} reaches the wire", chart.Contains($"\"kind\":\"{kind}\"") && chart.Contains(said), chart);
        }

        h.Check("2656 control: promoted members omitted when undeclared",
            !bars.Contains("series2") && !bars.Contains("stages") && !bars.Contains("funnelBase")
            && !bars.Contains("steps") && !bars.Contains("moverThreshold") && !bars.Contains("rowField")
            && !bars.Contains("columnField") && !bars.Contains("inertia"), bars);
        h.Check("3131: and described", surface.Summary.Contains("Highest 5 at Water 1, Nitrogen 1") && surface.Summary.Contains("1 value missing"), surface.Summary);
        h.Check("3131: and turned from two numbers", surface.StateKeys.SequenceEqual(["view.yaw", "view.pitch"])
            && surface.NodeAt<object>("s", 1.2, 0.3).Kind.IsDrawing, string.Join(",", surface.StateKeys));
        var cloud = Chart3D.Create(Chart3DSpec.Titled(null!, "x", "y", "z").WithColourTitle("age"),
            Data3D.NewPoints([Point.At(1, 2, 3).WithName(null!).WithValue(4), Point.At(4, 5, 6).Withhold()]));
        h.Check("3131: a cloud of points", cloud.Problem is null && cloud.Summary.Contains("1 point withheld"), cloud.Summary);
        var grid = new DistanceGrid([0, 1], [0, 1], [0, 1], [-1, 1, 1, 1, 1, 1, 1, 1]);
        var slice = Chart3D.Create(hill, Data3D.NewSlice(grid, SliceAcross.Z, 0));
        h.Check("3131: a slice of distances", slice.Summary.Contains("1 place is inside"), slice.Summary);

        // ── Phase 3363 — row-varying DataGrid action cells (D107) ───────────
        var rowVarying = Fuaran.DataGrid(new DataGridOptions<Row>
        {
            Id = "teams",
            ToRow = r => r.Cells,
            RowKeyField = "id",
            Columns =
            [
                Column.Text("Name", _ => ""),
                Column.RowButtons("Actions",
                [
                    RowButton.Create("Archive")
                        .WithWhenEquals("status", "active")
                        .WithDisabledBy("isPending")
                        .WithLabelBy("archiveLabel"),
                    RowButton.Create("Restore").WithWhenEquals("status", "archived"),
                ]),
                Column.RowButton("Promote", RowButton.Create("Promote").WithWhenTrue("canPromote")),
            ],
        }).Encode();
        h.Check("3363: C# RowButton / RowButtons reach the wire",
            rowVarying.Contains("\"whenField\":\"status\"")
            && rowVarying.Contains("\"whenEquals\":\"active\"")
            && rowVarying.Contains("\"disabledField\":\"isPending\"")
            && rowVarying.Contains("\"labelField\":\"archiveLabel\"")
            && rowVarying.Contains("\"whenField\":\"canPromote\""),
            rowVarying);

        // ── Phase 3340 — hierarchical expandable DataGrid treegrid (D117) ───
        var treeGrid = Fuaran.DataGrid(new DataGridOptions<Row>
        {
            Id = "accounts",
            ToRow = r => r.Cells,
            RowKeyField = "id",
            ParentKeyField = "parentId",
            ExpandedStateKey = "accounts-open",
            Columns = [Column.Text("Account", _ => ""), Column.Numeric("Amount", _ => 0.0)],
        }).Encode();
        h.Check("3340: parentKeyField + expandedStateKey reach the wire",
            treeGrid.Contains("\"parentKeyField\":\"parentId\"")
            && treeGrid.Contains("\"expandedStateKey\":\"accounts-open\""),
            treeGrid);
        h.Check("3340 control: flat grid omits parentKeyField and expandedStateKey",
            !plain.Contains("parentKeyField") && !plain.Contains("expandedStateKey"),
            plain);

        // ── Phase 3341 — compact secondary action menu and split-button (D118) ──
        var singleBtn = Fuaran.Button(new ButtonOptions { Id = "b1", Label = "Save", OnClick = FuaranAction.Print }).Encode();
        var pureMenuBtn = Fuaran.MenuButton("b2", "More actions",
        [
            new ButtonMenuItemOptions { Label = "Duplicate", Action = FuaranAction.Print, Icon = "copy" },
            new ButtonMenuItemOptions { Label = "Delete", Action = FuaranAction.Print, Tone = Tone.Critical, Disabled = true },
        ]).Encode();
        var splitBtn = Fuaran.SplitButton("b3", "Run", FuaranAction.Print,
        [
            new ButtonMenuItemOptions { Label = "Schedule", Action = FuaranAction.Print, Icon = "clock" },
        ]).Encode();
        h.Check("3341 control: single-action C# Button omits menu",
            !singleBtn.Contains("\"menu\"") && singleBtn.Contains("\"onClick\""),
            singleBtn);
        h.Check("3341: C# MenuButton omits onClick and encodes menu items",
            !pureMenuBtn.Contains("\"onClick\"")
            && pureMenuBtn.Contains("\"menu\":[")
            && pureMenuBtn.Contains("\"icon\":\"copy\"")
            && pureMenuBtn.Contains("\"tone\":\"Critical\"")
            && pureMenuBtn.Contains("\"disabled\":true"),
            pureMenuBtn);
        h.Check("3341: C# SplitButton encodes both onClick and menu",
            splitBtn.Contains("\"onClick\"") && splitBtn.Contains("\"menu\":["),
            splitBtn);

        // ── Phase 3342 — interactive resizable and collapsible SplitPanel (D119) ─
        var staticSplit = Fuaran.SplitPanel(new SplitPanelOptions
        {
            Id = "sp-static",
            Weight = 0.5,
            Children = [Fuaran.Text(new TextOptions { Id = "l", Text = "Left" }), Fuaran.Text(new TextOptions { Id = "r", Text = "Right" })],
        }).Encode();
        var interactiveSplit = Fuaran.SplitPanel(new SplitPanelOptions
        {
            Id = "sp-int",
            Weight = 0.35,
            WeightStateKey = "workbench.splitWeight",
            CollapsedStateKey = "workbench.navCollapsed",
            MinWeight = 0.2,
            MaxWeight = 0.8,
            Children = [Fuaran.Text(new TextOptions { Id = "l2", Text = "Left" }), Fuaran.Text(new TextOptions { Id = "r2", Text = "Right" })],
        }).Encode();
        h.Check("3342 control: static C# SplitPanel omits interactive keys and bounds",
            !staticSplit.Contains("weightStateKey")
            && !staticSplit.Contains("collapsedStateKey")
            && !staticSplit.Contains("minWeight")
            && !staticSplit.Contains("maxWeight"),
            staticSplit);
        h.Check("3342: C# SplitPanel interactive fields reach the wire",
            interactiveSplit.Contains("\"weightStateKey\":\"workbench.splitWeight\"")
            && interactiveSplit.Contains("\"collapsedStateKey\":\"workbench.navCollapsed\"")
            && interactiveSplit.Contains("\"minWeight\":0.2")
            && interactiveSplit.Contains("\"maxWeight\":0.8"),
            interactiveSplit);
    }

    /// <summary>A minimal row type for the grid checks — the veneer's REQUIRED
    /// <c>ToRow</c> projection has to be satisfied, and the checks above are about
    /// the behaviour slots rather than the cells.</summary>
    private sealed record Row
    {
        public System.Collections.Generic.IEnumerable<System.Collections.Generic.KeyValuePair<string, object>> Cells =>
            Enumerable.Empty<System.Collections.Generic.KeyValuePair<string, object>>();
    }
}
