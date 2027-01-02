Imports Fuaran.UI.VisualBasic

' Phase 873 — the XML-literal half of the §11 step-6 follow-up Phase 801 named. The
' gap-closure wave (861–867) added spec-record FIELDS, and the VB analyzer's pin is
' over kind NAMES, so nothing here could fail while the translator could not author
' them. These checks assert what that pin structurally cannot notice.
'
' Every check carries a negative control, because the narrowing flags are the shape
' where a vacuous pass is easiest: absent and `false` mean different things, so a
' translator that emitted `false` for an unstated column would look correct on every
' check that only asked whether the attribute reached the wire.
Module GapClosureSlots

    Sub Run(h As Harness)

        ' ── Phases 861 / 862 / 863 — the grid's behaviour declarations ──────────
        Dim grid = <DataGrid id="fleet" editable="true"
                       sort-state-key="fleet-sort"
                       default-sort-column="4" default-sort-direction="asc"
                       page-size="20" page-state-key="fleet-page"
                       edit-state-key="fleet-adjustments">
                       <Column type="text" label="Van" field="van"/>
                       <Column type="text" label="Notes" field="notes" sortable="false" editable="false"/>
                   </DataGrid>
        Dim gridJson = FuaranXml.Encode(grid)

        h.Check("861: sort-state-key reaches the wire", gridJson.Contains("""sortStateKey"":""fleet-sort"""), gridJson)
        h.Check("861: default-sort pair reaches the wire",
                gridJson.Contains("""defaultSort"":{""column"":4,""direction"":""asc""}"), gridJson)
        h.Check("862: page-size + page-state-key reach the wire",
                gridJson.Contains("""pageSize"":20") AndAlso gridJson.Contains("""pageStateKey"":""fleet-page"""), gridJson)
        h.Check("863: edit-state-key reaches the wire", gridJson.Contains("""editStateKey"":""fleet-adjustments"""), gridJson)
        h.Check("861/863: a column narrows itself out of both behaviours",
                gridJson.Contains("""editable"":false") AndAlso gridJson.Contains("""sortable"":false"), gridJson)

        ' The control: an undeclared grid declares none of it, and its columns carry
        ' NO narrowing flags — inherit is the absence, never `false`.
        Dim plain = <DataGrid id="fleet"><Column type="text" label="Van" field="van"/></DataGrid>
        Dim plainJson = FuaranXml.Encode(plain)
        h.Check("control: no behaviour keys when undeclared",
                Not plainJson.Contains("sortStateKey") AndAlso Not plainJson.Contains("pageSize") AndAlso
                Not plainJson.Contains("pageStateKey") AndAlso Not plainJson.Contains("editStateKey") AndAlso
                Not plainJson.Contains("defaultSort") AndAlso Not plainJson.Contains("sortable"), plainJson)

        ' ── Phase 801 — the static table's declared sort intent ─────────────────
        Dim table = <Table id="prices" sortable="true" default-sort-column="1" default-sort-direction="desc">
                        <Header>Item</Header>
                        <Header>Price</Header>
                        <Row><Cell>Widget</Cell><Cell>4.00</Cell></Row>
                    </Table>
        Dim tableJson = FuaranXml.Encode(table)
        h.Check("801: static sort intent reaches the wire",
                tableJson.Contains("""sortable"":true") AndAlso
                tableJson.Contains("""defaultSort"":{""column"":1,""direction"":""desc""}"), tableJson)

        Dim bareTable = <Table id="prices"><Header>Item</Header></Table>
        h.Check("801 control: no sort intent when undeclared",
                Not FuaranXml.Encode(bareTable).Contains("sortable"), FuaranXml.Encode(bareTable))

        ' ── Phase 864 — the declared field rule, all four shapes ────────────────
        Dim form = <Form id="hire">
                       <Field kind="text" id="work-email" label="Work email" required="true" rule-format="Email"/>
                       <Field kind="text" id="postcode" label="Postcode"
                           rule-pattern="[A-Z]{1,2}[0-9]" rule-message="Enter a UK postcode"/>
                       <Field kind="text" id="username" label="Username" rule-min-length="3" rule-max-length="24"/>
                       <Field kind="text" id="end-date" label="End date"
                           rule-compare-field="start-date" rule-compare-op="Gte"/>
                   </Form>
        Dim formJson = FuaranXml.Encode(form)

        h.Check("864: format rule reaches the wire", formJson.Contains("""rule"":{""format"":""email""}"), formJson)
        h.Check("864: pattern + message reach the wire",
                formJson.Contains("""pattern"":""[A-Z]{1,2}[0-9]""") AndAlso formJson.Contains("Enter a UK postcode"), formJson)
        h.Check("864: length bounds reach the wire",
                formJson.Contains("""maxLength"":24") AndAlso formJson.Contains("""minLength"":3"), formJson)
        h.Check("864: cross-field compare reaches the wire",
                formJson.Contains("""compare"":{""against"":{""$type"":""State"",""key"":""start-date""},""op"":""gte""}"), formJson)

        ' The control is load-bearing: an EMPTY rule is refused by the wire, so a
        ' translator that emitted one for every field would author documents no host
        ' accepts — and would do it silently, since nothing here reads `rule`.
        Dim ruleless = <Form id="hire"><Field kind="text" id="work-email" label="Work email" required="true"/></Form>
        h.Check("864 control: no rule when no slot is declared",
                Not FuaranXml.Encode(ruleless).Contains("""rule"""), FuaranXml.Encode(ruleless))

        ' ── Phase 867 — trend polarity, and the trend it is a statement about ───
        Dim inverted = <Metric id="wait" label="Avg wait" value="80" tone="Warning"
                           trend="-0.0734" trend-polarity="LowerIsBetter"/>
        Dim invertedJson = FuaranXml.Encode(inverted)
        h.Check("867: trend-polarity reaches the wire", invertedJson.Contains("""trendPolarity"":""LowerIsBetter"""), invertedJson)
        h.Check("867: the trend it qualifies reaches the wire too", invertedJson.Contains("""trend"":"), invertedJson)
        h.Check("867: tone survives an inverted polarity", invertedJson.Contains("""tone"":""Warning"""), invertedJson)

        ' The default is omitted on the wire, so a tile that says nothing about
        ' polarity must not start saying something.
        Dim ordinary = <Metric id="rev" label="Revenue" value="1234.5" trend="0.07"/>
        h.Check("867 control: HigherIsBetter is omitted at default",
                Not FuaranXml.Encode(ordinary).Contains("trendPolarity"), FuaranXml.Encode(ordinary))

        ' ── Phase 3130 — the four kinds read by position ────────────────────────
        Dim boxes = FuaranXml.Encode(<Chart id="c" kind="BoxPlot" x-field="team" y-fields="low|q1|mid|q3|high" outlier-field="beyond"/>)
        h.Check("3130: a box plot and its outliers reach the wire",
                boxes.Contains("""kind"":""BoxPlot""") AndAlso boxes.Contains("""outlierField"":""beyond"""), boxes)
        Dim plan = FuaranXml.Encode(<Chart id="c" kind="RangeBar" x-field="task" y-fields="from|to" y-scale="Temporal" orientation="Horizontal"/>)
        h.Check("3130: a range bar's dates are declared",
                plan.Contains("""kind"":""RangeBar""") AndAlso plan.Contains("""yScale"":{""$type"":""Temporal""}"), plan)
        Dim tiles = FuaranXml.Encode(<Chart id="c" kind="Treemap" x-field="product" y-fields="sales" group-field="range"/>)
        h.Check("3130: a treemap's grouping reaches the wire",
                tiles.Contains("""kind"":""Treemap""") AndAlso tiles.Contains("""groupField"":""range"""), tiles)
        Dim flows = FuaranXml.Encode(<Chart id="c" kind="Sankey" x-field="from" y-fields="to|amount"/>)
        h.Check("3130: a flow diagram reaches the wire",
                flows.Contains("""kind"":""Sankey""") AndAlso flows.Contains("""yFields"":[""to"",""amount""]"), flows)
        h.Check("3130 control: no scale when undeclared", Not flows.Contains("yScale"), flows)

        Dim refused = ""
        Try
            FuaranXml.Encode(<Chart id="c" kind="RangeBar" y-scale="Weekly"/>)
        Catch ex As System.ArgumentException
            refused = ex.Message
        End Try
        h.Check("3130: a scale there is not is refused by name", refused.Contains("Weekly"), refused)

        ' ── Phase 3131 — a map's outlines ───────────────────────────────────────
        Dim map = FuaranXml.Encode(<Chart id="c" kind="Choropleth" x-field="ward" y-fields="rate">
                                       <Region key="N" label="North" outline="0,0 10,0 10,8; 2,1 4,1 4,2.5" label-x="6" label-y="3"/>
                                       <Region key="S" outline="0,0 10,8 0,8"/>
                                   </Chart>)
        h.Check("3131: a map's regions reach the wire",
                map.Contains("""kind"":""Choropleth""") AndAlso
                map.Contains("""outline"":[[0,0,10,0,10,8],[2,1,4,1,4,2.5]]") AndAlso
                map.Contains("""labelAt"":{""x"":6,""y"":3}") AndAlso
                map.Contains("{""key"":""S"",""outline"":[[0,0,10,8,0,8]]}"), map)
        h.Check("3131 control: no regions when undeclared", Not flows.Contains("regions"), flows)

        For Each wrong In {<Region key="N" outline="0,0 10 10,8"/>, <Region key="N" outline="0,0 1,0 1,1" label-x="6"/>}
            refused = ""
            Try
                FuaranXml.Encode(<Chart id="c" kind="Choropleth" x-field="w" y-fields="r"><%= wrong %></Chart>)
            Catch ex As System.ArgumentException
                refused = ex.Message
            End Try
            h.Check("3131: a region that cannot be read is refused by name", refused.Contains("""N"""), refused)
        Next

        ' ── Phase 2656 — six statistical and comparison chart kinds (D106) ──────
        Dim funnel = FuaranXml.Encode(<Chart id="c" kind="NestedFunnel" x-field="stage" y-fields="reach" series2="peer" stages="Aware|Trial|Repeat" funnel-base="Conversion"/>)
        h.Check("2656: a nested funnel reaches the wire",
                funnel.Contains("""kind"":""NestedFunnel""") AndAlso
                funnel.Contains("""series2"":""peer""") AndAlso
                funnel.Contains("""stages"":[""Aware"",""Trial"",""Repeat""]") AndAlso
                funnel.Contains("""funnelBase"":""Conversion"""), funnel)

        Dim waterfall = FuaranXml.Encode(<Chart id="c" kind="Waterfall" x-field="step" y-fields="delta">
                                             <Step key="Opening" kind="Start"/>
                                             <Step key="Closing" kind="Total"/>
                                         </Chart>)
        h.Check("2656: a waterfall's steps reach the wire",
                waterfall.Contains("""kind"":""Waterfall""") AndAlso
                waterfall.Contains("""steps"":[{""key"":""Opening"",""kind"":""Start""},{""key"":""Closing"",""kind"":""Total""}]"), waterfall)

        Dim biplot = FuaranXml.Encode(<Chart id="c" kind="CorrespondenceMap" x-field="dim1" y-fields="dim2" row-field="brand" column-field="trait" inertia="0.62|0.24"/>)
        h.Check("2656: a correspondence map reaches the wire",
                biplot.Contains("""kind"":""CorrespondenceMap""") AndAlso
                biplot.Contains("""rowField"":""brand""") AndAlso
                biplot.Contains("""columnField"":""trait""") AndAlso
                biplot.Contains("""inertia"":[0.62,0.24]"), biplot)

        Dim slope = FuaranXml.Encode(<Chart id="c" kind="Slope" x-field="entity" y-fields="q1" series2="q2" mover-threshold="4.5"/>)
        h.Check("2656: a slope chart reaches the wire",
                slope.Contains("""kind"":""Slope""") AndAlso
                slope.Contains("""moverThreshold"":4.5"), slope)

        ' ── Phase 3363 — row-varying DataGrid action cells (D107) ───────────────
        Dim teamsGrid = FuaranXml.Encode(
            <DataGrid id="teams">
                <Column type="text" label="Name" field="name"/>
                <Column label="Actions">
                    <RowButton label="Archive" when-field="status" when-equals="active" disabled-field="isPending" label-field="archiveLabel"/>
                    <RowButton label="Restore" when-field="status" when-equals="archived"/>
                </Column>
                <Column label="Promote">
                    <RowButton label="Promote" when-field="canPromote"/>
                </Column>
            </DataGrid>)
        h.Check("3363: VB <RowButton> children reach the wire",
                teamsGrid.Contains("""whenField"":""status""") AndAlso
                teamsGrid.Contains("""whenEquals"":""active""") AndAlso
                teamsGrid.Contains("""disabledField"":""isPending""") AndAlso
                teamsGrid.Contains("""labelField"":""archiveLabel""") AndAlso
                teamsGrid.Contains("""whenField"":""canPromote"""), teamsGrid)

        ' ── Phase 3340 — hierarchical expandable DataGrid treegrid (D117) ───────
        Dim treeGrid = FuaranXml.Encode(
            <DataGrid id="accounts" row-key-field="id" parent-key-field="parentId" expanded-state-key="accounts-open">
                <Column type="text" label="Account" field="name"/>
                <Column type="numeric" label="Amount" field="amount"/>
            </DataGrid>)
        h.Check("3340: VB parent-key-field and expanded-state-key reach the wire",
                treeGrid.Contains("""parentKeyField"":""parentId""") AndAlso
                treeGrid.Contains("""expandedStateKey"":""accounts-open"""), treeGrid)
        h.Check("3340 control: flat VB DataGrid omits parentKeyField and expandedStateKey",
                Not plainJson.Contains("parentKeyField") AndAlso Not plainJson.Contains("expandedStateKey"), plainJson)

        ' ── Phase 3341 — compact secondary action menu and split-button (D118) ───
        Dim vbSingleBtn = FuaranXml.Encode(<Button id="b1" label="Save"/>)
        Dim vbPureMenu = FuaranXml.Encode(
            <Button id="b2" label="More actions">
                <MenuItem label="Duplicate" icon="copy"/>
                <MenuItem label="Delete" tone="Critical" disabled="true"/>
            </Button>)
        Dim vbSplitBtn = FuaranXml.Encode(
            <Button id="b3" label="Run" split="true">
                <MenuItem label="Schedule" icon="clock"/>
            </Button>)
        h.Check("3341 control: single-action VB <Button> omits menu",
                Not vbSingleBtn.Contains("""menu""") AndAlso vbSingleBtn.Contains("""onClick"""), vbSingleBtn)
        h.Check("3341: VB <Button> with <MenuItem> omits onClick and reaches the wire",
                Not vbPureMenu.Contains("""onClick""") AndAlso
                vbPureMenu.Contains("""menu"":[") AndAlso
                vbPureMenu.Contains("""icon"":""copy""") AndAlso
                vbPureMenu.Contains("""tone"":""Critical""") AndAlso
                vbPureMenu.Contains("""disabled"":true"), vbPureMenu)
        h.Check("3341: VB <Button split='true'> encodes both onClick and menu",
                vbSplitBtn.Contains("""onClick""") AndAlso vbSplitBtn.Contains("""menu"":["), vbSplitBtn)

        ' ── Phase 3342 — interactive resizable and collapsible SplitPanel (D119) ──
        Dim vbStaticSplit = FuaranXml.Encode(
            <SplitPanel id="sp-static">
                <Text id="l" text="Left"/>
                <Text id="r" text="Right"/>
            </SplitPanel>)
        Dim vbInteractiveSplit = FuaranXml.Encode(
            <SplitPanel id="sp-int" weight-state-key="workbench.splitWeight" collapsed-state-key="workbench.navCollapsed" min-weight="0.2" max-weight="0.8">
                <Text id="l2" text="Left"/>
                <Text id="r2" text="Right"/>
            </SplitPanel>)
        h.Check("3342 control: static VB <SplitPanel> omits interactive keys and bounds",
                Not vbStaticSplit.Contains("weightStateKey") AndAlso
                Not vbStaticSplit.Contains("collapsedStateKey") AndAlso
                Not vbStaticSplit.Contains("minWeight") AndAlso
                Not vbStaticSplit.Contains("maxWeight"), vbStaticSplit)
        h.Check("3342: VB <SplitPanel> interactive attributes reach the wire",
                vbInteractiveSplit.Contains("""weightStateKey"":""workbench.splitWeight""") AndAlso
                vbInteractiveSplit.Contains("""collapsedStateKey"":""workbench.navCollapsed""") AndAlso
                vbInteractiveSplit.Contains("""minWeight"":0.2") AndAlso
                vbInteractiveSplit.Contains("""maxWeight"":0.8"), vbInteractiveSplit)

        Dim vbWeightedSplit = FuaranXml.Encode(
            <SplitPanel id="sp-weighted" weight="0.35">
                <Text id="lw" text="L"/>
                <Text id="rw" text="R"/>
            </SplitPanel>)
        h.Check("3342: VB <SplitPanel weight='0.35'> encodes numeric split ratio without Weight trait collision",
                vbWeightedSplit.Contains("""weight"":0.35"), vbWeightedSplit)

    End Sub

End Module
