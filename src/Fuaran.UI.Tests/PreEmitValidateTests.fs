module Fuaran.UI.Tests.PreEmitValidate

open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.PreEmitValidate
open FSharp.Reflection

// ============================================================================
//  Tests for the pre-emit tree-invariant walker.
//
//  Per the §4g op vocabulary's NodeId-uniqueness contract + the wire
//  shape's empty-string-rejection, `Fuaran.UI.PreEmitValidate.validate`
//  is the canonical pre-submission gate. These tests exercise the
//  defect classes the walker can report.
//
//  Every tree below is a NEGATIVE fixture: the malformed tabs shape IS the
//  test input, constructed so `validate` can be asserted to report it. The
//  tab-shape rules live here alone: the build-time walker stopped restating
//  them (Phase 2053), so this file carries no suppression pragma.
// ============================================================================

type private Msg = NoOp

let private dashboard id children : Node<Msg> =
    Fuaran.dashboard
        id
        { Defaults.dashboard<Msg> with
            Children = children }

let private markdown id text : Node<Msg> = Fuaran.markdown id text

// ─── Phase 932 fixtures — FUARAN098, a `SetState` writing an unread key ───

/// A button whose click writes `key`, standing beside whatever `readers` the test
/// wants. The button is the only writer; what reads the key — if anything — is
/// the variable under test.
let private setStateTree (key: string) (readers: Node<Msg> list) : Node<Msg> =
    let writer =
        Fuaran.button
            "writer"
            { Defaults.button<Msg> with
                Label = TextSource.Literal "Go"
                OnClick = Some(Action.SetState(key, Some(Fuaran.Core.JBool true), None)) }

    dashboard "root" (writer :: readers)

/// Only the FUARAN098 defects. The fixtures deliberately carry unrelated shapes
/// (a bare grid, a default-cased switch), so asserting `Ok()` would couple these
/// tests to rules they are not about.
let private noReaderDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.SetStateNoReader _ -> true
            | _ -> false)

// ─── FUARAN102 fixtures — a hardcoded date where `Now` was meant ───

/// A `Fact` — the plainest "one labelled datum" node — with both slots under
/// test. `Now`-bound values are expressed by passing a bound `TextSource`.
let private fact (id: string) (label: TextSource) (value: TextSource) : Node<Msg> =
    let node: Node<Msg> = Fuaran.fact id "" ""

    { node with
        Kind =
            NodeKind.Fact(
                { Defaults.fact with
                    Label = label
                    Value = value }
            ) }

let private staleDateDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.DateLiteralWhereNowPlausible _ -> true
            | _ -> false)

// ─── FUARAN103 fixtures — a `Switch` on a key nothing can write ───

let private noWriterDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.SwitchKeyNoWriter _ -> true
            | _ -> false)

/// The plainest possible reader: a metric bound to `key` on the State channel.
let private stateReader (id: string) (key: string) : Node<Msg> =
    Fuaran.metric
        id
        { Defaults.metric with
            Label = TextSource.Literal "M"
            Value = Binding.State(key, Some 0.0) }

/// A `Switch` whose branch SELECTOR reads `key` — a `Binding` since Phase 768,
/// and the read surface a naive rule misses.
let private switchReader (id: string) (key: string) : Node<Msg> =
    Fuaran.switch
        id
        { Defaults.switch<Msg> with
            On = Binding.State(key, None)
            Cases =
                [ { Match = Some "on"
                    When = None
                    Child = markdown (id + "-on") "on" } ]
            Default = markdown (id + "-off") "off" }

// ─── Phase 865 fixtures — FUARAN105, a Transform over an unfillable source ───
//
// The charter's §3.1 shape: a grid carrying rows on its OWN `defaultValue`
// beside a badge deriving a count from the same key without one. Under the
// shipped resolver `Binding.State`'s default is a per-reader FALLBACK rather
// than a slot seed, so the badge's Transform starts from `emptySource` and
// renders zero forever — which is what these fixtures pin.

let private inertSourceDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.TransformSourceInert _ -> true
            | _ -> false)

/// The canonical post-818 derivation idiom: `groupBy` + `count`, which is the
/// pipeline the sighted emissions carried. Its content is immaterial to the
/// rule — the rule keys on the SOURCE — but a real pipeline keeps the fixture
/// recognisable as the emission it stands for.
let private groupCount: Fuaran.Compute.Transform list =
    [ Fuaran.Compute.Transform.GroupBy(
          [ "team" ],
          [ { Name = "n"
              Fn = Fuaran.Core.AggFn.Count
              Of = "team"
              Weight = None } ]
      ) ]

/// Two rows, row-major — the shape `HostPrelude.TransformLive` transposes.
let private memberRows: Fuaran.Core.JVal =
    Fuaran.Core.JArr
        [ Fuaran.Core.JObj [ "team", Fuaran.Core.JStr "Ops" ]
          Fuaran.Core.JObj [ "team", Fuaran.Core.JStr "Ops" ] ]

/// A badge whose text derives from a Transform over `$state.<key>`.
/// `sourceDefault` is the Transform source slot's OWN carried default — the
/// single thing that decides whether the pipeline runs over real rows or over
/// `TransformLive.emptySource`.
let private derivedBadge (id: string) (key: string) (sourceDefault: Fuaran.Core.JVal option) : Node<Msg> =
    let source: Binding<Fuaran.Core.JVal> = Binding.State(key, sourceDefault)

    // The decoder derives the initial snapshot from the source's carried
    // default; mirrored here so the fixture is the tree a decode would produce.
    let initial =
        match sourceDefault with
        | Some data ->
            match HostPrelude.TransformLive.initialSource data with
            | Ok ds -> ds
            | Error _ -> HostPrelude.TransformLive.emptySource
        | None -> HostPrelude.TransformLive.emptySource

    Fuaran.badge
        id
        { Defaults.badge with
            Label = TextSource.Bound(Binding.Transform(TransformSource.Live(source, initial), groupCount, None)) }

/// A grid sourced from `$state.<key>`, carrying the rows in its own default —
/// the OTHER half of the charter's pair. Deliberately NOT editable: an editable
/// grid over a direct State source is a write destination, and that would make
/// the fixture prove something about writers rather than about seeding.
let private seedingGrid (id: string) (key: string) : Node<Msg> =
    { Id = id
      Kind =
        NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source =
                    Binding.State(
                        key,
                        Some(Seq.ofList [ (Map.ofList [ "team", Unchecked.nonNull (box 1) ]: Map<string, obj>) ])
                    )
                RowKeyField = Some "id"
                Columns =
                    [ { Defaults.columnErased with
                          Label = "Team"
                          Field = Some "team" } ] }
        )
      State = None
      Style = None
      Accessibility = None
      Fallback = None
      ExtraAttributes = None
      KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
      Tooltip = None
      Visible = None
      Motion = None }

// ─── Phase 1075 fixtures — the seeding rule, FUARAN106 and FUARAN107 ───

/// A grid sourced from an ARBITRARY row feed — the parametrised twin of
/// `seedingGrid`, so a fixture can put the SAME data on a grid row-major and on
/// a Transform columnar and assert the two do not read as a disagreement.
let private gridWithSource (id: string) (source: Binding<Map<string, obj> seq>) : Node<Msg> =
    match (seedingGrid id "unused").Kind with
    | NodeKind.DataGrid spec ->
        { Id = id
          Kind = NodeKind.DataGrid { spec with Source = source }
          State = None
          Style = None
          Accessibility = None
          Fallback = None
          ExtraAttributes = None
          KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
          Tooltip = None
          Visible = None
          Motion = None }
    | _ -> failwith "seedingGrid must produce a DataGrid"

/// `memberRows` as the typed ROW-MAJOR feed a grid's `source` carries — the
/// same two rows, spelled the way the other slot cannot spell them.
let private memberRowsTyped: Map<string, obj> seq =
    Seq.ofList
        [ (Map.ofList [ "team", Unchecked.nonNull (box "Ops") ]: Map<string, obj>)
          (Map.ofList [ "team", Unchecked.nonNull (box "Ops") ]: Map<string, obj>) ]

/// `memberRows` as the canonical columnar `DataSource` a Transform's `Data`
/// arm carries.
let private memberTable: Fuaran.Core.DataSource =
    match HostPrelude.TransformLive.initialSource memberRows with
    | Ok ds -> ds
    | Error _ -> failwith "memberRows must decode as a table"

/// A badge deriving over an EMBEDDED table rather than a state key — the
/// second inline copy in FUARAN107's subject pair.
let private embeddedBadge (id: string) (table: Fuaran.Core.DataSource) : Node<Msg> =
    Fuaran.badge
        id
        { Defaults.badge with
            Label = TextSource.Bound(Binding.Transform(TransformSource.Data table, groupCount, None)) }

let private seedConflicts (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.ConflictingStateSeeds _ -> true
            | _ -> false)

let private duplicateTables (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.DuplicateInlineTable _ -> true
            | _ -> false)

// ─── Phase 864 fixtures — the declared-rule family (FUARAN099/100/101) ───
//
// Every rule below reasons about a slot the author DECLARED, so the fixtures
// are all forms carrying a `Rule`. The three codes divide by what the walk can
// know: FUARAN099 is decidable from the tree alone (an Error), the other two
// turn on what a host might honour (Warnings).

let private ruleDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.CompareKeyUnreachable _
            | PreEmitDefect.RuleSlotUnhonourable _
            | PreEmitDefect.CompareDuplicatesBound _ -> true
            | _ -> false)

/// A rule carrying only the slots a test sets. Every slot optional, so the
/// builder starts from "constrains nothing" and each fixture adds exactly one
/// thing — which keeps a fixture's defect attributable to the slot it declared.
let private emptyRule: FieldRule =
    { Compare = None
      Format = None
      MaxLength = None
      Message = None
      MinLength = None
      Pattern = None }

/// A form of `fields`, State-bound so nothing here trips FUARAN069 as well and
/// muddies the assertion.
let private ruleForm (fields: FormField<Msg> list) : Node<Msg> =
    Fuaran.form
        "frm"
        { Defaults.form<Msg> with
            Fields = fields }

let private ruleField (id: string) (kind: FormFieldKind<Msg>) (rule: FieldRule option) : FormField<Msg> =
    { Defaults.formField<Msg> with
        Id = id
        Kind = kind
        Rule = rule }

/// The plainest writable text control: State-bound under its own id, which is
/// also what makes it OWN that key for FUARAN099's purposes.
let private textKind (id: string) : FormFieldKind<Msg> =
    FormFieldKind.Text(Some(FieldValue.ofText (Binding.State(id, Some ""))), None)

/// Phase 861 — a bound grid with the sort declarations under test. Columns are
/// `(label, field, sortable)`; a `rowKeyField` keeps FUARAN078 out of the way.
let private sortGrid
    (sortStateKey: string option)
    (defaultSortColumn: int option)
    (columns: (string * string option * bool option) list)
    : Node<Msg> =
    { Id = "sorted"
      Kind =
        NodeKind.DataGrid(
            { Defaults.dataGrid with
                SortStateKey = sortStateKey
                DefaultSort =
                    defaultSortColumn
                    |> Option.map (fun c ->
                        { Column = c
                          Direction = SortDirection.Asc })
                Source = Binding.Static(Some Seq.empty)
                RowKeyField = Some "id"
                Columns =
                    columns
                    |> List.map (fun (label, field, sortable) ->
                        { Defaults.columnErased with
                            Label = label
                            Field = field
                            Sortable = sortable }) }
        )
      State = None
      Style = None
      Accessibility = None
      Motion = Defaults.Motion.none
      Fallback = None
      ExtraAttributes = None
      KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
      Tooltip = None
      Visible = None }

/// Phase 863 — a bound grid with the edit declarations under test. Columns are
/// `(label, editable)`.
let private editGrid
    (gridEditable: bool)
    (editStateKey: string option)
    (source: Binding<Map<string, obj> seq>)
    (columns: (string * bool option) list)
    : Node<Msg> =
    { Id = "edited"
      Kind =
        NodeKind.DataGrid(
            { Defaults.dataGrid with
                EditStateKey = editStateKey
                Source = source
                RowKeyField = Some "id"
                Columns =
                    columns
                    |> List.map (fun (label, editable) ->
                        { Defaults.columnErased with
                            Label = label
                            Field = Some "note"
                            Editable = editable })
                Editable = gridEditable }
        )
      State = None
      Style = None
      Accessibility = None
      Motion = Defaults.Motion.none
      Fallback = None
      ExtraAttributes = None
      KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
      Tooltip = None
      Visible = None }

/// Phase 862 — a data-bound grid with the paging declarations under test and
/// nothing else that could raise a defect (no columns, so no FUARAN077; a
/// `rowKeyField`, so no FUARAN078). Built once so each test varies exactly the
/// axis it names.
let private pagedGrid
    (pageSize: int option)
    (pageStateKey: string option)
    (source: Binding<Map<string, obj> seq>)
    : Node<Msg> =
    { Id = "paged"
      Kind =
        NodeKind.DataGrid(
            { Defaults.dataGrid with
                PageSize = pageSize
                PageStateKey = pageStateKey
                Source = source
                RowKeyField = Some "id" }
        )
      State = None
      Style = None
      Accessibility = None
      Motion = Defaults.Motion.none
      Fallback = None
      ExtraAttributes = None
      KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
      Tooltip = None
      Visible = None }

// ─── Phase 727 fixtures — the accessibility family (FUARAN109/110/111) ───
//
// Every fixture is built through the real smart constructors, so each node
// carries the language's OWN per-kind `Defaults.Accessibility.*` value — which
// is the rules' input, not a detail of the fixture. A node hand-built as a
// record would carry `Accessibility = None` and silently exercise nothing.

/// A button with `label` as its structural name, carrying the constructor's own
/// accessibility default (`Role = Button`) — the shape an F# author gets free.
let private a11yButton (id: string) (label: string) : Node<Msg> =
    Fuaran.button
        id
        { Defaults.button<Msg> with
            Label = TextSource.Literal label
            OnClick = Some(Action.Chain []) }

/// The same button with a BOUND structural label — the shape no pre-emit walk
/// can resolve, and which the family therefore never judges.
let private boundLabelButton (id: string) : Node<Msg> =
    Fuaran.button
        id
        { Defaults.button<Msg> with
            Label = TextSource.Bound(Binding.State("caption", None))
            OnClick = Some(Action.Chain []) }

/// Replace a node's accessibility trait — the author override the rules read.
let private withTrait (a: Accessibility) (n: Node<Msg>) : Node<Msg> = { n with Accessibility = Some a }

/// A trait declaring `label` and nothing else.
let private traitLabel (binding: Binding<string>) : Accessibility =
    { Defaults.Accessibility.empty with
        Label = Some binding }

/// Only the Phase 727 defects. The fixtures deliberately carry unrelated shapes
/// (a default `Select` is inert, a bare `Form` has no fields), so asserting
/// `Ok()` would couple these tests to rules they are not about.
let private a11yDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.InteractiveWithoutAccessibleName _
            | PreEmitDefect.DanglingAccessibilityReference _
            | PreEmitDefect.EmptyAccessibilityDeclaration _ -> true
            | _ -> false)

/// Those defects as their published codes — what a host actually reads.
let private a11yCodes (tree: Node<Msg>) : string list =
    a11yDefects tree
    |> List.map (fun d ->
        let code, _, _ = PreEmitValidate.describe d
        code)

/// The severity `describe` publishes for a defect — the family's whole posture
/// question, asserted rather than asserted-about-in-a-comment.
let private severityOf (d: PreEmitDefect) : Fuaran.Core.Severity =
    let _, severity, _ = PreEmitValidate.describe d
    severity


// ─── Phase 577 fixtures — FUARAN112, a closure-carrying action bound for the wire ───

/// A button whose click carries `action`. The action is the variable under test;
/// everything else about the tree is deliberately unremarkable.
let private actionButton (id: string) (action: Action<Msg>) : Node<Msg> =
    Fuaran.button
        id
        { Defaults.button<Msg> with
            Label = TextSource.Literal "Go"
            OnClick = Some(action) }

/// Only the Phase 577 defect. The fixtures carry other shapes on purpose (a
/// button with a bare `Chain` is inert to some rules and not others), so
/// asserting `Ok()` would couple these tests to rules they are not about.
let private closureDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validateForTransport tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.WireLossyActionClosure _ -> true
            | _ -> false)

// ─── Phase 1111 fixtures ─ FUARAN115 / FUARAN116, the sandboxed embed ───

/// An embed with a stated title and permission set. The source is constant and
/// unremarkable: neither rule looks at it, and a fixture that varied it would
/// suggest they did.
let private embedNode (id: string) (title: TextSource) (permissions: EmbedPermission list) : Node<Msg> =
    Fuaran.embedSpec
        id
        { Defaults.embed with
            Src = Some(Binding.Static(Some "https://player.example/embed/harbour"))
            Title = title
            Permissions = permissions }

// ─── Phase 1112 fixtures ─ FUARAN118 / FUARAN119, the tooltip trait ─────

/// A markdown leaf carrying the node-level tooltip trait, and optionally the
/// `hidden` declaration the second rule reads. The KIND is deliberately inert:
/// neither rule looks at it, and varying it would suggest they did.
let private tooltipNode (id: string) (hint: TextSource) (hidden: Binding<bool> option) : Node<Msg> =
    let n = Fuaran.markdown id "Body" |> Node.withTooltip hint

    match hidden with
    | None -> n
    | Some h ->
        n
        |> Node.withAccessibility (
            Some
                { Defaults.Accessibility.empty with
                    Hidden = Some h }
        )

/// Only the two Phase 1112 defects, for the reason `embedDefects` states.
let private tooltipDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.EmptyTooltipDeclaration _
            | PreEmitDefect.TooltipOnHiddenNode _ -> true
            | _ -> false)

let private tooltipCodes (tree: Node<Msg>) : string list =
    tooltipDefects tree
    |> List.map (fun d ->
        let code, _, _ = PreEmitValidate.describe d
        code)

// ─── Phase 1472 fixtures ─ FUARAN124, the dead direction declaration ────

/// Only the Phase 1472 defect, for the reason `embedDefects` states.
let private directionDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.DirectionOnTextlessNode _ -> true
            | _ -> false)

let private directionCodes (tree: Node<Msg>) : string list =
    directionDefects tree
    |> List.map (fun d ->
        let code, _, _ = PreEmitValidate.describe d
        code)

// ─── Phase 1473 fixtures ─ FUARAN125, a print break with nothing to act on ──

let private printBreakDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.DeadPrintBreak _ -> true
            | _ -> false)

let private printBreakCodes (tree: Node<Msg>) : string list =
    printBreakDefects tree
    |> List.map (fun d ->
        let code, _, _ = PreEmitValidate.describe d
        code)

// ─── Phase 1122 fixtures ─ FUARAN128, a timed advance with nowhere to go ────

let private autoAdvanceDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.DeadAutoAdvance _ -> true
            | _ -> false)

let private autoAdvanceCodes (tree: Node<Msg>) : string list =
    autoAdvanceDefects tree
    |> List.map (fun d ->
        let code, _, _ = PreEmitValidate.describe d
        code)

/// A `Switch` over whatever selector, cases and interval the caller supplies —
/// so one fixture puts the SAME interval on a switch that can advance and on
/// one that cannot, which is what separates a rule from a blanket refusal.
let private advancingSwitch
    (id: string)
    (on: Binding<string>)
    (autoAdvanceMs: int option)
    (matches: string list)
    : Node<Msg> =
    { Id = id
      Kind =
        NodeKind.Switch
            { Defaults.switch<Msg> with
                On = on
                Cases =
                    matches
                    |> List.map (fun m ->
                        { Match = Some m
                          When = None
                          Child = markdown (id + "-" + m) ("panel " + m) })
                Default = markdown (id + "-default") "nothing selected"
                AutoAdvanceMs = autoAdvanceMs }
      Accessibility = None
      Fallback = None
      ExtraAttributes = None
      KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
      Motion = None
      State = None
      Style = None
      Tooltip = None
      Visible = None }

/// A `Box` carrying the two Phase 1473 declarations, over whatever children the
/// caller supplies — so one fixture puts the SAME declaration on a populated
/// container and on an empty one, and the pair of assertions is what separates
/// a rule from a blanket refusal.
let private breakBox
    (id: string)
    (role: BoxRole)
    (keepTogether: bool)
    (breakBefore: bool)
    (children: Node<Msg> list)
    : Node<Msg> =
    { Id = id
      Kind =
        NodeKind.Box(
            { Defaults.box with
                Role = role
                Children = children
                KeepTogether = keepTogether
                BreakBefore = breakBefore }
        )
      State = None
      Style = None
      Accessibility = None
      Fallback = None
      ExtraAttributes = None
      KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
      Tooltip = None
      Visible = None
      Motion = None }

// ─── Phase 1120 fixtures ─ FUARAN126 / FUARAN127, the tree's two row rules ──

/// Only the Phase 1120 defects, for the reason `embedDefects` states: a `Tree`
/// fixture also trips whatever else its enclosing dashboard trips, and a test
/// asserting the whole defect list would be measuring the fixture rather than
/// the rule.
let private treeDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.TreeItemIdDuplicated _
            | PreEmitDefect.TreeItemWithoutLabel _ -> true
            | _ -> false)

let private treeCodes (tree: Node<Msg>) : string list =
    treeDefects tree
    |> List.map (fun d ->
        let code, _, _ = PreEmitValidate.describe d
        code)

/// One row, built off `Defaults.treeItem` rather than through
/// `Fuaran.treeItem`, because several of these fixtures need a label the
/// authoring helper cannot express — the empty literal it is FUARAN127's whole
/// job to refuse. The `Defaults.with` form is not a style preference here: a
/// full record literal breaks (FS0764) the moment `TreeItem` gains a field,
/// which is the mechanism that turns wire-additive growth into source-breaking
/// change, and `SpecConstructionTests` lints for exactly this.
let private row (id: string) (label: TextSource) (children: TreeItem list) : TreeItem =
    { Defaults.treeItem with
        Children = children
        Id = id
        Label = label }

/// `seedingGrid`'s shape with `repeatHeader` declared and the column set under
/// the caller's control, so the header-bearing and header-less cases are the
/// same fixture with one field changed.
let private repeatHeaderGrid (id: string) (columns: ColumnErased<Msg> list) : Node<Msg> =
    match (seedingGrid id "unused").Kind with
    | NodeKind.DataGrid spec ->
        { Id = id
          Kind =
            NodeKind.DataGrid
                { spec with
                    Columns = columns
                    RepeatHeader = true
                    Exportable = false }
          State = None
          Style = None
          Accessibility = None
          Fallback = None
          ExtraAttributes = None
          KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
          Tooltip = None
          Visible = None
          Motion = None }
    | _ -> failwith "seedingGrid must produce a DataGrid"

// ─── Phase 1125 fixtures ─ FUARAN131, an export with nothing to export ──

let private exportDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.DeadExportAffordance _ -> true
            | _ -> false)

let private exportCodes (tree: Node<Msg>) : string list =
    exportDefects tree
    |> List.map (fun d ->
        let code, _, _ = PreEmitValidate.describe d
        code)

/// `seedingGrid`'s shape with `exportable` declared and the column set AND the
/// source under the caller's control, so each reported shape and its go-red
/// twin are the same fixture with one field changed.
let private exportableGrid (id: string) (source: Binding<Row seq>) (columns: ColumnErased<Msg> list) : Node<Msg> =
    match (seedingGrid id "unused").Kind with
    | NodeKind.DataGrid spec ->
        { Id = id
          Kind =
            NodeKind.DataGrid
                { spec with
                    Columns = columns
                    Source = source
                    Exportable = true }
          State = None
          Style = None
          Accessibility = None
          Fallback = None
          ExtraAttributes = None
          KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
          Tooltip = None
          Visible = None
          Motion = None }
    | _ -> failwith "seedingGrid must produce a DataGrid"

/// The one column every export fixture that HAS columns uses.
let private exportColumn: ColumnErased<Msg> =
    { Defaults.columnErased with
        Label = "Team"
        Field = Some "team" }

/// A source a grid genuinely has: a `State` binding seeded with one row.
let private exportSource: Binding<Row seq> =
    Binding.State("rows", Some(Seq.ofList [ (Map.ofList [ "team", Unchecked.nonNull (box 1) ]: Map<string, obj>) ]))

/// The not-provided sentinel a default-constructed spec carries — the one row
/// source shape that is statically certain to yield nothing, ever.
let private noRowSource: Binding<Row seq> =
    Binding.Query(Defaults.NotProvidedSentinel, (fun _ -> Seq.empty), None)

// ─── Phase 1113 fixtures ─ FUARAN120, the option-less combobox ─────────

/// A one-field form whose field is a combobox over `options`. Everything else
/// is deliberately unremarkable: the rule looks only at the option source, and
/// a fixture that varied anything else would suggest otherwise.
let private comboboxForm (fieldId: string) (options: Binding<SelectOption list>) : Node<Msg> =
    Fuaran.form
        "f"
        { Defaults.form with
            Fields =
                [ { Defaults.formField with
                      Id = fieldId
                      Label = TextSource.Literal "Field"
                      Kind =
                          FormFieldKind.Combobox(
                              false,
                              None,
                              options,
                              Some(FieldValue.ofText (Binding.State(fieldId, None)))
                          ) } ]
            SubmitLabel = TextSource.Literal "Save" }

/// A one-chip filter strip carrying the same control — the 0.2.0 unification
/// means this is the SAME rule reached by a second route, and the pair of
/// fixtures is what keeps it that way.
let private comboboxFilters (name: string) (options: Binding<SelectOption list>) : Node<Msg> =
    Fuaran.filters
        "fs"
        [ { Defaults.filter with
              Name = name
              Label = TextSource.Literal "Chip"
              Kind = FormFieldKind.Combobox(false, None, options, Some(FieldValue.ofText (Binding.Filter(name, None)))) } ]

/// Only the Phase 1113 defect, for the reason `embedDefects` states.
let private comboboxDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.ComboboxWithoutOptions _ -> true
            | _ -> false)

// ─── Phase 1130 fixtures ─ FUARAN132 / FUARAN133, the two value rules ──────

/// A one-field form whose field is a rating over `value`. `max` is the
/// conventional five throughout — the rule is about the value, and a fixture
/// that varied the scale as well would suggest the two interact.
let private ratingForm (fieldId: string) (value: Binding<float>) : Node<Msg> =
    Fuaran.form
        "f"
        { Defaults.form with
            Fields =
                [ { Defaults.formField with
                      Id = fieldId
                      Label = TextSource.Literal "Score"
                      Kind = FormFieldKind.Rating(false, 5, None, (Some value |> Option.map FieldValue.ofNumber)) } ]
            SubmitLabel = TextSource.Literal "Save" }

/// A one-field form whose field is a colour over `value`.
let private colourForm (fieldId: string) (value: Binding<string>) : Node<Msg> =
    Fuaran.form
        "f"
        { Defaults.form with
            Fields =
                [ { Defaults.formField with
                      Id = fieldId
                      Label = TextSource.Literal "Brand"
                      Kind = FormFieldKind.Color(None, (Some value |> Option.map FieldValue.ofText)) } ]
            SubmitLabel = TextSource.Literal "Save" }

/// The same two controls as FILTER chips — the 0.2.0 unification means these
/// are the SAME rules reached by a second route, and the pair of fixtures is
/// what keeps it that way (the `comboboxFilters` posture).
let private ratingFilters (name: string) (value: Binding<float>) : Node<Msg> =
    Fuaran.filters
        "fs"
        [ { Defaults.filter with
              Name = name
              Label = TextSource.Literal "Chip"
              Kind = FormFieldKind.Rating(false, 5, None, (Some value |> Option.map FieldValue.ofNumber)) } ]

/// Only the two Phase 1130 defects, for the reason `embedDefects` states.
let private ratingColourDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.RatingValueOutOfScale _
            | PreEmitDefect.ColorValueNotHex _ -> true
            | _ -> false)

/// Only the two Phase 1111 defects. The fixtures deliberately carry other
/// shapes, so asserting `Ok()` would couple these tests to rules they are not
/// about — the `closureDefects` posture one family over.
let private embedDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.EmbedWithoutTitle _
            | PreEmitDefect.EmbedSandboxWeakened _
            | PreEmitDefect.EmbedSourceShape _
            | PreEmitDefect.EmbedInlinePermissionsDisallowed _
            | PreEmitDefect.EmbedUnsafeSrcDoc _ -> true
            | _ -> false)

let private themeScopeDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.UnsafeBoxThemeScope _ -> true
            | _ -> false)

let private themeScopeCodes (tree: Node<Msg>) : string list =
    themeScopeDefects tree
    |> List.map (fun d ->
        let code, _, _ = PreEmitValidate.describe d
        code)

let private embedCodes (tree: Node<Msg>) : string list =
    embedDefects tree
    |> List.map (fun d ->
        let code, _, _ = PreEmitValidate.describe d
        code)

[<Tests>]
let tests =
    testList
        "Fuaran.UI.PreEmitValidate"
        [ test "validate passes a clean tree with unique non-empty NodeIds" {
              let tree =
                  dashboard "root" [ markdown "summary" "Hello"; markdown "details" "Body" ]

              match PreEmitValidate.validate tree with
              | Ok() -> ()
              | Error defects -> failtestf "Expected Ok, got defects: %A" defects
          }

          test "validate flags duplicate NodeIds with the offending id + count" {
              let tree =
                  dashboard
                      "root"
                      [ markdown "duplicate" "one"
                        markdown "duplicate" "two"
                        markdown "duplicate" "three" ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  let dup =
                      defects
                      |> List.tryPick (fun d ->
                          match d with
                          | PreEmitDefect.DuplicateNodeId(id, count) -> Some(id, count)
                          | _ -> None)

                  Expect.equal dup (Some("duplicate", 3)) "DuplicateNodeId reports id and count"
              | Ok() -> failtest "Expected Error, got Ok"
          }

          test "validate flags empty NodeId strings" {
              let tree = dashboard "" [ markdown "child" "ok" ]

              match PreEmitValidate.validate tree with
              | Error defects -> Expect.contains defects PreEmitDefect.EmptyNodeId "EmptyNodeId reported"
              | Ok() -> failtest "Expected Error, got Ok"
          }

          test "validate collects all defects in one pass (no short-circuit)" {
              let tree =
                  dashboard "" [ markdown "dup" "First duplicate"; markdown "dup" "Second duplicate" ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains defects PreEmitDefect.EmptyNodeId "EmptyNodeId surfaced"

                  Expect.isTrue
                      (defects
                       |> List.exists (function
                           | PreEmitDefect.DuplicateNodeId("dup", _) -> true
                           | _ -> false))
                      "DuplicateNodeId surfaced"
              | Ok() -> failtest "Expected Error with multiple defects, got Ok"
          }

          // ──────────────────────────────────────────────────────────────
          // Tab-shape invariants: header / tag length match children;
          // ActiveTag presence requires TabTags presence.

          test "validate flags FUARAN047 when TabHeaders.Length ≠ Children.Length" {
              let tabsNode =
                  Fuaran.tabs
                      "results-tabs"
                      { Defaults.tabs<Msg> with
                          Children = [ markdown "overview" "Overview"; markdown "detail" "Detail" ]
                          TabHeaders =
                              Some
                                  [ { Defaults.tabHeader with
                                        Label = TextSource.Literal "Overview" } ] }

              let tree = dashboard "root" [ tabsNode ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  let header =
                      defects
                      |> List.tryPick (fun d ->
                          match d with
                          | PreEmitDefect.TabHeaderCountMismatch(id, hc, cc) -> Some(id, hc, cc)
                          | _ -> None)

                  Expect.equal
                      header
                      (Some("results-tabs", 1, 2))
                      "TabHeaderCountMismatch reports nodeId + 1 header + 2 children"
              | Ok() -> failtest "Expected FUARAN047 defect, got Ok"
          }

          test "validate flags FUARAN048 when TabTags.Length ≠ Children.Length" {
              let tabsNode =
                  Fuaran.tabs
                      "results-tabs"
                      { Defaults.tabs<Msg> with
                          Children = [ markdown "overview" "Overview"; markdown "detail" "Detail" ]
                          TabTags = Some [ "overview" ] }

              let tree = dashboard "root" [ tabsNode ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  let tag =
                      defects
                      |> List.tryPick (fun d ->
                          match d with
                          | PreEmitDefect.TabTagCountMismatch(id, tc, cc) -> Some(id, tc, cc)
                          | _ -> None)

                  Expect.equal
                      tag
                      (Some("results-tabs", 1, 2))
                      "TabTagCountMismatch reports nodeId + 1 tag + 2 children"
              | Ok() -> failtest "Expected FUARAN048 defect, got Ok"
          }

          test "validate flags FUARAN049 when ActiveTag is Some but TabTags is None" {
              let tabsNode =
                  Fuaran.tabs
                      "results-tabs"
                      { Defaults.tabs<Msg> with
                          Children = [ markdown "overview" "Overview" ]
                          ActiveTag = Some(Binding.Static(Some "overview")) }

              let tree = dashboard "root" [ tabsNode ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.TabActiveTagWithoutTags "results-tabs")
                      "TabActiveTagWithoutTags surfaced for results-tabs"
              | Ok() -> failtest "Expected FUARAN049 defect, got Ok"
          }

          test "validate passes a TabsSpec where TabHeaders + TabTags + ActiveTag align" {
              let tabsNode =
                  Fuaran.tabs
                      "results-tabs"
                      { Defaults.tabs<Msg> with
                          Children = [ markdown "overview" "Overview"; markdown "detail" "Detail" ]
                          TabHeaders =
                              Some
                                  [ { Defaults.tabHeader with
                                        Label = TextSource.Literal "Overview" }
                                    { Defaults.tabHeader with
                                        Label = TextSource.Literal "Detail" } ]
                          TabTags = Some [ "overview"; "detail" ]
                          // State-bound so the tag write-back default keeps the
                          // handler-free tabs live (FUARAN069 stays silent).
                          ActiveTag = Some(Binding.State("activeTab", Some "overview")) }

              let tree = dashboard "root" [ tabsNode ]

              match PreEmitValidate.validate tree with
              | Ok() -> ()
              | Error defects -> failtestf "Expected Ok for aligned Tabs spec, got: %A" defects
          }

          // ── FUARAN069 — inert-control check (Phase 426 write-back default) ──

          test "validate flags FUARAN069 for a handler-free form field over a non-writable binding" {
              let field: FormField<Msg> =
                  { Defaults.formField<Msg> with
                      Id = "inert-name"
                      Kind = FormFieldKind.Text(Some(FieldValue.ofText (Binding.Static(Some ""))), None) }

              let formNode =
                  Fuaran.form
                      "frm"
                      { Defaults.form<Msg> with
                          Fields = [ field ] }

              let tree = dashboard "root" [ formNode ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.InertControl("frm", "FormField(inert-name)"))
                      "InertControl surfaced for the static-bound handler-free field"
              | Ok() -> failtest "Expected FUARAN069 defect, got Ok"
          }

          // Phase 1648 — the READ-ONLY RATING, which the 1129 findings left as an
          // open question: decode admitted it and pre-emit refused it, and one of
          // the two had to be wrong. The renderers answer it — on this exact
          // predicate the server emits `fuaran-rating-static` with `role="img"`
          // and the client hands `RatingControl` `interactive = false` — so a
          // handler-less rating is a designed rendition, not an inert control.
          test "FUARAN069 exempts a read-only Rating — the renderers give it a rendition of its own" {
              let field: FormField<Msg> =
                  { Defaults.formField<Msg> with
                      Id = "score"
                      Kind = FormFieldKind.Rating(false, 5, None, Some(FieldValue.ofNumber (Binding.Static(Some 4.0)))) }

              let tree =
                  dashboard
                      "root"
                      [ Fuaran.form
                            "frm"
                            { Defaults.form<Msg> with
                                Fields = [ field ] } ]

              let inert =
                  match PreEmitValidate.validate tree with
                  | Ok() -> []
                  | Error defects ->
                      defects
                      |> List.filter (function
                          | PreEmitDefect.InertControl _ -> true
                          | _ -> false)

              Expect.isEmpty
                  inert
                  "a rating with no handler and a static value renders as `role=img` with the score as its label — refusing it would refuse a shape both renderers deliberately support"
          }

          test "FUARAN069 still flags a read-only Color — it has no static rendition" {
              // The exemption is Rating's alone, and this is what makes that
              // narrow rather than a hole: `<input type=\"color\">` IS the
              // control on every host, so a colour nobody can change is exactly
              // the inert control the rule describes.
              let field: FormField<Msg> =
                  { Defaults.formField<Msg> with
                      Id = "brand"
                      Kind = FormFieldKind.Color(None, Some(FieldValue.ofText (Binding.Static(Some "#336699")))) }

              let tree =
                  dashboard
                      "root"
                      [ Fuaran.form
                            "frm"
                            { Defaults.form<Msg> with
                                Fields = [ field ] } ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.InertControl("frm", "FormField(brand)"))
                      "the colour field is still inert"
              | Ok() -> failtest "Expected FUARAN069 for the handler-free colour field, got Ok"
          }

          test "validate passes a handler-free form field whose value is State-bound (write-back target)" {
              let field: FormField<Msg> =
                  { Defaults.formField<Msg> with
                      Id = "profile-name"
                      Kind = FormFieldKind.Text(Some(FieldValue.ofText (Binding.State("profileName", Some ""))), None) }

              let formNode =
                  Fuaran.form
                      "frm"
                      { Defaults.form<Msg> with
                          Fields = [ field ] }

              let tree = dashboard "root" [ formNode ]

              match PreEmitValidate.validate tree with
              | Ok() -> ()
              | Error defects -> failtestf "Expected Ok for a State-bound handler-free field, got: %A" defects
          }

          test "validate flags FUARAN069 for a dismissable modal with no OnDismiss and a static Open" {
              let modalNode =
                  Fuaran.modal
                      "confirm"
                      { Defaults.modal<Msg> with
                          Children = [ markdown "body" "Sure?" ] }

              let tree = dashboard "root" [ modalNode ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.InertControl("confirm", "Modal"))
                      "InertControl surfaced for the undismissable-in-practice modal"
              | Ok() -> failtest "Expected FUARAN069 defect, got Ok"
          }

          test "validate flags FUARAN082 for a Switch with duplicate match values" {
              let switchNode =
                  Fuaran.switch
                      "sw"
                      { Defaults.switch<Msg> with
                          On = Binding.State("view", None)
                          Cases =
                              [ { Match = Some "a"
                                  When = None
                                  Child = markdown "c1" "one" }
                                { Match = Some "a"
                                  When = None
                                  Child = markdown "c2" "two" } ]
                          Default = markdown "def" "none" }

              let tree = dashboard "root" [ switchNode ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.DuplicateSwitchMatch("sw", "a"))
                      "DuplicateSwitchMatch surfaced for the repeated match value"
              | Ok() -> failtest "Expected FUARAN082 defect, got Ok"
          }

          test "validate flags FUARAN083 for a Switch with an empty stateKey" {
              let switchNode =
                  Fuaran.switch
                      "sw"
                      { Defaults.switch<Msg> with
                          Cases =
                              [ { Match = Some "details"
                                  When = None
                                  Child = markdown "c1" "one" } ]
                          Default = markdown "def" "none" }

              let tree = dashboard "root" [ switchNode ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.UngroundedSwitchStateKey "sw")
                      "UngroundedSwitchStateKey surfaced for the empty stateKey"
              | Ok() -> failtest "Expected FUARAN083 defect, got Ok"
          }

          test "validate passes a Switch with distinct match values" {
              let switchNode =
                  Fuaran.switch
                      "sw"
                      { Defaults.switch<Msg> with
                          On = Binding.State("view", None)
                          Cases =
                              [ { Match = Some "details"
                                  When = None
                                  Child = markdown "c1" "one" }
                                { Match = Some "summary"
                                  When = None
                                  Child = markdown "c2" "two" } ]
                          Default = markdown "def" "none" }

              // The button is not incidental: a `Switch` selecting on a key
              // nothing can write is itself a finding (FUARAN103), so a fixture
              // asserting a CLEAN tree has to be a complete one.
              let writer =
                  Fuaran.button
                      "set-view"
                      { Defaults.button<Msg> with
                          Label = TextSource.Literal "Details"
                          OnClick = Some(Action.SetState("view", Some(Fuaran.Core.JStr "details"), None)) }

              let tree = dashboard "root" [ writer; switchNode ]

              match PreEmitValidate.validate tree with
              | Ok() -> ()
              | Error defects -> failtestf "Expected Ok for distinct-match Switch, got: %A" defects
          }

          test "validate passes handler-free tabs whose ActiveIndex is State-bound" {
              let tabsNode =
                  Fuaran.tabs
                      "panes"
                      { Defaults.tabs<Msg> with
                          Children = [ markdown "overview" "Overview" ]
                          ActiveIndex = Binding.State("activePane", Some 0) }

              let tree = dashboard "root" [ tabsNode ]

              match PreEmitValidate.validate tree with
              | Ok() -> ()
              | Error defects -> failtestf "Expected Ok for State-bound handler-free tabs, got: %A" defects
          }

          // ── FUARAN070 / FUARAN071 — Selection edge checks (Phase 427) ──

          test "validate flags FUARAN070 for a Binding.Selection naming a NodeId absent from the tree" {
              let detail =
                  Fuaran.metric
                      "detail"
                      { Defaults.metric with
                          Label = TextSource.Literal "Selected"
                          Value = Binding.Selection("no-such-grid", (fun (raw: obj) -> unbox raw), None, None) }

              let tree = dashboard "root" [ detail ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.DanglingSelection("detail", "no-such-grid"))
                      "DanglingSelection surfaced with reader + missing target"
              | Ok() -> failtest "Expected FUARAN070 defect, got Ok"
          }

          test "validate flags FUARAN071 for a Binding.Selection over a non-producer node" {
              let detail =
                  Fuaran.metric
                      "detail"
                      { Defaults.metric with
                          Label = TextSource.Literal "Selected"
                          Value = Binding.Selection("summary", (fun (raw: obj) -> unbox raw), None, None) }

              let tree = dashboard "root" [ markdown "summary" "Not a grid"; detail ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.SelectionOverNonProducer("detail", "summary"))
                      "SelectionOverNonProducer surfaced with reader + non-producer target"
              | Ok() -> failtest "Expected FUARAN071 defect, got Ok"
          }

          // ── Tidy-Up (Phase 932 follow-on) — the three read surfaces the shared
          // walk missed. Each of these trees passed validation BEFORE the
          // `BindingWalk` widening, because the reader sat somewhere `collect`
          // never descended into with `inUses` set. A dangling `Binding.Selection`
          // is the probe: FUARAN070 fires only if the walk actually reached it.
          //
          // The suite could not answer the blast-radius question on its own —
          // `PreEmitValidateTests` contained no `StateBehaviour` and no `SlotArg`
          // tree at all, so a green gate over the old walk was vacuous for two of
          // the three. These are that coverage.

          test "validate flags FUARAN070 for a dangling Selection inside a StateBehaviour OnEmpty subtree" {
              let orphan =
                  Fuaran.metric
                      "empty-detail"
                      { Defaults.metric with
                          Label = TextSource.Literal "Selected"
                          Value = Binding.Selection("no-such-grid", (fun (raw: obj) -> unbox raw), None, None) }

              let body =
                  { markdown "body" "Body" with
                      State =
                          Some
                              { OnEmpty = Some orphan
                                OnError = None
                                OnLoading = None } }

              match PreEmitValidate.validate (dashboard "root" [ body ]) with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.DanglingSelection("empty-detail", "no-such-grid"))
                      "an OnEmpty subtree is a real reader — the walk must descend into it"
              | Ok() -> failtest "Expected FUARAN070 from the OnEmpty subtree, got Ok"
          }

          test "validate flags FUARAN070 for a dangling Selection inside an OnLoading subtree" {
              let orphan =
                  Fuaran.metric
                      "loading-detail"
                      { Defaults.metric with
                          Label = TextSource.Literal "Selected"
                          Value = Binding.Selection("no-such-grid", (fun (raw: obj) -> unbox raw), None, None) }

              let body =
                  { markdown "body" "Body" with
                      State =
                          Some
                              { OnEmpty = None
                                OnError = None
                                OnLoading = Some orphan } }

              match PreEmitValidate.validate (dashboard "root" [ body ]) with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.DanglingSelection("loading-detail", "no-such-grid"))
                      "OnLoading is the sibling surface — both arms or neither"
              | Ok() -> failtest "Expected FUARAN070 from the OnLoading subtree, got Ok"
          }

          test "validate flags FUARAN070 for a dangling Selection inside a FragmentArg.SlotArg subtree" {
              let orphan =
                  Fuaran.metric
                      "slot-detail"
                      { Defaults.metric with
                          Label = TextSource.Literal "Selected"
                          Value = Binding.Selection("no-such-grid", (fun (raw: obj) -> unbox raw), None, None) }

              let refNode =
                  { Fuaran.fragmentRef "ref1" "card" with
                      Kind =
                          NodeKind.FragmentRef
                              { Name = "card"
                                Args = Some(Map.ofList [ "slot", FragmentArg.SlotArg orphan ]) } }

              match PreEmitValidate.validate (dashboard "root" [ refNode ]) with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.DanglingSelection("slot-detail", "no-such-grid"))
                      "a whole Node passed as a slot argument is not invisible to validation"
              | Ok() -> failtest "Expected FUARAN070 from the SlotArg subtree, got Ok"
          }

          test "validate flags FUARAN070 for a Switch whose SELECTOR is a dangling Selection" {
              // Phase 768 made `On` any Binding precisely so a branch could follow
              // the clicked row with no writer (closing 032/c6). That makes the
              // selector a Selection READ, and a dangling one is FUARAN070's case.
              let sw =
                  Fuaran.switch
                      "sw"
                      { Defaults.switch<Msg> with
                          On = Binding.Selection("no-such-grid", (fun (raw: obj) -> unbox (raw: obj)), None, None)
                          Cases =
                              [ { Match = Some "on"
                                  When = None
                                  Child = markdown "sw-on" "on" } ]
                          Default = markdown "sw-off" "off" }

              match PreEmitValidate.validate (dashboard "root" [ sw ]) with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.DanglingSelection("sw", "no-such-grid"))
                      "the Switch selector is a read, not a literal — the four-phase-stale comment's cost"
              | Ok() -> failtest "Expected FUARAN070 from the Switch selector, got Ok"
          }

          // ── The FOURTH surface of that Tidy-Up: bindings carried by an ACTION.
          //
          // `callsOfAction` harvested `Action.Call` endpoints and dropped the
          // rest, and `recordStateAction` routed a `SetState`'s `valueFrom` to
          // the STATE projection only — so a `valueFrom` binding on any other
          // channel contributed no usage at all, and the consumption-union
          // rules reasoned from a surface they had never looked at.
          //
          // Coverage first, because green was VACUOUS here in exactly the way
          // the earlier pass warned: `Fuaran.UI.Tests` held not one
          // `Action.SetState` carrying a `valueFrom` before these tests — the
          // only two in the repo were a corpus fixture builder and a decode
          // round-trip assertion, neither of which runs the validator.

          test "validate flags FUARAN070 for a dangling Selection inside an Action's valueFrom" {
              // The shape the corpus already carried and nothing reported:
              // `button-setstate-valuefrom` writes `chosen-id` from
              // `Binding.Selection("orders-grid", …)` — a wire fixture whose
              // isolated tree holds no such node.
              let writer =
                  Fuaran.button
                      "picker"
                      { Defaults.button<Msg> with
                          Label = TextSource.Literal "Track this order"
                          OnClick =
                              Some(
                                  Action.SetState(
                                      "chosen-id",
                                      None,
                                      Some(Binding.Selection("no-such-grid", (fun (raw: obj) -> unbox raw), None, None))
                                  )
                              ) }

              match PreEmitValidate.validate (dashboard "root" [ writer ]) with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.DanglingSelection("picker", "no-such-grid"))
                      "a dispatch-time read is still a read — the walk must descend an action's valueFrom"
              | Ok() -> failtest "Expected FUARAN070 from the Action valueFrom, got Ok"
          }

          test "FUARAN074 go-red check: a chip consumed ONLY by an Action's valueFrom is not decorative" {
              // The other direction, and the one that matters more: widening a
              // read surface must REMOVE false accusations as well as find real
              // defects. A button writing state from `$filters.dept` consumes
              // that chip — the chip is the reason the button has anything to
              // write.
              let chip =
                  Fuaran.filters
                      "chips"
                      [ { Defaults.filter with
                            Name = "dept"
                            Label = TextSource.Literal "dept"
                            Kind = FormFieldKind.Text(Some(FieldValue.ofText (Binding.Filter("dept", None))), None) } ]

              let writer =
                  Fuaran.button
                      "apply"
                      { Defaults.button<Msg> with
                          Label = TextSource.Literal "Apply"
                          OnClick = Some(Action.SetState("applied-dept", None, Some(Binding.Filter("dept", None)))) }

              let defects =
                  match PreEmitValidate.validate (dashboard "root" [ chip; writer ]) with
                  | Ok() -> []
                  | Error ds -> ds

              Expect.isFalse
                  (List.contains (PreEmitDefect.DecorativeFilter("chips", "dept")) defects)
                  "the button's valueFrom consumes the chip"
          }

          test "an Action's valueFrom is folded into each projection exactly ONCE" {
              // The hazard the widening introduces rather than closes.
              // `Seeds`, `InlineTables` and `TransformInertSources` are LISTS,
              // so folding the `valueFrom` into the state projection twice —
              // once on the action arm and once through the usage walk — would
              // report FUARAN105/106/107 twice for one slot, and the duplicate
              // would look like two defects in one tree.
              let writer =
                  Fuaran.button
                      "derive"
                      { Defaults.button<Msg> with
                          Label = TextSource.Literal "Derive"
                          OnClick =
                              Some(
                                  Action.SetState(
                                      "team-count",
                                      None,
                                      Some(
                                          Binding.Transform(
                                              TransformSource.Live(
                                                  Binding.State("members", None),
                                                  HostPrelude.TransformLive.emptySource
                                              ),
                                              groupCount,
                                              None
                                          )
                                      )
                                  )
                              ) }

              let facts = BindingWalk.collect (dashboard "root" [ writer ])

              Expect.equal
                  facts.StateKeys.TransformInertSources
                  [ "derive", "members" ]
                  "one inert source, recorded once"

              Expect.equal
                  (facts.Uses
                   |> List.filter (fun u ->
                       match u.Use with
                       | BindingWalk.BindingUse.TransformStateSource _ -> true
                       | _ -> false)
                   |> List.length)
                  1
                  "one usage, recorded once"
          }

          // ── FUARAN072 / FUARAN073 — Call result-target checks (Phase 428) ──

          test "validate flags FUARAN072 for a Call into a Query no reader binds (orphan fetch)" {
              let fetchButton =
                  Fuaran.button
                      "fetch"
                      { Defaults.button<Msg> with
                          Label = TextSource.Literal "Fetch"
                          OnClick = Some(Action.Call("/api/orders", None, Some(CallResultTarget.Query "orders"))) }

              let tree = dashboard "root" [ fetchButton ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.OrphanQueryFetch("fetch", "orders"))
                      "OrphanQueryFetch surfaced for the readerless query target"
              | Ok() -> failtest "Expected FUARAN072 defect, got Ok"
          }

          test "validate passes a Call into a Query a reader binds" {
              let fetchButton =
                  Fuaran.button
                      "fetch"
                      { Defaults.button<Msg> with
                          Label = TextSource.Literal "Fetch"
                          OnClick = Some(Action.Call("/api/orders", None, Some(CallResultTarget.Query "orders"))) }

              let reader =
                  Fuaran.metric
                      "orders-metric"
                      { Defaults.metric with
                          Label = TextSource.Literal "Orders"
                          Value = Binding.Query("orders", (fun (raw: obj) -> unbox raw), None) }

              let tree = dashboard "root" [ fetchButton; reader ]

              match PreEmitValidate.validate tree with
              | Ok() -> ()
              | Error defects -> failtestf "Expected Ok for a read query target, got: %A" defects
          }

          test "validate flags FUARAN073 for a Call with neither onResult nor into (dropped result)" {
              let fireButton =
                  Fuaran.button
                      "fire"
                      { Defaults.button<Msg> with
                          Label = TextSource.Literal "Ping"
                          OnClick = Some(Action.Call("/api/ping", None, None)) }

              let tree = dashboard "root" [ fireButton ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.CallResultDropped("fire", "/api/ping"))
                      "CallResultDropped surfaced for the fire-and-forget call"
              | Ok() -> failtest "Expected FUARAN073 defect, got Ok"
          }

          test "validate passes a master-detail pair (Selection over a DataGrid node)" {
              let grid: Node<Msg> =
                  { Id = "orders-grid"
                    Kind =
                      NodeKind.DataGrid(
                          { Defaults.dataGrid with
                              Source = Binding.Static(Some Seq.empty)
                              RowKeyField = Some "id" }
                      )
                    State = None
                    Style = None
                    Accessibility = None
                    Motion = Defaults.Motion.none
                    Fallback = None
                    ExtraAttributes = None
                    KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
                    Tooltip = None
                    Visible = None }

              let detail =
                  Fuaran.metric
                      "detail"
                      { Defaults.metric with
                          Label = TextSource.Literal "Selected"
                          Value = Binding.Selection("orders-grid", (fun (raw: obj) -> unbox raw), None, None) }

              let tree = dashboard "root" [ grid; detail ]

              match PreEmitValidate.validate tree with
              | Ok() -> ()
              | Error defects -> failtestf "Expected Ok for a valid master-detail pair, got: %A" defects
          }

          // ── Phase 640 — schema-grounded chart validation (FUARAN086–089) ──

          test "a chart field absent from an embedded table's schema fires ChartFieldUngrounded" {
              let table: Fuaran.Core.Table =
                  { Schema =
                      [ Fuaran.Core.Field.create "quarter" Fuaran.Core.ColumnType.StringType
                        Fuaran.Core.Field.create "revenue" Fuaran.Core.ColumnType.FloatType ]
                    Columns = [] }

              let chart: Node<Msg> =
                  Fuaran.chart
                      "cht"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Bar
                          Source =
                              Binding.Transform(TransformSource.Data(Fuaran.Core.DataSource.Embedded table), [], None)
                          XField = "quarter"
                          YFields = [ "revenu" ] } // typo — absent from the schema

              match PreEmitValidate.validate chart with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.ChartFieldUngrounded("cht", "revenu", [ "quarter"; "revenue" ]))
                      "the typo'd y-field is ungrounded, carrying the produced column set"
              | Ok() -> failtest "Expected ChartFieldUngrounded"
          }

          test "a grounded chart over an embedded table passes; a derived column grounds the chart that plots it" {
              let table: Fuaran.Core.Table =
                  { Schema =
                      [ Fuaran.Core.Field.create "quarter" Fuaran.Core.ColumnType.StringType
                        Fuaran.Core.Field.create "revenue" Fuaran.Core.ColumnType.FloatType ]
                    Columns = [] }

              let grounded: Node<Msg> =
                  Fuaran.chart
                      "cht"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Bar
                          Source =
                              Binding.Transform(TransformSource.Data(Fuaran.Core.DataSource.Embedded table), [], None)
                          XField = "quarter"
                          YFields = [ "revenue" ] }

              match PreEmitValidate.validate grounded with
              | Ok() -> ()
              | Error defects -> failtestf "Expected Ok for a grounded chart, got: %A" defects

              // Phase 1486 — a column the pipeline ADDS. Before the widening this
              // passed because the whole pipelined shape was unjudged; it passes
              // now because the walk names `variance` as produced. Since
              // Fuaran.Compute 0.37.0 the walk also TYPES it — `Col "revenue"` is
              // a float, so the derive is a float column — and a float plots.
              let piped: Node<Msg> =
                  Fuaran.chart
                      "cht2"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Bar
                          Source =
                              Binding.Transform(
                                  TransformSource.Data(Fuaran.Core.DataSource.Embedded table),
                                  [ Fuaran.Compute.Transform.Derive("variance", Fuaran.Compute.ColExpr.Col "revenue") ],
                                  None
                              )
                          XField = "quarter"
                          YFields = [ "variance" ] }

              match PreEmitValidate.validate piped with
              | Ok() -> ()
              | Error defects -> failtestf "Expected Ok for a chart plotting a derived column, got: %A" defects
          }

          // ── Fuaran.Compute 0.37.0 (its Phase 338) — a derived column is typed by its expression ──
          //
          // Until 0.37.0 the walk stated a derive's type only when it was a string, and every other
          // derive was data-dependent, so the chart rules stood down on it. The typer now decides
          // the column wherever the expression decides it, and the rules read that type like any
          // other: a decided numeric derive is judged as the number it is.
          test "a derived column's DECIDED type is judged: a temporal x-axis over an int derive is refused" {
              let table: Fuaran.Core.Table =
                  { Schema =
                      [ Fuaran.Core.Field.create "quarter" Fuaran.Core.ColumnType.StringType
                        Fuaran.Core.Field.create "units" Fuaran.Core.ColumnType.IntType ]
                    Columns = [] }

              let source =
                  Binding.Transform(
                      TransformSource.Data(Fuaran.Core.DataSource.Embedded table),
                      [ Fuaran.Compute.Transform.Derive(
                            "next",
                            Fuaran.Compute.ColExpr.Binary(
                                Fuaran.Compute.BinOp.Add,
                                Fuaran.Compute.ColExpr.Col "units",
                                Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Cell.Int 1)
                            )
                        ) ],
                      None
                  )

              let temporal: Node<Msg> =
                  Fuaran.chart
                      "cht"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Line
                          Source = source
                          XField = "next"
                          YFields = [ "units" ]
                          XScale = Some ChartXScale.Temporal }

              match PreEmitValidate.validate temporal with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.ChartTemporalXNotDate("cht", "next", "int"))
                      "an int derive under a date axis is refused, named by its decided type"
              | Ok() -> failtest "Expected ChartTemporalXNotDate over the int derive"

              // The same derive as a VALUE field plots: an int is numeric.
              let plotted: Node<Msg> =
                  Fuaran.chart
                      "cht2"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Bar
                          Source = source
                          XField = "quarter"
                          YFields = [ "next" ] }

              match PreEmitValidate.validate plotted with
              | Ok() -> ()
              | Error defects -> failtestf "Expected Ok for a chart plotting an int derive, got: %A" defects
          }

          // ── Phase 1486 — FUARAN086 widens to the schema walk ──
          //
          // The chart rule moves with FUARAN114: the window is no longer the
          // EMPTY pipeline but the schema `Fuaran.Compute.SchemaWalk` derives for the
          // whole one. Two directions and one restraint, the same three the grid
          // rule's tests carry.

          test "FUARAN086: a chart plotting a column the pipeline renames away is refused, naming the produced columns" {
              let table: Fuaran.Core.Table =
                  { Schema =
                      [ Fuaran.Core.Field.create "quarter" Fuaran.Core.ColumnType.StringType
                        Fuaran.Core.Field.create "revenue" Fuaran.Core.ColumnType.FloatType ]
                    Columns = [] }

              // `project` closes the set to exactly its output names, so
              // `revenue` no longer exists downstream — a fact the tree does not
              // show and the walk does.
              let renamedAway: Node<Msg> =
                  Fuaran.chart
                      "cht"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Bar
                          Source =
                              Binding.Transform(
                                  TransformSource.Data(Fuaran.Core.DataSource.Embedded table),
                                  [ Fuaran.Compute.Transform.Project [ "quarter", "quarter"; "revenue", "takings" ] ],
                                  None
                              )
                          XField = "quarter"
                          YFields = [ "revenue" ] }

              match PreEmitValidate.validate renamedAway with
              | Error defects ->
                  // The produced set is `quarter` + `takings`, and it is the half
                  // the tree does not show: under a pipeline the author cannot
                  // read off the chart what the source still offers, so a message
                  // naming only the field they wrote leaves them to re-derive by
                  // hand the walk this rule already performed.
                  Expect.contains
                      defects
                      (PreEmitDefect.ChartFieldUngrounded("cht", "revenue", [ "quarter"; "takings" ]))
                      "the renamed-away y-field is refused under a closed walk, carrying the PRODUCED column set"

                  let code, severity, message =
                      PreEmitValidate.describe (
                          PreEmitDefect.ChartFieldUngrounded("cht", "revenue", [ "quarter"; "takings" ])
                      )

                  Expect.equal code "FUARAN086" "the stable code"
                  Expect.equal severity Fuaran.Core.Severity.Error "FUARAN086 is an error, not an advisory"

                  Expect.isTrue
                      (message.Contains "[quarter, takings]")
                      "the message names what WAS produced, not only what was asked for"
              | Ok() -> failtest "Expected ChartFieldUngrounded for the renamed-away y-field"

              // The produced name plots, and its type survives the projection, so
              // FUARAN087 stays silent too.
              let renamed: Node<Msg> =
                  Fuaran.chart
                      "cht2"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Bar
                          Source =
                              Binding.Transform(
                                  TransformSource.Data(Fuaran.Core.DataSource.Embedded table),
                                  [ Fuaran.Compute.Transform.Project [ "quarter", "quarter"; "revenue", "takings" ] ],
                                  None
                              )
                          XField = "quarter"
                          YFields = [ "takings" ] }

              match PreEmitValidate.validate renamed with
              | Ok() -> ()
              | Error defects -> failtestf "Expected Ok for a chart plotting the produced name, got: %A" defects
          }

          test "FUARAN086 stands down where the produced schema is not derivable" {
              // The restraint the widening preserves. A `Ref` source names rows
              // the HOST resolves and the validator has no host, so the walk is
              // open and an absence there is an ignorance, never a fact.
              let refSourced: Node<Msg> =
                  Fuaran.chart
                      "cht"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Bar
                          Source =
                              Binding.Transform(
                                  TransformSource.Data(Fuaran.Core.DataSource.Ref "revenue-by-quarter"),
                                  [ Fuaran.Compute.Transform.Sort
                                        [ Fuaran.Compute.Slot.Lit "quarter", Fuaran.Compute.Asc ] ],
                                  None
                              )
                          XField = "quarter"
                          YFields = [ "revenue" ] }

              match PreEmitValidate.validate refSourced with
              | Ok() -> ()
              | Error defects -> failtestf "Expected Ok for a chart over an unresolvable Ref source, got: %A" defects
          }

          test "a string-typed y-field and a string-typed scatter x fire ChartFieldTypeMismatch" {
              let table: Fuaran.Core.Table =
                  { Schema =
                      [ Fuaran.Core.Field.create "name" Fuaran.Core.ColumnType.StringType
                        Fuaran.Core.Field.create "score" Fuaran.Core.ColumnType.FloatType ]
                    Columns = [] }

              let badY: Node<Msg> =
                  Fuaran.chart
                      "cht"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Bar
                          Source =
                              Binding.Transform(TransformSource.Data(Fuaran.Core.DataSource.Embedded table), [], None)
                          XField = "name"
                          YFields = [ "name" ] } // string column as a value series

              match PreEmitValidate.validate badY with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.ChartFieldTypeMismatch("cht", "name", "string"))
                      "string y-field flagged"
              | Ok() -> failtest "Expected ChartFieldTypeMismatch for the y-field"

              let badScatterX: Node<Msg> =
                  Fuaran.chart
                      "cht2"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Scatter
                          Source =
                              Binding.Transform(TransformSource.Data(Fuaran.Core.DataSource.Embedded table), [], None)
                          XField = "name" // scatter x must be numeric
                          YFields = [ "score" ] }

              match PreEmitValidate.validate badScatterX with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.ChartFieldTypeMismatch("cht2", "name", "string"))
                      "string scatter x flagged"
              | Ok() -> failtest "Expected ChartFieldTypeMismatch for the scatter x"

              // Phase 3127 — a histogram's x is where each bin starts, a number too.
              let badHistogramX: Node<Msg> =
                  Fuaran.chart
                      "cht3"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Histogram
                          Source =
                              Binding.Transform(TransformSource.Data(Fuaran.Core.DataSource.Embedded table), [], None)
                          XField = "name"
                          BinEndField = Some "score"
                          YFields = [ "score" ] }

              match PreEmitValidate.validate badHistogramX with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.ChartFieldTypeMismatch("cht3", "name", "string"))
                      "string bin start flagged"
              | Ok() -> failtest "Expected ChartFieldTypeMismatch for the bin start"
          }

          test "a withheld field is grounded (FUARAN086) and must be boolean (FUARAN171)" {
              // Phase 2809 (D38) — a row is withheld where the declared column holds
              // the boolean true, so the column must exist and, where its type is
              // decidable, be boolean: a text flag would never withhold anything.
              let table: Fuaran.Core.Table =
                  { Schema =
                      [ Fuaran.Core.Field.create "bin" Fuaran.Core.ColumnType.StringType
                        Fuaran.Core.Field.create "residual" Fuaran.Core.ColumnType.FloatType
                        Fuaran.Core.Field.create "suppressed" Fuaran.Core.ColumnType.BoolType
                        Fuaran.Core.Field.create "note" Fuaran.Core.ColumnType.StringType ]
                    Columns = [] }

              let chartWith (withheld: string) : Node<Msg> =
                  Fuaran.chart
                      "cht"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Bar
                          Source =
                              Binding.Transform(TransformSource.Data(Fuaran.Core.DataSource.Embedded table), [], None)
                          XField = "bin"
                          YFields = [ "residual" ]
                          WithheldField = Some withheld }

              match PreEmitValidate.validate (chartWith "suppressed") with
              | Ok() -> ()
              | Error defects -> failtestf "Expected Ok for a boolean withheld column, got: %A" defects

              match PreEmitValidate.validate (chartWith "absent") with
              | Error defects ->
                  Expect.isTrue
                      (defects
                       |> List.exists (fun d ->
                           match d with
                           | PreEmitDefect.ChartFieldUngrounded("cht", "absent", _) -> true
                           | _ -> false))
                      "a withheld field the rows lack is ungrounded"
              | Ok() -> failtest "Expected ChartFieldUngrounded for the withheld field"

              match PreEmitValidate.validate (chartWith "note") with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.ChartWithheldFieldNotBoolean("cht", "note", "string"))
                      "a text flag column is refused"
              | Ok() -> failtest "Expected ChartWithheldFieldNotBoolean for a text column"
          }

          test "an empty yFields is admitted over a Query and refused over anything else, by name (FUARAN168)" {
              let rows: Map<string, obj> seq =
                  Seq.ofList [ Map.ofList [ "day", ("Mon" :> obj); "a", (1.0 :> obj) ] ]

              let chartOver (kind: ChartKind) (source: Binding<Map<string, obj> seq>) : Node<Msg> =
                  Fuaran.chart
                      "c"
                      { Defaults.chart<Msg> with
                          Kind = kind
                          Source = source
                          XField = "day"
                          YFields = [] }

              let unnamed (node: Node<Msg>) =
                  match PreEmitValidate.validate node with
                  | Ok() -> []
                  | Error defects ->
                      defects
                      |> List.choose (function
                          | PreEmitDefect.ChartSeriesUnnamed(id, found) -> Some(id, found)
                          | _ -> None)

              let query = Binding.Query("trend", (fun _ -> rows), None)

              Expect.isEmpty (unnamed (chartOver ChartKind.Line query)) "a Query source derives its series"

              Expect.equal
                  (unnamed (chartOver ChartKind.Line (Binding.Static(Some rows))))
                  [ "c", "inline rows (a Static binding)" ]
                  "inline rows are refused by name"

              Expect.equal
                  (unnamed (chartOver ChartKind.Bar (Binding.State("rows", Some rows))))
                  [ "c", "a State binding" ]
                  "a tree-fed binding is refused by name"

              // A derived pie is counted when its rows arrive, so FUARAN088 does
              // not judge it pre-emit; over inline rows the finding is FUARAN168,
              // the root cause, not a zero-series pie.
              match PreEmitValidate.validate (chartOver ChartKind.Pie query) with
              | Error defects ->
                  Expect.isFalse
                      (defects
                       |> List.exists (function
                           | PreEmitDefect.ChartPieSeriesShape _ -> true
                           | _ -> false))
                      "a derived pie is not a zero-series pie"
              | Ok() -> ()

              match PreEmitValidate.validate (chartOver ChartKind.Pie (Binding.Static(Some rows))) with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.ChartSeriesUnnamed("c", "inline rows (a Static binding)"))
                      "FUARAN168"

                  Expect.isFalse
                      (defects
                       |> List.exists (function
                           | PreEmitDefect.ChartPieSeriesShape _ -> true
                           | _ -> false))
                      "not also FUARAN088"
              | Ok() -> failtest "Expected ChartSeriesUnnamed"
          }

          test "a multi-series pie fires ChartPieSeriesShape; stacked Line fires ChartStackedMeaningless" {
              let pie: Node<Msg> =
                  Fuaran.chart
                      "pie"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Pie
                          YFields = [ "a"; "b" ] }

              match PreEmitValidate.validate pie with
              | Error defects ->
                  Expect.contains defects (PreEmitDefect.ChartPieSeriesShape("pie", 2)) "two-series pie flagged"
              | Ok() -> failtest "Expected ChartPieSeriesShape"

              let stackedLine: Node<Msg> =
                  Fuaran.chart
                      "ln"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Line
                          YFields = [ "a" ]
                          Stacked = true }

              match PreEmitValidate.validate stackedLine with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.ChartStackedMeaningless("ln", "Line"))
                      "stacked Line flagged as dead intent"
              | Ok() -> failtest "Expected ChartStackedMeaningless"
          }

          // ── Phase 2655 — the declared colour scale (FUARAN169 / FUARAN170) ──

          test "FUARAN169: a scale on a kind other than Heatmap is refused; on a Heatmap it is admitted" {
              let scaled (kind: ChartKind) (yFields: string list) : Node<Msg> =
                  Fuaran.chart
                      "c"
                      { Defaults.chart<Msg> with
                          Kind = kind
                          YFields = yFields
                          Scale = Some(ChartScale.Sequential(None, None)) }

              match PreEmitValidate.validate (scaled ChartKind.Bar [ "a" ]) with
              | Error defects ->
                  Expect.contains defects (PreEmitDefect.ChartScaleMeaningless("c", "Bar")) "a Bar's scale is refused"
              | Ok() -> failtest "Expected ChartScaleMeaningless"

              let heatmapDefects =
                  match PreEmitValidate.validate (scaled ChartKind.Heatmap [ "row"; "value" ]) with
                  | Error defects -> defects
                  | Ok() -> []

              Expect.isFalse
                  (heatmapDefects
                   |> List.exists (fun d ->
                       match d with
                       | PreEmitDefect.ChartScaleMeaningless _
                       | PreEmitDefect.ChartHeatmapFieldShape _ -> true
                       | _ -> false))
                  "a two-field Heatmap with a scale is admitted"
          }

          // ── Phase 2654 (D39) — the mark channels' combination rules ──

          test "FUARAN172: a mark channel on a kind that does not read it is refused by name" {
              let chartOf (kind: ChartKind) (f: ChartSpec<Msg> -> ChartSpec<Msg>) : Node<Msg> =
                  Fuaran.chart
                      "ch"
                      (f
                          { Defaults.chart<Msg> with
                              Kind = kind
                              XField = "x"
                              YFields = [ "y" ] })

              let refusedOn (kind: ChartKind) f (channel: string) =
                  match PreEmitValidate.validate (chartOf kind f) with
                  | Error defects ->
                      Expect.isTrue
                          (defects
                           |> List.exists (fun d ->
                               match d with
                               | PreEmitDefect.ChartChannelKindUnsupported("ch", c, _, _) -> c = channel
                               | _ -> false))
                          (sprintf "%s refused on %A" channel kind)
                  | Ok() -> failtestf "Expected ChartChannelKindUnsupported for %s on %A" channel kind

              let admittedOn (kind: ChartKind) f (what: string) =
                  match PreEmitValidate.validate (chartOf kind f) with
                  | Error defects ->
                      Expect.isFalse
                          (defects
                           |> List.exists (fun d ->
                               match d with
                               | PreEmitDefect.ChartChannelKindUnsupported _ -> true
                               | _ -> false))
                          (sprintf "%s admitted on %A" what kind)
                  | Ok() -> ()

              let interval (s: ChartSpec<Msg>) =
                  { s with
                      Interval = Some { Low = "lo"; High = "hi" } }

              let size (s: ChartSpec<Msg>) = { s with SizeField = Some "n" }
              let path (s: ChartSpec<Msg>) = { s with PathField = Some "t" }

              let sortBy (s: ChartSpec<Msg>) =
                  { s with
                      SortBy =
                          Some
                              { Field = "y"
                                Direction = SortDirection.Desc } }

              let referenceX (s: ChartSpec<Msg>) =
                  { s with
                      Annotations = Some [ ChartAnnotation.ReferenceLineX(1.0, None) ] }

              refusedOn ChartKind.Pie interval "interval"
              refusedOn ChartKind.Bar size "sizeField"
              refusedOn ChartKind.Line path "pathField"
              refusedOn ChartKind.Area referenceX "a ReferenceLineX annotation"
              refusedOn ChartKind.Scatter sortBy "sortBy"

              for kind in [ ChartKind.Bar; ChartKind.Line; ChartKind.Area; ChartKind.Scatter ] do
                  admittedOn kind interval "interval"

              for f in [ size; path; referenceX ] do
                  admittedOn ChartKind.Scatter f "a Scatter channel"

              for kind in [ ChartKind.Bar; ChartKind.Line; ChartKind.Area; ChartKind.Pie ] do
                  admittedOn kind sortBy "sortBy"
          }

          test "FUARAN173: an interval belongs to exactly one series; FUARAN174: no sortBy on a temporal axis" {
              let chart (spec: ChartSpec<Msg>) : Node<Msg> = Fuaran.chart "ch" spec

              let twoSeries =
                  { Defaults.chart<Msg> with
                      Kind = ChartKind.Line
                      XField = "x"
                      YFields = [ "a"; "b" ]
                      Interval = Some { Low = "lo"; High = "hi" } }

              match PreEmitValidate.validate (chart twoSeries) with
              | Error defects ->
                  Expect.contains defects (PreEmitDefect.ChartIntervalSeriesShape("ch", 2)) "two series refused"
              | Ok() -> failtest "Expected ChartIntervalSeriesShape"

              let temporalSort =
                  { Defaults.chart<Msg> with
                      Kind = ChartKind.Line
                      XField = "day"
                      YFields = [ "v" ]
                      XScale = Some ChartXScale.Temporal
                      SortBy =
                          Some
                              { Field = "v"
                                Direction = SortDirection.Asc } }

              match PreEmitValidate.validate (chart temporalSort) with
              | Error defects ->
                  Expect.contains defects (PreEmitDefect.ChartSortByTemporal "ch") "temporal sort refused"
              | Ok() -> failtest "Expected ChartSortByTemporal"
          }

          // ── Phase 2843 (D86) — the layout members ──

          test "FUARAN172: a Horizontal orientation off a Bar, and a facet on a Pie or a Heatmap, are refused by name" {
              let chartOf (kind: ChartKind) (f: ChartSpec<Msg> -> ChartSpec<Msg>) : Node<Msg> =
                  Fuaran.chart
                      "ly"
                      (f
                          { Defaults.chart<Msg> with
                              Kind = kind
                              XField = "x"
                              YFields = (if kind = ChartKind.Heatmap then [ "r"; "v" ] else [ "y" ]) })

              let channelsOf kind f =
                  match PreEmitValidate.validate (chartOf kind f) with
                  | Error defects ->
                      defects
                      |> List.choose (fun d ->
                          match d with
                          | PreEmitDefect.ChartChannelKindUnsupported("ly", c, _, _) -> Some c
                          | _ -> None)
                  | Ok() -> []

              let horizontal (s: ChartSpec<Msg>) =
                  { s with
                      Orientation = Orientation.Horizontal }

              let facet (s: ChartSpec<Msg>) = { s with FacetField = Some "g" }

              for kind in
                  [ ChartKind.Line
                    ChartKind.Area
                    ChartKind.Scatter
                    ChartKind.Pie
                    ChartKind.Heatmap ] do
                  Expect.contains
                      (channelsOf kind horizontal)
                      "a Horizontal orientation"
                      (sprintf "Horizontal refused on %A" kind)

              Expect.isEmpty (channelsOf ChartKind.Bar horizontal) "a horizontal Bar is admitted"

              for kind in [ ChartKind.Pie; ChartKind.Heatmap ] do
                  Expect.contains (channelsOf kind facet) "facetField" (sprintf "a facet refused on %A" kind)

              for kind in [ ChartKind.Bar; ChartKind.Line; ChartKind.Area; ChartKind.Scatter ] do
                  Expect.isEmpty (channelsOf kind facet) (sprintf "a facet admitted on %A" kind)

              Expect.isEmpty
                  (channelsOf ChartKind.Line (fun s ->
                      { s with
                          Orientation = Orientation.Vertical }))
                  "Vertical is the default and refused nowhere"
          }

          test "FUARAN207: a horizontal Bar refuses an event marker, a range band and a temporal axis" {
              let horizontal (f: ChartSpec<Msg> -> ChartSpec<Msg>) : Node<Msg> =
                  Fuaran.chart
                      "hb"
                      (f
                          { Defaults.chart<Msg> with
                              Kind = ChartKind.Bar
                              XField = "x"
                              YFields = [ "y" ]
                              Orientation = Orientation.Horizontal })

              let declaredOf f =
                  match PreEmitValidate.validate (horizontal f) with
                  | Error defects ->
                      defects
                      |> List.choose (fun d ->
                          match d with
                          | PreEmitDefect.ChartHorizontalUnsupported("hb", what) -> Some what
                          | _ -> None)
                  | Ok() -> []

              Expect.equal
                  (declaredOf (fun s ->
                      { s with
                          Annotations = Some [ ChartAnnotation.EventMarker(ChartAnnotationX.Category "x1", None) ] }))
                  [ "an EventMarker annotation" ]
                  "an event marker"

              Expect.equal
                  (declaredOf (fun s ->
                      { s with
                          Annotations =
                              Some [ ChartAnnotation.RangeBand(ChartAnnotationRange.ValueRange(1.0, 2.0), None) ] }))
                  [ "a RangeBand annotation" ]
                  "a range band"

              Expect.equal
                  (declaredOf (fun s ->
                      { s with
                          XScale = Some ChartXScale.Temporal }))
                  [ "a temporal x axis" ]
                  "a temporal axis"

              Expect.isEmpty
                  (declaredOf (fun s ->
                      { s with
                          Annotations = Some [ ChartAnnotation.ReferenceLine(1.0, None) ] }))
                  "a reference line is drawn, vertical"

              match
                  PreEmitValidate.validate (
                      Fuaran.chart
                          "vb"
                          { Defaults.chart<Msg> with
                              Kind = ChartKind.Bar
                              XField = "x"
                              YFields = [ "y" ]
                              XScale = Some ChartXScale.Temporal }
                  )
              with
              | Error defects ->
                  Expect.isFalse
                      (defects
                       |> List.exists (fun d ->
                           match d with
                           | PreEmitDefect.ChartHorizontalUnsupported _ -> true
                           | _ -> false))
                      "a vertical temporal Bar is untouched"
              | Ok() -> ()

              let row = PreEmitValidate.DefectCodes.rowOf "ChartHorizontalUnsupported"
              Expect.equal row.Code "FUARAN207" "the code"
          }

          // ── Phase 3126 (D90) — the stated series, the right axis, shares and facts ──

          test "a chart's series: what each member refuses, by code and by name" {
              let bar field =
                  { Defaults.chartSeries field with
                      Kind = Some ChartSeriesKind.Bar }

              let line field =
                  { Defaults.chartSeries field with
                      Kind = Some ChartSeriesKind.Line }

              let right (s: ChartSeriesSpec) =
                  { s with
                      Axis = Some ChartSeriesAxis.Secondary }

              let ends: ChartInterval option = Some { Low = "lo"; High = "hi" }

              let chart: ChartSpec<Msg> =
                  { Defaults.chart<Msg> with
                      Kind = ChartKind.Bar
                      XField = "x"
                      Series = Some [ bar "a"; right (line "b") ] }

              let ofYFields =
                  { chart with
                      YFields = [ "a"; "b" ]
                      Series = None }

              let found (spec: ChartSpec<Msg>) =
                  match PreEmitValidate.validate (Fuaran.chart "c" spec) with
                  | Ok() -> []
                  | Error defects ->
                      defects
                      |> List.map PreEmitValidate.describe
                      |> List.map (fun (code, _, message) -> code, message)
                      // The empty static source every case here carries has no
                      // column to ground, and says so of none.
                      |> List.filter (fun (code, _) -> code <> "FUARAN086")

              let refused (code: string) (words: string) (spec: ChartSpec<Msg>) =
                  Expect.isTrue
                      (found spec
                       |> List.exists (fun (c, message) -> c = code && message.Contains words))
                      (sprintf "%s naming '%s' — found %A" code words (found spec))

              let admitted (what: string) (spec: ChartSpec<Msg>) = Expect.isEmpty (found spec) what

              admitted "a bar with a line on the right axis" chart
              admitted "yFields as they were" ofYFields

              for kind in [ ChartKind.Pie; ChartKind.Scatter; ChartKind.Heatmap ] do
                  refused "FUARAN172" "series" { chart with Kind = kind }

                  refused
                      "FUARAN172"
                      "normalized"
                      { chart with
                          Kind = kind
                          Normalized = true }

              refused
                  "FUARAN172"
                  "series[1].stackGroup"
                  { chart with
                      Series = Some [ bar "a"; { line "b" with StackGroup = Some "g" } ] }

              refused
                  "FUARAN172"
                  "series[1].factField"
                  { chart with
                      Series = Some [ bar "a"; { line "b" with FactField = Some "f" } ] }

              refused
                  "FUARAN172"
                  "factField"
                  { ofYFields with
                      Kind = ChartKind.Line
                      FactField = Some "f" }

              refused
                  "FUARAN172"
                  "factField"
                  { chart with
                      Series = Some [ line "a" ]
                      FactField = Some "f" }

              admitted "a fact on a chart with a bar in it" { chart with FactField = Some "f" }

              refused "FUARAN208" "empty series list" { chart with Series = Some [] }
              refused "FUARAN208" "both yFields and series" { chart with YFields = [ "a" ] }

              refused
                  "FUARAN208"
                  "'a' in 2 series"
                  { chart with
                      Series = Some [ bar "a"; line "a" ] }

              refused "FUARAN208" "interval beside series" { chart with Interval = ends }

              admitted
                  "an interval on each series"
                  { chart with
                      Series = Some [ { bar "a" with Interval = ends }; { line "b" with Interval = ends } ] }

              refused
                  "FUARAN208"
                  "'a', which is stacked"
                  { chart with
                      Series =
                          Some
                              [ { bar "a" with
                                    Interval = ends
                                    StackGroup = Some "g" }
                                bar "b" ] }

              refused
                  "FUARAN209"
                  "y2Title"
                  { ofYFields with
                      Y2Title = Some(TextSource.Literal "Rate") }

              refused
                  "FUARAN209"
                  "y2Format"
                  { chart with
                      Series = Some [ bar "a" ]
                      Y2Format = Some(Format.Percent(Some 1)) }

              refused
                  "FUARAN209"
                  "every series"
                  { chart with
                      Series = Some [ right (bar "a"); right (line "b") ] }

              refused "FUARAN209" "facet grid" { chart with FacetField = Some "g" }

              refused
                  "FUARAN207"
                  "the line series 'b'"
                  { chart with
                      Orientation = Orientation.Horizontal
                      Series = Some [ bar "a"; line "b" ] }

              refused
                  "FUARAN207"
                  "the right-axis series 'b'"
                  { chart with
                      Orientation = Orientation.Horizontal
                      Series = Some [ bar "a"; right (bar "b") ] }

              admitted
                  "a horizontal chart of bars"
                  { chart with
                      Orientation = Orientation.Horizontal
                      Series = Some [ bar "a"; bar "b" ] }

              refused "FUARAN210" "stacks nothing" { chart with Normalized = true }
              refused "FUARAN210" "stacks nothing" { ofYFields with Normalized = true }

              admitted
                  "shares of a stacked chart"
                  { ofYFields with
                      Normalized = true
                      Stacked = true }

              admitted
                  "shares with a line on the right axis"
                  { chart with
                      Normalized = true
                      Stacked = true
                      Series = Some [ bar "a"; bar "c"; right (line "b") ] }

              refused
                  "FUARAN210"
                  "'b' against the left axis"
                  { chart with
                      Normalized = true
                      Stacked = true
                      Series = Some [ bar "a"; line "b" ] }

              refused
                  "FUARAN210"
                  "'b' on the right axis"
                  { chart with
                      Normalized = true
                      Stacked = true
                      Series = Some [ bar "a"; right (bar "b") ] }

              let rows value withheld =
                  Binding.Static(
                      Some(
                          seq {
                              Map.ofList
                                  [ "x", ("q" :> obj)
                                    "a", (1.0 :> obj)
                                    "b", ((value: float) :> obj)
                                    "w", ((withheld: bool) :> obj) ]
                          }
                      )
                  )

              let shares =
                  { ofYFields with
                      Normalized = true
                      Stacked = true
                      WithheldField = Some "w" }

              refused "FUARAN210" "-3 in 'b'" { shares with Source = rows -3.0 false }

              refused
                  "FUARAN210"
                  "at 50, which is no share"
                  { shares with
                      Annotations = Some [ ChartAnnotation.ReferenceLine(50.0, None) ] }

              refused
                  "FUARAN210"
                  "at 1.2, which is no share"
                  { shares with
                      Annotations = Some [ ChartAnnotation.RangeBand(ChartAnnotationRange.ValueRange(0.9, 1.2), None) ] }

              admitted
                  "a line at a half and an event of the x axis"
                  { ofYFields with
                      Normalized = true
                      Stacked = true
                      Annotations =
                          Some
                              [ ChartAnnotation.ReferenceLine(0.5, None)
                                ChartAnnotation.RangeBand(ChartAnnotationRange.ValueRange(0.0, 1.0), None) ] }

              Expect.isFalse
                  (found { shares with Source = rows -3.0 true }
                   |> List.exists (fun (c, _) -> c = "FUARAN210"))
                  "a withheld row's value is not judged, nor named"

              Expect.isFalse
                  (found
                      { chart with
                          Kind = ChartKind.Line
                          Stacked = true
                          Series = Some [ bar "a"; bar "b" ] }
                   |> List.exists (fun (c, _) -> c = "FUARAN089"))
                  "stacked is read by a Line chart's bars"
          }

          test "a series' columns are grounded where they are named (FUARAN086, FUARAN087)" {
              let table: Fuaran.Core.Table =
                  { Schema =
                      [ Fuaran.Core.Field.create "x" Fuaran.Core.ColumnType.StringType
                        Fuaran.Core.Field.create "y" Fuaran.Core.ColumnType.FloatType ]
                    Columns = [] }

              let spec: ChartSpec<Msg> =
                  { Defaults.chart<Msg> with
                      Kind = ChartKind.Bar
                      XField = "x"
                      Source = Binding.Transform(TransformSource.Data(Fuaran.Core.DataSource.Embedded table), [], None)
                      FactField = Some "nope"
                      Series =
                          Some
                              [ { Defaults.chartSeries "y" with
                                    Interval = Some { Low = "x"; High = "y" }
                                    FactField = Some "x" }
                                Defaults.chartSeries "gone" ] }

              match PreEmitValidate.validate (Fuaran.chart "c" spec) with
              | Ok() -> failtest "expected ungrounded columns"
              | Error defects ->
                  let ungrounded =
                      defects
                      |> List.choose (function
                          | PreEmitDefect.ChartFieldUngrounded(_, f, _) -> Some f
                          | _ -> None)

                  Expect.equal
                      (Set.ofList ungrounded)
                      (Set.ofList [ "nope"; "gone" ])
                      "both missing columns, and no other"

                  Expect.contains
                      defects
                      (PreEmitDefect.ChartFieldTypeMismatch("c", "x", "string"))
                      "an interval's end is read as a number"
          }

          test "FUARAN211: a strokeDash that is not a dash, through a group, once for one problem" {
              let shape dash =
                  Shape.Line(
                      0.0,
                      0.0,
                      1.0,
                      1.0,
                      { Defaults.drawStyle with
                          StrokeDash = Some dash }
                  )

              let problems shapes =
                  match
                      PreEmitValidate.validate (
                          Fuaran.drawing
                              "d"
                              { MinX = 0.0
                                MinY = 0.0
                                Width = 1.0
                                Height = 1.0 }
                              shapes
                      )
                  with
                  | Ok() -> []
                  | Error defects ->
                      defects
                      |> List.choose (function
                          | PreEmitDefect.DrawingStrokeDashInvalid("d", p) -> Some p
                          | _ -> None)

              Expect.isEmpty (problems [ shape [ 6.0; 4.0 ]; shape [ 1.0 ] ]) "two dashes"

              Expect.equal
                  (problems [ shape []; Shape.Group([ shape [] ], Defaults.drawStyle) ])
                  [ "holds no length" ]
                  "empty, once"

              Expect.equal (problems [ shape (List.replicate 9 1.0) ]) [ "holds 9 lengths" ] "too many"
              Expect.equal (problems [ shape [ 4.0; 0.0 ] ]) [ "holds the length 0" ] "zero"
              Expect.equal (problems [ shape [ nan ] ]) [ "holds a length that is not a finite number" ] "not finite"
          }

          test "a facet column is grounded (FUARAN086), of any type" {
              let table: Fuaran.Core.Table =
                  { Schema =
                      [ Fuaran.Core.Field.create "x" Fuaran.Core.ColumnType.StringType
                        Fuaran.Core.Field.create "y" Fuaran.Core.ColumnType.FloatType
                        Fuaran.Core.Field.create "region" Fuaran.Core.ColumnType.StringType
                        Fuaran.Core.Field.create "year" Fuaran.Core.ColumnType.IntType ]
                    Columns = [] }

              let faceted (field: string) : Node<Msg> =
                  Fuaran.chart
                      "fc"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Bar
                          Source =
                              Binding.Transform(TransformSource.Data(Fuaran.Core.DataSource.Embedded table), [], None)
                          XField = "x"
                          YFields = [ "y" ]
                          FacetField = Some field }

              for f in [ "region"; "year" ] do
                  match PreEmitValidate.validate (faceted f) with
                  | Ok() -> ()
                  | Error defects -> failtestf "Expected Ok for the facet column %s, got: %A" f defects

              match PreEmitValidate.validate (faceted "absent") with
              | Error defects ->
                  Expect.isTrue
                      (defects
                       |> List.exists (fun d ->
                           match d with
                           | PreEmitDefect.ChartFieldUngrounded("fc", "absent", _) -> true
                           | _ -> false))
                      "an absent facet column is ungrounded"
              | Ok() -> failtest "Expected ChartFieldUngrounded for the facet column"
          }

          test "a channel's columns are grounded (FUARAN086) and numeric (FUARAN087)" {
              let table: Fuaran.Core.Table =
                  { Schema =
                      [ Fuaran.Core.Field.create "x" Fuaran.Core.ColumnType.FloatType
                        Fuaran.Core.Field.create "y" Fuaran.Core.ColumnType.FloatType
                        Fuaran.Core.Field.create "lo" Fuaran.Core.ColumnType.FloatType
                        Fuaran.Core.Field.create "hi" Fuaran.Core.ColumnType.FloatType
                        Fuaran.Core.Field.create "fans" Fuaran.Core.ColumnType.IntType
                        Fuaran.Core.Field.create "note" Fuaran.Core.ColumnType.StringType ]
                    Columns = [] }

              let scatter (f: ChartSpec<Msg> -> ChartSpec<Msg>) : Node<Msg> =
                  Fuaran.chart
                      "sc"
                      (f
                          { Defaults.chart<Msg> with
                              Kind = ChartKind.Scatter
                              Source =
                                  Binding.Transform(
                                      TransformSource.Data(Fuaran.Core.DataSource.Embedded table),
                                      [],
                                      None
                                  )
                              XField = "x"
                              YFields = [ "y" ] })

              let grounded =
                  scatter (fun s ->
                      { s with
                          Interval = Some { Low = "lo"; High = "hi" }
                          SizeField = Some "fans"
                          PathField = Some "fans" })

              match PreEmitValidate.validate grounded with
              | Ok() -> ()
              | Error defects -> failtestf "Expected Ok for grounded numeric channels, got: %A" defects

              match PreEmitValidate.validate (scatter (fun s -> { s with SizeField = Some "absent" })) with
              | Error defects ->
                  Expect.isTrue
                      (defects
                       |> List.exists (fun d ->
                           match d with
                           | PreEmitDefect.ChartFieldUngrounded("sc", "absent", _) -> true
                           | _ -> false))
                      "an absent size column is ungrounded"
              | Ok() -> failtest "Expected ChartFieldUngrounded for the size column"

              match PreEmitValidate.validate (scatter (fun s -> { s with PathField = Some "note" })) with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.ChartFieldTypeMismatch("sc", "note", "string"))
                      "a text path order is refused"
              | Ok() -> failtest "Expected ChartFieldTypeMismatch for the path column"
          }

          test "an x reference line is finite (FUARAN137) and numeric on its axis (FUARAN139)" {
              let scatter (temporal: bool) (v: float) : Node<Msg> =
                  Fuaran.chart
                      "sc"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Scatter
                          XField = "x"
                          YFields = [ "y" ]
                          XScale = (if temporal then Some ChartXScale.Temporal else None)
                          Annotations = Some [ ChartAnnotation.ReferenceLineX(v, None) ] }

              match PreEmitValidate.validate (scatter false nan) with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.ChartAnnotationNonFinite("sc", "x reference line 0", "NaN"))
                      "a NaN x line refused"
              | Ok() -> failtest "Expected ChartAnnotationNonFinite"

              match PreEmitValidate.validate (scatter true 3.0) with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.ChartAnnotationAxisMismatch("sc", "x reference line 0", "numeric", "temporal"))
                      "a numeric x line on a temporal axis refused"
              | Ok() -> failtest "Expected ChartAnnotationAxisMismatch"
          }

          test "FUARAN170: a Heatmap names exactly its row field and its value field" {
              for fields in [ [ "row" ]; [ "row"; "value"; "extra" ] ] do
                  let heatmap: Node<Msg> =
                      Fuaran.chart
                          "hm"
                          { Defaults.chart<Msg> with
                              Kind = ChartKind.Heatmap
                              YFields = fields }

                  match PreEmitValidate.validate heatmap with
                  | Error defects ->
                      Expect.contains
                          defects
                          (PreEmitDefect.ChartHeatmapFieldShape("hm", fields.Length))
                          (sprintf "%d fields refused" fields.Length)
                  | Ok() -> failtest "Expected ChartHeatmapFieldShape"
          }

          test
              "FUARAN087: a Heatmap allows a categorical row field (yFields[0]) while requiring a numeric value field (yFields[1])" {
              let table: Fuaran.Core.Table =
                  { Schema =
                      [ Fuaran.Core.Field.create "month" Fuaran.Core.ColumnType.StringType
                        Fuaran.Core.Field.create "region" Fuaran.Core.ColumnType.StringType
                        Fuaran.Core.Field.create "surplus" Fuaran.Core.ColumnType.FloatType ]
                    Columns = [] }

              let source =
                  Binding.Transform(TransformSource.Data(Fuaran.Core.DataSource.Embedded table), [], None)

              let validHeatmap: Node<Msg> =
                  Fuaran.chart
                      "hm-valid"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Heatmap
                          Source = source
                          XField = "month"
                          YFields = [ "region"; "surplus" ] }

              Expect.equal
                  (PreEmitValidate.validate validHeatmap)
                  (Ok())
                  "Heatmap with StringType row field at yFields[0] and FloatType value at yFields[1] passes cleanly"

              let ungroundedRow: Node<Msg> =
                  Fuaran.chart
                      "hm-missing-row"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Heatmap
                          Source = source
                          XField = "month"
                          YFields = [ "missing_region"; "surplus" ] }

              match PreEmitValidate.validate ungroundedRow with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.ChartFieldUngrounded(
                          "hm-missing-row",
                          "missing_region",
                          [ "month"; "region"; "surplus" ]
                      ))
                      "ungrounded Heatmap row field still fires FUARAN086"
              | Ok() -> failtest "Expected ChartFieldUngrounded for missing Heatmap row field"

              let badValueField: Node<Msg> =
                  Fuaran.chart
                      "hm-bad-value"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Heatmap
                          Source = source
                          XField = "month"
                          YFields = [ "region"; "month" ] }

              match PreEmitValidate.validate badValueField with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.ChartFieldTypeMismatch("hm-bad-value", "month", "string"))
                      "non-numeric Heatmap value field at yFields[1] still fires FUARAN087"
              | Ok() -> failtest "Expected ChartFieldTypeMismatch for non-numeric Heatmap value field"
          }

          // ── Phase 882 — the temporal axis's grounding rule (FUARAN097) ──
          //
          // The temporal axis is DECLARED, so the declaration is groundable —
          // which is the whole reason it is a declaration rather than an
          // inference. These are the accept/reject pair the rule turns on.

          test "FUARAN097: a temporal x-axis over a non-date column is REFUSED, not coerced" {
              let table: Fuaran.Core.Table =
                  { Schema =
                      [ Fuaran.Core.Field.create "quarter" Fuaran.Core.ColumnType.StringType
                        Fuaran.Core.Field.create "revenue" Fuaran.Core.ColumnType.FloatType ]
                    Columns = [] }

              let bad: Node<Msg> =
                  Fuaran.chart
                      "cht"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Line
                          Source =
                              Binding.Transform(TransformSource.Data(Fuaran.Core.DataSource.Embedded table), [], None)
                          XField = "quarter" // a STRING column under a date axis
                          YFields = [ "revenue" ]
                          XScale = Some ChartXScale.Temporal }

              match PreEmitValidate.validate bad with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.ChartTemporalXNotDate("cht", "quarter", "string"))
                      "a string column under a temporal axis is refused"

                  let code, severity, message =
                      describe (PreEmitDefect.ChartTemporalXNotDate("cht", "quarter", "string"))

                  Expect.equal code "FUARAN097" "stable code"

                  Expect.equal
                      severity
                      Fuaran.Core.Severity.Error
                      "an Error: silent coercion would draw every point on 1970-01-01"

                  Expect.stringContains message "temporal x-axis" "the message names what was declared"
                  Expect.stringContains message "drop xScale" "and states the two ways out"
              | Ok() -> failtest "Expected ChartTemporalXNotDate"

              // A NUMERIC column is refused for the same reason — the rule is
              // "not a date", not "not a string": an int column of 20260115 is
              // exactly the plausible near-miss a coercion would have swallowed.
              let numericX: Node<Msg> =
                  Fuaran.chart
                      "cht2"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Line
                          Source =
                              Binding.Transform(
                                  TransformSource.Data(
                                      Fuaran.Core.DataSource.Embedded
                                          { Schema =
                                              [ Fuaran.Core.Field.create "stamp" Fuaran.Core.ColumnType.IntType
                                                Fuaran.Core.Field.create "revenue" Fuaran.Core.ColumnType.FloatType ]
                                            Columns = [] }
                                  ),
                                  [],
                                  None
                              )
                          XField = "stamp"
                          YFields = [ "revenue" ]
                          XScale = Some ChartXScale.Temporal }

              match PreEmitValidate.validate numericX with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.ChartTemporalXNotDate("cht2", "stamp", "int"))
                      "an int column is not a date either"
              | Ok() -> failtest "Expected ChartTemporalXNotDate for the int column"
          }

          // ── Phase 1492 (§4l) — the range band's ORDER rule (FUARAN141), and
          //    the three grounding codes it SHARES with the event marker ──
          //
          // Shared rather than duplicated. A band's x end is an address and
          // fails exactly the three ways a marker's does, so a second code per
          // failure would say the same thing twice and leave a fourth member to
          // say it a third time — the cost §4l's one-union decision was taken to
          // avoid, applied to the code space rather than to the wire.
          //
          // What only a PAIR can get wrong is the order, and that is FUARAN141.

          let bandChart (kind: ChartKind) (temporal: bool) (anns: ChartAnnotation list) : Node<Msg> =
              let rows: Row seq =
                  if temporal then
                      Seq.ofList
                          [ Map.ofList
                                [ "day", Unchecked.nonNull (box "2026-01-05")
                                  "sessions", Unchecked.nonNull (box 40.0) ]
                            Map.ofList
                                [ "day", Unchecked.nonNull (box "2026-02-05")
                                  "sessions", Unchecked.nonNull (box 65.0) ]
                            Map.ofList
                                [ "day", Unchecked.nonNull (box "2026-03-05")
                                  "sessions", Unchecked.nonNull (box 55.0) ] ]
                  else
                      Seq.ofList
                          [ Map.ofList
                                [ "quarter", Unchecked.nonNull (box "Q1")
                                  "revenue", Unchecked.nonNull (box 120.0) ]
                            Map.ofList
                                [ "quarter", Unchecked.nonNull (box "Q2")
                                  "revenue", Unchecked.nonNull (box 150.0) ]
                            Map.ofList
                                [ "quarter", Unchecked.nonNull (box "Q3")
                                  "revenue", Unchecked.nonNull (box 90.0) ]
                            Map.ofList
                                [ "quarter", Unchecked.nonNull (box "Q4")
                                  "revenue", Unchecked.nonNull (box 175.0) ] ]

              Fuaran.chart
                  "cht"
                  { Defaults.chart<Msg> with
                      Kind = kind
                      Source = Binding.Static(Some rows)
                      XField = (if temporal then "day" else "quarter")
                      YFields = [ (if temporal then "sessions" else "revenue") ]
                      XScale = (if temporal then Some ChartXScale.Temporal else Option.None)
                      Annotations = Some anns }

          let bandCodes (node: Node<Msg>) : string list =
              match PreEmitValidate.validate node with
              | Ok() -> []
              | Error defects ->
                  defects
                  |> List.map (fun d ->
                      let code, _, _ = describe d
                      code)

          test "FUARAN141: a backwards band is refused on each of the three address forms" {
              // The VALUE pair — decided by arithmetic, so no window is needed
              // and the rule is total over every source shape.
              Expect.equal
                  (bandCodes (
                      bandChart
                          ChartKind.Bar
                          false
                          [ ChartAnnotation.RangeBand(ChartAnnotationRange.ValueRange(260.0, 200.0), Option.None) ]
                  ))
                  [ "FUARAN141" ]
                  "a value pair running high-to-low is backwards"

              // The CATEGORY pair — decided by the ROWS, which is why this arm
              // is decided here and not at the wire boundary: a band axis's
              // order IS the row order, and no local property of two strings
              // knows it.
              Expect.equal
                  (bandCodes (
                      bandChart
                          ChartKind.Bar
                          false
                          [ ChartAnnotation.RangeBand(
                                ChartAnnotationRange.XRange(
                                    ChartAnnotationX.Category "Q3",
                                    ChartAnnotationX.Category "Q2"
                                ),
                                Option.None
                            ) ]
                  ))
                  [ "FUARAN141" ]
                  "a category pair naming a later band first is backwards"

              // The DATE pair — decided by the calendar.
              Expect.equal
                  (bandCodes (
                      bandChart
                          ChartKind.Line
                          true
                          [ ChartAnnotation.RangeBand(
                                ChartAnnotationRange.XRange(
                                    ChartAnnotationX.Date "2026-03-01",
                                    ChartAnnotationX.Date "2026-02-01"
                                ),
                                Option.None
                            ) ]
                  ))
                  [ "FUARAN141" ]
                  "a date pair running later-to-earlier is backwards"

              // …and every ORDERED counterpart passes clean. Without this half
              // the three above would pass against a rule that fired on
              // everything. Note the EQUAL-ends case: `from > to` is the rule,
              // so a band of one quarter is ordered rather than degenerate.
              let valueOk =
                  bandChart
                      ChartKind.Bar
                      false
                      [ ChartAnnotation.RangeBand(ChartAnnotationRange.ValueRange(200.0, 260.0), Option.None) ]

              let categoryOk =
                  bandChart
                      ChartKind.Bar
                      false
                      [ ChartAnnotation.RangeBand(
                            ChartAnnotationRange.XRange(ChartAnnotationX.Category "Q2", ChartAnnotationX.Category "Q3"),
                            Option.None
                        ) ]

              let categorySingleton =
                  bandChart
                      ChartKind.Bar
                      false
                      [ ChartAnnotation.RangeBand(
                            ChartAnnotationRange.XRange(ChartAnnotationX.Category "Q2", ChartAnnotationX.Category "Q2"),
                            Option.None
                        ) ]

              let dateOk =
                  bandChart
                      ChartKind.Line
                      true
                      [ ChartAnnotation.RangeBand(
                            ChartAnnotationRange.XRange(
                                ChartAnnotationX.Date "2026-02-01",
                                ChartAnnotationX.Date "2026-03-01"
                            ),
                            Option.None
                        ) ]

              for ordered in [ valueOk; categoryOk; categorySingleton; dateOk ] do
                  Expect.equal (bandCodes ordered) [] "an ordered band is clean"

              // The message names the BAND and both ends as authored, which is
              // the repair: the author has to see which pair, and in which
              // order they wrote it.
              let _, severity, message =
                  describe (
                      PreEmitDefect.ChartAnnotationRangeUnordered("cht", "range band 0", "2026-03-01", "2026-02-01")
                  )

              Expect.equal severity Fuaran.Core.Severity.Error "an Error: there is no legitimate backwards band"
              Expect.stringContains message "range band 0" "the message names the band"
              Expect.stringContains message "2026-03-01" "and quotes both ends as authored"
              Expect.stringContains message "2026-02-01" "and quotes both ends as authored"
          }

          test "the band's x ends take the marker's grounding codes, and name WHICH end" {
              // FUARAN138 — a key no row carries. And NO ordering finding beside
              // it: an interval with one end nowhere has no order to be wrong
              // about, so reporting both would be two findings for one repair.
              Expect.equal
                  (bandCodes (
                      bandChart
                          ChartKind.Bar
                          false
                          [ ChartAnnotation.RangeBand(
                                ChartAnnotationRange.XRange(
                                    ChartAnnotationX.Category "Q9",
                                    ChartAnnotationX.Category "Q2"
                                ),
                                Option.None
                            ) ]
                  ))
                  [ "FUARAN138" ]
                  "an ungrounded end is ungrounded, and raises no ordering finding on top"

              // FUARAN139 — a date end on a band axis. Reported per END, because
              // an author who wrote one address in each form has two repairs.
              Expect.equal
                  (bandCodes (
                      bandChart
                          ChartKind.Bar
                          false
                          [ ChartAnnotation.RangeBand(
                                ChartAnnotationRange.XRange(
                                    ChartAnnotationX.Date "2026-01-01",
                                    ChartAnnotationX.Date "2026-02-01"
                                ),
                                Option.None
                            ) ]
                  ))
                  [ "FUARAN139"; "FUARAN139" ]
                  "both date ends are refused on a band axis, one finding each"

              // FUARAN140 — an end naming no calendar day. `2026-02-30` has the
              // shape and not the day, which is the refusal a published schema's
              // regex could not make.
              Expect.equal
                  (bandCodes (
                      bandChart
                          ChartKind.Line
                          true
                          [ ChartAnnotation.RangeBand(
                                ChartAnnotationRange.XRange(
                                    ChartAnnotationX.Date "2026-02-01",
                                    ChartAnnotationX.Date "2026-02-30"
                                ),
                                Option.None
                            ) ]
                  ))
                  [ "FUARAN140" ]
                  "an unreadable end is refused; the pair's order is then unknowable and unreported"

              // THE SUBJECT IS WHAT PHASE 1492 CHANGED, and this is the reason.
              // The ordinal a finding carries is per CASE, so a bare `0` stopped
              // identifying anything the moment a second case could carry the
              // same rule — `annotation|event|0` and `annotation|band|0` are
              // different marks. Every subject names the case, the ordinal, and
              // for the band the END.
              let subjectOf (d: PreEmitDefect) : string =
                  let _, _, m = describe d
                  m

              Expect.stringContains
                  (subjectOf (
                      PreEmitDefect.ChartAnnotationAxisMismatch("cht", "range band 0 (to)", "date", "band (category)")
                  ))
                  "range band 0 (to)"
                  "a band end names its band, its ordinal and which end"

              Expect.stringContains
                  (subjectOf (PreEmitDefect.ChartAnnotationKeyUngrounded("cht", "event marker 2", "Q9", 0)))
                  "event marker 2"
                  "and a marker still names itself as one"
          }

          test "FUARAN137 reaches the band's VALUE ends, and names the end it found" {
              // 1490's rule, one member on. Both ends enter the value domain
              // (§4l rule 3), so either one being non-finite takes `niceDomain`
              // and every gridline with it — the damage the code exists for is
              // identical, so the code is.
              Expect.equal
                  (bandCodes (
                      bandChart
                          ChartKind.Bar
                          false
                          [ ChartAnnotation.RangeBand(
                                ChartAnnotationRange.ValueRange(200.0, System.Double.NaN),
                                Option.None
                            ) ]
                  ))
                  [ "FUARAN137" ]
                  "a NaN upper end is refused"

              let _, _, message =
                  describe (PreEmitDefect.ChartAnnotationNonFinite("cht", "range band 0 (to)", "NaN"))

              Expect.stringContains message "range band 0 (to)" "naming the end, not just the band"
          }

          test "FUARAN097 accepts date and timestamp columns, and stays silent where the schema is unknowable" {
              let dated (t: Fuaran.Core.ColumnType) : Node<Msg> =
                  Fuaran.chart
                      "cht"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Line
                          Source =
                              Binding.Transform(
                                  TransformSource.Data(
                                      Fuaran.Core.DataSource.Embedded
                                          { Schema =
                                              [ Fuaran.Core.Field.create "day" t
                                                Fuaran.Core.Field.create "sessions" Fuaran.Core.ColumnType.FloatType ]
                                            Columns = [] }
                                  ),
                                  [],
                                  None
                              )
                          XField = "day"
                          YFields = [ "sessions" ]
                          XScale = Some ChartXScale.Temporal }

              // BOTH date-ish types pass: a timestamp's time-of-day is discarded
              // by the lowering, which is a documented narrowing rather than a
              // type mismatch.
              for t in
                  [ Fuaran.Core.ColumnType.DateType
                    Fuaran.Core.ColumnType.TimestampType Fuaran.Core.TimeUnit.Seconds ] do
                  match PreEmitValidate.validate (dated t) with
                  | Ok() -> ()
                  | Error defects -> failtestf "Expected Ok for a %A x column, got: %A" t defects

              // A TEMPORAL SCATTER over a date column must not trip FUARAN087
              // either: its x is read as dates, so "not numeric" is the wrong
              // question. Without that narrowing a correctly-authored
              // time-series scatter would be refused for the column it declared.
              let temporalScatter: Node<Msg> =
                  Fuaran.chart
                      "sct"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Scatter
                          Source =
                              Binding.Transform(
                                  TransformSource.Data(
                                      Fuaran.Core.DataSource.Embedded
                                          { Schema =
                                              [ Fuaran.Core.Field.create "day" Fuaran.Core.ColumnType.DateType
                                                Fuaran.Core.Field.create "latency" Fuaran.Core.ColumnType.FloatType ]
                                            Columns = [] }
                                  ),
                                  [],
                                  None
                              )
                          XField = "day"
                          YFields = [ "latency" ]
                          XScale = Some ChartXScale.Temporal }

              match PreEmitValidate.validate temporalScatter with
              | Ok() -> ()
              | Error defects -> failtestf "Expected Ok for a temporal scatter, got: %A" defects

              // UNKNOWABLE SCHEMA: a host `Static` row source carries no schema,
              // so the declaration passes ungrounded — the fuaran-core#90 rule,
              // refuse only what is PROVABLY wrong. A validator that guessed
              // here would refuse every legitimate bound date axis.
              let ungrounded: Node<Msg> =
                  Fuaran.chart
                      "cht3"
                      { Defaults.chart<Msg> with
                          Kind = ChartKind.Line
                          Source = Binding.Static(Some Seq.empty)
                          XField = "day"
                          YFields = [ "sessions" ]
                          XScale = Some ChartXScale.Temporal }

              match PreEmitValidate.validate ungrounded with
              | Ok() -> ()
              | Error defects -> failtestf "Expected Ok for an unknowable source, got: %A" defects
          }

          // ── Phase 781: the walk is depth-bounded ────────────────────────────
          //
          // This walk was plainly recursive with no counter. Measured, it dies on
          // the .NET default 1 MB stack at 294 levels in Release and 151 in
          // Debug — with a `StackOverflowException`, which .NET cannot catch, so
          // the "every defect in one list" contract could not be honoured at all
          // past that point: there was no list, and no process.
          //
          // The fixture is built ITERATIVELY. Building it with a recursive
          // helper would overflow while constructing the INPUT, which tests the
          // test rather than the walker.

          test "FUARAN091: a tree past MaxDepth is reported, once, instead of overflowing" {
              let mutable tree: Node<Msg> = Fuaran.markdown "leaf" "x"

              for i in 1 .. WireLimits.MaxDepth do
                  tree <- dashboard (sprintf "d%d" i) [ tree ]

              match PreEmitValidate.validate tree with
              | Ok() -> failtest "Expected MaxDepthExceeded"
              | Error defects ->
                  let depthDefects =
                      defects
                      |> List.filter (fun d ->
                          match d with
                          | PreEmitDefect.MaxDepthExceeded _ -> true
                          | _ -> false)

                  match depthDefects with
                  | [ PreEmitDefect.MaxDepthExceeded(_, limit) ] ->
                      Expect.equal limit WireLimits.MaxDepth "the defect carries the limit it breached"
                  | other ->
                      failtestf "expected exactly one MaxDepthExceeded (not one per over-deep node), got %A" other

                  let code, severity, _ = describe depthDefects.Head
                  Expect.equal code "FUARAN091" "stable code"
                  Expect.equal severity Fuaran.Core.Severity.Error "an over-deep tree is an error, not an advisory"
          }

          test "a tree exactly at MaxDepth validates cleanly" {
              // The limit must admit what it claims to admit — otherwise a guard
              // and a decoder that refuses everything look the same.
              let mutable tree: Node<Msg> = Fuaran.markdown "leaf" "x"

              for i in 1 .. WireLimits.MaxDepth - 1 do
                  tree <- dashboard (sprintf "d%d" i) [ tree ]

              match PreEmitValidate.validate tree with
              | Ok() -> ()
              | Error defects -> failtestf "a tree exactly at MaxDepth was rejected: %A" defects
          }

          // ─── Phase 862: the two authored shapes that declare paging that
          // does not page. The decorative-pager shape needs no rule — the pager
          // is renderer-owned, so it cannot be wired to nothing.

          test "FUARAN093: pageSize without pageStateKey is an error" {
              let grid = pagedGrid (Some 20) None (Binding.Static(Some Seq.empty))

              match PreEmitValidate.validate grid with
              | Error defects ->
                  Expect.contains defects (PreEmitDefect.PageSizeWithoutPageKey "paged") "the defect is raised"
                  let code, severity, _ = describe (PreEmitDefect.PageSizeWithoutPageKey "paged")
                  Expect.equal code "FUARAN093" "stable code"
                  Expect.equal severity Fuaran.Core.Severity.Error "a page size that pages nothing is dead intent"
              | Ok() -> failtest "Expected FUARAN093, got Ok"
          }

          test "FUARAN093 go-red check: the same grid WITH a pageStateKey is clean" {
              // The rule must admit what it claims to admit. Without this the
              // test above passes for a validator that rejects every grid.
              let grid =
                  pagedGrid (Some 20) (Some "members-page") (Binding.Static(Some Seq.empty))

              match PreEmitValidate.validate grid with
              | Ok() -> ()
              | Error defects -> failtestf "a correctly paged grid was rejected: %A" defects
          }

          test "FUARAN096: client-side paging over a query that already pages host-side warns" {
              let hostPaged =
                  Binding.Query("members", (fun (_: obj) -> Seq.empty), Some [ "members-page" ])

              let grid = pagedGrid (Some 20) (Some "members-page") hostPaged

              match PreEmitValidate.validate grid with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.DoublePagedGrid("paged", "members-page"))
                      "the double-paging defect is raised"

                  let code, severity, _ =
                      describe (PreEmitDefect.DoublePagedGrid("paged", "members-page"))

                  Expect.equal code "FUARAN096" "stable code"

                  Expect.equal
                      severity
                      Fuaran.Core.Severity.Warning
                      "the renderer resolves this correctly, so it is a caution rather than a break"
              | Ok() -> failtest "Expected FUARAN096, got Ok"
          }

          test "FUARAN096 go-red check: a query depending on some OTHER key does not warn" {
              // The rule keys off the page key specifically. A query that
              // depends on a filter is the ordinary shape and must not be
              // reported as double-paged.
              //
              // Asserted as "no DoublePagedGrid" rather than "no defects at
              // all": a bare grid naming a filter also trips FUARAN031's
              // dangling-filter rule, which is orthogonal to paging. Widening
              // this to a clean-tree assertion would make it fail for a reason
              // that has nothing to do with what it tests — which is exactly
              // what it did on first run, and is why it is written this way.
              let filterDriven =
                  Binding.Query("members", (fun (_: obj) -> Seq.empty), Some [ "region-filter" ])

              let grid = pagedGrid (Some 20) (Some "members-page") filterDriven

              let defects =
                  match PreEmitValidate.validate grid with
                  | Ok() -> []
                  | Error ds -> ds

              let doublePaged =
                  defects
                  |> List.filter (function
                      | PreEmitDefect.DoublePagedGrid _ -> true
                      | _ -> false)

              Expect.isEmpty doublePaged "a filter-driven query is not double paging"
          }

          // ─── Phase 861: a sort declaration that cannot be honoured. The
          // narrowing rule is DIRECTIONAL — a column may turn a behaviour off,
          // never on — so the widening attempt is refused rather than ignored.

          test "FUARAN094: a column declaring sortable=true under a grid with no sortStateKey is refused" {
              let grid = sortGrid None None [ ("Month", Some "month", Some true) ]

              match PreEmitValidate.validate grid with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.UnhonourableSort("sorted", SortDefect.NoSortStateKey "Month"))
                      "the widening attempt is reported"

                  let code, severity, _ =
                      describe (PreEmitDefect.UnhonourableSort("sorted", SortDefect.NoSortStateKey "Month"))

                  Expect.equal code "FUARAN094" "stable code"
                  Expect.equal severity Fuaran.Core.Severity.Error "a sort that cannot happen is an error"
              | Ok() -> failtest "Expected FUARAN094, got Ok"
          }

          test "FUARAN094: a defaultSort past the column set is refused" {
              let grid = sortGrid (Some "s") (Some 5) [ ("Month", Some "month", None) ]

              match PreEmitValidate.validate grid with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.UnhonourableSort("sorted", SortDefect.DefaultSortColumnOutOfRange(5, 1)))
                      "the out-of-range declared order is reported"
              | Ok() -> failtest "Expected FUARAN094, got Ok"
          }

          test "FUARAN094 go-red check: the honourable shapes are clean" {
              // The rule must admit what it claims to admit. Two shapes that
              // LOOK like the refused ones and are legitimate: a column opting
              // OUT under a grid with no sort key (narrowing is always allowed,
              // even to no effect), and a declared order with no sort key at
              // all (an initial order without interactive re-sorting).
              let optOut = sortGrid None None [ ("Month", Some "month", Some false) ]
              let declaredOnly = sortGrid None (Some 0) [ ("Month", Some "month", None) ]

              for g, label in [ optOut, "column opting out"; declaredOnly, "declared order, no sort key" ] do
                  let defects =
                      match PreEmitValidate.validate g with
                      | Ok() -> []
                      | Error ds -> ds

                  let sortDefects =
                      defects
                      |> List.filter (function
                          | PreEmitDefect.UnhonourableSort _ -> true
                          | _ -> false)

                  Expect.isEmpty sortDefects (sprintf "%s is legitimate" label)
          }

          // ─── Phase 863: the write side's twin. Same directional rule, and a
          // second shape — an editable column with nowhere for the edit to go.

          test "FUARAN095: a column declaring editable=true under a non-editable grid is refused" {
              let grid = editGrid false None (Binding.State("rows", None)) [ ("Note", Some true) ]

              match PreEmitValidate.validate grid with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.UneditableColumnDeclared("edited", "Note", EditDefect.GridNotEditable))
                      "the widening attempt is reported"

                  let code, severity, _ =
                      describe (PreEmitDefect.UneditableColumnDeclared("edited", "Note", EditDefect.GridNotEditable))

                  Expect.equal code "FUARAN095" "stable code"
                  Expect.equal severity Fuaran.Core.Severity.Error "an edit that cannot happen is an error"
              | Ok() -> failtest "Expected FUARAN095, got Ok"
          }

          test "FUARAN095: an editable column with no reachable destination is refused" {
              // Editable grid, editable column, but a Query source and no
              // editStateKey — the decoded-and-inert shape census row #27 names.
              let grid =
                  editGrid true None (Binding.Query("rows", (fun (_: obj) -> Seq.empty), None)) [ ("Note", Some true) ]

              match PreEmitValidate.validate grid with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.UneditableColumnDeclared("edited", "Note", EditDefect.NoReachableDestination))
                      "the unreachable destination is reported"
              | Ok() -> failtest "Expected FUARAN095, got Ok"
          }

          test "FUARAN095 go-red check: a declared editStateKey makes the same grid legitimate" {
              // The one-field difference between this and the test above is the
              // whole of what Phase 863 adds. It also pins the FUARAN090
              // widening: a declared destination means the grid is no longer
              // inert, so the older rule must stop firing too — otherwise 863
              // would ship a field that reports itself as dead intent.
              let grid =
                  editGrid
                      true
                      (Some "stock-adjustments")
                      (Binding.Query("rows", (fun (_: obj) -> Seq.empty), None))
                      [ ("Note", Some true) ]

              let defects =
                  match PreEmitValidate.validate grid with
                  | Ok() -> []
                  | Error ds -> ds

              Expect.isEmpty
                  (defects
                   |> List.filter (function
                       | PreEmitDefect.UneditableColumnDeclared _ -> true
                       | _ -> false))
                  "a declared destination is reachable"

              Expect.isEmpty
                  (defects
                   |> List.filter (function
                       | PreEmitDefect.InertEditableGrid _ -> true
                       | _ -> false))
                  "FUARAN090 must not fire once a destination is declared"
          }

          test "FUARAN095 go-red check: a column opting OUT is always legitimate" {
              let grid =
                  editGrid false None (Binding.State("rows", None)) [ ("Note", Some false) ]

              let defects =
                  match PreEmitValidate.validate grid with
                  | Ok() -> []
                  | Error ds -> ds

              Expect.isEmpty
                  (defects
                   |> List.filter (function
                       | PreEmitDefect.UneditableColumnDeclared _ -> true
                       | _ -> false))
                  "narrowing is allowed even to no effect"
          }

          // ─── Phase 932: FUARAN098 — a `SetState` writing a key nothing reads.
          // 866's fake-affordance property over the authored tree. Every test
          // below has a go-red partner in which the SAME write IS read, because a
          // rule that fires on everything is indistinguishable from one that
          // works right up until someone writes a legitimate tree.

          test "FUARAN098: a SetState writing a key nothing reads warns" {
              let tree = setStateTree "draft" [ markdown "copy" "nothing reads it" ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains defects (PreEmitDefect.SetStateNoReader("writer", "draft")) "the defect is raised"

                  let code, severity, _ = describe (PreEmitDefect.SetStateNoReader("writer", "draft"))

                  Expect.equal code "FUARAN098" "stable code"

                  Expect.equal
                      severity
                      Fuaran.Core.Severity.Warning
                      "a key may legitimately be written for a HOST to read, which is why this cannot be an Error"
              | Ok() -> failtest "Expected FUARAN098, got Ok"
          }

          test "FUARAN098 go-red check: a plain State-bound reader clears it" {
              let tree = setStateTree "draft" [ stateReader "shown" "draft" ]
              Expect.isEmpty (noReaderDefects tree) "a bound reader makes the write real"
          }

          test "FUARAN098 go-red check: a Switch SELECTOR counts as a reader" {
              // The regression that matters most. `SwitchSpec.On` became a
              // Binding in Phase 768, and the shared walk still described it as a
              // literal string — so a button driving a Switch, the canonical
              // honest affordance in this language, would have been reported as
              // fake.
              let tree = setStateTree "tab" [ switchReader "sw" "tab" ]
              Expect.isEmpty (noReaderDefects tree) "the branch selector reads the key"
          }

          test "FUARAN098 go-red check: a grid's pageStateKey counts as a reader" {
              // A plain STRING the renderer reads, with no Binding to see.
              let tree =
                  setStateTree
                      "members-page"
                      [ pagedGrid (Some 20) (Some "members-page") (Binding.Static(Some Seq.empty)) ]

              Expect.isEmpty (noReaderDefects tree) "the pager reads the key it is named with"
          }

          test "FUARAN098 go-red check: a Transform's live State SOURCE counts as a reader" {
              // The slot Phase 865 deliberately left out of `Reads`, folded in
              // once the blast radius was measured (nothing in the corpus and
              // nothing in either suite changed verdict). It had to be folded:
              // the REACTIVE walk has subscribed this slot since Phase 818
              // (`Render.keysOfBinding`'s `TransformSource.Live` arm), so a
              // `SetState` on the source key re-evaluates the pipeline and
              // re-renders every reader — and the rule beside it was calling
              // that same write invisible.
              //
              // Both source shapes are one read. Whether the slot carries its
              // own `defaultValue` decides FUARAN105's verdict (does the
              // pipeline start from real rows or from `emptySource`); it never
              // decides whether the key is READ.
              let defaulted =
                  setStateTree "members" [ derivedBadge "count" "members" (Some memberRows) ]

              let defaultLess = setStateTree "members" [ derivedBadge "count" "members" None ]

              Expect.isEmpty (noReaderDefects defaulted) "a Transform over $state.members reads members"

              Expect.isEmpty
                  (noReaderDefects defaultLess)
                  "a default-less source is FUARAN105's subject and still a reader"
          }

          test "FUARAN098: a host-reserved key is exempt" {
              // Such a write is REFUSED at dispatch on every path (Phase 782), so
              // its defect is that it is unaddressable, not that it is unread —
              // a different finding, in a different place. Exempted through the
              // guard's own prefix rather than a second list beside it.
              let tree =
                  setStateTree (StateKeyPolicy.HostReservedPrefix + "secret") [ markdown "copy" "x" ]

              Expect.isEmpty (noReaderDefects tree) "the host-reserved namespace is not this rule's business"
          }

          test "FUARAN098: an OPAQUE reader stands the rule down for the whole tree" {
              // A `Computed` closure is handed the entire state bag, so absence
              // of a visible read proves nothing. Refuse only what is PROVABLY
              // wrong (the fuaran-core#90 rule).
              let opaque =
                  Fuaran.metric
                      "computed"
                      { Defaults.metric with
                          Label = TextSource.Literal "M"
                          Value = Binding.Computed(fun _ -> 0.0) }

              let tree = setStateTree "draft" [ opaque ]

              Expect.isEmpty (noReaderDefects tree) "an unprovable claim is not a finding"
          }

          // ─── Phase 765: FUARAN102 — a hardcoded date where `Now` was meant.
          // The heuristic is deliberately conservative, so most of these tests
          // are go-red partners: what it must NOT say is the larger half of what
          // makes a candidate finding worth reading.

          test "FUARAN102: a present-tense label beside a hardcoded date warns" {
              let tree =
                  dashboard "root" [ fact "asof" (TextSource.Literal "Today") (TextSource.Literal "2026-08-24") ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.DateLiteralWhereNowPlausible("asof", "2026-08-24"))
                      "the defect is raised, carrying the offending literal"

                  let code, severity, _ =
                      describe (PreEmitDefect.DateLiteralWhereNowPlausible("asof", "2026-08-24"))

                  Expect.equal code "FUARAN102" "stable code"

                  Expect.equal
                      severity
                      Fuaran.Core.Severity.Warning
                      "a candidate finding — the author may have meant the stated date"
              | Ok() -> failtest "Expected FUARAN102, got Ok"
          }

          test "FUARAN102: the cue and the date may share one literal" {
              let tree =
                  dashboard
                      "root"
                      [ fact "asof" (TextSource.Literal "Status") (TextSource.Literal "Last updated 2026-08-24") ]

              Expect.equal
                  (staleDateDefects tree)
                  [ PreEmitDefect.DateLiteralWhereNowPlausible("asof", "Last updated 2026-08-24") ]
                  "one node, one finding, whichever slot carries the pairing"
          }

          test "FUARAN102 go-red check: a Now-bound value clears it" {
              // The shipped remedy. A `Now` binding carries no literal at all, so
              // the rule cannot reach it — which is the whole reason the check is
              // lexical rather than semantic.
              let nowValue = TextSource.Bound(Binding.Now((fun _ -> ""), None))

              let tree = dashboard "root" [ fact "asof" (TextSource.Literal "Today") nowValue ]
              Expect.isEmpty (staleDateDefects tree) "the host furnishes the instant — nothing to warn about"
          }

          test "FUARAN102 go-red check: a date with no present-tense cue is silent" {
              // An obviously-historical date. The distinction is made by the CUE,
              // not by comparing against a clock: the validator is pure, and a
              // rule whose verdict moved with the calendar would pass in CI today
              // and fail next quarter for no reconstructable reason.
              let tree =
                  dashboard "root" [ fact "founded" (TextSource.Literal "Founded") (TextSource.Literal "1994-03-02") ]

              Expect.isEmpty (staleDateDefects tree) "a stated historical date is exactly what a Fact is for"
          }

          test "FUARAN102 go-red check: a present-tense cue with no date is silent" {
              let tree =
                  dashboard "root" [ fact "asof" (TextSource.Literal "Today") (TextSource.Literal "17 open") ]

              Expect.isEmpty (staleDateDefects tree) "half the pairing is ordinary prose"
          }

          test "FUARAN102 go-red check: a digit run that is not a date is silent" {
              // `12345-67-890` has the shape and none of the semantics: the month
              // is out of range and the neighbours are digits.
              let tree =
                  dashboard "root" [ fact "part" (TextSource.Literal "Today") (TextSource.Literal "12345-67-890") ]

              Expect.isEmpty (staleDateDefects tree) "a part number is not a date"
          }

          test "FUARAN102 go-red check: prose is out of scope" {
              // `Markdown` is deliberately not a covered kind — long-form prose is
              // where a legitimately historical date sits beside a present-tense
              // sentence, and firing there would make the rule untrustworthy.
              let tree =
                  dashboard "root" [ markdown "copy" "Today we are still shipping what we planned on 2026-01-05." ]

              Expect.isEmpty (staleDateDefects tree) "narrative is not a labelled datum"
          }

          // ─── Phase 768: FUARAN103 — a `Switch` selecting on a key nothing can
          // write. Every test has a go-red partner in which the same selector IS
          // writable, because the rule reasons from an ABSENCE and an absence is
          // only evidence where the walk can see everything.

          test "FUARAN103: a Switch on a key nothing writes warns" {
              let tree = dashboard "root" [ switchReader "sw" "occupancyTier" ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.SwitchKeyNoWriter("sw", "occupancyTier"))
                      "the defect is raised"

                  let code, severity, _ =
                      describe (PreEmitDefect.SwitchKeyNoWriter("sw", "occupancyTier"))

                  Expect.equal code "FUARAN103" "stable code"

                  Expect.equal
                      severity
                      Fuaran.Core.Severity.Warning
                      "the HOST may write the key, and the validator cannot see the host"
              | Ok() -> failtest "Expected FUARAN103, got Ok"
          }

          test "FUARAN103 go-red check: a SetState writer clears it" {
              // The canonical honest affordance: a button writes the key the
              // Switch selects on.
              let tree = setStateTree "tab" [ switchReader "sw" "tab" ]
              Expect.isEmpty (noWriterDefects tree) "a declared writer makes the branch reachable"
          }

          test "FUARAN103 go-red check: a control write-back slot counts as a writer" {
              // A Select bound to the key writes it back when no handler is
              // supplied — a writer with no `Action` anywhere in the tree.
              let picker =
                  Fuaran.select
                      "picker"
                      { Defaults.select<Msg> with
                          Label = TextSource.Literal "Tier"
                          Source = Binding.Static(Some [])
                          Value = Some(Binding.State("tier", None)) }

              let tree = dashboard "root" [ picker; switchReader "sw" "tier" ]
              Expect.isEmpty (noWriterDefects tree) "the write-back default writes the slot it is bound to"
          }

          test "FUARAN103 go-red check: an OPAQUE writer stands the rule down" {
              // A grid's row-click handler is a closure over the row: an arbitrary
              // action, so an arbitrary write. Under it the absence of a visible
              // writer proves nothing, and refusing an unprovable claim is how a
              // Warning stays worth reading.
              let grid = sortGrid None None [ ("Ward", Some "ward", None) ]

              let opaqueGrid =
                  match grid.Kind with
                  | NodeKind.DataGrid spec ->
                      { grid with
                          Kind =
                              NodeKind.DataGrid
                                  { spec with
                                      OnRowClick =
                                          Some(fun _ -> Action.Navigate(TextSource.Literal "/x", NavigateTarget.Self)) } }
                  | _ -> grid

              let tree = dashboard "root" [ opaqueGrid; switchReader "sw" "occupancyTier" ]
              Expect.isEmpty (noWriterDefects tree) "an unprovable claim is not a finding"
          }

          test "FUARAN103: a host-reserved key is exempt" {
              let tree =
                  dashboard "root" [ switchReader "sw" (StateKeyPolicy.HostReservedPrefix + "theme") ]

              Expect.isEmpty (noWriterDefects tree) "the host writes its own namespace by definition"
          }

          test "FUARAN103 go-red check: an EMPTY key is FUARAN083's case, not this one" {
              let tree = dashboard "root" [ switchReader "sw" "" ]

              Expect.isEmpty (noWriterDefects tree) "a malformed selector and an unreachable one are different findings"
          }

          // ─── Phase 865: FUARAN105 — a Transform over a State source nothing
          // can fill. Every test has a go-red partner, because the rule reasons
          // from an ABSENCE (no carried default, no writer) and an absence is
          // only evidence where the walk can see everything.

          test "FUARAN105: a Transform over a default-less State source warns" {
              let tree = dashboard "root" [ derivedBadge "count" "members" None ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.TransformSourceInert("count", "members"))
                      "the defect is raised"

                  let code, severity, _ =
                      describe (PreEmitDefect.TransformSourceInert("count", "members"))

                  Expect.equal code "FUARAN105" "stable code"

                  Expect.equal
                      severity
                      Fuaran.Core.Severity.Warning
                      "the HOST may populate the key, and the validator cannot see the host"
              | Ok() -> failtest "Expected FUARAN105, got Ok"
          }

          test "FUARAN105: the charter's §3.1 pair — a seeding grid DOES rescue the badge (Phase 1075)" {
              // THE INVERSION, and it is the whole of Phase 1075 read through
              // this rule. Under 865's per-reader fallback the grid's default was
              // never written into the store, so the badge beside it derived from
              // the empty table and rendered zero forever — and this assertion
              // read `Expect.contains`. Under the seeding rule the grid's
              // declaration seeds `$state.members`, the badge's Transform
              // resolves against it, and the pair means what it looks like it
              // means. The rule widens to the charter §6 wording it was written
              // with: it fires where NOTHING in the tree seeds the key.
              //
              // Keeping the old assertion would have left two rules contradicting
              // each other in the same binary — the resolver saying the slot is
              // filled and the validator saying it can never be.
              let tree =
                  dashboard "root" [ seedingGrid "grid" "members"; derivedBadge "count" "members" None ]

              Expect.isEmpty (inertSourceDefects tree) "a sibling reader's declared default seeds the slot"
          }

          test "FUARAN105 go-red check: the sibling seed must be on the SAME key" {
              // The partner to the inversion above. Standing down on any seed
              // anywhere would make the rule unfalsifiable; it stands down on a
              // seed for THIS key.
              let tree =
                  dashboard "root" [ seedingGrid "grid" "other"; derivedBadge "count" "members" None ]

              Expect.contains
                  (inertSourceDefects tree)
                  (PreEmitDefect.TransformSourceInert("count", "members"))
                  "a seed on a different key fills a different slot"
          }

          test "FUARAN105 go-red check: the source's OWN default clears it" {
              // The decoder derives the Transform's initial snapshot from the
              // source binding's carried default, so the pipeline runs over real
              // rows and the silent zero cannot arise.
              let tree = dashboard "root" [ derivedBadge "count" "members" (Some memberRows) ]

              Expect.isEmpty (inertSourceDefects tree) "a carried default makes the initial snapshot real"
          }

          test "FUARAN105 go-red check: a SetState writer clears it" {
              // A default-less source is fine when the channel changes: the Live
              // transform re-derives on the write, so the empty first snapshot is
              // a starting state rather than a permanent wrong answer.
              let tree = setStateTree "members" [ derivedBadge "count" "members" None ]

              Expect.isEmpty (inertSourceDefects tree) "a declared writer makes the source fillable"
          }

          test "FUARAN105 go-red check: an OPAQUE writer stands the rule down" {
              // A grid's row-click handler is a closure over the row: an arbitrary
              // action, so an arbitrary write. Under it "nothing writes this key"
              // is unprovable rather than false.
              let grid = sortGrid None None [ ("Team", Some "team", None) ]

              let opaqueGrid =
                  match grid.Kind with
                  | NodeKind.DataGrid spec ->
                      { grid with
                          Kind =
                              NodeKind.DataGrid
                                  { spec with
                                      OnRowClick =
                                          Some(fun _ -> Action.Navigate(TextSource.Literal "/x", NavigateTarget.Self)) } }
                  | _ -> grid

              let tree = dashboard "root" [ opaqueGrid; derivedBadge "count" "members" None ]
              Expect.isEmpty (inertSourceDefects tree) "an unprovable claim is not a finding"
          }

          test "FUARAN105: a host-reserved key is exempt" {
              let tree =
                  dashboard "root" [ derivedBadge "count" (StateKeyPolicy.HostReservedPrefix + "members") None ]

              Expect.isEmpty (inertSourceDefects tree) "the host fills its own namespace by definition"
          }

          test "FUARAN105 go-red check: an EMPTY key is not this rule's subject" {
              let tree = dashboard "root" [ derivedBadge "count" "" None ]

              Expect.isEmpty (inertSourceDefects tree) "a malformed source and an unfillable one are different findings"
          }

          test "FUARAN105 go-red check: a Data source is not its subject" {
              // `TransformSource.Data` is the columnar / `ref` shape. It names no
              // state key, so there is no slot to be unfillable.
              let badge =
                  Fuaran.badge
                      "count"
                      { Defaults.badge with
                          Label =
                              TextSource.Bound(
                                  Binding.Transform(
                                      TransformSource.Data HostPrelude.TransformLive.emptySource,
                                      groupCount,
                                      None
                                  )
                              ) }

              Expect.isEmpty (inertSourceDefects (dashboard "root" [ badge ])) "an embedded table names no slot"
          }

          // ─── Phase 1075: FUARAN106 — two declarations of one seeded slot.
          // Decidable from the tree alone, so it is an Error; every test has a
          // go-red partner because the whole risk of an Error rule here is that
          // it reads two SPELLINGS of one table as a disagreement.

          test "FUARAN106: two readers declaring DIFFERENT defaults for one key is an Error" {
              let other =
                  Fuaran.Core.JArr [ Fuaran.Core.JObj [ "team", Fuaran.Core.JStr "Research" ] ]

              let tree =
                  dashboard
                      "root"
                      [ derivedBadge "a" "members" (Some memberRows)
                        derivedBadge "b" "members" (Some other) ]

              match seedConflicts tree with
              | [ PreEmitDefect.ConflictingStateSeeds(key, first, second) ] ->
                  Expect.equal key "members" "the contested key"
                  Expect.equal first "a" "the declaration that wins — first in walk order"
                  Expect.equal second "b" "the declaration that is silently discarded"

                  let code, severity, _ =
                      describe (PreEmitDefect.ConflictingStateSeeds(key, first, second))

                  Expect.equal code "FUARAN106" "stable code"

                  Expect.equal
                      severity
                      Fuaran.Core.Severity.Error
                      "both declarations are in the tree — the disagreement needs no host to decide it"
              | other -> failtestf "Expected exactly one FUARAN106, got %A" other
          }

          test "FUARAN106 go-red check: two readers declaring the SAME default agree" {
              let tree =
                  dashboard
                      "root"
                      [ derivedBadge "a" "members" (Some memberRows)
                        derivedBadge "b" "members" (Some memberRows) ]

              Expect.isEmpty (seedConflicts tree) "agreement is not a conflict"
          }

          test "FUARAN106 go-red check: ROW-MAJOR and COLUMNAR spellings of one table agree" {
              // The reason this rule can afford to be an Error. A grid carries
              // rows as an array of row objects; a Transform's live source
              // carries the same data canonically columnar. Comparing the raw
              // values would refuse the most idiomatic shape the pack teaches,
              // so both are normalised through the transpose + columnar decode
              // the decode-time snapshot already uses.
              let tree =
                  dashboard
                      "root"
                      [ gridWithSource "grid" (Binding.State("members", Some memberRowsTyped))
                        derivedBadge "count" "members" (Some memberRows) ]

              Expect.isEmpty (seedConflicts tree) "one table spelled two ways is one table"
          }

          test "FUARAN106 go-red check: one declaration and one bare reader is the shape we want" {
              let tree =
                  dashboard "root" [ seedingGrid "grid" "members"; derivedBadge "count" "members" None ]

              Expect.isEmpty (seedConflicts tree) "declaring once and reading everywhere is the point of the rule"
          }

          test "FUARAN106: a host-reserved key is exempt" {
              // The seeding pass refuses to seed a host slot at all (Phase 782),
              // so two declarations there contest a slot neither can fill — a
              // different defect, not this one.
              let key = StateKeyPolicy.HostReservedPrefix + "members"

              let other =
                  Fuaran.Core.JArr [ Fuaran.Core.JObj [ "team", Fuaran.Core.JStr "Research" ] ]

              let tree =
                  dashboard "root" [ derivedBadge "a" key (Some memberRows); derivedBadge "b" key (Some other) ]

              Expect.isEmpty (seedConflicts tree) "the tree cannot seed a host slot, so it cannot contest one"
          }

          // ─── Phase 1075: FUARAN107 — two inline copies of one table. The lint
          // the charter asks for, and the rule that names the emission the
          // charter was written about.

          test "FUARAN107: a grid and a Transform each carrying the same rows warns" {
              let tree =
                  dashboard
                      "root"
                      [ gridWithSource "grid" (Binding.Static(Some memberRowsTyped))
                        embeddedBadge "count" memberTable ]

              match duplicateTables tree with
              | [ PreEmitDefect.DuplicateInlineTable(first, second, seedKey) ] ->
                  Expect.equal first "grid" "the earlier copy"
                  Expect.equal second "count" "the later copy"
                  Expect.isNone seedKey "neither copy declares a key yet — that is the remedy, not the state"

                  let code, severity, _ =
                      describe (PreEmitDefect.DuplicateInlineTable(first, second, seedKey))

                  Expect.equal code "FUARAN107" "stable code"

                  Expect.equal
                      severity
                      Fuaran.Core.Severity.Warning
                      "identical is not the same claim as meant-to-be-one"
              | other -> failtestf "Expected exactly one FUARAN107, got %A" other
          }

          test "FUARAN107: the remedy names the key when one copy already declares it" {
              let tree =
                  dashboard
                      "root"
                      [ gridWithSource "grid" (Binding.State("members", Some memberRowsTyped))
                        embeddedBadge "count" memberTable ]

              match duplicateTables tree with
              | [ PreEmitDefect.DuplicateInlineTable(_, _, Some key) ] ->
                  Expect.equal key "members" "the seeded key the second copy should point at"
              | other -> failtestf "Expected a FUARAN107 naming the key, got %A" other
          }

          test "FUARAN107 go-red check: two readers of ONE key are sharing, not duplicating" {
              // The shape Phase 1075 exists to make possible. Both copies name
              // `members`, so there is one source however many readers point at
              // it — reporting it would name the fix as the defect.
              let tree =
                  dashboard
                      "root"
                      [ gridWithSource "grid" (Binding.State("members", Some memberRowsTyped))
                        derivedBadge "count" "members" (Some memberRows) ]

              Expect.isEmpty (duplicateTables tree) "one shared name is one table"
          }

          test "FUARAN107 go-red check: DIFFERENT tables are not copies" {
              let otherTable =
                  match
                      HostPrelude.TransformLive.initialSource (
                          Fuaran.Core.JArr [ Fuaran.Core.JObj [ "team", Fuaran.Core.JStr "Research" ] ]
                      )
                  with
                  | Ok ds -> ds
                  | Error _ -> failwith "fixture"

              let tree =
                  dashboard
                      "root"
                      [ gridWithSource "grid" (Binding.Static(Some memberRowsTyped))
                        embeddedBadge "count" otherTable ]

              Expect.isEmpty (duplicateTables tree) "two tables that differ are two tables"
          }

          test "FUARAN107 go-red check: two EMPTY sources are not duplicated data" {
              // Every unpopulated live Transform decodes to `emptySource`, so
              // pairing empties would fire on trees carrying no inline data.
              let tree =
                  dashboard
                      "root"
                      [ embeddedBadge "a" HostPrelude.TransformLive.emptySource
                        embeddedBadge "b" HostPrelude.TransformLive.emptySource ]

              Expect.isEmpty (duplicateTables tree) "an empty table is not a copy of anything"
          }

          // ─── Phase 864: FUARAN099/100/101 — the declared-rule family. Every
          // test has a go-red partner, because all three reason from something
          // the author did NOT do (name a reachable key, pick a control that can
          // honour the slot, leave the bound in one place) and an absence is only
          // evidence where the walk can see everything.

          test "FUARAN099: a compare against a key no field owns and nothing writes is an Error" {
              let rule =
                  { emptyRule with
                      Compare =
                          Some
                              { Against = Binding.State("hireStartDate", None)
                                Op = CompareOp.Gte } }

              let tree =
                  dashboard "root" [ ruleForm [ ruleField "end-date" (textKind "end-date") (Some rule) ] ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.CompareKeyUnreachable("frm", "end-date", "hireStartDate"))
                      "the defect is raised"

                  let code, severity, _ =
                      describe (PreEmitDefect.CompareKeyUnreachable("frm", "end-date", "hireStartDate"))

                  Expect.equal code "FUARAN099" "stable code"

                  Expect.equal
                      severity
                      Fuaran.Core.Severity.Error
                      "a dangling state key is decidable from the tree alone, so it is refused rather than warned"
              | Ok() -> failtest "Expected FUARAN099, got Ok"
          }

          test "FUARAN099 go-red check: a sibling field owning the key clears it" {
              // The canonical cross-field shape: the operand names a sibling
              // field's id, and the auto-bind puts that field's value in State
              // under exactly that key.
              let rule =
                  { emptyRule with
                      Compare =
                          Some
                              { Against = Binding.State("start-date", None)
                                Op = CompareOp.Gte } }

              let tree =
                  dashboard
                      "root"
                      [ ruleForm
                            [ ruleField "start-date" (textKind "start-date") None
                              ruleField "end-date" (textKind "end-date") (Some rule) ] ]

              Expect.isEmpty (ruleDefects tree) "the sibling's value is what the predicate reads"
          }

          test "FUARAN099 go-red check: a host-reserved key is exempt" {
              let rule =
                  { emptyRule with
                      Compare =
                          Some
                              { Against = Binding.State(StateKeyPolicy.HostReservedPrefix + "tenant", None)
                                Op = CompareOp.Eq } }

              let tree =
                  dashboard "root" [ ruleForm [ ruleField "tenant" (textKind "tenant") (Some rule) ] ]

              Expect.isEmpty (ruleDefects tree) "the host writes its own namespace by definition"
          }

          test "FUARAN100: a format on a TextArea is dead intent and warns" {
              let rule =
                  { emptyRule with
                      Format = Some TextFormat.Email }

              let kind =
                  FormFieldKind.TextArea(Some(FieldValue.ofText (Binding.State("notes", Some ""))), None, 4)

              let tree = dashboard "root" [ ruleForm [ ruleField "notes" kind (Some rule) ] ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  let expected =
                      PreEmitDefect.RuleSlotUnhonourable("frm", "notes", RuleSlot.Format, "TextArea")

                  Expect.contains defects expected "the defect is raised"

                  let code, severity, _ = describe expected
                  Expect.equal code "FUARAN100" "stable code"

                  Expect.equal
                      severity
                      Fuaran.Core.Severity.Warning
                      "the projection is the host's, so refusing the tree would decide it for every host"
              | Ok() -> failtest "Expected FUARAN100, got Ok"
          }

          test "FUARAN100: a pattern on a Checkbox is dead intent and warns" {
              let rule =
                  { emptyRule with
                      Pattern = Some "[0-9]+" }

              let kind =
                  FormFieldKind.Checkbox(Some(FieldValue.ofBool (Binding.State("agree", Some false))), None)

              let tree = dashboard "root" [ ruleForm [ ruleField "agree" kind (Some rule) ] ]

              Expect.contains
                  (ruleDefects tree)
                  (PreEmitDefect.RuleSlotUnhonourable("frm", "agree", RuleSlot.Pattern, "Checkbox"))
                  "a checkbox has no string to match"
          }

          test "FUARAN100 go-red check: the same slots on a Text control are honourable" {
              let rule =
                  { emptyRule with
                      Format = Some TextFormat.Email
                      Pattern = Some ".+@example\\.com"
                      MinLength = Some 3
                      MaxLength = Some 64 }

              let tree =
                  dashboard "root" [ ruleForm [ ruleField "email" (textKind "email") (Some rule) ] ]

              Expect.isEmpty (ruleDefects tree) "Text honours every string-shaped slot"
          }

          test "FUARAN100 go-red check: a length pair on a TextArea is honourable — only `format` is not" {
              let rule =
                  { emptyRule with
                      MinLength = Some 10
                      MaxLength = Some 500 }

              let kind =
                  FormFieldKind.TextArea(Some(FieldValue.ofText (Binding.State("notes", Some ""))), None, 4)

              let tree = dashboard "root" [ ruleForm [ ruleField "notes" kind (Some rule) ] ]

              Expect.isEmpty (ruleDefects tree) "a textarea has a length; it has no input type"
          }

          test "FUARAN101: a literal compare duplicating the control's own min warns" {
              let rule =
                  { emptyRule with
                      Compare =
                          Some
                              { Against = Binding.Static(Some(Fuaran.Core.JFloat 1.0))
                                Op = CompareOp.Gte } }

              let kind =
                  FormFieldKind.RangedNumber(
                      Some(FieldValue.ofNumber (Binding.State("qty", Some 1.0))),
                      None,
                      Some 1.0,
                      Some 99.0,
                      None
                  )

              let tree = dashboard "root" [ ruleForm [ ruleField "qty" kind (Some rule) ] ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  let expected =
                      PreEmitDefect.CompareDuplicatesBound("frm", "qty", "RangedNumber.min")

                  Expect.contains defects expected "the defect is raised"

                  let code, severity, _ = describe expected
                  Expect.equal code "FUARAN101" "stable code"

                  Expect.equal
                      severity
                      Fuaran.Core.Severity.Warning
                      "a literal operand is legal — it is just the shape that collapses the rule/bound distinction"
              | Ok() -> failtest "Expected FUARAN101, got Ok"
          }

          test "FUARAN101 go-red check: a BINDING operand is the whole point and never warns" {
              // The distinction the rule exists to protect: a rule slot does not
              // duplicate a control bound BECAUSE its operand reads something
              // that changes, where the control's bound is a literal.
              let rule =
                  { emptyRule with
                      Compare =
                          Some
                              { Against = Binding.State("floor", None)
                                Op = CompareOp.Gte } }

              let kind =
                  FormFieldKind.RangedNumber(
                      Some(FieldValue.ofNumber (Binding.State("qty", Some 1.0))),
                      None,
                      Some 1.0,
                      Some 99.0,
                      None
                  )

              let tree =
                  dashboard
                      "root"
                      [ ruleForm [ ruleField "floor" (textKind "floor") None; ruleField "qty" kind (Some rule) ] ]

              Expect.isEmpty (ruleDefects tree) "reading a sibling is what the rule slot is for"
          }

          test "FUARAN101 go-red check: a literal compare on a control with NO bound is not a duplicate" {
              let rule =
                  { emptyRule with
                      Compare =
                          Some
                              { Against = Binding.Static(Some(Fuaran.Core.JFloat 1.0))
                                Op = CompareOp.Gte } }

              let kind =
                  FormFieldKind.RangedNumber(
                      Some(FieldValue.ofNumber (Binding.State("qty", Some 1.0))),
                      None,
                      None,
                      None,
                      None
                  )

              let tree = dashboard "root" [ ruleForm [ ruleField "qty" kind (Some rule) ] ]

              Expect.isEmpty (ruleDefects tree) "there is no second source to disagree with"
          }

          test "FUARAN101 go-red check: the OPPOSITE bound is not the one duplicated" {
              // `gte` names a lower bound, so a control declaring only `max`
              // duplicates nothing — the rule is direction-aware rather than
              // firing on the mere presence of any bound.
              let rule =
                  { emptyRule with
                      Compare =
                          Some
                              { Against = Binding.Static(Some(Fuaran.Core.JFloat 1.0))
                                Op = CompareOp.Gte } }

              let kind =
                  FormFieldKind.RangedNumber(
                      Some(FieldValue.ofNumber (Binding.State("qty", Some 1.0))),
                      None,
                      None,
                      Some 99.0,
                      None
                  )

              let tree = dashboard "root" [ ruleForm [ ruleField "qty" kind (Some rule) ] ]

              Expect.isEmpty (ruleDefects tree) "a lower-bound compare and an upper bound are different claims"
          }

          // ── Phase 727 — the accessibility family ──────────────────────────

          test "FUARAN109 flags an interactive node that reaches a screen reader with no name" {
              let tree = dashboard "root" [ a11yButton "save" "" ]

              match a11yDefects tree with
              | [ PreEmitDefect.InteractiveWithoutAccessibleName(nodeId, kind, slot) ] ->
                  Expect.equal nodeId "save" "the offending node"
                  Expect.equal kind "Button" "the wire kind, as a host reads it"
                  Expect.equal slot "label" "the naming slot that is empty"
              | other -> failtestf "Expected one FUARAN109, got %A" other
          }

          test "FUARAN109/110/111 are all WARNING severity — the family's recorded posture" {
              // The decision the phase records: advisory on adoption, because
              // the rules run on every existing emission the moment they ship
              // and a gate that is red on arrival is one people step over.
              let unnamed = PreEmitDefect.InteractiveWithoutAccessibleName("n", "Button", "label")

              let dangling =
                  PreEmitDefect.DanglingAccessibilityReference("n", "labelledBy", "gone")

              let empty = PreEmitDefect.EmptyAccessibilityDeclaration("n", "label")

              for d in [ unnamed; dangling; empty ] do
                  Expect.equal (severityOf d) Fuaran.Core.Severity.Warning "advisory, not refusal"
          }

          test "FUARAN109 go-red check: a named interactive node is silent" {
              let tree = dashboard "root" [ a11yButton "save" "Save" ]

              Expect.isEmpty (a11yDefects tree) "the structural label supplies the accessible name"
          }

          test "FUARAN109 go-red check: a whitespace-only name is still no name" {
              // Admitting `\" \"` would make the rule evadable by a space, which
              // is worse than not having it — the tree would then carry a green
              // gate saying it had been checked.
              let tree = dashboard "root" [ a11yButton "save" "   " ]

              Expect.equal (a11yCodes tree) [ "FUARAN109" ] "whitespace is empty"
          }

          test "FUARAN109 go-red check: a BOUND label is never judged" {
              // It resolves at render time from data no pre-emit walk can see,
              // so calling it empty would be a guess. The family errs towards
              // silence — the same restraint FUARAN108 shows for Media.Label.
              let tree = dashboard "root" [ boundLabelButton "save" ]

              Expect.isEmpty (a11yDefects tree) "an unresolvable name is not an absent one"
          }

          test "FUARAN109 trap: a blank label WITH a declared accessibility.label is not flagged" {
              // The Phase 717 trap, stated as a test. A button whose structural
              // label is blank and whose trait names it is odd-looking and
              // perfectly announced: the browser's name computation is
              // trait label → aria-labelledby target → text content, and the
              // first arm is satisfied. Flagging it would be exactly the false
              // positive an audit cannot afford.
              let tree =
                  dashboard "root" [ a11yButton "save" "" |> withTrait (traitLabel (Binding.Static(Some "Save"))) ]

              Expect.isEmpty (a11yDefects tree) "a declared name IS a name"
          }

          test "FUARAN109 trap: a blank label with a RESOLVING labelledBy is not flagged" {
              let tree =
                  dashboard
                      "root"
                      [ markdown "caption" "Save the document"
                        a11yButton "save" ""
                        |> withTrait
                            { Defaults.Accessibility.empty with
                                LabelledBy = Some "caption" } ]

              Expect.isEmpty (a11yDefects tree) "the second arm of the name computation is satisfied"
          }

          test "FUARAN109 is derived from the language's defaults: a Link is not audited" {
              // `Fuaran.link` passes `Defaults.Accessibility.none`, so the
              // language does not declare a Link interactive and the rule does
              // not reach it — even though a Link has a structural `label` slot
              // that is just as empty. The pin is one-directional by design:
              // read the default, never a table beside it.
              let tree = dashboard "root" [ Fuaran.link "docs" "https://example.invalid" "" ]

              Expect.isEmpty (a11yDefects tree) "the language's own default is the gate"
          }

          test "FUARAN109 covers Select, Form and FileUpload, each by its own naming slot" {
              let select =
                  Fuaran.select
                      "choice"
                      { Defaults.select<Msg> with
                          Label = TextSource.Literal ""
                          Value = Some(Binding.State("choice", None)) }

              let form =
                  Fuaran.form
                      "details"
                      { Defaults.form<Msg> with
                          SubmitLabel = TextSource.Literal "" }

              let upload =
                  Fuaran.fileUpload
                      "attach"
                      { Defaults.fileUpload<Msg> with
                          Label = TextSource.Literal "" }

              let slots =
                  a11yDefects (dashboard "root" [ select; form; upload ])
                  |> List.map (function
                      | PreEmitDefect.InteractiveWithoutAccessibleName(nodeId, _, slot) -> nodeId, slot
                      | other -> failtestf "Expected FUARAN109, got %A" other)

              Expect.equal
                  slots
                  [ "choice", "label"; "details", "submitLabel"; "attach", "label" ]
                  "a form is named through its submit button; the others through their own label"
          }

          test "FUARAN110 flags an accessibility reference naming a node the tree does not carry" {
              let tree =
                  dashboard
                      "root"
                      [ a11yButton "save" "Save"
                        |> withTrait
                            { Defaults.Accessibility.empty with
                                LabelledBy = Some "no-such-node" } ]

              match a11yDefects tree with
              | [ PreEmitDefect.DanglingAccessibilityReference(nodeId, slot, target) ] ->
                  Expect.equal nodeId "save" "the referring node"
                  Expect.equal slot "labelledBy" "the slot"
                  Expect.equal target "no-such-node" "the missing target"
              | other -> failtestf "Expected one FUARAN110, got %A" other
          }

          test "FUARAN110 covers describedBy as well as labelledBy" {
              let tree =
                  dashboard
                      "root"
                      [ a11yButton "save" "Save"
                        |> withTrait
                            { Defaults.Accessibility.empty with
                                DescribedBy = Some "missing-help" } ]

              Expect.equal (a11yCodes tree) [ "FUARAN110" ] "both reference slots are judged"
          }

          test "FUARAN110 go-red check: a reference that resolves is silent" {
              let tree =
                  dashboard
                      "root"
                      [ markdown "help" "Saves your work"
                        a11yButton "save" "Save"
                        |> withTrait
                            { Defaults.Accessibility.empty with
                                DescribedBy = Some "help" } ]

              Expect.isEmpty (a11yDefects tree) "the target is in the tree"
          }

          test "FUARAN111 flags a declared accessibility slot left empty" {
              let tree =
                  dashboard "root" [ a11yButton "save" "Save" |> withTrait (traitLabel (Binding.Static(Some ""))) ]

              match a11yDefects tree with
              | [ PreEmitDefect.EmptyAccessibilityDeclaration(nodeId, slot) ] ->
                  Expect.equal nodeId "save" "the offending node"
                  Expect.equal slot "label" "the empty slot"
              | other -> failtestf "Expected one FUARAN111, got %A" other
          }

          test "FUARAN111 flags a Static slot with no value at all" {
              let tree =
                  dashboard "root" [ a11yButton "save" "Save" |> withTrait (traitLabel (Binding.Static None)) ]

              Expect.equal (a11yCodes tree) [ "FUARAN111" ] "declared and valueless is declared and empty"
          }

          test "FUARAN111 is what closes the hole FUARAN109's declared-name escape opens" {
              // The pair's whole reason for shipping together. An empty declared
              // label satisfies `declaresAccessibleName`, so it SILENCES
              // FUARAN109 — the defect suppresses its own detection — while the
              // renderer drops the empty `aria-label` and the element is named
              // by nothing. Exactly one code fires, and it is the right one.
              let tree =
                  dashboard "root" [ a11yButton "save" "" |> withTrait (traitLabel (Binding.Static(Some " "))) ]

              Expect.equal (a11yCodes tree) [ "FUARAN111" ] "109 is silenced; 111 catches what silenced it"
          }

          test "FUARAN111 owns an EMPTY reference slot — 110 does not double-report it" {
              // An empty `labelledBy` names nothing and so is trivially
              // dangling too. Reporting one value under two codes is noise
              // rather than coverage, so the reference collector excludes it.
              let tree =
                  dashboard
                      "root"
                      [ a11yButton "save" "Save"
                        |> withTrait
                            { Defaults.Accessibility.empty with
                                LabelledBy = Some "" } ]

              Expect.equal (a11yCodes tree) [ "FUARAN111" ] "one value, one finding"
          }

          test "FUARAN111 go-red check: a real declared name is silent" {
              let tree =
                  dashboard "root" [ a11yButton "save" "Save" |> withTrait (traitLabel (Binding.Static(Some "Save"))) ]

              Expect.isEmpty (a11yDefects tree) "a declared name that names something"
          }

          test "FUARAN111 go-red check: a non-Static label binding is never judged" {
              let tree =
                  dashboard
                      "root"
                      [ a11yButton "save" "Save"
                        |> withTrait (traitLabel (Binding.State("caption", None))) ]

              Expect.isEmpty (a11yDefects tree) "it resolves at runtime; emptiness is unprovable here"
          }

          test "the accessibility family is silent on a clean tree" {
              let tree =
                  dashboard
                      "root"
                      [ markdown "help" "Saves your work"
                        a11yButton "save" "Save"
                        |> withTrait
                            { Defaults.Accessibility.empty with
                                Role = Some AriaRole.Button
                                Label = Some(Binding.Static(Some "Save the document"))
                                DescribedBy = Some "help" } ]

              Expect.isEmpty (a11yDefects tree) "nothing to report"
          }

          // ── Phase 577 — FUARAN112, the wire-lossy closure backstop ──

          test "FUARAN112 flags Action.Dispatch on a tree bound for the wire" {
              let tree = dashboard "root" [ actionButton "go" (Action.dispatch NoOp) ]

              match closureDefects tree with
              | [ PreEmitDefect.WireLossyActionClosure(nodeId, slot) ] ->
                  Expect.equal nodeId "go" "the offending node"
                  Expect.equal slot "Action.Dispatch.msg" "the SlotCapability spelling, so one vocabulary names it"

                  let code, severity, message =
                      PreEmitValidate.describe (PreEmitDefect.WireLossyActionClosure(nodeId, slot))

                  Expect.equal code "FUARAN112" "the published code"
                  Expect.equal severity Fuaran.Core.Severity.Warning "advisory — the encoder is the refusal point"
                  Expect.stringContains message "go" "names the node the author must repair"
              | other -> failtestf "Expected one FUARAN112, got %A" other
          }

          test "FUARAN112 flags a Call's onResult continuation but not a declarative Call" {
              let lossy =
                  dashboard "root" [ actionButton "go" (Action.call (ApiEndpoint "/save") (fun (_: obj) -> NoOp)) ]

              match closureDefects lossy with
              | [ PreEmitDefect.WireLossyActionClosure(nodeId, slot) ] ->
                  Expect.equal nodeId "go" "the offending node"
                  Expect.equal slot "Action.Call.onResult" "the continuation slot, not the endpoint"
              | other -> failtestf "Expected one FUARAN112, got %A" other

              // The wire-representable twin — the same round trip with the result
              // written to a state slot instead of handed to a closure.
              let survivable =
                  dashboard "root" [ actionButton "go" (Action.callIntoState (ApiEndpoint "/save") "saved") ]

              Expect.isEmpty (closureDefects survivable) "into: survives the wire; onResult does not"
          }

          test "FUARAN112 reaches inside a Chain and reports each node once" {
              let tree =
                  dashboard "root" [ actionButton "go" (Action.Chain [ Action.dispatch NoOp; Action.dispatch NoOp ]) ]

              // Two closures, one node, one slot — one repair, so one finding.
              match closureDefects tree with
              | [ PreEmitDefect.WireLossyActionClosure("go", "Action.Dispatch.msg") ] -> ()
              | other -> failtestf "Expected one de-duplicated FUARAN112, got %A" other
          }

          test "FUARAN112 go-red check: the plain validate never reports it" {
              // The rule's whole premise is that relevance is the CALLER'S to
              // declare. An in-process Fable host renders `Dispatch` correctly
              // and forever, so `validate` saying nothing is the behaviour, not
              // an omission — and this is the assertion that keeps it true.
              let tree = dashboard "root" [ actionButton "go" (Action.dispatch NoOp) ]

              match PreEmitValidate.validate tree with
              | Ok() -> ()
              | Error ds ->
                  Expect.isEmpty
                      (ds
                       |> List.filter (function
                           | PreEmitDefect.WireLossyActionClosure _ -> true
                           | _ -> false))
                      "validate is silent about in-process dispatch"
          }

          test "FUARAN112 is silent on a tree whose every action is wire-representable" {
              let tree =
                  dashboard
                      "root"
                      [ actionButton "notify" (Action.notify "app.saved" (Fuaran.Core.JVal.JStr "ok"))
                        actionButton "navigate" (Action.navigate "/next")
                        actionButton "fetch" (Action.callIntoQuery (ApiEndpoint "/rows") "rows") ]

              Expect.isEmpty (closureDefects tree) "nothing here erases"
          }

          test "FUARAN115: an embed with an empty literal title is refused" {
              let tree = dashboard "root" [ embedNode "player" (TextSource.Literal "") [] ]

              Expect.equal (embedCodes tree) [ "FUARAN115" ] "the empty title is the defect"

              Expect.equal
                  (severityOf (embedDefects tree |> List.head))
                  Fuaran.Core.Severity.Error
                  "Error, not Warning — there is no legitimate shape it refuses, and a frame with no name is one a reader cannot identify"
          }

          test "FUARAN115: whitespace is empty" {
              // Admitting `\" \"` would make the rule evadable by a space, which is
              // worse than not having it — the document would then carry a green
              // gate saying it had been checked. FUARAN108's argument verbatim.
              let tree = dashboard "root" [ embedNode "player" (TextSource.Literal "   ") [] ]

              Expect.equal (embedCodes tree) [ "FUARAN115" ] "whitespace is empty"
          }

          test "FUARAN115 go-red check: a named embed is silent" {
              let tree =
                  dashboard "root" [ embedNode "player" (TextSource.Literal "Harbour restoration") [] ]

              Expect.isEmpty (embedDefects tree) "a titled embed raises nothing"
          }

          test "FUARAN115: a BOUND title is never judged" {
              // It resolves at render time from data no pre-emit walk can see, so
              // calling it empty would be a guess — the restraint FUARAN108 shows
              // one kind over, and the reason only a Literal is inspected.
              let tree =
                  dashboard "root" [ embedNode "player" (TextSource.Bound(Binding.State("title", None))) [] ]

              Expect.isEmpty (embedDefects tree) "an unresolvable title is not an absent one"
          }

          test "FUARAN116: scripts together with same-origin warns" {
              let tree =
                  dashboard
                      "root"
                      [ embedNode
                            "player"
                            (TextSource.Literal "Harbour restoration")
                            [ EmbedPermission.AllowScripts; EmbedPermission.AllowSameOrigin ] ]

              Expect.equal (embedCodes tree) [ "FUARAN116" ] "the pair is the defect"

              Expect.equal
                  (severityOf (embedDefects tree |> List.head))
                  Fuaran.Core.Severity.Warning
                  "Warning, not Error — the pair is also what every real cross-origin embed needs, and nothing in this tree says which case it is"
          }

          test "FUARAN116 go-red check: either permission ALONE is silent" {
              // Without this, a rule that fired on `AllowScripts` alone would pass
              // the assertion above and would refuse the commonest safe embed there is.
              let scriptsOnly =
                  dashboard "root" [ embedNode "p1" (TextSource.Literal "Harbour") [ EmbedPermission.AllowScripts ] ]

              let sameOriginOnly =
                  dashboard "root" [ embedNode "p2" (TextSource.Literal "Harbour") [ EmbedPermission.AllowSameOrigin ] ]

              Expect.isEmpty (embedDefects scriptsOnly) "scripts alone is not the escape"
              Expect.isEmpty (embedDefects sameOriginOnly) "same-origin alone is not the escape"
          }

          test "FUARAN116 is the NAMED PAIR, not an all-permissions rule" {
              // The phase sketched an "all permissions" rule and this is the
              // assessment, stated as a test. Fullscreen and forms are inert to the
              // sandbox escape, so a four-permission embed WITHOUT same-origin must
              // stay silent — a cardinality rule would fire here and would miss the
              // two-permission document that carries the actual hazard.
              let inertButMany =
                  dashboard
                      "root"
                      [ embedNode
                            "player"
                            (TextSource.Literal "Harbour")
                            [ EmbedPermission.AllowScripts
                              EmbedPermission.AllowForms
                              EmbedPermission.AllowFullscreen ] ]

              Expect.isEmpty (embedDefects inertButMany) "three permissions, none of them the escape"
          }

          test "FUARAN115 and FUARAN116 are reported INDEPENDENTLY" {
              // A node can carry both, and a walk that stopped at the first would
              // send an author back for a second pass after fixing it — the rule
              // FUARAN113 states one phase earlier.
              let tree =
                  dashboard
                      "root"
                      [ embedNode
                            "player"
                            (TextSource.Literal "")
                            [ EmbedPermission.AllowScripts; EmbedPermission.AllowSameOrigin ] ]

              Expect.containsAll (embedCodes tree) [ "FUARAN115"; "FUARAN116" ] "both defects of one node are reported"
          }

          // ── Phase 3179 — FUARAN200..203, inline srcDoc & box themeScope ──

          test "FUARAN200: Embed requires exactly one of Src or SrcDoc" {
              let neither =
                  Fuaran.embedSpec
                      "e-neither"
                      { Defaults.embed with
                          Title = TextSource.Literal "Missing source" }

              Expect.equal
                  (embedCodes (dashboard "root" [ neither ]))
                  [ "FUARAN200" ]
                  "neither src nor srcDoc -> FUARAN200"

              let both =
                  Fuaran.embedSpec
                      "e-both"
                      { Defaults.embed with
                          Src = Some(Binding.Static(Some "https://player.example/v"))
                          SrcDoc = Some "<p>inline</p>"
                          Title = TextSource.Literal "Both sources" }

              Expect.equal (embedCodes (dashboard "root" [ both ])) [ "FUARAN200" ] "both src and srcDoc -> FUARAN200"

              let validInline = Fuaran.embedHtml "e-inline" "<p>Safe briefing</p>" "Briefing"
              Expect.isEmpty (embedDefects (dashboard "root" [ validInline ])) "embedHtml passes FUARAN200"
          }

          test "FUARAN201: inline SrcDoc disallows any non-empty sandbox permissions (and supersedes FUARAN116)" {
              let inlinePerm =
                  Fuaran.embedSpec
                      "e-perm"
                      { Defaults.embed with
                          SrcDoc = Some "<p>Safe</p>"
                          Title = TextSource.Literal "Inline"
                          Permissions = [ EmbedPermission.AllowScripts; EmbedPermission.AllowSameOrigin ] }

              Expect.equal
                  (embedCodes (dashboard "root" [ inlinePerm ]))
                  [ "FUARAN201" ]
                  "inline srcDoc with permissions triggers FUARAN201 rather than FUARAN116"
          }

          test "FUARAN202: inline SrcDoc rejects script tags, on* handlers, and javascript:/vbscript: URIs" {
              let unsafeSamples =
                  [ "<script>alert(1)</script>"
                    "<SCRIPT SRC=\"https://evil.example/a.js\"></SCRIPT>"
                    "<img src=\"x\" onerror=\"alert(1)\">"
                    "<svg ONLOAD=alert(1)></svg>"
                    "<a href=\"javascript:alert(1)\">click</a>"
                    "<a href='vbscript:msgbox(1)'>click</a>" ]

              for idx, payload in List.indexed unsafeSamples do
                  let tree =
                      dashboard "root" [ Fuaran.embedHtml (sprintf "e-bad-%d" idx) payload "Unsafe inline" ]

                  Expect.equal (embedCodes tree) [ "FUARAN202" ] (sprintf "unsafe srcDoc #%d flagged as FUARAN202" idx)

              let safeWithJsProseAndStyle =
                  Fuaran.embedHtml
                      "e-safe"
                      "<h1>Briefing</h1><p>Never put javascript: inside an href.</p><style>p { color: #222; }</style>"
                      "Safe report"

              Expect.isEmpty
                  (embedDefects (dashboard "root" [ safeWithJsProseAndStyle ]))
                  "prose mentioning javascript: and scoped <style> pass FUARAN202"
          }

          test "FUARAN203: Box.ThemeScope validates custom property names and stylesheet-safe values" {
              let badCases =
                  [ "color", "#111"
                    "--fuaran-Primary", "#111"
                    "--fuaran-", "#111"
                    "--fuaran-color-primary", ""
                    "--fuaran-color-primary", "   "
                    "--fuaran-color-primary", "red;position:fixed"
                    "--fuaran-color-primary", "url(https://evil.example/x)"
                    "--fuaran-color-primary", "red</style><script>"
                    "--fuaran-color-primary", "/*comment*/red" ]

              for idx, (k, v) in List.indexed badCases do
                  let tree =
                      dashboard
                          "root"
                          [ Fuaran.section (sprintf "s-%d" idx) [ markdown "m" "body" ]
                            |> Fuaran.withThemeScope [ k, v ] ]

                  Expect.equal
                      (themeScopeCodes tree)
                      [ "FUARAN203" ]
                      (sprintf "unsafe themeScope (%s = %s) flagged as FUARAN203" k v)

              let goodTree =
                  dashboard
                      "root"
                      [ Fuaran.section "s-ok" [ markdown "m-ok" "body" ]
                        |> Fuaran.withThemeScope
                            [ "--fuaran-color-primary", "#0f766e"
                              "--fuaran-space-4", "1rem"
                              "--fuaran-radius-md", "8px" ] ]

              Expect.isEmpty (themeScopeDefects goodTree) "conforming --fuaran-* themeScope passes FUARAN203"
          }

          // ── Phase 3180 — FUARAN204..206, Box.KeyBindings & Slider ──

          test "FUARAN204: duplicate BoxKey entries on Box.KeyBindings report FUARAN204" {
              let dupBox =
                  Fuaran.section "b-dup" [ markdown "m" "body" ]
                  |> Fuaran.withKeyBindings
                      [ { Key = BoxKey.Enter
                          Action = Action.Notify("a", Fuaran.Core.JBool true) }
                        { Key = BoxKey.Escape
                          Action = Action.Notify("b", Fuaran.Core.JBool false) }
                        { Key = BoxKey.Enter
                          Action = Action.Notify("c", Fuaran.Core.JBool true) } ]

              let defects =
                  match PreEmitValidate.validate (dashboard "root" [ dupBox ]) with
                  | Ok() -> []
                  | Error ds -> ds

              let codes =
                  defects
                  |> List.map (fun d ->
                      let c, _, _ = PreEmitValidate.describe d
                      c)

              Expect.contains codes "FUARAN204" "duplicate BoxKey must trigger FUARAN204"

              let uniqueBox =
                  Fuaran.section "b-ok" [ markdown "m" "body" ]
                  |> Fuaran.withKeyBindings
                      [ { Key = BoxKey.ArrowUp
                          Action = Action.Notify("up", Fuaran.Core.JBool true) }
                        { Key = BoxKey.ArrowDown
                          Action = Action.Notify("dn", Fuaran.Core.JBool false) } ]

              Expect.equal
                  (PreEmitValidate.validate (dashboard "root" [ uniqueBox ]))
                  (Ok())
                  "distinct BoxKey bindings pass"
          }

          test "FUARAN205: Slider invalid bounds or non-positive step report FUARAN205" {
              let mkForm kind =
                  dashboard
                      "root"
                      [ Fuaran.form
                            "f-sl"
                            { Defaults.form with
                                Fields =
                                    [ { Defaults.formField with
                                          Id = "sl"
                                          Label = TextSource.Literal "S"
                                          Kind = kind } ] } ]

              let inverted =
                  mkForm (FormFieldKind.sliderDeclarative (Binding.Static(Some 5.0)) 10.0 10.0 None None)

              let nonFinite =
                  mkForm (
                      FormFieldKind.sliderDeclarative
                          (Binding.Static(Some 5.0))
                          0.0
                          System.Double.PositiveInfinity
                          None
                          None
                  )

              let zeroStep =
                  mkForm (FormFieldKind.sliderDeclarative (Binding.Static(Some 5.0)) 0.0 10.0 (Some 0.0) None)

              for t in [ inverted; nonFinite; zeroStep ] do
                  let defects =
                      match PreEmitValidate.validate t with
                      | Ok() -> []
                      | Error ds -> ds

                  let codes =
                      defects
                      |> List.map (fun d ->
                          let c, _, _ = PreEmitValidate.describe d
                          c)

                  Expect.contains codes "FUARAN205" "invalid Slider bounds or step trigger FUARAN205"
          }

          test "FUARAN206: Slider static value outside [min, max] warns FUARAN206" {
              let outOfRange =
                  dashboard
                      "root"
                      [ Fuaran.form
                            "f-sl-oor"
                            { Defaults.form with
                                Fields =
                                    [ { Defaults.formField with
                                          Id = "sl"
                                          Label = TextSource.Literal "S"
                                          Kind =
                                              FormFieldKind.sliderDeclarative
                                                  (Binding.Static(Some 120.0))
                                                  0.0
                                                  100.0
                                                  (Some 5.0)
                                                  (Some "%") } ] } ]

              let defects =
                  match PreEmitValidate.validate outOfRange with
                  | Ok() -> []
                  | Error ds -> ds

              let codes =
                  defects
                  |> List.map (fun d ->
                      let c, _, _ = PreEmitValidate.describe d
                      c)

              Expect.contains codes "FUARAN206" "out-of-range Slider static value warns FUARAN206"
          }

          // ── Phase 1472 — FUARAN124, a direction nothing can read ─────────

          test "FUARAN124: a declared direction on a glyph is reported" {
              let tree =
                  dashboard "root" [ Fuaran.icon "glyph" "trending-up" |> Node.withDirection TextDirection.Ltr ]

              Expect.equal (directionCodes tree) [ "FUARAN124" ] "an icon lays out no text for a direction to govern"

              Expect.equal
                  (severityOf (directionDefects tree |> List.head))
                  Fuaran.Core.Severity.Warning
                  "Warning, not Error — the declaration is inert rather than harmful, and a tree mid-edit is an ordinary authoring step"
          }

          test "FUARAN124: the whole textless set is reported" {
              let cases =
                  [ "glyph", Fuaran.icon "glyph" "trending-up"
                    "bars", Fuaran.skeleton "bars" 3
                    "spark", Fuaran.sparkline "spark" Defaults.sparkline ]

              for name, leaf in cases do
                  let tree = dashboard "root" [ leaf |> Node.withDirection TextDirection.Rtl ]
                  Expect.equal (directionCodes tree) [ "FUARAN124" ] $"{name} carries no run to isolate"
          }

          test "FUARAN124 go-red check: a direction on text is silent" {
              // The rule must not fire on the case the slot EXISTS for — this is
              // the assertion that separates a rule from a blanket refusal.
              let tree =
                  dashboard "root" [ Fuaran.markdown "ref" "RR123456789IL" |> Node.withDirection TextDirection.Ltr ]

              Expect.isEmpty
                  (directionDefects tree)
                  "a value that reads left-to-right inside right-to-left prose is the point"
          }

          test "FUARAN124 go-red check: an UNDECLARED direction on a glyph is silent" {
              let tree = dashboard "root" [ Fuaran.icon "glyph" "trending-up" ]

              Expect.isEmpty
                  (directionDefects tree)
                  "Auto is the identity — a node that declares nothing is not a defect"
          }

          test "FUARAN124: a CONTAINER is never reported, however textless" {
              // `dir` inherits, so a direction on a container governs everything
              // beneath it — live, not dead. The restraint is what keeps the rule
              // worth reading.
              let tree =
                  dashboard
                      "root"
                      [ Fuaran.stack
                            "row"
                            { Defaults.stack<Msg> with
                                Children = [ Fuaran.markdown "ref" "RR123456789IL" ] }
                        |> Node.withDirection TextDirection.Rtl ]

              Expect.isEmpty (directionDefects tree) "a container passes its direction to its children"
          }

          // ── Phase 1122 — FUARAN128, a timed advance with nowhere to go ──

          test "FUARAN128: an interval on a Selection-driven switch is reported" {
              // The sharper of the two shapes, and the reason the rule exists:
              // nothing about this document LOOKS wrong. The interval is there,
              // the cases are there, and the carousel simply never moves —
              // because auto-advance writes the switch's OWN key and this
              // switch's branch is driven by another node entirely.
              let tree =
                  dashboard
                      "root"
                      [ advancingSwitch
                            "carousel"
                            (Binding.Selection("grid", (fun (raw: obj) -> unbox raw), None, Some "status"))
                            (Some 5000)
                            [ "a"; "b"; "c" ] ]

              Expect.equal
                  (autoAdvanceCodes tree)
                  [ "FUARAN128" ]
                  "a switch with no state key of its own has nothing an advance could write"

              Expect.equal
                  (severityOf (autoAdvanceDefects tree |> List.head))
                  Fuaran.Core.Severity.Warning
                  "Warning, not Error — an inert declaration is not harmful"
          }

          test "FUARAN128: an interval on a single-case switch is reported" {
              let tree =
                  dashboard "root" [ advancingSwitch "carousel" (Binding.State("slide", None)) (Some 5000) [ "a" ] ]

              Expect.equal
                  (autoAdvanceCodes tree)
                  [ "FUARAN128" ]
                  "the only advance available is from the showing case back to itself"
          }

          test "FUARAN128: a switch with no cases at all is reported once, not twice" {
              // Both conditions are arguably true here — no writable advance
              // target AND fewer than two cases — and the rule reports ONE, on
              // the FUARAN126 restraint: one defect with one fix, and two
              // findings on the same node would bury it.
              let tree =
                  dashboard "root" [ advancingSwitch "carousel" (Binding.State("slide", None)) (Some 5000) [] ]

              Expect.equal (autoAdvanceCodes tree) [ "FUARAN128" ] "one node, one finding"
          }

          test "FUARAN128 go-red check: an interval on a two-case state switch is silent" {
              // The go-red twin for both arms above. If the rule ever widens to
              // refuse a legitimate auto-advancing carousel, this is the
              // assertion that catches it.
              let tree =
                  dashboard
                      "root"
                      [ advancingSwitch "carousel" (Binding.State("slide", None)) (Some 5000) [ "a"; "b" ] ]

              Expect.isEmpty
                  (autoAdvanceDefects tree)
                  "a state-keyed switch with two cases and an interval is exactly what the field is for"
          }

          test "FUARAN128 go-red check: a Selection-driven switch with NO interval is silent" {
              // The other half of the discriminator: the rule is about the
              // INTERVAL being inert, never about the selector being unusual.
              // A `Selection`-driven switch is an ordinary, shipped shape
              // (Phase 768) and must stay silent without one.
              let tree =
                  dashboard
                      "root"
                      [ advancingSwitch
                            "carousel"
                            (Binding.Selection("grid", (fun (raw: obj) -> unbox raw), None, Some "status"))
                            None
                            [ "a"; "b"; "c" ] ]

              Expect.isEmpty (autoAdvanceDefects tree) "no interval declared, so nothing can be inert"
          }

          test "FUARAN128 go-red check: a single-case switch with NO interval is silent" {
              let tree =
                  dashboard "root" [ advancingSwitch "carousel" (Binding.State("slide", None)) None [ "a" ] ]

              Expect.isEmpty (autoAdvanceDefects tree) "a one-case switch is a legitimate conditional region"
          }

          // ── Phase 1473 — FUARAN125, a print break with nothing to act on ──

          test "FUARAN125: keepTogether on a childless box is reported" {
              let tree = dashboard "root" [ breakBox "empty" BoxRole.Group true false [] ]

              Expect.equal
                  (printBreakCodes tree)
                  [ "FUARAN125" ]
                  "there is no subtree inside an empty box that a page boundary could split"

              Expect.equal
                  (severityOf (printBreakDefects tree |> List.head))
                  Fuaran.Core.Severity.Warning
                  "Warning, not Error — an inert declaration is not harmful, and a container whose children arrive in a later authoring step is an ordinary mid-edit tree"
          }

          test "FUARAN125 go-red check: keepTogether on a container WITH children is silent" {
              // The case the slot exists for. Without this assertion the rule
              // above is indistinguishable from a blanket refusal of the field.
              let tree =
                  dashboard
                      "root"
                      [ breakBox "totals" BoxRole.Section true false [ Fuaran.markdown "gross" "Gross 1,440.00" ] ]

              Expect.isEmpty (printBreakDefects tree) "keeping a real subtree whole across a page boundary is the point"
          }

          test "FUARAN125 go-red check: breakBefore on a childless box is silent" {
              // The deliberate asymmetry, asserted rather than left to the
              // comment: an empty box still generates a box, so a break BEFORE
              // it is a live instruction where a break INSIDE it is not.
              let tree = dashboard "root" [ breakBox "empty" BoxRole.Group false true [] ]

              Expect.isEmpty
                  (printBreakDefects tree)
                  "a break before an empty box still moves the following content to a fresh page"
          }

          test "FUARAN125 go-red check: an UNDECLARED print break is silent" {
              let tree = dashboard "root" [ breakBox "plain" BoxRole.Group false false [] ]

              Expect.isEmpty
                  (printBreakDefects tree)
                  "false is the identity — a container that declares nothing is not a defect"
          }

          test "FUARAN125: repeatHeader on a grid with no columns is reported" {
              let tree = dashboard "root" [ repeatHeaderGrid "grid" [] ]

              Expect.equal
                  (printBreakCodes tree)
                  [ "FUARAN125" ]
                  "repeating a header at the top of every page needs a header row group with something in it"
          }

          test "FUARAN125 go-red check: repeatHeader on a grid WITH columns is silent" {
              let column: ColumnErased<Msg> =
                  { Defaults.columnErased with
                      Label = "Line"
                      Field = Some "line" }

              let tree = dashboard "root" [ repeatHeaderGrid "grid" [ column ] ]

              Expect.isEmpty (printBreakDefects tree) "a grid that renders a header row is exactly what the slot is for"
          }

          // ── Phase 1125 — FUARAN131, an export with nothing to export ──

          test "FUARAN131: exportable on a grid naming no row source is reported" {
              let tree = dashboard "root" [ exportableGrid "grid" noRowSource [ exportColumn ] ]

              Expect.equal
                  (exportCodes tree)
                  [ "FUARAN131" ]
                  "a control offering the reader rows the grid can never be given is a dead control"
          }

          test "FUARAN131: exportable on a data-bound grid with no columns is reported" {
              let tree = dashboard "root" [ exportableGrid "grid" exportSource [] ]

              Expect.equal
                  (exportCodes tree)
                  [ "FUARAN131" ]
                  "the columns are the exported file's fields, so with none the file has no fields at all"
          }

          test "FUARAN131 go-red check: exportable on a grid with a source AND columns is silent" {
              let tree = dashboard "root" [ exportableGrid "grid" exportSource [ exportColumn ] ]

              Expect.isEmpty
                  (exportDefects tree)
                  "a grid with rows to give and fields to give them in is what the slot is for"
          }

          test "FUARAN131 go-red check: an UNDECLARED export is silent however empty the grid" {
              // The rule is about the DECLARATION, not about emptiness: a grid
              // with no source and no columns is an ordinary mid-edit tree, and
              // reporting it here would be reporting something this code has no
              // opinion on.
              let tree = dashboard "root" [ seedingGrid "grid" "unused" ]

              Expect.isEmpty (exportDefects tree) "no export declared, nothing for this rule to say"
          }

          test "FUARAN131 go-red check: a source that RESOLVES to no rows is never reported" {
              // How many rows a source yields is a runtime fact for every binding
              // shape, an empty result is a legitimate state of a correct grid,
              // and the export of an empty grid is a header record — a true
              // statement about the data rather than a failure. The restraint is
              // asserted, not merely documented.
              let tree =
                  dashboard "root" [ exportableGrid "grid" (Binding.Static(Some Seq.empty)) [ exportColumn ] ]

              Expect.isEmpty
                  (exportDefects tree)
                  "an empty grid exports a header record, which is correct rather than dead"
          }

          test "FUARAN125 go-red check: keepRowsTogether is never reported" {
              // Whether a grid HAS rows is a property of its resolved source,
              // which is a runtime fact for every binding shape here — so a rule
              // over it would accuse a correct grid whose rows had not arrived.
              // The restraint is asserted, not merely documented.
              let tree =
                  match (seedingGrid "grid" "unused").Kind with
                  | NodeKind.DataGrid spec ->
                      dashboard
                          "root"
                          [ { Id = "grid"
                              Kind = NodeKind.DataGrid { spec with KeepRowsTogether = true }
                              State = None
                              Style = None
                              Accessibility = None
                              Fallback = None
                              ExtraAttributes = None
                              KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
                              Tooltip = None
                              Visible = None
                              Motion = None } ]
                  | _ -> failwith "seedingGrid must produce a DataGrid"

              Expect.isEmpty
                  (printBreakDefects tree)
                  "the row count is not knowable pre-emit, so nothing is claimed about it"
          }

          // ── Phase 1120 — FUARAN126 / FUARAN127, the tree's two row rules ──

          test "FUARAN126: two sibling rows sharing an id are reported" {
              let tree =
                  dashboard
                      "root"
                      [ Fuaran.tree
                            "t"
                            [ row "goods" (TextSource.Literal "Goods") []
                              row "goods" (TextSource.Literal "Ledger") [] ] ]

              Expect.equal
                  (treeCodes tree)
                  [ "FUARAN126" ]
                  "a repeated row id makes the expanded set and the selection ambiguous"

              Expect.equal
                  (severityOf (treeDefects tree |> List.head))
                  Fuaran.Core.Severity.Error
                  "Error, not Warning — there is no legitimate shape it refuses: two rows meaning the same thing are one row"
          }

          test "FUARAN126: a repeat ACROSS LEVELS is reported, not only between siblings" {
              // The State keys the ids name are FLAT — the expanded set carries no
              // path — so a child sharing its grandparent's id is exactly as
              // ambiguous as two rows side by side. A rule that walked sibling
              // groups independently would pass this and is the likely wrong
              // implementation, which is why the case is pinned.
              let tree =
                  dashboard
                      "root"
                      [ Fuaran.tree
                            "t"
                            [ row
                                  "archive"
                                  (TextSource.Literal "Archive")
                                  [ row
                                        "1823"
                                        (TextSource.Literal "1823")
                                        [ row "archive" (TextSource.Literal "Deeds") [] ] ] ] ]

              Expect.equal (treeCodes tree) [ "FUARAN126" ] "depth does not disambiguate a flat key"
          }

          test "FUARAN126: a row id repeated four times is THREE findings, one per later row" {
              let tree =
                  dashboard
                      "root"
                      [ Fuaran.tree
                            "t"
                            [ row "a" (TextSource.Literal "One") []
                              row "a" (TextSource.Literal "Two") []
                              row "a" (TextSource.Literal "Three") []
                              row "a" (TextSource.Literal "Four") [] ] ]

              // WIRE_FORMAT §27.8.2: a finding whose subject is a repetition is one
              // at each occurrence after the first — the count of rows to change.
              Expect.equal
                  (treeCodes tree)
                  [ "FUARAN126"; "FUARAN126"; "FUARAN126" ]
                  "one finding at each row after the first"
          }

          test "FUARAN126 go-red check: distinct ids at every level are silent" {
              // The rule must not fire on the shape the kind EXISTS for. Note the
              // nesting: a walk that never recursed would also pass this, which is
              // why the across-levels case above is asserted alongside it.
              let tree =
                  dashboard
                      "root"
                      [ Fuaran.tree
                            "t"
                            [ row
                                  "goods"
                                  (TextSource.Literal "Goods")
                                  [ row "cocoa" (TextSource.Literal "Cocoa") []
                                    row "yarn" (TextSource.Literal "Yarn") [] ]
                              row "ledger" (TextSource.Literal "Ledger") [] ] ]

              Expect.isEmpty (treeDefects tree) "an ordinary hierarchy names every row once"
          }

          test "FUARAN127: an empty literal row label is reported" {
              let tree =
                  dashboard "root" [ Fuaran.tree "t" [ row "a" (TextSource.Literal "") [] ] ]

              Expect.equal
                  (treeCodes tree)
                  [ "FUARAN127" ]
                  "a row's label is the only thing a reader walking the hierarchy has"

              Expect.equal
                  (severityOf (treeDefects tree |> List.head))
                  Fuaran.Core.Severity.Error
                  "Error, not Warning — Defaults.treeItem carries the empty literal, so every reading of one is a defect"
          }

          test "FUARAN127: whitespace is empty, and a NESTED row is judged too" {
              let tree =
                  dashboard
                      "root"
                      [ Fuaran.tree
                            "t"
                            [ row "goods" (TextSource.Literal "Goods") [ row "cocoa" (TextSource.Literal "   ") [] ] ] ]

              Expect.equal
                  (treeCodes tree)
                  [ "FUARAN127" ]
                  "a label of spaces is not a name, and the walk reaches every depth"
          }

          test "FUARAN127 go-red check: a BOUND label is not judged" {
              // FUARAN108's restraint. A bound label resolves at render time from
              // data this walk cannot see, so calling it empty would be a guess —
              // and the rule would then accuse a correct document.
              let tree =
                  dashboard
                      "root"
                      [ Fuaran.tree "t" [ row "a" (TextSource.Bound(Binding.State("rowLabel", None))) [] ] ]

              Expect.isEmpty (treeDefects tree) "an unresolved binding is not an empty label"
          }

          test "FUARAN126 + FUARAN127: one tree can carry both, and both are reported" {
              // FUARAN113's reason: a walk that stopped at the first would send an
              // author back for a second pass.
              let tree =
                  dashboard
                      "root"
                      [ Fuaran.tree "t" [ row "a" (TextSource.Literal "") []; row "a" (TextSource.Literal "Two") [] ] ]

              Expect.containsAll
                  (treeCodes tree)
                  [ "FUARAN126"; "FUARAN127" ]
                  "both rules report independently of each other"
          }

          test "FUARAN118: an empty literal tooltip is reported" {
              let tree = dashboard "root" [ tooltipNode "note" (TextSource.Literal "") None ]

              Expect.equal (tooltipCodes tree) [ "FUARAN118" ] "the empty hint is the defect"

              Expect.equal
                  (severityOf (tooltipDefects tree |> List.head))
                  Fuaran.Core.Severity.Warning
                  "Warning, not Error — what is wrong is the declaration, not the document; a node with no hint is the ordinary state of almost every node"
          }

          test "FUARAN118: whitespace is empty" {
              let tree = dashboard "root" [ tooltipNode "note" (TextSource.Literal "   ") None ]

              Expect.equal (tooltipCodes tree) [ "FUARAN118" ] "whitespace is empty"
          }

          test "FUARAN118 go-red check: a real hint is silent" {
              let tree =
                  dashboard "root" [ tooltipNode "note" (TextSource.Literal "Updated nightly.") None ]

              Expect.isEmpty (tooltipDefects tree) "a hint that says something raises nothing"
          }

          test "FUARAN118: a BOUND or I18n hint is never judged" {
              // It resolves at render time from data no pre-emit walk can see, so
              // calling it empty would be a guess — the family's standing restraint.
              let bound =
                  dashboard "root" [ tooltipNode "b" (TextSource.Bound(Binding.State("hint", None))) None ]

              let i18n =
                  dashboard "root" [ tooltipNode "i" (TextSource.I18n("hint.key", Map.empty)) None ]

              Expect.isEmpty (tooltipDefects bound) "an unresolvable hint is not an absent one"
              Expect.isEmpty (tooltipDefects i18n) "nor is a translated one"
          }

          test "FUARAN119: a hint on a statically hidden node warns" {
              let tree =
                  dashboard
                      "root"
                      [ tooltipNode "note" (TextSource.Literal "Updated nightly.") (Some(Binding.Static(Some true))) ]

              Expect.equal (tooltipCodes tree) [ "FUARAN119" ] "the hidden declaration is the defect"

              Expect.equal
                  (severityOf (tooltipDefects tree |> List.head))
                  Fuaran.Core.Severity.Warning
                  "Warning, not Error — a decorative node with a debugging hint is a legitimate shape this walk cannot tell from the mistake"
          }

          test "FUARAN119 go-red check: hidden FALSE, and a BOUND hidden, are silent" {
              // Without the second half this rule would fire on every node that is
              // conditionally hidden, forever — which is most of them — and a bound
              // `hidden` says nothing about the state the hint will be read in.
              let notHidden =
                  dashboard
                      "root"
                      [ tooltipNode "n1" (TextSource.Literal "Updated nightly.") (Some(Binding.Static(Some false))) ]

              let boundHidden =
                  dashboard
                      "root"
                      [ tooltipNode
                            "n2"
                            (TextSource.Literal "Updated nightly.")
                            (Some(Binding.State("collapsed", None))) ]

              Expect.isEmpty (tooltipDefects notHidden) "an explicit not-hidden is not hidden"
              Expect.isEmpty (tooltipDefects boundHidden) "a bound hidden is not judged"
          }

          test "FUARAN118 and FUARAN119 are reported INDEPENDENTLY" {
              let tree =
                  dashboard "root" [ tooltipNode "note" (TextSource.Literal "") (Some(Binding.Static(Some true))) ]

              Expect.containsAll
                  (tooltipCodes tree)
                  [ "FUARAN118"; "FUARAN119" ]
                  "both defects of one node are reported"
          }

          test "a node with NO tooltip raises neither rule" {
              // The trait is on every node in every tree, so a rule that quantified
              // over nodes rather than over DECLARATIONS would fire estate-wide.
              let tree = dashboard "root" [ markdown "note" "Body" ]

              Expect.isEmpty (tooltipDefects tree) "an absent trait is not a declaration"
          } ]

[<Tests>]
let comboboxOptionRuleTests =
    testList
        "PreEmitValidate — FUARAN120, the option-less combobox (Phase 1113)"
        [ test "FUARAN120: an EMPTY static option list is reported" {
              let tree = comboboxForm "country" (Binding.Static(Some []))

              Expect.equal
                  (comboboxDefects tree
                   |> List.map (fun d -> let c, _, _ = PreEmitValidate.describe d in c))
                  [ "FUARAN120" ]
                  "the empty static source is the defect"

              Expect.equal
                  (severityOf (comboboxDefects tree |> List.head))
                  Fuaran.Core.Severity.Warning
                  "Warning, not Error — an empty static list is a legitimate transitional authoring state"
          }

          test "FUARAN120: an ABSENT static payload is the same defect" {
              // `Static None` and `Static (Some [])` both say "no options, and
              // none coming". Reporting one and not the other would make the
              // rule evadable by a spelling.
              let tree = comboboxForm "country" (Binding.Static None)

              Expect.isNonEmpty (comboboxDefects tree) "an absent static payload is an empty option set"
          }

          test "FUARAN120 go-red check: a NON-static source is silent" {
              // The half that keeps the rule usable. A Query suggestion feed is
              // empty at authoring time BY CONSTRUCTION and is the shape this
              // control exists for; firing on it would make the rule one authors
              // switch off, which costs the estate the rule on the real defect.
              let queryBound =
                  comboboxForm "city" (Binding.Query("cities", (fun (raw: obj) -> unbox raw), None))

              let stateBound = comboboxForm "city" (Binding.State("cityOptions", None))

              Expect.isEmpty (comboboxDefects queryBound) "a Query option source is not judged"
              Expect.isEmpty (comboboxDefects stateBound) "a State option source is not judged"
          }

          test "FUARAN120 go-red check: a NON-EMPTY static list is silent" {
              let tree =
                  comboboxForm
                      "country"
                      (Binding.Static(
                          Some
                              [ { Value = "fra"
                                  Label = TextSource.Literal "France" } ]
                      ))

              Expect.isEmpty (comboboxDefects tree) "a populated option set is the ordinary case"
          }

          test "FUARAN120 reaches a FILTER chip, not only a form field" {
              // A chip carries an ordinary FormFieldKind since the 0.2.0
              // unification, so an identically-broken chip must report the same
              // rule; one walk that saw only forms would be residue.
              let tree = comboboxFilters "region" (Binding.Static(Some []))

              Expect.isNonEmpty (comboboxDefects tree) "the chip's combobox is judged by the same rule"
          }

          test "a form with no combobox raises the rule nowhere" {
              let tree =
                  Fuaran.form
                      "f"
                      { Defaults.form with
                          Fields =
                              [ { Defaults.formField with
                                    Id = "name"
                                    Label = TextSource.Literal "Name"
                                    Kind =
                                        FormFieldKind.Text(
                                            Some(FieldValue.ofText (Binding.State("name", Some ""))),
                                            None
                                        ) } ]
                          SubmitLabel = TextSource.Literal "Save" }

              Expect.isEmpty (comboboxDefects tree) "a control that is not a combobox is not judged"
          } ]

// ─── Phase 1115 fixtures ─ FUARAN121, the unconsumed upload gesture ────────

/// A file upload with the two gesture flags and the handler under the test's
/// control. Everything else is `Defaults.fileUpload`, because the rule looks
/// only at that pairing and a fixture varying more would suggest otherwise.
let private uploadWith (dropTarget: bool) (acceptPaste: bool) (handler: bool) : Node<Msg> =
    Fuaran.fileUpload
        "up"
        { Defaults.fileUpload with
            Label = TextSource.Literal "Upload"
            OnSelect = (if handler then Some(fun _ -> Action.Chain []) else None)
            DropTarget = dropTarget
            AcceptPaste = acceptPaste }

/// Only the Phase 1115 defect, for the reason `embedDefects` states.
let private uploadDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.UploadGestureWithoutHandler _ -> true
            | _ -> false)

[<Tests>]
let uploadGestureRuleTests =
    testList
        "PreEmitValidate — FUARAN121, the unconsumed upload gesture (Phase 1115)"
        [ test "FUARAN121: a drop target with no onSelect is reported" {
              let tree = uploadWith true false false

              Expect.equal
                  (uploadDefects tree
                   |> List.map (fun d -> let c, _, _ = PreEmitValidate.describe d in c))
                  [ "FUARAN121" ]
                  "the declared gesture with nothing to consume it is the defect"

              Expect.equal
                  (severityOf (uploadDefects tree |> List.head))
                  Fuaran.Core.Severity.Warning
                  "Warning, not Error — a tree assembled before its handler is wired is an ordinary step"
          }

          test "FUARAN121: paste alone is the same defect" {
              Expect.isNonEmpty (uploadDefects (uploadWith false true false)) "acceptPaste is judged too"
          }

          test "FUARAN121 names BOTH gestures when both are declared" {
              // The message is the whole remedy here — an author told only
              // 'a gesture' has to go and find which.
              let _, _, message =
                  PreEmitValidate.describe (uploadDefects (uploadWith true true false) |> List.head)

              Expect.stringContains message "dropTarget and acceptPaste" "both declarations are named"
          }

          test "FUARAN121 go-red check: a WIRED gesture is silent" {
              // The half that keeps the rule usable: this is the shape the
              // phase exists to enable, and a rule that fired on it would be
              // one authors switch off.
              Expect.isEmpty (uploadDefects (uploadWith true true true)) "a handler consumes both gestures"
          }

          test "FUARAN121: the DEFAULT record's own drop target is reported (Phase 1646)" {
              // The shape the rule most exists for, and the one it could not
              // see for three releases: `Defaults.fileUpload` shipped
              // `OnSelect = Some (fun _ -> Action.Chain [])`, so every upload
              // built from it carried a handler that consumes nothing, and
              // `OnSelect.IsNone` was false on exactly the document the rule
              // describes. Phase 1646 made the default `None`.
              //
              // Written against the DEFAULT rather than through `uploadWith`
              // deliberately: the fixture above sets `OnSelect` explicitly on
              // every leg, so it passed before this change and passes after, and
              // could never have caught the default. What is under test here is
              // `Defaults.fileUpload` itself.
              let tree =
                  Fuaran.fileUpload
                      "up-default"
                      { Defaults.fileUpload with
                          Label = TextSource.Literal "Drop a file"
                          DropTarget = true }

              Expect.equal
                  (uploadDefects tree
                   |> List.map (fun d -> let c, _, _ = PreEmitValidate.describe d in c))
                  [ "FUARAN121" ]
                  "a default-built upload declaring a drop target has nothing consuming it"
          }

          test "FUARAN121 go-red check: a handler-less PLAIN picker is silent" {
              // The rule is about the pairing, not about the handler. A plain
              // upload with no handler is a legitimate authoring intermediate,
              // and the user agent's own chrome still shows the chosen file —
              // which is exactly the feedback a drop has none of.
              Expect.isEmpty
                  (uploadDefects (uploadWith false false false))
                  "no gesture is declared, so none is unconsumed"
          } ]

// ─── Phase 1119 fixtures ─ FUARAN122 / FUARAN123, the anchor declaration ───

/// A modal/popover surface with the two Phase 1119 members under the test's
/// control, wrapped in a `Box` beside a sibling the anchor can legitimately
/// name. The wrapper is load-bearing rather than scenery: FUARAN122's dangling
/// half is judged against the WHOLE tree's node ids, so a fixture with nothing
/// to point at could only ever produce the dangling verdict.
let private surfaceWith (modality: ModalityKind) (anchor: string option) : Node<Msg> =
    Fuaran.stack
        "page"
        { Defaults.stack<Msg> with
            Children =
                [ Fuaran.button
                      "swatch"
                      { Defaults.button with
                          Label = TextSource.Literal "Colour" }
                  Fuaran.modal
                      "surface"
                      { Defaults.modal with
                          Open = Binding.State("open", Some false)
                          OnDismiss = Some(Action.Chain [])
                          Modality = modality
                          Anchor = anchor } ] }

/// Only the Phase 1119 defects, for the reason `embedDefects` states.
let private anchorDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.PopoverWithoutAnchor _
            | PreEmitDefect.AnchorOnBlockingModal _ -> true
            | _ -> false)

let private codesOf (tree: Node<Msg>) =
    anchorDefects tree
    |> List.map (fun d ->
        let c, _, _ = PreEmitValidate.describe d
        c)

[<Tests>]
let popoverAnchorRuleTests =
    testList
        "PreEmitValidate — FUARAN122 / FUARAN123, the anchor declaration (Phase 1119)"
        [ test "FUARAN122: a popover with no anchor is reported" {
              let tree = surfaceWith ModalityKind.Popover None

              Expect.equal (codesOf tree) [ "FUARAN122" ] "an unanchored popover is the defect"

              Expect.equal
                  (severityOf (anchorDefects tree |> List.head))
                  Fuaran.Core.Severity.Warning
                  "Warning — the document is well-formed and renders; it just does not do what it says"
          }

          test "FUARAN122: a popover anchored at an id the tree does not carry is the SAME code" {
              let tree = surfaceWith ModalityKind.Popover (Some "swatch-typo")

              Expect.equal (codesOf tree) [ "FUARAN122" ] "one consequence, one remedy, one code"

              // The payload discriminates, and the message is where that has to
              // show: an author told only 'unanchored' would go looking for a
              // missing declaration that is right there in front of them.
              let _, _, message = PreEmitValidate.describe (anchorDefects tree |> List.head)

              Expect.stringContains message "swatch-typo" "the dangling id is named, so a typo is findable"
          }

          test "FUARAN123: an anchor on a blocking modal is a different code" {
              let tree = surfaceWith ModalityKind.Modal (Some "swatch")

              Expect.equal (codesOf tree) [ "FUARAN123" ] "a dead declaration, not an absent one"

              let _, _, message = PreEmitValidate.describe (anchorDefects tree |> List.head)

              Expect.stringContains message "dead declaration" "the message says what is wrong with it"
          }

          test "FUARAN122 go-red check: a popover anchored at a REAL node is silent" {
              // The shape the phase exists to enable. A rule that fired here
              // would be one authors switch off, which costs the estate the rule
              // on the two real defects.
              Expect.isEmpty
                  (anchorDefects (surfaceWith ModalityKind.Popover (Some "swatch")))
                  "the anchor resolves, so there is nothing to report"
          }

          test "FUARAN123 go-red check: a plain modal with no anchor is silent" {
              // The pre-1119 shape, which is every modal document ever written.
              // If this fired, the rule would report the entire existing corpus.
              Expect.isEmpty
                  (anchorDefects (surfaceWith ModalityKind.Modal None))
                  "no modality declared, no anchor declared, nothing to say"
          } ]

// ─── Phase 1123 fixtures ─ FUARAN129 / FUARAN130, cross-container transfer ──
//
//  The pairing rule is the first in this module whose subject is a RELATION
//  BETWEEN TWO NODES, so every fixture below is a two-grid tree: a one-grid
//  fixture could not express the passing case at all, which is itself the
//  argument for judging the rule post-walk rather than per node.

let private transferGrid
    (id: string)
    (outKey: string option)
    (inKey: string option)
    (rowKeyField: string option)
    : Node<Msg> =
    { Id = id
      Kind =
        NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = Binding.State(id + "-rows", None)
                RowKeyField = rowKeyField
                Columns =
                    [ { Defaults.columnErased with
                          Label = "Task"
                          Field = Some "task" } ]
                TransferInKey = inKey
                TransferOutKey = outKey }
        )
      Accessibility = None
      Fallback = None
      ExtraAttributes = None
      KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
      Motion = None
      State = None
      Style = None
      Tooltip = None
      Visible = None }

let private board (grids: Node<Msg> list) : Node<Msg> = dashboard "board" grids

let private transferDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.DeadTransferPairing _
            | PreEmitDefect.TransferWithoutRowIdentity _ -> true
            | _ -> false)

let private transferCodes (tree: Node<Msg>) : string list =
    transferDefects tree
    |> List.map (fun d ->
        let code, _, _ = PreEmitValidate.describe d
        code)

[<Tests>]
let crossContainerTransferTests =
    testList
        "PreEmitValidate — FUARAN129 / FUARAN130, cross-container transfer (Phase 1123)"
        [ test "FUARAN129: a grid accepting on a key nothing releases to is a dead drop zone" {
              let tree =
                  board
                      [ transferGrid "todo" None None (Some "id")
                        transferGrid "done" None (Some "board") (Some "id") ]

              Expect.equal (transferCodes tree) [ "FUARAN129" ] "the accepting end has no source"

              let d = transferDefects tree |> List.head
              let _, severity, message = PreEmitValidate.describe d

              Expect.equal
                  severity
                  Fuaran.Core.Severity.Warning
                  "Warning — a tree mid-authoring holds one end before the other arrives"

              Expect.stringContains message "board" "the key is named, so the missing declaration is findable"
              Expect.stringContains message "transferOutKey" "the message names the remedy, not only the defect"
          }

          test "FUARAN129: a grid releasing to a key nothing accepts is the SAME code" {
              let tree =
                  board
                      [ transferGrid "todo" (Some "board") None (Some "id")
                        transferGrid "done" None None (Some "id") ]

              Expect.equal (transferCodes tree) [ "FUARAN129" ] "one consequence, one remedy, one code"

              let _, _, message = PreEmitValidate.describe (transferDefects tree |> List.head)

              Expect.stringContains message "nowhere to go" "the message discriminates which end was declared"
          }

          test "FUARAN129: a two-way grid alone in the tree reports ONCE, not twice" {
              // Both conditions hold — nothing else names the key from either
              // side — and the fix is one edit, so two findings on one grid
              // would bury it.
              let tree = board [ transferGrid "todo" (Some "board") (Some "board") (Some "id") ]

              Expect.equal (transferCodes tree) [ "FUARAN129" ] "one grid, one finding"
          }

          test "FUARAN129: the two ends need not be on the same grid to pair" {
              // The one-way board: an archive column that accepts and never
              // releases, which is exactly why the pair is two fields and not
              // one symmetric key. Neither end is dead here.
              let tree =
                  board
                      [ transferGrid "inbox" (Some "board") None (Some "id")
                        transferGrid "archive" None (Some "board") (Some "id") ]

              Expect.isEmpty (transferDefects tree) "in on one grid, out on the other — the pairing is complete"
          }

          test "FUARAN129 go-red check: two two-way grids on one key are silent" {
              // The canonical board, and the shape the phase exists to enable. A
              // rule firing here would be one authors switch off, which costs the
              // estate the rule on the real defects above.
              let tree =
                  board
                      [ transferGrid "todo" (Some "board") (Some "board") (Some "id")
                        transferGrid "done" (Some "board") (Some "board") (Some "id") ]

              Expect.isEmpty (transferDefects tree) "both ends of one key are declared, twice over"
          }

          test "FUARAN129 go-red check: two DIFFERENT keys are two independent pairings" {
              // The rule must key off the KEY and not merely off "some grid
              // somewhere declares the other end", or two unrelated boards in one
              // document would silence each other's defects.
              let tree =
                  board
                      [ transferGrid "a-todo" (Some "alpha") (Some "alpha") (Some "id")
                        transferGrid "a-done" (Some "alpha") (Some "alpha") (Some "id")
                        transferGrid "b-todo" (Some "beta") (Some "beta") (Some "id")
                        transferGrid "b-done" (Some "beta") (Some "beta") (Some "id") ]

              Expect.isEmpty (transferDefects tree) "each key pairs within its own board"
          }

          test "FUARAN129 go-red check: a grid declaring NEITHER end is silent" {
              // Every grid authored before this release. If this fired, the rule
              // would report the entire existing corpus.
              Expect.isEmpty
                  (transferDefects (board [ transferGrid "plain" None None (Some "id") ]))
                  "no declaration, nothing to pair, nothing to say"
          }

          test "FUARAN130: a transfer end with no rowKeyField cannot name what moved" {
              let tree =
                  board
                      [ transferGrid "todo" (Some "board") (Some "board") None
                        transferGrid "done" (Some "board") (Some "board") (Some "id") ]

              Expect.equal (transferCodes tree) [ "FUARAN130" ] "only the identity-less end is reported"

              let _, severity, message =
                  PreEmitValidate.describe (transferDefects tree |> List.head)

              Expect.equal
                  severity
                  Fuaran.Core.Severity.Warning
                  "Warning — the transfer happens; it cannot be described"

              Expect.stringContains message "rowKeyField" "the message names the slot to fill"
          }

          test "FUARAN130 go-red check: rowKeyField on every transfer end is silent" {
              let tree =
                  board
                      [ transferGrid "todo" (Some "board") (Some "board") (Some "id")
                        transferGrid "done" (Some "board") (Some "board") (Some "id") ]

              Expect.isEmpty (transferDefects tree) "both ends can say what moved"
          } ]

[<Tests>]
let ratingAndColourValueRuleTests =
    testList
        "PreEmitValidate — FUARAN132 / FUARAN133, the two value rules (Phase 1130)"
        [ test "FUARAN132: a static rating above the scale is reported" {
              let tree = ratingForm "score" (Binding.Static(Some 7.0))

              Expect.equal
                  (ratingColourDefects tree
                   |> List.map (fun d -> let c, _, _ = PreEmitValidate.describe d in c))
                  [ "FUARAN132" ]
                  "the overshoot is the defect"

              Expect.equal
                  (severityOf (ratingColourDefects tree |> List.head))
                  Fuaran.Core.Severity.Warning
                  "Warning, not Error — the renderer clamps, so the document still decodes and renders"
          }

          test "FUARAN132: a NEGATIVE static rating is the same defect" {
              // `aria-valuemin` is 0 and the keyboard cannot go below it, so a
              // negative literal was not produced by the control either.
              Expect.isNonEmpty (ratingColourDefects (ratingForm "score" (Binding.Static(Some -1.0)))) "below the floor"
          }

          test "FUARAN132 go-red check: a value INSIDE the scale is silent" {
              // Including both ends and a fraction: zero is "no rating", the
              // ceiling is a full row, and 4.3 is the bound-average shape the
              // float slot exists for. A rule that fired on any of these would
              // be one authors switch off.
              Expect.isEmpty (ratingColourDefects (ratingForm "s" (Binding.Static(Some 0.0)))) "zero is no rating"

              Expect.isEmpty
                  (ratingColourDefects (ratingForm "s" (Binding.Static(Some 5.0))))
                  "the ceiling is a full row"

              Expect.isEmpty
                  (ratingColourDefects (ratingForm "s" (Binding.Static(Some 4.3))))
                  "a fraction is an average"
          }

          test "FUARAN132 go-red check: a NON-static value is silent" {
              // The standing restraint. A Query average is resolved at render
              // time and is exactly what this control's float slot is for;
              // judging it would report a defect nobody could see or fix.
              let queryBound =
                  ratingForm "s" (Binding.Query("reviews", (fun (raw: obj) -> unbox raw), None))

              Expect.isEmpty (ratingColourDefects queryBound) "a Query value is not judged"
              Expect.isEmpty (ratingColourDefects (ratingForm "s" (Binding.State("score", None)))) "nor a State value"
          }

          test "FUARAN133: a static non-hex colour is reported, as an ERROR" {
              let tree = colourForm "brand" (Binding.Static(Some "rebeccapurple"))

              Expect.equal
                  (ratingColourDefects tree
                   |> List.map (fun d -> let c, _, _ = PreEmitValidate.describe d in c))
                  [ "FUARAN133" ]
                  "the named colour is the defect"

              // Error and not Warning, and the reason is specific: the decoder
              // REFUSES this literal, so the tree encodes to a document no
              // conformant host will read back. Every other code in this family
              // describes a tree that decodes perfectly and reads badly.
              Expect.equal
                  (severityOf (ratingColourDefects tree |> List.head))
                  Fuaran.Core.Severity.Error
                  "Error — this tree cannot survive its own wire format"
          }

          test "FUARAN133: the three-digit shorthand is refused too" {
              // A native colour input cannot hold `#fff`, and nothing here
              // normalises it: widening is additive and reversible, a lenient
              // guess is not.
              Expect.isNonEmpty (ratingColourDefects (colourForm "b" (Binding.Static(Some "#fff")))) "shorthand"
              Expect.isNonEmpty (ratingColourDefects (colourForm "b" (Binding.Static(Some "ff8800")))) "no hash"
              Expect.isNonEmpty (ratingColourDefects (colourForm "b" (Binding.Static(Some "#ff88zz")))) "not hex"
          }

          test "FUARAN133 go-red check: a canonical hex colour is silent, in either case" {
              // `#FFFFFF` IS a hex colour. Refusing upper case would be
              // pedantry, and the codec preserves the author's bytes.
              Expect.isEmpty (ratingColourDefects (colourForm "b" (Binding.Static(Some "#ff8800")))) "lower case"
              Expect.isEmpty (ratingColourDefects (colourForm "b" (Binding.Static(Some "#FFFFFF")))) "upper case"
          }

          test "FUARAN133 go-red check: a NON-static value is silent" {
              Expect.isEmpty (ratingColourDefects (colourForm "b" (Binding.State("brand", None)))) "a State value"
          }

          test "FUARAN132 reaches a FILTER chip, not only a form field" {
              // A chip carries an ordinary FormFieldKind since the 0.2.0
              // unification, so an identically-broken chip must report the same
              // rule; one walk that saw only forms would be residue.
              Expect.isNonEmpty
                  (ratingColourDefects (ratingFilters "stars" (Binding.Static(Some 9.0))))
                  "the chip's rating is judged by the same rule"
          }

          test "a form with neither control raises the rules nowhere" {
              let tree =
                  Fuaran.form
                      "f"
                      { Defaults.form with
                          Fields =
                              [ { Defaults.formField with
                                    Id = "name"
                                    Label = TextSource.Literal "Name"
                                    Kind = FormFieldKind.Text(Some(FieldValue.ofText (Binding.Static(Some "x"))), None) } ]
                          SubmitLabel = TextSource.Literal "Save" }

              Expect.isEmpty (ratingColourDefects tree) "neither rule quantifies over fields in general"
          } ]

// ─── Phase 1116 fixtures ─ FUARAN134, the capture device the filter misses ──

/// A file upload with the capture declaration and the accept list under the
/// test's control. Everything else is `Defaults.fileUpload` plus a handler, so
/// FUARAN121 never fires and each assertion below is about one rule.
let private captureWith (capture: CaptureSource option) (accept: string list) : Node<Msg> =
    Fuaran.fileUpload
        "up"
        { Defaults.fileUpload with
            Label = TextSource.Literal "Upload"
            Accept = accept
            OnSelect = Some(fun _ -> Action.Chain [])
            Capture = capture }

/// Only the Phase 1116 defect, for the reason `embedDefects` states.
let private captureDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.CaptureAcceptMismatch _ -> true
            | _ -> false)

[<Tests>]
let captureAcceptRuleTests =
    testList
        "PreEmitValidate — FUARAN134, the capture device the accept list misses (Phase 1116)"
        [ test "FUARAN134: a camera capture filtered to a document type is reported" {
              let tree = captureWith (Some CaptureSource.Camera) [ ".csv"; "text/csv" ]

              Expect.equal
                  (captureDefects tree
                   |> List.map (fun d -> let c, _, _ = PreEmitValidate.describe d in c))
                  [ "FUARAN134" ]
                  "the pair names a device the filter cannot select"

              Expect.equal
                  (severityOf (captureDefects tree |> List.head))
                  Fuaran.Core.Severity.Warning
                  "Warning, not Error — the document decodes, renders, and on a desktop behaves as intended"
          }

          test "FUARAN134: an EMPTY accept list is reported, which is the case the rule exists for" {
              // An empty list does not EXCLUDE the device — it simply does not
              // choose it, and choosing is the whole of what the declaration is
              // for. It is also the shape an author reaches for first, because
              // `capture` reads as though it were self-sufficient.
              Expect.isNonEmpty
                  (captureDefects (captureWith (Some CaptureSource.Microphone) []))
                  "no filter at all leaves the device to the user agent's guess"
          }

          test "FUARAN134: a microphone under an image filter is reported" {
              // The crossed pair, and the one that misfires most visibly: the
              // document asks to record and the reader is handed a camera.
              let _, _, message =
                  PreEmitValidate.describe (
                      captureDefects (captureWith (Some CaptureSource.Microphone) [ "image/*" ])
                      |> List.head
                  )

              Expect.stringContains message "microphone" "the message names the device that was asked for"
              Expect.stringContains message "image/*" "and the filter that cannot select it"
          }

          test "FUARAN134 go-red check: the matching pairs are silent" {
              // The four shapes the phase exists to enable. A rule that fired on
              // any of them is one authors switch off.
              Expect.isEmpty
                  (captureDefects (captureWith (Some CaptureSource.Camera) [ "image/*" ]))
                  "a camera under image/*"

              Expect.isEmpty
                  (captureDefects (captureWith (Some CaptureSource.Camera) [ "video/*" ]))
                  "a camera under video/* — the platform camera records clips from the same surface"

              Expect.isEmpty
                  (captureDefects (captureWith (Some CaptureSource.Camera) [ "image/png"; "image/jpeg" ]))
                  "a concrete MIME type selects the device exactly as a wildcard does"

              Expect.isEmpty
                  (captureDefects (captureWith (Some CaptureSource.Microphone) [ "audio/*" ]))
                  "a microphone under audio/*"
          }

          test "FUARAN134 go-red check: an upload declaring NO capture is silent" {
              // The rule is about the pairing. An ordinary picker with a narrow
              // filter — the commonest upload there is — names no device, so
              // there is no device for the filter to miss.
              Expect.isEmpty (captureDefects (captureWith None [ ".csv" ])) "no capture is declared"
              Expect.isEmpty (captureDefects (captureWith None [])) "and an unfiltered picker is not judged either"
          } ]

// ─── Phase 1121 fixtures ─ FUARAN135 / FUARAN136, the two token rules ──────

/// A one-field form whose field is a token control.
let private tokensForm
    (fieldId: string)
    (allowFreeText: bool)
    (suggestions: Binding<SelectOption list> option)
    (value: Binding<string list> option)
    : Node<Msg> =
    Fuaran.form
        "f"
        { Defaults.form with
            Fields =
                [ { Defaults.formField with
                      Id = fieldId
                      Label = TextSource.Literal "Labels"
                      Kind =
                          FormFieldKind.Tokens(
                              allowFreeText,
                              None,
                              suggestions,
                              (value |> Option.map FieldValue.ofTokens)
                          ) } ]
            SubmitLabel = TextSource.Literal "Save" }

/// The same control as a FILTER chip. The 0.2.0 unification means these are the
/// SAME rules reached by a second route, and the pair of fixtures is what keeps
/// it that way (the `ratingFilters` posture).
let private tokensFilters
    (name: string)
    (allowFreeText: bool)
    (suggestions: Binding<SelectOption list> option)
    (value: Binding<string list> option)
    : Node<Msg> =
    Fuaran.filters
        "fs"
        [ { Defaults.filter with
              Name = name
              Label = TextSource.Literal "Chip"
              Kind = FormFieldKind.Tokens(allowFreeText, None, suggestions, (value |> Option.map FieldValue.ofTokens)) } ]

/// Only the two Phase 1121 defects, for the reason `embedDefects` states: the
/// fixtures carry other shapes, so asserting `Ok()` would couple these tests to
/// rules they are not about.
let private tokensDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.TokensAdmitsNothing _
            | PreEmitDefect.TokensStaticDuplicate _ -> true
            | _ -> false)

let private someOption (value: string) : SelectOption =
    { Label = TextSource.Literal value
      Value = value }

[<Tests>]
let tokensValueRuleTests =
    testList
        "PreEmitValidate — FUARAN135 / FUARAN136, the two token rules (Phase 1121)"
        [ test "FUARAN135: a closed field over a static and EMPTY suggestion list is reported" {
              // The half the decoder structurally cannot hold. It refuses a
              // closed field with NO suggestion slot at all; it cannot refuse
              // this one, because a source IS present and whether it yields
              // anything is a question about a `Binding`.
              let tree = tokensForm "labels" false (Some(Binding.Static(Some []))) None

              Expect.equal
                  (tokensDefects tree
                   |> List.map (fun d -> let c, _, _ = PreEmitValidate.describe d in c))
                  [ "FUARAN135" ]
                  "a token field into which no token can ever be put"

              Expect.equal
                  (severityOf (tokensDefects tree |> List.head))
                  Fuaran.Core.Severity.Warning
                  "Warning — the document decodes and renders; what is wrong is that no reader can use it"
          }

          test "FUARAN135 go-red check: every neighbouring shape is silent" {
              // An OPEN field with an empty static list is the ordinary plain
              // token box — the commonest shape there is — and firing on it
              // would make this a rule authors switch off.
              Expect.isEmpty
                  (tokensDefects (tokensForm "labels" true (Some(Binding.Static(Some []))) None))
                  "an open field needs no suggestions at all"

              // A closed field over a NON-EMPTY static list is exactly the
              // shape the flag exists for.
              Expect.isEmpty
                  (tokensDefects (tokensForm "labels" false (Some(Binding.Static(Some [ someOption "a" ]))) None))
                  "a closed field with something to offer"

              // A closed field over a BOUND source is the asynchronous
              // suggestion feed. Judging it would fire on the shape the slot
              // exists for; the server-driven floor re-states membership.
              Expect.isEmpty
                  (tokensDefects (
                      tokensForm
                          "labels"
                          false
                          (Some(Binding.Query("labels", (fun (raw: obj) -> unbox raw), None)))
                          None
                  ))
                  "a bound source is not judged statically"
          }

          test "FUARAN136: a repeated static token is reported, naming it" {
              let tree =
                  tokensForm "labels" true None (Some(Binding.Static(Some [ "a"; "b"; "a" ])))

              Expect.equal
                  (tokensDefects tree
                   |> List.map (fun d -> let c, _, _ = PreEmitValidate.describe d in c))
                  [ "FUARAN136" ]
                  "one fact drawn twice"

              match tokensDefects tree with
              | [ PreEmitDefect.TokensStaticDuplicate(_, _, token) ] ->
                  Expect.equal token "a" "the message names the repeat, not merely its existence"
              | other -> failtestf "Expected exactly one duplicate defect, got %A" other
          }

          test "FUARAN136 reports each repeat after the first" {
              // WIRE_FORMAT §27.8.2: a finding whose subject is a repetition is one
              // at each occurrence after the first, so a, a, b, b is two findings.
              let tree =
                  tokensForm "labels" true None (Some(Binding.Static(Some [ "a"; "a"; "b"; "b" ])))

              Expect.equal (List.length (tokensDefects tree)) 2 "one finding per repeated token"
          }

          test "FUARAN136 go-red check: a list with no repeat, and a bound one, are silent" {
              Expect.isEmpty
                  (tokensDefects (tokensForm "labels" true None (Some(Binding.Static(Some [ "a"; "b"; "c" ])))))
                  "three distinct tokens"

              Expect.isEmpty
                  (tokensDefects (tokensForm "labels" true None (Some(Binding.Static(Some [])))))
                  "an empty list has no repeat"

              // The auto-bind — no value slot at all — is the commonest shape
              // and carries no literal to judge.
              Expect.isEmpty (tokensDefects (tokensForm "labels" true None None)) "the auto-bind"

              Expect.isEmpty
                  (tokensDefects (tokensForm "labels" true None (Some(Binding.State("labels", None)))))
                  "a bound value is invisible from here"
          }

          test "both rules are reached by the FILTER-CHIP route as well" {
              // The 0.2.0 unification: a chip carries the same control as a
              // field, so a walk that saw only forms would leave half the
              // vocabulary unjudged.
              Expect.equal
                  (tokensFilters "chip" false (Some(Binding.Static(Some []))) None
                   |> tokensDefects
                   |> List.map (fun d -> let c, _, _ = PreEmitValidate.describe d in c))
                  [ "FUARAN135" ]
                  "the admits-nothing rule, on a chip"

              Expect.equal
                  (tokensFilters "chip" true None (Some(Binding.Static(Some [ "x"; "x" ])))
                   |> tokensDefects
                   |> List.map (fun d -> let c, _, _ = PreEmitValidate.describe d in c))
                  [ "FUARAN136" ]
                  "the duplicate rule, on a chip"
          } ]

// ─── Phase 1523 — FUARAN142-146, the emission grammar at pre-emit ──────────
//
//  Why these codes exist at all, since every renderer now enforces the same
//  rules in emitted bytes: a rule applied at RENDER time runs after decode,
//  after `validate`, after the op-stream persisted the tree and after the
//  AI-tools surface introspected it. So a `javascript:` href decoded clean,
//  validated clean, persisted and introspected exactly as written, and was
//  refused SILENTLY at render — the model that emitted it was never told, the
//  demand loop counted nothing, and a HEADLESS consumer that decodes and
//  persists without ever constructing a renderer met no floor whatsoever.
//
//  These tests therefore assert the CODE, not the behaviour: the behaviour is
//  the renderers' and is pinned in their own corpora. What is pinned here is
//  that the refusal is SAYABLE before anything renders.

/// Only the emission-grammar defects. The fixtures below carry unrelated
/// shapes (a bare link outside a dashboard, a one-shape drawing), so asserting
/// `Ok()` would couple these tests to rules they are not about.
let private grammarDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.UnsafeUrlScheme _
            | PreEmitDefect.UnsafeCssValue _
            | PreEmitDefect.MalformedTrackList _
            | PreEmitDefect.UnsafePaintValue _
            | PreEmitDefect.UnsupportedLinkAnchor _ -> true
            | _ -> false)

let private grammarCodes (tree: Node<Msg>) =
    grammarDefects tree
    |> List.map (fun d ->
        let c, _, _ = PreEmitValidate.describe d
        c)

let private linkNode (href: string) (target: string option) (rel: string option) : Node<Msg> =
    let n = Fuaran.link "lk" href "About"

    match n.Kind with
    | NodeKind.Link spec ->
        { n with
            Kind = NodeKind.Link { spec with Target = target; Rel = rel } }
    | _ -> n

let private gridNode (template: string) : Node<Msg> =
    Fuaran.gridLayoutTemplated
        "g"
        template
        { Cols = 2
          TemplateColumns = Option.None
          Children = [ markdown "t" "cell" ] }

let private paintNode (fill: string) : Node<Msg> =
    Fuaran.drawingSpec
        "d"
        { Defaults.drawing with
            Shapes =
                [ Shape.Circle(
                      5.0,
                      5.0,
                      2.0,
                      { Defaults.drawStyle with
                          Fill = Some(Binding.Static(Some fill)) }
                  ) ] }

[<Tests>]
let emissionGrammarPreEmitTests =
    testList
        "PreEmitValidate — FUARAN142-146, the emission grammar (Phase 1523)"
        [ test "FUARAN142: a javascript: href is named BEFORE any renderer runs" {
              Expect.equal (grammarCodes (linkNode "javascript:alert(1)" None None)) [ "FUARAN142" ] "the scheme floor"

              // The message has to name the SCHEME, because that is what a
              // repair acts on: `javascript:` names an intent the wire has
              // typed actions for, where "unsafe URL" names nothing.
              let _, _, msg =
                  PreEmitValidate.describe (grammarDefects (linkNode "javascript:alert(1)" None None)).Head

              Expect.stringContains msg "javascript" "the advisory names the scheme it refused"
          }

          test "FUARAN142: a protocol-relative href is caught in all four slash spellings" {
              for spelling in
                  [ "//evil.example/x"
                    "/\\evil.example/x"
                    "\\\\evil.example/x"
                    "\\/evil.example/x" ] do
                  Expect.equal
                      (grammarCodes (linkNode spelling None None))
                      [ "FUARAN142" ]
                      (sprintf "'%s' leaves the origin with no scheme named" spelling)
          }

          test "ALLOW twin — an ordinary relative path and an https URL raise nothing" {
              Expect.isEmpty (grammarCodes (linkNode "/reports/42" None None)) "a same-origin path"
              Expect.isEmpty (grammarCodes (linkNode "https://example.com/x" None None)) "an allowlisted scheme"
              Expect.isEmpty (grammarCodes (linkNode "mailto:a@b.c" None None)) "and mailto"
          }

          test "FUARAN143: a templateColumns that leaves its declaration is reported" {
              Expect.equal
                  (grammarCodes (gridNode "1fr;background:url(https://collector.example/)"))
                  [ "FUARAN143" ]
                  "the CSS escape, not the shape rule — a value that can REACH is the more serious of the two"
          }

          test "FUARAN144: a SAFE but meaningless templateColumns is reported separately" {
              // Distinct from FUARAN143 because the remedies differ: 143 is a
              // refusal the renderer enforces, 144 is a value the renderer
              // emits faithfully and the BROWSER discards, so the only evidence
              // at render time is a grid that silently has one column.
              Expect.equal (grammarCodes (gridNode "not a track list!")) [ "FUARAN144" ] "the shape rule"
          }

          test "ALLOW twin — real track lists raise neither code" {
              for t in
                  [ "1fr 2fr auto"
                    "repeat(auto-fit, minmax(150px, 1fr))"
                    "min-content max-content" ] do
                  Expect.isEmpty (grammarCodes (gridNode t)) (sprintf "'%s' is a track list" t)
          }

          test "FUARAN145: a url() paint is reported — the case a character denylist cannot see" {
              Expect.equal
                  (grammarCodes (paintNode "url(https://collector.example/x)"))
                  [ "FUARAN145" ]
                  "a paint server reference and a remote fetch are one syntax"
          }

          test "ALLOW twin — hex, a NAMED colour and a colour function raise nothing" {
              // `steelblue` is the load-bearing one. An enumerated keyword list
              // refuses it, and its failure mode is silent: the shape is
              // repainted rather than reported.
              for paint in [ "#39c"; "#336699"; "steelblue"; "currentColor"; "rgb(1 2 3)"; "none" ] do
                  Expect.isEmpty (grammarCodes (paintNode paint)) (sprintf "'%s' is a colour" paint)
          }

          test "FUARAN146: rel=opener is reported per TOKEN, and a named frame target with it" {
              Expect.equal
                  (grammarCodes (linkNode "/x" None (Some "noopener opener")))
                  [ "FUARAN146" ]
                  "only the dropped token is reported — one finding per token, since each has its own remedy"

              Expect.equal
                  (grammarCodes (linkNode "/x" (Some "victim") None))
                  [ "FUARAN146" ]
                  "a named browsing context"

              Expect.equal
                  (grammarCodes (linkNode "/x" (Some "_top") None))
                  [ "FUARAN146" ]
                  "and framing keywords, which navigate a document that framed this one"
          }

          test "ALLOW twin — the closed sets raise nothing, and the FORCED pair is never a finding" {
              // The forced `noopener noreferrer` is an ADDITION the renderer
              // makes, not a refusal of anything the document wrote, so a
              // `_blank` link declaring no rel at all must be silent here.
              Expect.isEmpty (grammarCodes (linkNode "/x" (Some "_blank") None)) "a bare _blank"
              Expect.isEmpty (grammarCodes (linkNode "/x" (Some "_self") (Some "nofollow"))) "_self with a real token"

              Expect.isEmpty
                  (grammarCodes (linkNode "/x" (Some "_blank") (Some "noopener noreferrer")))
                  "and the pair written out by hand"
          }

          test "every rule stands down outside a Binding.Static — a bound URL is not judged here" {
              // Deliberate, not a gap. A bound URL resolves at runtime against
              // data this pass cannot see, so reporting it would report the
              // BINDING rather than the value, and would fire on every
              // correctly-authored dynamic href in the estate. The renderer
              // floor covers the runtime case on every host — that is what
              // makes the two layers a pair rather than a duplicate.
              let bound =
                  let n = Fuaran.link "lk" "/x" "About"

                  match n.Kind with
                  | NodeKind.Link spec ->
                      { n with
                          Kind =
                              NodeKind.Link
                                  { spec with
                                      Href = Binding.State("href", None) } }
                  | _ -> n

              Expect.isEmpty (grammarCodes bound) "nothing to read, so nothing said"
          }

          test "GO-RED — every code above is reachable, and describe() is total over them" {
              // Without this, a filter that matched nothing would read as five
              // clean rules. Each code must have been produced by at least one
              // fixture in this list.
              let produced =
                  [ linkNode "javascript:x" None None
                    gridNode "1fr;x{}"
                    gridNode "not a track list!"
                    paintNode "url(#g)"
                    linkNode "/x" (Some "victim") None ]
                  |> List.collect grammarCodes
                  |> List.distinct
                  |> List.sort

              Expect.equal
                  produced
                  [ "FUARAN142"; "FUARAN143"; "FUARAN144"; "FUARAN145"; "FUARAN146" ]
                  "all five codes are reachable from a tree"
          } ]

// ─── Phase 1550 — FUARAN149, the host-reserved namespace from the authoring side ───
//
//  SEQUENCED, and this is not incidental: the reserved declaration is
//  process-global (its enforcement point is a tree-originated write, which holds
//  no store handle), so a case that declares changes what every other case in
//  this process sees. Shape 2 in particular turns on whether ANY pre-convention
//  key is declared, so a declaration leaking out of these cases would add a
//  finding to unrelated fixtures in a runner-order-dependent way. Each case
//  restores through the test-fenced reset in a `finally`.

let private reservedDefects (tree: Node<Msg>) : (string * bool) list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.choose (function
            | PreEmitDefect.ReservedStateKeyWrite(_, key, declared) -> Some(key, declared)
            | _ -> None)

[<Tests>]
let reservedStateKeyRuleTests =
    testSequenced
    <| testList
        "PreEmitValidate — FUARAN149, the host-reserved namespace (Phase 1550)"
        [ test "shape 1: a write to a DECLARED reserved key is reported" {
              StateKeyPolicy.clearReservedForTests ()

              try
                  let tree = setStateTree "sessionToken" [ markdown "copy" "x" ]

                  Expect.isEmpty (reservedDefects tree) "undeclared, the rule has nothing to say"

                  StateKeyPolicy.declareReserved [ "sessionToken" ]

                  Expect.equal
                      (reservedDefects tree)
                      [ "sessionToken", true ]
                      "declared, the write is reported at BUILD time rather than refused at render time"

                  let code, severity, _ =
                      match PreEmitValidate.validate tree with
                      | Ok() -> failtest "expected a finding"
                      | Error ds ->
                          ds
                          |> List.pick (function
                              | PreEmitDefect.ReservedStateKeyWrite _ as d -> Some(PreEmitValidate.describe d)
                              | _ -> None)

                  Expect.equal code "FUARAN149" "the next free spec-band code"

                  Expect.equal
                      severity
                      Fuaran.Core.Severity.Warning
                      "a Warning — the tree is legal, the write is futile"
              finally
                  StateKeyPolicy.clearReservedForTests ()
          }

          test "shape 1 covers the PREFIX too — silent at authoring time since Phase 782" {
              StateKeyPolicy.clearReservedForTests ()

              try
                  let key = StateKeyPolicy.HostReservedPrefix + "secret"
                  let tree = setStateTree key [ markdown "copy" "x" ]

                  Expect.equal
                      (reservedDefects tree)
                      [ key, true ]
                      "a prefixed write has been refused for phases and reported by nothing"

                  Expect.isEmpty (noReaderDefects tree) "and FUARAN098 still stands aside — one finding, not two"
              finally
                  StateKeyPolicy.clearReservedForTests ()
          }

          test "shape 2: an undeclared PRE-CONVENTION key is reported once the host has adopted the list" {
              StateKeyPolicy.clearReservedForTests ()

              try
                  // `tenantId` is unread by the tree and unreserved — the shape a
                  // host-owned legacy slot has when a rendered tree can reach it.
                  let tree = setStateTree "tenantId" [ markdown "copy" "x" ]

                  Expect.isEmpty
                      (reservedDefects tree)
                      "with no declaration anywhere, the rule is silent — it cannot see the host and does not guess"

                  // The host closes ONE such slot. That is the evidence it has
                  // pre-convention slots and is closing them, so a warning about
                  // the next one is actionable rather than speculative.
                  StateKeyPolicy.declareReserved [ "sessionToken" ]

                  Expect.equal
                      (reservedDefects tree)
                      [ "tenantId", false ]
                      "…and now the undeclared sibling is at least visible"
              finally
                  StateKeyPolicy.clearReservedForTests ()
          }

          test "shape 2 is not armed by a PREFIXED declaration alone" {
              // The gate is `preConventionReservedKeys`, not `reservedKeys`: a
              // host that declares only `host.*` keys has told us nothing about
              // legacy-named slots, and the prefix already covered those keys
              // with no declaration at all.
              StateKeyPolicy.clearReservedForTests ()

              try
                  StateKeyPolicy.declareReserved [ StateKeyPolicy.HostReservedPrefix + "x" ]

                  let tree = setStateTree "tenantId" [ markdown "copy" "x" ]

                  Expect.isEmpty (reservedDefects tree) "no pre-convention declaration, no pre-convention warning"
              finally
                  StateKeyPolicy.clearReservedForTests ()
          }

          test "shape 2 stands down under an OPAQUE reader, as FUARAN098 does" {
              StateKeyPolicy.clearReservedForTests ()

              try
                  StateKeyPolicy.declareReserved [ "sessionToken" ]

                  let opaque =
                      Fuaran.metric
                          "computed"
                          { Defaults.metric with
                              Label = TextSource.Literal "M"
                              Value = Binding.Computed(fun _ -> 0.0) }

                  let tree = setStateTree "tenantId" [ opaque ]

                  Expect.isEmpty
                      (reservedDefects tree)
                      "a Computed closure is handed the whole state bag, so the absence of a read proves nothing"
              finally
                  StateKeyPolicy.clearReservedForTests ()
          }

          test "a key the tree READS is not reported, declared list or no" {
              StateKeyPolicy.clearReservedForTests ()

              try
                  StateKeyPolicy.declareReserved [ "sessionToken" ]

                  let tree =
                      setStateTree
                          "theme"
                          [ Fuaran.metric
                                "m"
                                { Defaults.metric with
                                    Label = TextSource.Literal "M"
                                    Value = Binding.State("theme", None) } ]

                  Expect.isEmpty (reservedDefects tree) "the tree reads what it writes — an ordinary slot of its own"
              finally
                  StateKeyPolicy.clearReservedForTests ()
          }

          test "FUARAN098 exempts a key reserved BY NAME, exactly as it exempts a prefixed one" {
              // The write is refused at dispatch either way, so its defect is
              // that it is unaddressable rather than that it is unread — and
              // FUARAN149 is where that is said.
              StateKeyPolicy.clearReservedForTests ()

              try
                  let tree = setStateTree "sessionToken" [ markdown "copy" "x" ]

                  Expect.equal
                      (List.length (noReaderDefects tree))
                      1
                      "undeclared, the unread write is FUARAN098's business"

                  StateKeyPolicy.declareReserved [ "sessionToken" ]

                  Expect.isEmpty (noReaderDefects tree) "declared, it moves to FUARAN149 and is not reported twice"
              finally
                  StateKeyPolicy.clearReservedForTests ()
          }

          test "Phase 2702 go-red 2: BindingWalk.collect returns (switchId, key) pair for live autoAdvanceMs Switch" {
              let key = StateKeyPolicy.HostReservedPrefix + "role"

              let tree =
                  Fuaran.switch
                      "sw"
                      { Defaults.switch<Msg> with
                          On = Binding.State(key, None)
                          Cases =
                              [ { Match = Some "admin"
                                  When = None
                                  Child = markdown "a" "A" }
                                { Match = Some "viewer"
                                  When = None
                                  Child = markdown "b" "B" } ]
                          Default = markdown "d" "default"
                          AutoAdvanceMs = Some 1000 }

              let facts = BindingWalk.collect tree

              Expect.contains
                  facts.StateKeys.Writes
                  ("sw", key)
                  "live autoAdvanceMs Switch records its (writer, key) pair in StateKeys.Writes"
          }

          test "Phase 2702 go-red 3: PreEmitValidate reports FUARAN149 for live autoAdvanceMs Switch on reserved key" {
              StateKeyPolicy.clearReservedForTests ()

              try
                  let mkCarousel (key: string) =
                      Fuaran.switch
                          "sw"
                          { Defaults.switch<Msg> with
                              On = Binding.State(key, None)
                              Cases =
                                  [ { Match = Some "admin"
                                      When = None
                                      Child = markdown "a" "A" }
                                    { Match = Some "viewer"
                                      When = None
                                      Child = markdown "b" "B" } ]
                              Default = markdown "d" "default"
                              AutoAdvanceMs = Some 1000 }

                  let hostKey = StateKeyPolicy.HostReservedPrefix + "role"
                  let hostTree = mkCarousel hostKey

                  Expect.equal
                      (reservedDefects hostTree)
                      [ hostKey, true ]
                      "FUARAN149 reports live autoAdvanceMs Switch on host.* key"

                  let declaredKey = "sessionToken"
                  StateKeyPolicy.declareReserved [ declaredKey ]
                  let declaredTree = mkCarousel declaredKey

                  Expect.equal
                      (reservedDefects declaredTree)
                      [ declaredKey, true ]
                      "FUARAN149 reports live autoAdvanceMs Switch on host-declared reserved key"
              finally
                  StateKeyPolicy.clearReservedForTests ()
          }

          test "Phase 2702: FUARAN149 also reports reserved keys on grid sort/page/window and control write-back slots" {
              StateKeyPolicy.clearReservedForTests ()

              try
                  let gridTree: Node<Msg> =
                      { Id = "g"
                        Kind =
                          NodeKind.DataGrid
                              { Defaults.dataGrid with
                                  SortStateKey = Some(StateKeyPolicy.HostReservedPrefix + "sort")
                                  PageStateKey = Some(StateKeyPolicy.HostReservedPrefix + "page")
                                  WindowStateKey = Some(StateKeyPolicy.HostReservedPrefix + "window") }
                        Accessibility = None
                        ExtraAttributes = None
                        Fallback = None
                        KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
                        Motion = None
                        State = None
                        Style = None
                        Tooltip = None
                        Visible = None }

                  Expect.equal
                      (reservedDefects gridTree |> List.sort)
                      [ StateKeyPolicy.HostReservedPrefix + "page", true
                        StateKeyPolicy.HostReservedPrefix + "sort", true
                        StateKeyPolicy.HostReservedPrefix + "window", true ]
                      "grid sort/page/window reserved keys are reported by FUARAN149"

                  let implicitFormTree =
                      Fuaran.form
                          "f"
                          { Defaults.form<Msg> with
                              Fields =
                                  [ { Defaults.formField with
                                        Id = StateKeyPolicy.HostReservedPrefix + "field"
                                        Label = TextSource.Literal "Name"
                                        Kind = FormFieldKind.Text(None, None) } ] }

                  Expect.equal
                      (reservedDefects implicitFormTree)
                      [ StateKeyPolicy.HostReservedPrefix + "field", true ]
                      "FormField implicit write-back key on host.* is reported by FUARAN149"
              finally
                  StateKeyPolicy.clearReservedForTests ()
          } ]

// ─── FUARAN153 / FUARAN154 — the severity/tone coherence family (Phase 1734) ──
//
//  The promoted form of the comparative harness's `ToneTracksSeverity`
//  criterion shape, read against the LANGUAGE's own closed variant vocabulary
//  rather than against a task's prompt. Both directions are asserted for each
//  code: the contradiction fires, and every near-miss the narrowings
//  deliberately admit stays silent — a rule that has not been shown to stay
//  quiet is a rule nobody can size the false-positive cost of.

let private toneDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.BadgeToneContradictsLabel _
            | PreEmitDefect.PillToneContradictsValue _ -> true
            | _ -> false)

let private badgeOf (id: string) (label: TextSource) (tone: ToneVariant) : Node<Msg> =
    Fuaran.badge id { Defaults.badge with Label = label } |> Node.withTone tone

/// A grid whose single column is a `TonedPill` over `map`, falling back to
/// `dflt`. Every other slot is filled so the fixture raises none of the grid's
/// OTHER codes — FUARAN077 and FUARAN078 would otherwise ride along and make
/// the assertions ambiguous.
let private pillGridWith (id: string) (map: Map<string, ToneVariant>) (dflt: ToneVariant) : Node<Msg> =
    { Id = id
      Kind =
        NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = Binding.Static(Some Seq.empty)
                RowKeyField = Some "id"
                Columns =
                    [ { Defaults.columnErased with
                          Label = "Status"
                          Field = Some "status"
                          Kind = CellKindErased.TonedPill("status", map, dflt) } ] }
        )
      State = None
      Style = None
      Accessibility = None
      Motion = Defaults.Motion.none
      Fallback = None
      ExtraAttributes = None
      KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
      Tooltip = None
      Visible = None }

let private pillGrid (id: string) (map: Map<string, ToneVariant>) : Node<Msg> = pillGridWith id map ToneVariant.Default

[<Tests>]
let severityToneCoherenceTests =
    testList
        "PreEmitValidate — FUARAN153/154, severity/tone coherence (Phase 1734)"
        [ test "FUARAN153: a badge reading Critical toned Success is reported" {
              let tree =
                  dashboard "root" [ badgeOf "b" (TextSource.Literal "Critical") ToneVariant.Success ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.BadgeToneContradictsLabel("b", "Critical", "Success"))
                      "the defect is raised, carrying the label and the severity the tone claims"

                  let code, severity, _ =
                      describe (PreEmitDefect.BadgeToneContradictsLabel("b", "Critical", "Success"))

                  Expect.equal code "FUARAN153" "stable code"

                  Expect.equal
                      severity
                      Fuaran.Core.Severity.Warning
                      "gate-strengthening: green on arrival, ratcheted later"
              | Ok() -> failtest "Expected FUARAN153, got Ok"
          }

          test "FUARAN153 reads the label trimmed and case-insensitively" {
              let tree =
                  dashboard "root" [ badgeOf "b" (TextSource.Literal "  critical  ") ToneVariant.Info ]

              Expect.contains
                  (toneDefects tree)
                  (PreEmitDefect.BadgeToneContradictsLabel("b", "  critical  ", "Info"))
                  "the comparison is trimmed and case-insensitive; the finding quotes the label VERBATIM"
          }

          test "FUARAN153 is silent when the label and the tone AGREE" {
              let tree =
                  dashboard "root" [ badgeOf "b" (TextSource.Literal "Critical") ToneVariant.Critical ]

              Expect.isEmpty (toneDefects tree) "no contradiction: the word and the tone name one severity"
          }

          test "FUARAN153 is silent on a tone that claims NO severity" {
              // Subdued and Brand are a design choice, not a severity claim —
              // the second of the three narrowings the defect case records.
              let tree =
                  dashboard
                      "root"
                      [ badgeOf "n" (TextSource.Literal "Critical") ToneVariant.Subdued
                        badgeOf "r" (TextSource.Literal "Critical") ToneVariant.Brand ]

              Expect.isEmpty (toneDefects tree) "a monochrome badge is left alone"
          }

          test "FUARAN153 is silent on a label that names no severity" {
              // The ordinary case, and the reason the rule is quiet on almost
              // every real tree: domain values are not severity words.
              let tree =
                  dashboard
                      "root"
                      [ badgeOf "a" (TextSource.Literal "Baking") ToneVariant.Success
                        badgeOf "b" (TextSource.Literal "Error") ToneVariant.Success
                        badgeOf "c" (TextSource.Literal "OK") ToneVariant.Critical ]

              Expect.isEmpty
                  (toneDefects tree)
                  "no synonym list: Error and OK are English, not the closed wire vocabulary"
          }

          test "FUARAN153 is silent on a label it cannot read" {
              // A bound label is not known until runtime; a query that cannot be
              // answered returns no match rather than a guess.
              let tree =
                  dashboard "root" [ badgeOf "b" (TextSource.Bound(Binding.State("s", None))) ToneVariant.Success ]

              Expect.isEmpty (toneDefects tree) "a Bound label is unreadable here, so nothing is claimed about it"
          }

          test "FUARAN154: a TonedPill painting Critical in the Success tone is reported" {
              let tree =
                  dashboard "root" [ pillGrid "g" (Map.ofList [ "Critical", ToneVariant.Success ]) ]

              match PreEmitValidate.validate tree with
              | Error defects ->
                  Expect.contains
                      defects
                      (PreEmitDefect.PillToneContradictsValue("g", "Critical", "Success"))
                      "the defect is raised, carrying the map key and the tone it maps to"

                  let code, severity, _ =
                      describe (PreEmitDefect.PillToneContradictsValue("g", "Critical", "Success"))

                  Expect.equal code "FUARAN154" "stable code"
                  Expect.equal severity Fuaran.Core.Severity.Warning "the family is warn-class throughout"
              | Ok() -> failtest "Expected FUARAN154, got Ok"
          }

          test "FUARAN154 reports EVERY contradicting entry, not the first" {
              let tree =
                  dashboard
                      "root"
                      [ pillGrid
                            "g"
                            (Map.ofList
                                [ "Critical", ToneVariant.Success
                                  "Success", ToneVariant.Critical
                                  "Warning", ToneVariant.Warning
                                  "Baking", ToneVariant.Success ]) ]

              let found = toneDefects tree

              Expect.contains found (PreEmitDefect.PillToneContradictsValue("g", "Critical", "Success")) "first entry"
              Expect.contains found (PreEmitDefect.PillToneContradictsValue("g", "Success", "Critical")) "second entry"

              Expect.equal
                  (List.length found)
                  2
                  "the agreeing entry and the domain value are silent; a map is not judged as a whole"
          }

          test "FUARAN154 does not judge the column's DEFAULT tone" {
              // The default is the fallback for values the map does not name, so
              // it makes no severity claim about any particular value — and a
              // rule that judged it would fire on every deliberately-toned
              // column whose fallback disagrees with one of its entries.
              let tree =
                  dashboard
                      "root"
                      [ pillGridWith "g" (Map.ofList [ "Baking", ToneVariant.Warning ]) ToneVariant.Critical ]

              Expect.isEmpty (toneDefects tree) "the default is out of scope by construction"
          } ]

// ─── FUARAN155 — a `Format.DateTime` with neither style (Phase 1810) ─────────────
//
//  Both halves of the style pair are optional on the wire so that `timeStyle`
//  alone can display a time of day; the shape with NEITHER is structurally
//  legal and semantically empty, and this is the rule that refuses it. Both
//  directions are asserted: the empty shape fires, and each of the three
//  admitted shapes stays silent.

let private formatted (id: string) (fmt: Format) : Node<Msg> =
    Fuaran.markdownSpec
        id
        { Citations = []
          Text = TextSource.Bound(Binding.Format(Binding.Static(Some 1700000000.0), fmt, LocaleSource.Ambient)) }

let private dateFormatDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.UnstyledDateFormat _ -> true
            | _ -> false)

// ─── Phase 2469 — FUARAN078 leaves a read-only static table alone ───

/// A plain `Fuaran.table`: rows are `StaticRows` literals, and the facade has
/// no slot for a row key.
let private staticTable (id: string) : Node<Msg> =
    Fuaran.table
        id
        { Defaults.table<Msg> with
            Headers = [ TextSource.Literal "Country"; TextSource.Literal "Revenue" ]
            Rows =
                [ [ TextSource.Literal "UK"; TextSource.Literal "£1.2m" ]
                  [ TextSource.Literal "FR"; TextSource.Literal "£0.8m" ] ] }

/// Rewrite the grid spec of a `DataGrid` node, to give a static table an
/// affordance `Fuaran.table` itself cannot declare.
let private withGrid (f: DataGridSpec<Msg> -> DataGridSpec<Msg>) (n: Node<Msg>) : Node<Msg> =
    match n.Kind with
    | NodeKind.DataGrid spec ->
        { n with
            Kind = NodeKind.DataGrid(f spec) }
    | other -> failwithf "expected a DataGrid, got %A" other

let private rowIdentityDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Error defects ->
        defects
        |> List.filter (function
            | PreEmitDefect.UnstableRowIdentity _ -> true
            | _ -> false)
    | Ok() -> []

[<Tests>]
let staticTableRowIdentityTests =
    testList
        "PreEmitValidate — FUARAN078 and the read-only static table (Phase 2469)"
        [ test "a plain Fuaran.table raises no FUARAN078" {
              Expect.isEmpty
                  (rowIdentityDefects (dashboard "root" [ staticTable "t" ]))
                  "static literal rows never move, are never selected, edited or transferred"
          }

          test "a static table with a row click still raises FUARAN078" {
              let clickable =
                  staticTable "t"
                  |> withGrid (fun s ->
                      { s with
                          OnRowClick = Some(fun _ -> Action.dispatch NoOp) })

              Expect.equal
                  (rowIdentityDefects (dashboard "root" [ clickable ]))
                  [ PreEmitDefect.UnstableRowIdentity "t" ]
                  "a row click needs to say which row was clicked"
          }

          test "a static table with an edit, reorder or transfer affordance still raises FUARAN078" {
              let affordances: (string * (DataGridSpec<Msg> -> DataGridSpec<Msg>)) list =
                  [ "editable", (fun s -> { s with Editable = true })
                    "editStateKey", (fun s -> { s with EditStateKey = Some "edits" })
                    "reorderable", (fun s -> { s with Reorderable = true })
                    "transferInKey", (fun s -> { s with TransferInKey = Some "board" })
                    "transferOutKey", (fun s -> { s with TransferOutKey = Some "board" }) ]

              for name, f in affordances do
                  let tree = dashboard "root" [ staticTable "t" |> withGrid f ]

                  Expect.contains
                      (rowIdentityDefects tree)
                      (PreEmitDefect.UnstableRowIdentity "t")
                      (sprintf "%s keeps the rule in force" name)
          }

          test "a static table some Binding.Selection reads still raises FUARAN078" {
              let detail =
                  Fuaran.metric
                      "detail"
                      { Defaults.metric with
                          Label = TextSource.Literal "Selected"
                          Value = Binding.Selection("t", (fun (raw: obj) -> unbox raw), None, None) }

              Expect.equal
                  (rowIdentityDefects (dashboard "root" [ staticTable "t"; detail ]))
                  [ PreEmitDefect.UnstableRowIdentity "t" ]
                  "a selection read keys off the row's identity"
          }

          test "a bound grid with neither rowKey nor rowKeyField still raises FUARAN078" {
              let bound: Node<Msg> =
                  { staticTable "g" with
                      Kind =
                          NodeKind.DataGrid(
                              { Defaults.dataGrid with
                                  Source = Binding.State("rows", Some Seq.empty)
                                  Columns =
                                      [ { Defaults.columnErased with
                                            Label = "Country"
                                            Field = Some "country" } ] }
                          ) }

              Expect.equal
                  (rowIdentityDefects (dashboard "root" [ bound ]))
                  [ PreEmitDefect.UnstableRowIdentity "g" ]
                  "the exemption is for StaticRows only"
          } ]

[<Tests>]
let unstyledDateFormatTests =
    testList
        "PreEmitValidate — FUARAN155, a Date format with neither style (Phase 1810)"
        [ test "FUARAN155: neither dateStyle nor timeStyle is reported as an Error" {
              let tree = dashboard "root" [ formatted "when" (Format.DateTime(None, None)) ]

              match PreEmitValidate.validate tree with
              | Error ds ->
                  let d =
                      ds
                      |> List.tryFind (function
                          | PreEmitDefect.UnstyledDateFormat _ -> true
                          | _ -> false)

                  match d with
                  | Some defect ->
                      Expect.equal defect (PreEmitDefect.UnstyledDateFormat "when") "the reading node is named"
                      let code, severity, _ = PreEmitValidate.describe defect
                      Expect.equal code "FUARAN155" "stable code"
                      Expect.equal severity Fuaran.Core.Severity.Error "no host could render it, so it is an Error"
                  | None -> failtest "Expected FUARAN155 among the defects"
              | Ok() -> failtest "Expected FUARAN155, got Ok"
          }

          test "FUARAN155 is silent on the three admitted shapes" {
              let tree =
                  dashboard
                      "root"
                      [ formatted "date-only" (localeFormat.date DateStyle.Medium)
                        formatted "time-only" (localeFormat.time TimeStyle.Short)
                        formatted "date-time" (localeFormat.dateTime DateStyle.Long TimeStyle.Short) ]

              Expect.isEmpty (dateFormatDefects tree) "dateStyle alone, timeStyle alone and both are each a rendering"
          }

          test "FUARAN155 names EVERY unstyled reader, not the first" {
              let tree =
                  dashboard
                      "root"
                      [ formatted "a" (Format.DateTime(None, None))
                        formatted "b" (localeFormat.date DateStyle.Short)
                        formatted "c" (Format.DateTime(None, None)) ]

              let found = dateFormatDefects tree
              Expect.contains found (PreEmitDefect.UnstyledDateFormat "a") "first reader"
              Expect.contains found (PreEmitDefect.UnstyledDateFormat "c") "second reader"
              Expect.equal (List.length found) 2 "the styled reader between them is silent"
          } ]

// ─── FUARAN156 / FUARAN157 — the author-declared `fallback` (Phase 1812) ─────
//
//  A fallback is a node a BEHIND reader renders in place of the one it cannot
//  read. Two rules are the pair's own: it must not carry the kind it stands in
//  for (the behind reader cannot show that either), and it must not nest. And
//  the walk reaches it, so §8.1's id uniqueness holds across it.

let private withFallback (fallback: Node<Msg>) (n: Node<Msg>) : Node<Msg> = { n with Fallback = Some fallback }

let private fallbackDefects (tree: Node<Msg>) : PreEmitDefect list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.FallbackRepeatsKind _
            | PreEmitDefect.NestedFallback _
            | PreEmitDefect.DuplicateNodeId _ -> true
            | _ -> false)

[<Tests>]
let fallbackTests =
    testList
        "PreEmitValidate — FUARAN156 / FUARAN157, the author-declared fallback (Phase 1812)"
        [ test "a fallback built from other kinds is silent" {
              let tree =
                  dashboard "root" [ markdown "m" "body" |> withFallback (dashboard "m-alt" []) ]

              Expect.isEmpty (fallbackDefects tree) "a Dashboard stands in for a Markdown"
          }

          test "FUARAN156: a fallback that carries the kind it stands in for is an Error" {
              let tree =
                  dashboard "root" [ markdown "m" "body" |> withFallback (markdown "m-alt" "same kind") ]

              match fallbackDefects tree with
              | [ PreEmitDefect.FallbackRepeatsKind("m", "Markdown") as d ] ->
                  let code, severity, _ = PreEmitValidate.describe d
                  Expect.equal code "FUARAN156" "stable code"
                  Expect.equal severity Fuaran.Core.Severity.Error "a promise the document cannot keep"
              | other -> failtestf "Expected exactly FUARAN156 on 'm', got %A" other
          }

          test "FUARAN156 is silent when the fallback uses other kinds — and sees a same-kind node hidden deeper" {
              let ok =
                  dashboard
                      "root"
                      [ markdown "m" "body"
                        |> withFallback (dashboard "m-alt" [ dashboard "m-alt-badge" [] ]) ]

              Expect.isEmpty (fallbackDefects ok) "a Dashboard of a Dashboard stands in for a Markdown"

              let deep =
                  dashboard
                      "root"
                      [ markdown "m" "body"
                        |> withFallback (
                            dashboard "m-alt" [ dashboard "m-alt-inner" [ markdown "m-alt-deep" "same kind" ] ]
                        ) ]

              Expect.equal
                  (fallbackDefects deep)
                  [ PreEmitDefect.FallbackRepeatsKind("m", "Markdown") ]
                  "the sweep reaches the whole subtree, and reports the pair once"
          }

          test "FUARAN157: a fallback nested inside a fallback is an Error naming both nodes" {
              let inner = markdown "m-alt" "alt" |> withFallback (dashboard "m-alt-alt" [])

              let tree = dashboard "root" [ dashboard "b" [] |> withFallback inner ]

              match fallbackDefects tree with
              | [ PreEmitDefect.NestedFallback("b", "m-alt") as d ] ->
                  let code, severity, _ = PreEmitValidate.describe d
                  Expect.equal code "FUARAN157" "stable code"
                  Expect.equal severity Fuaran.Core.Severity.Error "the inner fallback has no reader"
              | other -> failtestf "Expected exactly FUARAN157 on ('b', 'm-alt'), got %A" other
          }

          test "§8.1 — NodeId uniqueness holds ACROSS the fallback subtree" {
              let tree =
                  dashboard "root" [ dashboard "b" [] |> withFallback (markdown "root" "reuses the root id") ]

              Expect.contains
                  (fallbackDefects tree)
                  (PreEmitDefect.DuplicateNodeId("root", 2))
                  "the walk counts the fallback's ids"
          } ]

// ─── The code table: one source for `describe` and `docs/ERROR_CODES.md` ───
//
// `DefectCodes.table` is the only place a code, a severity or a message shape is
// written. These tests hold the three claims that make it the only place: every
// defect renders through a row of its OWN case, every row is reachable, and the
// published document is the table's own rendering, byte for byte.

/// Several representative values per field type, so a case whose message varies
/// with a flag, an option or a nested sub-case reaches every row it can render
/// through. Reflection stays in this test project, never in the shipped package.
let rec private sampleValues (fieldName: string) (t: System.Type) (depth: int) : objnull list =
    let first (ty: System.Type) (name: string) : objnull =
        List.head (sampleValues name ty (depth + 1))

    if t = typeof<string> then
        [ box ("<" + fieldName + ">") ]
    elif t = typeof<int> then
        [ box 0; box 2 ]
    elif t = typeof<bool> then
        [ box false; box true ]
    elif t = typeof<float> then
        [ box 0.0 ]
    elif t.IsGenericType && t.GetGenericTypeDefinition() = typedefof<_ list> then
        let listT = typedefof<_ list>.MakeGenericType(t.GetGenericArguments())

        let empty: objnull =
            match listT.GetProperty "Empty" with
            | null -> failwith "list type without Empty"
            | p -> p.GetValue null

        let one: objnull =
            match listT.GetMethod "Cons" with
            | null -> failwith "list type without Cons"
            | m -> m.Invoke(null, [| first (t.GetGenericArguments()[0]) fieldName; empty |])

        [ empty; one ]
    elif t.IsGenericType && t.GetGenericTypeDefinition() = typedefof<_ option> then
        let cases = FSharpType.GetUnionCases(t, true)

        [ FSharpValue.MakeUnion(cases[0], [||], true)
          FSharpValue.MakeUnion(cases[1], [| first (t.GetGenericArguments()[0]) fieldName |], true) ]
    elif FSharpType.IsTuple t then
        let parts = FSharpType.GetTupleElements t |> Array.map (fun e -> first e fieldName)
        [ FSharpValue.MakeTuple(parts, t) ]
    elif FSharpType.IsRecord(t, true) then
        let parts =
            FSharpType.GetRecordFields(t, true)
            |> Array.map (fun f -> first f.PropertyType f.Name)

        [ FSharpValue.MakeRecord(t, parts, true) ]
    elif FSharpType.IsUnion(t, true) && depth < 4 then
        FSharpType.GetUnionCases(t, true)
        |> Array.toList
        |> List.map (fun c ->
            let args = c.GetFields() |> Array.map (fun f -> first f.PropertyType f.Name)
            FSharpValue.MakeUnion(c, args, true))
    else
        failwithf "sampleValues: no sample for field '%s' of type %s — add one" fieldName t.FullName

/// Every defect case, instantiated over the cartesian product of its fields' samples.
let private sampleDefects () : (string * PreEmitDefect) list =
    let rec product (xs: objnull list list) : objnull list list =
        match xs with
        | [] -> [ [] ]
        | h :: rest ->
            let tail = product rest

            [ for v in h do
                  for r in tail do
                      yield v :: r ]

    FSharpType.GetUnionCases(typeof<PreEmitDefect>, true)
    |> Array.toList
    |> List.collect (fun case ->
        case.GetFields()
        |> Array.toList
        |> List.map (fun f -> sampleValues f.Name f.PropertyType 0)
        |> product
        |> List.map (fun args ->
            match FSharpValue.MakeUnion(case, Array.ofList args, true) with
            | :? PreEmitDefect as d -> case.Name, d
            | other -> failwithf "MakeUnion over %s returned %A" case.Name other))

[<Literal>]
let private GeneratedBegin =
    "<!-- BEGIN GENERATED: PreEmitValidate.DefectCodes.toMarkdown — do not edit by hand -->"

[<Literal>]
let private GeneratedEnd =
    "<!-- END GENERATED: PreEmitValidate.DefectCodes.toMarkdown -->"

/// Set to `1` to rewrite the generated section of `docs/ERROR_CODES.md` from the table.
[<Literal>]
let private RegenVar = "FUARAN_REGEN_ERROR_CODES"

let private errorCodesPath () : string =
    match Fuaran.Tests.CorpusRoot.tryRepoRoot () with
    | Some root -> System.IO.Path.Combine(root, "docs", "ERROR_CODES.md")
    | None ->
        // Never skip: a check that cannot read the document would report agreement it never measured.
        failwithf "the repo root (Fuaran.sln) was not found walking up from %s" System.AppContext.BaseDirectory

[<Tests>]
let codeTableTests =
    testList
        "PreEmitValidate - the code table"
        [ test "every row names a distinct variant" {
              let dupes =
                  DefectCodes.table
                  |> List.countBy (fun r -> r.Variant)
                  |> List.filter (fun (_, n) -> n > 1)

              Expect.isEmpty dupes "a variant is the row key, so it names one row"
          }

          test "every row of one code carries one severity" {
              let split =
                  DefectCodes.table
                  |> List.groupBy (fun r -> r.Code)
                  |> List.filter (fun (_, rows) ->
                      rows |> List.map (fun r -> r.Severity) |> List.distinct |> List.length > 1)
                  |> List.map fst

              Expect.isEmpty split "a code states one severity, whichever of its messages is rendered"
          }

          test "every defect renders through a row of its own case, and every row is reached" {
              let samples = sampleDefects ()
              Expect.isGreaterThan samples.Length 100 "the sampler reached the defect union"

              let reached = System.Collections.Generic.HashSet<string>()

              for caseName, d in samples do
                  let variant = PreEmitValidate.describeVariant d

                  Expect.isTrue
                      (variant = caseName || variant.StartsWith(caseName + "."))
                      (sprintf "case %s renders through variant %s, which names another case" caseName variant)

                  let row = DefectCodes.rowOf variant
                  let code, severity, _ = PreEmitValidate.describe d
                  Expect.equal code row.Code (sprintf "%s: describe's code is the row's" variant)
                  Expect.equal severity row.Severity (sprintf "%s: describe's severity is the row's" variant)
                  reached.Add variant |> ignore

              let unreached =
                  DefectCodes.table
                  |> List.map (fun r -> r.Variant)
                  |> List.filter (fun v -> not (reached.Contains v))

              Expect.isEmpty unreached "a row no defect renders through is a message nothing can say"
          }

          test "every hole in a rendered message is filled" {
              let hole = System.Text.RegularExpressions.Regex(@"\{[A-Za-z][A-Za-z0-9]*\}")

              for _, d in sampleDefects () do
                  let code, _, message = PreEmitValidate.describe d

                  Expect.isFalse
                      (hole.IsMatch message)
                      (sprintf "%s (%s) left a hole unfilled: %s" code (PreEmitValidate.describeVariant d) message)
          }

          test "render fills holes once, leaves other braces as text, and copies values verbatim" {
              Expect.equal
                  (DefectCodes.render "a {x} b {\"$type\":1} {y}" [ "x", "{y}"; "y", "Y" ])
                  "a {y} b {\"$type\":1} Y"
                  "a value is never re-read as a hole; a JSON brace is text"

              Expect.equal
                  (DefectCodes.render "{missing} {x2}" [ "x2", "v" ])
                  "{missing} v"
                  "an unknown hole stays as written"
          }

          test "docs/ERROR_CODES.md carries the table's own rendering, byte for byte" {
              let path = errorCodesPath ()
              let doc = System.IO.File.ReadAllText(path).Replace("\r\n", "\n")
              let b = doc.IndexOf GeneratedBegin
              let e = doc.IndexOf GeneratedEnd
              Expect.isTrue (b >= 0 && e > b) "the document carries both generated-section markers"
              let start = b + GeneratedBegin.Length + 1
              let current = doc.Substring(start, e - start)
              let expected = "\n" + DefectCodes.toMarkdown ()

              if current <> expected && System.Environment.GetEnvironmentVariable RegenVar = "1" then
                  System.IO.File.WriteAllText(path, doc.Substring(0, start) + expected + doc.Substring e)
              else
                  Expect.equal
                      current
                      expected
                      (sprintf
                          "docs/ERROR_CODES.md disagrees with DefectCodes.table; regenerate with %s=1 and run this suite"
                          RegenVar)
          }

          test "docs/ERROR_CODES.md lists every code describe can mint" {
              let doc = System.IO.File.ReadAllText(errorCodesPath ())

              let missing =
                  sampleDefects ()
                  |> List.map (fun (_, d) ->
                      let code, _, _ = PreEmitValidate.describe d
                      code)
                  |> List.distinct
                  |> List.filter (fun code -> not (doc.Contains(sprintf "#### `%s`" code)))

              Expect.isEmpty missing "every code describe can mint has its heading in the document"
          } ]

[<Tests>]
let validateOptionsTests =
    let tree = dashboard "root" [ actionButton "go" (Action.dispatch NoOp) ]

    let policy =
        Fuaran.UI.KindPolicy.DecodePolicy.admitting "only-markdown" [ "Markdown" ]

    let codes (r: Result<unit, PreEmitDefect list>) =
        match r with
        | Ok() -> []
        | Error ds ->
            ds
            |> List.map (fun d ->
                let code, _, _ = PreEmitValidate.describe d
                code)

    testList
        "PreEmitValidate - ValidateOptions"
        [ test "validateWith over the defaults is validate" {
              Expect.equal
                  (PreEmitValidate.validateWith ValidateOptions.defaults tree)
                  (PreEmitValidate.validate tree)
                  "the defaults declare nothing"
          }

          test "every preset is validateWith over its options" {
              Expect.equal
                  (PreEmitValidate.validateForTransport tree)
                  (PreEmitValidate.validateWith
                      { ValidateOptions.defaults with
                          ForTransport = true }
                      tree)
                  "transport"

              Expect.equal
                  (PreEmitValidate.validateWithPolicy policy tree)
                  (PreEmitValidate.validateWith
                      { ValidateOptions.defaults with
                          Policy = policy }
                      tree)
                  "policy"
          }

          test "transport and a narrowed policy combine in one walk" {
              let both =
                  codes (
                      PreEmitValidate.validateWith
                          { ValidateOptions.defaults with
                              ForTransport = true
                              Policy = policy }
                          tree
                  )

              Expect.contains both "FUARAN104" "the policy's admission lint ran"
              Expect.contains both "FUARAN112" "the transport closure lint ran"

              Expect.isFalse
                  (List.contains "FUARAN104" (codes (PreEmitValidate.validateForTransport tree)))
                  "transport alone narrows nothing"

              Expect.isFalse
                  (List.contains "FUARAN112" (codes (PreEmitValidate.validateWithPolicy policy tree)))
                  "a policy alone is not bound for the wire"
          } ]

// ─── Phase 2750 fixtures ─ FUARAN176 / FUARAN177, the edit record ──────────

let private recordGrid
    (editable: bool)
    (source: Binding<Row seq>)
    (editStateKey: string option)
    (editOpKey: string option)
    : Node<Msg> =
    { Id = "ledger"
      Kind =
        NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = source
                Editable = editable
                RowKeyField = Some "id"
                Columns =
                    [ { Defaults.columnErased with
                          Label = "Qty"
                          Field = Some "qty" } ]
                EditStateKey = editStateKey
                EditOpKey = editOpKey }
        )
      Accessibility = None
      Fallback = None
      ExtraAttributes = None
      KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
      Motion = None
      State = None
      Style = None
      Tooltip = None
      Visible = None }

let private recordCodes (tree: Node<Msg>) : string list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.choose (function
            | PreEmitDefect.EditRecordOverwritesRows _
            | PreEmitDefect.DeadEditRecord _ as d ->
                let code, _, _ = PreEmitValidate.describe d
                Some code
            | _ -> None)

[<Tests>]
let editRecordTests =
    let orders: Binding<Row seq> = Binding.State("orders", None)

    testList
        "PreEmitValidate — FUARAN176 / FUARAN177, the edit record (Phase 2750)"
        [ test "a record beside the grid's own State source is silent (the go-red baseline)" {
              Expect.isEmpty (recordCodes (recordGrid true orders None (Some "orders.edits"))) "floor destination"

              Expect.isEmpty
                  (recordCodes (recordGrid true orders (Some "orders") (Some "orders.edits")))
                  "an editStateKey naming the source"

              Expect.isEmpty (recordCodes (recordGrid true orders None None)) "no record declared"
          }

          test "FUARAN176: a record key naming the edit destination is an Error" {
              Expect.equal (recordCodes (recordGrid true orders None (Some "orders"))) [ "FUARAN176" ] "the source key"

              let d = PreEmitDefect.EditRecordOverwritesRows("ledger", "orders")
              let _, severity, _ = PreEmitValidate.describe d
              Expect.equal severity Fuaran.Core.Severity.Error "an Error"
          }

          test "FUARAN177: no destination, or a destination that is not the grid's own source" {
              Expect.equal (recordCodes (recordGrid false orders None (Some "e"))) [ "FUARAN177" ] "not editable"

              Expect.equal
                  (recordCodes (recordGrid true orders (Some "elsewhere") (Some "e")))
                  [ "FUARAN177" ]
                  "an editStateKey naming another key"

              Expect.equal
                  (recordCodes (
                      recordGrid true (Binding.Query("orders", (fun _ -> Seq.empty), None)) (Some "dest") (Some "e")
                  ))
                  [ "FUARAN177" ]
                  "a Query source"
          } ]

// ─── Phase 2755 — FUARAN178 / FUARAN179 / FUARAN180, the curve's static checks ─

let private curveForm (x: RangePair) (y: RangePair) (value: Binding<(float * float) list> option) : Node<Msg> =
    Fuaran.form
        "f"
        { Defaults.form with
            Fields =
                [ { Defaults.formField with
                      Id = "c"
                      Label = TextSource.Literal "Curve"
                      Kind =
                          FormFieldKind.Curve(CurveMethod.Linear, None, (value |> Option.map FieldValue.ofKnots), x, y) } ]
            SubmitLabel = TextSource.Literal "Save" }

let private curveFilters (x: RangePair) (y: RangePair) (value: Binding<(float * float) list> option) : Node<Msg> =
    Fuaran.filters
        "fs"
        [ { Defaults.filter with
              Name = "c"
              Label = TextSource.Literal "Chip"
              Kind = FormFieldKind.Curve(CurveMethod.Step, None, (value |> Option.map FieldValue.ofKnots), x, y) } ]

/// Only the three Phase 2755 codes, for `tokensDefects`' reason.
let private curveCodes (tree: Node<Msg>) : string list =
    match PreEmitValidate.validate tree with
    | Ok() -> []
    | Error ds ->
        ds
        |> List.filter (function
            | PreEmitDefect.CurveScaleEmpty _
            | PreEmitDefect.CurveKnotsInvalid _
            | PreEmitDefect.CurveKnotOutsideScale _ -> true
            | _ -> false)
        |> List.map (fun d ->
            let c, _, _ = PreEmitValidate.describe d
            c)

let private unit01: RangePair = { Min = 0.0; Max = 1.0 }
let private unit10: RangePair = { Min = 0.0; Max = 10.0 }

[<Tests>]
let curveRuleTests =
    testList
        "PreEmitValidate — FUARAN178 / FUARAN179 / FUARAN180, the curve's static checks (Phase 2755)"
        [ test "a curve inside its scales, unbound or static, is silent" {
              Expect.isEmpty (curveCodes (curveForm unit10 unit01 None)) "auto-bound"

              Expect.isEmpty
                  (curveCodes (curveForm unit10 unit01 (Some(Binding.Static(Some [ (0.0, 0.0); (10.0, 1.0) ])))))
                  "static and inside"

              Expect.isEmpty
                  (curveCodes (curveForm unit10 unit01 (Some(Binding.State("k", None)))))
                  "a bound value is invisible here"
          }

          test "a scale with no extent is FUARAN178, per axis" {
              let flat: RangePair = { Min = 1.0; Max = 1.0 }
              Expect.equal (curveCodes (curveForm flat unit01 None)) [ "FUARAN178" ] "x"
              Expect.equal (curveCodes (curveForm unit10 flat None)) [ "FUARAN178" ] "y"

              let nan: RangePair = { Min = nan; Max = 1.0 }
              Expect.equal (curveCodes (curveForm nan unit01 None)) [ "FUARAN178" ] "a non-finite end"
          }

          test "a static value that breaks the knot rule is FUARAN179, with the rule's own sentence" {
              let tree =
                  curveForm unit10 unit01 (Some(Binding.Static(Some [ (5.0, 0.1); (5.0, 0.2) ])))

              Expect.equal (curveCodes tree) [ "FUARAN179" ] "x does not strictly increase"

              match PreEmitValidate.validate tree with
              | Error ds ->
                  let detail =
                      ds
                      |> List.pick (function
                          | PreEmitDefect.CurveKnotsInvalid(_, _, d) -> Some d
                          | _ -> None)

                  Expect.equal detail "knot 1's x does not strictly increase on knot 0's" "InvalidKnots' text"
              | Ok() -> failtest "expected FUARAN179"

              Expect.equal
                  (curveCodes (curveForm unit10 unit01 (Some(Binding.Static(Some [ (5.0, 0.1) ])))))
                  [ "FUARAN179" ]
                  "one knot"
          }

          test "a static knot outside the scales is FUARAN180" {
              Expect.equal
                  (curveCodes (curveForm unit10 unit01 (Some(Binding.Static(Some [ (0.0, 0.0); (12.0, 1.0) ])))))
                  [ "FUARAN180" ]
                  "x past the domain"

              Expect.equal
                  (curveCodes (curveForm unit10 unit01 (Some(Binding.Static(Some [ (0.0, -0.5); (10.0, 1.0) ])))))
                  [ "FUARAN180" ]
                  "y below the range"
          }

          test "a filter chip is held to the same rules" {
              Expect.equal
                  (curveCodes (curveFilters unit10 unit01 (Some(Binding.Static(Some [ (0.0, 0.0); (0.0, 1.0) ])))))
                  [ "FUARAN179" ]
                  "the chip route"
          } ]

[<Tests>]
let mainLandmarkRuleTests =
    let leaf id = Fuaran.markdown id "content"

    let mainBox id children =
        Fuaran.box
            id
            { Defaults.box with
                Role = BoxRole.Main
                Children = children }

    let codesOf (tree: Node<obj>) =
        match PreEmitValidate.validate tree with
        | Ok() -> []
        | Error ds -> ds |> List.map (fun d -> (PreEmitValidate.findingOf d).Code)

    testList
        "PreEmitValidate — FUARAN199 single-<main> landmark per mount scope (Phase 3159)"
        [ test "a single non-hidden Main landmark is clean" {
              let tree =
                  Fuaran.box
                      "root"
                      { Defaults.box with
                          Role = BoxRole.Group
                          Children = [ mainBox "m1" [ leaf "t1" ] ] }

              Expect.isEmpty (codesOf tree) "one Main is valid"
          }

          test "duplicate sibling Main landmarks raise FUARAN199 on the second" {
              let tree =
                  Fuaran.box
                      "root"
                      { Defaults.box with
                          Children = [ mainBox "m1" [ leaf "t1" ]; mainBox "m2" [ leaf "t2" ] ] }

              let ds =
                  match PreEmitValidate.validate tree with
                  | Error ds -> ds
                  | Ok() -> failtest "expected FUARAN199 on duplicate Main"

              let f = ds |> List.map PreEmitValidate.findingOf |> List.exactlyOne
              Expect.equal f.Code "FUARAN199" "FUARAN199"
              Expect.equal f.Location (Some "m2") "second main flagged"
              Expect.equal f.Severity Fuaran.Core.Severity.Error "severity is Error"
          }

          test "go-red: removing BoxRole.Main removes FUARAN199" {
              let tree =
                  Fuaran.box
                      "root"
                      { Defaults.box with
                          Children = [ mainBox "m1" [ leaf "t1" ]; Fuaran.section "m2" [ leaf "t2" ] ] }

              Expect.isEmpty (codesOf tree) "Section sibling does not duplicate Main"
          }

          test "nested Main inside Main raises FUARAN199 on the inner Main" {
              let tree = mainBox "outer-main" [ mainBox "inner-main" [ leaf "t1" ] ]

              let ds =
                  match PreEmitValidate.validate tree with
                  | Error ds -> ds
                  | Ok() -> failtest "expected FUARAN199 on nested Main"

              let f = ds |> List.map PreEmitValidate.findingOf |> List.exactlyOne
              Expect.equal f.Code "FUARAN199" "FUARAN199"
              Expect.equal f.Location (Some "inner-main") "nested inner main flagged"
          }

          test
              "statically hidden second Main (Visible = Static false or Accessibility.Hidden = Static true or hidden ancestor) does not trigger FUARAN199" {
              let hiddenByVisible =
                  { mainBox "m2" [ leaf "t2" ] with
                      Visible = Some(Binding.Static(Some false)) }

              let hiddenByA11y =
                  { mainBox "m3" [ leaf "t3" ] with
                      Accessibility =
                          Some
                              { Defaults.Accessibility.empty with
                                  Hidden = Some(Binding.Static(Some true)) } }

              let hiddenAncestor =
                  { Fuaran.box
                        "h-wrap"
                        { Defaults.box with
                            Children = [ mainBox "m4" [ leaf "t4" ] ] } with
                      Visible = Some(Binding.Static(Some false)) }

              let tree =
                  Fuaran.box
                      "root"
                      { Defaults.box with
                          Children = [ mainBox "m1" [ leaf "t1" ]; hiddenByVisible; hiddenByA11y; hiddenAncestor ] }

              Expect.isEmpty (codesOf tree) "hidden Mains are excluded from the single-main check"
          }

          test "Mount isolates its scope so an interior Main would not collide (host owns guest)" {
              let guestMount: Node<obj> =
                  { Id = "guest"
                    Kind =
                      NodeKind.Mount
                          { Capabilities = []
                            Channel =
                              { Direction = ChannelDirection.OutOnly
                                MessageShape = None }
                            Inputs = None
                            OnBubble = None
                            ScopeId = "sub" }
                    Accessibility = None
                    ExtraAttributes = None
                    Fallback = None
                    KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
                    Motion = None
                    State = None
                    Style = None
                    Tooltip = None
                    Visible = None }

              let tree =
                  Fuaran.box
                      "root"
                      { Defaults.box with
                          Children = [ mainBox "m1" [ leaf "t1" ]; guestMount ] }

              Expect.isEmpty (codesOf tree) "Mount cleanly coexists with outer Main"
          } ]

[<Tests>]
let treeGridTests =
    let embeddedTreeSource =
        let table: Fuaran.Core.Table =
            { Schema =
                [ Fuaran.Core.Field.create "id" Fuaran.Core.ColumnType.StringType
                  Fuaran.Core.Field.create "parentId" Fuaran.Core.ColumnType.StringType
                  Fuaran.Core.Field.create "account" Fuaran.Core.ColumnType.StringType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs "id" (Fuaran.Core.Vector.ofList [ "root"; "child" ]) Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofStrs "parentId" (Fuaran.Core.Vector.ofList [ ""; "root" ]) Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofStrs
                      "account"
                      (Fuaran.Core.Vector.ofList [ "Root"; "Child" ])
                      Fuaran.Core.AllValid ] }

        Binding.Transform(TransformSource.Data(Fuaran.Core.Embedded table), [], None)

    let mkTreeGrid (id: string) (spec: DataGridSpec<unit>) : Node<unit> =
        { Generated.mkDataGrid id spec.Columns spec.Source with
            Kind = NodeKind.DataGrid spec }

    let codesOf (tree: Node<unit>) =
        match PreEmitValidate.validate tree with
        | Ok() -> []
        | Error ds -> ds |> List.map (PreEmitValidate.findingOf >> _.Code)

    testList
        "Phase 3340 (D117) — hierarchical expandable DataGrid treegrid validation"
        [ test "well-formed treegrid with grounded parentKeyField and non-host expandedStateKey is clean" {
              let g =
                  mkTreeGrid
                      "accounts-tree"
                      { Defaults.dataGrid with
                          Source = embeddedTreeSource
                          RowKeyField = Some "id"
                          ParentKeyField = Some "parentId"
                          ExpandedStateKey = Some "accounts-open"
                          Columns =
                              [ { Defaults.columnErased with
                                    Label = "Account"
                                    Field = Some "account" } ] }

              Expect.isEmpty (codesOf g) "grounded treegrid raises zero pre-emit defects"
          }

          test "FUARAN226 fires on blank parentKeyField, missing/blank rowKeyField, and parentKeyField = rowKeyField" {
              let baseCol =
                  [ { Defaults.columnErased with
                        Label = "Account"
                        Field = Some "account" } ]

              let blankParent =
                  mkTreeGrid
                      "g-blank-pk"
                      { Defaults.dataGrid with
                          Source = embeddedTreeSource
                          RowKeyField = Some "id"
                          ParentKeyField = Some "  "
                          Columns = baseCol }

              let missingRowKey =
                  mkTreeGrid
                      "g-no-rk"
                      { Defaults.dataGrid with
                          Source = embeddedTreeSource
                          RowKey = Some(fun _ -> "k")
                          ParentKeyField = Some "parentId"
                          Columns = baseCol }

              let sameKey =
                  mkTreeGrid
                      "g-same"
                      { Defaults.dataGrid with
                          Source = embeddedTreeSource
                          RowKeyField = Some "id"
                          ParentKeyField = Some "id"
                          Columns = baseCol }

              Expect.contains (codesOf blankParent) "FUARAN226" "blank parentKeyField -> FUARAN226"
              Expect.contains (codesOf missingRowKey) "FUARAN226" "parentKeyField without rowKeyField -> FUARAN226"
              Expect.contains (codesOf sameKey) "FUARAN226" "parentKeyField = rowKeyField -> FUARAN226"
          }

          test
              "FUARAN226 and FUARAN149 fire on host.-prefixed expandedStateKey, and FUARAN226 on blank expandedStateKey" {
              let baseCol =
                  [ { Defaults.columnErased with
                        Label = "Account"
                        Field = Some "account" } ]

              let blankExp =
                  mkTreeGrid
                      "g-blank-exp"
                      { Defaults.dataGrid with
                          Source = embeddedTreeSource
                          RowKeyField = Some "id"
                          ParentKeyField = Some "parentId"
                          ExpandedStateKey = Some ""
                          Columns = baseCol }

              let hostExp =
                  mkTreeGrid
                      "g-host-exp"
                      { Defaults.dataGrid with
                          Source = embeddedTreeSource
                          RowKeyField = Some "id"
                          ParentKeyField = Some "parentId"
                          ExpandedStateKey = Some "host.accounts"
                          Columns = baseCol }

              Expect.contains (codesOf blankExp) "FUARAN226" "blank expandedStateKey -> FUARAN226"
              let hostCodes = codesOf hostExp
              Expect.contains hostCodes "FUARAN226" "host. expandedStateKey -> FUARAN226"
              Expect.contains hostCodes "FUARAN149" "host. expandedStateKey -> FUARAN149"
          }

          test "FUARAN114 grounds parentKeyField against the grid source schema" {
              let ungrounded =
                  mkTreeGrid
                      "g-ungrounded-pk"
                      { Defaults.dataGrid with
                          Source = embeddedTreeSource
                          RowKeyField = Some "id"
                          ParentKeyField = Some "noSuchParentCol"
                          Columns =
                              [ { Defaults.columnErased with
                                    Label = "Account"
                                    Field = Some "account" } ] }

              Expect.contains (codesOf ungrounded) "FUARAN114" "ungrounded parentKeyField -> FUARAN114"
          }

          test
              "Phase 3341 (D118) — FUARAN227 fires on empty Button (no onClick + empty menu), over-limit menu, blank item label, and blank item icon" {
              let emptyBtn =
                  Fuaran.button
                      "btn-empty"
                      { Defaults.button with
                          Label = TextSource.Literal "Empty"
                          OnClick = None
                          Menu = [] }

              let overLimitBtn =
                  Fuaran.menuButton
                      "btn-over"
                      "More"
                      [ for i in 1..33 ->
                            ButtonMenuItem.create (sprintf "Item %d" i) (Action.Notify("act", Fuaran.Core.JStr "x")) ]

              let blankItemLabelBtn =
                  Fuaran.menuButton
                      "btn-blank-item"
                      "More"
                      [ { Defaults.buttonMenuItem with
                            Label = TextSource.Literal "   "
                            Action = Action.Notify("act", Fuaran.Core.JStr "x") } ]

              let blankItemIconBtn =
                  Fuaran.menuButton
                      "btn-blank-icon"
                      "More"
                      [ ButtonMenuItem.create "Delete" (Action.Notify("del", Fuaran.Core.JStr "x"))
                        |> ButtonMenuItem.withIcon "  " ]

              let validSplit =
                  Fuaran.splitButton
                      "btn-split"
                      "Run"
                      (Action.Notify("run", Fuaran.Core.JStr "now"))
                      [ ButtonMenuItem.create "Schedule" (Action.SetState("sched", Some(Fuaran.Core.JBool true), None))
                        |> ButtonMenuItem.withIcon "clock"
                        ButtonMenuItem.create "Delete" (Action.Notify("del", Fuaran.Core.JStr "draft"))
                        |> ButtonMenuItem.withTone ToneVariant.Critical ]

              Expect.contains (codesOf emptyBtn) "FUARAN227" "neither onClick nor menu -> FUARAN227"
              Expect.contains (codesOf overLimitBtn) "FUARAN227" "33 menu items (> 32) -> FUARAN227"
              Expect.contains (codesOf blankItemLabelBtn) "FUARAN227" "blank menu item label -> FUARAN227"
              Expect.contains (codesOf blankItemIconBtn) "FUARAN227" "blank menu item icon -> FUARAN227"
              Expect.isFalse (List.contains "FUARAN227" (codesOf validSplit)) "valid split button has no FUARAN227"

              let walk = BindingWalk.collect validSplit

              Expect.isTrue
                  (walk.StateKeys.Writes |> List.exists (fun (_, k) -> k = "sched"))
                  "BindingWalk collects menu item state writes"
          }
          test "Phase 3342 (D119) — SplitPanel FUARAN228 invariants and BindingWalk state attribution" {
              let childL = Fuaran.text "sp-l" "Left"
              let childR = Fuaran.text "sp-r" "Right"

              let mk spec =
                  Fuaran.splitPanel
                      "sp-1"
                      { Defaults.splitPanel with
                          Children = [ childL; childR ]
                          Weight = 0.4
                          WeightStateKey = spec }

              let blankWeight = mk (Some "   ")
              let hostWeight = mk (Some "host.split")

              let hostCollapsed =
                  Fuaran.splitPanel
                      "sp-2"
                      { Defaults.splitPanel with
                          Children = [ childL; childR ]
                          CollapsedStateKey = Some "host.nav" }

              let minOutOfRange =
                  Fuaran.splitPanel
                      "sp-3"
                      { Defaults.splitPanel with
                          Children = [ childL; childR ]
                          WeightStateKey = Some "pane.w"
                          MinWeight = Some 0.01 }

              let maxOutOfRange =
                  Fuaran.splitPanel
                      "sp-4"
                      { Defaults.splitPanel with
                          Children = [ childL; childR ]
                          WeightStateKey = Some "pane.w"
                          MaxWeight = Some 0.99 }

              let invertedBounds =
                  Fuaran.splitPanel
                      "sp-5"
                      { Defaults.splitPanel with
                          Children = [ childL; childR ]
                          WeightStateKey = Some "pane.w"
                          MinWeight = Some 0.7
                          MaxWeight = Some 0.3 }

              let validInteractive =
                  Fuaran.splitPanelInteractive
                      "sp-ok"
                      0.35
                      (Some "workbench.splitWeight")
                      (Some "workbench.navCollapsed")
                      (Some 0.2)
                      (Some 0.8)
                      [ childL; childR ]

              Expect.contains (codesOf blankWeight) "FUARAN228" "blank weightStateKey -> FUARAN228"
              Expect.contains (codesOf hostWeight) "FUARAN228" "host.* weightStateKey -> FUARAN228"
              Expect.contains (codesOf hostCollapsed) "FUARAN228" "host.* collapsedStateKey -> FUARAN228"
              Expect.contains (codesOf minOutOfRange) "FUARAN228" "minWeight < 0.05 -> FUARAN228"
              Expect.contains (codesOf maxOutOfRange) "FUARAN228" "maxWeight > 0.95 -> FUARAN228"
              Expect.contains (codesOf invertedBounds) "FUARAN228" "minWeight > maxWeight -> FUARAN228"

              Expect.isFalse
                  (List.contains "FUARAN228" (codesOf validInteractive))
                  "valid interactive SplitPanel has no FUARAN228"

              Expect.isFalse
                  (List.contains "FUARAN102" (codesOf validInteractive))
                  "self-read interactive SplitPanel has no SetStateNoReader"

              let walk = BindingWalk.collect validInteractive

              Expect.isTrue
                  (walk.StateKeys.Reads.Contains "workbench.splitWeight")
                  "BindingWalk records weightStateKey read"

              Expect.isTrue
                  (walk.StateKeys.Reads.Contains "workbench.navCollapsed")
                  "BindingWalk records collapsedStateKey read"

              Expect.isTrue
                  (walk.StateKeys.Writes
                   |> List.exists (fun (id, k) -> id = "sp-ok" && k = "workbench.splitWeight"))
                  "BindingWalk records weightStateKey write"

              Expect.isTrue
                  (walk.StateKeys.Writes
                   |> List.exists (fun (id, k) -> id = "sp-ok" && k = "workbench.navCollapsed"))
                  "BindingWalk records collapsedStateKey write"
          } ]
