module Fuaran.Demo.Main

// ============================================================================
//  Fuaran demo — browser entry point
//
//  Constructs the §4c canonical authoring example (revenue Metric + editable
//  grid) via Fuaran's smart constructors, mounts it on the Fuaran.MVU runtime
//  through Fuaran.UI.MVU's tree mount (`Live.treesWith`). Adds a second pass exercising every
//  new session-3b component (Select / Form / Filters / FileUpload / Chart /
//  Table / Map / GridLayout / SplitPanel / Tabs / Stepper / Sparkline /
//  Markdown) so the visible page covers the full kind dispatch.
//
//  Mount target is `#fuaran-demo-root` per index.html.  Fuaran.MVU drives the
//  loop; the view returns a `TreeView` (the tree + its binding sources) and the
//  mount draws it through the renderer's state-reactive entry each render.
// ============================================================================

open Fable.Core.JsInterop
open Fuaran.MVU
open Fuaran.MVU.React
open Fuaran.UI
open Fuaran.UI.LayoutObserver
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.MVU

importSideEffects "./index.css"
// No visualisation adapter: the grid and the chart are the renderer's own —
// the first-party `<table>` grid (editable cells, row click, export chrome)
// and the first-party inline-SVG chart (the Chart -> Drawing lowering). The
// AG Grid / AG Charts adapter the demo once wired (and its two stylesheets)
// went 2026-11-03, so the demo exercises the first-party legs and carries no
// third-party chart or grid dependency.

// ─── Debug-global opt-in (Phase 1532) ──────────────────────────────────────
//
// The console global / relay opt-in this host passes at `register`, taken from
// this project's own build rather than hardcoded: `FUARAN_DEBUG_GLOBAL` is
// defined by the `.fsproj` outside a Release configuration. The renderer gates
// on the SAME symbol (or `DebugGlobal.enableDebugGlobal ()`) in ITS OWN
// compilation — symbols do not cross project boundaries, so a Fable build that
// wants the surface passes `--define FUARAN_DEBUG_GLOBAL` as well.
let private debugOptIn =
#if FUARAN_DEBUG_GLOBAL
    true
#else
    false
#endif

// ─── Domain shape used by the canonical example ────────────────────────────

type Channel =
    { RowId: int
      Channel: string
      MediaType: string
      RefGrp: float
      AudienceShare: float }

type TotalRevenue = { amount: float; trendPct: float }

// ─── Model + Msg ───────────────────────────────────────────────────────────

type Model =
    { Channels: Channel list
      SelectedRow: int option
      ContributorPick: string option
      TextFilter: string
      FormText: string
      FormChoice: string option
      FormSubmitted: bool
      ActiveTab: int
      Step: int }

type Msg =
    | UpdateRefGrp of rowId: int * v: float
    | SelectRow of int
    | PickContributor of string option
    | SetTextFilter of string
    | SetFormText of string
    | SetFormChoice of string option
    | SubmitForm
    | FilesSelected of FileSelection list
    | SetTab of int
    | NextStep
    | PrevStep

let private initialChannels =
    [ { RowId = 1
        Channel = "Search"
        MediaType = "Digital"
        RefGrp = 18.4
        AudienceShare = 0.42 }
      { RowId = 2
        Channel = "Display"
        MediaType = "Digital"
        RefGrp = 12.1
        AudienceShare = 0.18 }
      { RowId = 3
        Channel = "TV — peak"
        MediaType = "Linear"
        RefGrp = 35.6
        AudienceShare = 0.27 }
      { RowId = 4
        Channel = "TV — offpeak"
        MediaType = "Linear"
        RefGrp = 22.3
        AudienceShare = 0.09 }
      { RowId = 5
        Channel = "OOH"
        MediaType = "Out of home"
        RefGrp = 7.8
        AudienceShare = 0.04 } ]

// ─── Effects ────────────────────────────────────────────────────────────────
//
// `update` is pure, so the one thing the demo does outside its model, logging a
// file selection to the console, is an effect of its own, performed by the
// interpreter at the boot below.

type Effect = LogFilesSelected of FileSelection list

let init () : Model * Step<Msg, Effect> list =
    { Channels = initialChannels
      SelectedRow = None
      ContributorPick = None
      TextFilter = ""
      FormText = ""
      FormChoice = None
      FormSubmitted = false
      ActiveTab = 0
      Step = 0 },
    []

let update (msg: Msg) (model: Model) : Model * Step<Msg, Effect> list =
    match msg with
    | UpdateRefGrp(rowId, v) ->
        let channels =
            model.Channels
            |> List.map (fun c -> if c.RowId = rowId then { c with RefGrp = v } else c)

        { model with Channels = channels }, []
    | SelectRow rowId -> { model with SelectedRow = Some rowId }, []
    | PickContributor v -> { model with ContributorPick = v }, []
    | SetTextFilter v -> { model with TextFilter = v }, []
    | SetFormText v -> { model with FormText = v }, []
    | SetFormChoice v -> { model with FormChoice = v }, []
    | SubmitForm -> { model with FormSubmitted = true }, []
    | FilesSelected files -> model, [ Do(LogFilesSelected files) ]
    | SetTab i -> { model with ActiveTab = i }, []
    | NextStep ->
        { model with
            Step = min 3 (model.Step + 1) },
        []
    | PrevStep ->
        { model with
            Step = max 0 (model.Step - 1) },
        []

// ─── §4c canonical example (revenue Metric + editable grid) ───────────────────

// fuaran#665 — terse named-cell reads off the projected `Row`.
let private cellText (field: string) (r: Row) : string =
    defaultArg (Map.tryFind field r |> Option.map string) ""

let private cellFloat (field: string) (r: Row) : float =
    match Map.tryFind field r with
    | Some v -> unbox<float> v
    | None -> 0.0

let private cellInt (field: string) (r: Row) : int =
    match Map.tryFind field r with
    | Some v -> unbox<int> v
    | None -> 0

let private canonicalSection (model: Model) : Node<Msg> =
    Fuaran.dashboard
        "channel-analysis"
        { Defaults.dashboard with
            Children =
                [ Fuaran.metric
                      "revenue-metric"
                      { Defaults.metric with
                          Label = TextSource.Literal "Revenue"
                          Value = binding.query "totalRevenue" (fun (r: TotalRevenue) -> r.amount)
                          Format = format.currency "GBP"
                          Trend = Some(binding.query "totalRevenue" (fun (r: TotalRevenue) -> r.trendPct))
                          TrendFormat = Some(format.percent (Some 1)) }
                  |> Node.withTone ToneVariant.Brand
                  |> Node.onEmpty (Fuaran.markdown "no-data" "No revenue data yet.")

                  // fuaran#665 — `toRow` projects each Channel to the wire-expressible
                  // Row; accessors and handlers read the projected cells by name.
                  Fuaran.grid
                      "channel-grid"
                      (fun (r: Channel) ->
                          Map.ofList
                              [ "rowId", box r.RowId
                                "channel", box r.Channel
                                "mediaType", box r.MediaType
                                "refGrp", box r.RefGrp
                                "audienceShare", box r.AudienceShare ])
                      { Defaults.grid<Channel, Msg> with
                          Source = binding.query "channelRows" id
                          RowKey = cellText "rowId"
                          Columns =
                              [ Column.text "Channel" (cellText "channel")
                                Column.text "Media type" (cellText "mediaType")
                                Column.numeric "GRPs" (cellFloat "refGrp")
                                |> Column.withFormat (format.number (Some 1))
                                |> Column.editable (fun row v ->
                                    match v with
                                    | CellValue.Numeric n -> Action.dispatch (UpdateRefGrp(cellInt "rowId" row, n))
                                    | _ -> Action.Chain [])
                                Column.numeric "Audience share" (cellFloat "audienceShare")
                                |> Column.withFormat (format.percent (Some 1)) ]
                          OnRowClick = Some(fun row -> Action.dispatch (SelectRow(cellInt "rowId" row))) }
                  |> Node.onEmpty (Fuaran.markdown "no-channels" "Load a fitted-parameters file to see channels.")
                  |> Node.onLoading (Fuaran.skeleton "loading" 5) ] }

// ─── Showcase of session-3b components ────────────────────────────────────

let private contributorOptions: SelectOption list =
    [ { Value = "buyer-peer"
        Label = TextSource.Literal "Buyer peer" }
      { Value = "seller-peer"
        Label = TextSource.Literal "Seller peer" }
      { Value = "portal-peer"
        Label = TextSource.Literal "Portal peer" } ]

let private categoryOptions: SelectOption list =
    [ { Value = "audience"
        Label = TextSource.Literal "Audience" }
      { Value = "performance"
        Label = TextSource.Literal "Performance" }
      { Value = "attribution"
        Label = TextSource.Literal "Attribution" } ]

let private session3bShowcase (model: Model) : Node<Msg> =
    Fuaran.dashboard
        "session3b-showcase"
        { Defaults.dashboard with
            Children =
                [ Fuaran.markdown
                      "showcase-intro"
                      "## Session 3b — new components\n\nEvery component below was a placeholder in session 3a and lights up in 3b."

                  // Filters + Select
                  Fuaran.filters
                      "showcase-filters"
                      [ { Defaults.filter<Msg> with
                            Name = "text-filter"
                            Label = TextSource.Literal "Search channels"
                            Kind =
                                FormFieldKind.Text(
                                    Some(FieldValue.ofText (binding.state "textFilter" "")),
                                    Some(FieldChange.ofText (fun v -> Action.dispatch (SetTextFilter v)))
                                ) } ]

                  Fuaran.select
                      "contributor-peer"
                      { Defaults.select<Msg> with
                          Label = TextSource.Literal "Contributor peer"
                          Source = Binding.Static(Some contributorOptions)
                          Value = Some(binding.stateNoDefault "contributorPick")
                          OnChange = Some(fun v -> Action.dispatch (PickContributor v))
                          Placeholder = Some(TextSource.Literal "Choose a peer…") }
                  |> Node.onEmpty (Fuaran.markdown "no-contributors" "No Contributor peers configured.")

                  // GridLayout (two columns) wrapping Form + a Card with badges
                  Fuaran.gridLayout
                      "showcase-row"
                      { Defaults.gridLayout<Msg> with
                          Cols = 2
                          Children =
                              [ Fuaran.form
                                    "showcase-form"
                                    { Defaults.form<Msg> with
                                        SubmitLabel = TextSource.Literal "Submit"
                                        OnSubmit = Action.dispatch SubmitForm
                                        Fields =
                                            [ { Defaults.formField<Msg> with
                                                  Id = "form-text"
                                                  Label = TextSource.Literal "Cohort name"
                                                  Required = true
                                                  Kind =
                                                      FormFieldKind.Text(
                                                          Some(FieldValue.ofText (binding.state "formText" "")),
                                                          Some(
                                                              FieldChange.ofText (fun v ->
                                                                  Action.dispatch (SetFormText v))
                                                          )
                                                      ) }
                                              { Defaults.formField<Msg> with
                                                  Id = "form-choice"
                                                  Label = TextSource.Literal "Category"
                                                  Kind =
                                                      FormFieldKind.Choice(
                                                          Binding.Static(Some categoryOptions),
                                                          Some(FieldValue.ofText (binding.stateNoDefault "formChoice")),
                                                          Some(
                                                              FieldChange.ofChoice (fun v ->
                                                                  Action.dispatch (SetFormChoice v))
                                                          )
                                                      )
                                                  Help = Some(TextSource.Literal "Pick the dominant cohort dimension.") } ] }

                                Fuaran.card
                                    "badge-card"
                                    { Defaults.card<Msg> with
                                        Heading = Some(TextSource.Literal "Tier badges")
                                        Children =
                                            [ Fuaran.markdown
                                                  "badge-intro"
                                                  "Semantic tone variants — same shape, themed at the shell."
                                              Fuaran.dashboard
                                                  "badge-row"
                                                  { Defaults.dashboard with
                                                      Children =
                                                          [ Fuaran.markdown
                                                                "_b1"
                                                                "**Default** · **Brand** · **Success** · **Warning** · **Critical**" ] } ] } ] }

                  // SplitPanel demonstration
                  Fuaran.splitPanel
                      "showcase-split"
                      { Defaults.splitPanel<Msg> with
                          Weight = 0.65
                          Children =
                              [ Fuaran.card
                                    "split-left"
                                    { Defaults.card<Msg> with
                                        Heading = Some(TextSource.Literal "Wider pane — 65%")
                                        Children =
                                            [ Fuaran.markdown
                                                  "_sp_left"
                                                  "The split panel takes a `Weight` between 0 and 1; the first child gets that share." ] }
                                Fuaran.card
                                    "split-right"
                                    { Defaults.card<Msg> with
                                        Heading = Some(TextSource.Literal "Narrower pane — 35%")
                                        Children = [ Fuaran.markdown "_sp_right" "Right-pane content." ] } ] }

                  // Tabs
                  Fuaran.tabs
                      "showcase-tabs"
                      { Defaults.tabs<Msg> with
                          Orientation = Orientation.Horizontal
                          Children =
                              [ Fuaran.card
                                    "tab-overview"
                                    { Defaults.card<Msg> with
                                        Heading = Some(TextSource.Literal "Overview")
                                        Children = [ Fuaran.markdown "_tab1" "Tabs use Card heading as the tab label." ] }
                                Fuaran.card
                                    "tab-details"
                                    { Defaults.card<Msg> with
                                        Heading = Some(TextSource.Literal "Details")
                                        Children =
                                            [ Fuaran.markdown
                                                  "_tab2"
                                                  "Each child is a tab pane; bodies render below the tab bar." ] } ] }

                  // Stepper
                  Fuaran.stepper
                      "showcase-stepper"
                      { Defaults.stepper<Msg> with
                          ActiveStep = binding.state "stepperIndex" model.Step
                          Children =
                              [ Fuaran.markdown "step-1" "Step 1 — define your cohort."
                                Fuaran.markdown "step-2" "Step 2 — choose dimensions."
                                Fuaran.markdown "step-3" "Step 3 — review and run." ] }

                  // FileUpload
                  Fuaran.fileUpload
                      "showcase-upload"
                      { Defaults.fileUpload<Msg> with
                          Label = TextSource.Literal "Upload fitted-parameters file"
                          Accept = [ ".csv"; ".json" ]
                          Multiple = false
                          OnSelect = Some(fun files -> Action.dispatch (FilesSelected files)) }

                  // Chart — the first-party inline-SVG chart (no adapter wired), which
                  // is also what the export pair below pictures.
                  Fuaran.chart
                      "showcase-chart"
                      { Defaults.chart<Msg> with
                          Source =
                              // fuaran#665 — the chart source is a typed Row feed; project each
                              // Channel to the named cells the XField/YFields address.
                              binding.query "channelRows" (fun (rs: Channel list) ->
                                  rs
                                  |> Seq.map (fun r -> Map.ofList [ "Channel", box r.Channel; "RefGrp", box r.RefGrp ]))
                          Kind = ChartKind.Bar
                          XField = "Channel"
                          YFields = [ "RefGrp" ]
                          Title = Some(TextSource.Literal "GRPs by channel") }

                  // Phase 2577 — the chart's export pair: two Invokes of the conventional
                  // ids, each naming the chart's node and a slide-worthy scale. The
                  // performer is RenderExport (registered in buildSources); the gate is
                  // PermittingRuntime's per-name permit; a default-deny host refuses
                  // both before any rasterise.
                  Fuaran.stack
                      "showcase-chart-export"
                      { Defaults.stack<Msg> with
                          Orientation = Orientation.Horizontal
                          Children =
                              [ Fuaran.button
                                    "showcase-chart-copy"
                                    { Defaults.button<Msg> with
                                        Label = TextSource.Literal "Copy image"
                                        OnClick =
                                            Some(
                                                Action.Invoke(
                                                    RenderExport.CopyImageId,
                                                    [ ({ Addr = "node"
                                                         Value = "showcase-chart" }
                                                      : InvokeArg)
                                                      ({ Addr = "scale"; Value = "2" }: InvokeArg) ]
                                                )
                                            ) }
                                Fuaran.button
                                    "showcase-chart-save"
                                    { Defaults.button<Msg> with
                                        Label = TextSource.Literal "Save image"
                                        OnClick =
                                            Some(
                                                Action.Invoke(
                                                    RenderExport.SaveImageId,
                                                    [ ({ Addr = "node"
                                                         Value = "showcase-chart" }
                                                      : InvokeArg)
                                                      ({ Addr = "scale"; Value = "2" }: InvokeArg) ]
                                                )
                                            ) } ] }

                  // Table (static, non-bound)
                  Fuaran.table
                      "showcase-table"
                      { Defaults.table<Msg> with
                          Headers =
                              [ TextSource.Literal "Privacy tier"
                                TextSource.Literal "Description"
                                TextSource.Literal "Status" ]
                          Rows =
                              [ [ TextSource.Literal "Tier 0"
                                  TextSource.Literal "Plaintext federation"
                                  TextSource.Literal "Default" ]
                                [ TextSource.Literal "Tier 1"
                                  TextSource.Literal "HMAC pseudonymisation"
                                  TextSource.Literal "Available" ]
                                [ TextSource.Literal "Tier 2"
                                  TextSource.Literal "Homomorphic χ²"
                                  TextSource.Literal "Beta" ] ] }

                  // Map placeholder
                  let mapMarkers: MapMarker list =
                      [ { Latitude = 51.5074
                          Longitude = -0.1278
                          Label = TextSource.Literal "London" }
                        { Latitude = 40.7128
                          Longitude = -74.006
                          Label = TextSource.Literal "New York" } ]

                  Fuaran.map
                      "showcase-map"
                      { Defaults.map<Msg> with
                          Source = Binding.Static(Some mapMarkers)
                          CentreLatitude = 30.0
                          CentreLongitude = -30.0
                          Zoom = 3 } ] }

let private root (model: Model) : Node<Msg> =
    Fuaran.dashboard
        "demo-root"
        { Defaults.dashboard with
            Children = [ canonicalSection model; session3bShowcase model ] }

// ─── BindingSources construction ──────────────────────────────────────────
//
// The renderer consults `BindingSources` for `binding.query` / `binding.state`
// / `binding.filter`. We update it from the model each render so the
// queries see the live data.

let private buildSources (model: Model) : BindingResolver.BindingSources =
    let stateMap =
        Map.ofList
            [ "textFilter", box model.TextFilter
              "formText", box model.FormText
              "formChoice", box model.FormChoice
              "contributorPick", box model.ContributorPick
              "stepperIndex", box model.Step ]

    let queryMap =
        Map.ofList
            [ "totalRevenue", box { amount = 142_500.0; trendPct = 0.083 }
              "channelRows",
              box (
                  model.Channels
                  |> List.filter (fun c ->
                      model.TextFilter = ""
                      || c.Channel.ToLowerInvariant().Contains(model.TextFilter.ToLowerInvariant()))
              ) ]

    { BindingResolver.empty with
        QueryResults = queryMap
        State = stateMap
        I18n = Map.empty
        // Phase 2577 — the two render-export capabilities, registered by one
        // assignment: `render.copy-image` / `render.save-image` resolve through
        // RenderExport's own registry, so an out-of-space argument is refused
        // before any canvas is touched.
        CapabilityInvoker = RenderExport.invoker }

// ─── View — Render the Fuaran tree through the renderer ─────────────────────

// ─── Layout observer wired at boot ─────────────────
//
// Single instance constructed once; the MutationObserver inside
// auto-discovers every `[data-fuaran-node-id]` element the renderer
// emits and binds a ResizeObserver to each. Drag the viewport
// narrow enough to squeeze the Stack-in-SplitPanel section and an
// OverflowHorizontal flag will surface — verify via devtools:
//   > window.__fuarandemo_layout.Observe('split-panel-demo')
// or the AI tool surface (when wired to a Fuaran host with an AI
// runtime). For the demo we don't ship the inspector panel — the
// observer's behaviour is verifiable via the live observations.

let private layoutObserver: ILayoutObserver =
    BrowserLayoutObserver.create () :> ILayoutObserver

// Expose on `window.__fuarandemo_layout` so the demo can be probed
// from devtools without an AI runtime.
let private exposeForDevtools () : unit =
    Fable.Core.JsInterop.emitJsStatement layoutObserver "globalThis.__fuarandemo_layout = $0"

/// Phase 2577 — the demo's dispatch policy. The browser runtime is DENY-by-default
/// (Phase 782) and stays so; this permits exactly the two render-export ids BY
/// NAME, so the chart's "Copy image" / "Save image" pair dispatches and nothing
/// else gains a permit. A host rendering a DECODED tree writes its own allow-list
/// the same way, naming the capabilities it registered and no others.
type private PermittingRuntime(inner: Runtime.IFuaranRuntime) =
    interface Runtime.IFuaranRuntime with
        member _.Call(endpoint, onResult) = inner.Call(endpoint, onResult)
        member _.Notify(channel, payload) = inner.Notify(channel, payload)
        member _.Navigate(route) = inner.Navigate(route)
        member _.SetState(key, value) = inner.SetState(key, value)
        member _.InvokeAiTool(toolName, args) = inner.InvokeAiTool(toolName, args)
        member _.WriteToClipboard(text) = inner.WriteToClipboard(text)

        member _.ReadFileBody(file, encoding, onRead) =
            inner.ReadFileBody(file, encoding, onRead)

        member _.Warn(message) = inner.Warn(message)
        member _.LayoutObserver = inner.LayoutObserver
        member _.TryRenderCustom(m, c, p) = inner.TryRenderCustom(m, c, p)
        member _.TryGetCustomRenderer(m, c) = inner.TryGetCustomRenderer(m, c)

        member _.TryRenderCustomInScope(s, m, c, p) =
            inner.TryRenderCustomInScope(s, m, c, p)

        member _.TryGetCustomRendererInScope(s, m, c) =
            inner.TryGetCustomRendererInScope(s, m, c)

        member _.TryLoadGuest(guest) = inner.TryLoadGuest(guest)

        member _.CanDispatch(descriptor) =
            match descriptor with
            | Runtime.ActionDescriptor.Invoke id when id = RenderExport.CopyImageId || id = RenderExport.SaveImageId ->
                true
            | other -> inner.CanDispatch(other)

let private fuaranRuntime: Runtime.IFuaranRuntime =
    PermittingRuntime(BrowserRuntime.createWithLayoutObserver layoutObserver) :> Runtime.IFuaranRuntime

// The render context every redraw is drawn under: the demo's runtime, and the
// permissive egress posture. A HAND-AUTHORED tree, where the author is the trust
// boundary, so the permissive egress posture is correct and is reached BY NAME.
// A host rendering a DECODED tree must not copy this line. A value the module
// holds, not one built per render (`TreeMount.drawWith`).
let private configure (ctx: Render.RenderContext<Msg>) : Render.RenderContext<Msg> =
    { ctx with
        Runtime = fuaranRuntime
        Policy =
            { ctx.Policy with
                Egress = Sanitize.permissiveEgress } }

let view (model: Model) : TreeView<Msg> =
    let tree = root model
    let sources = buildSources model

    // Phase 90 — register the in-page introspection REPL over the live tree.
    // The host opt-in is read from THIS project's build (Phase 1532), not
    // hardcoded `true`: `debugOptIn` is the sample's own `FUARAN_DEBUG_GLOBAL`
    // symbol, which its `.fsproj` defines only outside a Release configuration.
    // The renderer requires the SAME symbol (or `DebugGlobal.enableDebugGlobal ()`)
    // in ITS compilation, which for a Fable build means passing
    // `--define FUARAN_DEBUG_GLOBAL` — symbols do not cross project boundaries.
    // With neither, `window.__fuaran` is undefined. Try it in DevTools:
    //   > __fuaran.getNodeState("revenue-metric")
    //   > __fuaran.getBindingValue("revenue-metric", "Source")
    //   > console.log(__fuaran.help())
    // No apply handler is wired (this demo's model is domain-shaped, not
    // a raw Node tree), so `__fuaran.apply(...)` returns the `unwired` envelope.
    DebugGlobal.register debugOptIn tree sources fuaranRuntime None

    TreeView.create sources tree

// ─── Boot ─────────────────────────────────────────────────────────────────

exposeForDevtools ()

// The demo's one effect kind: a console line, which answers nothing.
let private logKind: EffectKind =
    { Id = "demo.log"
      Shape = Fuaran.MVU.Shape.Signal
      Classes = Set.empty
      Determinism = Set.empty
      Answers = FirstParty
      Replies = [] }

let private interpreter: Interpreter<Msg, Effect, NoResource> =
    Interpreter.create
        [ logKind ]
        (fun (LogFilesSelected files) ->
            { Invocation =
                { Kind = logKind.Id
                  Args = None
                  Destination = Destination.Local }
              Perform =
                fun _ -> Performance.Signal(fun () -> Browser.Dom.console.info ("[demo] files selected:", box files)) })
        (fun _ NoResource -> failwith "the demo holds no resources")

let private app: Component<unit, Model, Msg, Effect, NoResource, TreeView<Msg>> =
    Component.plain init update (fun _ -> Map.empty) view

Live.treesWith configure "fuaran-demo-root" Attach.Fresh (Fuaran.MVU.Browser.Live.host ignore) app interpreter ()
|> ignore
