module Fuaran.UI.Defaults

// ============================================================================
//  Fuaran — typed Defaults.X records (§4b amendment lines 471–491, §4d line 712)
//
//  Every spec record ships a typed `Defaults.X` value. F# authors use
//  `{ Defaults.metric with Label = ... }`. AI emits only fields that differ from
//  default; the renderer (session 3+) re-applies defaults during JSON ingest.
//
//  Session 2 seed covers the seven shapes needed for the §4c lines 504–542
//  authoring example (dashboard / metric / grid / markdown / button / callout /
//  progress) plus the supporting state-behaviour / style / column defaults the
//  seed components touch. Layouts other than Dashboard get defaults too — the
//  seven LayoutKind cases all need a Defaults.X for parity.
// ============================================================================

open Fuaran.UI.Types

// ─── Cross-cutting defaults (referenced from every component) ───────────────

/// The identity style. Phase 2039 — the generated `Generated.defaultSemanticStyle`,
/// whose `Direction` is `Auto` (Phase 1472 — this value declares no direction of
/// its own, so the bidirectional algorithm resolves it from its own characters
/// exactly as it did before the slot existed; omitted on the wire).
let style: SemanticStyle = Generated.defaultSemanticStyle

let stateBehaviour<'Msg> : StateBehaviour<'Msg> =
    Generated.defaultStateBehaviour<'Msg>

let private emptyLiteral: TextSource = TextSource.Literal ""

/// Sentinel `Binding.Query` name the resolver returns `NotResolved` for.
/// Consumers MUST NOT register a query under this name in
/// `BindingSources.QueryResults`; the double-underscore + repo-namespaced
/// shape makes a real collision effectively impossible. Encodes
/// "`Source =` is mandatory at runtime but the author hasn't overridden
/// the default yet" in the existing §4b DU shape — the renderer reads
/// `NotResolved` and substitutes the `OnLoading` slot rather than
/// silently formatting `Unchecked.defaultof<'T>` (which would render a
/// missing-source Metric as `0`).
[<Literal>]
let NotProvidedSentinel = "__fuaran_not_provided__"

// Sentinel default `Binding<'T>` for spec records whose source is mandatory
// at runtime but must have a placeholder at default-construction time.
// Encoded as a `Binding.Query` against `NotProvidedSentinel`; the resolver
// short-circuits on that name to `NotResolved`, and even without the
// short-circuit `Query` semantics return `NotResolved` for unregistered
// names. The accessor returns `Unchecked.defaultof<'T>` but is never
// invoked under the sentinel path.
let private noBinding<'T> : Binding<'T> =
    Binding.Query(NotProvidedSentinel, (fun _ -> Unchecked.defaultof<'T>), None)

// ─── Local binding default ───────────────────────────────────────────────────
//
// `localBinding` is the `Binding.Local` stub authors / smart-ctors use as a
// starting point (positional since the swap — the `LocalBinding<'T>` record is
// retired). Like `noBinding<'T>`, the initialFrom is the `NotProvidedSentinel`
// query — authors override via `binding.local`. The identity-error `parse`
// represents the "must-be-overridden" state PreEmitValidate FUARAN042 catches
// if it reaches the wire.

#nowarn "3261"

let localBinding<'T> : Binding<'T> =
    Binding.Local(
        LocalFlushTrigger.OnBlur,
        (fun (v: 'T) -> string (box v)),
        noBinding<'T>,
        // Non-null sentinel string — F# 10 nullness disallows `box ()` here
        // because the boxed unit value is `null`. The renderer never
        // dispatches this sentinel (validator FUARAN042 rejects a Local
        // binding without Format/Parse, and the renderer only dispatches
        // through `onCommit` after `parse` succeeds, which the defaulted
        // `parse` can never do).
        Some(fun _ -> box "__fuaran_local_no_commit__"),
        (fun _ -> Error "no Parse function supplied to Binding.Local"),
        // Fuaran-UI Phase 1538 — the stub declares NEITHER a codec nor a commit
        // target. Both are deliberate omissions rather than defaults: a codec
        // the author did not ask for would silently reformat the buffer, and a
        // commit key invented here would write somewhere nobody named.
        None,
        None
    )

#warnon "3261"

// ─── Layout defaults ────────────────────────────────────────────────────────

/// Phase 2055 — the `Box` seed: a vertical flex group, no heading, no children,
/// no print break. The one place a `BoxSpec` field gets its default, so every
/// `Box` the convenience constructors build — and every one an author builds with
/// `{ Defaults.box with Layout = …; Role = … }` — picks up a new field from here.
/// (Defined after the last use of the `box` operator in this module, which this
/// name shadows from here on.)
let box<'Msg> : BoxSpec<'Msg> =
    { Layout = BoxLayout.Flex(Orientation.Vertical, false, Option.None)
      Role = BoxRole.Group
      Heading = Option.None
      Children = []
      KeepTogether = false
      BreakBefore = false
      ThemeScope = Option.None
      KeyBindings = [] }

/// Phase 3159 — default `DividerSpec`: unlabelled horizontal rule.
let divider: DividerSpec =
    { Label = Option.None
      Orientation = Orientation.Horizontal }

// The retired-kind convenience records are obsolete (Phase 2055); their seeds
// stay, and name the type, so the warning is scoped off for exactly them.
#nowarn "44"

let dashboard<'Msg> : DashboardSpec<'Msg> = { Children = [] }

let stack<'Msg> : StackSpec<'Msg> =
    { Orientation = Orientation.Vertical
      Children = []
      Wrap = false }

let gridLayout<'Msg> : GridLayoutSpec<'Msg> =
    { Cols = 12
      Children = []
      // Typed-escape additive — `None` preserves the
      // `repeat({Cols}, 1fr)` emission shape byte-identical.
      // Authors who need irregular column sizing reach for
      // `Fuaran.gridLayoutTemplated` (which pre-populates this field) or
      // record-with the spec directly.
      TemplateColumns = Option.None }

/// Phase 1082 — column-fill. `3` rather than `gridLayout`'s `12`: the grid
/// default is a twelve-slot TRACK model an author subdivides, while a masonry
/// column is a real column of content, and three is the count a picture wall
/// actually wants. A default of 12 would render 12 near-empty ribbons.
let masonryLayout<'Msg> : MasonryLayoutSpec<'Msg> = { Cols = 3; Children = [] }

let splitPanel<'Msg> : SplitPanelSpec<'Msg> =
    { Weight = 0.5
      Children = []
      WeightStateKey = Option.None
      CollapsedStateKey = Option.None
      MinWeight = Option.None
      MaxWeight = Option.None }

let tabs<'Msg> : TabsSpec<'Msg> =
    // `OnSelect = None` (Phase 426): the declarative floor — a State/Filter-bound
    // `ActiveIndex` gets the clicked index written back by the renderer; the
    // static default renders but never switches (same dead behaviour as the
    // pre-426 no-op closure, minus the sentinel on the wire).
    { Children = []
      ActiveIndex = Binding.Static(Some 0)
      OnSelect = Option.None
      TabHeaders = Option.None
      TabTags = Option.None
      ActiveTag = Option.None
      OnSelectTag = Option.None
      Orientation = Orientation.Horizontal }

/// Empty header — Literal "" label, no icon, no
/// disabled binding. Pair with `Fuaran.tabsTagged` or the with-syntax record
/// update to populate per-tab labels.
let tabHeader: TabHeader =
    { Label = emptyLiteral
      Icon = Option.None
      Disabled = Option.None }

let card<'Msg> : CardSpec<'Msg> = { Heading = Option.None; Children = [] }

#warnon "44"

let stepper<'Msg> : StepperSpec<'Msg> =
    // `OnSelect = None` since the swap (the generated record's handler is an
    // option) — ≡ the old no-op `Action.Chain []` closure: steps render and
    // active styling tracks `ActiveStep`, no dispatch on click.
    { ActiveStep = Binding.Static(Some 0)
      Children = []
      OnSelect = Option.None }

let summaryList<'Msg> : SummaryListSpec<'Msg> =
    { Heading = Option.None; Children = [] }

let disclosure<'Msg> : DisclosureSpec<'Msg> =
    // `OnToggle = None` (Phase 426): the write-back default — a State/Filter-bound
    // `Open` gets the new open value written back by the renderer.
    { Heading = emptyLiteral
      Open = Binding.Static(Some false)
      OnToggle = Option.None
      Children = []
      DefaultOpen = false }

let modal<'Msg> : ModalSpec<'Msg> =
    // `OnDismiss = None` (Phase 426): the write-back default — a State/Filter-bound
    // `Open` gets `false` written back on dismiss.
    // Phase 1119: `Modality = Modal` IS the wire identity — the member is omitted
    // at this value, so the default spec and every pre-1119 modal document encode
    // to the same bytes. `Anchor = None` for the same reason: a blocking dialog
    // has nothing to anchor to.
    { Open = Binding.Static(Some false)
      Heading = Option.None
      Dismissable = true
      Children = []
      OnDismiss = Option.None
      Modality = ModalityKind.Modal
      Anchor = Option.None }

let scrollArea<'Msg> : ScrollAreaSpec<'Msg> =
    { Orientation = ScrollOrientation.Vertical
      Children = []
      MaxHeight = Option.None
      MaxWidth = Option.None
      FollowEnd = false }

// ─── Display defaults ───────────────────────────────────────────────────────

let heading: HeadingSpec = { Level = 2; Text = emptyLiteral }

let labelValueRow: LabelValueRowSpec =
    { Label = emptyLiteral
      Value = noBinding<float>
      Format = CellFormat.None
      Help = Option.None }

let fact: FactSpec =
    { Label = emptyLiteral
      Value = emptyLiteral
      Icon = Option.None
      Help = Option.None
      Reference = Option.None }

let markdown: MarkdownSpec = { Citations = []; Text = emptyLiteral }

/// Phase 2536 — plain running text: the words as written, never parsed.
let text: TextSpec = { Text = emptyLiteral }

let metric: MetricSpec =
    { Label = emptyLiteral
      Value = noBinding<float>
      Format = CellFormat.None
      Trend = Option.None
      TrendFormat = Option.None
      TrendPolarity = TrendPolarity.HigherIsBetter
      Comparisons = []
      Icon = Option.None
      Subtext = Option.None }

let badge: BadgeSpec = { Label = emptyLiteral }

/// Phase 2055 — the standalone icon seed: a decorative (`Label = None` →
/// `aria-hidden`) medium icon in the default tone. `Icon` names the glyph and
/// is the field every author sets.
let icon: IconSpec =
    { Icon = ""
      Size = IconSize.Medium
      Label = Option.None }

let link: LinkSpec =
    { Href = noBinding<string>
      Label = emptyLiteral
      Rel = Option.None
      Target = Option.None
      Download = false
      Protection = Option.None }

let image: ImageSpec =
    { Src = noBinding<string>
      Alt = emptyLiteral
      Variant = ImageVariant.Default
      // Phase 1077 — all three presentation slots default to today's
      // behaviour, so `Defaults.image` is the pre-phase image exactly.
      Fit = ImageFit.Natural
      AspectRatio = ImageAspect.Natural
      Loading = ImageLoading.Eager
      // Phase 1080 — no alternate sources. The empty list is the identity here
      // in the strongest sense: an image with no candidates is served from
      // `Src` alone, which is what every image did before the slot existed.
      SrcSet = []
      // Phase 1079 — not expandable. `false` is the identity in the same sense
      // the empty candidate list is: an image that declares no expansion
      // renders exactly the `<img>` every image rendered before the slot
      // existed, with no anchor around it.
      Expandable = false
      // Phase 1078 — no caption is the pre-phase image, and `None` is the only
      // honest default: a caption is content, and inventing one is not a
      // default but a fabrication.
      Caption = None }

/// Phase 1076 — the default media surface. `Controls = true` is the one value
/// here that is a POSITION rather than an identity: a `<video>` with no
/// transport cannot be paused or muted by a keyboard user, so the accessible
/// setting is what an author gets without asking, and turning it off is the
/// deviation. `Kind` defaults to `Video` with autoplay off and no poster —
/// autoplay is never a default on any surface, which is the whole of that
/// slot's design. `Label` is `emptyLiteral` for the same reason `image`'s `Alt`
/// is: `Defaults` never invents content, and the empty label is what the
/// pre-emit validator refuses (unlike an image, media has no decorative case,
/// so an empty label here is always a defect rather than sometimes a
/// declaration).
let media: MediaSpec =
    { Controls = true
      Kind = MediaKind.Video(false, None)
      Label = emptyLiteral
      Loop = false
      Src = noBinding<string>
      // Phase 1110 — both new slots default to ABSENT, and neither invents
      // content: `Defaults` cannot know what a recording says. An empty track
      // list and no transcript are the honest starting point, and they are also
      // the wire's identity for both fields, so a default-constructed media node
      // encodes to exactly the bytes it encoded to before this phase.
      Tracks = []
      Transcript = None }

/// Phase 1111 — the sandboxed third-party embed. `Permissions` is EMPTY, which
/// is total denial: the default-constructed embed grants the framed document
/// nothing at all, and every relaxation is something a caller adds by name.
/// `Title` is `emptyLiteral` on `media`'s rule — `Defaults` never invents
/// content, and the empty title is exactly what FUARAN115 refuses, so a caller
/// who never set one is told rather than shipped a frame announced as "frame".
/// `AspectRatio` is `Natural`, the wire identity, meaning the host reserves no
/// box for the frame.
let embed: EmbedSpec =
    { AspectRatio = ImageAspect.Natural
      Permissions = []
      Src = Option.None
      SrcDoc = Option.None
      Title = emptyLiteral }

let list: ListSpec = { Items = []; Ordered = false }

/// Phase 1120 — the empty tree. No rows, and neither State key named: a tree
/// authored from this default renders an empty hierarchy with no reader-driven
/// behaviour, which is the honest starting point. Naming a key here would give
/// every default-constructed tree a claim on a State slot its author never
/// chose.
let tree: TreeSpec<'Msg> =
    { ExpandedStateKey = None
      Items = []
      OnSelect = None
      SelectionStateKey = None }

/// Phase 1120 — one row. `Label` is the empty literal FUARAN127 refuses, on
/// `Defaults.media`'s pattern exactly: the record has to be constructible before
/// it can be filled in, and the pre-emit gate is what makes the unfilled case a
/// defect rather than a silent one.
let treeItem: TreeItem =
    { Children = []
      Icon = None
      Id = ""
      Label = emptyLiteral }

let toast: ToastSpec =
    { Message = emptyLiteral
      Open = Binding.Static(Some false)
      Dismissable = true }

let codeBlock: CodeBlockSpec =
    { Code = ""
      Language = "text"
      LineNumbers = false
      HighlightLines = []
      Copyable = true }

let math: MathSpec =
    { Source = ""
      Display = MathDisplay.Block }

let sparkline: SparklineSpec = { Source = noBinding<float list> }

/// An all-inherited draw style — every field `None`, so a shape emits `{}` and
/// inherits the renderer's defaults (Phase 524).
/// Phase 2039 — the generated `Generated.defaultDrawStyle`.
let drawStyle: DrawStyle = Generated.defaultDrawStyle

/// Phase 3076 — a minimal `DrawingAxisBinding` targeting `stateKey` with every
/// optional parameter omitted (default sensitivity 1.0, unbounded drag/pan or
/// `[0.25, 4.0]` zoom, default initial 0.0 / 1.0).
let drawingAxisBinding (stateKey: string) : DrawingAxisBinding =
    { StateKey = stateKey
      Initial = Option.None
      Min = Option.None
      Max = Option.None
      Sensitivity = Option.None
      Step = Option.None }

/// Phase 3077 — bounded ceiling on `DrawingSpec.Handles` (charter §2.3, R9).
let maxDrawingHandles: int = 64

/// Phase 3077 — a minimal `DrawingHandle` with `id` and `label`; callers
/// populate at least one of `XStateKey` or `YStateKey` and optional baselines,
/// bounds, `Step`, and `HitRadius`.
let drawingHandle (id: string) (label: TextSource) : DrawingHandle =
    { Id = id
      Label = label
      XStateKey = Option.None
      YStateKey = Option.None
      X = Option.None
      Y = Option.None
      XBounds = Option.None
      YBounds = Option.None
      XScale = Option.None
      YScale = Option.None
      Step = Option.None
      HitRadius = Option.None }

/// Phase 3076 — an empty `DrawingManipulation` record; callers populate at
/// least one channel (`X`, `Y`, `PanX`, `PanY`, `Zoom`) before attaching.
let drawingManipulation: DrawingManipulation = Generated.defaultDrawingManipulation

/// An empty drawing over a unit-square viewBox (Phase 524). Authors set
/// `ViewBox` + `Shapes`; a chart lowering (Phase 526) produces both.
let drawing: DrawingSpec =
    { ViewBox =
        { MinX = 0.0
          MinY = 0.0
          Width = 100.0
          Height = 100.0 }
      Shapes = []
      Style = drawStyle
      Title = Option.None
      Description = Option.None
      Handles = []
      Manipulation = Option.None }

let skeleton: SkeletonSpec = { Rows = 3 }

let callout<'Msg> : CalloutSpec<'Msg> =
    { Heading = Option.None
      Body = emptyLiteral
      Icon = Option.None
      Dismissable = false
      OnDismiss = Option.None }

let progress: ProgressSpec =
    { Fraction = Binding.Static(Some 0.0)
      Label = Option.None
      Caveat = Option.None
      Indeterminate = false }

// ─── Input defaults ─────────────────────────────────────────────────────────

/// Phase 3341 (D118) — zero `ButtonMenuItem` seed (`Disabled = false`,
/// `Tone = ToneVariant.Default`, both omitted on the wire).
let buttonMenuItem<'Msg> : ButtonMenuItem<'Msg> =
    { Action = Action.Chain []
      Disabled = false
      Icon = Option.None
      Label = emptyLiteral
      Tone = ToneVariant.Default }

let button<'Msg> : ButtonSpec<'Msg> =
    { Label = emptyLiteral
      OnClick = Some(Action.Chain [])
      Icon = Option.None
      Tooltip = Option.None
      Disabled = Option.None
      Affordance = Option.None
      Menu = [] }

/// Phase 2538 (D104) — standalone boolean toggle outside `Form` / `Filters`.
/// `OnChange = None` arms the renderer's `State` / `Filter` write-back default;
/// `Appearance = ToggleAppearance.Switch` omits on the wire.
let toggle<'Msg> : ToggleSpec<'Msg> =
    { Label = emptyLiteral
      Value = Binding.Static(Some false)
      OnChange = Option.None
      Disabled = Option.None
      Appearance = ToggleAppearance.Switch
      Affordance = Option.None }

let select<'Msg> : SelectSpec<'Msg> =
    // `OnChange = None` (Phase 426): the write-back default — a State/Filter-bound
    // `Value` gets the chosen option written back by the renderer.
    { Label = emptyLiteral
      Source = Binding.Static(Some [])
      // Phase 1962 — a single-select CARRIES `value`; "no selection" is the
      // empty `Static`, not an absent binding. A multi-select carries `values`
      // and no `value` (`Fuaran.multiSelect` clears it).
      Value = Some(Binding.Static None)
      OnChange = Option.None
      Placeholder = Option.None
      Disabled = Option.None
      // Phase 291: single-select by default — Multiple/Values/OnChangeMulti
      // omitted on the wire so every existing Select fixture stays byte-identical.
      // Phase 2413: `Multiple` is omit-at-default, so `false` is the absent member.
      Multiple = false
      Values = Option.None
      OnChangeMulti = Option.None
      // Phase 2517 — no declared affordance: the node is still operable through
      // what `Operability.derive` reads off its name, label and options.
      Affordance = Option.None
      // Phase 2571 — no option groups: the options render as one flat list, and
      // the member is omitted on the wire (absent and `[]` are one fact).
      Groups = [] }

let form<'Msg> : FormSpec<'Msg> =
    { Fields = []
      OnSubmit = Action.Chain []
      SubmitLabel = TextSource.Literal "Submit"
      Disabled = Option.None }

let formField<'Msg> : FormField<'Msg> =
    // Handler-free `Text` kind (Phase 426): the write-back default — a
    // State/Filter-bound `value` gets the typed string written back.
    { Id = ""
      Label = emptyLiteral
      Kind = FormFieldKind.Text(Some(FieldValue.ofText (Binding.Static(Some ""))), Option.None)
      Required = false
      Help = Option.None
      // Phase 864 — an unconstrained field. `required` is the pre-existing
      // degenerate rule and stays above; everything else a field may demand of
      // its value lives in `Rule`, and the default is to demand nothing.
      Rule = Option.None
      Affordance = Option.None
      Disabled = Option.None }

/// Phase 2517 — the affordance that declares nothing beyond what the node
/// already says: `{}` on the wire. Copy-update it (`{ Defaults.affordance with
/// Patterns = [ … ] }`) to declare phrasings, aliases or the opt-out.
let affordance: Affordance =
    { Patterns = []
      ReadPatterns = []
      Aliases = []
      Description = Option.None
      Clearable = false
      NeverControllable = false }

/// `NumberFieldConstraints` default — all three bounds absent.
/// Authors who want the canonical `FormFieldKind.Number` shape (no bounds)
/// don't have to write the record; the `FormFieldKind.rangedNumber` /
/// `numberStepped` smart-ctors layer the trio in.
let numberFieldConstraints: NumberFieldConstraints =
    { Min = Option.None
      Max = Option.None
      Step = Option.None }

/// `DateFieldConstraints` default — all bounds absent (Phase 288). The
/// `FormFieldKind.dateTime` smart-ctor layers them in when an author supplies
/// min/max/step.
let dateFieldConstraints: DateFieldConstraints =
    { Min = Option.None
      Max = Option.None
      Step = Option.None }

let filter<'Msg> : FilterSpec<'Msg> =
    { Name = ""
      Label = emptyLiteral
      Kind = FormFieldKind.Text(Some(FieldValue.ofText (Binding.Static(Some ""))), Option.None)
      Disabled = Option.None }

let fileUpload<'Msg> : FileUploadSpec<'Msg> =
    { Label = emptyLiteral
      Accept = []
      Multiple = false
      // Phase 1646 — `None`, not a `Some`-wrapped empty chain. The old default
      // put a handler that consumes nothing onto every upload built from it, and
      // FUARAN121 (`OnSelect.IsNone && (DropTarget || AcceptPaste)`) therefore
      // could not fire on the shape it exists for:
      // `{ Defaults.fileUpload with DropTarget = true }` is exactly the fake
      // affordance the rule describes — a file that vanishes on release with no
      // user-agent feedback of any kind — and it passed silently.
      //
      // WHY THE DEFAULT MOVED RATHER THAN THE RULE. The bundle offered the other
      // repair, teaching FUARAN121 to read an empty `Action.Chain` as absent, and
      // it is not implementable: `OnSelect` is a CLOSURE
      // (`FileSelection list -> Action<'Msg>`), so the only way to learn what it
      // returns is to call host code from inside a validator. A rule cannot ask
      // that question, and one that could would still be answering it for one
      // sample selection.
      //
      // The wire is untouched at the DEFAULT — a `None` omits `onSelect` where a
      // `Some` wrote the `"<closure>"` sentinel, and every corpus fixture on this
      // kind sets the slot explicitly — but a tree built from this default and
      // then encoded does lose that key. That is the point: the sentinel was
      // recording a handler that did nothing.
      OnSelect = Option.None
      Disabled = Option.None
      // Phase 1115 — both gestures OFF by default, which is the wire identity:
      // a default upload encodes to exactly the bytes it always did, and the
      // shortest document is the plain picker. Turning a gesture on is the
      // thing an emitter has to ask for.
      AcceptPaste = false
      DropTarget = false
      // Phase 1116 — `None`, which is the ordinary picker and the wire identity:
      // a default upload still encodes to exactly the bytes it always did.
      // Deliberately not a "no device" case of the enum — an upload that names
      // no capture device is asking for the picker, which is a different
      // statement from asking for a device and being unable to say which.
      Capture = Option.None
      // Phase 1117 — `None`, which is the pre-1117 control and the wire
      // identity: a default upload still encodes to exactly the bytes it always
      // did, and the shortest document is the one whose selection never leaves
      // the client. Naming a destination is the thing an emitter has to ask for.
      Destination = Option.None
      // Phase 1548 — both ceilings undeclared, which is the wire identity and
      // the pre-1548 control: the document states no limit, and whatever the
      // host already enforces is the only bound there is. Declaring one is the
      // thing an emitter has to ask for, and it is the only way the limit
      // becomes visible to the gate, to the renderer and to every other host.
      MaxBytes = Option.None
      MaxFiles = Option.None }

// ─── Visualisation defaults ─────────────────────────────────────────────────

let chart<'Msg> : ChartSpec<'Msg> =
    { Source = noBinding<Row seq>
      Kind = ChartKind.Line
      XField = ""
      YFields = []
      Title = Option.None
      ValueFormat = Option.None
      XTitle = Option.None
      YTitle = Option.None
      Subtitle = Option.None
      LegendPosition = Option.None
      DataLabels = Option.None
      XScale = Option.None
      Annotations = Option.None
      Scale = Option.None
      WithheldField = Option.None
      Interval = Option.None
      SizeField = Option.None
      SortBy = Option.None
      PathField = Option.None
      Orientation = Orientation.Vertical
      FacetField = Option.None
      Exportable = false
      Series = Option.None
      Normalized = false
      Y2Title = Option.None
      Y2Format = Option.None
      FactField = Option.None
      YScale = Option.None
      Y2Scale = Option.None
      Curve = Option.None
      Markers = false
      InnerRadius = Option.None
      CentreLabel = Option.None
      BinEndField = Option.None
      ViewportStateKey = Option.None
      BrushStateKey = Option.None
      ShowNavigator = false
      Handles = []
      OutlierField = Option.None
      GroupField = Option.None
      Regions = []
      Series2 = Option.None
      Stages = Option.None
      FunnelBase = Option.None
      Steps = Option.None
      MoverThreshold = Option.None
      RowField = Option.None
      ColumnField = Option.None
      Inertia = Option.None
      OnPointClick = Option.None
      Stacked = false }

/// Phase 3126 — one series of a chart's `Series`: `field`, drawn as the chart's
/// own kind against the left axis.
let chartSeries (field: string) : ChartSeriesSpec =
    { Field = field
      Label = Option.None
      Kind = Option.None
      Axis = Option.None
      StackGroup = Option.None
      Interval = Option.None
      Role = Option.None
      FactField = Option.None }

let table<'Msg> : TableSpec<'Msg> =
    { Headers = []
      Rows = []
      OnRowClick = Option.None
      // Phase 801 — sort intent is opt-in; absent is absent on the wire.
      Sortable = Option.None
      DefaultSort = Option.None
      // Phase 2592 — likewise a citation.
      Citations = []
      // Phase 2549 (D105) — opt-in per-row action buttons; None omits the wire member.
      RowAction = Option.None }

let map<'Msg> : MapSpec<'Msg> =
    { Source = noBinding<MapMarker list>
      CentreLatitude = 0.0
      CentreLongitude = 0.0
      Zoom = 4
      OnMarkerClick = Option.None }

/// Typed author-facing default for `Fuaran.grid<'row,'Msg>`. The author writes
/// `{ Defaults.grid<MyRow,Msg> with Source = ...; RowKey = ...; Columns = ... }`.
/// Smart-ctor `Fuaran.grid` boxes into the tree-level `GridSpec<'Msg>`.
let grid<'row, 'Msg> : GridSpecOf<'row, 'Msg> =
    { Source = noBinding<'row seq>
      RowKey = (fun _ -> "")
      Columns = []
      OnRowClick = Option.None
      Editable = false
      // Phases 861 / 862 / 863 — the declarative grid-behaviour slots. All
      // absent by default: the pre-861 wire, byte-for-byte.
      SortStateKey = Option.None
      DefaultSort = Option.None
      PageSize = Option.None
      PageStateKey = Option.None
      EditStateKey = Option.None
      EditOpKey = Option.None
      // Phase 1473 — the print-break declarations. Both off by default: the
      // pre-1473 wire, byte-for-byte, and a screen rendering that is unchanged.
      KeepRowsTogether = false
      RepeatHeader = false
      // Phase 1123 — the cross-container transfer pair. Both absent by default,
      // so a grid built from this default exchanges rows with nothing and emits
      // the bytes and the DOM it always did.
      TransferOutKey = Option.None
      TransferInKey = Option.None
      // Phase 1125 — no export affordance by default: a grid is a rendering
      // until the document says its rows are the reader's to take.
      Exportable = false
      // Phase 1892 — no row window and no declared total by default: the grid
      // presents every row it resolves, the pre-1892 behaviour byte-for-byte.
      WindowStateKey = Option.None
      RowTotal = Option.None
      // Phase 934 (surfaced here by Phase 1646) — no row reorder by default,
      // matching `Editable` beside it: the pre-934 wire, byte-for-byte.
      Reorderable = false
      // Phase 425 (surfaced here by Phase 1646) — no declared key field by
      // default, which is what every grid built from this default already
      // emitted, `Fuaran.grid` having pinned the slot off until now.
      RowKeyField = Option.None
      // Phase 3340 (D117) — flat grid by default: neither hierarchical parent
      // pointer nor disclosure state key is declared, so pre-3340 wire and DOM
      // emissions stay byte-identical.
      ParentKeyField = Option.None
      ExpandedStateKey = Option.None }

/// Phase 2055 — the tree-level (erased) `DataGrid` seed, which a constructor
/// that builds the wire record directly copies:
/// `{ Defaults.dataGrid with Source = …; Columns = … }`. Every slot is absent or
/// off, matching the typed `grid` default above field for field; `RowKey` is
/// the closure override (`None` here, where the typed seed must hold a closure)
/// and `StaticRows` is the static-table payload the typed facade does not carry.
let dataGrid<'Msg> : DataGridSpec<'Msg> =
    { Source = noBinding<Map<string, obj> seq>
      RowKey = Option.None
      RowKeyField = Option.None
      Columns = []
      OnRowClick = Option.None
      Editable = false
      SortStateKey = Option.None
      DefaultSort = Option.None
      PageSize = Option.None
      PageStateKey = Option.None
      EditStateKey = Option.None
      EditOpKey = Option.None
      KeepRowsTogether = false
      RepeatHeader = false
      TransferOutKey = Option.None
      TransferInKey = Option.None
      Exportable = false
      WindowStateKey = Option.None
      RowTotal = Option.None
      Reorderable = false
      StaticRows = Option.None
      ParentKeyField = Option.None
      ExpandedStateKey = Option.None }

let column<'Msg> : Column<'Msg> =
    { Label = ""
      Value = (fun _ -> CellValue.Empty)
      Format = CellFormat.None
      Kind = CellKind.Text
      Width = ColumnWidth.Auto
      // Phases 861 / 863 — both narrowing flags inherit by default.
      Sortable = Option.None
      Editable = Option.None }

/// Phase 2055 — the tree-level (erased) column seed:
/// `{ Defaults.columnErased with Label = …; Field = Some … }`. `Value` is the
/// closure override and `Field` the declarative key; both are absent here, so an
/// author names whichever the column reads.
let columnErased<'Msg> : ColumnErased<'Msg> =
    { Label = ""
      Value = Option.None
      Field = Option.None
      Sortable = Option.None
      Editable = Option.None
      Format = CellFormat.None
      Kind = CellKindErased.Text
      Width = ColumnWidth.Auto }

/// Phase 3363 — zero `ButtonGroupItem` / `RowButton` seed with all optional
/// row-field predicates unset (`None`).
let buttonGroupItem<'Msg> : ButtonGroupItem<'Msg> =
    { Label = TextSource.Literal ""
      OnClick = Option.None
      WhenField = Option.None
      WhenEquals = Option.None
      DisabledField = Option.None
      LabelField = Option.None }

/// Phase 3363 — alias of `buttonGroupItem` for `RowButton` authoring.
let rowButton<'Msg> : RowButton<'Msg> = buttonGroupItem<'Msg>

// ─── Custom — bounded-escape defaults ────────────────────────────────────────
//
// `NodeKind.Custom` carries optional `contentHash` (`None` =
// opt-out) + `exposedNodeIds` (`[]` = renderer doesn't introspect interior
// elements). The smart-ctor `Fuaran.custom` populates these from the
// arguments the author supplies; this default-record is here for
// completeness — authors who construct `NodeKind.Custom`
// directly can write `Custom("mod", "comp", props, Defaults.customContentHash,
// Defaults.customExposedNodeIds)`.

let customContentHash: ContentHash option = Option.None

let customExposedNodeIds: NodeId list = []

/// The zero `PropDecl` (Phase 1107): an unnamed, optional, any-JSON prop
/// declaring no inner wire format. Authored as
/// `{ Defaults.propDecl with Name = "points"; Type = PropType.PString }` per the
/// Phase-1106 construction convention, so the next additive field on the prop
/// schema costs no edit at any authoring site — which is what made the
/// payload-language annotation affordable in the first place.
let propDecl: PropDecl =
    { Name = ""
      Type = PropType.PJson
      Required = false
      PayloadLanguage = Option.None }

// ─── ErrorBoundary defaults ───────────────────────────────────────────────────
//
// `ErrorBoundary` is the AI-emittable shape for "if this subtree breaks,
// render this other thing instead". The default fallback is a labelled
// Skeleton placeholder so authors who start from `Defaults.errorBoundary`
// see a recognisable graceful-degradation surface even before they author
// their own fallback. The child defaults to the same Skeleton — authors
// must override at least `Child` (or both fields) to author a useful
// boundary; an unspecified child is structurally a no-op.

let private errorBoundaryPlaceholder<'Msg> : Node<'Msg> =
    // `State = None` / `Style = None` since the swap — the canonical empty /
    // default envelope shape (the encoder omitted the old empty records).
    { Id = "fuaran-error-boundary-placeholder"
      Kind = NodeKind.Skeleton({ Rows = 1 })
      State = Option.None
      Style = Option.None
      Accessibility = Option.None
      Motion = Option.None
      Fallback = None
      ExtraAttributes = Option.None
      KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
      Tooltip = Option.None
      Visible = Option.None }

let errorBoundary<'Msg> : ErrorBoundarySpec<'Msg> =
    { Child = errorBoundaryPlaceholder<'Msg>
      Fallback = errorBoundaryPlaceholder<'Msg> }

// `Switch` (Phase 392) defaults to an empty case list, a placeholder default
// child, and an empty state key — so a `{ Defaults.switch with StateKey = …;
// Cases = … }` authoring shape compiles mid-edit. Authors must set `StateKey`
// and at least one case for a useful switch; the empty-cases default renders
// only the `Default` child (a valid degenerate). FUARAN082 flags duplicate
// match values at validate time.
let switch<'Msg> : SwitchSpec<'Msg> =
    // Phase 768 — the default selector is the empty-key State form, so the
    // FUARAN083 "ungrounded switch" validator still fires on an unedited default.
    // Phase 1122 — `AutoAdvanceMs = None`: the default switch does not advance.
    // `None` is the only spelling of "no timer", so an unedited default is
    // exactly the pre-1122 switch in the type, on the wire and on the screen.
    { On = Binding.State("", None)
      Cases = []
      Default = errorBoundaryPlaceholder<'Msg>
      AutoAdvanceMs = None }

// ─── Fragment defaults ─────────────────────────────────────────────────────────
//
// `FragmentDecl` defaults to an empty-named decl wrapping a single-row
// Skeleton placeholder body. Authors must override `Name` (FUARAN056
// catches an empty name at validate time) and almost always `Body` —
// the placeholder is here so a `{ Defaults.fragmentDecl with Name = ... }`
// authoring shape compiles even mid-edit. `FragmentRef` defaults to an
// empty `Name` for the same reason; FUARAN057 catches the unresolved
// reference at validate time.

let private fragmentPlaceholder<'Msg> : Node<'Msg> =
    { Id = "fuaran-fragment-placeholder"
      Kind = NodeKind.Skeleton({ Rows = 1 })
      State = Option.None
      Style = Option.None
      Accessibility = Option.None
      Motion = Option.None
      Fallback = None
      ExtraAttributes = Option.None
      KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
      Tooltip = Option.None
      Visible = Option.None }

let fragmentDecl<'Msg> : FragmentDeclSpec<'Msg> =
    // Phase 1670 — the degenerate shape is now the field's own OMIT-AT-DEFAULT
    // value rather than a `None` standing in for it, so the wire form and the
    // host form say the same thing: an empty hole list and a pure-deterministic
    // effect, both omitted on encode.
    { Name = ""
      Body = fragmentPlaceholder<'Msg>
      Holes = []
      Effect = EffectClass.pureDeterministic }

let fragmentRef<'Msg> : FragmentRefSpec<'Msg> =
    // `Args = None` since the swap — ≡ the old empty map (omitted on the wire).
    { Name = ""; Args = Option.None }

// ─── Accessibility defaults ──────────────────────────────────────────────────
//
// Per-component defaults for the `Accessibility` trait on `Node<'Msg>`. The
// smart constructors in `Fuaran.fs` pass these into `buildNode` so authors
// don't have to author ARIA metadata for the common cases. Authors override
// per-Node by setting the `Accessibility` field on the constructed Node (via
// `Node.withAccessibility` helper if added later, or by record-with syntax).
//
// Design rules:
//   - Defaults stay generic (Role + LiveRegion where applicable); they do
//     NOT bake i18n keys into `Label`. When no `Accessibility.Label` is set
//     the renderer emits no `aria-label` — the spec's structural Label becomes
//     the element's text content, which supplies its accessible name.
//   - Decorative / structural Nodes (Spacer, Skeleton, Heading, Stack)
//     default to `None` — no aria-* emission. Adding ARIA metadata for
//     every Node pollutes the type contract without screen-reader benefit.
//   - Interactive Nodes (Button, Select, Form, FileUpload) default to
//     `Some { Role = ...; }`. The renderer + validator enforce a derivable
//     Label per interactive Kind.
//   - Notification Nodes (Callout, Progress) default to `Some { Role = Alert
//     or Status; LiveRegion = Assertive or Polite }` so dynamic content is
//     announced.

module Accessibility =
    /// Empty Accessibility trait — useful for tests and for Nodes whose Kind
    /// has a `None` default but the author wants to set the field explicitly.
    /// Phase 2039 — the generated `Generated.defaultAccessibility`, every field
    /// absent.
    let empty: Accessibility = Generated.defaultAccessibility

    /// Most Nodes don't need ARIA metadata (decorative / structural shapes).
    /// The smart constructor passes this for layouts other than Dashboard,
    /// for Heading, Markdown, Spacer, Skeleton, Sparkline.
    let none: Accessibility option = Option.None

    // ─── Interactive defaults (checked at tree time: FUARAN109) ────────────

    /// Button: `Role = Button`. When `Accessibility.Label` is `None` no
    /// `aria-label` is emitted — `ButtonSpec.Label` renders as the button's
    /// text content, which supplies its accessible name.
    let button: Accessibility option =
        Some
            { empty with
                Role = Some AriaRole.Button }

    /// Select: `Role = Custom "combobox"` — there's no canonical `AriaRole`
    /// case for combobox in this DU (kept small for the common cases);
    /// authors who need to override can write `Some AriaRole.Custom "..."`.
    let select: Accessibility option =
        Some
            { empty with
                Role = Some(AriaRole.Custom "combobox") }

    /// Form: `Role = Form`. When `Accessibility.Label` is `None` no
    /// `aria-label` is emitted — `FormSpec.SubmitLabel` names only the submit
    /// button (as its text content), not the form itself. Authors typically
    /// supply a real label for the form.
    let form: Accessibility option = Some { empty with Role = Some AriaRole.Form }

    /// FileUpload: `Role = Button` — file inputs render as a styled button
    /// in most design systems; the underlying `<input type=file>` is hidden.
    let fileUpload: Accessibility option =
        Some
            { empty with
                Role = Some AriaRole.Button }

    // ─── Notification / status defaults ───────────────────────────────────

    /// Callout: `Role = Alert; LiveRegion = Assertive`. Only the smart
    /// constructor applies it; a Warning / Critical callout whose node ends up
    /// with no announcing trait (absent, `liveRegion = off`, hidden) is named
    /// by the tree-time FUARAN165 (the build-time FUARAN041 was withdrawn).
    let callout: Accessibility option =
        Some
            { empty with
                Role = Some AriaRole.Alert
                LiveRegion = Some LiveRegionKind.Assertive }

    /// Progress: `Role = Progressbar; LiveRegion = Polite` — progress
    /// updates are announced without interrupting.
    let progress: Accessibility option =
        Some
            { empty with
                Role = Some AriaRole.Progressbar
                LiveRegion = Some LiveRegionKind.Polite }

    /// Metric: no specific role (a Metric is a labelled numeric display, best
    /// served by structural `<div>` + screen-reader-friendly label text).
    /// `LiveRegion = Polite` so live-updating Metrics announce changes.
    let metric: Accessibility option =
        Some
            { empty with
                LiveRegion = Some LiveRegionKind.Polite }

    /// Toast: `Role = Status; LiveRegion = Polite` — a transient notification
    /// is announced without interrupting (Phase 289). A `Critical`-tone toast
    /// is still Polite at the Node level; escalate to Assertive by overriding
    /// the field when the message is genuinely urgent.
    let toast: Accessibility option =
        Some
            { empty with
                Role = Some AriaRole.Status
                LiveRegion = Some LiveRegionKind.Polite }

    // ─── Layout defaults ──────────────────────────────────────────────────

    /// Dashboard: `Role = Region` (Phase 3159, D78) — lowered dashboards become
    /// `<section>` regions rather than `<main>` so multi-panel trees stay valid.
    let dashboard: Accessibility option =
        Some
            { empty with
                Role = Some AriaRole.Region }

    /// Card: `Role = Region` — cards group related content.
    let card: Accessibility option =
        Some
            { empty with
                Role = Some AriaRole.Region }

    /// SummaryList is a Region — groups related label/value rows
    /// the same way Card groups arbitrary content.
    let summaryList: Accessibility option =
        Some
            { empty with
                Role = Some AriaRole.Region }

    /// Disclosure is a Region — groups related content the same
    /// way Card does. The `<details>` element itself carries the open/closed
    /// semantics + screen-reader `aria-expanded` state via native HTML; the
    /// Node-level Region role marks the outer container so the disclosure's
    /// content reads as a discrete group.
    let disclosure: Accessibility option =
        Some
            { empty with
                Role = Some AriaRole.Region }

    /// Modal: `Role = Dialog` — the overlay is a dialog surface (Phase 289).
    /// The renderer adds `aria-modal="true"` on the dialog element; the
    /// Node-level Dialog role marks the container for screen-reader navigation.
    let modal: Accessibility option =
        Some
            { empty with
                Role = Some AriaRole.Dialog }

    /// ScrollArea: `Role = Region` — a scrollable region groups its content
    /// (Phase 289); the renderer adds `tabindex="0"` so it is keyboard-
    /// focusable for scroll.
    let scrollArea: Accessibility option =
        Some
            { empty with
                Role = Some AriaRole.Region }

    /// Tabs: `Role = Tablist` on the container — the renderer already
    /// emits per-tab `role="tab"` and `role="tablist"` on the inner bar,
    /// but having `tablist` on the Node lets screen readers announce the
    /// component shape immediately.
    let tabs: Accessibility option =
        Some
            { empty with
                Role = Some AriaRole.Tablist }

    // ─── Visualisation defaults ───────────────────────────────────────────

    /// Grid: `Role = Region` — grids are interactive but their per-cell
    /// semantics are owned by the cell renderers. AG Grid sets its own
    /// `role="grid"` on the inner element; the Node-level Region marks
    /// the outer container for screen-reader navigation.
    let grid: Accessibility option =
        Some
            { empty with
                Role = Some AriaRole.Region }

    /// Chart: `Role = Region; LiveRegion = Polite` — charts are
    /// data-bound; live data updates announce politely.
    let chart: Accessibility option =
        Some
            { empty with
                Role = Some AriaRole.Region
                LiveRegion = Some LiveRegionKind.Polite }

    /// Map: `Role = Region` — same rationale as Chart.
    let map: Accessibility option =
        Some
            { empty with
                Role = Some AriaRole.Region }

    /// Table: `Role = None` — the renderer emits a real `<table>`
    /// element, which has built-in `role="table"` semantics. No override
    /// needed.
    let table: Accessibility option = Option.None

// ─── Motion defaults ──────────────────────────────────────────────────────────
//
// Per-component defaults for the `Motion` trait on `Node<'Msg>`. Every
// smart constructor passes `Motion.none` (i.e. `Option.None`) by default
// — motion is opt-in via `Node.withMotion`. The module mirrors the
// `Accessibility` shape so AI authors and human authors find a
// per-component default if one is wanted; authors see no
// behavioural change.

module Motion =
    /// The "no motion" baseline that every smart constructor passes. `None`
    /// emits no `fuaran-motion-*` class. Equivalent to `Option.None` but
    /// surfaced under `Defaults.Motion.none` for parity with
    /// `Defaults.Accessibility.none`.
    let none: Motion option = Option.None

    /// Sensible defaults — none of these are applied automatically; smart
    /// constructors don't reach into this module. Authors use them as
    /// starting points for `Node.withMotion`.
    let metric: Motion option = Some Motion.FadeInOnMount
    let callout: Motion option = Some Motion.SlideInFromBelow
    let progress: Motion option = Some Motion.PulseDuringLoad
    let errorCallout: Motion option = Some Motion.ShakeOnError

// ─── Theme defaults ──────────────────────────────────────────────────────────
//
// `Defaults.theme` is the baseline Theme matching all 191 `:root` stems of
// `fuaran-reference.css` and `Fuaran.UI.ColourDesigner` byte-for-byte. Apps
// that omit a Theme see no visual change. A bijection regression test in
// `Fuaran.UI.Tests/ThemeTests.fs` pins every variable name and value against
// `fuaran-reference.css`, and `CompilerAndGrammarTests.fs` pins every field
// against the compiled `FuaranReference` baseline.

let surfaces: SurfaceBaselines =
    { SurfaceBg = ColorVar.Hex "#ffffff"
      SurfaceInk = ColorVar.Hex "#1f2937"
      SurfaceSecondaryInk = ColorVar.Hex "#636b79"
      SurfaceMutedInk = ColorVar.Hex "#636b79"
      SurfaceRule = ColorVar.Hex "#e5e7eb"
      SurfaceControlBorder = ColorVar.Hex "#d1d5db"
      FocusRingColor = ColorVar.Hex "#93c5fd"
      SelectionBg = ColorVar.Hex "#eff6ff"
      SelectionFg = ColorVar.Hex "#1d4ed8"
      SelectionIndicator = ColorVar.Hex "#1d4ed8" }

let private toneStop
    (bg: string)
    (fg: string)
    (border: string)
    (outlineBorder: string)
    (solidBg: string)
    (onSolid: string)
    : ToneStops =
    { Background = ColorVar.Hex bg
      Foreground = ColorVar.Hex fg
      Border = ColorVar.Hex border
      OutlineBorder = ColorVar.Hex outlineBorder
      SolidBackground = ColorVar.Hex solidBg
      OnSolid = ColorVar.Hex onSolid }

let tones: Tones =
    { Default = toneStop "#ffffff" "#1f2937" "#e5e7eb" "#e5e7eb" "#1f2937" "#ffffff"
      Subdued = toneStop "#f3f4f6" "#636b79" "#d1d5db" "#d1d5db" "#6b7280" "#ffffff"
      Brand = toneStop "#eff6ff" "#1d4ed8" "#93c5fd" "#93c5fd" "#1d4ed8" "#ffffff"
      Success = toneStop "#ecfdf5" "#047857" "#6ee7b7" "#6ee7b7" "#047857" "#ffffff"
      Warning = toneStop "#fffbeb" "#b45309" "#fcd34d" "#fcd34d" "#b45309" "#ffffff"
      Critical = toneStop "#fef2f2" "#b91c1c" "#fca5a5" "#fca5a5" "#b91c1c" "#ffffff"
      Info = toneStop "#eff6ff" "#1e40af" "#93c5fd" "#93c5fd" "#1e40af" "#ffffff" }

let private toneStateStop
    (hoverBg: string)
    (activeBg: string)
    (hoverFg: string)
    (activeFg: string)
    (focusBorder: string)
    (hoverSolidBg: string)
    (activeSolidBg: string)
    : ToneStateStops =
    { HoverBg = ColorVar.Hex hoverBg
      ActiveBg = ColorVar.Hex activeBg
      HoverFg = ColorVar.Hex hoverFg
      ActiveFg = ColorVar.Hex activeFg
      FocusBorder = ColorVar.Hex focusBorder
      HoverSolidBg = ColorVar.Hex hoverSolidBg
      ActiveSolidBg = ColorVar.Hex activeSolidBg
      DisabledBg = ColorVar.Hex "#f3f4f6"
      DisabledFg = ColorVar.Hex "#6b7280"
      DisabledBorder = ColorVar.Hex "#d1d5db" }

let toneStates: ToneStates =
    { Default = toneStateStop "#f9fafb" "#f3f4f6" "#111827" "#111827" "#93c5fd" "#16202f" "#0e1826"
      Subdued = toneStateStop "#e5e7eb" "#d1d5db" "#4b5563" "#374151" "#93c5fd" "#616876" "#575e6c"
      Brand = toneStateStop "#dbeafe" "#bfdbfe" "#1e40af" "#1e3a8a" "#93c5fd" "#1140d0" "#0731c7"
      Success = toneStateStop "#d1fae5" "#a7f3d0" "#065f46" "#064e3b" "#93c5fd" "#006d4e" "#006146"
      Warning = toneStateStop "#fef3c7" "#fde68a" "#92400e" "#78350f" "#93c5fd" "#a64a00" "#974300"
      Critical = toneStateStop "#fee2e2" "#fecaca" "#991b1b" "#7f1d1d" "#93c5fd" "#ad000d" "#9c000b"
      Info = toneStateStop "#dbeafe" "#bfdbfe" "#1e3a8a" "#172554" "#93c5fd" "#1433a7" "#0d259d" }

let fonts: Fonts =
    { Display = "system-ui, -apple-system, BlinkMacSystemFont, \"Segoe UI\", Roboto, sans-serif"
      Sans = "system-ui, -apple-system, BlinkMacSystemFont, \"Segoe UI\", Roboto, sans-serif"
      Mono = "ui-monospace, \"SF Mono\", Menlo, Consolas, monospace" }

let spacing: Spacing =
    { Xs = "4px"
      Sm = "8px"
      Md = "12px"
      Lg = "16px"
      Xl = "24px" }

let fontScale: FontScale =
    { Xs = "12px"
      Sm = "13px"
      Base = "14px"
      Lg = "16px"
      Xl = "20px"
      XXl = "24px"
      XXXl = "28px" }

let fontWeight: FontWeight =
    { Regular = 400
      Medium = 500
      Semibold = 600
      Bold = 700 }

let lineHeight: LineHeight =
    { Tight = 1.25
      Normal = 1.5
      Relaxed = 1.75 }

let radius: Radius =
    { Sm = "4px"
      Md = "6px"
      Lg = "8px"
      Full = "9999px" }

/// Mirrors the reference CSS where `--fuaran-button-pad-y` and
/// `--fuaran-button-pad-x` route through the spacing scale via
/// `var(--fuaran-space-{sm|md}, ...)` (composable density override). The
/// `FontSize` default routes through `--fuaran-text-base` for the same
/// reason.
let buttonSize: ButtonSize =
    { PadY = "var(--fuaran-space-sm, 8px)"
      PadX = "var(--fuaran-space-md, 12px)"
      FontSize = "var(--fuaran-text-base, 14px)" }

/// Focus-ring geometry — `:focus-visible` outline (`Color` rides on `surfaces.FocusRingColor`).
let focusRing: FocusRing =
    { Width = "2px"
      Offset = "2px"
      Style = "solid" }

let accent: AccentTokens =
    { SubtleBg = ColorVar.Hex "#f7f4ff"
      Fg = ColorVar.Hex "#6c41a9"
      Graphical = ColorVar.Hex "#835ac3"
      OutlineBorder = ColorVar.Hex "#835ac3"
      SolidBg = ColorVar.Hex "#7d54bd"
      OnSolid = ColorVar.Hex "#ffffff" }

let codeSyntax: CodeSyntaxTokens =
    { Bg = ColorVar.Hex "#191d24"
      Fg = ColorVar.Hex "#dadee6"
      Keyword = ColorVar.Hex "#9dbdff"
      String = ColorVar.Hex "#e7cc76"
      Number = ColorVar.Hex "#fc9d91"
      Comment = ColorVar.Hex "#999fa9"
      Type = ColorVar.Hex "#7ddeb6"
      Punctuation = ColorVar.Hex "#bca8e3" }

let controlHeight: ControlHeights =
    { Sm = "1.8024rem"
      Md = "2.2939rem"
      Lg = "2.7654rem" }

let measure: string = "54rem"

let gutter: string = "clamp(1rem, 3vw, 2rem)"

/// The default separation is `Rules`: an undeclared section draws a hairline above
/// itself and no frame, and an undeclared aside a hairline beside itself. These are
/// the values `SpatialDesigner` derives for `Rules` at a 1px rule weight.
let sectionAuto: SectionAutoTokens =
    { SectionAutoBg = "transparent"
      SectionAutoBorderWidth = "0px"
      SectionAutoBorderColor = "transparent"
      SectionAutoRuleTop = "1px solid var(--fuaran-surface-rule)"
      SectionAutoShadow = "none"
      SectionAutoRadius = "0px"
      SectionAutoPadding = "var(--fuaran-space-lg) 0 0"
      AsideAutoRuleStart = "1px solid var(--fuaran-surface-rule)" }

/// Tab-bar extension tokens (non-`:root`, fallback-only via `var(--fuaran-tab-*, ...)`).
let tabBar: TabBar =
    { PaddingY = "8px"
      PaddingX = "24px"
      IndicatorColor = ColorVar.CssRaw "var(--fuaran-tone-brand-fg, #1d4ed8)"
      IndicatorHeight = "2px"
      TextColor = ColorVar.CssRaw "var(--fuaran-tone-subdued-fg, #636b79)"
      TextActiveColor = ColorVar.CssRaw "var(--fuaran-tone-brand-fg, #1d4ed8)"
      TextHoverColor = ColorVar.CssRaw "var(--fuaran-tone-brand-hover-fg, #1e40af)" }

/// Segmented-control / radio-group extension tokens (non-`:root`).
let segmented: Segmented =
    { Background = ColorVar.CssRaw "var(--fuaran-tone-subdued-bg, #f3f4f6)"
      ActiveBackground = ColorVar.CssRaw "var(--fuaran-tone-default-bg, #ffffff)"
      ActiveForeground = ColorVar.CssRaw "var(--fuaran-tone-brand-fg, #1d4ed8)"
      DividerColor = ColorVar.CssRaw "var(--fuaran-tone-default-border, #e5e7eb)" }

/// Responsive breakpoint thresholds (Phase 58, non-`:root`).
let breakpoints: Breakpoints =
    { Sm = "640px"
      Md = "768px"
      Lg = "1024px" }

/// Phase 2482 — the shipped chart series palette, as `#rrggbb` literals in
/// their fixed ASSIGNMENT order. This is the Phase 875 palette v2 and the one
/// definition of it: `Fuaran.UI.Charts.ChartStyle.defaults.Palette` is read off
/// this list, so the theme default and the corpus-pinned lowering default
/// cannot drift apart.
///
/// Validated on BOTH surfaces (light #fcfcfb, dark #1a1a19) against the OKLab
/// gate set `Fuaran.UI.ChartPalette` implements: lightness band, chroma floor,
/// adjacent-pair CVD ΔE (protan + deutan, Machado 2009 at severity 1.0),
/// adjacent-pair normal-vision ΔE. Every slot sits in the INTERSECTION of the
/// two lightness bands (OKLCH L 0.48–0.67), which is what lets one hex set serve
/// both themes. Slot 1 is the brand loch hue (OKLCH h ≈ 228) with its chroma
/// lifted to clear the 0.10 floor — the brand hex itself reads as grey to the
/// gate. Predecessor (the 2008 Google Charts default) failed the lightness band
/// in both themes. Do not cycle or sort it: re-ordering can drop a passing set
/// below the adjacent-pair floors. Changing a value is a corpus event (the
/// `chart-lowering/*` goldens carry these hexes).
let chartSeriesHex: string list =
    [ "#1a86ac" // loch blue
      "#bf831c" // ochre
      "#a51574" // magenta
      "#21a766" // green
      "#6454e5" // violet
      "#af153d" // crimson
      "#21a2b2" // teal
      "#d3241b" ] // vermilion

/// Phase 2482 — the chart token group's default: the Phase 875 series palette
/// and the reserved status triple (refreshed off the retired 2008 hexes by
/// Phase 875). A theme that sets nothing draws exactly this.
let charts: ChartTokens =
    { Series = chartSeriesHex |> List.map ColorVar.Hex
      Positive = ColorVar.Hex "#21a766"
      Negative = ColorVar.Hex "#d3241b"
      Neutral = ColorVar.Hex "#999999" }

let theme: Theme =
    { Surfaces = surfaces
      Tones = tones
      ToneStates = toneStates
      Fonts = fonts
      Spacing = spacing
      FontScale = fontScale
      FontWeight = fontWeight
      LineHeight = lineHeight
      Radius = radius
      ButtonSize = buttonSize
      BorderWidth = "1px"
      FocusRing = focusRing
      Accent = accent
      CodeSyntax = codeSyntax
      ControlHeight = controlHeight
      Measure = measure
      Gutter = gutter
      SectionAuto = sectionAuto
      TabBar = tabBar
      Segmented = segmented
      Breakpoints = breakpoints
      Charts = charts }

/// Phase 596 — the typed placeholder defaults the symmetric form-field
/// auto-bind synthesizes: a Form field whose `value` slot is absent on the
/// wire decodes to `Binding.State(field.Id, <this placeholder>)`, and the
/// canonical encoder omits a `value` that is exactly that auto-binding.
/// Decode, encode, and the resolver all reference THESE values — the
/// round-trip is byte-stable only while all three agree, so a new control
/// type adds its placeholder here first.
/// Phase 1130 — the conventional rating scale. `FormFieldKind.Rating.Max` is a
/// REQUIRED wire member (the `TextArea.rows` shape: always present on the wire,
/// defaulted at the authoring surface), so this is what the authoring surfaces
/// reach for when the author says nothing. Five, because five is what a reader
/// expects a row of stars to be, and a language that had to be told so every
/// time would be teaching nothing.
let ratingMax: int = 5

module ControlValueDefaults =
    let text: string = ""
    let number: float = 0.0
    let checkbox: bool = false
    let choice: string option = None

    /// Phase 1113 — the `Combobox` value slot IS `Choice`'s (a `Binding<string>`
    /// whose absent `Static` payload is "no selection"), so its placeholder is
    /// deliberately a BINDING of the same value rather than a second literal:
    /// the searchable form of a control must move when the control moves, and
    /// two literals spelling one fact is how that stops being true. It gets its
    /// own name because this module's contract is one entry per control type —
    /// decode, encode and the resolver all reference the control by name.
    let combobox: string option = choice

    /// Phase 1130 — "no rating yet" is zero stars, which is also the scale's
    /// own floor (`aria-valuemin`). It is a `float` because the slot is, and
    /// deliberately not `nan` or a sentinel: a rating of none and a rating of
    /// zero are the same statement to a reader looking at an empty row of stars.
    let rating: float = 0.0

    /// Phase 1130 — "no colour chosen" is black, which is what a native colour
    /// input itself reports before anyone picks. Named once, in the prelude, so
    /// the decoder, the encoder's collapse and the renderers cannot each invent
    /// their own idea of the unset colour.
    let color: string = Fuaran.UI.HostPrelude.HexColor.unset

    /// Phase 1121 — "no tokens yet" is the EMPTY LIST, and there is no second
    /// spelling of it. A `Tokens` field never distinguishes "unset" from "no
    /// tokens": an empty chip row is what both look like to a reader, and a
    /// separate `null` state would be a distinction only the wire could see.
    /// Named once here so decode, the encoder's collapse and both renderers
    /// cannot each invent their own empty.
    let tokens: string list = []

    /// Phase 2755 — "no curve shaped yet" is the straight line across the
    /// declared scales: two knots, the domain's low end at the range's low end
    /// and its high end at the high end. It is a function of the two scales
    /// because a curve has no value that is right whatever it is drawn in, and
    /// the fewest knots the knot rule admits is two. Named once here so decode,
    /// the encoder's collapse and both renderers seed the same line.
    let curve (x: RangePair) (y: RangePair) : (float * float) list = [ (x.Min, y.Min); (x.Max, y.Max) ]

    let range: RangePair = { Max = 0.0; Min = 0.0 }
    /// ISO-empty — the DateTime control's value is an ISO-8601 string.
    let dateTime: string = ""
    /// ISO-empty both ends — the DateTimeRange control's value is an ordered
    /// `(from, to)` pair of ISO-8601 strings (Phase 725). Since the swap the
    /// pair IS the generated `DateTimeRangePair` record, as `range` is `RangePair`.
    let dateTimeRange: DateTimeRangePair = { From = ""; To = "" }
