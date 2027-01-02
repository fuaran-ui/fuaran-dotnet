module Fuaran.UI.PreEmitValidate

// ============================================================================
//  Pre-emit tree-invariant checks for AI authors + human developers.
//
//  Fuaran's type system enforces *node-level* invariants (every Node has
//  required State + Style; every spec record's fields are typed). Two
//  invariants live above the type level — tree-wide identity uniqueness +
//  non-emptiness of identifier strings — and must be checked by walking
//  the tree. This module is the canonical walker.
//
//  Designed for both consumer paths:
//
//   1. **AI author pre-emit self-check** — before submitting a constructed
//      tree to the wire, the AI agent (or a planner harness) calls
//      `PreEmitValidate.validate` and fixes whatever the result reports.
//      Catches duplicate-NodeId collisions and empty identifier strings
//      cheaper than the wire-side `Apply` engine's `DuplicateNodeId` /
//      `PathInvalid` envelopes.
//
//   2. **Human-author test gate** — Expecto suites covering author-side
//      construction code call `validate` to assert the seed tree is
//      well-formed before exercising the renderer. Catches authoring
//      typos that the §4b type contract can't.
//
//  Fable-compatible — no reflection, no `obj` peek-through, no
//  `System.*` server-only API. Walks `Node<'Msg>.Kind` via direct
//  pattern match.
//
//  See `docs/AI_AUTHORING_GUIDE.md` § "Self-checking before you emit"
//  and `docs/ERROR_CODES.md` for the AI-side recovery patterns.
//
//  JSON-encoder counterpart (`JsonEncode.node : Node<'Msg> -> string`)
//  lives with op-stream persistence — it carries the same canonical-JSON
//  algorithm `OpStream` uses for hash chaining, so factoring it out keeps
//  the encoder definitions centralised. This module is the tree-shape half;
//  the wire-shape half ships with op-stream persistence.
// ============================================================================

open Fuaran.Core

open Fuaran.Compute
open Fuaran.UI.Types
open Fuaran.UI.KindPolicy


/// The separator joining the parts of a composite de-duplication key (the
/// `reported*` HashSets below). It is U+001F UNIT SEPARATOR, written as an
/// ESCAPE rather than as the raw byte it used to be (Phase 1647): a raw NUL in
/// a source file makes grep and ripgrep classify the whole file as binary and
/// silently truncate their results, so every search of this 7,000-line
/// validator returned a partial answer with nothing to say it had.
///
/// Nothing but an in-memory HashSet key ever sees it — no wire byte, no emitted
/// artefact, no persisted state — so the change of code point is unobservable.
[<Literal>]
let private dedupKeySep = "\u001F"

/// A pre-emit defect surfaced by `validate`. Stable, AI-friendly
/// discriminator (camelCase rendering at the docs boundary).
[<RequireQualifiedAccess>]
type PreEmitDefect =
    /// `id` appears as the `NodeId` of multiple nodes in the tree. Carries
    /// the offending id string and the observed count (≥ 2), and is reported
    /// once per occurrence after the first (count − 1 times). The §4g op
    /// vocabulary depends on `NodeId` uniqueness — duplicate ids make
    /// `EditNode`, `RemoveNode`, `UpdateProp` ambiguous.
    | DuplicateNodeId of id: string * count: int
    /// A `NodeId` is `""` (empty string). The `NodeId` newtype permits
    /// the empty string at the F# type level, but the wire form requires
    /// a non-empty identifier so the orchestrator can address the node
    /// in subsequent turns.
    | EmptyNodeId
    /// A `Custom` node has an empty `moduleId` or `componentId` string.
    /// The wire-form `kind: "Custom"` envelope needs both to dispatch.
    | EmptyCustomKindIdentifier of moduleId: string * componentId: string
    /// **FUARAN104 (Warning)**. A node's kind is outside the admitted set of the
    /// policy this walk was given (WIRE_FORMAT §23). Carries the node id, the
    /// node's WIRE discriminator, and the policy identity. Phase 1020.
    ///
    /// **Advisory, and the severity is the point.** The decode boundary is where
    /// a policy is ENFORCED; this is the authoring end telling an author that a
    /// tree they are about to emit will be refused by the deployment they named.
    /// It is an Error nowhere, because an authoring host may legitimately
    /// construct a tree for a *different* deployment under a *different* policy,
    /// and a walk cannot know which. Reported per offending node rather than
    /// once per tree: the author repairs each of them.
    | KindNotAdmitted of nodeId: string * kind: string * policy: string
    /// **FUARAN047 (Error)**. A `TabsSpec` carries
    /// `TabHeaders = Some hs` whose length does not equal `Children.Length`.
    /// The renderer aligns headers 1:1 with children by index; mismatched
    /// lengths leave tabs without labels or labels without targets. Carries
    /// the offending `NodeId`, the header count, and the children count.
    | TabHeaderCountMismatch of nodeId: string * headerCount: int * childrenCount: int
    /// **FUARAN048 (Error)**. A `TabsSpec` carries
    /// `TabTags = Some ts` whose length does not equal `Children.Length`.
    /// The typed tag overlay maps tags to children by index; mismatched
    /// lengths break the tag → index round-trip.
    | TabTagCountMismatch of nodeId: string * tagCount: int * childrenCount: int
    /// **FUARAN049 (Warning)**. A `TabsSpec` carries
    /// `ActiveTag = Some _` but `TabTags = None`. The tag binding has
    /// nothing to resolve against; the renderer silently falls back to
    /// `ActiveIndex`, which is rarely what the author intended. Carries
    /// the offending `NodeId`.
    | TabActiveTagWithoutTags of nodeId: string
    /// **FUARAN070 (Error)**. A `Binding.Selection` names a `NodeId` absent
    /// from the tree — the dangling-edge check `Selection` never had (the
    /// filter-wiring record's symmetry gap, closed by Phase 427). The reader
    /// can never resolve: no node exists to produce (or be host-fed) a
    /// selection under that id. Carries the reading node's id and the missing
    /// target id. Fix: point the binding at the selection-producing node's id.
    | DanglingSelection of readerNodeId: string * target: string
    /// **FUARAN071 (Warning)**. A `Binding.Selection` targets a node that
    /// exists but is not a selection-PRODUCING kind (a `Visualisation` — the
    /// grid's Phase 427 default row-click write; charts/tables/maps via host
    /// closures). A host can still populate `BindingSources.Selections` for
    /// any id, but nothing in the tree will ever write it — usually a
    /// mis-targeted id. Carries the reading node's id and the target id.
    | SelectionOverNonProducer of readerNodeId: string * target: string
    /// **FUARAN074 (Warning)**. A declared filter chip (`FilterSpec.Name` on a
    /// `Filters` node) is consumed by NOTHING — no `Binding.Filter` read
    /// outside the declaring chip, no `Query.dependsOn` reference, no
    /// `Transform` param source (the 421/424 consumption union). A decorative
    /// filter: the user can set it and nothing changes. Carries the declaring
    /// node's id and the filter name. (A chip's own `Binding.Filter` self-read
    /// — the 423 declarative-chip shape — deliberately does NOT count.)
    | DecorativeFilter of declaringNodeId: string * name: string
    /// **FUARAN075 (Error)**. A DECLARED filter→consumer edge — a
    /// `Query.dependsOn` name, or a `Transform` param whose source is
    /// `Binding.Filter` — references a filter no `Filters` chip declares
    /// (Phases 421/424). The edge can never fire from the tree; usually a
    /// name typo. (A plain `Binding.Filter` VALUE read is exempt — a host may
    /// legitimately feed `BindingSources.Filters` without chips.) Carries the
    /// reading node's id and the undeclared filter name.
    | DanglingFilterReference of readerNodeId: string * name: string
    /// **FUARAN076 (Warning)**. A `Binding.Transform` declares a `params`
    /// entry whose name the pipeline never references (`Transform.paramsOf`) —
    /// dead weight, usually a rename that missed the pipeline or vice versa.
    /// Carries the reading node's id and the param name.
    | UnreferencedTransformParam of readerNodeId: string * name: string
    /// **FUARAN077 (Warning)**. A grid column carries NEITHER a `Value`
    /// closure NOR a declarative `Field` (Phase 425) — the column renders
    /// blank in every host. Always give a decoded column a `field`. Carries
    /// the grid node's id and the column label.
    ///
    /// Not raised on an ACTION column (`Button` / `ButtonGroup` cell, Phase
    /// 1909): that cell draws its own label and never displays a field, so a
    /// field-less action column is the correct shape, not a blank one.
    | BlankGridColumn of nodeId: string * columnLabel: string
    /// **FUARAN078 (Warning)**. A `DataGrid` carries NEITHER a `RowKey`
    /// closure NOR a declarative `RowKeyField` (Phase 425) — no stable row
    /// identity, so the Phase 427 selected-row state and any keyed diffing
    /// degrade. Carries the grid node's id.
    ///
    /// Not raised on a READ-ONLY STATIC table (Phase 2469): a grid whose rows
    /// are `StaticRows` literals in the tree and which declares no affordance
    /// that needs identity — no `OnRowClick`, no edit (`Editable`,
    /// `EditStateKey`, `Reorderable`), no transfer end, and no
    /// `Binding.Selection` anywhere in the tree naming it. Such rows never
    /// move, are never selected, edited or transferred, and `Fuaran.table`
    /// has no field to give them a key, so the rule could only ever be
    /// unsatisfiable noise there. A static table declaring any of those still
    /// needs identity, and still fires.
    | UnstableRowIdentity of nodeId: string
    /// **FUARAN072 (Warning)**. An `Action.Call` carries `into: Query <name>`
    /// but no `Binding.Query <name>` anywhere in the tree reads that slot —
    /// an orphan fetch: the response lands where nothing looks (Phase 428).
    /// Usually a name typo; point the target at the query name a reader
    /// binds, or bind a reader. Carries the calling node's id and the name.
    | OrphanQueryFetch of readerNodeId: string * queryName: string
    /// **FUARAN073 (Warning)**. An `Action.Call` has neither an `onResult`
    /// closure nor an `into` target — the response is dropped (Phase 428).
    /// Legitimate for command-style endpoints (fire-and-forget), hence a
    /// warning; add `into` when the response carries data a reader needs.
    /// Carries the calling node's id and the endpoint.
    | CallResultDropped of readerNodeId: string * endpoint: string
    /// **FUARAN069 (Warning)**. An interactive control's event handler is
    /// omitted (`None` — the declarative / Phase 426 write-back shape) but its
    /// value binding is **not** a writable store binding (directly
    /// `Binding.State` or `Binding.Filter`), so the control is inert: no
    /// closure dispatches and the renderer has no slot to write the change
    /// back to. Carries the owning `NodeId` and a short control descriptor
    /// (e.g. `"FormField(profile-name)"`, `"Select"`, `"Tabs.ActiveIndex"`).
    /// Fix: bind the control's value to `$state.<key>` / `$filters.<name>`,
    /// or supply the handler.
    | InertControl of nodeId: string * control: string
    /// **FUARAN085 (Warning)**. Two handler-free form fields write back to the
    /// SAME `$state` key (Phase 596 — with the symmetric auto-bind, an omitted
    /// `value` binds `$state.<field id>`, so duplicated field ids across forms,
    /// or an explicit `State` key reusing another field's id, silently alias:
    /// typing in one field overwrites the other's captured value). READERS of
    /// the key are the feature and are not flagged — only two WRITERS collide.
    /// One finding at EACH writer after the first (WIRE_FORMAT §27.8.2): the
    /// count is the count of fields to re-key. Carries the state key, the
    /// (nodeId, fieldId) of the writer it is raised at, and every colliding
    /// (nodeId, fieldId) pair in walk order.
    | DuplicateWriteBackKey of stateKey: string * nodeId: string * fieldId: string * writers: (string * string) list
    /// **FUARAN068 (Error)**. A REGISTERED custom component's prop bag
    /// violates its declared `PropSchema` — a required prop is missing, or a
    /// present prop's shape doesn't match its declared `PropType`. Carries
    /// the offending `NodeId`, the component identity, and the per-prop
    /// defect list from `CustomRegistry.ValidateProps`. Surfaced only by
    /// `validateWithRegistry` (the plain `validate` has no registry to check
    /// against — an unregistered custom kind is a host trust-boundary
    /// concern, not a schema violation).
    | CustomPropSchemaViolation of
        nodeId: string *
        moduleId: string *
        componentId: string *
        propDefects: CustomPropDefect list
    /// **FUARAN082 (Error)**. A `NodeKind.Switch` carries two or more cases with
    /// the same `match` value (Phase 392). First-match-wins makes the later case
    /// dead — it can never render, so it is almost always an authoring mistake
    /// (a copy-paste that forgot to change the match). Carries the switch node's
    /// id and the duplicated match value. (Missing `default` / `stateKey` /
    /// `cases` are decode-time `MISSING_FIELD` rejects — a required field is
    /// always present on an in-memory tree, so there is no pre-emit advisory for
    /// them.)
    | DuplicateSwitchMatch of nodeId: string * matchValue: string
    /// **FUARAN147 (Error)**. A `SwitchCase` carries BOTH a string `match` and a
    /// predicate `when`, or NEITHER (Fuaran-UI Phase 1535) — the shape rule for
    /// the two ways a case can be selected. Exactly one is meaningful: `match`
    /// compares the switch's `on` selector against a literal, `when` evaluates a
    /// `Binding<bool>` and needs no selector at all.
    ///
    /// This is the PRE-EMIT twin of the decoder's own refusal, and it exists for
    /// the reason every pre-emit shape rule does: a tree AUTHORED in F# never
    /// passes through the decoder, so without it the one shape the wire refuses
    /// is reachable by construction. Carries the switch node's id and the
    /// zero-based case index.
    | SwitchCaseSelectorShape of nodeId: string * caseIndex: int * bothPresent: bool
    /// **FUARAN148 (Warning)**. A node's `visible` predicate is a default-less
    /// `Binding.State` on a key nothing in the tree writes (Fuaran-UI Phase
    /// 1535) — the silent HIDE, and the Phase-865 silent-zero shape on a new
    /// slot.
    ///
    /// `visible` is an ordinary `Binding<bool>` and follows the shared
    /// `Binding.State` rule: a key nothing has written resolves to the slot
    /// default, which at `bool` is `false`. So a default-less predicate on an
    /// unwritten key does not fail to resolve — it resolves `false`, and the
    /// node is removed from the output with nothing anywhere saying why. That is
    /// exactly the failure the slot's own rule (an unresolved predicate RENDERS)
    /// was written to prevent, reached by a route that rule cannot see.
    ///
    /// The remedy is one character of authoring: declare the default.
    /// `State(key, Some true)` is "visible unless something says otherwise";
    /// `State(key, Some false)` is a deliberate start-hidden. A predicate
    /// carrying either is not reported.
    ///
    /// **WARNING, and it stands down under any opaque writer**, for the reason
    /// FUARAN103 and FUARAN105 do: a closure produces an arbitrary action at
    /// dispatch time and may write anything, and a host may populate the key
    /// directly. Host-reserved keys (the Phase 782 prefix) are exempt.
    ///
    /// Carries the node's id and the key.
    | VisibleStateNoWriter of nodeId: string * key: string
    /// **FUARAN083 (Warning)**. A `NodeKind.Switch` carries an empty `stateKey`
    /// (Phase 392) — the ungrounded-state-key defect. A switch reads its state
    /// key to select a case; an empty key can never resolve, so the switch is
    /// stuck on its `default` forever. The default-deny posture (Phase 12.Y):
    /// a state consumer must name a key. (The policy-manifest grounding of a key
    /// against an *allowed* set is the orchestration tier's concern, where that
    /// manifest lives; the language tier grounds by shape — a named key.) Carries
    /// the switch node's id.
    | UngroundedSwitchStateKey of nodeId: string
    /// **FUARAN086 (Error)**. A `ChartSpec` field reference (`XField` or a
    /// `YFields` entry) names a column the chart's own source cannot produce
    /// (Phase 640, widened by Phase 1486). The schema is the one
    /// `Fuaran.Compute.SchemaWalk` derives for the `Binding.Transform`'s data
    /// source under its whole pipeline — so a chart plotting a `derive`d column,
    /// or one the pipeline `project`s or `groupBy`s into being, is now grounded
    /// where it previously passed unjudged, and one plotting a column the
    /// pipeline renames away is refused.
    ///
    /// The restraint is unchanged and is now held by the walk's own shape rather
    /// than by the narrowness of the pattern: only a CLOSED walk — these columns
    /// and no others — supports a negative verdict. An open walk (a `Ref` source
    /// this validator has no host to resolve, a pivot whose value columns are
    /// named by the data), a `Query`, a `State`, or a host `Static` obj-seq is
    /// unknowable pre-emit and passes ungrounded, per the fuaran-core#90 rule:
    /// only refuse what is PROVABLY wrong.
    ///
    /// Carries the chart node's id, the ungrounded field name, and the PRODUCED
    /// column set — the same three parts FUARAN114 carries, for the same reason.
    /// Under a pipeline the produced set is no longer readable off the tree: a
    /// `project` or `groupBy` renames the columns the source declares, so a
    /// message naming only the field the author wrote leaves them to re-derive
    /// by hand exactly the walk this rule already performed.
    | ChartFieldUngrounded of nodeId: string * field: string * schemaColumns: string list
    /// **FUARAN087 (Error)**. A grounded chart value field (a `YFields` entry,
    /// or `XField` on a `Scatter`) carries a column type the lowering cannot
    /// plot numerically — anything outside int/float/bool (bool reads 1/0) is
    /// a MISSING value at lowering time, drawn as a gap (Phase 2809), so the
    /// series silently draws nothing (Phase 640). Fires
    /// only when the schema is statically known (see FUARAN086) AND the column's
    /// type is decidable there — a `derive` the typer cannot decide (one reading a
    /// param, `now`, or an undeclared column) exists with a data-dependent type, so
    /// it grounds FUARAN086 and says nothing here rather than being guessed at;
    /// a decided one (Fuaran.Compute 0.37.0) is judged by its type. Carries the
    /// node id, the field, and the offending column-type tag.
    | ChartFieldTypeMismatch of nodeId: string * field: string * columnType: string
    /// **FUARAN088 (Error)**. A `Pie` chart carries other than exactly ONE
    /// `YFields` series (Phase 640/638). The pie lowering REFUSES multi-series
    /// geometry rather than silently truncating to the first series, so a
    /// multi-series (or zero-series) pie renders nothing — always an authoring
    /// mistake: plot one share column, or switch kind. Carries the node id and
    /// the series count.
    | ChartPieSeriesShape of nodeId: string * seriesCount: int
    /// **FUARAN168 (Error)**. A `Chart` leaves `YFields` EMPTY over a source
    /// that is not a `Binding.Query` (Phase 2568, WIRE_FORMAT §3.6.29). An empty
    /// list means "every numeric column of the bound rows but `XField`, named by
    /// column" — the shape a stored page's chart takes when its resolver names the
    /// series (the subjects of a trend, the dates of a comparison). Over inline
    /// rows, or any binding the tree feeds itself, the columns are the author's
    /// own and are named by writing them: an empty list there is a chart whose
    /// series nobody stated. Carries the node id and the source's binding case.
    | ChartSeriesUnnamed of nodeId: string * found: string
    /// **FUARAN169 (Error)**. A `Chart` of a kind other than `Heatmap` (Phase 2655) or
    /// `Choropleth` (Phase 3131) declares a `Scale`. The declared colour scale is what
    /// those two fill by; on any other kind no lowering reads it, so the emission
    /// carries a promise nothing keeps. Carries the node id and the kind name.
    | ChartScaleMeaningless of nodeId: string * kind: string
    /// **FUARAN170 (Error)**. A `Heatmap` chart carries other than exactly TWO
    /// `YFields` (Phase 2655): the first is the ROW field (the grid's rows), the
    /// second the VALUE field (the cell colour). Any other count names no grid —
    /// one field has no value, three leave the extra unread. Carries the node id
    /// and the field count.
    | ChartHeatmapFieldShape of nodeId: string * fieldCount: int
    /// **FUARAN171 (Error)**. A `Chart`'s `WithheldField` names a grounded
    /// column whose type is decidable and is not boolean (Phase 2809, D38). A
    /// row is withheld only where that column holds the boolean `true`, so a
    /// text or numeric flag column would never withhold anything — silently, at
    /// exactly the rows a disclosure gate suppressed. Carries the node id, the
    /// field, and the offending column-type tag.
    | ChartWithheldFieldNotBoolean of nodeId: string * field: string * columnType: string
    /// **FUARAN172 (Error)**. A `Chart` declares a mark channel its kind does
    /// not read (Phase 2654, D39): `interval` outside `Bar`/`Line`/`Area`/
    /// `Scatter`, `sizeField`, `pathField` or a `ReferenceLineX` annotation
    /// outside `Scatter`, or `sortBy` on a `Scatter` or a `Heatmap`. The layout
    /// members ride the same refusal (Phase 2843, D86): a `Horizontal`
    /// orientation outside `Bar`, and a `facetField` on a `Pie` or a `Heatmap`.
    /// So do Phase 3127's (D91): a value scale, a curve, markers, names at the
    /// lines' ends, a hole and a bin's end, each where nothing is drawn by it.
    /// No lowering reads the member there, so the emission carries a promise
    /// nothing keeps.
    /// Carries the node id, the channel, the kind and the kinds that read it.
    | ChartChannelKindUnsupported of nodeId: string * channel: string * kind: string * accepts: string
    /// **FUARAN173 (Error)**. A `Chart` declares an `interval` over other than
    /// exactly ONE `YFields` series (Phase 2654, D39): an interval names one low
    /// and one high column, so it belongs to one series; over several it would
    /// be drawn against a series it never named. A derived list (an empty
    /// `YFields`) is refused too, since its series are not known until the rows
    /// arrive. Carries the node id and the series count.
    | ChartIntervalSeriesShape of nodeId: string * seriesCount: int
    /// **FUARAN174 (Error)**. A `Chart` declares `sortBy` on a temporal x axis
    /// (Phase 2654, D39): a temporal axis places each row at its date, so a
    /// declared order would move nothing and say something false. Carries the
    /// node id.
    | ChartSortByTemporal of nodeId: string
    /// **FUARAN175 (Warning)**. A node carries a member its shape does not
    /// declare, read past on decode and kept on re-encode (WIRE_FORMAT §15.8,
    /// Phase 2880; D45). Advisory, never an error: the member is not judged,
    /// rendered or followed here, so a pass says nothing about it, and the
    /// warning is what keeps an author's mistaken member (the Phase 2536 `Text`
    /// field written like the `Text` node) from round-tripping unremarked.
    /// Carries the node id and the member's `$`-rooted path inside the node.
    | KeptMember of nodeId: string * path: string
    /// **FUARAN089 (Warning)**. `Stacked = true` on a `ChartKind` where
    /// stacking is meaningless (`Line` / `Scatter` / `Pie`) — the lowering
    /// ignores the flag (Phase 637), so the emission carries dead intent;
    /// usually a kind switch that forgot the flag. Carries the node id and the
    /// kind name.
    | ChartStackedMeaningless of nodeId: string * kind: string
    /// **FUARAN090 (Warning)**. A `DataGrid` carries `editable: true` but its
    /// `source` is not a direct `Binding.State` (Phase 663) — the FUARAN069
    /// inert-control condition replayed for the grid: the renderer has no
    /// writable slot to commit an edit to (a `Transform` pipeline is not
    /// invertible; `Static` / `Query` rows are host data; `staticRows` are
    /// immutable by definition), so every cell renders read-only and the flag
    /// is dead intent. Fix: source the grid — and every reader that should
    /// track edits, e.g. a chart over the same data — from a shared
    /// `{"$type": "State", "key": …, "default": [rows]}` binding. Carries the
    /// grid node's id.
    | InertEditableGrid of nodeId: string
    /// **FUARAN091 (Error)**. The tree nests nodes deeper than
    /// `WireLimits.MaxDepth` (Phase 781; WIRE_FORMAT §21). Reported ONCE, at the
    /// first node past the limit, carrying that node's id and the limit — the
    /// walk stops descending there, so a single over-deep subtree does not bury
    /// the rest of the report under thousands of identical entries.
    ///
    /// The point of the defect is what it replaces: before the bound, this walk
    /// simply recursed until the process died of a `StackOverflowException`,
    /// which .NET cannot catch, so no defect list of any kind came back.
    | MaxDepthExceeded of nodeId: string * limit: int
    /// **FUARAN152 (Error)**. A `Skeleton` declares a `rows` count outside
    /// `0 … WireLimits.MaxSkeletonRows` (Phase 1666; WIRE_FORMAT §21.9).
    /// Carries the node's id and the offending count.
    ///
    /// `MaxDepthExceeded`'s class at a scalar slot, and it holds BOTH ends of a
    /// range the decoder deliberately holds only one end of. The decoder refuses
    /// an over-ceiling count, because a document naming ten million placeholder
    /// rows is one no host may carry; it does NOT refuse a negative one, because
    /// a negative count is not a resource breach and answering `LIMIT_EXCEEDED`
    /// for it would be the wrong diagnosis. Both are authoring defects, and this
    /// is the authoring surface — so this is where the range is whole.
    ///
    /// The over-ceiling half is worth reporting even though the decoder catches
    /// it, for `MaxDepthExceeded`'s reason: an AUTHORED tree never passes
    /// through a decoder, so the first thing to refuse it would be some other
    /// host on the far side of a round trip, hours later and with no author in
    /// the room.
    | SkeletonRowsOutOfRange of nodeId: string * rows: int
    /// **FUARAN153 (Warning)**. A `Badge` states a severity in WORDS and
    /// contradicts it in TONE: its literal label IS the name of one of the
    /// language's own severity-bearing variants, and its `variant` is a
    /// DIFFERENT severity-bearing variant — a badge reading "Critical" toned
    /// `Success`. The reader is told two incompatible things about the same
    /// datum by the same element, and the tone is what a reader scanning a
    /// dashboard acts on first.
    ///
    /// The first member of the severity/tone coherence family (Phase 1734) —
    /// the pre-emit projection of the comparative harness's
    /// `ToneTracksSeverity` criterion shape. That shape takes its severity→tone
    /// mapping from a task's prompt; this rule takes it from the LANGUAGE,
    /// which is what makes it decidable here at all: a pre-emit validator never
    /// sees a prompt, so a promoted rule may only read what the tree and the
    /// closed wire vocabulary already carry.
    ///
    /// **The narrowing is the design, not a gap** (FUARAN102's rule: few false
    /// positives beats coverage, because a Warning that is occasionally wrong
    /// gets suppressed and a suppressed rule protects nothing). Three
    /// deliberate limits:
    ///
    /// - The label must be a severity tone's own NAME, compared trimmed and
    ///   case-insensitively against the closed `ToneVariant` vocabulary. No
    ///   synonym list — "Error", "Failed", "OK" are English, and judging them
    ///   would make the rule an opinion about prose rather than a reading of
    ///   the wire vocabulary.
    /// - BOTH sides must name a severity. `Neutral` and `Brand` carry no
    ///   severity claim, so a "Critical" badge toned `Neutral` is a monochrome
    ///   design decision and is left alone; only a disagreement between two
    ///   severity claims is a contradiction.
    /// - Only a `TextSource.Literal` label is read. A `Bound` or `I18n` label
    ///   is not known until runtime, and a query that cannot be answered
    ///   returns no match rather than a guess.
    ///
    /// Carries the node's id, the literal label, and the declared variant.
    | BadgeToneContradictsLabel of nodeId: string * label: string * variant: string
    /// **FUARAN154 (Warning)**. FUARAN153's class at a grid column: a
    /// `TonedPill` cell maps a field VALUE that names one of the language's own
    /// severity-bearing tones to a DIFFERENT severity-bearing tone — a column
    /// that paints the row reading "Critical" in the `Success` tone.
    ///
    /// The second member of the same family, and it is a separate code rather
    /// than a second case of FUARAN153 because the evidence is a different
    /// shape: FUARAN153 reads one node's own two slots, this reads an entry of
    /// a declared value→tone map, so the two findings name different things and
    /// a reader suppressing one should not lose the other.
    ///
    /// The same three narrowings apply, read at the map: the KEY must be a
    /// severity-bearing `ToneVariant`'s own name (trimmed, case-insensitive),
    /// the mapped tone must be a different severity-bearing one, and a key that
    /// names no severity is left alone — which is every ordinary domain value
    /// ("Baking", "In transit"), so the rule is silent on the common case by
    /// construction. The column's `default` tone is deliberately NOT judged: it
    /// is the fallback for values the map does not name, so it makes no
    /// severity claim about any particular value.
    ///
    /// Carries the grid node's id, the map key, and the tone it maps to.
    | PillToneContradictsValue of nodeId: string * value: string * tone: string
    /// **FUARAN155 (Error)**. A `Binding.Format` whose `Format.DateTime` declares
    /// NEITHER `dateStyle` nor `timeStyle` (Phase 1810). Both halves of the
    /// platform formatter's style pair are optional on the wire so that a time
    /// of day can be displayed alone (`timeStyle` only) beside the date-only
    /// and date-time shapes — which leaves a fourth shape, neither present,
    /// that is structurally legal and says nothing about what portion of the
    /// instant the reader is shown. It is an Error rather than a Warning
    /// because there is no rendering it could mean: every host would have to
    /// invent one, and five hosts inventing five is the drift the closed
    /// vocabulary exists to prevent. Refused here rather than at decode
    /// because the rule is semantic, and a decode refusal would report it as
    /// a shape error on a document whose shape is fine.
    ///
    /// Carries the reading node's id.
    | UnstyledDateFormat of nodeId: string
    /// **FUARAN156 (Error)**. A node's author-declared `fallback` (Phase 1812)
    /// carries, somewhere in its subtree, a node of the very KIND it stands in
    /// for. The fallback exists for a reader BEHIND that kind — one that
    /// decodes the node as a transport-only `Unknown` (WIRE_FORMAT §15.3) —
    /// so a fallback that needs the same kind is one that reader cannot show
    /// either: it is no fallback. This is the reference host's computable half
    /// of §3.1's profile rule ("a fallback is readable at a profile strictly
    /// lower than the node's own"): the vocabulary carries no per-kind
    /// profile table, so the kind the node itself introduces is the one kind
    /// the rule can name, and it is exactly the kind the behind reader is
    /// known to lack. An Error, because the shape is a promise the document
    /// cannot keep, and a Warning would ship it.
    ///
    /// Carries the declaring node's id and the repeated wire kind.
    | FallbackRepeatsKind of nodeId: string * kind: string
    /// **FUARAN157 (Error)**. A `fallback` nested inside a `fallback` (Phase
    /// 1812). A behind reader lifts ONE level: the fallback of the node it
    /// cannot read. A fallback's own fallback is never consulted — the reader
    /// that reached the outer one can read every kind in it (FUARAN156), so the
    /// inner one has no reader — and admitting it would make the depth a
    /// fallback can hide unbounded. Refused pre-emit rather than at decode
    /// because the shape is structurally legal and the rule is semantic.
    ///
    /// Carries the declaring node's id and the id of the nested node that
    /// carries the inner fallback.
    | NestedFallback of nodeId: string * innerId: string
    /// **FUARAN158 (Error)**. The tree carries more nodes than the host's
    /// declared `HostLimits.MaxNodes` (Phase 1817). Raised only under
    /// `validateWithLimits` / `validateWithMeter`; a host that declares no
    /// limits never sees it.
    ///
    /// Carries the first node past the budget (depth-first pre-order), the
    /// limit, the tree's walked node count, and the declaration's identity.
    | HostNodeCountExceeded of nodeId: string * limit: int * measured: int * limits: string
    /// **FUARAN159 (Error)**. The tree nests deeper than the host's declared
    /// `HostLimits.MaxDepth` (Phase 1817; the root is level 1). Distinct from
    /// FUARAN091, which is the WIRE limit every host shares; this is one host's
    /// narrower budget, and a tree past it is still a valid document.
    ///
    /// Carries the first node below the limit, the limit, the deepest level
    /// walked, and the declaration's identity.
    | HostDepthExceeded of nodeId: string * limit: int * measured: int * limits: string
    /// **FUARAN160 (Error)**. A container holds more direct children than the
    /// host's declared `HostLimits.MaxChildren` (Phase 1817). One finding per
    /// offending container.
    ///
    /// Carries the container's id, the limit, its child count, and the
    /// declaration's identity.
    | HostChildrenExceeded of nodeId: string * limit: int * measured: int * limits: string
    /// **FUARAN161 (Error)**. A `DataGrid` carries more INLINE rows (its
    /// `staticRows`, or a `Binding.Static` source) than the host's declared
    /// `HostLimits.MaxGridRows` (Phase 1817). A bound source is the host's to
    /// page and is not judged. One finding per offending grid.
    ///
    /// Carries the grid's id, the limit, its inline row count, and the
    /// declaration's identity.
    | HostGridRowsExceeded of nodeId: string * limit: int * measured: int * limits: string
    /// **FUARAN162 (Error)**. The tree's canonical JSON encoding is larger than
    /// the host's declared `HostLimits.MaxSerializedBytes` (Phase 1817). The
    /// payload is the whole tree, so the node named is the root.
    ///
    /// Carries the root's id, the limit, the encoded size in UTF-8 bytes, and
    /// the declaration's identity.
    | HostPayloadBytesExceeded of nodeId: string * limit: int * measured: int * limits: string
    /// **FUARAN092 (Warning)**. A `Link` declares `protection: "email"` on an
    /// href that is statically known NOT to be a `mailto:` (Phase 812). The
    /// Email protection strategy only has meaning over a mailto address — on
    /// anything else the renderers fall through to the ordinary anchor, so the
    /// flag is dead intent. Only statically-decidable hrefs are flagged
    /// (`Binding.Static`); a bound href that resolves at runtime is left
    /// alone. Carries the link node's id.
    | ProtectedNonMailtoLink of nodeId: string
    /// **FUARAN093 (Error)**. A `DataGrid` declares `pageSize` without a
    /// `pageStateKey` (Phase 862). A page size names how large a page is; with
    /// no key carrying the page POSITION there is no page to be on, so the grid
    /// renders every row and the declaration is inert. This is the residual
    /// authored form of the fake-affordance class the grid-behaviour charter
    /// names — the class is otherwise structural (the pager is renderer-owned,
    /// so it cannot be wired to nothing). Fix: add `pageStateKey`. Carries the
    /// grid node's id.
    | PageSizeWithoutPageKey of nodeId: string
    /// **FUARAN096 (Warning)**. A `DataGrid` declares `pageStateKey` +
    /// `pageSize` AND sources itself from a `Query` whose `dependsOn` names
    /// that same key (Phase 862). The host already returns the page, so a
    /// client-side slice on top would page the page — showing `pageSize` rows
    /// of an already-`pageSize`-row result and losing the rest. The renderer
    /// resolves this correctly (source shape decides who slices), so this is a
    /// caution rather than a break: it is reported because the shape is almost
    /// always a mis-wiring, and because the author cannot see which of the two
    /// mechanisms won by reading the tree. Carries the grid node's id and the
    /// key.
    | DoublePagedGrid of nodeId: string * pageStateKey: string
    /// **FUARAN094 (Error)**. A bound grid's sort declaration cannot be
    /// honoured (Phase 861). Three shapes, one code, because they are one
    /// defect from the author's side — a sort that will not happen:
    ///
    ///  - a column declares `sortable: true` under a grid naming no
    ///    `sortStateKey`, i.e. it tries to WIDEN a behaviour the grid never
    ///    turned on (the charter's narrowing rule refuses this direction);
    ///  - a column declares `sortable: true` with no `field`, so nothing
    ///    identifies the row property to order by;
    ///  - `defaultSort` names a column index outside the column set, or one
    ///    the grid cannot sort.
    ///
    /// Carries the grid node's id and a typed reason, so the message names the
    /// specific shape rather than the family.
    | UnhonourableSort of nodeId: string * reason: SortDefect
    /// **FUARAN095 (Error)**. A column is declared editable but has no
    /// reachable destination (Phase 863) — the decoded-and-inert shape census
    /// row #27 describes. Two shapes:
    ///
    ///  - a column declares `editable: true` under a grid whose own `editable`
    ///    is false or absent: the widening direction the narrowing rule
    ///    refuses, the write-side twin of FUARAN094's first shape;
    ///  - the grid is editable and a column is editable, but nothing names
    ///    where the edit goes: no `editStateKey`, and a `source` that is not a
    ///    direct `Binding.State` for the 663 write-back to land in.
    ///
    /// The second is deliberately NARROWER than FUARAN090, which warns about
    /// the same source shape at grid level. Where a column has explicitly
    /// declared itself editable the author has said something specific that
    /// cannot happen, so it is an Error rather than an advisory.
    | UneditableColumnDeclared of nodeId: string * columnLabel: string * reason: EditDefect
    /// **FUARAN097 (Error)**. A chart declares a TEMPORAL x-axis
    /// (`ChartSpec.XScale = Temporal`, Phase 882) over an x column whose
    /// statically-known type is not a date (`date` / `timestamp`) — the
    /// declaration cannot be honoured, so every row's x would read as the epoch
    /// and the chart would draw every point stacked on one date.
    ///
    /// The rule exists because the temporal axis is DECLARED rather than
    /// inferred, and a declaration the data contradicts is exactly what a
    /// grounded validator is for: the alternative postures were silent coercion
    /// (a flat wrong picture) and inference from the cell strings (a guess
    /// dressed as a rule). Fires only where the schema is statically known —
    /// FUARAN086's window, which since Phase 1486 is the schema the source
    /// PRODUCES under its whole pipeline rather than only the empty one — so an
    /// unknowable source passes ungrounded per the fuaran-core#90 rule: refuse
    /// only what is PROVABLY wrong.
    /// Carries the chart node's id, the x field, and the offending column-type
    /// tag.
    | ChartTemporalXNotDate of nodeId: string * field: string * columnType: string
    /// **FUARAN098 (Warning)**. An `Action.SetState` writes a state key that
    /// NOTHING in the tree reads (Phase 932) — the general form of the fake
    /// affordance [Phase 866](../../roadmap/phases/866-affordance-to-op-charter.md)
    /// chartered and [Phase 860](../../roadmap/phases/860-grid-behaviour-vocabulary-charter.md)
    /// deferred to it: a gesture the user can perform that changes nothing they
    /// can see. 866's property is that a declared affordance is real iff the node
    /// hosting the gesture also consumes its effect, or names in its own payload
    /// the slot that does; this is the residual authored shape, the tiers above
    /// and below it being structural and unenforceable respectively.
    ///
    /// **WARNING rather than Error, and that is load-bearing.** A key may
    /// legitimately be written for a HOST to read, and the validator cannot see
    /// the host. An Error would make a legal composition unshippable; a Warning
    /// that is occasionally wrong is useful, whereas an Error that is
    /// occasionally wrong gets suppressed, and a suppressed rule protects
    /// nothing. For the same reason the rule stands down entirely on a tree
    /// holding an OPAQUE reader (`Binding.Computed`, `NodeKind.Custom`), where
    /// the absence of a read proves nothing. Host-reserved keys are exempt via
    /// the Phase 782 prefix — such a write is REFUSED at dispatch, so its defect
    /// is that it is unaddressable, not that it is unread.
    ///
    /// Carries the writing node's id and the key. What counts as a READ is
    /// enumerated on `BindingWalk.StateKeyFacts`, not left to the reader.
    | SetStateNoReader of nodeId: string * key: string
    /// **FUARAN149 (Warning)**. The host-reserved State namespace, seen from the
    /// authoring side (Phase 1550). Two shapes under one code, on the FUARAN147
    /// precedent, because they are two readings of one namespace rather than two
    /// rules: `declared = true` is a write to a slot the host has closed,
    /// `declared = false` is a write to a slot it may have meant to close and
    /// has not.
    ///
    /// **`declared = true` — the tree writes a key the host DECLARED reserved.**
    /// Provably wrong and free of false positives: `Render.treeStateWriteOutcome`
    /// refuses that write on every path, so the gesture runs and nothing
    /// happens. Reporting it here moves the discovery from render time to build
    /// time. `host.`-prefixed keys are in scope too — the prefix has been
    /// refused since Phase 782 and was equally silent at authoring time.
    ///
    /// **`declared = false` — an UNDECLARED PRE-CONVENTION key.** The tree
    /// writes a key that is not reserved and that nothing in the tree reads,
    /// which is the shape a host-owned legacy slot has when a tree can reach it.
    /// Before Phase 1550 the only remedy was to rename the slot under `host.`,
    /// so `SECURITY.md` could say only that such a key "keeps its exposure until
    /// it is renamed, and nothing detects one". The declared list is the remedy
    /// and this is the detection.
    ///
    /// **Shape 2 fires only where the host has declared a reserved key OUTSIDE
    /// the prefix**, i.e. where it has adopted the list for exactly this
    /// purpose. That gate is what keeps the rule honest rather than a guess: the
    /// validator cannot know which unprefixed keys a host owns, so it says
    /// nothing at all unless the host has demonstrated that it has such slots
    /// and is closing them. Every tree that passes today passes unchanged,
    /// because the declaration is empty in every process that has not opted in.
    ///
    /// The consequence worth naming: shape 2's population is FUARAN098's, so an
    /// adopting host with pre-convention slots sees both on one write. That is
    /// deliberate — they say different things about it (a gesture that changes
    /// nothing the reader can see, versus a host slot a rendered tree can
    /// reach), and suppressing either would answer one question by deleting the
    /// other.
    ///
    /// Carries the writing node's id, the key, and which shape it is.
    | ReservedStateKeyWrite of nodeId: string * key: string * declared: bool
    /// **FUARAN102 (Warning)**. A labelled datum names the CURRENT instant in
    /// its own words — "today", "last updated", "current date" — and states a
    /// hardcoded ISO-8601 calendar date beside it, where the host-furnished
    /// `Binding.Now` is what the author meant. A candidate finding: the tree
    /// renders a date that was true when it was written and is wrong from the
    /// next day onward, silently, with nothing to notice it.
    ///
    /// **The heuristic is deliberately narrow, and the narrowing is the
    /// design.** It requires BOTH halves on one node — a present-tense cue AND
    /// a bare date literal — because either alone is ordinary: a historical
    /// date carries no cue ("Founded 1994-03-02"), and a cue with no date is
    /// prose. That pairing is also what makes the "obviously-historical"
    /// distinction without consulting a clock, which is the point: the
    /// validator is pure and Fable-portable, and a rule whose verdict changed
    /// with the calendar would pass in CI today and fail in CI next quarter for
    /// no reason a reader could reconstruct. Few false positives beats
    /// coverage; a Warning that is occasionally wrong gets suppressed, and a
    /// suppressed rule protects nothing.
    ///
    /// Scoped to the "one labelled datum" kinds — `Fact`, `Metric`, `Badge`,
    /// `Callout`, `Heading`, `LabelValueRow`. `Markdown` and `List` are
    /// deliberately OUT: long-form prose is exactly where a legitimately
    /// historical date sits next to a present-tense sentence.
    ///
    /// Carries the node id and the literal that holds the date.
    | DateLiteralWhereNowPlausible of nodeId: string * literal: string
    /// **FUARAN103 (Warning)**. A `NodeKind.Switch` selects its branch on a
    /// state key that NOTHING in the tree can write (Phase 768) — the read-side
    /// twin of FUARAN098's fake affordance, and the shape every emission in
    /// this rule's source cluster had: a `Switch` correctly expressing "show a
    /// different branch when X changes", wired to an X no emittable surface
    /// could ever set, so one branch renders forever.
    ///
    /// Distinct from FUARAN083, which catches the EMPTY key — a malformed
    /// selector rather than an unreachable one.
    ///
    /// **WARNING, and it stands down under any opaque writer.** A host may
    /// write the key directly, and the validator cannot see the host; more
    /// sharply, any closure in the tree — a control's `onChange`, a grid's
    /// button cell, an `Action.Dispatch` — produces an arbitrary action at
    /// dispatch time and may write anything. `BindingWalk.StateKeyFacts`
    /// enumerates both the write surfaces counted and the opacity that silences
    /// the rule, so neither is left to the reader. Host-reserved keys (the
    /// Phase 782 prefix) are exempt: those are the host's to write by
    /// definition.
    ///
    /// **A LIVE `autoAdvanceMs` is a writer, and since Phase 1646 the walk says
    /// so.** Phase 1122's timed advance ticks and writes the switch's own index
    /// key, so a timer-only carousel — the shape the feature exists for — has a
    /// writer even though no gesture in the tree does. Until that was taught,
    /// this rule reported exactly that shape, and it could not cross the
    /// pre-emit gate without two dot controls added purely to ground the key.
    /// The condition is FUARAN128's own (a state-key selector and at least two
    /// cases), so a declaration that CANNOT advance grounds nothing and is
    /// reported by FUARAN128 instead.
    ///
    /// Carries the switch node's id and the key.
    | SwitchKeyNoWriter of nodeId: string * key: string
    /// **FUARAN105 (Warning)**. A `Binding.Transform` whose SOURCE is a
    /// `Binding.State` carrying no `defaultValue`, on a key nothing in the tree
    /// writes (Phase 865) — the silent zero. The Transform's initial snapshot
    /// table is derived from the source binding's own carried default, so a
    /// default-less source decodes to `TransformLive.emptySource`; with no
    /// writer the channel never changes, so a `groupBy`/`count` pipeline over it
    /// renders a plausible, permanent, wrong answer with nothing red anywhere.
    ///
    /// **A SIBLING reader's default IS a rescuer since Phase 1075, and the
    /// reversal is the point of that phase rather than a loosening of this
    /// rule.** Until the seeding rule landed, `Binding.State`'s `defaultValue`
    /// was a PER-READER FALLBACK: nothing wrote it into the store, so a grid
    /// declaring `State("rows", Some rows)` beside a badge reading
    /// `State("rows", None)` left the badge resolving from an unwritten slot,
    /// and this rule had to key on the Transform's OWN source or be silent on
    /// precisely the pair the charter was written about. Under seeding the
    /// grid's declaration seeds the slot, the badge reads it, and the rule
    /// widens to the charter §6 wording it was always meant to have: it fires
    /// where NO reader in the tree seeds the key and nothing writes it.
    /// Standing down on a sibling seed is now correct where it would have been
    /// wrong before; the go-red test that pinned the old reading pins the new
    /// one.
    ///
    /// **WARNING, and it stands down under any opaque writer**, for the same
    /// reason FUARAN103 does: a closure produces an arbitrary action at dispatch
    /// time and may write anything, and a host may populate the key directly.
    /// Host-reserved keys (the Phase 782 prefix) are exempt — the host's to
    /// write by definition.
    ///
    /// Carries the reading node's id and the key.
    | TransformSourceInert of nodeId: string * key: string
    /// **FUARAN106 (Error)**. Two `Binding.State` readers of ONE key declare
    /// DIFFERENT `defaultValue`s (Phase 1075) — the conflicting-seed defect the
    /// shared-data-source charter §3.4(1) named as the first rule the seeding
    /// semantics needs.
    ///
    /// Before seeding this was legal and harmless: each reader resolved its own
    /// fallback, and two disagreeing defaults simply meant two nodes showing
    /// two things. Under seeding there is ONE slot and the declarations are
    /// claims about it, so a disagreement is a fact about the document that
    /// cannot be resolved from the document. The renderer still has to render:
    /// it takes the FIRST declaration in walk order, which is deterministic and
    /// host-independent, and this rule is what stops that determinism from
    /// being a silent coin-toss the author never sees.
    ///
    /// **ERROR, where its two Phase-1075 siblings are Warnings, on the
    /// fuaran-core#90 rule.** Both declarations are in the tree; neither is a
    /// claim about a host the walk cannot see. The disagreement is decidable on
    /// the evidence the walk already holds — the same argument FUARAN099 makes
    /// for its own Error grade.
    ///
    /// **Two spellings of one table are NOT a disagreement.** A grid carries
    /// rows row-major and a Transform's live source carries the same data
    /// canonically columnar; comparing the raw values would call that a
    /// conflict and refuse the most idiomatic shape the pack teaches. Both
    /// sides are therefore normalised through the same transpose + columnar
    /// decode the decode-time snapshot uses before they are compared
    /// (`BindingWalk.seedFingerprint`).
    ///
    /// **What is NOT claimed.** The comparison is structural equality over the
    /// normalised form. A seed whose value is a LAZILY constructed sequence
    /// has no structural identity in .NET, so two such seeds carrying equal
    /// content compare unequal and are reported. That cannot arise on the wire
    /// — a decoded row feed is a materialised list and a decoded scalar is a
    /// primitive — so it is reachable only from a hand-authored tree that
    /// builds one default twice, where the report is at worst premature
    /// rather than wrong.
    ///
    /// One finding at EACH later declaration that disagrees with the first
    /// (WIRE_FORMAT §27.8.2): each is a declaration the renderer discards, and
    /// one that agrees with the first changes nothing. Carries the key, the
    /// first declaring node id and the id of the later one it is raised at.
    | ConflictingStateSeeds of key: string * firstNodeId: string * secondNodeId: string
    /// **FUARAN107 (Warning)**. Two nodes carry STRUCTURALLY IDENTICAL inline
    /// tables (Phase 1075) — the two-inline-copies lint the shared-data-source
    /// charter asks for, and the rule that would have caught the emission the
    /// charter was written about: a `DataGrid` carrying its rows inline beside
    /// a `Badge` whose `Transform` carries its own separate copy of the same
    /// rows, with nothing anywhere saying the two are meant to be one table.
    ///
    /// **It is a Phase-1075 rule and not an older one because the REMEDY is
    /// what seeding creates.** Before the seeding rule the advice would have
    /// been to collapse the copies onto one declared name, and no such
    /// declaration existed — the Warning would have named a defect and pointed
    /// at nothing. Under seeding, one reader declares `defaultValue` on a state
    /// key and every other reader — a grid's `source`, a `Transform`'s live
    /// source — points at the key.
    ///
    /// **"Seedable" is read as re-expressible, and the widening is recorded
    /// rather than assumed.** Charter §6 words the row "where one is
    /// seedable". Every slot this rule collects from — a grid's or chart's
    /// `source`, a `Transform`'s source — can carry a `Binding.State`, so the
    /// qualifier selects nothing, and reading it narrowly would silence the
    /// rule on the sighted emission (whose grid carries a `Static` value).
    ///
    /// **Two readers of the SAME key are the shape this rule wants, not a
    /// defect.** A grid and a Transform both declaring the same rows under one
    /// key is sound, agrees under FUARAN106, and is what the pack teaches
    /// today; it is excluded rather than reported.
    ///
    /// **WARNING, because "identical" is not "meant to be one".** Two panels
    /// legitimately showing the same small reference table is unusual, not
    /// wrong, and the fuaran-core#90 rule refuses only what is provably wrong.
    /// Empty tables are excluded — an empty live source is what every
    /// unpopulated Transform decodes to, and pairing them would fire on trees
    /// carrying no inline data at all.
    ///
    /// One finding at EACH later copy (WIRE_FORMAT §27.8.2), naming the first
    /// earlier copy of the same table: never one per pair. Carries the earlier
    /// node id, the id of the later copy it is raised at, and the state key of
    /// the seedable copy when one of them has one.
    | DuplicateInlineTable of firstNodeId: string * secondNodeId: string * seedKey: string option
    /// **FUARAN099 (Error)**. A `FieldRule.compare` reads a `State` key that no
    /// field in the enclosing form owns and nothing in the tree writes (Phase
    /// 864) — the predicate can never be satisfied or unsatisfied, only absent,
    /// so the field it guards is unconstrained while reading as constrained.
    ///
    /// **ERROR, where its two siblings are Warnings, and the asymmetry is the
    /// fuaran-core#90 rule rather than an inconsistency.** A dangling state key
    /// is decidable from the tree ALONE: the form's own fields are in hand, the
    /// tree's writers are in hand, and a cross-field predicate that names
    /// neither is wrong on the evidence the walk already holds. The other two
    /// rules turn on what a HOST might honour, which the walk cannot see.
    ///
    /// It still stands down under an opaque writer, for the same reason
    /// FUARAN103 does: any closure in the tree produces an arbitrary action at
    /// dispatch time, so "nothing writes this key" stops being provable.
    /// Host-reserved keys (the Phase 782 prefix) are exempt — the host's to
    /// write by definition.
    ///
    /// Carries the form node's id, the field declaring the rule, and the key.
    | CompareKeyUnreachable of nodeId: string * fieldId: string * key: string
    /// **FUARAN100 (Warning)**. A `FieldRule` slot the field's control cannot
    /// honour (Phase 864) — a `pattern` on a `Checkbox`, a `format` on a
    /// `TextArea`. Dead intent: the author declared a constraint, the tree
    /// carries it, and no renderer has anywhere to put it.
    ///
    /// **WARNING rather than Error**, because the projection is the host's:
    /// a native surface may honour a length bound on a control an HTML renderer
    /// cannot, and refusing the tree outright would decide that for every host.
    ///
    /// Carries the form node's id, the field id, the slot, and the control name.
    | RuleSlotUnhonourable of nodeId: string * fieldId: string * slot: RuleSlot * control: string
    /// **FUARAN101 (Warning)**. A `FieldRule.compare` against a LITERAL that
    /// duplicates a bound the control already carries (Phase 864) — a `gte`
    /// against a static number on a `RangedNumber` that already declares `min`.
    /// Two sources for one bound, free to disagree, and nothing decides which
    /// wins.
    ///
    /// This is the enforcement half of the charter's reuse rule — the rule slot
    /// never duplicates a bound the control already holds — and the reason
    /// `compare` is not itself a duplicate is that its operand is a `Binding`
    /// where the control's bound is a literal. A `Binding.Static` in the slot is
    /// still LEGAL; it is precisely the shape that collapses that distinction,
    /// which is why it warns rather than being refused at decode.
    ///
    /// Carries the form node's id, the field id, and the duplicated bound.
    | CompareDuplicatesBound of nodeId: string * fieldId: string * bound: string

    /// **FUARAN108 (Error)**. A `Media` node whose `Label` resolves to nothing —
    /// an empty `Literal`, which is what `Defaults.media` carries so that the
    /// record can be constructed at all (Phase 1076).
    ///
    /// This is `ImageSpec.Alt`'s a11y floor WITHOUT the decorative escape, and
    /// the absence of that escape is the whole of the rule. An image can
    /// honestly declare `alt=""`: a spacer, a rule, a background texture adds
    /// nothing a screen-reader user needs, and the empty string is the way to
    /// say so. A media element is a TRANSPORT — a control a user can focus,
    /// play, pause and seek — so it is never decorative, and an unnamed one is
    /// announced as "video" or "audio" and nothing else. The reader is told a
    /// player exists and given no way to learn what it plays.
    ///
    /// Error rather than Warning because there is no legitimate shape it
    /// refuses. Every other reading of an empty label is a defect: an author
    /// who took `Defaults.media` and filled the source but not the name, an
    /// emitter that dropped a slot, a translation key that resolved to the
    /// empty string. A Warning would be advice about a document that cannot be
    /// used, which is what the pre-emit gate exists to stop.
    ///
    /// Carries the node's id.
    | MediaWithoutLabel of nodeId: string

    /// **FUARAN113 (Error)**. A `Media` node carrying a text track whose `Label`
    /// resolves to nothing - an empty or whitespace `Literal` (Phase 1110).
    ///
    /// FUARAN108's argument, one level down, and it survives the descent for a
    /// reason worth stating rather than assuming. A track's label is not
    /// decoration and not a caption: it is the ENTRY a user agent puts in its
    /// track menu, and it is the only thing distinguishing one track from
    /// another there. An unlabelled track is offered as its kind alone, so a
    /// reader choosing between two captions tracks - the ordinary case the
    /// moment a recording has a verbose and a plain cut - is shown two identical
    /// choices and given nothing to choose on.
    ///
    /// Error rather than Warning for FUARAN108's reason too: there is no
    /// legitimate shape it refuses. A track exists to be selected, so a track
    /// nobody can select is a defect under every reading - the wire already
    /// makes `label` required, and this rule catches the value that satisfies
    /// the requirement while meaning nothing.
    ///
    /// Only a LITERAL is judged. A `Bound` or `I18n` label resolves at render
    /// time from data this walk cannot see, so calling it empty would be a
    /// guess; the same restraint FUARAN108 shows one level up.
    ///
    /// **What this rule deliberately does NOT do, assessed and recorded per the
    /// phase's own instruction: it does not require a captions track on a
    /// `Video`.** The case for requiring one is strong in the abstract - WCAG
    /// 1.2.2 asks for captions on prerecorded video, and most video that reaches
    /// a reader is speech. The case against is that this validator cannot tell
    /// the difference between a lecture recording and a decorative silent loop
    /// behind a hero panel, and a rule that fires on the second is one authors
    /// learn to switch off - which costs the estate the rule on the first. There
    /// is nothing in the wire that distinguishes them: `loop` and `autoplay`
    /// hint at a decorative shape and are neither necessary nor sufficient for
    /// it. So the obligation stays where it can be stated truthfully - the
    /// spec's normative prose and an author's own gate - rather than being
    /// guessed at here. If a later phase adds a slot that DOES declare the
    /// distinction (a "decorative" or "silent" declaration, the `Image` alt
    /// precedent), the rule becomes decidable and should be revisited then.
    ///
    /// Carries the node's id and the track's index in the authored list, because
    /// "one of this node's tracks is unlabelled" is not an actionable message on
    /// a node with four of them.
    | TrackWithoutLabel of nodeId: string * trackIndex: int

    /// **FUARAN115 (Error)**. An `Embed` node whose `Title` resolves to nothing
    /// — an empty or whitespace `Literal` (Phase 1111).
    ///
    /// FUARAN108's argument on the kind next door, and it transfers exactly. A
    /// frame is not a picture: it is a focus container a reader tabs INTO, and
    /// one with no accessible name is announced as "frame" and nothing more, so
    /// a reader arriving in it is told that a frame exists and nothing about
    /// what is inside. There is no decorative embed, because there is no such
    /// thing as a decorative browsing context.
    ///
    /// Error rather than Warning for FUARAN108's reason: there is no legitimate
    /// shape it refuses. The wire already makes `title` required; this rule
    /// catches the value that satisfies the requirement while meaning nothing —
    /// which is exactly what `Defaults.embed` produces for an author who filled
    /// the source and forgot the name.
    ///
    /// Only a LITERAL is judged, on FUARAN108's restraint: a `Bound` or `I18n`
    /// title resolves at render time from data this walk cannot see.
    ///
    /// Carries the node's id.
    | EmbedWithoutTitle of nodeId: string

    /// **FUARAN116 (Warning)**. An `Embed` declaring BOTH `AllowScripts` and
    /// `AllowSameOrigin` (Phase 1111).
    ///
    /// The pair is the documented sandbox escape: a framed document holding its
    /// own origin AND script can reach the frame ELEMENT that frames it when
    /// that element is same-origin, and remove the `sandbox` attribute — after
    /// which a reload runs it unsandboxed. Every mediation this kind offers is
    /// then a mediation the framed document controls.
    ///
    /// **Warning, not Error, and the phase asked for the assessment either
    /// way.** The pair is also what every real cross-origin embed needs: a video
    /// player, a map and an embedded form each want script and their provider's
    /// own storage, and against a CROSS-origin frame the escape does not apply,
    /// because the framed document cannot reach an element in a document it has
    /// no access to. So an Error would refuse the ordinary case in order to
    /// catch the dangerous one, and a rule that refuses the ordinary case is one
    /// authors switch off — which costs the estate the rule on the case that
    /// mattered. What decides it is the origin relationship, and this walk
    /// cannot see it: `Src` is frequently a binding, and even a literal URL says
    /// nothing about the origin of the page that will frame it.
    ///
    /// **What this rule deliberately is NOT is an "all permissions" rule**,
    /// which is the shape the phase sketched. Two reasons, both decisive. The
    /// cardinality of "all" is an artefact of how many cases this enum happens
    /// to have, so the rule would change meaning every time a permission is
    /// admitted, without anybody deciding that it should. And it would MISS the
    /// two-case document that carries the actual hazard while firing on a
    /// four-case document that added fullscreen, which is inert. The named pair
    /// is the hazard; naming it is what makes the warning worth reading.
    ///
    /// Carries the node's id.
    | EmbedSandboxWeakened of nodeId: string

    /// **FUARAN118 (Warning)**. A node declaring `tooltip` whose hint resolves
    /// to nothing — an empty or whitespace `Literal` (Phase 1112).
    ///
    /// FUARAN111's argument, at the trait next door. A declared hint that says
    /// nothing is worse than no hint: the renderers emit no hint element for it
    /// (an empty box revealed on hover is not a thing to ship), so the author
    /// sees markup that silently did not appear, and the `aria-describedby` the
    /// declaration seemed to promise is not there either. Nothing anywhere else
    /// would ever say so — the whole failure is invisible from both sides,
    /// which is the accessibility family's founding reason for existing.
    ///
    /// **Warning, not Error, and the difference from FUARAN115 is the point.**
    /// An `Embed` with no title is refused because a frame with no name cannot
    /// be identified at all; a node with no hint is a node with no hint, which
    /// is the ordinary state of almost every node in every tree. What is wrong
    /// here is the DECLARATION, and the remedy is to write the sentence or drop
    /// the slot — neither of which is a refusal-grade defect in the document.
    ///
    /// Only a LITERAL is judged, on the family's standing restraint: a `Bound`
    /// or `I18n` hint resolves at render time from data this walk cannot see.
    ///
    /// Carries the node's id.
    | EmptyTooltipDeclaration of nodeId: string

    /// **FUARAN119 (Warning)**. A node carrying a `tooltip` while declaring
    /// `accessibility.hidden = true` (Phase 1112).
    ///
    /// `aria-hidden` removes the element and its whole subtree from the
    /// accessibility tree, so the hint's `aria-describedby` resolves to nothing
    /// a screen reader will ever read, and the hint element is hidden with it.
    /// What is left is a hover affordance for sighted pointer users on a node
    /// the author has declared is not part of the interface — which is either a
    /// hint nobody was meant to get, or a `hidden` nobody meant to set. Both
    /// readings are worth a line.
    ///
    /// **Warning, not Error.** A decorative node with a debugging hint is a
    /// legitimate shape, and this walk cannot tell it from the mistake. It is
    /// also frequently TRANSIENT — `hidden` is a `Binding<bool>`, so the same
    /// node is hidden in one state and shown in the next — which is exactly why
    /// only a `Binding.Static true` is judged: a bound `hidden` says nothing
    /// about the state the hint will be read in, and refusing it would fire on
    /// every node that is conditionally hidden, forever.
    ///
    /// Carries the node's id.
    | TooltipOnHiddenNode of nodeId: string

    /// **FUARAN120 (Warning)**. A `FormFieldKind.Combobox` whose option source
    /// is a STATIC and EMPTY list (Phase 1113) — nothing to suggest, and no
    /// dynamic source that could later supply anything.
    ///
    /// A typeahead over nothing is not a broken document; it is a control that
    /// renders, accepts focus, opens no listbox and can never complete. With
    /// `allowFreeText = true` it degrades to a plain text input the author did
    /// not ask for; with `allowFreeText = false` it is a control from which NO
    /// value is admissible, which is a field the reader cannot fill by any
    /// route. Neither reading is reported by anything else — the bytes are
    /// valid, every host renders them, and the emitter is told nothing.
    ///
    /// **Only a `Static` source is judged, on the family's standing restraint.**
    /// A `Query` / `State` / `Filter` / `Transform` source is exactly the
    /// asynchronous suggestion feed this control exists for, and it is empty at
    /// authoring time by construction. Judging it would fire on the shape the
    /// phase was built to enable, which is how a rule becomes one authors
    /// switch off.
    ///
    /// **Warning, not Error.** An empty static list is a legitimate transitional
    /// state — a form assembled before its options are known, a chip whose set
    /// is filled by a later edit — and refusing it would make an ordinary
    /// authoring step impossible. What is wrong is that nothing else would say
    /// so.
    ///
    /// Carries the node's id and the field / filter name.
    | ComboboxWithoutOptions of nodeId: string * fieldId: string

    /// **FUARAN132 (Warning)**. A `FormFieldKind.Rating` whose STATIC value lies
    /// outside its own scale — below `0` or above `max` (Phase 1130).
    ///
    /// This is the AUTHORING half of a rule the decoder deliberately does not
    /// hold. Decode refuses `max < 1`, because a scale with no positions cannot
    /// be drawn at all; it does NOT judge the value, because a `State` / `Query`
    /// binding carries its number from somewhere the decoder cannot see, and a
    /// bound rule enforced only on literals would be two rules wearing one name.
    /// Here the literal IS visible, so it is judged here.
    ///
    /// **Warning, not Error.** The document decodes and renders — the renderer
    /// clamps into the scale, and announces the clamped figure — so nothing is
    /// broken; what is wrong is that the author wrote a number the control can
    /// never show. A `Query`-bound average that overshoots is the same mistake
    /// and is invisible to every static check, which is why the server-driven
    /// submission floor re-states the bound rather than trusting this one.
    ///
    /// Carries the node's id, the field / filter name, the value and the scale.
    | RatingValueOutOfScale of nodeId: string * fieldId: string * value: float * max: int

    /// **FUARAN133 (Error)**. A `FormFieldKind.Color` whose STATIC value is not
    /// the canonical `#rrggbb` hex form (Phase 1130).
    ///
    /// **Error, and the reason is specific: this tree cannot survive its own
    /// wire format.** The generated decoder REFUSES a non-hex `Static` literal,
    /// so a tree carrying one encodes to a document that no conformant host —
    /// this one included — will read back. A warning would report a document
    /// that is already unusable as a matter of style. Every other pre-emit code
    /// in this family describes a tree that decodes perfectly and reads badly;
    /// this one does not.
    ///
    /// It exists at all because an F#-authored tree never meets the decoder: the
    /// author builds the case directly and encodes it, so without this check the
    /// first thing that notices is a consumer, in another process, at read time.
    ///
    /// Carries the node's id, the field / filter name and the offending literal.
    | ColorValueNotHex of nodeId: string * fieldId: string * value: string

    /// **FUARAN135 (Warning)**. A `FormFieldKind.Tokens` that admits no free
    /// text and whose suggestion source is a STATIC and EMPTY list (Phase 1121)
    /// — a token field into which no token can ever be put.
    ///
    /// **This is the half of the rule the DECODER cannot hold.** Decode refuses
    /// a closed `Tokens` with no `suggestions` slot AT ALL, because that
    /// document names a control that cannot exist. It cannot refuse this one:
    /// a suggestion source is present, and whether it will yield anything is a
    /// question about a `Binding`, which is the shape the slot exists for. Here
    /// the list is a literal and therefore visible, so it is judged here — the
    /// same division `Rating`'s scale and value take.
    ///
    /// **Warning, on FUARAN120's reasoning and not Error.** The document
    /// decodes and renders: a chip row with nothing in it and an entry box that
    /// refuses every keystroke. Nothing is broken; what is wrong is that the
    /// author declared a control no reader can use. A `Query`- or `State`-bound
    /// source that resolves empty at runtime is the same mistake and is
    /// invisible to every static check, which is why the server-driven
    /// submission floor re-states membership rather than trusting this one.
    ///
    /// Carries the node's id and the field / filter name.
    | TokensAdmitsNothing of nodeId: string * fieldId: string

    /// **FUARAN136 (Warning)**. A `FormFieldKind.Tokens` whose STATIC value
    /// carries the same token twice (Phase 1121).
    ///
    /// A token list is a SET the reader sees as chips, and two identical chips
    /// are not two facts — they are one fact drawn twice, with two remove
    /// buttons that do different things. The renderer refuses the duplicate at
    /// the moment of adding and the submission floor refuses it on arrival;
    /// this is the third place, the authoring one, where the value is visible.
    ///
    /// **Warning, not Error, and the reason differs from FUARAN133's.** These
    /// bytes decode: duplicates are deliberately NOT a decode refusal, because
    /// duplication is a property of the VALUE and a bound value is invisible to
    /// a decoder — a rule enforced only on literals would be two rules wearing
    /// one name. So the document is readable everywhere; what is wrong is what
    /// it says.
    ///
    /// Carries the node's id, the field / filter name and the repeated token.
    | TokensStaticDuplicate of nodeId: string * fieldId: string * token: string

    /// **FUARAN121 (Warning)**. A `FileUpload` declaring `dropTarget` or
    /// `acceptPaste` while carrying NO `onSelect` handler (Phase 1115) — a
    /// gesture invited onto a control that consumes nothing.
    ///
    /// The picker degrades honestly without a handler: the user agent's own
    /// chrome still shows the chosen filename, so a reader can see the pick
    /// happened even when nothing downstream reads it. A drop zone and a paste
    /// target have no such fallback — the file vanishes on release with no
    /// user-agent feedback of any kind, which is a fake affordance in the sense
    /// the affordance→op charter's declines use the term: an invitation the
    /// document cannot honour.
    ///
    /// **The rule is about the GESTURE flags, not about the handler.** A plain
    /// handler-less upload is a legitimate authoring intermediate and is left
    /// alone; what this reports is the pairing. `AffordanceInertness` answers a
    /// different question — whether a PRESENT handler survived decode — so
    /// neither rule subsumes the other.
    ///
    /// **Warning, not Error.** A tree assembled before its handler is wired is
    /// an ordinary authoring step, and refusing it would make that step
    /// impossible. What is wrong is that nothing else would say so: the bytes
    /// are valid, every host renders them, and the reader is the one who finds
    /// out.
    ///
    /// Carries the node's id and the gesture(s) declared.
    | UploadGestureWithoutHandler of nodeId: string * gestures: string

    /// **FUARAN134 (Warning)**. A `FileUpload` declaring `capture` whose
    /// `accept` list does not select the declared device (Phase 1116).
    ///
    /// **The two members are one statement, and only together do they name a
    /// device.** The HTML `capture` attribute asks the platform for a recording
    /// device; WHICH one it opens is decided by `accept`. So an upload asking
    /// for a microphone under `accept="image/*"` gets a camera, and one asking
    /// for a camera under `accept=".csv"` — or under no filter at all — gets
    /// whatever the user agent guesses. In every case the reader is handed a
    /// different device from the one the document named, silently.
    ///
    /// **An EMPTY accept list is reported, and that is the case the rule most
    /// exists for.** An empty list does not EXCLUDE the device, which is why
    /// this is not a soundness error — but it does not select it either, and
    /// selection is the whole of what a capture declaration is for. It is also
    /// the shape an author reaches for first, because the declaration reads as
    /// though it were self-sufficient.
    ///
    /// **Warning, not Error.** The document decodes, every host renders it, and
    /// on a desktop — where `capture` is ignored entirely — it behaves exactly
    /// as intended. What is wrong is a pairing that misfires only on the devices
    /// the feature exists for, which is precisely the class nothing else
    /// reports.
    ///
    /// **Not repaired anywhere, deliberately.** No renderer synthesises an
    /// `accept` from the device: that would put a filter on the wire's behalf
    /// that nobody wrote, and would make this rule unfireable in the empty case
    /// by fixing it before anything could see it. One rule, reported where the
    /// pair becomes visible. (The Phase 1130 posture, at a different slot.)
    ///
    /// Carries the node's id, the declared device and the declared accept list.
    | CaptureAcceptMismatch of nodeId: string * device: string * accept: string list

    /// **FUARAN122 (Warning)**. A `Modal` node whose `Modality` is `Popover` and
    /// which is not anchored (Phase 1119) — either it declares no `Anchor` at
    /// all, or the `Anchor` names an id this tree does not carry.
    ///
    /// The two shapes are ONE defect because they have one consequence and one
    /// remedy: the renderer has no element to position against, so the popover
    /// leaves it in the document flow wherever the node sits — the static floor,
    /// and not the anchored surface the document asked for. The payload says
    /// which shape it is (`None` = undeclared, `Some id` =
    /// declared and dangling) so the message can name a typo when there is one,
    /// on `DanglingAccessibilityReference`'s precedent of one code carrying a
    /// discriminating slot.
    ///
    /// Judged against the SAME node universe as the dangling-`Selection` and
    /// dangling-accessibility-reference checks, so "a node in this tree" means
    /// one thing in this module — including where a walk does not cross (a
    /// `Mount` guest's interior is a separate id space, and an anchor into one
    /// is genuinely unreachable from the host tree).
    ///
    /// **Warning, not Error, and the split is the point.** A popover with a
    /// nonexistent anchor is a perfectly well-formed document: it decodes on
    /// every host, and no per-node decoder could judge it, because whether an id
    /// resolves is a fact about the WHOLE tree. Refusing it at decode would make
    /// a valid document unreadable to say something a validator says better.
    ///
    /// Carries the node's id and the declared anchor, if any.
    | PopoverWithoutAnchor of nodeId: string * declaredAnchor: string option

    /// **FUARAN123 (Warning)**. A `Modal` node with `Modality = Modal` carrying
    /// an `Anchor` (Phase 1119) — a dead declaration.
    ///
    /// Nothing reads it: a blocking dialog is positioned by the scrim, not by an
    /// element, so the id rides the wire, survives every round trip, and changes
    /// nothing on any host. The likely author intent is a popover, and saying so
    /// is the whole value of the rule — the alternative is a document that looks
    /// anchored, is not, and reports nothing.
    ///
    /// **Warning, not Error**: the declaration is inert, not harmful, and a tree
    /// mid-edit between the two modalities is an ordinary authoring step.
    ///
    /// Carries the node's id and the dead anchor.
    | AnchorOnBlockingModal of nodeId: string * anchor: string

    /// **FUARAN124 (Warning)**. A node declaring `style.direction` whose kind
    /// lays out no character data of its own and has no descendants to inherit
    /// it (Phase 1472) — a dead declaration.
    ///
    /// FUARAN123's shape at a different slot. A declared direction does two
    /// things and only two: it states which way a run of text reads, and it
    /// isolates that run from the bidirectional context around it. A glyph, a
    /// placeholder bar and a sparkline are none of those — there is no run, so
    /// the declaration rides the wire, survives every round trip, and changes
    /// nothing on any host. The likely author intent is the node that HOLDS the
    /// text, and saying so is the whole value of the rule.
    ///
    /// **Warning, not Error**: the declaration is inert, not harmful, and a
    /// tree mid-edit is an ordinary authoring step.
    ///
    /// **The set is deliberately NARROW, on the accessibility family's standing
    /// restraint — err towards silence.** Only kinds that lay out no character
    /// data at all AND carry no children are named. A container inherits `dir`
    /// to everything beneath it, so a direction there is live; a chart, a grid
    /// and a map lay out per-datum text through their own arms; a `Drawing`'s
    /// `Label` shape carries a `TextSource`; a `Custom` node's body is
    /// host-rendered and unknowable here. Every one of those passes ungrounded
    /// rather than risk a false accusation against a correct tree.
    ///
    /// Carries the node's id and its wire kind name.
    | DirectionOnTextlessNode of nodeId: string * kind: string

    /// **FUARAN125 (Warning)**. A Phase 1473 print-break declaration with
    /// nothing it can act on — a dead declaration, the FUARAN123 / FUARAN124
    /// shape at a third slot.
    ///
    /// TWO conditions share ONE code because they are one rule, stated at two
    /// slots: *a print-break declaration that names a boundary this node does
    /// not have*. `RepeatHeaderNoHeader` is a grid asking for its column
    /// headers to repeat on every page when it renders no header cells at all;
    /// `NoSubtreeToKeepTogether` is a container asking to stay whole when it
    /// renders no subtree that could straddle a boundary. In both, the
    /// declaration rides the wire, survives every round trip, and changes
    /// nothing on any host.
    ///
    /// **Warning, not Error**: an inert declaration is not harmful, and a tree
    /// whose columns arrive in a later authoring step is an ordinary
    /// mid-edit state.
    ///
    /// **The set is deliberately NARROW, on the accessibility family's
    /// standing restraint — err towards silence.** Only STATICALLY CERTAIN
    /// emptiness is reported: a `Box` that renders no children at all, and a
    /// grid whose header cells are empty on the leg it will actually render.
    /// Nothing here judges whether the rendering will in fact be paged, how
    /// long the content is, or whether a page boundary would have fallen
    /// inside this subtree — none of that is knowable pre-emit, and a
    /// declaration that merely turns out not to be needed is CORRECT
    /// authoring, not a defect.
    ///
    /// Carries the node's id and which condition fired.
    | DeadPrintBreak of nodeId: string * defect: PrintBreakDefect

    /// **FUARAN131 (Warning)**. A Phase 1125 export affordance with nothing it
    /// could export — a dead control, the FUARAN125 shape at a fourth slot.
    ///
    /// TWO conditions share ONE code because they are one rule stated at two
    /// slots: *an export control on a grid that would produce a file with
    /// nothing in it*. `NoRowSource` is a grid that names no row source at all;
    /// `NoColumns` is a data-bound grid declaring none, whose header record and
    /// every row record would then be empty. In both, the reader is offered a
    /// download that can only ever hand back an empty file.
    ///
    /// **Warning, not Error**: an inert control is not harmful, and a tree whose
    /// columns or source arrive in a later authoring step is an ordinary
    /// mid-edit state.
    ///
    /// **The set is deliberately NARROW, on the accessibility family's standing
    /// restraint — err towards silence.** Only STATICALLY CERTAIN emptiness is
    /// reported. In particular a grid whose source is a perfectly ordinary
    /// binding resolving to NO ROWS is not reported and must not be: how many
    /// rows a source yields is a runtime fact for every binding shape, an empty
    /// result is a legitimate state of a correct grid, and the export of an
    /// empty grid is a header record — which is a true statement about the data
    /// rather than a failure.
    ///
    /// Carries the node's id and which condition fired.
    | DeadExportAffordance of nodeId: string * defect: ExportDefect

    /// **FUARAN126 (Error)**. A `Tree` carrying two rows with the same `Id`
    /// (Phase 1120), anywhere in the hierarchy — siblings or across levels.
    ///
    /// A `TreeItem.Id` is not decoration: it is what the spec's two State keys
    /// NAME. The expanded set is a set of row ids and the selection is a row id,
    /// so a repeated id makes both keys ambiguous — expanding one row opens two,
    /// and a restored selection lands on whichever the host reached first. The
    /// document is not merely odd, it states two different things about one
    /// name.
    ///
    /// Error rather than Warning, on `NodeId`'s §8.1 argument one level down:
    /// there is no legitimate shape it refuses. Two rows meaning the same thing
    /// are one row; two rows meaning different things need two names.
    ///
    /// It is a PRE-EMIT rule rather than a decode rule for the same reason node
    /// id uniqueness is: the decoder judges SHAPE, and a duplicate id is
    /// perfectly well-shaped bytes. Judging it at decode would mean a host
    /// refusing a document another host had accepted, which is the divergence
    /// §21.2 rule 1 exists to prevent.
    ///
    /// Carries the tree node's id and the duplicated row id. The FIRST repeat is
    /// reported and later ones are not: a row id repeated four times is one
    /// defect with one fix, and four findings would bury it.
    | TreeItemIdDuplicated of nodeId: string * itemId: string

    /// **FUARAN127 (Error)**. A `Tree` row whose `Label` resolves to nothing —
    /// an empty or whitespace `Literal` (Phase 1120).
    ///
    /// FUARAN108's argument, moved onto a row, and it survives the move for the
    /// reason FUARAN113's did: a tree row's label is the only thing a reader
    /// has. A row is a tab-target in a roving-focus widget and an entry a screen
    /// reader announces by name; an unnamed one is announced as its level and
    /// its position and nothing else, so a reader walking a file listing is
    /// told they are at item 3 of 7 at level 2 and never what it is.
    ///
    /// Only a LITERAL is judged, on FUARAN108's restraint — a `Bound` or `I18n`
    /// label resolves at render time from data this walk cannot see, so calling
    /// it empty would be a guess. Whitespace counts as empty for FUARAN108's
    /// reason too: a label of `" "` is not a name, and admitting it would make
    /// the rule evadable by a space, which is worse than not having the rule
    /// because the document would then carry a green gate saying it had been
    /// checked.
    ///
    /// Error rather than Warning: `Defaults.treeItem` carries the empty literal
    /// so the record can be constructed at all, so every reading of an empty
    /// label is a defect — an author who filled the ids and not the names, an
    /// emitter that dropped a slot, a translation key that resolved to nothing.
    ///
    /// Carries the tree node's id and the row's id, which is what a repair needs
    /// to find the row: a positional index would name a path a reader would then
    /// have to count out by hand through the nesting.
    | TreeItemWithoutLabel of nodeId: string * itemId: string

    /// **FUARAN129 (Warning)**. A cross-container transfer declaration with no
    /// counterpart anywhere in the tree (Phase 1123) — a dead pairing, the
    /// FUARAN125 / FUARAN128 shape at a fifth slot, and the one this cluster
    /// names by its own word: a **fake affordance**.
    ///
    /// TWO conditions share ONE code because they are one rule stated from the
    /// two ends: *a transfer end was declared and there is no other end for it
    /// to reach*.
    ///
    ///   * `NoSource` — a grid declares `transferInKey` K and no grid in this
    ///     tree declares `transferOutKey` K. A drop zone nothing can reach: the
    ///     grid draws its place control and its rows accept drops, so a reader
    ///     is invited to move something in, and no drag that could satisfy the
    ///     invitation can ever begin. This is the condition the charter row
    ///     names, and the sharper of the two, because the affordance is VISIBLE
    ///     and simply never fires.
    ///   * `NoTarget` — a grid declares `transferOutKey` K and no grid in this
    ///     tree declares `transferInKey` K. A drag handle with nowhere to go:
    ///     the reader can lift a row and will find no list that will take it.
    ///
    /// **Whole-tree, so it cannot be a decoder rule.** A per-object codec sees
    /// one grid and could never answer "does any OTHER grid name this key",
    /// which is why `transferInKey` / `transferOutKey` decode as two independent
    /// optional strings and the relation is judged here — the split
    /// `ModalSpec.anchor` and `pageSize` already carry, for the same reason.
    ///
    /// **Warning, not Error.** A tree mid-authoring holds one end before the
    /// other arrives, and a board whose second column is a later edit is an
    /// ordinary state to be in. The FUARAN125 precedent exactly.
    ///
    /// **What is deliberately NOT judged.** Whether either end has a WRITABLE
    /// destination. An end whose source is a `Transform` — a filtered view over
    /// one collection — is the case cross-container transfer exists for: the
    /// record is still written to the shared key and the application applies it,
    /// so calling that end dead would be exactly backwards.
    ///
    /// Carries the grid's id, the key, and which condition fired.
    | DeadTransferPairing of nodeId: string * key: string * defect: TransferDefect

    /// **FUARAN130 (Warning)**. A grid declaring either end of the transfer pair
    /// with no `rowKeyField` (Phase 1123) — the transfer can happen and cannot
    /// SAY WHAT MOVED.
    ///
    /// The record the drop writes names the moved row by its identity, and
    /// `rowKey` is a host closure that erases to `"<closure>"` on the wire — so
    /// a DECODED transfer end carrying only a closure has no identity to put in
    /// the record, and every transfer out of it would report that nothing moved.
    /// That is a strictly narrower complaint than FUARAN078's
    /// (`UnstableRowIdentity`), which fires when a grid has NEITHER spelling;
    /// this one fires on a grid that has the closure and would pass that rule.
    ///
    /// **Warning, not Error**, and reported on the IN end as well as the OUT
    /// end: an in-only grid receives a record whose `itemId` came from
    /// elsewhere and can receive perfectly — but it is also the grid a reader
    /// drags out of next when the pair is two-way, and an identity slot missing
    /// on one end of a board is a defect of the board.
    ///
    /// Carries the grid's id.
    | TransferWithoutRowIdentity of nodeId: string

    /// **FUARAN176 (Error)**. A grid whose `editOpKey` names its own edit
    /// DESTINATION (Phase 2750) — its `editStateKey`, or its `State` source
    /// where it declares none. The record would be written to the key that
    /// holds the rows, replacing them with an op, so every reader of the key
    /// (the grid itself, a chart on the same entry) would read an op where it
    /// reads rows. Carries the grid's id and the key.
    | EditRecordOverwritesRows of nodeId: string * key: string

    /// **FUARAN177 (Warning)**. A grid declares `editOpKey` where no edit record
    /// can be written (Phase 2750): it has no edit destination, or its
    /// destination is not its own `State` source. The op a record carries
    /// addresses the table the destination HOLDS, and only a grid that reads
    /// what it writes holds that table, so the renderer writes no record there
    /// and the declaration does nothing. Carries the grid's id, the key and
    /// which condition fired.
    | DeadEditRecord of nodeId: string * key: string * defect: EditRecordDefect

    /// **FUARAN178 (Error)**. A `FormFieldKind.Curve` whose declared domain
    /// (`x`) or range (`y`) is no scale — an end that is not finite, or `min`
    /// not below `max` (Phase 2755).
    ///
    /// **Error, on FUARAN133's reasoning.** The decoder refuses this document,
    /// so a tree carrying it encodes to bytes no conformant host reads back; an
    /// F#-authored tree never meets the decoder, and this is where it is told.
    ///
    /// Carries the node's id, the field / filter name, the axis (`x` or `y`) and
    /// the two declared ends.
    | CurveScaleEmpty of nodeId: string * fieldId: string * axis: string * min: float * max: float

    /// **FUARAN179 (Error)**. A `FormFieldKind.Curve` whose STATIC value is no
    /// knot list an `Interpolate` accepts (Phase 2755): a member that is not an
    /// `[x, y]` pair, fewer than two knots, a coordinate that is not finite, an
    /// `x` that does not strictly increase, or a segment that overflows.
    ///
    /// **Error, on FUARAN133's reasoning**: the decoder refuses the literal. The
    /// detail is the compute layer's own `InvalidKnots` sentence, so the author
    /// reads here what a pipeline reading the value would refuse with.
    ///
    /// Carries the node's id, the field / filter name and the detail.
    | CurveKnotsInvalid of nodeId: string * fieldId: string * detail: string

    /// **FUARAN180 (Warning)**. A `FormFieldKind.Curve` whose STATIC knot list
    /// places a knot outside the declared domain or range (Phase 2755).
    ///
    /// **Warning, on FUARAN132's reasoning.** The knots are a valid curve and
    /// decode everywhere; the renderer draws inside its scales and clamps a knot
    /// the reader moves into them, so a knot the document places outside is one
    /// the control cannot show where it is. The submission floor re-states the
    /// rule for a bound value, which no static check can see.
    ///
    /// Carries the node's id, the field / filter name and the detail naming the
    /// knot.
    | CurveKnotOutsideScale of nodeId: string * fieldId: string * detail: string

    /// **FUARAN128 (Warning)**. A `Switch` declaring `autoAdvanceMs` that
    /// cannot advance (Phase 1122) — a dead declaration, the FUARAN125 shape at
    /// a fourth slot.
    ///
    /// TWO conditions share ONE code because they are one rule stated at two
    /// slots: *an interval was declared and there is nothing for a tick to do*.
    ///
    ///   * `NoWritableSelector` — the switch selects on a `Selection` /
    ///     `Filter` / `Query` / `Static` binding rather than a `State` key.
    ///     Auto-advance moves the switch's OWN key, and a switch driven by
    ///     something else has no key of its own to move; a renderer that wrote
    ///     into the other node's channel would be inventing an owner for state
    ///     the document gave away. This is the sharper of the two, because
    ///     nothing about the document LOOKS wrong — the interval is present,
    ///     the cases are present, and the carousel simply never moves.
    ///   * `NotEnoughCases` — fewer than two cases, so the only advance
    ///     available is from a case to itself. That is a rewrite of the key
    ///     with the value it already holds on every tick: a re-render loop that
    ///     changes nothing a reader can see.
    ///
    /// **Warning, not Error**: an inert declaration is not harmful, and a tree
    /// whose second case arrives in a later authoring step is an ordinary
    /// mid-edit state. The FUARAN125 precedent exactly.
    ///
    /// **What is deliberately NOT judged.** Whether the interval is sensibly
    /// long, whether the reader will have time to read a panel, whether the
    /// content is long enough to matter — none of that is knowable pre-emit,
    /// and an interval that turns out to be too fast is a design choice rather
    /// than a defect. Nor is a NON-POSITIVE interval reported here: the decoder
    /// refuses it outright, so a tree carrying one never reaches this walk.
    ///
    /// Carries the switch node's id and which condition fired.
    | DeadAutoAdvance of nodeId: string * defect: AutoAdvanceDefect

    // ── The accessibility family (FUARAN109/110/111, Phase 727) ──────────────
    //
    // Until this family landed the runtime validator carried NO accessibility
    // rule at all. The posture was enforced at build time (the source-AST
    // walker's FUARAN040/041, which needs F# source and cannot run in a
    // browser) and audited at release time (the axe-over-DOM gate, which needs
    // a rendered DOM). Neither reaches the tree an AI emits or a navigator
    // edits, so every conformant host was left to re-derive the checks — and
    // one did, app-side, over decoded JSON, having to say in its own header
    // that it was borrowing no provenance it did not have.
    //
    // **Severity: WARNING for all three, deliberately** (the phase's recorded
    // decision). The rules run on every existing emission the moment they ship,
    // and a11y defects are overwhelmingly present in trees that are otherwise
    // correct — so shipping them at Error would turn a large body of working
    // emissions red on arrival, and a gate that is red on arrival is one people
    // learn to step over. Advisory first; a host or a release gate that wants
    // enforcement grades `describe`'s severity itself and decides to refuse.
    // Note what Warning does NOT mean here: `validate` still LISTS these in its
    // `Error` result, exactly as the module's existing Warning-severity rules
    // (FUARAN049, FUARAN069, FUARAN071, …) already are. Severity is the
    // projection's grade, not a second return channel — nothing in this family
    // changes the walker's contract.
    //
    // All three ERR TOWARDS SILENCE by construction. A defect they cannot
    // decide statically is not reported: a bound or i18n name resolves from
    // data no pre-emit walk can see, and calling it empty would be a guess. An
    // un-audited node is a cost this family can afford; a false accusation
    // against a correct tree is not.

    /// **FUARAN109 (Warning)**. An INTERACTIVE node that reaches a screen
    /// reader with no name: its structural naming slot is an empty literal and
    /// the node declares neither `Accessibility.Label` nor
    /// `Accessibility.LabelledBy`. Its accessible name would have to come from
    /// its own text content, and there is none.
    ///
    /// **Which kinds are interactive is READ from the language, not tabled
    /// here.** Every smart constructor passes a per-kind
    /// `Defaults.Accessibility.*` value, and this rule fires only where that
    /// value declares an ARIA role that names an OPERABLE element. So the
    /// language's own statement about a kind is the gate: give a kind a
    /// non-interactive default and it stops being audited in the same edit,
    /// with nothing here to update. The lock is deliberately ONE-DIRECTIONAL —
    /// a newly interactive kind whose naming slot is not wired below goes
    /// un-audited rather than falsely flagged.
    ///
    /// **The declared-name escape is not a loophole, and its hole is closed by
    /// FUARAN111.** A blank structural label on a node carrying
    /// `accessibility.label` is odd-looking and perfectly announced, so it is
    /// not flagged — that is the browser's own name computation (trait label →
    /// `aria-labelledby` target → element text content), not a softening. What
    /// would be a loophole is a DECLARED name that is itself empty, which would
    /// silence this rule while naming nothing; FUARAN111 catches exactly that
    /// shape, which is why the two ship together.
    ///
    /// Carries the node's id, its wire kind, and the naming slot that is empty.
    | InteractiveWithoutAccessibleName of nodeId: string * kind: string * slot: string

    /// **FUARAN110 (Warning)**. An `Accessibility.LabelledBy` /
    /// `DescribedBy` naming a node id the tree does not carry. The renderer
    /// emits the reference unconditionally, so the DOM gets an
    /// `aria-labelledby` pointing at nothing and the browser silently ignores
    /// it — the node is announced as though the reference had never been
    /// written, which is the worst of both: the author believes the element is
    /// named and no reader is told anything.
    ///
    /// This closes an asymmetry the app-side audit could only report: no op in
    /// the tree-op vocabulary reaches the `accessibility` trait (`UpdateProp`
    /// paths are rooted inside the kind spec), so a lens that finds a dangling
    /// ref cannot offer a fix for it. A pre-emit rule sees the whole tree
    /// BEFORE the emission is accepted, which is the one place the defect is
    /// actionable at all.
    ///
    /// Judged against the same node universe FUARAN070's dangling-`Selection`
    /// check uses, so "a node in this tree" means one thing in this module.
    ///
    /// Carries the referring node's id, the slot, and the missing target id.
    | DanglingAccessibilityReference of nodeId: string * slot: string * target: string

    /// **FUARAN111 (Warning)**. An accessibility slot the node DECLARES and
    /// leaves empty — `label` bound to a static empty (or valueless) string,
    /// or a `labelledBy` / `describedBy` naming the empty string.
    ///
    /// A declared-and-empty slot is worse than an absent one in both
    /// directions. Downwards: the renderer drops an empty `aria-label` (the
    /// projection filters it), so the author declared a name and the DOM got
    /// none, with nothing anywhere saying so. Upwards: a declared `label` is
    /// what tells FUARAN109 the node is named, so an empty one SILENCES the
    /// rule that would otherwise have caught the node — the defect suppresses
    /// its own detection. That is the whole reason this rule exists as a peer
    /// of 109 rather than a tidy extra.
    ///
    /// Only a `Binding.Static` label is judged, for the family's standing
    /// reason: any other binding resolves from data this walk cannot see.
    /// Whitespace counts as empty — a name of `" "` is not a name a listener
    /// can act on, and admitting it would make the rule evadable by a space,
    /// which is worse than not having it.
    ///
    /// Carries the node's id and the empty slot.
    | EmptyAccessibilityDeclaration of nodeId: string * slot: string

    /// **FUARAN112 (Warning)**. A closure-carrying action on a tree that may be
    /// bound for the wire — an `Action.Dispatch`, an `Action.Call` with an
    /// `onResult`, or an `Action.ReadFileBody` with an `onRead`. The canonical
    /// encoder emits the case's discriminator and DROPS the closure payload, and
    /// the decoder rebuilds it as the `"<closure>"` sentinel — so the
    /// interaction reaches a decoding host as a shape with no behaviour behind
    /// it: the button still renders, still fires, and does nothing.
    ///
    /// **This is the BACKSTOP, not the enforcement point.** The sanctioned path
    /// for a tree that must survive serialisation is
    /// `CanonicalJson.encodeNodeForTransport`, which REFUSES rather than warns —
    /// calling it is the author saying the interaction was meant to survive, and
    /// that is where intent is known. This rule exists for the author who
    /// reaches past that path, which is why it is a Warning: a walk cannot know
    /// whether the tree it is looking at will ever be encoded at all. An
    /// in-process Fable host renders `Dispatch` perfectly, forever, and telling
    /// it otherwise at Error severity would be wrong.
    ///
    /// **The typed answer is hole-binding, not this rule.** The remedy is not to
    /// delete the interaction: a browser raises a wire action (`Notify`, or
    /// `Call` with `into:`) and the host binds typed behaviour to the artifact's
    /// declared action holes. Full Fable is the one tier where `Dispatch`
    /// survives, because there the tree is never serialised.
    ///
    /// Reported per offending node and slot rather than once per tree — the
    /// author repairs each of them.
    ///
    /// Carries the node's id and the closure slot
    /// (`SlotCapability`'s `Type.slot` spelling).
    | WireLossyActionClosure of nodeId: string * slot: string
    /// **FUARAN114 (Error)**. A `DataGrid` names a column its own source cannot
    /// produce: a column `field`, or the grid's `rowKeyField`, absent from the
    /// statically-known schema of the `Binding.Transform` the grid reads
    /// (Phase 1149, widened to the whole pipeline by Phase 1486). The row
    /// projection resolves the name against each row and
    /// finds nothing, so a cell that displays the field renders blank, and sort
    /// and export read an empty key — or, for `rowKeyField`, every row keys off
    /// the same empty string and row identity silently collapses. (Phase 1909:
    /// an action column's field is not grounded at all — see FUARAN163 — and
    /// the message no longer claims a blank cell for a kind that does not
    /// display the field.)
    /// A blank cell is indistinguishable from a legitimately empty value, which
    /// is why this is worth a code at all.
    ///
    /// **The read-side twin of FUARAN086**, which grounds a chart's field
    /// references against the same schema, over the same window, for the same
    /// reason. **Phase 1486 widened that window from the empty pipeline to the
    /// whole one**: the produced column set is what `Fuaran.Compute.SchemaWalk`
    /// (fuaran-core#112) derives by folding the pipeline over the source's
    /// schema, so `derive`'s added column grounds a grid that reads it, and
    /// `project` / `groupBy` / `unpivot` REFUSE a grid still naming a column
    /// they renamed or dropped — which is exactly where a mis-bound field is
    /// most likely, and precisely what the rule could not see before.
    ///
    /// The restraint is unchanged; what changed is that the walk holds it in its
    /// own shape rather than the pattern holding it by being narrow. Only a
    /// CLOSED walk — these columns and no others — supports a negative verdict.
    /// An OPEN walk stands down: a `DataSource.Ref` names rows the host resolves
    /// and this validator has no host, and a `pivot`'s value columns are named
    /// by the data, so neither is even countable. A `Query`, a `State` or a host
    /// `Static` row-seq never reaches the rule at all. All of those pass
    /// ungrounded per the fuaran-core#90 rule: refuse only what is PROVABLY
    /// wrong. That is not a gap being tolerated; a rule that guessed here would
    /// fire on correct authoring, and an Error that is occasionally wrong gets
    /// suppressed.
    ///
    /// **Why this lives in the validator rather than a tier above it.** The
    /// alternative considered was hosting the check where a pipeline's output
    /// schema is already computable. It was declined: the chart's identical
    /// grounding rule lives here, and splitting one rule across two homes gives
    /// it two vocabularies and a code space that no longer says where a defect
    /// came from. The widening confirms the choice — it was one call at one call
    /// site, and both rules took it through the same helper.
    ///
    /// Carries the grid node's id, the ungrounded field name, and the PRODUCED
    /// column set — the author needs both halves to see whether it is a typo or
    /// the wrong source, and under a pipeline the produced set is no longer
    /// readable off the tree.
    | GridFieldUngrounded of nodeId: string * field: string * schemaColumns: string list
    /// **FUARAN114 (Error), the `TonedPill` sub-case (Phase 1909)**. A column's
    /// `TonedPill` cell names, in its OWN `field`, a column the grid's source
    /// provably cannot produce. That field is the pill's label and its tone-map
    /// key at once, so a wrong name draws an empty pill in the default tone —
    /// a silent fallback indistinguishable from a legitimately unmapped value.
    ///
    /// A sub-case of FUARAN114 rather than a code of its own because the
    /// defect and the repair are FUARAN114's exactly — a column reference the
    /// source does not produce; fix the name or the pipeline — judged over the
    /// same `SchemaWalk` window with the same restraint (a closed walk refuses,
    /// an open one stands down). What differs is only WHERE the name was
    /// written, so this case carries the column label that locates the cell.
    ///
    /// Carries the grid node's id, the column label, the pill's field, and the
    /// PRODUCED column set.
    | PillFieldUngrounded of nodeId: string * columnLabel: string * field: string * schemaColumns: string list
    /// **FUARAN163 (Warning)**. An ACTION column — cell kind `Button` or
    /// `ButtonGroup` (Phase 1909) — declares a `field`. The cell draws a fixed
    /// label and hands the whole row to its handler, so the field is never
    /// displayed, and sort and export ignore an action column's field in every
    /// host. It does nothing, so drop it: an action column carries no `field`
    /// (operator ruling 2026-09-28).
    ///
    /// The rule exists because the opposite advice used to be given: FUARAN077
    /// warned that a field-less Button column "renders blank", emitters invented
    /// a field to satisfy it, and FUARAN114 then refused the invented name. An
    /// action column now raises neither FUARAN077 nor FUARAN114; this warning
    /// is the whole of what a declared field on one earns.
    ///
    /// Carries the grid node's id, the column label and the declared field.
    | ActionColumnField of nodeId: string * columnLabel: string * field: string
    /// **FUARAN164 (Warning)**. A multi-select `Select` (`Multiple = true`)
    /// carries a `Value` (Phase 1962). A multi-select's selection is `Values`;
    /// it never reads `Value`, and the canonical wire carries none (WIRE_FORMAT
    /// §3.2). The encoder writes what the record holds, so this tree emits a
    /// `value` every conformant decoder accepts and then DROPS — the binding
    /// does nothing. The usual cause is a record literal built from
    /// `Defaults.select` (a single-select, whose `Value` is the empty `Static`)
    /// with `Multiple = true` set; `Fuaran.multiSelect` and `Fuaran.select`
    /// clear it. Fix: set `Value = None`, or build through either constructor.
    ///
    /// Carries the Select node's id.
    | MultiSelectValueIgnored of nodeId: string
    /// **FUARAN165 (Warning)**. A `Warning` or `Critical` tone `Callout` that no
    /// screen reader will be told about (Phase 2157). `Defaults.Accessibility.callout`
    /// supplies `Role = Alert; LiveRegion = Assertive`, but only the smart
    /// constructor applies it: a tree decoded from the wire with no
    /// `accessibility` trait, a trait with `liveRegion = off`, a trait that
    /// neither sets a live region nor an announcing role (`alert` / `status`),
    /// or a statically hidden node reaches the DOM with no announcement, and
    /// neither renderer re-applies the default. This replaces the build-time
    /// FUARAN041, which matched a field `CalloutSpec` does not have. A bound
    /// `Hidden` is not judged (its value is data this walk cannot see).
    ///
    /// Carries the callout node's id and its tone name.
    | SilentUrgentCallout of nodeId: string * tone: string
    /// **FUARAN166 (Error)**. Inside a page document (Phase 2522, WIRE_FORMAT
    /// §32), a data-bearing slot whose binding is not a `Binding.Query` naming
    /// one of the page's requests. The data-bearing slots are a `Chart`'s
    /// `source`, a `DataGrid`'s `source` and `rowTotal`, a `Metric`'s `value`,
    /// `trend` and each comparison's `value`, and a `Sparkline`'s `source`. A
    /// page's numbers come from its request sidecar, resolved by the host at
    /// render, so a source bound to state, a selection, a transform or a query
    /// the sidecar does not hold is a number the page's signed read-set does
    /// not describe. Raised only by the page-document mode (`validatePage`,
    /// `pageRuleDefects`); an ordinary tree is not judged.
    ///
    /// Carries the node id, its wire kind, the slot, and what was found there
    /// (the binding's case, or the query and the fact that no request holds it).
    | PageSourceNotRequest of nodeId: string * kind: string * slot: string * found: string
    /// **FUARAN167 (Error)**. Inside a page document (Phase 2522, WIRE_FORMAT
    /// §32), a data-bearing slot carrying inline data: a `Binding.Static` with a
    /// value, or a `DataGrid`'s `staticRows`. Refused because inline rows are
    /// numbers the tree carries itself, outside every request, so the host
    /// resolves nothing for them and the read-set cannot name them. Raised only
    /// by the page-document mode.
    ///
    /// Carries the node id, its wire kind and the slot.
    | PageInlineRows of nodeId: string * kind: string * slot: string
    /// **FUARAN181 (Error)**. Inside a page document (Phase 3014, WIRE_FORMAT
    /// §32.10), a projection over a source its node is not bound to: the node it
    /// names is not a `Chart` whose `source` is a `Binding.Query` on the
    /// projection's source, or that source is not one of the page's requests of
    /// a kind other than `projection`. The chart is what grounds the columns a
    /// projection names, so a projection whose chart draws other rows — or none
    /// — would state a value derived from rows nothing on the page draws.
    ///
    /// Carries the projection's key, the node it names and the source it names.
    | ProjectionSourceUnbound of projection: string * nodeId: string * source: string
    /// **FUARAN182 (Error)**. A page projection names a column its source does
    /// not declare (Phase 3014): a field that is neither the chart's `xField`
    /// nor one of its `yFields`, or a series position at or past the number of
    /// `yFields` the chart states. (A chart reading its series from its rows
    /// states no count, so a position there is checked when the rows resolve.)
    ///
    /// Carries the projection's key, the chart's id and the column as written
    /// (a series as `series[n]`).
    | ProjectionFieldUndeclared of projection: string * nodeId: string * field: string
    /// **FUARAN183 (Error)**. A page projection reads a column that is not a
    /// series as a number (Phase 3014): a `sum`'s column, or either column of a
    /// `difference`, is the chart's `xField` — its category or time axis, which
    /// the chart does not draw as a number.
    ///
    /// Carries the projection's key, the chart's id, the field and the
    /// projection's kind.
    | ProjectionFieldNotNumeric of projection: string * nodeId: string * field: string * kind: string
    /// **FUARAN184 (Error)**. A `Drawing` declares `Manipulation = Some m` with
    /// all five channels (`X`, `Y`, `PanX`, `PanY`, `Zoom`) absent (Phase 3076,
    /// charter R1). An empty manipulation slot is a fake affordance even when
    /// `Reset = true`, and is refused at decode across all five hosts.
    | DrawingManipulationEmpty of nodeId: string
    /// **FUARAN185 (Error)**. A channel in `DrawingSpec.Manipulation` carries an
    /// empty/whitespace `stateKey` or one starting with the host-reserved prefix
    /// `"host."` (Phase 3076, charter R2).
    | DrawingManipulationStateKeyInvalid of nodeId: string * channel: string * stateKey: string * reason: string
    /// **FUARAN186 (Error)**. A channel in `DrawingSpec.Manipulation` carries a
    /// non-finite limit/initial value, inverted bounds (`min > max`), an explicit
    /// `initial` outside effective `[min, max]`, or invalid `zoom` bounds
    /// (`min <= 0`, `max <= 0`, or effective `min > max` against `[0.25, 4.0]`)
    /// (Phase 3076, charter R3/R4/R5).
    | DrawingManipulationBoundsInvalid of nodeId: string * channel: string * detail: string
    /// **FUARAN187 (Error)**. A channel in `DrawingSpec.Manipulation` carries
    /// non-finite or zero `sensitivity`, or non-finite or non-positive `step`
    /// (Phase 3076, charter R3/R6).
    | DrawingManipulationParamInvalid of nodeId: string * channel: string * detail: string
    /// **FUARAN188 (Error)**. Two or more channels in `DrawingSpec.Manipulation`
    /// bind the same `stateKey` (Phase 3076, charter R10).
    | DrawingManipulationDuplicateStateKey of nodeId: string * stateKey: string * channels: string list
    /// **FUARAN189 (Error)**. A `Drawing` with `Manipulation = Some _` carries a
    /// degenerate `ViewBox` (non-finite coordinates or `Width <= 0` or
    /// `Height <= 0`), where pointer coordinate inversion would divide by zero
    /// (Phase 3076, charter §3.2).
    | DrawingManipulationViewBoxDegenerate of nodeId: string * width: float * height: float
    /// **FUARAN190 (Error)**. A `Drawing` declares more than `Defaults.maxDrawingHandles`
    /// (64) entries in `DrawingSpec.Handles` (Phase 3077, charter R9).
    | DrawingHandlesLimitExceeded of nodeId: string * count: int * maxHandles: int
    /// **FUARAN191 (Error)**. A handle in `DrawingSpec.Handles` has an
    /// empty/whitespace `Id` or duplicates another handle's `Id` on the same
    /// drawing (Phase 3077, charter R7).
    | DrawingHandleIdInvalid of nodeId: string * handleIndex: int * handleId: string * reason: string
    /// **FUARAN192 (Error)**. A handle in `DrawingSpec.Handles` carries an
    /// empty or whitespace `TextSource.Literal` accessible `Label` (Phase 3077,
    /// charter §3.2).
    | DrawingHandleLabelEmpty of nodeId: string * handleIndex: int * handleId: string
    /// **FUARAN193 (Error)**. A handle in `DrawingSpec.Handles` omits both
    /// `XStateKey` and `YStateKey`, leaving no bound coordinate axis (Phase 3077,
    /// charter R8).
    | DrawingHandleNoBoundAxis of nodeId: string * handleIndex: int * handleId: string
    /// **FUARAN194 (Error)**. A handle in `DrawingSpec.Handles` carries an
    /// empty/whitespace `XStateKey` or `YStateKey`, or one starting with the
    /// host-reserved prefix `"host."` (Phase 3077, charter R8).
    | DrawingHandleStateKeyInvalid of
        nodeId: string *
        handleIndex: int *
        handleId: string *
        axis: string *
        stateKey: string *
        reason: string
    /// **FUARAN195 (Error)**. A handle in `DrawingSpec.Handles` carries a
    /// non-finite coordinate or bound, inverted `XBounds`/`YBounds` (`min > max`),
    /// or an explicit `X`/`Y` coordinate outside its declared bounds (Phase 3077,
    /// charter R3/R4).
    | DrawingHandleBoundsInvalid of nodeId: string * handleIndex: int * handleId: string * axis: string * detail: string
    /// **FUARAN196 (Error)**. A handle in `DrawingSpec.Handles` carries a
    /// non-finite or non-positive `Step` or `HitRadius` (Phase 3077, charter R3/R6).
    | DrawingHandleParamInvalid of nodeId: string * handleIndex: int * handleId: string * detail: string
    /// **FUARAN197 (Error)**. Two or more handle axes on one `Drawing` share
    /// the same `stateKey` (including `xStateKey = yStateKey` on one handle), or
    /// a handle axis collides with a `DrawingSpec.Manipulation` channel `stateKey`
    /// on the same drawing (Phase 3077, charter R10/§3.2).
    | DrawingHandleDuplicateStateKey of nodeId: string * stateKey: string * owners: string list
    /// **FUARAN198 (Error)**. A `Drawing` with non-empty `Handles` carries a
    /// degenerate `ViewBox` (non-finite coordinates or `Width <= 0` or
    /// `Height <= 0`), where pointer coordinate inversion would divide by zero
    /// (Phase 3077, charter §3.2).
    | DrawingHandlesViewBoxDegenerate of nodeId: string * width: float * height: float
    /// **FUARAN199 (Error)**. A document/mount scope carries more than one
    /// statically non-hidden `BoxRole.Main` landmark or nests a non-hidden
    /// `BoxRole.Main` inside another non-hidden `BoxRole.Main` (Phase 3159, D78).
    | MainLandmarkDuplicateOrNested of nodeId: string * reason: string
    /// **FUARAN200 (Error)**. An `Embed` carries neither `Src` nor `SrcDoc`, or
    /// carries both simultaneously (Phase 3179, D80).
    | EmbedSourceShape of nodeId: string * reason: string
    /// **FUARAN201 (Error)**. An inline-document `Embed` (`SrcDoc`) declares
    /// non-empty sandbox `Permissions`; inline HTML frames are strictly locked
    /// to `sandbox=""` (Phase 3179, D80).
    | EmbedInlinePermissionsDisallowed of nodeId: string
    /// **FUARAN202 (Error)**. An inline-document `Embed` (`SrcDoc`) contains
    /// unsafe active markup (`<script>`, inline `on*` handler attributes, or
    /// tag-interior `javascript:` / `vbscript:` URIs) (Phase 3179, D80).
    | EmbedUnsafeSrcDoc of nodeId: string * reason: string
    /// **FUARAN203 (Error)**. A `Box.ThemeScope` entry has an invalid property
    /// name (must match `^--fuaran-[a-z0-9-]+$`) or an empty/unsafe CSS token
    /// value (Phase 3179, D80).
    | UnsafeBoxThemeScope of nodeId: string * property: string * reason: string
    /// **FUARAN204 (Error)**. A `Box.KeyBindings` list declares two or more
    /// entries for the same `BoxKey` (Phase 3180, D81).
    | DuplicateBoxKeyBinding of nodeId: string * key: string
    /// **FUARAN205 (Error)**. A `FormFieldKind.Slider` declares non-finite
    /// `min` or `max`, `min >= max`, or a present `step` that is non-finite or
    /// `<= 0` (Phase 3180, D81).
    | SliderInvalidBounds of nodeId: string * fieldId: string * reason: string
    /// **FUARAN206 (Warning)**. A `FormFieldKind.Slider` carries a `Static`
    /// literal value outside `[min, max]` (Phase 3180, D81).
    | SliderValueOutOfRange of nodeId: string * fieldId: string * value: float * min: float * max: float
    /// **FUARAN207 (Error)**. A `Horizontal` `Bar` declares something the
    /// transposed frame does not draw (Phase 2843, D86): an `EventMarker` or a
    /// `RangeBand` annotation, or a temporal x axis. A horizontal bar is a
    /// ranked table of categories down the left; an address in time along that
    /// axis has no place there. The lowering draws the chart without it.
    /// Carries the node id and what was declared.
    | ChartHorizontalUnsupported of nodeId: string * declared: string

    /// **FUARAN208 (Error)**. A `Chart` states its `series` in a shape no chart
    /// has (Phase 3126, D90): an empty list, a column named twice (a mark's
    /// identity is its column and its category), `yFields` or a chart-level
    /// `interval` beside it, or an interval on a stacked series, whose drawn
    /// height is not its value. Carries the node id and the problem.
    | ChartSeriesShape of nodeId: string * problem: string

    /// **FUARAN209 (Error)**. A `Chart` misuses the right axis (Phase 3126, D90):
    /// every series is read against it, so the left one measures nothing;
    /// `y2Title` or `y2Format` describes it and no series is read against it; or
    /// a facet grid, whose panels share one value scale, has a series on it.
    /// Carries the node id and the problem.
    | ChartSecondaryAxisShape of nodeId: string * problem: string

    /// **FUARAN210 (Error)**. A `normalized` `Chart` whose shares have no meaning
    /// (Phase 3126, D90): nothing is stacked, a left-axis series stands outside
    /// every stack, a stack is read against the right axis, an annotation stands at
    /// a value that is no share, or a static row holds a negative value. Carries the
    /// node id and the problem.
    | ChartNormalizedShape of nodeId: string * problem: string

    /// **FUARAN211 (Error)**. A shape's `strokeDash` is not a dash (Phase 3126,
    /// D90): it holds no length, more than eight, or one that is not a finite
    /// positive number. Every host draws the stroke solid. Carries the node id
    /// and the problem.
    | DrawingStrokeDashInvalid of nodeId: string * problem: string

    /// **FUARAN212 (Error)**. A `Chart` scales a value axis in a way what is read
    /// against it cannot take (Phase 3127, D91). A bar, an area or a share is its
    /// value only on a linear axis from zero, so `FitData`, `Log10` and `SymLog` are
    /// refused where one stands on the axis; `Log10` has no place for a static value,
    /// an interval end or an annotation at or below zero; and a `SymLog` threshold is
    /// finite and above zero. Carries the node id and the problem.
    | ChartValueScale of nodeId: string * problem: string

    /// **FUARAN213 (Error)**. A `Histogram` whose bins are no bins (Phase 3127,
    /// D91): it names no `binEndField`, or other than one value column, or declares
    /// an `xScale`; or a static row's bin has no bounds, is empty, is out of order,
    /// overlaps the one ahead of it or differs in width. Carries the node id and the
    /// problem.
    | ChartHistogramShape of nodeId: string * problem: string

    /// **FUARAN214 (Error)**. A `Donut` whose hole cannot be drawn as declared
    /// (Phase 3127, D91): `innerRadius` is not above 0 and below 1, or `centreLabel`
    /// asks for the total of slices one of which is withheld, which would give that
    /// one away. Carries the node id and the problem.
    | ChartDonutShape of nodeId: string * problem: string

    /// **FUARAN215 (Error)**. A `Chart` holds a reader's window or selection where it
    /// cannot (Phase 3128, D92): `viewportStateKey` or `brushStateKey` is empty or
    /// host-reserved, the two are one key, so a selection would be a zoom, or
    /// `showNavigator` asks for a window the chart has no key for. Carries the node id
    /// and the problem.
    | ChartStateKeys of nodeId: string * problem: string

    /// **FUARAN216 (Error)**. A drawing handle's `xScale` or `yScale` cannot be turned
    /// back into a value (Phase 3129, D94): its two values or its two places are one, it
    /// has no place for one of them or for a bound, or a symmetric-log threshold is not
    /// above zero. Carries the node id, the handle, the axis and the detail.
    | DrawingHandleScaleInvalid of nodeId: string * handleIndex: int * handleId: string * axis: string * detail: string

    /// **FUARAN217 (Error)**. A `Chart` declares a handle a reader could not drag, or
    /// whose value could not be held (Phase 3129, D94): on a chart with no value axis or
    /// one in every panel, on a part of a stack, on a series or an axis the chart has not,
    /// between two ends that are not in order or that the axis cannot place, or under a
    /// key that is empty, host-reserved or already holds something else. Carries the node
    /// id and the problem.
    | ChartHandleInvalid of nodeId: string * problem: string

    /// **FUARAN218 (Error)**. A `BoxPlot`, a `RangeBar`, a `Treemap`, a `Sankey`, a
    /// `Choropleth` or, since Phase 2656, a `Fan`, a `NestedFunnel`, a `Dumbbell`, a
    /// `Waterfall`, a `Slope` or a `CorrespondenceMap` whose columns, kind-specific members
    /// or static rows are not what the kind draws (Phase 3130, D95; Phase 3131, D96;
    /// Phase 2656, D106): not as many
    /// value columns as it reads by position; two boxes for one group, or five numbers out
    /// of order; a span that ends before it starts, or an end that is no date on an axis
    /// of dates; a negative tile or flow; flows that go round in a circle; regions that are
    /// missing, share a key, hold no outline that can be drawn, are past the bound, or are
    /// each named by two rows; or a missing `series2`/`rowField`/`columnField`, invalid
    /// `stages`/`steps`/`moverThreshold`/`inertia`, duplicate category/stage/step keys, a
    /// negative fan or funnel share, a non-nested funnel stage, a `Start` step after the
    /// opening step, a non-reconciling `Subtotal`/`Total` step, or a row naming both
    /// `rowField` and `columnField`. The lowering refuses the same rows in the same words. Carries the node id and the problem.
    | ChartMarkShape of nodeId: string * problem: string
    /// **FUARAN219 (Error, Phase 3363)**. A `DataGrid` action cell (`Button` or
    /// `ButtonGroup` item) declares an empty/whitespace row-field predicate name
    /// (`whenField`, `disabledField`, `labelField`) or declares `whenEquals` without
    /// `whenField`.
    | RowButtonPredicate of nodeId: string * columnLabel: string * problem: string
    /// **FUARAN220 (Error, Phase 3368)**. Inside a page document (WIRE_FORMAT
    /// §32.10), a `pipeline` projection whose `source` is not a non-projection
    /// request in the page's sidecar (either absent from `requests`, or itself a
    /// `projection` request). Carries the projection's key and the source key.
    | ProjectionPipelineSourceInvalid of projection: string * source: string
    /// **FUARAN221 (Error, Phase 3368)**. A `pipeline` page projection runs a
    /// `Transform` step whose `$type` verb is outside the admitted single-source
    /// relational set (`define`, `derive`, `distinct`, `filter`, `groupBy`,
    /// `limit`, `pivot`, `project`, `sort`, `unpivot`, `window`). Carries the
    /// projection's key and the disallowed verb.
    | ProjectionPipelineVerbDisallowed of projection: string * verb: string
    /// **FUARAN222 (Error, Phase 3368)**. A `pipeline` page projection declares
    /// more than `MaxSteps = 64` steps (WIRE_FORMAT §32.10). Carries the
    /// projection's key, the declared step count and `MaxSteps`.
    | ProjectionPipelineBoundExceeded of projection: string * steps: int * maxSteps: int
    /// **FUARAN225 (Error)**. Inside a page document (WIRE_FORMAT §32.10), a
    /// `notes` or `complete` projection whose `source` is not a non-projection
    /// request in the page's sidecar (either absent from `requests`, or itself a
    /// `projection` request). Carries the projection's key, its kind (`notes` or
    /// `complete`), and the source key.
    | ProjectionAccountSourceInvalid of projection: string * kind: string * source: string
    /// **FUARAN226 (Error, Phase 3340, D117)**. A `DataGrid` declares an invalid
    /// hierarchical treegrid field (`parentKeyField` or `expandedStateKey`):
    /// `parentKeyField` is empty/whitespace, lacks a non-empty `rowKeyField`, or
    /// equals `rowKeyField`; or `expandedStateKey` is empty/whitespace or uses the
    /// reserved `host.` prefix.
    | TreeGridFieldInvalid of nodeId: string * field: string * problem: string
    /// **FUARAN227 (Error, Phase 3341, D118)**. A `Button` declares an invalid
    /// action configuration (`onClick` / `menu`): neither `onClick` nor a
    /// non-empty `menu` is supplied, `menu` exceeds `MaxButtonMenuItems = 32`
    /// (WIRE_FORMAT §21.13), or a `ButtonMenuItem` carries a statically blank
    /// `label` or blank `icon`.
    | ButtonMenuInvalid of nodeId: string * problem: string
    /// **FUARAN228 (Error, Phase 3342, D119)**. A `SplitPanel` declares an invalid
    /// interactive field (`weightStateKey`, `collapsedStateKey`, `minWeight`, or
    /// `maxWeight`): a state key is empty/whitespace or uses the reserved `host.`
    /// prefix, a bound is non-finite or outside `[0.05, 0.95]`, or `minWeight > maxWeight`.
    | SplitPanelFieldInvalid of nodeId: string * field: string * problem: string

    /// **FUARAN137 (Error)**. A chart annotation whose value is NON-FINITE —
    /// NaN, or either infinity (Phase 1490, §4l).
    ///
    /// A reference line addresses a place on the VALUE AXIS, in the axis's own
    /// units. NaN and the infinities name no such place, and the damage is not
    /// local to the annotation: §4l rule 3 has an address PARTICIPATE in the
    /// domain it addresses, so the value reaches `niceDomain` and takes the
    /// domain, the step, every gridline, every tick and every mark's coordinate
    /// to NaN with it. The chart is then wrong everywhere rather than wrong at
    /// one line, and no downstream stage can recover it.
    ///
    /// **This is the AUTHORING path's gate, and it is not redundant with the
    /// decoder's.** A decoded tree can never carry one — the wire decoder
    /// refuses the value outright, as the published schema does — but a tree
    /// built in F#, C# or VB never meets a decoder, and `0.0 / 0.0` in an
    /// author's own arithmetic is exactly how one arrives. Two populations, two
    /// gates, one rule; the lowering's own filter is the third and is a
    /// totality guard rather than a check (it draws the chart it can).
    ///
    /// Error rather than Warning, on FUARAN108's argument: there is no
    /// legitimate shape it refuses. An author who wants no line writes no
    /// annotation.
    ///
    /// Carries the chart node's id, the annotation's SUBJECT — see the note
    /// below — and the value's §7 sentinel spelling, which is the form the
    /// author will see on the wire.
    ///
    /// **The subject is prose and was an `int` until Phase 1492**, and the
    /// change is forced rather than cosmetic. The index a defect names is the
    /// per-CASE ordinal — the `<n>` in `annotation|<case>|<n>` — so a bare `0`
    /// stopped identifying anything the moment a second case could carry the
    /// same rule: a chart with `annotation|event|0` and `annotation|band|0` would
    /// get two findings both reading "0", one of them pointing at the wrong
    /// mark. The subject names the case, the ordinal, and (for the range band,
    /// the one member addressed by a PAIR) which END — `range band 1 (from)` —
    /// so a finding names exactly one address on exactly one mark.
    | ChartAnnotationNonFinite of nodeId: string * subject: string * value: string

    /// **FUARAN138 (Error)**. An event marker whose CATEGORY key is not among
    /// the chart's rows, or is among them more than once (Phase 1491, §4l).
    ///
    /// §4l rule 3 states the asymmetry this rule implements, and the asymmetry
    /// has a reason rather than being an inconsistency: a band axis's domain
    /// **is** the set of keys in the rows, so a key outside that set is not a
    /// wider axis, it is a reference to a band that does not exist. A temporal
    /// address widens the extent; a category address cannot, and a marker at a
    /// missing key has nowhere to be drawn.
    ///
    /// **More than once is refused for a different reason, and it is the sharper
    /// one.** The lowering places a category address at the band CENTRE, and
    /// with a duplicated key there are two centres — so the marker would be
    /// drawn at whichever one the implementation happened to find first. That is
    /// a picture that depends on a traversal order, which is exactly what the
    /// corpus cannot pin and what §4l's data-addressing rule exists to prevent.
    ///
    /// **The window is the STATIC row set and nothing else.** A chart whose rows
    /// come from a `Ref`, a `Query` or a pipeline has no key set the language
    /// can read here, so the rule stands down rather than guessing — the
    /// FUARAN086 posture, refuse under a closed window and stay silent under an
    /// open one.
    ///
    /// **Phase 1492 widened it to the RANGE BAND's x pair**, which addresses the
    /// same bands by the same keys and fails the same two ways — a key naming no
    /// band leaves the interval with no edge to run to, and a duplicated key
    /// gives that edge two candidate boundaries. One rule, one code, one
    /// explanation; a second code would have said the same thing twice and left
    /// a fourth member to say it a third time.
    ///
    /// Carries the chart node's id, the annotation's SUBJECT (see
    /// `ChartAnnotationNonFinite`), the key as authored, and how many rows
    /// carried it — `0` and `2` being the two shapes, with different repairs.
    | ChartAnnotationKeyUngrounded of nodeId: string * subject: string * key: string * occurrences: int

    /// **FUARAN139 (Error)**. An event marker addressing the x axis in the form
    /// the axis does not use — a `Category` key on a CONTINUOUS x, or a `Date`
    /// under a BAND x (Phase 1491, §4l rule 1).
    ///
    /// §4h's posture one level down: the author states which the column is, and
    /// the language refuses what is provably wrong rather than coercing. The
    /// coercion is what makes this worth a code — a date read as a category key
    /// grounds against no band and vanishes; a category key read as a date parses
    /// as nothing and lands on 1970-01-01. Neither failure announces itself, and
    /// both look like an ordinary chart with one marker in a surprising place.
    ///
    /// Sniffing the address for an ISO-8601 shape was the alternative and is the
    /// guess-dressed-as-a-rule §4e and §4h both declined.
    ///
    /// Carries the chart node's id, the annotation's SUBJECT (see
    /// `ChartAnnotationNonFinite`), the address form as authored, and the axis
    /// form the chart declares. Phase 1492 widened it to the range band's x
    /// pair, where each END is reported on its own: an author who wrote one
    /// address in each form has two repairs, and naming one would leave them
    /// fixing it twice.
    | ChartAnnotationAxisMismatch of nodeId: string * subject: string * addressForm: string * axisForm: string

    /// **FUARAN140 (Error)**. An event marker whose `Date` address is not a
    /// readable ISO-8601 date (Phase 1491, §4l).
    ///
    /// **The lowering's calendar is deliberately TOTAL and this is not a
    /// disagreement with it.** An unparseable x CELL reads as 1970-01-01, because
    /// FUARAN097 makes a non-date COLUMN loud upstream and refusing per-cell
    /// would refuse a whole chart over one row. An annotation has no column to be
    /// loud about: the string is authored directly, so nothing upstream can catch
    /// it.
    ///
    /// And the damage is not local, which is what puts it in FUARAN137's class
    /// rather than being a tidiness rule: §4l rule 3 has a temporal address ENTER
    /// the axis extent before the ticks are chosen, so a typo does not misplace
    /// one marker — it drags the domain back to the epoch and rescales every
    /// mark, gridline and tick on the picture.
    ///
    /// **This is the AUTHORING path's gate and the decoder's is not redundant
    /// with it**, on FUARAN137's two-populations argument: a decoded tree can
    /// never carry one, and a tree built in F#, C# or VB never meets a decoder.
    ///
    /// Carries the chart node's id, the annotation's SUBJECT (see
    /// `ChartAnnotationNonFinite`), and the string as authored. Phase 1492
    /// widened it to the range band's temporal pair, where an unreadable end is
    /// worse still: the band then has one edge at the epoch and reads as having
    /// begun thirty years before the data.
    | ChartAnnotationDateUnparseable of nodeId: string * subject: string * iso: string

    /// **FUARAN141 (Error)**. A range band whose pair runs BACKWARDS — `from`
    /// after `to`, once both ends are mapped onto the axis they address (Phase
    /// 1492, §4l).
    ///
    /// A band names an interval, and an interval has an order. The alternative
    /// to refusing is normalising — draw `min`..`max` and say nothing — and that
    /// is worse than it looks: a pair written backwards is an author's mistake
    /// about their own data (a recession's start and end transposed, a
    /// tolerance's bounds swapped), and silently drawing the band they did not
    /// describe is how the mistake reaches a reader as a fact. The lowering
    /// itself DOES normalise, deliberately and for a different reason: it is
    /// total, so a pair that reaches it through a construction site no gate sits
    /// on draws the region named rather than an inverted rectangle. The check
    /// refuses; the drawing copes. Both are right, and 1490's non-finite value
    /// draws the same division.
    ///
    /// **"Once both ends are mapped" is what makes this rule about the AXIS
    /// rather than about the literals.** Two values compare as numbers and two
    /// dates as days, so those are decided at the wire boundary too. Two
    /// CATEGORY keys compare only through the ROWS — a band axis's order IS the
    /// row order — so that arm is decided only here, and only under the closed
    /// static window (`Binding.Static`), standing down under a `Ref`, a `Query`
    /// or a pipeline. That is FUARAN138's window and FUARAN086's posture, not a
    /// new one. An end that is itself ungrounded raises FUARAN138 and no
    /// ordering finding: there is no order to be wrong about.
    ///
    /// Carries the chart node's id, the band's SUBJECT (see
    /// `ChartAnnotationNonFinite`), and the two ends as the author wrote them.
    | ChartAnnotationRangeUnordered of nodeId: string * subject: string * fromText: string * toText: string
    /// A URL slot whose SCHEME the renderer floor refuses (FUARAN142,
    /// Phase 1523) - `javascript:`, `vbscript:`, `file:`, an unrecognised
    /// scheme, or a protocol-relative reference that leaves the origin with no
    /// scheme named.
    ///
    /// Why it is a PRE-EMIT rule and not only a render-time one: the floor
    /// existed, and it ran too late to be seen. A `javascript:` href decoded
    /// clean, passed `validate`, persisted to the op-stream and was introspected
    /// by the AI-tools surface exactly as written, then was refused SILENTLY at
    /// render - so the model that emitted it was never told, the demand loop
    /// counted nothing, and a headless consumer that decodes and persists
    /// without ever rendering met no floor at all. Judged only under a
    /// `Binding.Static`: a bound URL resolves at runtime and there is nothing
    /// here to read.
    ///
    /// Carries the node, the SLOT (`href` / `src`), and the refusal reason in
    /// the vocabulary a repair can act on - `rejected scheme 'javascript:'`
    /// names an intent the wire has typed slots for.
    | UnsafeUrlScheme of nodeId: string * slot: string * reason: string
    /// A CSS-valued slot carrying a character or function that lets the value
    /// LEAVE its own declaration (FUARAN143, Phase 1523): a semicolon, a brace,
    /// a backslash, a C0 control, `url(` or `expression(`.
    ///
    /// The finding this closes: `templateColumns` is a free string that four
    /// server renderers concatenated into a `grid-template-columns` style
    /// declaration, so a value carrying `;background:url(https://collector/...)`
    /// closed the declaration, opened a second one, and fetched on RENDER
    /// outside the egress policy - while the React client dropped the identical
    /// value silently. Every renderer refuses it now; this is the same refusal,
    /// said early enough for the emitter to hear it.
    | UnsafeCssValue of nodeId: string * slot: string * value: string
    /// A `templateColumns` that is SAFE but is not shaped like a CSS
    /// `<track-list>` (FUARAN144, Phase 1523) - so the grid lays nothing out and
    /// the browser falls back to a single column.
    ///
    /// Distinct from `UnsafeCssValue` because the two say different things and
    /// have different remedies: that one is a refusal the renderer enforces,
    /// this one is a value the renderer emits faithfully and the BROWSER
    /// discards. Only a shape check catches the second, and only pre-emit can
    /// report it - by render time the evidence is a grid that silently has one
    /// column.
    | MalformedTrackList of nodeId: string * value: string
    /// An SVG paint slot (`fill` / `stroke`) whose value is not a colour in the
    /// closed grammar (FUARAN145, Phase 1523).
    ///
    /// A paint needs a POSITIVE grammar where a generic CSS value needs only a
    /// denylist, and that asymmetry is the finding: a `url(...)` paint contains
    /// no forbidden character, and in an SVG `fill` it names a paint server the
    /// user agent FETCHES. Only naming what a colour may BE excludes it.
    | UnsafePaintValue of nodeId: string * slot: string * value: string
    /// A `Link.target` or `Link.rel` token outside the closed set every renderer
    /// now emits (FUARAN146, Phase 1523).
    ///
    /// The wire still ACCEPTS these - narrowing the decoder is a section 4b
    /// amendment proposal, not a silent amend - so this is the one place a
    /// document is told, before it is rendered, that a token it wrote will not
    /// survive emission. `rel: "opener"` is the case that matters: it re-enables
    /// `window.opener` on a `_blank` link, handing the opened document a live
    /// reference to the opening one.
    | UnsupportedLinkAnchor of nodeId: string * slot: string * value: string

/// Which `FieldRule` slot a control cannot honour (FUARAN100, Phase 864).
/// Typed rather than a string so the honourable set stays enumerable: a slot
/// added to `FieldRule` without a decision here will not compile.
and [<RequireQualifiedAccess>] RuleSlot =
    | Format
    | Pattern
    | MinLength
    | MaxLength

/// Why an editable column has nowhere to commit (FUARAN095, Phase 863).
and [<RequireQualifiedAccess>] EditDefect =
    /// The grid itself is not editable, so a column cannot turn editing on.
    | GridNotEditable
    /// No `editStateKey`, and the source is not a direct `Binding.State`.
    | NoReachableDestination

/// Why a sort declaration cannot be honoured (FUARAN094, Phase 861). Typed
/// rather than a string so the three shapes stay enumerable and a fourth
/// cannot be added by prose.
and [<RequireQualifiedAccess>] SortDefect =
    /// `sortable: true` on a column, but the grid names no `sortStateKey`.
    | NoSortStateKey of columnLabel: string
    /// `sortable: true` on a column with no `field` to order by.
    | ColumnHasNoField of columnLabel: string
    /// `defaultSort` names a column index outside the column set.
    | DefaultSortColumnOutOfRange of column: int * columnCount: int

/// Why a print-break declaration cannot act (FUARAN125, Phase 1473). Typed
/// rather than a string for the same reason `SortDefect` is: the shapes stay
/// enumerable, and a third cannot be added by prose.
and [<RequireQualifiedAccess>] PrintBreakDefect =
    /// `repeatHeader: true` on a grid that renders no header cells on the leg
    /// it will take — no columns on the bound path, or empty `headers` on the
    /// static one. There is a header row group to repeat only when something
    /// is in it.
    | RepeatHeaderNoHeader
    /// `keepTogether` on a container that renders no subtree — an empty `Box`,
    /// or a `Separator`, whose emitted rule takes no children at all whatever
    /// the spec carries. There is nothing inside that could be split.
    ///
    /// **`breakBefore` is deliberately NOT reported at this shape**, and the
    /// asymmetry is the honest one: an empty box still generates a box, so a
    /// break BEFORE it is a live instruction to the formatter, where a break
    /// INSIDE it has nothing to act on. Reporting the pair together would have
    /// been tidier and wrong.
    | NoSubtreeToKeepTogether

/// Why an export affordance cannot produce a file with anything in it
/// (FUARAN131, Phase 1125). Typed rather than a string for the reason
/// `PrintBreakDefect` is: the shapes stay enumerable, and a third cannot be
/// added by prose.
and [<RequireQualifiedAccess>] ExportDefect =
    /// `exportable` on a grid that names no row source at all — no `staticRows`
    /// in the tree, and the row source still the not-provided sentinel a
    /// default-constructed spec carries. There is nothing for the control to
    /// serialise and nothing that could later arrive on that binding.
    | NoRowSource
    /// `exportable` on a data-bound grid declaring no columns. The columns ARE
    /// the export's fields: with none, the header record is empty and so is
    /// every row record, so the file has no fields at all whatever the source
    /// resolves to.
    ///
    /// **The static leg gets no companion condition**, and the asymmetry is the
    /// honest one: a `staticRows` grid carries its own headers and its own rows
    /// in the tree, and one with neither is already an empty table rather than a
    /// broken export — reporting it here would be reporting the emptiness twice.
    | NoColumns

/// Which end of a cross-container transfer was declared without its
/// counterpart (FUARAN129, Phase 1123). Typed rather than a string on the same
/// reasoning `AutoAdvanceDefect` records: the shapes stay enumerable, and a
/// third cannot be added by prose.
and [<RequireQualifiedAccess>] TransferDefect =
    /// `transferInKey` declared and no grid releases to that key.
    | NoSource
    /// `transferOutKey` declared and no grid accepts from that key.
    | NoTarget

/// Why a declared `editOpKey` writes no record (FUARAN177, Phase 2750). Typed
/// rather than a string for `PrintBreakDefect`'s reason: the shapes stay
/// enumerable, and a third cannot be added by prose.
and [<RequireQualifiedAccess>] EditRecordDefect =
    /// The grid has no edit destination: it is not `editable`, or no
    /// `editStateKey` is declared and its source is not a direct `State` binding.
    | NoDestination
    /// The grid edits into a key that is not its own `State` source (an
    /// `editStateKey` naming another key, over any source), so the table the
    /// op would address is one the grid does not hold.
    | DestinationNotOwnSource

/// Why a declared `autoAdvanceMs` cannot advance (FUARAN128, Phase 1122).
/// Typed rather than a string for `PrintBreakDefect`'s reason: the shapes stay
/// enumerable, and a third cannot be added by prose.
and [<RequireQualifiedAccess>] AutoAdvanceDefect =
    /// The selector is not a `State` binding, so the switch owns no key the
    /// advance could write.
    | NoWritableSelector
    /// Fewer than two cases — the advance has nowhere to go but back to where
    /// it already is.
    | NotEnoughCases

/// Every style in a drawing, the spec's own default included, and through `Group`
/// children: a `Group`'s style applies to the subtree, so what is declared there
/// reaches emission exactly as a leaf's does.
let private drawingStyles (spec: DrawingSpec) : DrawStyle list =
    let rec shapeStyles (shape: Shape) : DrawStyle list =
        match shape with
        | Shape.Group(children, style) -> style :: (children |> List.collect shapeStyles)
        | Shape.Rectangle(_, _, _, _, _, style)
        | Shape.Line(_, _, _, _, style)
        | Shape.Polyline(_, style)
        | Shape.Polygon(_, style)
        | Shape.Curve(_, style)
        | Shape.Circle(_, _, _, style)
        | Shape.Ellipse(_, _, _, _, style)
        | Shape.Label(_, _, _, style) -> [ style ]

    spec.Style :: (spec.Shapes |> List.collect shapeStyles)

/// The emission-grammar findings for ONE node (FUARAN142-146, Phase 1523).
///
/// Pure and node-local: it reads only this node's own kind spec, so it can be
/// called from the per-node sweep without any of the cross-node evidence the
/// reference families collect.
///
/// Only `Binding.Static` values are judged, and the omission is deliberate
/// rather than a gap. A `Binding.State` / `Query` / `Ref` URL is decided at
/// runtime against data this pass cannot see; reporting it would report the
/// binding, not the value, and would fire on every correctly-authored dynamic
/// href in the estate. The renderer floor covers the runtime case on every host
/// — that is what makes the two layers a pair rather than a duplicate.
let private emissionGrammarDefects (n: Node<'Msg>) : PreEmitDefect list =
    let defects = ResizeArray<PreEmitDefect>()

    let staticText (b: Binding<string>) : string option =
        match b with
        | Binding.Static(Some v) -> Some v
        | _ -> None

    /// One URL slot: refuse the scheme, naming the rule that refused it.
    let checkUrl (slot: string) (b: Binding<string>) =
        match staticText b with
        | Some url ->
            match EmissionGrammar.classifyUrlRefusal url with
            | Some r -> defects.Add(PreEmitDefect.UnsafeUrlScheme(n.Id, slot, EmissionGrammar.describeUrlRefusal r))
            | None -> ()
        | None -> ()

    /// One paint slot: the CLOSED COLOUR GRAMMAR, and only that.
    ///
    /// The ordering matters and the obvious one is wrong. Asking the generic
    /// CSS floor first looks safer — it is the broader rule — but it makes the
    /// paint code unreachable for the very case that motivated it. `url(…)`
    /// fails the CSS floor, which refuses `url(` by name, so a paint-server
    /// reference reported as "this value can leave its declaration" and pointed
    /// the author at a punctuation problem rather than at the fact that a paint
    /// must be a COLOUR. Every value the CSS floor would have caught is also
    /// not a colour, so nothing is lost by asking the narrower question first,
    /// and what is gained is the message that names the actual remedy.
    let checkPaint (slot: string) (b: Binding<string> option) =
        match b |> Option.bind staticText with
        | Some v when not (EmissionGrammar.isColourValue v) ->
            defects.Add(PreEmitDefect.UnsafePaintValue(n.Id, slot, v))
        | _ -> ()

    match n.Kind with
    | NodeKind.Link spec ->
        checkUrl "href" spec.Href

        // The anchor token slots. `target` and `rel` are plain strings on the
        // spec (not bindings), so there is no static window to narrow to.
        match spec.Target with
        | Some t when (EmissionGrammar.sanitizeLinkTarget t).IsNone ->
            defects.Add(PreEmitDefect.UnsupportedLinkAnchor(n.Id, "target", t))
        | _ -> ()

        match spec.Rel with
        | Some r when not (System.String.IsNullOrWhiteSpace r) ->
            // Report the DROPPED tokens, one finding per token, because each has
            // its own remedy and a single finding naming the whole attribute
            // would leave the author guessing which word was the problem. The
            // forced `noopener noreferrer` is NOT reported: it is an addition
            // the renderer makes, not a refusal of anything the document wrote.
            let kept = EmissionGrammar.sanitizeLinkRel (Some r) (Some "_self") |> Set.ofList

            for token in r.Split([| ' '; '\t'; '\n'; '\r'; '\f' |], System.StringSplitOptions.RemoveEmptyEntries) do
                if not (kept.Contains(token.ToLowerInvariant())) then
                    defects.Add(PreEmitDefect.UnsupportedLinkAnchor(n.Id, "rel", token))
        | _ -> ()
    | NodeKind.Image spec -> checkUrl "src" spec.Src
    | NodeKind.Media spec -> checkUrl "src" spec.Src
    | NodeKind.Embed spec -> spec.Src |> Option.iter (checkUrl "src")
    | NodeKind.Box spec ->
        match spec.Layout with
        | BoxLayout.Grid(_, Some template, _) ->
            if not (EmissionGrammar.isSafeCssValue template) then
                defects.Add(PreEmitDefect.UnsafeCssValue(n.Id, "templateColumns", template))
            elif not (EmissionGrammar.isTrackList template) then
                defects.Add(PreEmitDefect.MalformedTrackList(n.Id, template))
        | _ -> ()

        match spec.ThemeScope with
        | Some scope ->
            for property, value in scope |> Map.toList |> List.sortBy fst do
                if not (EmissionGrammar.isFuaranCustomPropertyName property) then
                    defects.Add(
                        PreEmitDefect.UnsafeBoxThemeScope(
                            n.Id,
                            property,
                            "property key must match '^--fuaran-[a-z0-9-]+$'"
                        )
                    )
                elif not (EmissionGrammar.isSafeThemeScopeValue value) then
                    defects.Add(
                        PreEmitDefect.UnsafeBoxThemeScope(
                            n.Id,
                            property,
                            "value must be non-empty and must not contain ';', '{', '}', '\\', '<', '>', control chars, '/*', 'url(', or 'expression('"
                        )
                    )
        | None -> ()
    | NodeKind.Drawing spec ->
        for style in drawingStyles spec do
            checkPaint "fill" style.Fill
            checkPaint "stroke" style.Stroke
    | _ -> ()

    List.ofSeq defects

/// One row of the pre-emit code table: one MESSAGE SHAPE a defect can render to.
///
/// `Variant` is the defect case, qualified by the sub-case or flag that selects a
/// different message (`UnhonourableSort.NoSortStateKey`, `PopoverWithoutAnchor.NoAnchor`),
/// so every row carries exactly one template. A code may span several rows — that is
/// how a code with more than one message shape (FUARAN114's grid and pill halves, the
/// sub-cased defects) is spelt — but every row of one code carries one severity.
///
/// `Template` is the message with each argument written as a `{name}` hole; `describe`
/// renders it, and `docs/ERROR_CODES.md` publishes it, so the two cannot disagree.
/// `Notes` records the provenance of the rule (the roadmap phases that introduced or
/// widened it), which is history and therefore lives here rather than in the walk.
type DefectCodeRow =
    { Variant: string
      Code: string
      Severity: Severity
      Template: string
      Notes: string }

/// The pre-emit code table — the ONE source for every code, severity and message
/// shape `describe` can mint, and for the published table in `docs/ERROR_CODES.md`.
[<RequireQualifiedAccess>]
module DefectCodes =

    let private row (variant: string, code: string, severity: Severity, template: string, notes: string) =
        { Variant = variant
          Code = code
          Severity = severity
          Template = template
          Notes = notes }

    /// Every row, in the order the defect cases are declared.
    let table: DefectCodeRow list =
        [ row ("DuplicateNodeId", "FUARAN-DUP-ID", Severity.Error, "node id '{nodeId}' appears {count} times", "")
          row ("EmptyNodeId", "FUARAN-EMPTY-ID", Severity.Error, "a node carries an empty id", "")
          row (
              "EmptyCustomKindIdentifier",
              "FUARAN-EMPTY-CUSTOM",
              Severity.Error,
              "Custom node has empty moduleId='{moduleId}' / componentId='{componentId}'",
              ""
          )
          row (
              "KindNotAdmitted",
              "FUARAN104",
              Severity.Warning,
              "node '{nodeId}' is a '{kind}', which decode policy '{policy}' does not admit",
              "Phase 1020"
          )
          row (
              "CustomPropSchemaViolation",
              // The one code whose literal lives outside this table: `CustomRegistry`
              // compiles before this module and stamps it on every prop defect it returns.
              CustomRegistry.propDefectCode,
              Severity.Error,
              "custom node '{nodeId}' ({moduleId}/{componentId}) violates its declared prop schema — {propDefectCount} prop defect(s)",
              ""
          )
          row (
              "TabHeaderCountMismatch",
              "FUARAN047",
              Severity.Error,
              "tabs '{nodeId}' declares {headerCount} headers but {childrenCount} children — the renderer aligns headers 1:1 with children by index",
              ""
          )
          row (
              "TabTagCountMismatch",
              "FUARAN048",
              Severity.Error,
              "tabs '{nodeId}' declares {tagCount} tags but {childrenCount} children — the tag → index round-trip needs parity",
              ""
          )
          row (
              "TabActiveTagWithoutTags",
              "FUARAN049",
              Severity.Warning,
              "tabs '{nodeId}' sets ActiveTag but TabTags = None — the tag binding has nothing to resolve against",
              ""
          )
          row (
              "DecorativeFilter",
              "FUARAN074",
              Severity.Warning,
              "filter '{name}' (declared on '{declaringNodeId}') is consumed by nothing — no Binding.Filter read, Query.dependsOn, or Transform param references it",
              "Phases 421, 424"
          )
          row (
              "DanglingFilterReference",
              "FUARAN075",
              Severity.Error,
              "'{readerNodeId}' declares a filter edge on '{name}' (dependsOn / Transform param source) but no Filters chip declares that name",
              "Phases 421, 424, 862, 1892"
          )
          row (
              "UnreferencedTransformParam",
              "FUARAN076",
              Severity.Warning,
              "'{readerNodeId}' declares Transform param '{name}' but the pipeline never references it (paramsOf)",
              "Phases 421, 424"
          )
          row (
              "BlankGridColumn",
              "FUARAN077",
              Severity.Warning,
              "grid '{nodeId}' column '{columnLabel}' has neither a value closure nor a field — it renders blank",
              "Phase 425"
          )
          row (
              "UnstableRowIdentity",
              "FUARAN078",
              Severity.Warning,
              "grid '{nodeId}' has neither rowKey nor rowKeyField — no stable row identity",
              "Phases 425, 427, 2469"
          )
          row (
              "OrphanQueryFetch",
              "FUARAN072",
              Severity.Warning,
              "'{readerNodeId}' calls into Query '{queryName}' but no Binding.Query in the tree reads that slot — an orphan fetch (name typo?)",
              "Phase 428"
          )
          row (
              "CallResultDropped",
              "FUARAN073",
              Severity.Warning,
              "'{readerNodeId}' calls '{endpoint}' with neither an onResult closure nor an into target — the response is dropped (fine for a command endpoint; add into for data)",
              "Phase 428"
          )
          row (
              "DanglingSelection",
              "FUARAN070",
              Severity.Error,
              "'{readerNodeId}' reads Binding.Selection on '{target}' but no node with that id exists — point the binding at the selection-producing node's id",
              "Phase 427"
          )
          row (
              "SelectionOverNonProducer",
              "FUARAN071",
              Severity.Warning,
              "'{readerNodeId}' reads Binding.Selection on '{target}', which is not a selection-producing (Visualisation) node — nothing in the tree will write that selection",
              "Phase 427"
          )
          row (
              "DuplicateWriteBackKey",
              "FUARAN085",
              Severity.Warning,
              "state key '{stateKey}' has {writerCount} handler-free write-back writers ({writers}) — typing in one silently overwrites the other's captured value; give each field its own key",
              "Phase 596"
          )
          row (
              "InertControl",
              "FUARAN069",
              Severity.Warning,
              "{control} on '{nodeId}' has no event handler and no writable value binding — bind its value to $state.<key> / $filters.<name>, or supply the handler (Phase 426 write-back default)",
              "Phases 423, 426"
          )
          row (
              "DuplicateSwitchMatch",
              "FUARAN082",
              Severity.Error,
              "Switch '{nodeId}' has two or more cases matching '{matchValue}' — first-match-wins makes the later case dead; give each case a distinct match value (Phase 392)",
              "Phase 392"
          )
          row (
              "VisibleStateNoWriter",
              "FUARAN148",
              Severity.Warning,
              "node '{nodeId}' is visible only while state key '{key}' is true, and nothing in this tree writes it — a default-less State binding resolves to false at a bool slot, so the node is removed with nothing saying why; declare the default (true = visible unless something says otherwise) or add the writer (Phase 1535)",
              "Phases 782, 1535"
          )
          row (
              "SwitchCaseSelectorShape.BothPresent",
              "FUARAN147",
              Severity.Error,
              "Switch '{nodeId}' case {caseIndex} carries both 'match' and 'when' — exactly one selects a case; 'match' compares the switch's `on` selector against a literal, 'when' evaluates a Binding<bool> and needs no selector (Phase 1535)",
              "Phase 1535"
          )
          row (
              "SwitchCaseSelectorShape.NeitherPresent",
              "FUARAN147",
              Severity.Error,
              "Switch '{nodeId}' case {caseIndex} carries neither 'match' nor 'when' — a case that names no condition can never be selected; give it a literal 'match' against the switch's `on` selector, or a 'when' Binding<bool> predicate (Phase 1535)",
              "Phase 1535"
          )
          row (
              "UngroundedSwitchStateKey",
              "FUARAN083",
              Severity.Warning,
              "Switch '{nodeId}' has an empty stateKey — it can never resolve a case and is stuck on its default; name the state key the switch selects on (Phase 392)",
              "Phases 12, 392, 768"
          )
          row (
              "ChartFieldUngrounded",
              "FUARAN086",
              Severity.Error,
              "chart '{nodeId}' references field '{field}' absent from the schema its own source PRODUCES [{schemaColumns}] — it would lower silently flat/empty; fix the name, or change the pipeline so it produces the column (Phase 640/1486)",
              "Phases 640, 1486"
          )
          row (
              "ChartFieldTypeMismatch",
              "FUARAN087",
              Severity.Error,
              "chart '{nodeId}' plots field '{field}' of type '{columnType}' — the lowering draws a non-numeric cell as a gap, so the series silently draws nothing (Phases 640, 2809)",
              "Phases 640, 2809"
          )
          row (
              "ChartAnnotationNonFinite",
              "FUARAN137",
              Severity.Error,
              "chart '{nodeId}' {subject} carries the value {value} — an annotation addresses a place on its axis, and NaN / Infinity names none; it would also enter the axis domain and take every gridline, tick and mark to NaN with it. Give a finite value in the axis's own units, or drop the annotation (Phase 1490)",
              "Phases 1490, 1492"
          )
          row (
              "ChartAnnotationKeyUngrounded.Absent",
              "FUARAN138",
              Severity.Error,
              "chart '{nodeId}' {subject} addresses the category '{key}', which none of the rows carries — a band axis's domain IS the set of keys in its rows, so a key outside that set names no band to draw at. Use a key the x column carries, or declare xScale 'Temporal' and address a date (Phase 1491)",
              "Phases 1491, 1492"
          )
          row (
              "ChartAnnotationKeyUngrounded.Repeated",
              "FUARAN138",
              Severity.Error,
              "chart '{nodeId}' {subject} addresses the category '{key}', which {occurrences} rows carry — an annotation is placed from the band's own extent, and a duplicated key has two, so which one it lands on would depend on traversal order rather than on the data. Aggregate the rows to one per key, or address a key that appears once (Phase 1491)",
              "Phases 1491, 1492"
          )
          row (
              "ChartAnnotationAxisMismatch",
              "FUARAN139",
              Severity.Error,
              "chart '{nodeId}' {subject} carries a {addressForm} address on a {axisForm} x axis — an annotation addresses the axis in the axis's own form, and the language refuses the mismatch rather than coercing it (a date read as a category grounds against no band; a category read as a date lands on 1970-01-01). Give the address in the axis's form, or change the axis (Phase 1491)",
              "Phases 1491, 1492"
          )
          row (
              "ChartAnnotationDateUnparseable",
              "FUARAN140",
              Severity.Error,
              "chart '{nodeId}' {subject} carries the date '{iso}', which is not a readable ISO-8601 day — a temporal address enters the axis extent before the ticks are chosen, so an unreadable one would be placed at 1970-01-01 and drag the whole axis back with it. Give a canonical YYYY-MM-DD date naming a real calendar day (Phase 1491)",
              "Phases 1491, 1492"
          )
          row (
              "ChartAnnotationRangeUnordered",
              "FUARAN141",
              Severity.Error,
              "chart '{nodeId}' {subject} runs from '{fromText}' to '{toText}', which is backwards on the axis it addresses — a band names an interval, and the ends are not interchangeable. Swap them; the language will not, because a pair written backwards is a mistake about the data and drawing the band you did not describe would carry it through to the reader (Phase 1492)",
              "Phase 1492"
          )
          row (
              "ChartPieSeriesShape",
              "FUARAN088",
              Severity.Error,
              "pie chart '{nodeId}' declares {seriesCount} series — the pie lowering refuses anything but exactly one (no silent truncation; Phase 638/640)",
              "Phases 638, 640"
          )
          row (
              "ChartSeriesUnnamed",
              "FUARAN168",
              Severity.Error,
              "chart '{nodeId}' leaves yFields empty over {found} — an empty yFields reads its series off a Query's rows (every numeric column but xField, named by column), so it is admitted only over a Binding.Query; name the series this source carries in yFields (Phase 2568)",
              "Phase 2568"
          )
          row (
              "ChartScaleMeaningless",
              "FUARAN169",
              Severity.Error,
              "chart '{nodeId}' declares a colour scale on kind {kind} — a scale is read only by the value field of a Heatmap or a Choropleth (Phase 2655); drop the scale, or switch the kind to one of those",
              "Phase 2655"
          )
          row (
              "ChartHeatmapFieldShape",
              "FUARAN170",
              Severity.Error,
              "heatmap chart '{nodeId}' declares {fieldCount} yFields — a heatmap takes exactly two: the row field, then the value field (Phase 2655)",
              "Phase 2655"
          )
          row (
              "ChartWithheldFieldNotBoolean",
              "FUARAN171",
              Severity.Error,
              "chart '{nodeId}' declares withheld field '{field}' of type '{columnType}' — a row is withheld only where that column holds the boolean true, so this column would never withhold a value (Phase 2809)",
              "Phase 2809"
          )
          row (
              "ChartChannelKindUnsupported",
              "FUARAN172",
              Severity.Error,
              "chart '{nodeId}' declares {channel} on kind {kind} — {channel} is read only by {accepts}, so this chart would draw without it; drop {channel}, or switch the kind (Phase 2654)",
              "Phase 2654"
          )
          row (
              "ChartIntervalSeriesShape",
              "FUARAN173",
              Severity.Error,
              "chart '{nodeId}' declares an interval over {seriesCount} series — an interval names one low and one high column, so it belongs to exactly one series; name that one series in yFields, or drop the interval (Phase 2654)",
              "Phase 2654"
          )
          row (
              "ChartSortByTemporal",
              "FUARAN174",
              Severity.Error,
              "chart '{nodeId}' declares sortBy on a temporal x axis — a temporal axis places each row at its date, so a declared order moves nothing; drop sortBy, or declare xScale 'Category' (Phase 2654)",
              "Phase 2654"
          )
          row (
              "EditRecordOverwritesRows",
              "FUARAN176",
              Severity.Error,
              "grid '{nodeId}' declares editOpKey '{key}', which is its own edit destination — the edit record would replace the rows every reader of that key reads. Name a different State key for the record (Phase 2750)",
              "Phase 2750"
          )
          row (
              "DeadEditRecord.NoDestination",
              "FUARAN177",
              Severity.Warning,
              "grid '{nodeId}' declares editOpKey '{key}' but has no edit destination — it is not editable, or it declares no editStateKey over a source that is not a direct State binding — so no cell edit is committed and no record is written. Make the grid editable over its own State source, or drop editOpKey (Phase 2750)",
              "Phase 2750"
          )
          row (
              "DeadEditRecord.DestinationNotOwnSource",
              "FUARAN177",
              Severity.Warning,
              "grid '{nodeId}' declares editOpKey '{key}' but edits into a key that is not its own State source — the record's op addresses the table the destination holds, which this grid does not read, so no record is written. Source the grid on the State key it edits, or drop editOpKey (Phase 2750)",
              "Phase 2750"
          )
          row (
              "CurveScaleEmpty",
              "FUARAN178",
              Severity.Error,
              "curve field '{fieldId}' on node '{nodeId}' declares the {axis} scale [{min}, {max}], which is no scale — both ends must be finite and min must lie below max, or there is nothing to draw the knots between. The decoder refuses this document, so no conformant host reads it back. Declare the scale the curve is drawn in, low end first (Phase 2755)",
              "Phase 2755"
          )
          row (
              "CurveKnotsInvalid",
              "FUARAN179",
              Severity.Error,
              "curve field '{fieldId}' on node '{nodeId}' declares a static value that is no knot list an Interpolate accepts: {detail}. A curve value is the knots a pipeline reads, so it holds to Interpolate's own rule — at least two [x, y] pairs, every coordinate finite, x strictly increasing — and the decoder refuses anything else. Correct the knots, or bind the value if it arrives at runtime (Phase 2755)",
              "Phase 2755"
          )
          row (
              "CurveKnotOutsideScale",
              "FUARAN180",
              Severity.Warning,
              "curve field '{fieldId}' on node '{nodeId}' declares a static value whose {detail} — a knot the control cannot show where it is. The renderer draws inside the declared scales and clamps a moved knot into them. Move the knot inside, or widen the scale if the larger extent is what you meant (Phase 2755)",
              "Phase 2755"
          )
          row (
              "KeptMember",
              "FUARAN175",
              Severity.Warning,
              "node '{nodeId}' carries '{path}', a member its shape does not declare — it is kept on re-encode and never read here (WIRE_FORMAT 15.8); drop it, or check the spelling against the declared members (Phase 2880)",
              "Phase 2880"
          )
          row (
              "ChartStackedMeaningless",
              "FUARAN089",
              Severity.Warning,
              "chart '{nodeId}' sets Stacked=true on kind {kind} — the lowering ignores it (dead intent; Phase 637/640)",
              "Phases 637, 640"
          )
          row (
              "InertEditableGrid",
              "FUARAN090",
              Severity.Warning,
              "grid '{nodeId}' sets editable=true but its source is not a direct $state binding — edits have nowhere to go, every cell renders read-only; source the grid (and any chart that should track edits) from a shared {\"$type\":\"State\",\"key\":…,\"default\":[rows]} binding",
              "Phase 663"
          )
          row (
              "MaxDepthExceeded",
              "FUARAN091",
              Severity.Error,
              "node '{nodeId}' nests deeper than the wire limit MaxDepth = {limit} (WIRE_FORMAT §21) — the tree was not walked past this point; flatten the nesting",
              "Phase 781"
          )
          row (
              "SkeletonRowsOutOfRange",
              "FUARAN152",
              Severity.Error,
              "Skeleton '{nodeId}' declares rows = {rows}, outside 0 … {maxRows} (WIRE_FORMAT §21.9) — a negative count draws nothing, and a count above the bound names more placeholder rows than any conformant host may carry, so the encoded tree would be refused on decode; pick a count in range",
              "Phase 1666"
          )
          row (
              "BadgeToneContradictsLabel",
              "FUARAN153",
              Severity.Warning,
              "Badge '{nodeId}' reads \"{label}\" and is toned {variant} — the label and the tone name two different severities, and the tone is what a reader scanning the page acts on first. Tone it {label} to agree with the word, or reword the label to the severity you meant. If the badge is deliberately untoned, Neutral and Brand carry no severity claim and this rule is silent on them",
              "Phase 1734"
          )
          row (
              "PillToneContradictsValue",
              "FUARAN154",
              Severity.Warning,
              "a TonedPill column on '{nodeId}' paints the value \"{value}\" in the {tone} tone — the value names one severity and the tone names another, so every row carrying it is coloured against what it says. Map \"{value}\" to the {value} tone, or drop the entry and let the column's default carry it",
              "Phase 1734"
          )
          row (
              "UnstyledDateFormat",
              "FUARAN155",
              Severity.Error,
              "'{nodeId}' formats an instant with a Date format that declares neither dateStyle nor timeStyle, so nothing says what the reader is shown. Declare dateStyle for a date, timeStyle for a time of day, or both for a date-time",
              "Phase 1810"
          )
          row (
              "FallbackRepeatsKind",
              "FUARAN156",
              Severity.Error,
              "'{nodeId}' declares a fallback that itself contains a {kind} — the kind it stands in for. A reader that needs the fallback is one that cannot read {kind}, so this fallback would be a placeholder too. Build the fallback from kinds every reader has (a Markdown or a Box of them)",
              "Phase 1812"
          )
          row (
              "NestedFallback",
              "FUARAN157",
              Severity.Error,
              "'{nodeId}' declares a fallback in which '{innerId}' declares a fallback of its own. A behind reader lifts one fallback — the one on the node it cannot read — and never consults a fallback's fallback, so the inner one has no reader. Remove it, or make the inner node plain",
              "Phase 1812"
          )
          row (
              "HostNodeCountExceeded",
              "FUARAN158",
              Severity.Error,
              "the tree carries {measured} nodes, over the {limit} this host allows (maxNodes, host limits '{limits}'); '{nodeId}' is the first node past the budget. Emit less: summarise, page a list, or split the content across views",
              "Phase 1817"
          )
          row (
              "HostDepthExceeded",
              "FUARAN159",
              Severity.Error,
              "'{nodeId}' is the first node below nesting level {limit}, the deepest this host allows (maxDepth, host limits '{limits}'); the tree reaches level {measured}. Flatten the nesting — remove a wrapper box, or lift the subtree a level",
              "Phase 1817"
          )
          row (
              "HostChildrenExceeded",
              "FUARAN160",
              Severity.Error,
              "container '{nodeId}' holds {measured} direct children; this host allows {limit} (maxChildren, host limits '{limits}'). Group the children into sub-containers, or move the repeated items into a list or grid",
              "Phase 1817"
          )
          row (
              "HostGridRowsExceeded",
              "FUARAN161",
              Severity.Error,
              "grid '{nodeId}' carries {measured} inline rows; this host allows {limit} (maxGridRows, host limits '{limits}'). Trim the rows to the ones the reader needs, or bind the grid to a source the host pages",
              "Phase 1817"
          )
          row (
              "HostPayloadBytesExceeded",
              "FUARAN162",
              Severity.Error,
              "the tree rooted at '{nodeId}' encodes to {measured} bytes; this host allows {limit} (maxSerializedBytes, host limits '{limits}'). Emit less content, or move large inline data (static rows, long text) behind a bound source",
              "Phase 1817"
          )
          row (
              "UnsafeUrlScheme",
              "FUARAN142",
              Severity.Warning,
              "node '{nodeId}' declares a {slot} the renderer floor refuses: {reason}. Every conformant host refuses this before it reaches the document, so the slot renders as a refusal marker rather than as the destination you wrote. If the intent was to run something on click, the wire has typed actions for it (Action.Notify, Action.Call, Action.SetState); if the destination is real, name its scheme (http / https / mailto / tel / ftp / sftp) or write a same-origin relative path",
              "Phase 1523"
          )
          row (
              "UnsafeCssValue",
              "FUARAN143",
              Severity.Warning,
              "node '{nodeId}' declares '{value}' in its {slot} slot, which carries a character or function that lets a CSS value leave its own declaration (a semicolon, a brace, a backslash, a control byte, `url(`, `expression(`). Every renderer emits an empty value here instead, because the same string in a style attribute is a second declaration the document never wrote - and `url(` is a network request made at render time with no user act. Write a single CSS value with none of those",
              "Phase 1523"
          )
          row (
              "MalformedTrackList",
              "FUARAN144",
              Severity.Warning,
              "grid '{nodeId}' declares templateColumns '{value}', which is not shaped like a CSS track-list. It is safe - the renderers emit it - but no browser reads it as a column definition, so the grid falls back to one column. Write track sizes (1fr 2fr auto), a repeat(...), or a minmax(...)",
              "Phase 1523"
          )
          row (
              "UnsafePaintValue",
              "FUARAN145",
              Severity.Warning,
              "node '{nodeId}' declares '{value}' as its {slot} paint, which is not a colour. The renderers emit `none` instead: an SVG paint slot accepts `url(...)` as a paint-server reference, which is also how a remote fetch is spelled, so the slot admits only hex (#rgb / #rrggbb / #rrggbbaa), a bare ident (every named colour and keyword - red, steelblue, currentColor, none, transparent, inherit), and the colour functions (rgb, rgba, hsl, hsla, oklch, oklab, lch, lab, color)",
              "Phase 1523"
          )
          row (
              "UnsupportedLinkAnchor",
              "FUARAN146",
              Severity.Warning,
              "link '{nodeId}' declares {slot}='{value}', which every renderer drops. `target` is closed to `_self` and `_blank` - `_parent` / `_top` navigate a document that framed this one, and a named frame addresses a browsing context this document did not create. `rel` is closed to the descriptive tokens, and `opener` in particular is refused: it re-enables window.opener on a `_blank` link, handing the opened page a live reference to this one. A `_blank` link is emitted with `noopener noreferrer` whether or not it asks",
              "Phase 1523"
          )
          row (
              "ProtectedNonMailtoLink",
              "FUARAN092",
              Severity.Warning,
              "link '{nodeId}' sets protection=\"email\" on a non-mailto href — the Email strategy only protects a mailto: address, so the renderers ignore the flag (dead intent); drop the protection or point the href at mailto:<address>",
              "Phase 812"
          )
          row (
              "PageSizeWithoutPageKey",
              "FUARAN093",
              Severity.Error,
              "grid '{nodeId}' declares pageSize but no pageStateKey — nothing carries the page position, so the grid renders every row and the page size is dead intent; add pageStateKey naming the State key the pager writes {\"page\":N} to",
              "Phase 862"
          )
          row (
              "DoublePagedGrid",
              "FUARAN096",
              Severity.Warning,
              "grid '{nodeId}' pages client-side on pageStateKey '{pageStateKey}' while its source is a query depending on that same key — the host already returns the page, so slicing it again would page the page; drop pageSize to let the host page, or drop the dependsOn to page client-side",
              "Phase 862"
          )
          row (
              "UnhonourableSort.NoSortStateKey",
              "FUARAN094",
              Severity.Error,
              "grid '{nodeId}' column '{label}' declares sortable=true but the grid names no sortStateKey — a column narrows a behaviour, it cannot turn one on; add sortStateKey to the grid or drop the column flag",
              "Phases 861, 863"
          )
          row (
              "UnhonourableSort.ColumnHasNoField",
              "FUARAN094",
              Severity.Error,
              "grid '{nodeId}' column '{label}' declares sortable=true but has no field — nothing names the row property to order by; add field, or drop the flag and let the column render unsorted",
              "Phases 861, 863"
          )
          row (
              "UnhonourableSort.DefaultSortColumnOutOfRange",
              "FUARAN094",
              Severity.Error,
              "grid '{nodeId}' declares defaultSort on column {column} but the grid has {count} column(s) — the declared order can never be applied; point it at an existing column index",
              "Phases 861, 863"
          )
          row (
              "UneditableColumnDeclared.GridNotEditable",
              "FUARAN095",
              Severity.Error,
              "grid '{nodeId}' column '{columnLabel}' declares editable=true but the grid is not editable — a column narrows a behaviour, it cannot turn one on; set editable on the grid, or drop the column flag",
              "Phase 863"
          )
          row (
              "UneditableColumnDeclared.NoReachableDestination",
              "FUARAN095",
              Severity.Error,
              "grid '{nodeId}' column '{columnLabel}' is editable but no destination is reachable — declare editStateKey, or source the grid from a direct {\"$type\":\"State\",\"key\":…} binding so the edit has somewhere to commit",
              "Phase 863"
          )
          row (
              "ChartTemporalXNotDate",
              "FUARAN097",
              Severity.Error,
              "chart '{nodeId}' declares a temporal x-axis over field '{field}' of type '{columnType}' — a date axis needs a date column, and every row's x would read as 1970-01-01; give the column type 'date' (canonical ISO-8601 YYYY-MM-DD cells), or drop xScale to plot the values as categories (Phase 882)",
              "Phases 882, 1486"
          )
          row (
              "SetStateNoReader",
              "FUARAN098",
              Severity.Warning,
              "'{nodeId}' writes state key '{key}' but nothing in the tree reads it — the gesture runs and the user sees no change (a fake affordance); bind a reader to {\"$type\":\"State\",\"key\":\"{key}\"}, select a Switch on it, or name it as a grid's sortStateKey/pageStateKey. If the key is written for the HOST to read, this warning is expected and can be ignored (Phase 932)",
              "Phases 782, 860, 866, 932"
          )
          row (
              "ReservedStateKeyWrite.Declared",
              "FUARAN149",
              Severity.Warning,
              "'{nodeId}' writes state key '{key}', which the host has reserved — every tree-originated write to it is refused at dispatch, so the gesture runs and nothing happens; write a key the host has not closed, or ask the host to expose the slot through a Query or a Call (Phase 1550)",
              "Phases 782, 1550"
          )
          row (
              "ReservedStateKeyWrite.Undeclared",
              "FUARAN149",
              Severity.Warning,
              "'{nodeId}' writes state key '{key}', which is not host-reserved and which nothing in this tree reads — the shape of a host-owned slot a rendered tree can reach. If the key is the HOST's, declare it (StateStore.declareReserved) and this write is refused instead of silently landing in the host's slot; if it is the tree's own, FUARAN098 beside this says what is missing (Phase 1550)",
              "Phases 782, 1550"
          )
          row (
              "DateLiteralWhereNowPlausible",
              "FUARAN102",
              Severity.Warning,
              "'{nodeId}' names the current instant and states a hardcoded date: \"{literal}\" — the value was true when it was written and is wrong from the next day onward; bind the slot to {\"$type\":\"Now\"} (with a Format binding for the display shape) so the host furnishes the instant. If the date is genuinely historical, reword the label so it does not read as the present",
              "Phase 765"
          )
          row (
              "SwitchKeyNoWriter",
              "FUARAN103",
              Severity.Warning,
              "switch '{nodeId}' selects on state key '{key}' but nothing in the tree can write it — one branch renders forever; give the key a writer (an Action.SetState on a button, a Call with into: {\"$type\":\"State\",\"key\":\"{key}\"}, or a control write-back slot bound to it), or select on the binding that already changes (a Selection, a Filter, a Query). If the key is written by the HOST, this warning is expected and can be ignored",
              "Phases 768, 782, 1122, 1646"
          )
          row (
              "TransformSourceInert",
              "FUARAN105",
              Severity.Warning,
              "'{nodeId}' derives from a Transform over state key '{key}', but NOTHING in the tree seeds that key — no reader declares a defaultValue for it and nothing writes it — so the pipeline runs over an EMPTY table and renders a plausible wrong answer (a count of zero) that nothing reports; declare the rows once on any reader of the key ({\"$type\":\"State\",\"key\":\"{key}\",\"defaultValue\":[…]}), which seeds the slot for every reader including this one, or give the key a writer. If the key is populated by the HOST, this warning is expected and can be ignored",
              "Phases 782, 865, 1075, 1665"
          )
          row (
              "ConflictingStateSeeds",
              "FUARAN106",
              Severity.Error,
              "state key '{key}' is seeded twice with DIFFERENT values — '{firstNodeId}' and '{secondNodeId}' each declare a defaultValue for it, and a key has one slot, so only the first declaration ('{firstNodeId}') takes effect and the second is silently discarded; declare the value ONCE and let the other reader carry {\"$type\":\"State\",\"key\":\"{key}\"} with no defaultValue, or give the two readers different keys if they are genuinely different data",
              "Phases 782, 1075"
          )
          row (
              "DuplicateInlineTable",
              "FUARAN107",
              Severity.Warning,
              "'{firstNodeId}' and '{secondNodeId}' each carry their own inline copy of the SAME table — the two copies can silently diverge, and nothing in the tree says they are meant to be one source; declare the rows once under a state key ({seedKeyState}) and have the other read {\"$type\":\"State\",\"key\":\"<key>\"} with no defaultValue, which resolves to the seeded slot. If the two are genuinely independent data that happen to match, this warning is expected and can be ignored",
              "Phase 1075"
          )
          row (
              "CompareKeyUnreachable",
              "FUARAN099",
              Severity.Error,
              "form '{nodeId}' field '{fieldId}' compares against state key '{key}', but no field in the form owns that key and nothing in the tree writes it — the predicate can never be met or unmet, only absent, so the field reads as constrained and is not; point 'against' at a sibling field's id (a form field's value lives in State under its own id), or give the key a writer",
              "Phases 782, 864"
          )
          row (
              "RuleSlotUnhonourable",
              "FUARAN100",
              Severity.Warning,
              "form '{nodeId}' field '{fieldId}' declares {slot} on a {control} control, which cannot honour it — the constraint is carried and never applied (dead intent); move the rule to a text control, or drop the slot. If a host you target DOES honour it, this warning is expected and can be ignored",
              "Phase 864"
          )
          row (
              "CompareDuplicatesBound",
              "FUARAN101",
              Severity.Warning,
              "form '{nodeId}' field '{fieldId}' compares against a LITERAL while its control already declares {bound} — two sources for one bound, free to disagree, and nothing decides which wins; drop the compare and keep the control's bound, or make the operand read something that changes ({\"$type\":\"State\",\"key\":\"<sibling field id>\"}), which is what the rule slot is for",
              "Phase 864"
          )
          row (
              "MediaWithoutLabel",
              "FUARAN108",
              Severity.Error,
              "media node '{nodeId}' has an EMPTY label — a media element is a transport, not a picture, so it is never decorative and there is no honest empty case the way there is for an image's alt; without a name it is announced to a screen reader as \"video\" or \"audio\" and nothing more, telling the reader that a player exists and not what it plays. Give 'label' the text a listener needs to decide whether to play it",
              "Phase 1076"
          )
          row (
              "TrackWithoutLabel",
              "FUARAN113",
              Severity.Error,
              "media node '{nodeId}' carries a text track at index {trackIndex} with an EMPTY label - a track's label IS its entry in the user agent's track menu, and it is the only thing that tells one track from another there, so an unlabelled one is offered as its kind alone and a reader choosing between two captions tracks is shown two identical choices. Give the track's 'label' the text a reader needs to pick it",
              "Phase 1110"
          )
          row (
              "EmbedWithoutTitle",
              "FUARAN115",
              Severity.Error,
              "embed node '{nodeId}' has an EMPTY title — a frame is a focus container a reader tabs into, not a picture, so it is never decorative; without a name it is announced to a screen reader as \"frame\" and nothing more, telling the reader that something is embedded and not what. Give 'title' the text a reader needs to decide whether to enter it",
              "Phase 1111"
          )
          row (
              "EmbedSandboxWeakened",
              "FUARAN116",
              Severity.Warning,
              "embed node '{nodeId}' declares both AllowScripts and AllowSameOrigin — against a SAME-ORIGIN document that pair is the documented sandbox escape, because the framed document can then reach its own frame element and remove the sandbox attribute. It is also what every real cross-origin embed needs, and nothing in this tree says which this is, so this is a warning rather than a refusal: confirm the source is a third-party origin, or drop AllowSameOrigin if the provider does not need its own storage",
              "Phase 1111"
          )
          row (
              "EmptyTooltipDeclaration",
              "FUARAN118",
              Severity.Warning,
              "node '{nodeId}' declares a tooltip and leaves it EMPTY — a hint that hints nothing. The renderers emit no hint element for an empty one, so the markup you expected is silently absent and so is the aria-describedby that would have carried it to a screen reader; write the sentence the reader needs, or drop the slot",
              "Phase 1112"
          )
          row (
              "TooltipOnHiddenNode",
              "FUARAN119",
              Severity.Warning,
              "node '{nodeId}' carries a tooltip while declaring accessibility.hidden = true — aria-hidden removes the node and its whole subtree from the accessibility tree, taking the hint and its aria-describedby with it, so what is left is a hover affordance for sighted pointer users on a node declared not to be part of the interface. Drop the hint, or drop the hidden declaration if the node was meant to be announced",
              "Phase 1112"
          )
          row (
              "ComboboxWithoutOptions",
              "FUARAN120",
              Severity.Warning,
              "combobox '{fieldId}' on node '{nodeId}' declares a STATIC and EMPTY option list — a typeahead with nothing to suggest, and no dynamic source that could supply anything later. It renders, it takes focus, and it opens no listbox: with allowFreeText it is a plain text input you did not ask for, and without it no value is admissible at all. Give the options a Query / State source if the suggestions arrive at runtime, list them if they are known, or use a Text field if free text is what you meant",
              "Phase 1113"
          )
          row (
              "RatingValueOutOfScale",
              "FUARAN132",
              Severity.Warning,
              "rating '{fieldId}' on node '{nodeId}' declares the static value {value} on a scale of 0 to {max} — a figure the control cannot show. The renderer clamps into the scale and announces the clamped figure, so the reader is told something the document did not say. Correct the value, or raise max if the larger scale is what you meant",
              "Phase 1130"
          )
          row (
              "ColorValueNotHex",
              "FUARAN133",
              Severity.Error,
              "colour field '{fieldId}' on node '{nodeId}' declares the static value '{value}', which is not the canonical #rrggbb hex form. This is the one shape a native colour input can hold, and it is what the decoder accepts: a tree carrying anything else encodes to a document no conformant host will read back, including this one. Write the six-digit form (#ff8800), or bind the value if it arrives at runtime",
              "Phase 1130"
          )
          row (
              "TokensAdmitsNothing",
              "FUARAN135",
              Severity.Warning,
              "token field '{fieldId}' on node '{nodeId}' admits no free text and declares a STATIC and EMPTY suggestion list — no token can ever be put into it, by any gesture. It renders as an empty chip row beside an entry box that refuses every keystroke. Give the suggestions a Query / State source if they arrive at runtime, list them if they are known, or leave allowFreeText at its default of true if open tokens are what you meant",
              "Phase 1121"
          )
          row (
              "TokensStaticDuplicate",
              "FUARAN136",
              Severity.Warning,
              "token field '{fieldId}' on node '{nodeId}' declares the static token '{token}' more than once. A token list is a set the reader sees as chips, and two identical chips are one fact drawn twice with two remove buttons that do different things. The renderer refuses a duplicate at the moment of adding and the server-side submission floor refuses it on arrival; remove the repeat here",
              "Phase 1121"
          )
          row (
              "UploadGestureWithoutHandler",
              "FUARAN121",
              Severity.Warning,
              "file upload '{nodeId}' declares {gestures} and carries no onSelect handler — the gesture is invited and consumes nothing. A picker at least leaves the chosen filename in the user agent's own chrome; a dropped or pasted file disappears on release with no feedback at all, so the reader is told the upload worked and it did not. Wire onSelect, or drop the gesture declaration until it is wired",
              "Phase 1115"
          )
          row (
              "CaptureAcceptMismatch",
              "FUARAN134",
              Severity.Warning,
              "file upload '{nodeId}' asks for the {device} but its accept list ({accept}) does not select that device. The capture keyword asks the platform for a recording device; which one it opens is decided by accept, so this document opens whichever the user agent guesses and the reader is handed a device you did not name. Add the device's own media type to accept (image/* or video/* for the camera, audio/* for the microphone), or drop the capture declaration if the ordinary file picker was what you meant",
              "Phases 1116, 1130"
          )
          row (
              "PopoverWithoutAnchor.NoAnchor",
              "FUARAN122",
              Severity.Warning,
              "popover '{nodeId}' declares no anchor — a Popover is positioned against the node it was opened from, and with nothing to position against the renderer leaves it in the document flow wherever the node happens to sit, which is the static floor and not the surface you asked for. Set anchor to the id of the control that opens it, or use modality Modal if a blocking dialog is what you meant",
              "Phase 1119"
          )
          row (
              "PopoverWithoutAnchor.DanglingAnchor",
              "FUARAN122",
              Severity.Warning,
              "popover '{nodeId}' declares anchor = '{target}', which is not a node in this tree — the anchor resolves to no element, so the popover is left in the document flow exactly as an undeclared one is, and the declaration reads as honoured when it was not. Point it at a node that exists (a dangling anchor is usually a typo or a node that has since moved), or drop the declaration and use modality Modal if a blocking dialog is what you meant",
              "Phase 1119"
          )
          row (
              "AnchorOnBlockingModal",
              "FUARAN123",
              Severity.Warning,
              "modal '{nodeId}' declares anchor = '{anchor}' while its modality is Modal — a dead declaration. A blocking dialog is positioned by its scrim and not by an element, so the id rides the wire, survives every round trip and changes nothing on any host. Set modality to Popover if an anchored surface is what you meant, or drop the anchor",
              "Phase 1119"
          )
          row (
              "DirectionOnTextlessNode",
              "FUARAN124",
              Severity.Warning,
              "node '{nodeId}' declares style.direction while its kind is {kind} — a dead declaration. A direction states which way a run of text reads and isolates it from the bidirectional context around it, and this kind lays out no text and holds no children to inherit it, so the declaration rides the wire, survives every round trip and changes nothing on any host. Move it to the node that carries the text, or drop it",
              "Phase 1472"
          )
          row (
              "DeadPrintBreak.RepeatHeaderNoHeader",
              "FUARAN125",
              Severity.Warning,
              "grid '{nodeId}' declares repeatHeader while it renders no header cells — a dead declaration. Repeating a header at the top of every page needs a header row group with something in it, so this rides the wire, survives every round trip and changes nothing on any host. Give the grid its columns (or, on the static leg, its headers), or drop the declaration",
              "Phase 1473"
          )
          row (
              "DeadPrintBreak.NoSubtreeToKeepTogether",
              "FUARAN125",
              Severity.Warning,
              "node '{nodeId}' declares keepTogether while it renders no subtree — a dead declaration. Keeping a subtree whole across a page boundary needs a subtree that could straddle one, and this container has no rendered children, so the declaration rides the wire, survives every round trip and changes nothing on any host. Move it to the container that holds the content, or drop it",
              "Phase 1473"
          )
          row (
              "DeadExportAffordance.NoRowSource",
              "FUARAN131",
              Severity.Warning,
              "grid '{nodeId}' declares exportable while it names no row source — a dead control. The reader is offered a download of the rows this grid holds, and it holds none and can never be given any on this binding, so the file would be a header record and nothing else. Give the grid a source (or staticRows), or drop the declaration",
              "Phase 1125"
          )
          row (
              "DeadExportAffordance.NoColumns",
              "FUARAN131",
              Severity.Warning,
              "grid '{nodeId}' declares exportable while it declares no columns — a dead control. The columns are the exported file's fields, so with none the header record is empty and so is every row record, whatever the source resolves to. Give the grid its columns, or drop the declaration",
              "Phase 1125"
          )
          row (
              "TreeItemIdDuplicated",
              "FUARAN126",
              Severity.Error,
              "tree '{nodeId}' carries more than one row with the id '{itemId}' — a row id is what the expanded set and the selection NAME, so a repeated one makes both ambiguous: expanding one row opens two, and a restored selection lands on whichever the host reached first. Give every row in this tree its own id",
              "Phase 1120"
          )
          row (
              "DeadTransferPairing.NoSource",
              "FUARAN129",
              Severity.Warning,
              "grid '{nodeId}' accepts transfers on the key '{key}' and no grid in this tree releases to it — a dead drop zone. The grid draws its place control and its rows accept drops, so a reader is invited to move something into it, and no drag that could satisfy the invitation can ever begin. Declare transferOutKey '{key}' on the grid rows should come FROM, or drop transferInKey",
              "Phase 1123"
          )
          row (
              "DeadTransferPairing.NoTarget",
              "FUARAN129",
              Severity.Warning,
              "grid '{nodeId}' releases transfers to the key '{key}' and no grid in this tree accepts from it — a drag handle with nowhere to go. A reader can lift a row and will find no list that will take it. Declare transferInKey '{key}' on the grid rows should go TO, or drop transferOutKey",
              "Phase 1123"
          )
          row (
              "TransferWithoutRowIdentity",
              "FUARAN130",
              Severity.Warning,
              "grid '{nodeId}' declares a cross-container transfer with no rowKeyField — the transfer record names the moved row by its identity, and a rowKey closure crosses the wire as the closure placeholder, so a decoded transfer out of this grid would report that nothing moved. Name the column that identifies a row with rowKeyField",
              "Phase 1123"
          )
          row (
              "DeadAutoAdvance.NoWritableSelector",
              "FUARAN128",
              Severity.Warning,
              "switch '{nodeId}' declares autoAdvanceMs while it selects on a binding that is not a state key — a dead declaration. Timed advance moves the switch's OWN key, and a switch driven by a selection, a filter or a query has no key of its own to move, so the interval rides the wire, survives every round trip and advances nothing on any host. Select on a state key, or drop the interval",
              "Phase 1122"
          )
          row (
              "DeadAutoAdvance.NotEnoughCases",
              "FUARAN128",
              Severity.Warning,
              "switch '{nodeId}' declares autoAdvanceMs while it carries fewer than two cases — a dead declaration. There is nowhere for a tick to advance to but the case already showing, so the interval would rewrite the key with the value it already holds. Give the switch the cases it cycles through, or drop the interval",
              "Phase 1122"
          )
          row (
              "TreeItemWithoutLabel",
              "FUARAN127",
              Severity.Error,
              "tree '{nodeId}' carries a row '{itemId}' with an EMPTY label — a row's label is the only thing a reader walking the hierarchy has, so an unnamed one is announced as its level and its position and nothing else. Give the row's 'label' the text a reader needs to decide whether to open it",
              "Phase 1120"
          )
          row (
              "InteractiveWithoutAccessibleName",
              "FUARAN109",
              Severity.Warning,
              "{kind} '{nodeId}' reaches a screen reader with no name — '{slot}' is empty and the node declares neither accessibility.label nor accessibility.labelledBy, so its accessible name would have to come from its text content and there is none; give '{slot}' the text a listener needs, or name the element with accessibility.label",
              "Phase 727"
          )
          row (
              "DanglingAccessibilityReference",
              "FUARAN110",
              Severity.Warning,
              "node '{nodeId}' declares accessibility.{slot} = '{target}', which is not a node in this tree — the emitted {attribute} points at nothing and the browser ignores it, so the element is announced as though the reference had never been written; point it at a node that exists, or drop the slot and name the element with accessibility.label",
              "Phase 727"
          )
          row (
              "EmptyAccessibilityDeclaration",
              "FUARAN111",
              Severity.Warning,
              "node '{nodeId}' declares accessibility.{slot} and leaves it EMPTY — a declared name that names nothing, which the renderer drops rather than emits, and which additionally silences the missing-name check that would otherwise have caught this node; give the slot real text, or remove it so the element's own content supplies the name",
              "Phase 727"
          )
          row (
              "WireLossyActionClosure",
              "FUARAN112",
              Severity.Warning,
              "node '{nodeId}' carries a host closure in '{slot}' — the canonical encoder drops the payload and the decoder rebuilds it as \"<closure>\", so a decoding host receives an affordance that fires and does nothing; replace it with a wire-representable action (Action.Notify, or Action.Call with into:) and bind the typed behaviour host-side to the artifact's declared action hole. Encode with encodeNodeForTransport to have this refused rather than warned. If this tree is rendered IN PROCESS and never serialised, the closure is correct and this warning is expected",
              "Phase 577"
          )
          row (
              "GridFieldUngrounded",
              "FUARAN114",
              Severity.Error,
              "grid '{nodeId}' names field '{field}', absent from the schema its own source PRODUCES [{schemaColumns}] — everything that reads the name resolves it against nothing: a cell whose kind displays the column's field shows an empty value, sort and export read an empty key, and for rowKeyField every row shares one empty key and row identity collapses; fix the name, or change the pipeline so it produces the column (Phase 1149/1486)",
              "Phases 1149, 1486, 1909"
          )
          row (
              "PillFieldUngrounded",
              "FUARAN114",
              Severity.Error,
              "grid '{nodeId}' column '{columnLabel}' has a TonedPill cell naming field '{field}', absent from the schema its own source PRODUCES [{schemaColumns}] — the pill's label and its tone key both resolve against nothing, so every row draws an empty pill in the default tone; fix the name, or change the pipeline so it produces the column (Phase 1909)",
              "Phases 1149, 1909"
          )
          row (
              "ActionColumnField",
              "FUARAN163",
              Severity.Warning,
              "grid '{nodeId}' column '{columnLabel}' is an action column (Button / ButtonGroup cell) and declares field '{field}' — an action cell draws its own label and hands the whole row to its handler, so the field is never displayed, and sort and export ignore it; drop the field: an action column carries none (Phase 1909)",
              "Phase 1909"
          )
          row (
              "MultiSelectValueIgnored",
              "FUARAN164",
              Severity.Warning,
              "multi-select '{nodeId}' carries a `value` — a multi-select's selection is `values`, it never reads `value`, and every conformant decoder drops one; set Value = None, or build it with Fuaran.multiSelect (Phase 1962)",
              "Phase 1962"
          )
          row (
              "SilentUrgentCallout",
              "FUARAN165",
              Severity.Warning,
              "{tone} callout '{nodeId}' will not be announced — it declares no live region or announcing role (or switches the live region off, or is hidden), so a screen-reader user is never told about it; give it accessibility.liveRegion = assertive and role = alert (Defaults.Accessibility.callout), or build it with Fuaran.callout (Phase 2157)",
              "Phase 2157"
          )
          row (
              "PageSourceNotRequest",
              "FUARAN166",
              Severity.Error,
              "{kind} '{nodeId}' {slot} is {found}, not a Binding.Query naming one of the page's requests — inside a page document every data-bearing source names a request in the sidecar, which the host resolves and the signed read-set describes; bind the slot as a Binding.Query on a request key and add the request (Phase 2522)",
              "Phase 2522"
          )
          row (
              "PageInlineRows",
              "FUARAN167",
              Severity.Error,
              "{kind} '{nodeId}' {slot} carries inline data — a page document's numbers come from its requests, never from the tree, so the read-set cannot name inline rows; move the data behind a request and bind the slot as a Binding.Query on its key (Phase 2522)",
              "Phase 2522"
          )
          row (
              "ProjectionSourceUnbound",
              "FUARAN181",
              Severity.Error,
              "projection '{projection}' reads '{source}' through '{nodeId}', which is not a Chart whose source is a Binding.Query on that request — a projection states a value derived from the rows a chart on the page draws, and the chart grounds the columns it names; name the chart that draws the request, or bind the chart to it (Phase 3014)",
              "Phase 3014"
          )
          row (
              "ProjectionFieldUndeclared",
              "FUARAN182",
              Severity.Error,
              "projection '{projection}' reads '{field}', which chart '{nodeId}' does not declare — a projection names the chart's xField, one of its yFields, or one of the series it draws by position; name a column the chart states (Phase 3014)",
              "Phase 3014"
          )
          row (
              "ProjectionFieldNotNumeric",
              "FUARAN183",
              Severity.Error,
              "projection '{projection}' ({kind}) reads '{field}' as a number, but it is chart '{nodeId}''s xField, the axis the chart does not draw as a number — a sum or a difference reads one of the chart's series; name a yField or a series position (Phase 3014)",
              "Phase 3014"
          )
          row (
              "DrawingManipulationEmpty",
              "FUARAN184",
              Severity.Error,
              "drawing '{nodeId}' declares manipulation with no active channels (x, y, panX, panY and zoom are all absent) — declare at least one channel or omit manipulation (Phase 3076)",
              "Phase 3076"
          )
          row (
              "DrawingManipulationStateKeyInvalid",
              "FUARAN185",
              Severity.Error,
              "drawing '{nodeId}' manipulation.{channel} has invalid stateKey '{stateKey}': {reason} — supply a non-empty state key outside the host-reserved 'host.' prefix (Phase 3076)",
              "Phase 3076"
          )
          row (
              "DrawingManipulationBoundsInvalid",
              "FUARAN186",
              Severity.Error,
              "drawing '{nodeId}' manipulation.{channel} has invalid bounds: {detail} — supply finite ordered bounds (strictly positive for zoom) containing any explicit initial value (Phase 3076)",
              "Phase 3076"
          )
          row (
              "DrawingManipulationParamInvalid",
              "FUARAN187",
              Severity.Error,
              "drawing '{nodeId}' manipulation.{channel} has invalid parameter: {detail} — sensitivity must be finite and non-zero, and step must be finite and strictly positive (Phase 3076)",
              "Phase 3076"
          )
          row (
              "DrawingManipulationDuplicateStateKey",
              "FUARAN188",
              Severity.Error,
              "drawing '{nodeId}' manipulation binds stateKey '{stateKey}' on multiple channels ({channels}) — each manipulation channel on a drawing must target a distinct state key (Phase 3076)",
              "Phase 3076"
          )
          row (
              "DrawingManipulationViewBoxDegenerate",
              "FUARAN189",
              Severity.Error,
              "drawing '{nodeId}' declares manipulation over a degenerate viewBox (width={width}, height={height}) — coordinate inversion requires a finite viewBox with strictly positive width and height (Phase 3076)",
              "Phase 3076"
          )
          row (
              "DrawingHandlesLimitExceeded",
              "FUARAN190",
              Severity.Error,
              "drawing '{nodeId}' declares {count} handles, exceeding the ceiling of {maxHandles} — keep handles within the bounded limit (Phase 3077)",
              "Phase 3077"
          )
          row (
              "DrawingHandleIdInvalid",
              "FUARAN191",
              Severity.Error,
              "drawing '{nodeId}' handles[{handleIndex}] has invalid id '{handleId}': {reason} — supply a unique non-empty handle id (Phase 3077)",
              "Phase 3077"
          )
          row (
              "DrawingHandleLabelEmpty",
              "FUARAN192",
              Severity.Error,
              "drawing '{nodeId}' handles[{handleIndex}] ('{handleId}') has an empty accessible literal label — supply a non-empty label for aria-label (Phase 3077)",
              "Phase 3077"
          )
          row (
              "DrawingHandleNoBoundAxis",
              "FUARAN193",
              Severity.Error,
              "drawing '{nodeId}' handles[{handleIndex}] ('{handleId}') binds neither xStateKey nor yStateKey — bind at least one coordinate axis (Phase 3077)",
              "Phase 3077"
          )
          row (
              "DrawingHandleStateKeyInvalid",
              "FUARAN194",
              Severity.Error,
              "drawing '{nodeId}' handles[{handleIndex}] ('{handleId}') {axis} has invalid stateKey '{stateKey}': {reason} — supply a non-empty state key outside the host-reserved 'host.' prefix (Phase 3077)",
              "Phase 3077"
          )
          row (
              "DrawingHandleBoundsInvalid",
              "FUARAN195",
              Severity.Error,
              "drawing '{nodeId}' handles[{handleIndex}] ('{handleId}') {axis} has invalid bounds: {detail} — supply finite ordered bounds containing any explicit coordinate baseline (Phase 3077)",
              "Phase 3077"
          )
          row (
              "DrawingHandleParamInvalid",
              "FUARAN196",
              Severity.Error,
              "drawing '{nodeId}' handles[{handleIndex}] ('{handleId}') has invalid parameter: {detail} — step and hitRadius must be finite and strictly positive (Phase 3077)",
              "Phase 3077"
          )
          row (
              "DrawingHandleDuplicateStateKey",
              "FUARAN197",
              Severity.Error,
              "drawing '{nodeId}' binds stateKey '{stateKey}' on multiple interactive drawing slots ({owners}) — every handle axis and manipulation channel on a drawing must target a distinct state key (Phase 3077)",
              "Phase 3077"
          )
          row (
              "DrawingHandlesViewBoxDegenerate",
              "FUARAN198",
              Severity.Error,
              "drawing '{nodeId}' declares handles over a degenerate viewBox (width={width}, height={height}) — coordinate inversion requires a finite viewBox with strictly positive width and height (Phase 3077)",
              "Phase 3077"
          )
          row (
              "MainLandmarkDuplicateOrNested",
              "FUARAN199",
              Severity.Error,
              "node '{nodeId}' declares BoxRole.Main which {reason} — a document/mount scope may contain at most one statically non-hidden main landmark and it must not nest inside another main landmark (Phase 3159)",
              "Phase 3159"
          )
          row (
              "EmbedSourceShape",
              "FUARAN200",
              Severity.Error,
              "embed '{nodeId}' has an invalid source shape ({reason}) — an Embed must declare either 'src' or 'srcDoc', never neither and never both (Phase 3179)",
              "Phase 3179"
          )
          row (
              "EmbedInlinePermissionsDisallowed",
              "FUARAN201",
              Severity.Error,
              "embed '{nodeId}' declares both inline 'srcDoc' and non-empty sandbox permissions — inline-document embeds are strictly locked to sandbox=\"\" and cannot relax permissions (Phase 3179)",
              "Phase 3179"
          )
          row (
              "EmbedUnsafeSrcDoc",
              "FUARAN202",
              Severity.Error,
              "embed '{nodeId}' has unsafe inline 'srcDoc' HTML ({reason}) — script elements, inline event handlers, and scriptable URI schemes are disallowed (Phase 3179)",
              "Phase 3179"
          )
          row (
              "UnsafeBoxThemeScope",
              "FUARAN203",
              Severity.Error,
              "box '{nodeId}' declares an unsafe themeScope entry '{property}' ({reason}) (Phase 3179)",
              "Phase 3179"
          )
          row (
              "DuplicateBoxKeyBinding",
              "FUARAN204",
              Severity.Error,
              "box '{nodeId}' declares duplicate keyBindings entries for key '{key}' (Phase 3180)",
              "Phase 3180"
          )
          row (
              "SliderInvalidBounds",
              "FUARAN205",
              Severity.Error,
              "slider field '{fieldId}' on node '{nodeId}' has invalid bounds ({reason}) (Phase 3180)",
              "Phase 3180"
          )
          row (
              "SliderValueOutOfRange",
              "FUARAN206",
              Severity.Warning,
              "slider field '{fieldId}' on node '{nodeId}' has static value {value} outside [{min}, {max}] (Phase 3180)",
              "Phase 3180"
          )
          row (
              "ChartHorizontalUnsupported",
              "FUARAN207",
              Severity.Error,
              "horizontal bar chart '{nodeId}' declares {declared} — a horizontal bar lays its categories down the left and draws no date axis, event marker or range band there, so this chart would draw without it; drop it, or drop the Horizontal orientation (Phase 2843)",
              "Phase 2843"
          )
          row ("ChartSeriesShape", "FUARAN208", Severity.Error, "chart '{nodeId}' {problem} (Phase 3126)", "Phase 3126")
          row (
              "ChartSecondaryAxisShape",
              "FUARAN209",
              Severity.Error,
              "chart '{nodeId}' {problem} (Phase 3126)",
              "Phase 3126"
          )
          row (
              "ChartNormalizedShape",
              "FUARAN210",
              Severity.Error,
              "normalized chart '{nodeId}' {problem} (Phase 3126)",
              "Phase 3126"
          )
          row (
              "DrawingStrokeDashInvalid",
              "FUARAN211",
              Severity.Error,
              "drawing '{nodeId}' has a strokeDash that {problem} — a dash is one to eight finite, positive lengths in drawing units; fix it, or drop it for a solid stroke (Phase 3126)",
              "Phase 3126"
          )
          row ("ChartValueScale", "FUARAN212", Severity.Error, "chart '{nodeId}' {problem} (Phase 3127)", "Phase 3127")
          row (
              "ChartHistogramShape",
              "FUARAN213",
              Severity.Error,
              "histogram '{nodeId}' {problem} (Phase 3127)",
              "Phase 3127"
          )
          row (
              "ChartDonutShape",
              "FUARAN214",
              Severity.Error,
              "donut chart '{nodeId}' {problem} (Phase 3127)",
              "Phase 3127"
          )
          row ("ChartStateKeys", "FUARAN215", Severity.Error, "chart '{nodeId}' {problem} (Phase 3128)", "Phase 3128")
          row (
              "DrawingHandleScaleInvalid",
              "FUARAN216",
              Severity.Error,
              "drawing '{nodeId}' handles[{handleIndex}] ('{handleId}') {axis}Scale cannot be turned back into a value: {detail} (Phase 3129)",
              "Phase 3129"
          )
          row (
              "ChartHandleInvalid",
              "FUARAN217",
              Severity.Error,
              "chart '{nodeId}' {problem} (Phase 3129)",
              "Phase 3129"
          )
          row ("ChartMarkShape", "FUARAN218", Severity.Error, "chart '{nodeId}' {problem} (Phase 3130)", "Phase 3130")
          row (
              "RowButtonPredicate",
              "FUARAN219",
              Severity.Error,
              "grid '{nodeId}' column '{columnLabel}' {problem} (Phase 3363)",
              "Phase 3363"
          )
          row (
              "ProjectionPipelineSourceInvalid",
              "FUARAN220",
              Severity.Error,
              "pipeline projection '{projection}' reads '{source}', which is not a non-projection request in the page's sidecar — a pipeline projection derives from the rows of one request in the sidecar and cannot read another projection; name a declared or host request key in requests (Phase 3368)",
              "Phase 3368"
          )
          row (
              "ProjectionPipelineVerbDisallowed",
              "FUARAN221",
              Severity.Error,
              "pipeline projection '{projection}' runs step '{verb}', which is outside the admitted single-source relational set (define, derive, distinct, filter, groupBy, limit, pivot, project, sort, unpivot, window) — a projection reads only its single source and carries no inline tables or statistical kernels; rewrite the step with the admitted verbs or move the query to a pipeline request (Phase 3368)",
              "Phase 3368"
          )
          row (
              "ProjectionPipelineBoundExceeded",
              "FUARAN222",
              Severity.Error,
              "pipeline projection '{projection}' declares {steps} steps, over the limit of {maxSteps} (WIRE_FORMAT §32.10) — shorten the pipeline to at most {maxSteps} steps (Phase 3368)",
              "Phase 3368"
          )
          row (
              "ProjectionAccountSourceInvalid",
              "FUARAN225",
              Severity.Error,
              "{kind} projection '{projection}' reads '{source}', which is not a non-projection request in the page's sidecar — an answer-account projection reads the disclosure account of one request in the sidecar and cannot read another projection; name a declared or host request key in requests",
              "D113"
          )
          row (
              "TreeGridFieldInvalid",
              "FUARAN226",
              Severity.Error,
              "grid '{nodeId}' declares invalid treegrid {field}: {problem} (Phase 3340, D117)",
              "Phase 3340"
          )
          row (
              "ButtonMenuInvalid",
              "FUARAN227",
              Severity.Error,
              "button '{nodeId}' declares invalid action menu: {problem} (Phase 3341, D118)",
              "Phase 3341"
          )
          row (
              "SplitPanelFieldInvalid",
              "FUARAN228",
              Severity.Error,
              "splitPanel '{nodeId}' declares invalid {field}: {problem} (Phase 3342, D119)",
              "Phase 3342"
          ) ]

    let private byVariant: Map<string, DefectCodeRow> =
        table |> List.map (fun r -> r.Variant, r) |> Map.ofList

    /// The row for a variant. Total over every variant `describe` produces — the
    /// table test reflects over the defect union to hold that.
    let rowOf (variant: string) : DefectCodeRow =
        match Map.tryFind variant byVariant with
        | Some r -> r
        | None -> failwithf "PreEmitValidate.DefectCodes: no code-table row for variant '%s'" variant

    let private isHoleStart (c: char) =
        (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')

    let private isHoleChar (c: char) = isHoleStart c || (c >= '0' && c <= '9')

    /// Fill a template's `{name}` holes from `args`, in ONE left-to-right pass, so a
    /// value that itself contains a brace is copied rather than re-read as a hole.
    /// Only `{` + letter + letters/digits + `}` is a hole; any other brace is text
    /// (a message may quote a JSON object). A hole with no argument is left as written.
    let render (template: string) (args: (string * string) list) : string =
        // Pieces joined once at the end rather than a StringBuilder: the module is
        // Fable-compiled, and plain string pieces lower identically on every pipeline.
        let pieces = ResizeArray<string>()
        let mutable runStart = 0
        let mutable i = 0

        while i < template.Length do
            if template[i] = '{' && i + 1 < template.Length && isHoleStart template[i + 1] then
                let mutable j = i + 1

                while j < template.Length && isHoleChar template[j] do
                    j <- j + 1

                if j < template.Length && template[j] = '}' then
                    let name = template.Substring(i + 1, j - i - 1)

                    match List.tryFind (fun (k, _) -> k = name) args with
                    | Some(_, v) ->
                        pieces.Add(template.Substring(runStart, i - runStart))
                        pieces.Add v
                        runStart <- j + 1
                    | None -> ()

                    i <- j + 1
                else
                    i <- i + 1
            else
                i <- i + 1

        pieces.Add(template.Substring(runStart))
        String.concat "" pieces

    let private severityName (s: Severity) =
        match s with
        | Severity.Error -> "Error"
        | Severity.Warning -> "Warning"
        | Severity.Info -> "Info"

    /// The table as the Markdown `docs/ERROR_CODES.md` publishes between its
    /// generated-section markers: one heading per code (ordinal order), one fenced
    /// template per row. A test holds the document to this text byte for byte.
    let toMarkdown () : string =
        let lines = ResizeArray<string>()
        let line (s: string) = lines.Add(s + "\n")

        let codes = table |> List.map (fun r -> r.Code) |> List.distinct |> List.sort

        for code in codes do
            let rows = table |> List.filter (fun r -> r.Code = code)
            line (sprintf "#### `%s` — %s" code (severityName (List.head rows).Severity))
            line ""

            for r in rows do
                let notes = if r.Notes = "" then "" else sprintf " (%s)" r.Notes
                line (sprintf "`%s`%s" r.Variant notes)
                line ""
                line "```text"
                line r.Template
                line "```"
                line ""

        String.concat "" lines

/// The family a `FindingCode` belongs to: who raises a code that has no `PreEmitDefect`
/// case. The pre-emit family's codes are `DefectCodes.table`'s, and are not repeated here.
[<RequireQualifiedAccess>]
type FindingFamily =
    /// The build-time source-AST walker (`Fuaran.UI.Validator`), which reads F# source.
    | BuildTime
    /// The dead-on-decode lint (`DeadOnDecode.lint`), which reads a decoded tree.
    | DecodedLint
    /// The query-binding check (`QueryBinding`), which reads a tree against a resolved schema.
    | QueryBinding
    /// Allocated to a rule no check in this repository raises. Listed so the code is
    /// never minted again for something else.
    | Reserved

/// One code of the lint, query-binding and build-time families: the code, the severity
/// it is raised at, and the family that raises it. A check names its code by referring
/// to one of the `FindingCodes` values, never by writing the string.
type FindingCode =
    { Code: string
      Severity: Severity
      Family: FindingFamily }

/// Where a dead-on-decode finding is: the node, and the slot in the `SlotCapability`
/// vocabulary (`Spec.slot`).
type SlotLocation = { Node: string; Slot: string }

/// One finding of a lint or a build-time check — the ONE shape both families report in.
/// `'Location` is what the family can point at: a source position for the build-time
/// walker, a node and slot for the dead-on-decode lint.
///
/// `Code` and `Severity` are copied from the `FindingCode` the finding was created from
/// (`Finding.create`), so the code is a reference into the registry and a finding cannot
/// carry a code the registry does not hold. A check that escalates (FUARAN062 enforced,
/// FUARAN084 orchestrated) says so with `Finding.withSeverity`.
type Finding<'Location> =
    {
        Code: string
        Severity: Severity
        Location: 'Location
        Message: string
        /// The fix to make: the declarative remedy, the substitute to write, or the
        /// best-guess name. The build-time validator renders it as `suggestion`.
        Remedy: string option
        /// The §4d AI-recovery enumeration — the names that would have resolved — when
        /// there is one.
        AvailableFields: string list option
    }

/// Constructors for `Finding`.
[<RequireQualifiedAccess>]
module Finding =

    /// A finding raised under `code`, at the code's severity, with no remedy yet.
    let create (code: FindingCode) (location: 'Location) (message: string) : Finding<'Location> =
        { Code = code.Code
          Severity = code.Severity
          Location = location
          Message = message
          Remedy = None
          AvailableFields = None }

    /// The finding with its remedy stated.
    let withRemedy (remedy: string) (finding: Finding<'Location>) : Finding<'Location> =
        { finding with Remedy = Some remedy }

    /// The finding with its §4d recovery stated: the names that would have
    /// resolved, and the repair when there is one.
    let withRecovery
        (available: string list)
        (remedy: string option)
        (finding: Finding<'Location>)
        : Finding<'Location> =
        { finding with
            AvailableFields = Some available
            Remedy = remedy }

    /// The finding raised at `severity` rather than its code's default — for the two
    /// codes whose severity depends on how the check was run.
    let withSeverity (severity: Severity) (finding: Finding<'Location>) : Finding<'Location> =
        { finding with Severity = severity }

    /// Whether the finding is a fault, the one severity that fails a run.
    let isError (finding: Finding<'Location>) : bool = finding.Severity = Severity.Error

    /// Phase 2312 — THE lowering of a finding into Core's guided finding
    /// (`Fuaran.Core.Validator.Finding`, fuaran-core#489): the code, severity and
    /// message become the `Defect`, `locate` names its node (`None` for a finding
    /// about the whole subject), and the §4d recovery fields ride as the guidance —
    /// the remedy as its `Message` (`""` where none is stated), the available
    /// fields as its `Alternatives`. A finding stating neither is unguided. Every
    /// UI finding reaches Core's gates, judges and summaries through this one
    /// function; a pre-emit defect enters it through `findingOf`.
    let toCore (locate: 'Location -> 'Id option) (finding: Finding<'Location>) : Validator.Finding<'Id> =
        let defect: Defect<'Id> =
            { Code = finding.Code
              Severity = finding.Severity
              Message = finding.Message
              Node = locate finding.Location
              Family = ""
              Related = [] }

        match finding.Remedy, finding.AvailableFields with
        | None, None -> Validator.Finding.ofDefect defect
        | remedy, available ->
            let guidance: RejectionGuidance =
                { Message = defaultArg remedy ""
                  Alternatives = defaultArg available [] }

            Validator.Finding.guided guidance defect

/// The codes of the lint, query-binding and build-time families — with
/// `DefectCodes.table`, the one registry of `FUARAN*` codes. A check refers to the value;
/// `all` is what the allocation script and the census tests read.
[<RequireQualifiedAccess>]
module FindingCodes =

    let private code (family: FindingFamily) (severity: Severity) (c: string) : FindingCode =
        { Code = c
          Severity = severity
          Family = family }

    let private walker = code FindingFamily.BuildTime

    // ── The build-time walker (docs/ERROR_CODES.md §4 says what fires each) ──

    /// Two calls in one tree with one NodeId literal. The tree-time `DuplicateNodeId`
    /// code and severity, read from its row, so the two validators cannot disagree
    /// (Phase 2052; the walker raised FUARAN001 before — see `retired`).
    let duplicateNodeId =
        let r = DefectCodes.rowOf "DuplicateNodeId"
        walker r.Severity r.Code

    /// One NodeId literal in two different trees.
    let nodeIdAcrossTrees = walker Severity.Warning "FUARAN002"
    /// `binding.query` naming a query the manifest does not declare.
    let unresolvedQuery = walker Severity.Error "FUARAN010"
    /// `Action.dispatch` of a Msg case the manifest does not declare.
    let undeclaredMsgCase = walker Severity.Error "FUARAN020"
    /// A grid whose source query has no row type in the manifest.
    let gridRowTypeMissing = walker Severity.Warning "FUARAN030"
    /// A grid whose `toRow` parameter names a type other than the manifest's.
    let gridRowTypeMismatch = walker Severity.Error "FUARAN031"
    /// `binding.local` with `format = None`.
    let localWithoutFormat = walker Severity.Error "FUARAN042"
    /// `binding.local` flushing on commit in a project with no `Action.CommitLocal`.
    let localCommitUnhandled = walker Severity.Warning "FUARAN043"
    /// `binding.local` outside a Text / Number / RangedNumber field.
    let localOutsideTextField = walker Severity.Error "FUARAN044"
    /// A segmented choice with more than seven static options.
    let segmentedChoiceTooWide = walker Severity.Warning "FUARAN045"
    /// `gridLayoutTemplated` with a `repeat(N, 1fr)` template.
    let gridTemplateRepeatFr = walker Severity.Warning "FUARAN046"
    /// A static progress fraction outside `[0, 1]`.
    let progressFractionOutOfRange = walker Severity.Warning "FUARAN050"
    /// A static ranged-number value outside its bounds.
    let rangedNumberOutOfRange = walker Severity.Warning "FUARAN051"
    /// A Custom node declaring interior ids with no matching renderer registration.
    let customRendererUnregistered = walker Severity.Warning "FUARAN053"
    /// The project's Custom-node ratio above its ceiling.
    let customNodeRatio = walker Severity.Warning "FUARAN054"
    /// A Custom node with no content hash.
    let customWithoutContentHash = walker Severity.Warning "FUARAN055"
    /// Two fragment declarations with one name.
    let fragmentDuplicateName = walker Severity.Error "FUARAN056"
    /// A fragment reference no declaration names.
    let fragmentUnresolved = walker Severity.Error "FUARAN057"
    /// A fragment reference cycle.
    let fragmentCycle = walker Severity.Error "FUARAN058"
    /// A `Repeat` hole with an unbounded count space.
    let repeatUnbounded = walker Severity.Error "FUARAN059"
    /// An extra attribute whose key is outside `data-*` / `aria-*`.
    let extraAttributeKey = walker Severity.Warning "FUARAN060"
    /// A blank ISO-4217 currency code.
    let currencyBlank = walker Severity.Error "FUARAN061"
    /// A Custom content hash that disagrees with the body-shape hash. Error when the
    /// declaration is enforced; the check lowers it to a Warning otherwise.
    let customContentHashStale = walker Severity.Error "FUARAN062"
    /// A blank static href on a link.
    let blankHref = walker Severity.Warning "FUARAN063"
    /// A button whose `Disabled` is a constant-false static binding.
    let disabledConstantFalse = walker Severity.Warning "FUARAN064"
    /// A `Value` hole whose default lies outside its value space.
    let holeDefaultOutOfSpace = walker Severity.Error "FUARAN065"
    /// `Binding.Computed`, which erases on the wire. Advisory in hand-authored source;
    /// the check raises it to an Error in an orchestrated run.
    let computedHostOnly = walker Severity.Warning "FUARAN084"
    /// No manifest beside the project, so the schema-coupled rules are silent.
    let manifestMissing = walker Severity.Warning "FUARAN900"

    // ── The dead-on-decode lint ──

    /// A decoded event slot holding the `"<closure>"` sentinel: inert, and it suppresses
    /// the write-back default.
    let deadEventSlot = code FindingFamily.DecodedLint Severity.Warning "FUARAN080"
    /// A decoded display slot holding the sentinel: it renders blank and shadows the
    /// field-name form.
    let blankDisplaySlot = code FindingFamily.DecodedLint Severity.Warning "FUARAN081"

    // ── The query-binding check ──

    /// A query column bound into a sink whose scalar class it is not compatible with.
    let queryColumnTypeMismatch =
        code FindingFamily.QueryBinding Severity.Error "FUARAN066"

    /// A query-bound slot naming a column absent from the resolved schema.
    let queryColumnAbsent = code FindingFamily.QueryBinding Severity.Error "FUARAN067"

    // ── Reserved ──

    /// A Custom content-hash mismatch at op-stream replay, raised by a replaying apply
    /// engine rather than by any check here.
    let customReplayHashMismatch =
        code FindingFamily.Reserved Severity.Error "FUARAN052"

    /// Every code above, in code order.
    let all: FindingCode list =
        [ duplicateNodeId
          nodeIdAcrossTrees
          unresolvedQuery
          undeclaredMsgCase
          gridRowTypeMissing
          gridRowTypeMismatch
          localWithoutFormat
          localCommitUnhandled
          localOutsideTextField
          segmentedChoiceTooWide
          gridTemplateRepeatFr
          progressFractionOutOfRange
          rangedNumberOutOfRange
          customReplayHashMismatch
          customRendererUnregistered
          customNodeRatio
          customWithoutContentHash
          fragmentDuplicateName
          fragmentUnresolved
          fragmentCycle
          repeatUnbounded
          extraAttributeKey
          currencyBlank
          customContentHashStale
          blankHref
          disabledConstantFalse
          holeDefaultOutOfSpace
          queryColumnTypeMismatch
          queryColumnAbsent
          deadEventSlot
          blankDisplaySlot
          computedHostOnly
          manifestMissing ]

    /// Retired codes still ACCEPTED where a code is named (a suppression pragma), each
    /// with the code that now reports its defect. One release each: FUARAN001 was the
    /// build-time walker's duplicate-NodeId code until Phase 2052 (0.94.0) gave both
    /// validators the tree-time code, and it is accepted through the 0.94.x line.
    let retired: (string * FindingCode) list = [ "FUARAN001", duplicateNodeId ]

    /// The current code for `code`: itself, or the code a retired one now reports as.
    let canonical (code: string) : string =
        match List.tryFind (fun (old, _) -> old = code) retired with
        | Some(_, now) -> now.Code
        | None -> code

/// The variant and the message arguments of a defect — the per-case half of
/// `describe`, which renders the matching code-table row's template with them.
let private describeArgs (d: PreEmitDefect) : string * (string * string) list =
    match d with
    | PreEmitDefect.DuplicateNodeId(nodeId, count) -> "DuplicateNodeId", [ "nodeId", nodeId; "count", string count ]
    | PreEmitDefect.EmptyNodeId -> "EmptyNodeId", []
    | PreEmitDefect.EmptyCustomKindIdentifier(moduleId, componentId) ->
        "EmptyCustomKindIdentifier", [ "moduleId", moduleId; "componentId", componentId ]
    | PreEmitDefect.KindNotAdmitted(nodeId, kind, policy) ->
        "KindNotAdmitted", [ "nodeId", nodeId; "kind", kind; "policy", policy ]
    | PreEmitDefect.CustomPropSchemaViolation(nodeId, moduleId, componentId, propDefects) ->
        "CustomPropSchemaViolation",
        [ "nodeId", nodeId
          "moduleId", moduleId
          "componentId", componentId
          "propDefectCount", string (List.length propDefects) ]
    | PreEmitDefect.TabHeaderCountMismatch(nodeId, headerCount, childrenCount) ->
        "TabHeaderCountMismatch",
        [ "nodeId", nodeId
          "headerCount", string headerCount
          "childrenCount", string childrenCount ]
    | PreEmitDefect.TabTagCountMismatch(nodeId, tagCount, childrenCount) ->
        "TabTagCountMismatch",
        [ "nodeId", nodeId
          "tagCount", string tagCount
          "childrenCount", string childrenCount ]
    | PreEmitDefect.TabActiveTagWithoutTags nodeId -> "TabActiveTagWithoutTags", [ "nodeId", nodeId ]
    | PreEmitDefect.DecorativeFilter(declaringNodeId, name) ->
        "DecorativeFilter", [ "name", name; "declaringNodeId", declaringNodeId ]
    | PreEmitDefect.DanglingFilterReference(readerNodeId, name) ->
        "DanglingFilterReference", [ "readerNodeId", readerNodeId; "name", name ]
    | PreEmitDefect.UnreferencedTransformParam(readerNodeId, name) ->
        "UnreferencedTransformParam", [ "readerNodeId", readerNodeId; "name", name ]
    | PreEmitDefect.BlankGridColumn(nodeId, columnLabel) ->
        "BlankGridColumn", [ "nodeId", nodeId; "columnLabel", columnLabel ]
    | PreEmitDefect.UnstableRowIdentity nodeId -> "UnstableRowIdentity", [ "nodeId", nodeId ]
    | PreEmitDefect.OrphanQueryFetch(readerNodeId, queryName) ->
        "OrphanQueryFetch", [ "readerNodeId", readerNodeId; "queryName", queryName ]
    | PreEmitDefect.CallResultDropped(readerNodeId, endpoint) ->
        "CallResultDropped", [ "readerNodeId", readerNodeId; "endpoint", endpoint ]
    | PreEmitDefect.DanglingSelection(readerNodeId, target) ->
        "DanglingSelection", [ "readerNodeId", readerNodeId; "target", target ]
    | PreEmitDefect.SelectionOverNonProducer(readerNodeId, target) ->
        "SelectionOverNonProducer", [ "readerNodeId", readerNodeId; "target", target ]
    | PreEmitDefect.DuplicateWriteBackKey(stateKey, nodeId, fieldId, writers) ->
        "DuplicateWriteBackKey",
        [ "stateKey", stateKey
          "nodeId", nodeId
          "fieldId", fieldId
          "writerCount", string (List.length writers)
          "writers",
          (writers
           |> List.map (fun (nid, fid) -> sprintf "%s/%s" nid fid)
           |> String.concat ", ") ]
    | PreEmitDefect.InertControl(nodeId, control) -> "InertControl", [ "control", control; "nodeId", nodeId ]
    | PreEmitDefect.DuplicateSwitchMatch(nodeId, matchValue) ->
        "DuplicateSwitchMatch", [ "nodeId", nodeId; "matchValue", matchValue ]
    | PreEmitDefect.VisibleStateNoWriter(nodeId, key) -> "VisibleStateNoWriter", [ "nodeId", nodeId; "key", key ]
    | PreEmitDefect.SwitchCaseSelectorShape(nodeId, caseIndex, true) ->
        "SwitchCaseSelectorShape.BothPresent", [ "nodeId", nodeId; "caseIndex", string caseIndex ]
    | PreEmitDefect.SwitchCaseSelectorShape(nodeId, caseIndex, false) ->
        "SwitchCaseSelectorShape.NeitherPresent", [ "nodeId", nodeId; "caseIndex", string caseIndex ]
    | PreEmitDefect.UngroundedSwitchStateKey nodeId -> "UngroundedSwitchStateKey", [ "nodeId", nodeId ]
    | PreEmitDefect.ChartFieldUngrounded(nodeId, field, schemaColumns) ->
        "ChartFieldUngrounded",
        [ "nodeId", nodeId
          "field", field
          "schemaColumns", (String.concat ", " schemaColumns) ]
    | PreEmitDefect.ChartFieldTypeMismatch(nodeId, field, columnType) ->
        "ChartFieldTypeMismatch", [ "nodeId", nodeId; "field", field; "columnType", columnType ]
    | PreEmitDefect.ChartAnnotationNonFinite(nodeId, subject, value) ->
        "ChartAnnotationNonFinite", [ "nodeId", nodeId; "subject", subject; "value", value ]
    | PreEmitDefect.ChartAnnotationKeyUngrounded(nodeId, subject, key, 0) ->
        "ChartAnnotationKeyUngrounded.Absent", [ "nodeId", nodeId; "subject", subject; "key", key ]
    | PreEmitDefect.ChartAnnotationKeyUngrounded(nodeId, subject, key, occurrences) ->
        "ChartAnnotationKeyUngrounded.Repeated",
        [ "nodeId", nodeId
          "subject", subject
          "key", key
          "occurrences", string occurrences ]
    | PreEmitDefect.ChartAnnotationAxisMismatch(nodeId, subject, addressForm, axisForm) ->
        "ChartAnnotationAxisMismatch",
        [ "nodeId", nodeId
          "subject", subject
          "addressForm", addressForm
          "axisForm", axisForm ]
    | PreEmitDefect.ChartAnnotationDateUnparseable(nodeId, subject, iso) ->
        "ChartAnnotationDateUnparseable", [ "nodeId", nodeId; "subject", subject; "iso", iso ]
    | PreEmitDefect.ChartAnnotationRangeUnordered(nodeId, subject, fromText, toText) ->
        "ChartAnnotationRangeUnordered",
        [ "nodeId", nodeId; "subject", subject; "fromText", fromText; "toText", toText ]
    | PreEmitDefect.ChartPieSeriesShape(nodeId, seriesCount) ->
        "ChartPieSeriesShape", [ "nodeId", nodeId; "seriesCount", string seriesCount ]
    | PreEmitDefect.ChartSeriesUnnamed(nodeId, found) -> "ChartSeriesUnnamed", [ "nodeId", nodeId; "found", found ]
    | PreEmitDefect.ChartScaleMeaningless(nodeId, kind) -> "ChartScaleMeaningless", [ "nodeId", nodeId; "kind", kind ]
    | PreEmitDefect.ChartHeatmapFieldShape(nodeId, fieldCount) ->
        "ChartHeatmapFieldShape", [ "nodeId", nodeId; "fieldCount", string fieldCount ]
    | PreEmitDefect.ChartWithheldFieldNotBoolean(nodeId, field, columnType) ->
        "ChartWithheldFieldNotBoolean", [ "nodeId", nodeId; "field", field; "columnType", columnType ]
    | PreEmitDefect.ChartChannelKindUnsupported(nodeId, channel, kind, accepts) ->
        "ChartChannelKindUnsupported", [ "nodeId", nodeId; "channel", channel; "kind", kind; "accepts", accepts ]
    | PreEmitDefect.ChartIntervalSeriesShape(nodeId, seriesCount) ->
        "ChartIntervalSeriesShape", [ "nodeId", nodeId; "seriesCount", string seriesCount ]
    | PreEmitDefect.ChartSortByTemporal nodeId -> "ChartSortByTemporal", [ "nodeId", nodeId ]
    | PreEmitDefect.KeptMember(nodeId, path) -> "KeptMember", [ "nodeId", nodeId; "path", path ]
    | PreEmitDefect.ChartStackedMeaningless(nodeId, kind) ->
        "ChartStackedMeaningless", [ "nodeId", nodeId; "kind", kind ]
    | PreEmitDefect.InertEditableGrid nodeId -> "InertEditableGrid", [ "nodeId", nodeId ]
    | PreEmitDefect.MaxDepthExceeded(nodeId, limit) -> "MaxDepthExceeded", [ "nodeId", nodeId; "limit", string limit ]
    | PreEmitDefect.SkeletonRowsOutOfRange(nodeId, rows) ->
        "SkeletonRowsOutOfRange",
        [ "nodeId", nodeId
          "rows", string rows
          "maxRows", string WireLimits.MaxSkeletonRows ]
    | PreEmitDefect.BadgeToneContradictsLabel(nodeId, label, variant) ->
        "BadgeToneContradictsLabel", [ "nodeId", nodeId; "label", label; "variant", variant ]
    | PreEmitDefect.PillToneContradictsValue(nodeId, value, tone) ->
        "PillToneContradictsValue", [ "nodeId", nodeId; "value", value; "tone", tone ]
    | PreEmitDefect.UnstyledDateFormat nodeId -> "UnstyledDateFormat", [ "nodeId", nodeId ]
    | PreEmitDefect.FallbackRepeatsKind(nodeId, kind) -> "FallbackRepeatsKind", [ "nodeId", nodeId; "kind", kind ]
    | PreEmitDefect.NestedFallback(nodeId, innerId) -> "NestedFallback", [ "nodeId", nodeId; "innerId", innerId ]
    | PreEmitDefect.HostNodeCountExceeded(nodeId, limit, measured, limits) ->
        "HostNodeCountExceeded",
        [ "measured", string measured
          "limit", string limit
          "limits", limits
          "nodeId", nodeId ]
    | PreEmitDefect.HostDepthExceeded(nodeId, limit, measured, limits) ->
        "HostDepthExceeded",
        [ "nodeId", nodeId
          "limit", string limit
          "limits", limits
          "measured", string measured ]
    | PreEmitDefect.HostChildrenExceeded(nodeId, limit, measured, limits) ->
        "HostChildrenExceeded",
        [ "nodeId", nodeId
          "measured", string measured
          "limit", string limit
          "limits", limits ]
    | PreEmitDefect.HostGridRowsExceeded(nodeId, limit, measured, limits) ->
        "HostGridRowsExceeded",
        [ "nodeId", nodeId
          "measured", string measured
          "limit", string limit
          "limits", limits ]
    | PreEmitDefect.HostPayloadBytesExceeded(nodeId, limit, measured, limits) ->
        "HostPayloadBytesExceeded",
        [ "nodeId", nodeId
          "measured", string measured
          "limit", string limit
          "limits", limits ]
    | PreEmitDefect.UnsafeUrlScheme(nodeId, slot, reason) ->
        "UnsafeUrlScheme", [ "nodeId", nodeId; "slot", slot; "reason", reason ]
    | PreEmitDefect.UnsafeCssValue(nodeId, slot, value) ->
        "UnsafeCssValue", [ "nodeId", nodeId; "value", value; "slot", slot ]
    | PreEmitDefect.MalformedTrackList(nodeId, value) -> "MalformedTrackList", [ "nodeId", nodeId; "value", value ]
    | PreEmitDefect.UnsafePaintValue(nodeId, slot, value) ->
        "UnsafePaintValue", [ "nodeId", nodeId; "value", value; "slot", slot ]
    | PreEmitDefect.UnsupportedLinkAnchor(nodeId, slot, value) ->
        "UnsupportedLinkAnchor", [ "nodeId", nodeId; "slot", slot; "value", value ]
    | PreEmitDefect.ProtectedNonMailtoLink nodeId -> "ProtectedNonMailtoLink", [ "nodeId", nodeId ]
    | PreEmitDefect.PageSizeWithoutPageKey nodeId -> "PageSizeWithoutPageKey", [ "nodeId", nodeId ]
    | PreEmitDefect.DoublePagedGrid(nodeId, pageStateKey) ->
        "DoublePagedGrid", [ "nodeId", nodeId; "pageStateKey", pageStateKey ]
    | PreEmitDefect.UnhonourableSort(nodeId, SortDefect.NoSortStateKey label) ->
        "UnhonourableSort.NoSortStateKey", [ "nodeId", nodeId; "label", label ]
    | PreEmitDefect.UnhonourableSort(nodeId, SortDefect.ColumnHasNoField label) ->
        "UnhonourableSort.ColumnHasNoField", [ "nodeId", nodeId; "label", label ]
    | PreEmitDefect.UnhonourableSort(nodeId, SortDefect.DefaultSortColumnOutOfRange(column, count)) ->
        "UnhonourableSort.DefaultSortColumnOutOfRange",
        [ "nodeId", nodeId; "column", string column; "count", string count ]
    | PreEmitDefect.UneditableColumnDeclared(nodeId, columnLabel, EditDefect.GridNotEditable) ->
        "UneditableColumnDeclared.GridNotEditable", [ "nodeId", nodeId; "columnLabel", columnLabel ]
    | PreEmitDefect.UneditableColumnDeclared(nodeId, columnLabel, EditDefect.NoReachableDestination) ->
        "UneditableColumnDeclared.NoReachableDestination", [ "nodeId", nodeId; "columnLabel", columnLabel ]
    | PreEmitDefect.ChartTemporalXNotDate(nodeId, field, columnType) ->
        "ChartTemporalXNotDate", [ "nodeId", nodeId; "field", field; "columnType", columnType ]
    | PreEmitDefect.SetStateNoReader(nodeId, key) -> "SetStateNoReader", [ "nodeId", nodeId; "key", key ]
    | PreEmitDefect.ReservedStateKeyWrite(nodeId, key, true) ->
        "ReservedStateKeyWrite.Declared", [ "nodeId", nodeId; "key", key ]
    | PreEmitDefect.ReservedStateKeyWrite(nodeId, key, false) ->
        "ReservedStateKeyWrite.Undeclared", [ "nodeId", nodeId; "key", key ]
    | PreEmitDefect.DateLiteralWhereNowPlausible(nodeId, literal) ->
        "DateLiteralWhereNowPlausible", [ "nodeId", nodeId; "literal", literal ]
    | PreEmitDefect.SwitchKeyNoWriter(nodeId, key) -> "SwitchKeyNoWriter", [ "nodeId", nodeId; "key", key ]
    | PreEmitDefect.TransformSourceInert(nodeId, key) -> "TransformSourceInert", [ "nodeId", nodeId; "key", key ]
    | PreEmitDefect.ConflictingStateSeeds(key, firstNodeId, secondNodeId) ->
        "ConflictingStateSeeds", [ "key", key; "firstNodeId", firstNodeId; "secondNodeId", secondNodeId ]
    | PreEmitDefect.DuplicateInlineTable(firstNodeId, secondNodeId, seedKey) ->
        "DuplicateInlineTable",
        [ "firstNodeId", firstNodeId
          "secondNodeId", secondNodeId
          "seedKeyState",
          (match seedKey with
           | Some k -> sprintf "'%s' already declares one" k
           | None -> "neither declares one yet") ]
    | PreEmitDefect.CompareKeyUnreachable(nodeId, fieldId, key) ->
        "CompareKeyUnreachable", [ "nodeId", nodeId; "fieldId", fieldId; "key", key ]
    | PreEmitDefect.RuleSlotUnhonourable(nodeId, fieldId, slot, control) ->
        "RuleSlotUnhonourable",
        [ "nodeId", nodeId
          "fieldId", fieldId
          "slot",
          (match slot with
           | RuleSlot.Format -> "rule.format"
           | RuleSlot.Pattern -> "rule.pattern"
           | RuleSlot.MinLength -> "rule.minLength"
           | RuleSlot.MaxLength -> "rule.maxLength")
          "control", control ]
    | PreEmitDefect.CompareDuplicatesBound(nodeId, fieldId, bound) ->
        "CompareDuplicatesBound", [ "nodeId", nodeId; "fieldId", fieldId; "bound", bound ]
    | PreEmitDefect.MediaWithoutLabel nodeId -> "MediaWithoutLabel", [ "nodeId", nodeId ]
    | PreEmitDefect.TrackWithoutLabel(nodeId, trackIndex) ->
        "TrackWithoutLabel", [ "nodeId", nodeId; "trackIndex", string trackIndex ]
    | PreEmitDefect.EmbedWithoutTitle nodeId -> "EmbedWithoutTitle", [ "nodeId", nodeId ]
    | PreEmitDefect.EmbedSandboxWeakened nodeId -> "EmbedSandboxWeakened", [ "nodeId", nodeId ]
    | PreEmitDefect.EmptyTooltipDeclaration nodeId -> "EmptyTooltipDeclaration", [ "nodeId", nodeId ]
    | PreEmitDefect.TooltipOnHiddenNode nodeId -> "TooltipOnHiddenNode", [ "nodeId", nodeId ]
    | PreEmitDefect.ComboboxWithoutOptions(nodeId, fieldId) ->
        "ComboboxWithoutOptions", [ "fieldId", fieldId; "nodeId", nodeId ]
    | PreEmitDefect.RatingValueOutOfScale(nodeId, fieldId, value, max) ->
        "RatingValueOutOfScale",
        [ "fieldId", fieldId
          "nodeId", nodeId
          "value", sprintf "%g" value
          "max", string max ]
    | PreEmitDefect.ColorValueNotHex(nodeId, fieldId, value) ->
        "ColorValueNotHex", [ "fieldId", fieldId; "nodeId", nodeId; "value", value ]
    | PreEmitDefect.TokensAdmitsNothing(nodeId, fieldId) ->
        "TokensAdmitsNothing", [ "fieldId", fieldId; "nodeId", nodeId ]
    | PreEmitDefect.TokensStaticDuplicate(nodeId, fieldId, token) ->
        "TokensStaticDuplicate", [ "fieldId", fieldId; "nodeId", nodeId; "token", token ]
    | PreEmitDefect.CurveScaleEmpty(nodeId, fieldId, axis, min, max) ->
        "CurveScaleEmpty",
        [ "fieldId", fieldId
          "nodeId", nodeId
          "axis", axis
          "min", sprintf "%g" min
          "max", sprintf "%g" max ]
    | PreEmitDefect.CurveKnotsInvalid(nodeId, fieldId, detail) ->
        "CurveKnotsInvalid", [ "fieldId", fieldId; "nodeId", nodeId; "detail", detail ]
    | PreEmitDefect.CurveKnotOutsideScale(nodeId, fieldId, detail) ->
        "CurveKnotOutsideScale", [ "fieldId", fieldId; "nodeId", nodeId; "detail", detail ]
    | PreEmitDefect.UploadGestureWithoutHandler(nodeId, gestures) ->
        "UploadGestureWithoutHandler", [ "nodeId", nodeId; "gestures", gestures ]
    | PreEmitDefect.CaptureAcceptMismatch(nodeId, device, accept) ->
        "CaptureAcceptMismatch",
        [ "nodeId", nodeId
          "device", (device.ToLowerInvariant())
          "accept",
          (if List.isEmpty accept then
               "empty — every file type"
           else
               String.concat ", " accept) ]
    | PreEmitDefect.PopoverWithoutAnchor(nodeId, None) -> "PopoverWithoutAnchor.NoAnchor", [ "nodeId", nodeId ]
    | PreEmitDefect.PopoverWithoutAnchor(nodeId, Some target) ->
        "PopoverWithoutAnchor.DanglingAnchor", [ "nodeId", nodeId; "target", target ]
    | PreEmitDefect.AnchorOnBlockingModal(nodeId, anchor) ->
        "AnchorOnBlockingModal", [ "nodeId", nodeId; "anchor", anchor ]
    | PreEmitDefect.DirectionOnTextlessNode(nodeId, kind) ->
        "DirectionOnTextlessNode", [ "nodeId", nodeId; "kind", kind ]
    | PreEmitDefect.DeadPrintBreak(nodeId, PrintBreakDefect.RepeatHeaderNoHeader) ->
        "DeadPrintBreak.RepeatHeaderNoHeader", [ "nodeId", nodeId ]
    | PreEmitDefect.DeadPrintBreak(nodeId, PrintBreakDefect.NoSubtreeToKeepTogether) ->
        "DeadPrintBreak.NoSubtreeToKeepTogether", [ "nodeId", nodeId ]
    | PreEmitDefect.DeadExportAffordance(nodeId, ExportDefect.NoRowSource) ->
        "DeadExportAffordance.NoRowSource", [ "nodeId", nodeId ]
    | PreEmitDefect.DeadExportAffordance(nodeId, ExportDefect.NoColumns) ->
        "DeadExportAffordance.NoColumns", [ "nodeId", nodeId ]
    | PreEmitDefect.TreeItemIdDuplicated(nodeId, itemId) ->
        "TreeItemIdDuplicated", [ "nodeId", nodeId; "itemId", itemId ]
    | PreEmitDefect.DeadTransferPairing(nodeId, key, TransferDefect.NoSource) ->
        "DeadTransferPairing.NoSource", [ "nodeId", nodeId; "key", key ]
    | PreEmitDefect.DeadTransferPairing(nodeId, key, TransferDefect.NoTarget) ->
        "DeadTransferPairing.NoTarget", [ "nodeId", nodeId; "key", key ]
    | PreEmitDefect.TransferWithoutRowIdentity nodeId -> "TransferWithoutRowIdentity", [ "nodeId", nodeId ]
    | PreEmitDefect.EditRecordOverwritesRows(nodeId, key) ->
        "EditRecordOverwritesRows", [ "nodeId", nodeId; "key", key ]
    | PreEmitDefect.DeadEditRecord(nodeId, key, EditRecordDefect.NoDestination) ->
        "DeadEditRecord.NoDestination", [ "nodeId", nodeId; "key", key ]
    | PreEmitDefect.DeadEditRecord(nodeId, key, EditRecordDefect.DestinationNotOwnSource) ->
        "DeadEditRecord.DestinationNotOwnSource", [ "nodeId", nodeId; "key", key ]
    | PreEmitDefect.DeadAutoAdvance(nodeId, AutoAdvanceDefect.NoWritableSelector) ->
        "DeadAutoAdvance.NoWritableSelector", [ "nodeId", nodeId ]
    | PreEmitDefect.DeadAutoAdvance(nodeId, AutoAdvanceDefect.NotEnoughCases) ->
        "DeadAutoAdvance.NotEnoughCases", [ "nodeId", nodeId ]
    | PreEmitDefect.TreeItemWithoutLabel(nodeId, itemId) ->
        "TreeItemWithoutLabel", [ "nodeId", nodeId; "itemId", itemId ]
    | PreEmitDefect.InteractiveWithoutAccessibleName(nodeId, kind, slot) ->
        "InteractiveWithoutAccessibleName", [ "kind", kind; "nodeId", nodeId; "slot", slot ]
    | PreEmitDefect.DanglingAccessibilityReference(nodeId, slot, target) ->
        "DanglingAccessibilityReference",
        [ "nodeId", nodeId
          "slot", slot
          "target", target
          // The attribute name, spelled out rather than lower-cased at
          // runtime: `Fuaran.UI` is ASCII-only and culture-free by policy
          // (see the FUARAN102 scanner's note), and the pair is closed. The
          // fallback is not dead code — the generated defect vocabulary
          // renders every message from a SENTINEL slot value, and a two-arm
          // `if` would have it claim `aria-describedby` for a slot named
          // `<slot>`. Echoing the slot renders a shape rather than a wrong
          // claim, which is what that artefact is for.
          "attribute",
          (match slot with
           | "labelledBy" -> "aria-labelledby"
           | "describedBy" -> "aria-describedby"
           | other -> "aria-" + other) ]
    | PreEmitDefect.EmptyAccessibilityDeclaration(nodeId, slot) ->
        "EmptyAccessibilityDeclaration", [ "nodeId", nodeId; "slot", slot ]
    | PreEmitDefect.WireLossyActionClosure(nodeId, slot) -> "WireLossyActionClosure", [ "nodeId", nodeId; "slot", slot ]
    | PreEmitDefect.GridFieldUngrounded(nodeId, field, schemaColumns) ->
        "GridFieldUngrounded",
        [ "nodeId", nodeId
          "field", field
          "schemaColumns", (String.concat ", " schemaColumns) ]
    | PreEmitDefect.PillFieldUngrounded(nodeId, columnLabel, field, schemaColumns) ->
        "PillFieldUngrounded",
        [ "nodeId", nodeId
          "columnLabel", columnLabel
          "field", field
          "schemaColumns", (String.concat ", " schemaColumns) ]
    | PreEmitDefect.ActionColumnField(nodeId, columnLabel, field) ->
        "ActionColumnField", [ "nodeId", nodeId; "columnLabel", columnLabel; "field", field ]
    | PreEmitDefect.MultiSelectValueIgnored nodeId -> "MultiSelectValueIgnored", [ "nodeId", nodeId ]
    | PreEmitDefect.SilentUrgentCallout(nodeId, tone) -> "SilentUrgentCallout", [ "nodeId", nodeId; "tone", tone ]
    | PreEmitDefect.PageSourceNotRequest(nodeId, kind, slot, found) ->
        "PageSourceNotRequest", [ "nodeId", nodeId; "kind", kind; "slot", slot; "found", found ]
    | PreEmitDefect.PageInlineRows(nodeId, kind, slot) ->
        "PageInlineRows", [ "nodeId", nodeId; "kind", kind; "slot", slot ]
    | PreEmitDefect.ProjectionSourceUnbound(projection, nodeId, source) ->
        "ProjectionSourceUnbound", [ "projection", projection; "nodeId", nodeId; "source", source ]
    | PreEmitDefect.ProjectionFieldUndeclared(projection, nodeId, field) ->
        "ProjectionFieldUndeclared", [ "projection", projection; "nodeId", nodeId; "field", field ]
    | PreEmitDefect.ProjectionFieldNotNumeric(projection, nodeId, field, kind) ->
        "ProjectionFieldNotNumeric", [ "projection", projection; "nodeId", nodeId; "field", field; "kind", kind ]
    | PreEmitDefect.ProjectionPipelineSourceInvalid(projection, source) ->
        "ProjectionPipelineSourceInvalid", [ "projection", projection; "source", source ]
    | PreEmitDefect.ProjectionPipelineVerbDisallowed(projection, verb) ->
        "ProjectionPipelineVerbDisallowed", [ "projection", projection; "verb", verb ]
    | PreEmitDefect.ProjectionPipelineBoundExceeded(projection, steps, maxSteps) ->
        "ProjectionPipelineBoundExceeded",
        [ "projection", projection; "steps", string steps; "maxSteps", string maxSteps ]
    | PreEmitDefect.ProjectionAccountSourceInvalid(projection, kind, source) ->
        "ProjectionAccountSourceInvalid", [ "projection", projection; "kind", kind; "source", source ]
    | PreEmitDefect.TreeGridFieldInvalid(nodeId, field, problem) ->
        "TreeGridFieldInvalid", [ "nodeId", nodeId; "field", field; "problem", problem ]
    | PreEmitDefect.ButtonMenuInvalid(nodeId, problem) -> "ButtonMenuInvalid", [ "nodeId", nodeId; "problem", problem ]
    | PreEmitDefect.SplitPanelFieldInvalid(nodeId, field, problem) ->
        "SplitPanelFieldInvalid", [ "nodeId", nodeId; "field", field; "problem", problem ]
    | PreEmitDefect.DrawingManipulationEmpty nodeId -> "DrawingManipulationEmpty", [ "nodeId", nodeId ]
    | PreEmitDefect.DrawingManipulationStateKeyInvalid(nodeId, channel, stateKey, reason) ->
        "DrawingManipulationStateKeyInvalid",
        [ "nodeId", nodeId; "channel", channel; "stateKey", stateKey; "reason", reason ]
    | PreEmitDefect.DrawingManipulationBoundsInvalid(nodeId, channel, detail) ->
        "DrawingManipulationBoundsInvalid", [ "nodeId", nodeId; "channel", channel; "detail", detail ]
    | PreEmitDefect.DrawingManipulationParamInvalid(nodeId, channel, detail) ->
        "DrawingManipulationParamInvalid", [ "nodeId", nodeId; "channel", channel; "detail", detail ]
    | PreEmitDefect.DrawingManipulationDuplicateStateKey(nodeId, stateKey, channels) ->
        "DrawingManipulationDuplicateStateKey",
        [ "nodeId", nodeId
          "stateKey", stateKey
          "channels", String.concat ", " channels ]
    | PreEmitDefect.DrawingManipulationViewBoxDegenerate(nodeId, width, height) ->
        "DrawingManipulationViewBoxDegenerate",
        [ "nodeId", nodeId; "width", sprintf "%g" width; "height", sprintf "%g" height ]
    | PreEmitDefect.DrawingHandlesLimitExceeded(nodeId, count, maxHandles) ->
        "DrawingHandlesLimitExceeded", [ "nodeId", nodeId; "count", string count; "maxHandles", string maxHandles ]
    | PreEmitDefect.DrawingHandleIdInvalid(nodeId, handleIndex, handleId, reason) ->
        "DrawingHandleIdInvalid",
        [ "nodeId", nodeId
          "handleIndex", string handleIndex
          "handleId", handleId
          "reason", reason ]
    | PreEmitDefect.DrawingHandleLabelEmpty(nodeId, handleIndex, handleId) ->
        "DrawingHandleLabelEmpty", [ "nodeId", nodeId; "handleIndex", string handleIndex; "handleId", handleId ]
    | PreEmitDefect.DrawingHandleNoBoundAxis(nodeId, handleIndex, handleId) ->
        "DrawingHandleNoBoundAxis", [ "nodeId", nodeId; "handleIndex", string handleIndex; "handleId", handleId ]
    | PreEmitDefect.DrawingHandleStateKeyInvalid(nodeId, handleIndex, handleId, axis, stateKey, reason) ->
        "DrawingHandleStateKeyInvalid",
        [ "nodeId", nodeId
          "handleIndex", string handleIndex
          "handleId", handleId
          "axis", axis
          "stateKey", stateKey
          "reason", reason ]
    | PreEmitDefect.DrawingHandleBoundsInvalid(nodeId, handleIndex, handleId, axis, detail) ->
        "DrawingHandleBoundsInvalid",
        [ "nodeId", nodeId
          "handleIndex", string handleIndex
          "handleId", handleId
          "axis", axis
          "detail", detail ]
    | PreEmitDefect.DrawingHandleParamInvalid(nodeId, handleIndex, handleId, detail) ->
        "DrawingHandleParamInvalid",
        [ "nodeId", nodeId
          "handleIndex", string handleIndex
          "handleId", handleId
          "detail", detail ]
    | PreEmitDefect.DrawingHandleDuplicateStateKey(nodeId, stateKey, owners) ->
        "DrawingHandleDuplicateStateKey",
        [ "nodeId", nodeId; "stateKey", stateKey; "owners", String.concat ", " owners ]
    | PreEmitDefect.DrawingHandlesViewBoxDegenerate(nodeId, width, height) ->
        "DrawingHandlesViewBoxDegenerate",
        [ "nodeId", nodeId; "width", sprintf "%g" width; "height", sprintf "%g" height ]
    | PreEmitDefect.MainLandmarkDuplicateOrNested(nodeId, reason) ->
        "MainLandmarkDuplicateOrNested", [ "nodeId", nodeId; "reason", reason ]
    | PreEmitDefect.EmbedSourceShape(nodeId, reason) -> "EmbedSourceShape", [ "nodeId", nodeId; "reason", reason ]
    | PreEmitDefect.EmbedInlinePermissionsDisallowed nodeId -> "EmbedInlinePermissionsDisallowed", [ "nodeId", nodeId ]
    | PreEmitDefect.EmbedUnsafeSrcDoc(nodeId, reason) -> "EmbedUnsafeSrcDoc", [ "nodeId", nodeId; "reason", reason ]
    | PreEmitDefect.UnsafeBoxThemeScope(nodeId, property, reason) ->
        "UnsafeBoxThemeScope", [ "nodeId", nodeId; "property", property; "reason", reason ]
    | PreEmitDefect.DuplicateBoxKeyBinding(nodeId, key) -> "DuplicateBoxKeyBinding", [ "nodeId", nodeId; "key", key ]
    | PreEmitDefect.ChartHorizontalUnsupported(nodeId, declared) ->
        "ChartHorizontalUnsupported", [ "nodeId", nodeId; "declared", declared ]
    | PreEmitDefect.ChartSeriesShape(nodeId, problem) -> "ChartSeriesShape", [ "nodeId", nodeId; "problem", problem ]
    | PreEmitDefect.ChartSecondaryAxisShape(nodeId, problem) ->
        "ChartSecondaryAxisShape", [ "nodeId", nodeId; "problem", problem ]
    | PreEmitDefect.ChartNormalizedShape(nodeId, problem) ->
        "ChartNormalizedShape", [ "nodeId", nodeId; "problem", problem ]
    | PreEmitDefect.ChartValueScale(nodeId, problem) -> "ChartValueScale", [ "nodeId", nodeId; "problem", problem ]
    | PreEmitDefect.ChartHistogramShape(nodeId, problem) ->
        "ChartHistogramShape", [ "nodeId", nodeId; "problem", problem ]
    | PreEmitDefect.ChartDonutShape(nodeId, problem) -> "ChartDonutShape", [ "nodeId", nodeId; "problem", problem ]
    | PreEmitDefect.ChartStateKeys(nodeId, problem) -> "ChartStateKeys", [ "nodeId", nodeId; "problem", problem ]
    | PreEmitDefect.DrawingHandleScaleInvalid(nodeId, handleIndex, handleId, axis, detail) ->
        "DrawingHandleScaleInvalid",
        [ "nodeId", nodeId
          "handleIndex", string handleIndex
          "handleId", handleId
          "axis", axis
          "detail", detail ]
    | PreEmitDefect.ChartHandleInvalid(nodeId, problem) ->
        "ChartHandleInvalid", [ "nodeId", nodeId; "problem", problem ]
    | PreEmitDefect.ChartMarkShape(nodeId, problem) -> "ChartMarkShape", [ "nodeId", nodeId; "problem", problem ]
    | PreEmitDefect.RowButtonPredicate(nodeId, columnLabel, problem) ->
        "RowButtonPredicate", [ "nodeId", nodeId; "columnLabel", columnLabel; "problem", problem ]
    | PreEmitDefect.DrawingStrokeDashInvalid(nodeId, problem) ->
        "DrawingStrokeDashInvalid", [ "nodeId", nodeId; "problem", problem ]
    | PreEmitDefect.SliderInvalidBounds(nodeId, fieldId, reason) ->
        "SliderInvalidBounds", [ "nodeId", nodeId; "fieldId", fieldId; "reason", reason ]
    | PreEmitDefect.SliderValueOutOfRange(nodeId, fieldId, value, mn, mx) ->
        "SliderValueOutOfRange",
        [ "nodeId", nodeId
          "fieldId", fieldId
          "value", sprintf "%g" value
          "min", sprintf "%g" mn
          "max", sprintf "%g" mx ]

/// Render a defect as its stable (code, severity, message) triple — the ONE
/// projection every consumer shares (the .NET validator oracle, certification
/// counterexamples, and Fable-side hosts surfacing advisories to a model).
/// Exhaustive by construction: a new defect case cannot compile without its
/// `describeArgs` arm, and cannot pass the suite without its `DefectCodes.table` row.
let describe (d: PreEmitDefect) : string * Severity * string =
    let variant, args = describeArgs d
    let row = DefectCodes.rowOf variant
    row.Code, row.Severity, DefectCodes.render row.Template args

/// The code-table variant a defect renders through — the `Variant` of the
/// `DefectCodes.table` row `describe` reads its code, severity and template from.
let describeVariant (d: PreEmitDefect) : string = fst (describeArgs d)

// ── The schema-grounding window FUARAN086 and FUARAN114 share (Phase 1486) ──
//
// Both rules ask the same question of a `Binding.Transform`: which columns can
// this source PRODUCE, and is the name the author wrote one of them. Until this
// phase the answer was derived by hand and only for the trivial case — an
// `Embedded` table with an EMPTY pipeline — because no static output-schema
// derivation existed in the pinned substrate. `Fuaran.Compute.DataFrame` 0.18.0
// ships `SchemaWalk` (fuaran-core#112), so the answer is a call now, and the two
// rules reach it through this one helper rather than each keeping a copy.
//
// The walk is total and evaluates nothing, and it carries its own ignorance in
// its SHAPE: `Closed` means these columns and no others, `AtLeast` means these
// are present and the rest are unnameable. Only `Closed` supports a NEGATIVE
// verdict — which is exactly the fuaran-core#90 restraint both rules already
// state (refuse only what is PROVABLY wrong), now held by the type rather than
// by the narrowness of the pattern that reached it.
//
// `noSources` on both arms is deliberate: a `DataSource.Ref` names rows the HOST
// resolves, and this validator has no host. So a `Ref` opens the walk and both
// rules stand down over it — unless a later `Project` or `GroupBy` CLOSES the
// set on its own terms, which is sound whatever the input was, because those
// verbs' outputs are exactly the names they list.
//
// FSharp.Core-only and Fable-clean, like everything else in this file.

let private producedSchema (source: DataSource) (pipeline: Transform list) : SchemaKnowledge =
    SchemaWalk.ofPipelineFrom SchemaWalk.noSources (SchemaWalk.ofSource SchemaWalk.noSources source) pipeline

// ── FUARAN102 — a hardcoded date where the host's instant was meant ──
//
// Everything below is ASCII-only character scanning on purpose: `Fuaran.UI` is
// Fable-compiled and FSharp.Core-only, and the cues this rule matches are ASCII
// phrases. Hand-rolling the scan keeps one behaviour across every host tier
// rather than inheriting a runtime's culture rules, which is the same reasoning
// the canonical encoder is hand-written.

let private isAsciiDigit (c: char) = c >= '0' && c <= '9'

let private isWordChar (c: char) =
    isAsciiDigit c || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')

let private lowerAscii (c: char) =
    if c >= 'A' && c <= 'Z' then char (int c + 32) else c

/// True when an ISO-8601 calendar date (`YYYY-MM-DD`) starts at `i` — four
/// digits, a hyphen, a month in 01–12, a hyphen, a day in 01–31 — with no digit
/// immediately either side, so a part number like `12345-67-890` is not a date.
/// The day is range-checked but not calendar-checked: a validator that refused
/// `2026-02-30` here would be answering a different question.
let private isoDateAt (s: string) (i: int) : bool =
    let digitsAt start count =
        start + count <= s.Length
        && (let mutable ok = true

            for k in start .. start + count - 1 do
                if not (isAsciiDigit s[k]) then
                    ok <- false

            ok)

    let twoDigitValue start =
        (int s[start] - int '0') * 10 + (int s[start + 1] - int '0')

    i + 10 <= s.Length
    && digitsAt i 4
    && s[i + 4] = '-'
    && digitsAt (i + 5) 2
    && s[i + 7] = '-'
    && digitsAt (i + 8) 2
    && (let month = twoDigitValue (i + 5)
        let day = twoDigitValue (i + 8)
        month >= 1 && month <= 12 && day >= 1 && day <= 31)
    && (i = 0 || not (isAsciiDigit s[i - 1]))
    && (i + 10 = s.Length || not (isAsciiDigit s[i + 10]))

/// The first ISO-8601 date `s` holds, if any.
let private isoDateIn (s: string) : string option =
    // `IsNullOrEmpty` rather than `isNull`: a hand-built or wire-decoded record
    // can carry a null the type says cannot exist, and this spelling states that
    // without a file-scoped nullness suppression.
    if System.String.IsNullOrEmpty s then
        None
    else
        let mutable found = None
        let mutable i = 0

        while found.IsNone && i + 10 <= s.Length do
            if isoDateAt s i then
                found <- Some(s.Substring(i, 10))

            i <- i + 1

        found

/// Phrases that name the CURRENT instant rather than a stated one. Deliberately
/// small: a bare "now" is excluded because "Now available — 2026-09-01" is a
/// future event, not a stale clock, and one such false positive costs more than
/// several missed findings. "as of" alone is excluded for the same reason — it
/// prefaces a historical cut-off at least as often as a live one.
let private nowCuePhrases =
    [| "current date"
       "date generated"
       "generated on"
       "last updated"
       "right now"
       "as of now" |]

/// Single-word cues, matched on word boundaries so "today" catches "today's"
/// and does not catch a longer word that happens to contain it.
let private nowCueWords = [| "today" |]

let private containsAt (haystack: string) (needle: string) (i: int) =
    i + needle.Length <= haystack.Length
    && (let mutable ok = true

        for k in 0 .. needle.Length - 1 do
            if lowerAscii haystack[i + k] <> needle[k] then
                ok <- false

        ok)

/// True when `s` names the current instant in its own words.
let private carriesNowCue (s: string) : bool =
    if System.String.IsNullOrEmpty s then
        false
    else
        let mutable hit = false
        let mutable i = 0

        while not hit && i < s.Length do
            for phrase in nowCuePhrases do
                if containsAt s phrase i then
                    hit <- true

            for word in nowCueWords do
                if
                    containsAt s word i
                    && (i = 0 || not (isWordChar s[i - 1]))
                    && (i + word.Length = s.Length || not (isWordChar s[i + word.Length]))
                then
                    hit <- true

            i <- i + 1

        hit

/// The LITERAL text of a "one labelled datum" node — the kinds whose whole
/// purpose is to state a value beside its name, which is where a stale hardcoded
/// date does its damage. `Markdown` and `List` are deliberately absent: long-form
/// prose is exactly where a legitimately historical date sits beside a
/// present-tense sentence, and the rule would stop being trustworthy there.
let private datumLiterals (kind: NodeKind<'Msg>) : string list =
    let lit (t: TextSource) =
        match t with
        | TextSource.Literal s -> [ s ]
        | TextSource.Bound _
        | TextSource.I18n _ -> []

    let litOpt (t: TextSource option) =
        match t with
        | Some t -> lit t
        | None -> []

    match kind with
    | NodeKind.Heading h -> lit h.Text
    | NodeKind.Badge b -> lit b.Label
    | NodeKind.Callout c -> litOpt c.Heading @ lit c.Body
    | NodeKind.Fact f -> lit f.Label @ lit f.Value @ litOpt f.Help
    | NodeKind.Metric m -> lit m.Label @ litOpt m.Subtext
    | NodeKind.LabelValueRow r -> lit r.Label @ litOpt r.Help
    | _ -> []

/// FUARAN102's verdict for one node: the offending literal when the node both
/// names the current instant and states a hardcoded date. A `Now`-bound slot
/// carries no literal at all, so it cannot reach this.
let private staleDateLiteral (kind: NodeKind<'Msg>) : string option =
    let literals = datumLiterals kind

    if literals |> List.exists carriesNowCue then
        literals |> List.tryFind (fun s -> (isoDateIn s).IsSome)
    else
        None

// ── FUARAN153/154 — the severity/tone coherence family (Phase 1734) ──────────
//
//  The pre-emit projection of the comparative harness's `ToneTracksSeverity`
//  criterion shape. That shape reads its severity→tone mapping off a task's
//  prompt; these rules read it off the LANGUAGE's own closed variant
//  vocabulary, which is the whole reason the class is promotable at all — a
//  pre-emit validator never sees a prompt, so it may only read what the tree
//  and the wire vocabulary already carry.
//
//  Purely lexical, node-local, clock-free and Fable-portable: the same three
//  properties FUARAN102 records, and for the same reason.

/// The severity a `ToneVariant` claims. `Default`, `Subdued` and `Brand` claim
/// none — a badge toned thus makes a design choice rather than a severity
/// statement, so no word beside it can contradict it, and the rule stays silent.
let private toneSeverity (v: ToneVariant) : string option =
    match v with
    | ToneVariant.Success -> Some "Success"
    | ToneVariant.Warning -> Some "Warning"
    | ToneVariant.Critical -> Some "Critical"
    | ToneVariant.Info -> Some "Info"
    | ToneVariant.Default
    | ToneVariant.Subdued
    | ToneVariant.Brand -> None

/// The severity a LITERAL names, or `None` when it names none — trimmed and
/// compared case-insensitively against the four severity-bearing `ToneVariant`
/// cases, and against NOTHING ELSE.
///
/// The absence of a synonym list is deliberate. "Error", "Failed", "OK",
/// "Passed" are English, and admitting them would make the rule an opinion
/// about prose rather than a reading of the closed wire vocabulary — which is
/// exactly the line that separates a promotable language-level invariant from
/// a task's own rubric predicate. Widening it is a later phase with the census
/// evidence that demanded it, not an edit here.
let private severityNamed (s: string) : string option =
    if System.String.IsNullOrEmpty s then
        None
    else
        match String.map lowerAscii (s.Trim()) with
        | "success" -> Some "Success"
        | "warning" -> Some "Warning"
        | "critical" -> Some "Critical"
        | "info" -> Some "Info"
        | _ -> None

/// FUARAN153's verdict for one `Badge`: the literal label and the severity its
/// `Node.Style` tone claims, when both name a severity and the two disagree. A
/// `Bound` or `I18n` label is not known until runtime, so it returns no match
/// rather than a guess.
let private badgeToneContradiction (tone: ToneVariant) (spec: BadgeSpec) : (string * string) option =
    match spec.Label with
    | TextSource.Literal label ->
        match severityNamed label, toneSeverity tone with
        | Some said, Some toned when said <> toned -> Some(label, toned)
        | _ -> None
    | TextSource.Bound _
    | TextSource.I18n _ -> None

/// FUARAN154's verdicts for one `TonedPill` column: every map entry whose KEY
/// names a severity and whose mapped tone names a DIFFERENT one.
///
/// The column's `default` is deliberately not judged — it is the fallback for
/// values the map does not name, so it makes no severity claim about any
/// particular value. `Map.toList` is ordinally sorted, so the findings are
/// deterministic across hosts.
let private pillToneContradictions (map: Map<string, ToneVariant>) : (string * string) list =
    map
    |> Map.toList
    |> List.choose (fun (value, tone) ->
        match severityNamed value, toneSeverity tone with
        | Some said, Some painted when said <> painted -> Some(value, painted)
        | _ -> None)

/// A binding the Phase 426 control write-back default can write to — the
/// FUARAN069 inert-control condition.
///
/// Phase 1667 — one definition, in `BindingWalk`, shared with both renderers.
/// This was a byte-identical private copy of the same three lines, under a
/// comment asserting the copies must agree; deriving the answer from
/// `writeBackTargetOf` is what makes that true rather than asserted, and it is
/// what applies 1538's narrowing of the `Local` exemption to this check, which
/// was the one place the narrowing had been stated and not implemented.
///
/// Fuaran-UI Phase 1801 — the rule and the WALK now agree by construction, not
/// merely by sharing a definition. That definition is itself derived from the
/// two write-back DESTINATION functions (`writeBackTargetOf` on the state store,
/// `filterWriteTargetOf` on the filter store), each mirrored arm-for-arm off the
/// reference renderer's `writeBackTo`, so FUARAN069 cannot hold an idea of what
/// a filter write is that the walk recording those writes does not hold. The
/// answer it moved: `Binding.Filter(name, Some default)`, previously reported
/// inert while the host wrote it on every change.
let private isWriteBackTarget (binding: Binding<'T>) : bool = BindingWalk.isWriteBackTarget binding

// ── FUARAN109/110/111 — the accessibility family (Phase 727) ─────────────────
//
// The derivation, in one place. The rules themselves are three lines each; what
// is worth reading is WHERE their inputs come from, because the family's whole
// claim is that it re-derives nothing.
//
//  · WHICH kinds are interactive — read from `Defaults.Accessibility.*`, the
//    per-kind trait every smart constructor in `Fuaran.fs` passes into
//    `buildNode`. The language states this; this module consults it. An
//    app-side audit had to guess at the same question from a hand-written list
//    with a source-lock test behind it, because it could not reach the
//    defaults. Sitting inside `Fuaran.UI`, downstream of `Defaults.fs`, this
//    one can, so the list is gone and the values are the input.
//  · WHAT counts as an operable role — an EXHAUSTIVE match over `AriaRole`, so
//    a role added to the DU does not compile until someone decides. That is the
//    lock in the direction that matters: the vocabulary cannot grow past the
//    rule silently.
//  · WHAT the accessible name is — the browser's own computation, in the
//    browser's own order: the declared trait label, then an `aria-labelledby`
//    target, then the element's text content. Not "what the renderer emits":
//    `renderButton` puts `ButtonSpec.Label` in the button's TEXT CONTENT and
//    injects no `aria-label`, so a node with a filled structural label and no
//    trait at all is correctly named and must not be flagged.
//
// The one-directional lock is stated once here and holds for all three: a kind
// the language stops calling interactive stops being audited; a kind that
// BECOMES interactive without a naming slot wired into `interactiveNaming`
// below goes un-audited. Un-audited is the failure this family can afford.

/// An `AriaRole` naming an element the user OPERATES — the roles for which
/// "reaches a screen reader with no name" is a defect rather than an
/// observation. Exhaustive on purpose: a role added to the DU will not compile
/// here until it is classified.
let private isInteractiveRole (role: AriaRole) : bool =
    match role with
    | AriaRole.Button
    | AriaRole.Link
    | AriaRole.Form
    | AriaRole.Tab -> true
    | AriaRole.Custom raw ->
        // `Custom` is an open string, and only one widget role is reached by
        // any default the language ships (`Select`'s combobox). The rest of the
        // space is deliberately NOT judged: guessing at an arbitrary role would
        // accuse a node of a defect the language never declared, and this
        // family errs towards silence.
        raw = "combobox"
    | AriaRole.Dialog
    | AriaRole.Alert
    | AriaRole.Status
    | AriaRole.Banner
    | AriaRole.Navigation
    | AriaRole.Main
    | AriaRole.Region
    | AriaRole.Heading
    | AriaRole.Progressbar
    | AriaRole.Tablist
    | AriaRole.Tabpanel -> false

/// Whether the language's OWN per-kind accessibility default declares the kind
/// interactive. This is the gate on FUARAN109: the `Defaults.Accessibility.*`
/// value is the input, never a restatement of it.
let private defaultDeclaresInteractive (dflt: Accessibility option) : bool =
    match dflt with
    | None -> false
    | Some a ->
        match a.Role with
        | Some role -> isInteractiveRole role
        | None -> false

/// A `TextSource` statically known to render nothing. Only a LITERAL is judged,
/// exactly as FUARAN108 judges `Media.Label`: a `Bound` or `I18n` source
/// resolves at render time from data this walk cannot see, so calling it empty
/// would be a guess. Whitespace counts as empty.
let private isEmptyTextSource (t: TextSource) : bool =
    match t with
    | TextSource.Literal s -> s.Trim() = ""
    | TextSource.Bound _
    | TextSource.I18n _ -> false

/// Does this kind lay out NO character data of its own AND hold no children to
/// inherit a declared direction (Phase 1472, FUARAN124)?
///
/// A closed allow-list of three rather than an exhaustive match, deliberately —
/// the accessibility family's standing restraint applied to a new slot. The
/// DEFAULT answer is "say nothing", which is always safe: an unreported dead
/// declaration costs a document one inert key, where a false accusation against
/// a correct tree costs the rule its credibility. A kind that later becomes
/// genuinely textless is therefore silent until somebody adds it here, which is
/// the direction this list is allowed to be wrong in.
let private isTextlessLeaf (kind: NodeKind<'Msg>) : bool =
    match kind with
    // A glyph. `Icon.label` is `aria-label` — attribute text, not laid out —
    // which is `Image.Alt`'s reading in the bidi policy next door.
    | NodeKind.Icon _
    // Placeholder bars: no characters, by definition.
    | NodeKind.Skeleton _
    // A shape drawn from numbers. Unlike `Drawing`, whose `Label` shape carries
    // a `TextSource`, a sparkline has no text vocabulary at all.
    | NodeKind.Sparkline _ -> true
    | _ -> false

/// A `Binding<string>` statically known to carry nothing — a static empty (or
/// whitespace) string, or a `Static` slot with no value at all. Every other
/// binding resolves at runtime and is not judged.
let private isEmptyStaticText (binding: Binding<string>) : bool =
    match binding with
    | Binding.Static None -> true
    | Binding.Static(Some s) -> s.Trim() = ""
    | _ -> false

/// Whether the trait DECLARES a name for the node. Tested on the DECLARATION,
/// not on the emission: a bound label resolves to nothing in a pre-emit walk
/// and is still a name, and the build-time rule makes the same concession in
/// the same place ("trust the binding to produce a non-empty string at
/// runtime"). An empty declaration is FUARAN111's finding, not this one's.
let private declaresAccessibleName (a11y: Accessibility option) : bool =
    match a11y with
    | None -> false
    | Some a -> a.Label.IsSome || a.LabelledBy.IsSome

/// For a kind the language pairs with an interactive accessibility default: the
/// default itself, the structural slot whose text NAMES the element, and that
/// slot's wire name. `None` for every other kind.
///
/// This is the family's only per-kind association, and it is the naming SLOT
/// rather than the interactivity verdict — the verdict comes from the default
/// above. The slots are each their kind's required naming field:
/// `submitLabel` names a form (through its submit button); `label` names the
/// other three.
let private interactiveNaming (kind: NodeKind<'Msg>) : (Accessibility option * TextSource * string) option =
    match kind with
    | NodeKind.Button spec -> Some(Defaults.Accessibility.button, spec.Label, "label")
    | NodeKind.Toggle spec ->
        Some(
            Some
                { Defaults.Accessibility.empty with
                    Role = Some(AriaRole.Custom "switch") },
            spec.Label,
            "label"
        )
    | NodeKind.Select spec -> Some(Defaults.Accessibility.select, spec.Label, "label")
    | NodeKind.Form spec -> Some(Defaults.Accessibility.form, spec.SubmitLabel, "submitLabel")
    | NodeKind.FileUpload spec -> Some(Defaults.Accessibility.fileUpload, spec.Label, "label")
    | _ -> None

/// The per-node half of the family: FUARAN109 (an unnamed interactive element)
/// and FUARAN111 (a declared-and-empty slot). FUARAN110 needs the whole tree
/// and is judged post-walk.
let private accessibilityDefects (n: Node<'Msg>) : PreEmitDefect list =
    let unnamed =
        match interactiveNaming n.Kind with
        | Some(dflt, naming, slot) when
            defaultDeclaresInteractive dflt
            && isEmptyTextSource naming
            && not (declaresAccessibleName n.Accessibility)
            ->
            [ PreEmitDefect.InteractiveWithoutAccessibleName(n.Id, wireKindName n.Kind, slot) ]
        | _ -> []

    let declaredEmpty =
        match n.Accessibility with
        | None -> []
        | Some a ->
            let emptyRef (slot: string) (target: string option) =
                match target with
                | Some s when s.Trim() = "" -> Some(PreEmitDefect.EmptyAccessibilityDeclaration(n.Id, slot))
                | _ -> None

            [ (match a.Label with
               | Some b when isEmptyStaticText b -> Some(PreEmitDefect.EmptyAccessibilityDeclaration(n.Id, "label"))
               | _ -> None)
              emptyRef "labelledBy" a.LabelledBy
              emptyRef "describedBy" a.DescribedBy ]
            |> List.choose id

    // Phase 1112 — the node-level tooltip trait's two rules. They live in this
    // function rather than a walk of their own because they are the same family
    // of finding: a declaration that reaches assistive technology as nothing,
    // with no visible output anywhere to say so.
    let tooltip =
        match n.Tooltip with
        | None -> []
        | Some hint ->
            let empty =
                if isEmptyTextSource hint then
                    [ PreEmitDefect.EmptyTooltipDeclaration n.Id ]
                else
                    []

            let hidden =
                match n.Accessibility |> Option.bind _.Hidden with
                | Some(Binding.Static(Some true)) -> [ PreEmitDefect.TooltipOnHiddenNode n.Id ]
                | _ -> []

            empty @ hidden

    // Phase 1472 — the declared-direction trait's one rule, here for the same
    // reason the tooltip pair is: it is a property of the node envelope rather
    // than of any kind's spec, so it is decided once for every kind instead of
    // in forty-one arms.
    let direction =
        match n.Style with
        | Some style when style.Direction <> TextDirection.Auto && isTextlessLeaf n.Kind ->
            [ PreEmitDefect.DirectionOnTextlessNode(n.Id, wireKindName n.Kind) ]
        | _ -> []

    // Phase 2157 - FUARAN165: the callout default is applied by the smart
    // constructor only, so the opt-out is judged on the node as it stands.
    let calloutTone =
        match n.Style with
        | Some s -> s.Tone
        | None -> ToneVariant.Default

    let silentCallout =
        match n.Kind with
        | NodeKind.Callout _ when calloutTone = ToneVariant.Warning || calloutTone = ToneVariant.Critical ->
            let announces =
                match n.Accessibility with
                | None -> false
                | Some a ->
                    let hidden =
                        match a.Hidden with
                        | Some(Binding.Static(Some true)) -> true
                        | _ -> false

                    let live =
                        match a.LiveRegion with
                        | Some LiveRegionKind.Off -> false
                        | Some _ -> true
                        | None -> a.Role = Some AriaRole.Alert || a.Role = Some AriaRole.Status

                    live && not hidden

            if announces then
                []
            else
                [ PreEmitDefect.SilentUrgentCallout(n.Id, string calloutTone) ]
        | _ -> []

    unnamed @ declaredEmpty @ tooltip @ direction @ silentCallout

/// The `(slot, target)` accessibility references a node declares. Empty targets
/// are excluded — an empty slot is FUARAN111's finding, and reporting the same
/// value twice under two codes would be noise rather than coverage.
let private accessibilityRefs (n: Node<'Msg>) : (string * string) list =
    match n.Accessibility with
    | None -> []
    | Some a ->
        let namedRef (slot: string) (target: string option) =
            match target with
            | Some s when s.Trim() <> "" -> Some(slot, s)
            | _ -> None

        [ namedRef "labelledBy" a.LabelledBy; namedRef "describedBy" a.DescribedBy ]
        |> List.choose id

/// The defect a `HostLimitBreach` is reported as (Phase 1817, FUARAN158-162),
/// under the declaration named `limits` — one case per limit, so each limit
/// owns a stable code.
let hostLimitDefect (limits: string) (breach: HostLimitBreach) : PreEmitDefect =
    match breach.Kind with
    | HostLimitKind.Nodes -> PreEmitDefect.HostNodeCountExceeded(breach.NodeId, breach.Limit, breach.Measured, limits)
    | HostLimitKind.Depth -> PreEmitDefect.HostDepthExceeded(breach.NodeId, breach.Limit, breach.Measured, limits)
    | HostLimitKind.Children -> PreEmitDefect.HostChildrenExceeded(breach.NodeId, breach.Limit, breach.Measured, limits)
    | HostLimitKind.GridRows -> PreEmitDefect.HostGridRowsExceeded(breach.NodeId, breach.Limit, breach.Measured, limits)
    | HostLimitKind.SerializedBytes ->
        PreEmitDefect.HostPayloadBytesExceeded(breach.NodeId, breach.Limit, breach.Measured, limits)

/// The `FUARAN*` code a breach of `kind` is refused with — PROJECTED through
/// `describe` rather than restated, so a capability report that names the code
/// cannot disagree with the refusal that raises it.
let hostLimitCode (kind: HostLimitKind) : string =
    let code, _, _ =
        describe (
            hostLimitDefect
                ""
                { Kind = kind
                  NodeId = ""
                  Limit = 0
                  Measured = 0 }
        )

    code

/// What a pre-emit walk is told about the deployment it checks for. Every field
/// widens the walk by one rule family and leaves the rest untouched; the shipped
/// default (`ValidateOptions.defaults`) declares nothing, which is `validate`.
type ValidateOptions =
    {
        /// The decode-time admission policy the tree will meet (FUARAN104). A
        /// policy that narrows nothing costs one branch per tree.
        Policy: DecodePolicy
        /// The tree is declared bound for the wire (FUARAN112). The closure rule
        /// is decidable from the tree alone, but its RELEVANCE is not: an
        /// in-process Fable host renders `Action.Dispatch` perfectly and forever,
        /// so the caller declares the intent rather than the walk assuming it.
        ForTransport: bool
        /// The host's emission budget, as a meter the walk feeds (FUARAN158-162).
        /// `None` does exactly the work an unbudgeted walk always did.
        Meter: HostLimitMeter option
        /// Registered custom kinds whose prop bags are checked against their
        /// declared schemas (FUARAN068). An unregistered custom kind passes.
        Registry: CustomRegistry option
    }

/// The options every `validate*` entry point is a preset of.
[<RequireQualifiedAccess>]
module ValidateOptions =

    /// Nothing declared: the plain `validate` walk.
    let defaults: ValidateOptions =
        { Policy = DecodePolicy.admitAll
          ForTransport = false
          Meter = None
          Registry = None }

/// What the per-node walk gathers for the cross-tree rules, which can only be
/// judged once the whole tree has been seen.
type private WalkAccumulators =
    {
        /// FUARAN085 — (stateKey, nodeId, fieldId) per handler-free
        /// form-field write-back; duplicates surface post-walk.
        WriteBackKeys: ResizeArray<string * string * string>
        /// FUARAN099 — (nodeId, fieldId, key) per `FieldRule.compare`
        /// reading a `Binding.State`, paired with the set of keys the ENCLOSING form
        /// itself owns. Both are collected here and judged post-walk, because the
        /// second half of the question ("nothing in the tree writes it") is only
        /// answerable once the whole tree has been seen.
        CompareStateReads: ResizeArray<string * string * string>
        /// FUARAN099's other half — every state key a form field owns, tree-wide.
        FormOwnedStateKeys: System.Collections.Generic.HashSet<string>
        /// FUARAN110 — (readerNodeId, slot, target) per declared
        /// accessibility reference. Collected here and judged post-walk for the same
        /// reason FUARAN070's dangling `Selection` is: "names a node in this tree"
        /// is only answerable once the whole tree has been seen.
        AccessibilityRefUses: ResizeArray<string * string * string>
        /// FUARAN122 — (popoverNodeId, declaredAnchor) per `Popover`
        /// whose anchor must be resolved against the whole tree. Collected here and
        /// judged post-walk for the same reason the accessibility references are:
        /// whether an id exists is not a per-node fact.
        PopoverAnchorUses: ResizeArray<string * string>
        /// FUARAN129 — (gridNodeId, outKey option, inKey option) per
        /// grid declaring either end of the transfer pair. Judged post-walk for the
        /// same reason the two collections above are: whether ANOTHER grid names the
        /// same key is not a per-node fact, and a per-object decoder can never see
        /// it either.
        TransferDeclarations: ResizeArray<string * string option * string option>
        /// FUARAN075 — (gridNodeId, key) for every grid's own page and
        /// window State key. The page rule and the window rule both have a
        /// host-slicing `Query` name that key in `dependsOn`, so an
        /// entry naming the reading grid's own key is that re-run edge and not a
        /// filter reference; judged post-walk beside the filter declarations.
        GridOwnStateKeys: System.Collections.Generic.HashSet<string * string>
        /// Each collected fact -> the node object visited when it was collected,
        /// so a cross-tree finding is located at the occurrence that raised it.
        Holders: BindingWalk.FactHolders
    }

/// Collect `fact` into `facts`, held by the node `n` being visited.
let private holdIn (acc: WalkAccumulators) (facts: ResizeArray<'Fact>) (n: Node<'Msg>) (fact: 'Fact) : unit =
    facts.Add fact

    match box fact with
    | null -> ()
    | key -> acc.Holders[key] <- n :> obj

/// Everything a rule family's per-node check reads or writes: the options, the
/// shared defect list (appended in walk order — the order is part of the
/// contract), the accumulators, and the two facts computed once per tree.
type private WalkContext =
    {
        Options: ValidateOptions
        Defects: ResizeArray<PreEmitDefect>
        CustomCheck: string -> string -> string -> Map<string, JVal> -> PreEmitDefect option
        ProducedSchemaOf: string -> SchemaKnowledge option
        /// Phase 2469 — whether some `Binding.Selection` in the tree names this
        /// node id: the one selection affordance a grid does not declare on
        /// itself. Read from the same `facts.Uses` FUARAN070 judges.
        IsSelectionTarget: string -> bool
        Acc: WalkAccumulators
        /// Phase 2054 — the slot a column-grounding finding is about, keyed by
        /// the finding's index in `Defects`: the path from the reader's `kind`
        /// object (`yFields[1]`, `columns[0].field`), written by the rule at the
        /// moment it raises the finding, where the slot is known. The
        /// binding-check report reads it instead of re-deriving the slot from
        /// the encoded tree. The occurrence it is under is the walk's own
        /// (`Walked.RaisedBy`), so a repeated reader id is located per visit.
        GroundingSlots: System.Collections.Generic.Dictionary<int, string>
    }

/// Record that the finding just added to `ctx.Defects` is about `slot` of the
/// reader being visited.
let private locateLast (ctx: WalkContext) (slot: string) : unit =
    ctx.GroundingSlots[ctx.Defects.Count - 1] <- slot


/// Rules that read the node itself, whatever its kind.
module private NodeRules =

    /// The rules that read the NODE rather than any kind spec — run once per node,
    /// before the per-kind dispatch, so a kind the language newly adds is reached
    /// with no arm to remember. `walk` is threaded for the declared `fallback`,
    /// which is walked like any subtree.
    let check (ctx: WalkContext) (walk: Node<'Msg> -> unit) (n: Node<'Msg>) : unit =
        let defects = ctx.Defects
        let accessibilityRefUses = ctx.Acc.AccessibilityRefUses
        let policy = ctx.Options.Policy
        // FUARAN104 — the decode-time admission policy, mirrored
        // at the authoring end. Guarded on `narrows` so the shipped default
        // costs one branch per tree rather than a set lookup per node, and so
        // the defect is unreachable for every caller that declares nothing.
        if DecodePolicy.narrows policy then
            let wireKind = wireKindName n.Kind

            if not (DecodePolicy.admits policy wireKind) then
                defects.Add(PreEmitDefect.KindNotAdmitted(n.Id, wireKind, policy.Identity))

        // FUARAN102 — a labelled datum that names the current
        // instant and states a hardcoded date. Per-node and purely lexical; the
        // scope and the deliberate narrowing are on the defect case.
        match staleDateLiteral n.Kind with
        | Some literal -> defects.Add(PreEmitDefect.DateLiteralWhereNowPlausible(n.Id, literal))
        | None -> ()

        // FUARAN153 — a Badge that states one severity in words
        // and a different one in tone. Sited here beside FUARAN102 because it
        // is the same shape of check: per-node, purely lexical, reading only
        // this node's own two slots. The narrowings are on the defect case.
        match n.Kind with
        | NodeKind.Badge spec ->
            let badgeTone =
                n.Style
                |> Option.map (fun s -> s.Tone)
                |> Option.defaultValue ToneVariant.Default

            match badgeToneContradiction badgeTone spec with
            | Some(label, variant) -> defects.Add(PreEmitDefect.BadgeToneContradictsLabel(n.Id, label, variant))
            | None -> ()
        | _ -> ()

        // FUARAN109 / FUARAN111 — the per-node half of the
        // accessibility family. Sited here rather than in the per-kind arms
        // below because the trait it reads lives on the NODE, not in any kind
        // spec: one site covers every kind at once, and a kind the language
        // newly declares interactive is reached with no arm to remember.
        accessibilityDefects n |> List.iter defects.Add

        // The author-declared `fallback` (WIRE_FORMAT §3.1 /
        // §15.3). It is a full node a behind reader renders in place of this
        // one, so it is WALKED like any subtree: NodeId uniqueness (§8.1), the
        // depth bound and every per-node rule reach it. Two rules are its own,
        // judged here because they are about the pair (node, fallback) rather
        // than about either alone: FUARAN156 refuses a fallback that carries
        // the kind it stands in for, and FUARAN157 a fallback nested inside
        // it. Both sweep the whole fallback subtree — structural children AND
        // the `State` arms, since a same-kind node hidden in an `onEmpty` arm
        // is still one the behind reader cannot show.
        match n.Fallback with
        | Some fallback ->
            let standsInFor = wireKindName n.Kind
            let mutable repeated = false

            let rec sweep (m: Node<'Msg>) =
                if not repeated && wireKindName m.Kind = standsInFor then
                    repeated <- true
                    defects.Add(PreEmitDefect.FallbackRepeatsKind(n.Id, standsInFor))

                if m.Fallback.IsSome then
                    defects.Add(PreEmitDefect.NestedFallback(n.Id, m.Id))

                match m.State with
                | Some sb ->
                    sb.OnEmpty |> Option.iter sweep
                    sb.OnLoading |> Option.iter sweep
                | None -> ()

                match m.Kind with
                | NodeKind.Box s -> s.Children |> List.iter sweep
                | NodeKind.SplitPanel s -> s.Children |> List.iter sweep
                | NodeKind.Tabs s -> s.Children |> List.iter sweep
                | NodeKind.Stepper s -> s.Children |> List.iter sweep
                | NodeKind.SummaryList s -> s.Children |> List.iter sweep
                | NodeKind.Disclosure s -> s.Children |> List.iter sweep
                | NodeKind.Modal s -> s.Children |> List.iter sweep
                | NodeKind.ScrollArea s -> s.Children |> List.iter sweep
                | NodeKind.ErrorBoundary s ->
                    sweep s.Child
                    sweep s.Fallback
                | NodeKind.Switch s ->
                    s.Cases |> List.iter (fun c -> sweep c.Child)
                    sweep s.Default
                | NodeKind.FragmentDecl s -> sweep s.Body
                | _ -> ()

            sweep fallback
            walk fallback
        | None -> ()

        // FUARAN110's evidence — judged after the walk, see the declaration.
        for (slot, target) in accessibilityRefs n do
            holdIn ctx.Acc accessibilityRefUses n (n.Id, slot, target)

        // FUARAN142-146 — the emission grammar for string-typed
        // slots, judged ONCE per node here rather than in the per-kind arms
        // below.
        //
        // Sited here for the reason the accessibility family above is: the rule
        // is about a SLOT'S GRAMMAR, not about a kind's invariants, and the same
        // grammar governs the same slot wherever it appears. One site covers
        // every kind that carries a URL or a CSS value, and a kind that newly
        // gains one is reached with no arm to remember — which is exactly the
        // failure this family exists to close, since `templateColumns` and
        // `DrawStyle.fill` each reached emission on four hosts with no rule
        // anywhere.
        //
        // Every check stands down outside a `Binding.Static`. A bound URL or
        // colour resolves at runtime against data pre-emit cannot see, so
        // judging it would be judging the binding rather than the value — and
        // the renderer floor is what covers the runtime case, on every host,
        // which is the whole point of the two layers agreeing.
        emissionGrammarDefects n |> List.iter defects.Add

        // FUARAN175 — each kept member, by its path inside the node (§15.8). A
        // node only a decoder built can carry one: no constructor writes the slot.
        //
        // An unreadable `defaultValue` rides the slot too (§5; Phase 2911, ruled
        // 2026-11-30), and it is a DECLARED member, so it is not reported. It is told
        // apart by its place: it is the `defaultValue` of a `State`, `Filter` or
        // `Selection` binding, a declared member's path no undeclared member can hold.
        let encoded = lazy (Fuaran.UI.Generated.encodeNodeJson n)

        let carriedDefault (path: Fuaran.Core.PathSegment list) =
            match List.rev path with
            | Fuaran.Core.PathSegment.Key "defaultValue" :: parent ->
                let rec at (j: Fuaran.Core.JVal) (steps: Fuaran.Core.PathSegment list) =
                    match steps, j with
                    | [], _ -> Some j
                    | Fuaran.Core.PathSegment.Key k :: rest, Fuaran.Core.JObj members ->
                        members |> List.tryFind (fst >> (=) k) |> Option.bind (fun (_, c) -> at c rest)
                    | Fuaran.Core.PathSegment.Index i :: rest, Fuaran.Core.JArr items when i < List.length items ->
                        at (List.item i items) rest
                    | _ -> None

                match at encoded.Value (List.rev parent) with
                | Some(Fuaran.Core.JObj members) ->
                    members
                    |> List.exists (fun (k, v) ->
                        k = "$type"
                        && (v = Fuaran.Core.JStr "State"
                            || v = Fuaran.Core.JStr "Filter"
                            || v = Fuaran.Core.JStr "Selection"))
                | _ -> false
            | _ -> false

        for path, _ in
            Fuaran.UI.HostPrelude.KeptMembers.entries n.KeptMembers
            |> List.filter (fst >> carriedDefault >> not) do
            let text =
                path
                |> List.map (fun segment ->
                    match segment with
                    | Fuaran.Core.PathSegment.Key k -> "." + k
                    | Fuaran.Core.PathSegment.Index i -> "[" + string i + "]")
                |> String.concat ""

            defects.Add(PreEmitDefect.KeptMember(n.Id, "$" + text))


/// Container kinds: boxes, tabs, disclosures, modals and popovers, skeletons.
module private LayoutRules =

    let splitPanel (ctx: WalkContext) (walk: Node<'Msg> -> unit) (n: Node<'Msg>) (spec: SplitPanelSpec<'Msg>) : unit =
        let defects = ctx.Defects

        let isFinite (v: float) =
            not (System.Double.IsNaN v) && not (System.Double.IsInfinity v)

        let checkStateKey (field: string) (keyOpt: string option) =
            match keyOpt with
            | Some k when System.String.IsNullOrWhiteSpace k ->
                defects.Add(
                    PreEmitDefect.SplitPanelFieldInvalid(n.Id, field, sprintf "%s must be a non-empty state key" field)
                )
            | Some k when StateKeyPolicy.isHostReserved k ->
                defects.Add(
                    PreEmitDefect.SplitPanelFieldInvalid(
                        n.Id,
                        field,
                        sprintf "%s '%s' must not use the host-reserved 'host.' prefix" field k
                    )
                )
            | _ -> ()

        checkStateKey "weightStateKey" spec.WeightStateKey
        checkStateKey "collapsedStateKey" spec.CollapsedStateKey

        let minValid =
            match spec.MinWeight with
            | Some v when not (isFinite v) || v < 0.05 || v > 0.95 ->
                defects.Add(
                    PreEmitDefect.SplitPanelFieldInvalid(
                        n.Id,
                        "minWeight",
                        "minWeight must be a finite number in [0.05, 0.95]"
                    )
                )

                false
            | _ -> true

        let maxValid =
            match spec.MaxWeight with
            | Some v when not (isFinite v) || v < 0.05 || v > 0.95 ->
                defects.Add(
                    PreEmitDefect.SplitPanelFieldInvalid(
                        n.Id,
                        "maxWeight",
                        "maxWeight must be a finite number in [0.05, 0.95]"
                    )
                )

                false
            | _ -> true

        if minValid && maxValid then
            let effMin = spec.MinWeight |> Option.defaultValue 0.05
            let effMax = spec.MaxWeight |> Option.defaultValue 0.95

            if effMin > effMax then
                defects.Add(
                    PreEmitDefect.SplitPanelFieldInvalid(
                        n.Id,
                        "maxWeight",
                        sprintf "minWeight (%g) must not exceed maxWeight (%g)" effMin effMax
                    )
                )

        spec.Children |> List.iter walk

    let box (ctx: WalkContext) (walk: Node<'Msg> -> unit) (n: Node<'Msg>) (spec: BoxSpec<'Msg>) : unit =
        let defects = ctx.Defects
        // FUARAN125 — `keepTogether` on an empty container. (`Divider` is its own leaf kind.)
        if spec.KeepTogether && List.isEmpty spec.Children then
            defects.Add(PreEmitDefect.DeadPrintBreak(n.Id, PrintBreakDefect.NoSubtreeToKeepTogether))

        // FUARAN204 (Phase 3180) — duplicate BoxKey entries leave dispatch ambiguous.
        let boxKeyWire (k: BoxKey) =
            match k with
            | BoxKey.ArrowUp -> "ArrowUp"
            | BoxKey.ArrowDown -> "ArrowDown"
            | BoxKey.ArrowLeft -> "ArrowLeft"
            | BoxKey.ArrowRight -> "ArrowRight"
            | BoxKey.Enter -> "Enter"
            | BoxKey.Escape -> "Escape"
            | BoxKey.Home -> "Home"
            | BoxKey.End -> "End"

        let seenKeys = System.Collections.Generic.HashSet<BoxKey>()

        for kb in spec.KeyBindings do
            if not (seenKeys.Add kb.Key) then
                defects.Add(PreEmitDefect.DuplicateBoxKeyBinding(n.Id, boxKeyWire kb.Key))

        spec.Children |> List.iter walk

    let tabs (ctx: WalkContext) (walk: Node<'Msg> -> unit) (n: Node<'Msg>) (spec: TabsSpec<'Msg>) : unit =
        let defects = ctx.Defects
        // FUARAN047 / FUARAN048 / FUARAN049
        // tabs-shape invariants. Length mismatches are construction
        // defects (the renderer would silently drop headers or tags
        // past the children boundary); ActiveTag-without-TabTags
        // is a semantic mistake (the tag binding has nowhere to
        // resolve to). The `NodeId raw` extraction matches the
        // existing `recordNodeId` pattern.
        let nodeIdStr = n.Id
        let childrenCount = spec.Children.Length

        match spec.TabHeaders with
        | Some hs when hs.Length <> childrenCount ->
            defects.Add(PreEmitDefect.TabHeaderCountMismatch(nodeIdStr, hs.Length, childrenCount))
        | _ -> ()

        match spec.TabTags with
        | Some ts when ts.Length <> childrenCount ->
            defects.Add(PreEmitDefect.TabTagCountMismatch(nodeIdStr, ts.Length, childrenCount))
        | _ -> ()

        match spec.ActiveTag, spec.TabTags with
        | Some _, None -> defects.Add(PreEmitDefect.TabActiveTagWithoutTags nodeIdStr)
        | _ -> ()

        // FUARAN069: tabs are live when either channel can
        // carry a click — a handler, or a writable slot the write-back
        // default targets (integer: ActiveIndex; tag overlay:
        // ActiveTag when TabTags is populated).
        let indexLive = spec.OnSelect.IsSome || isWriteBackTarget spec.ActiveIndex

        let tagLive =
            match spec.OnSelectTag, spec.TabTags, spec.ActiveTag with
            | Some _, Some _, _ -> true
            | None, Some _, Some tagBinding -> isWriteBackTarget tagBinding
            | _ -> false

        if not (indexLive || tagLive) then
            defects.Add(PreEmitDefect.InertControl(nodeIdStr, "Tabs"))

        spec.Children |> List.iter walk

    let disclosure (ctx: WalkContext) (walk: Node<'Msg> -> unit) (n: Node<'Msg>) (spec: DisclosureSpec<'Msg>) : unit =
        let defects = ctx.Defects
        // FUARAN069: no toggle handler and no writable
        // `Open` slot — the model never hears the native toggle.
        let nodeIdStr = n.Id

        if spec.OnToggle.IsNone && not (isWriteBackTarget spec.Open) then
            defects.Add(PreEmitDefect.InertControl(nodeIdStr, "Disclosure"))

        spec.Children |> List.iter walk

    let modal (ctx: WalkContext) (walk: Node<'Msg> -> unit) (n: Node<'Msg>) (spec: ModalSpec<'Msg>) : unit =
        let defects = ctx.Defects
        let popoverAnchorUses = ctx.Acc.PopoverAnchorUses
        // FUARAN069: a dismissable modal with no dismiss
        // action and no writable `Open` slot can never close.
        let nodeIdStr = n.Id

        if spec.Dismissable && spec.OnDismiss.IsNone && not (isWriteBackTarget spec.Open) then
            defects.Add(PreEmitDefect.InertControl(nodeIdStr, "Modal"))

        // FUARAN122 / FUARAN123 — the anchor declaration read
        // against the modality. An UNDECLARED anchor on a popover is
        // answerable here; a DECLARED one is deferred to the post-walk pass,
        // where the tree's whole id universe is known.
        (match spec.Modality, spec.Anchor with
         | ModalityKind.Popover, None -> defects.Add(PreEmitDefect.PopoverWithoutAnchor(nodeIdStr, None))
         | ModalityKind.Popover, Some target -> holdIn ctx.Acc popoverAnchorUses n (nodeIdStr, target)
         | ModalityKind.Modal, Some target -> defects.Add(PreEmitDefect.AnchorOnBlockingModal(nodeIdStr, target))
         | ModalityKind.Modal, None -> ())

        spec.Children |> List.iter walk

    // FUARAN152 — the §21.9 row bound, whole, on the authoring
    // side. This is the first tenant of the "future kind-specific
    // invariants land here" note the leaf arm below has carried since 781.
    let skeleton (ctx: WalkContext) (n: Node<'Msg>) (spec: SkeletonSpec) : unit =
        let defects = ctx.Defects

        if spec.Rows < 0 || spec.Rows > WireLimits.MaxSkeletonRows then
            defects.Add(PreEmitDefect.SkeletonRowsOutOfRange(n.Id, spec.Rows))

/// `DataGrid`: the display floor, sorting, editing, export, transfer, paging and the
/// schema its source produces.
module private GridRules =

    let check (ctx: WalkContext) (n: Node<'Msg>) (spec: DataGridSpec<'Msg>) : unit =
        let defects = ctx.Defects
        let transferDeclarations = ctx.Acc.TransferDeclarations
        let gridOwnStateKeys = ctx.Acc.GridOwnStateKeys
        let producedSchemaOf = ctx.ProducedSchemaOf
        // FUARAN077 / FUARAN078: the declarative grid
        // display floor — every column needs a Value closure or a Field,
        // and the grid needs a RowKey closure or a RowKeyField for stable
        // row identity (the 427 selected-row state keys off it).
        let nodeIdStr = n.Id

        for col in spec.Columns do
            // An ACTION column (Button / ButtonGroup) draws its
            // own label and never displays a field, so a field-less one is
            // not blank and FUARAN077 stands down; a declared field on one is
            // the dead weight FUARAN163 reports instead.
            if GridColumn.isAction col then
                col.Field
                |> Option.iter (fun field -> defects.Add(PreEmitDefect.ActionColumnField(nodeIdStr, col.Label, field)))
            elif col.Value.IsNone && col.Field.IsNone then
                defects.Add(PreEmitDefect.BlankGridColumn(nodeIdStr, col.Label))

            // FUARAN154 — FUARAN153's class at a column: a
            // TonedPill entry that paints a severity value in a different
            // severity's tone. The map's keys are literals in the tree, so
            // this is decidable here for the same reason the badge is.
            // FUARAN219 (Phase 3363) — row-varying action button predicate invariants:
            // `whenField`, `disabledField`, and `labelField` must be non-blank when present,
            // and `whenEquals` requires `whenField`.
            let checkButtonPredicates
                (prefix: string)
                (whenField: string option)
                (whenEquals: string option)
                (disabledField: string option)
                (labelField: string option)
                =
                match whenField with
                | Some f when System.String.IsNullOrWhiteSpace f ->
                    defects.Add(
                        PreEmitDefect.RowButtonPredicate(
                            nodeIdStr,
                            col.Label,
                            prefix + "whenField must be a non-empty, non-whitespace field name"
                        )
                    )
                | _ -> ()

                if whenEquals.IsSome && whenField.IsNone then
                    defects.Add(
                        PreEmitDefect.RowButtonPredicate(
                            nodeIdStr,
                            col.Label,
                            prefix + "whenEquals requires whenField to be present"
                        )
                    )

                match disabledField with
                | Some f when System.String.IsNullOrWhiteSpace f ->
                    defects.Add(
                        PreEmitDefect.RowButtonPredicate(
                            nodeIdStr,
                            col.Label,
                            prefix + "disabledField must be a non-empty, non-whitespace field name"
                        )
                    )
                | _ -> ()

                match labelField with
                | Some f when System.String.IsNullOrWhiteSpace f ->
                    defects.Add(
                        PreEmitDefect.RowButtonPredicate(
                            nodeIdStr,
                            col.Label,
                            prefix + "labelField must be a non-empty, non-whitespace field name"
                        )
                    )
                | _ -> ()

            match col.Kind with
            | CellKindErased.TonedPill(_, map, _) ->
                for value, tone in pillToneContradictions map do
                    defects.Add(PreEmitDefect.PillToneContradictsValue(nodeIdStr, value, tone))
            | CellKindErased.Button(_, _, whenField, whenEquals, disabledField, labelField) ->
                checkButtonPredicates "" whenField whenEquals disabledField labelField
            | CellKindErased.ButtonGroup buttons ->
                buttons
                |> List.iteri (fun idx item ->
                    checkButtonPredicates
                        (sprintf "buttons[%d] " idx)
                        item.WhenField
                        item.WhenEquals
                        item.DisabledField
                        item.LabelField)
            | _ -> ()

        // A read-only static table stands FUARAN078 down (Phase 2469): its
        // rows are literals in the tree that never move, and `Fuaran.table`
        // has no slot to key them. Any affordance that does need identity —
        // a row click, an edit, a transfer end, a selection read — keeps the
        // rule in force.
        let readOnlyStatic =
            spec.StaticRows.IsSome
            && spec.OnRowClick.IsNone
            && not spec.Editable
            && spec.EditStateKey.IsNone
            && not spec.Reorderable
            && spec.TransferInKey.IsNone
            && spec.TransferOutKey.IsNone
            && not (ctx.IsSelectionTarget nodeIdStr)

        if spec.RowKey.IsNone && spec.RowKeyField.IsNone && not readOnlyStatic then
            defects.Add(PreEmitDefect.UnstableRowIdentity nodeIdStr)

        // The transfer pair. The PAIRING half is whole-tree and
        // is recorded here for the post-walk pass (FUARAN129); the IDENTITY
        // half is a per-node fact and is decided now (FUARAN130).
        if spec.TransferInKey.IsSome || spec.TransferOutKey.IsSome then
            holdIn ctx.Acc transferDeclarations n (nodeIdStr, spec.TransferOutKey, spec.TransferInKey)

            // Narrower than FUARAN078 above, which fires when a grid has
            // NEITHER spelling: this one fires on a grid that HAS the closure
            // and therefore passes that rule, while still having no identity
            // any decoded host could put in a transfer record.
            if spec.RowKeyField.IsNone then
                defects.Add(PreEmitDefect.TransferWithoutRowIdentity nodeIdStr)

        // FUARAN176 / FUARAN177 — the edit record (Phase 2750). The record is
        // written only where the edit destination is the grid's own `State`
        // source; the renderers decide it by the same three facts
        // (`GridEdit.recordKey`), so what this reports and what they write
        // cannot drift.
        match spec.EditOpKey with
        | None -> ()
        | Some opKey ->
            let sourceKey =
                match spec.Source with
                | Binding.State(key, _) -> Some key
                | _ -> None

            let destination =
                if spec.Editable then
                    spec.EditStateKey |> Option.orElse sourceKey
                else
                    None

            match destination with
            | None -> defects.Add(PreEmitDefect.DeadEditRecord(nodeIdStr, opKey, EditRecordDefect.NoDestination))
            | Some dest when dest = opKey -> defects.Add(PreEmitDefect.EditRecordOverwritesRows(nodeIdStr, opKey))
            | Some dest when sourceKey <> Some dest ->
                defects.Add(PreEmitDefect.DeadEditRecord(nodeIdStr, opKey, EditRecordDefect.DestinationNotOwnSource))
            | Some _ -> ()

        // FUARAN125 — `repeatHeader` on a grid that renders no
        // header cells. The two legs have different header sources and the
        // rule asks the one this grid will actually take: `staticRows`
        // carries its own `headers`, and the bound path derives the header
        // row from `columns`.
        //
        // `keepRowsTogether` gets no companion rule, deliberately. Whether a
        // grid has rows is a property of its resolved SOURCE, which is a
        // runtime fact for every binding shape but the embedded one — so the
        // rule would fire on a correct grid whose rows simply had not
        // arrived. That is the false accusation the restraint exists to
        // avoid, and an empty grid is a legitimate mid-edit tree.
        if spec.RepeatHeader then
            let rendersNoHeader =
                match spec.StaticRows with
                | Some sr -> List.isEmpty sr.Headers
                | None -> List.isEmpty spec.Columns

            if rendersNoHeader then
                defects.Add(PreEmitDefect.DeadPrintBreak(nodeIdStr, PrintBreakDefect.RepeatHeaderNoHeader))

        // FUARAN131 — `exportable` on a grid that could only
        // ever hand back an empty file. Two statically-certain shapes, and
        // the restraint is the same one the rule above records: the number
        // of rows a source YIELDS is a runtime fact, so a grid resolving to
        // none is not reported here and must not be — an empty export is a
        // true statement about the data.
        //
        // Both conditions are checked only on the bound leg's terms: a
        // `staticRows` grid carries its rows and its headers in the tree, so
        // neither shape can arise there without the table already being
        // empty on its own account.
        if spec.Exportable && spec.StaticRows.IsNone then
            match spec.Source with
            | Binding.Query(name, _, _) when name = Defaults.NotProvidedSentinel ->
                defects.Add(PreEmitDefect.DeadExportAffordance(nodeIdStr, ExportDefect.NoRowSource))
            | _ ->
                if List.isEmpty spec.Columns then
                    defects.Add(PreEmitDefect.DeadExportAffordance(nodeIdStr, ExportDefect.NoColumns))

        // FUARAN114: a declared field the grid's own source
        // cannot produce. FUARAN077 above asks whether a column names
        // ANYTHING; this asks whether what it names is THERE — the read-side
        // twin of FUARAN086, over the same window and by the same restraint.
        //
        // The window is what this tier can DERIVE, and since Phase 1486 that
        // is the whole pipeline rather than the empty one: `producedSchema`
        // walks the grid's own source and steps through
        // `Fuaran.Compute.SchemaWalk`. A CLOSED walk names the produced columns
        // and no others, so an absence there is a fact and is refused; an
        // OPEN walk — an unresolvable `Ref`, a pivot whose value columns are
        // named by the data — is an ignorance and stands down, exactly as the
        // empty-pipeline pattern did for everything it could not see.
        // The `(source, pipeline)` pair comes off the shared
        // walk's site enumeration rather than from a third re-match of
        // `spec.Source` in this file. Same window, same restraint, one
        // derivation: `producedSchemaOf` answers only where the walk named
        // a non-live Transform at this reader's `source` slot, which is
        // exactly the shape this arm matched itself.
        (match producedSchemaOf nodeIdStr with
         | Some produced ->
             if SchemaWalk.isClosed produced then
                 let schemaColumns = SchemaWalk.names produced

                 let ground (slot: string) (field: string) =
                     if not (SchemaWalk.has field produced) then
                         defects.Add(PreEmitDefect.GridFieldUngrounded(nodeIdStr, field, schemaColumns))
                         locateLast ctx slot

                 // Reported per offending name rather than once per grid: a grid
                 // pointed at the wrong source names several missing columns, and
                 // the author repairs each of them.
                 //
                 // An action column's field is read by nothing
                 // (FUARAN163 above says drop it), so it is not grounded: an
                 // Error about a name no host reads would push an emitter
                 // into inventing one. A TonedPill cell's OWN field IS a
                 // column reference — the pill's label and tone key — and is
                 // grounded here, in the same window, as FUARAN114's sub-case.
                 spec.Columns
                 |> List.iteri (fun i col ->
                     if not (GridColumn.isAction col) then
                         col.Field |> Option.iter (ground (sprintf "columns[%d].field" i))

                     match col.Kind with
                     | CellKindErased.TonedPill(pillField, _, _) when not (SchemaWalk.has pillField produced) ->
                         defects.Add(PreEmitDefect.PillFieldUngrounded(nodeIdStr, col.Label, pillField, schemaColumns))
                         locateLast ctx (sprintf "columns[%d].kind.field" i)
                     | _ -> ())

                 spec.RowKeyField |> Option.iter (ground "rowKeyField")

                 spec.ParentKeyField
                 |> Option.iter (fun pk ->
                     if not (System.String.IsNullOrWhiteSpace pk) then
                         ground "parentKeyField" pk)
         | _ -> ())

        // FUARAN090: `editable: true` only means anything when the
        // grid's source is a direct `Binding.State` — the renderer's grid
        // write-back slot. Any other source (Transform / Static / Query /
        // staticRows mode) renders read-only, so the flag is dead intent.
        let editableWritable =
            match spec.Source with
            | Binding.State _ -> true
            | _ -> false

        // Phase 863 widened what "writable" means: a declared
        // `editStateKey` IS a destination, so a grid carrying one is no
        // longer inert and FUARAN090 must not fire. Leaving it would report
        // the very shape 863 added as dead intent.
        if spec.Editable && not editableWritable && spec.EditStateKey.IsNone then
            defects.Add(PreEmitDefect.InertEditableGrid nodeIdStr)

        // FUARAN093 / FUARAN096: the two authored shapes that
        // can still declare paging that does not page. The decorative-pager
        // shape itself needs no rule — the pager is renderer-owned, so a
        // control writing state nothing reads is not authorable.
        // FUARAN094: a sort declaration that cannot be
        // honoured. The narrowing rule is directional — a column may turn
        // a behaviour OFF, never on — so `sortable: true` under a grid
        // with no sort state key is refused rather than silently ignored.
        for col in spec.Columns do
            match col.Sortable with
            | Some true when spec.SortStateKey.IsNone ->
                defects.Add(PreEmitDefect.UnhonourableSort(nodeIdStr, SortDefect.NoSortStateKey col.Label))
            | Some true when col.Field.IsNone ->
                defects.Add(PreEmitDefect.UnhonourableSort(nodeIdStr, SortDefect.ColumnHasNoField col.Label))
            | _ -> ()

        match spec.DefaultSort with
        | Some ds when ds.Column >= List.length spec.Columns ->
            defects.Add(
                PreEmitDefect.UnhonourableSort(
                    nodeIdStr,
                    SortDefect.DefaultSortColumnOutOfRange(ds.Column, List.length spec.Columns)
                )
            )
        | _ -> ()

        // FUARAN095: the write side's twin of FUARAN094. The
        // destination is reachable when `editStateKey` names one, or when
        // the 663 write-back can land in the grid's own State source.
        let destinationReachable =
            spec.EditStateKey.IsSome
            || (match spec.Source with
                | Binding.State _ -> true
                | _ -> false)

        for col in spec.Columns do
            let columnEditable =
                match col.Editable with
                | Some v -> v
                | None -> spec.Editable

            if col.Editable = Some true && not spec.Editable then
                defects.Add(PreEmitDefect.UneditableColumnDeclared(nodeIdStr, col.Label, EditDefect.GridNotEditable))
            elif col.Editable = Some true && columnEditable && not destinationReachable then
                defects.Add(
                    PreEmitDefect.UneditableColumnDeclared(nodeIdStr, col.Label, EditDefect.NoReachableDestination)
                )

        spec.PageStateKey
        |> Option.iter (fun k -> gridOwnStateKeys.Add((nodeIdStr, k)) |> ignore)

        spec.WindowStateKey
        |> Option.iter (fun k -> gridOwnStateKeys.Add((nodeIdStr, k)) |> ignore)

        spec.ExpandedStateKey
        |> Option.iter (fun k -> gridOwnStateKeys.Add((nodeIdStr, k)) |> ignore)

        // FUARAN226 (Phase 3340, D117): hierarchical treegrid field invariants.
        match spec.ParentKeyField with
        | Some pk when System.String.IsNullOrWhiteSpace pk ->
            defects.Add(
                PreEmitDefect.TreeGridFieldInvalid(
                    nodeIdStr,
                    "parentKeyField",
                    "parentKeyField must be a non-empty column name"
                )
            )
        | Some pk ->
            match spec.RowKeyField with
            | None ->
                defects.Add(
                    PreEmitDefect.TreeGridFieldInvalid(
                        nodeIdStr,
                        "parentKeyField",
                        sprintf "parentKeyField '%s' requires a non-empty rowKeyField" pk
                    )
                )
            | Some rk when System.String.IsNullOrWhiteSpace rk ->
                defects.Add(
                    PreEmitDefect.TreeGridFieldInvalid(
                        nodeIdStr,
                        "parentKeyField",
                        sprintf "parentKeyField '%s' requires a non-empty rowKeyField" pk
                    )
                )
            | Some rk when pk = rk ->
                defects.Add(
                    PreEmitDefect.TreeGridFieldInvalid(
                        nodeIdStr,
                        "parentKeyField",
                        sprintf "parentKeyField '%s' must differ from rowKeyField '%s'" pk rk
                    )
                )
            | Some _ -> ()
        | None -> ()

        match spec.ExpandedStateKey with
        | Some ek when System.String.IsNullOrWhiteSpace ek ->
            defects.Add(
                PreEmitDefect.TreeGridFieldInvalid(
                    nodeIdStr,
                    "expandedStateKey",
                    "expandedStateKey must be a non-empty state key"
                )
            )
        | Some ek when StateKeyPolicy.isHostReserved ek ->
            defects.Add(
                PreEmitDefect.TreeGridFieldInvalid(
                    nodeIdStr,
                    "expandedStateKey",
                    sprintf "expandedStateKey '%s' must not use the host-reserved 'host.' prefix" ek
                )
            )
        | Some _
        | None -> ()

        match spec.PageSize, spec.PageStateKey with
        | Some _, None -> defects.Add(PreEmitDefect.PageSizeWithoutPageKey nodeIdStr)
        | Some _, Some key ->
            let hostPages =
                match spec.Source with
                | Binding.Query(_, _, Some deps) -> deps |> List.contains key
                | _ -> false

            if hostPages then
                defects.Add(PreEmitDefect.DoublePagedGrid(nodeIdStr, key))
        | None, _ -> ()

/// Forms and the controls they share with filter chips and selects.
module private FormRules =

    /// FUARAN120 — a combobox whose option source is a STATIC and
    /// EMPTY list. One helper because a filter chip carries the same control as
    /// a form field since the 0.2.0 unification, and one rule spelt twice is one
    /// rule that will eventually differ.
    ///
    /// Only `Static` is judged: every other binding case names a source resolved
    /// at render time, and a suggestion feed that is empty at authoring time is
    /// this control's whole purpose. `Static None` counts as empty for the
    /// reason `Static (Some [])` does — both say "no options, and none coming".
    let comboboxWithoutOptions (ctx: WalkContext) (nodeId: string) (fieldId: string) (kind: FormFieldKind<'Msg>) =
        let defects = ctx.Defects

        match kind with
        | FormFieldKind.Combobox(_, _, Binding.Static None, _) ->
            defects.Add(PreEmitDefect.ComboboxWithoutOptions(nodeId, fieldId))
        | FormFieldKind.Combobox(_, _, Binding.Static(Some []), _) ->
            defects.Add(PreEmitDefect.ComboboxWithoutOptions(nodeId, fieldId))
        | _ -> ()

    /// FUARAN132 / FUARAN133 — the two static-value checks the two
    /// new controls own. One helper, for `comboboxWithoutOptions`'s reason: a
    /// filter chip carries the same control as a form field since the 0.2.0
    /// unification, and one rule spelt twice is one rule that will differ.
    ///
    /// Only `Static` is judged, on the family's standing restraint — every other
    /// binding case names a value resolved at render time, and judging one would
    /// fire on the shape the control exists for. `Static None` is silent: "no
    /// rating yet" and "no colour chosen" are ordinary states, not defects.
    let ratingAndColourValue (ctx: WalkContext) (nodeId: string) (fieldId: string) (kind: FormFieldKind<'Msg>) =
        let defects = ctx.Defects

        match kind with
        | FormFieldKind.Rating(_, max, _, Some value) ->
            match FieldValue.number value with
            | Binding.Static(Some v) when v < 0.0 || v > float max ->
                defects.Add(PreEmitDefect.RatingValueOutOfScale(nodeId, fieldId, v, max))
            | _ -> ()
        | FormFieldKind.Color(_, Some value) ->
            match FieldValue.text value with
            | Binding.Static(Some text) when not (Fuaran.UI.HostPrelude.HexColor.isValid text) ->
                defects.Add(PreEmitDefect.ColorValueNotHex(nodeId, fieldId, text))
            | _ -> ()
        | _ -> ()

    /// FUARAN135 / FUARAN136 — the two static checks `Tokens`
    /// owns, held together for `ratingAndColourValue`'s reason: they run at both
    /// call sites, and one rule spelt twice is one rule that will differ.
    ///
    /// Only `Static` is judged, on the family's standing restraint. Both rules
    /// are the AUTHORING half of a division the decoder deliberately does not
    /// hold — it refuses a closed field with NO suggestion slot, because that is
    /// a control that cannot exist, and refuses nothing about the token list or
    /// an empty suggestion source, because both are properties a bound slot
    /// carries in from outside the document.
    ///
    /// The duplicate scan reports the FIRST repeat only. A second finding on the
    /// same field would say the same thing about the same slot, and the remedy
    /// is one edit; the value is re-scanned on the next pass.
    let tokensValue (ctx: WalkContext) (nodeId: string) (fieldId: string) (kind: FormFieldKind<'Msg>) =
        let defects = ctx.Defects

        match kind with
        | FormFieldKind.Tokens(allowFreeText, _, suggestions, value) ->
            match suggestions with
            | Some(Binding.Static(Some [])) when not allowFreeText ->
                defects.Add(PreEmitDefect.TokensAdmitsNothing(nodeId, fieldId))
            | _ -> ()

            match value |> Option.map FieldValue.tokens with
            | Some(Binding.Static(Some tokens)) ->
                let seen = System.Collections.Generic.HashSet<string>()

                // One finding at each token after the first that repeats one
                // (WIRE_FORMAT §27.8.2's rule for every repetition).
                for t in tokens do
                    if not (seen.Add t) then
                        defects.Add(PreEmitDefect.TokensStaticDuplicate(nodeId, fieldId, t))
            | _ -> ()
        | _ -> ()

    /// FUARAN178 / FUARAN179 / FUARAN180 — the three static checks `Curve` owns
    /// (Phase 2755), held together for `ratingAndColourValue`'s reason. The
    /// scales are always visible; the knots only as a `Static` literal, on the
    /// family's standing restraint. `Static None` is silent: an unshaped curve
    /// is seeded with the straight line across its scales.
    let curveValue (ctx: WalkContext) (nodeId: string) (fieldId: string) (kind: FormFieldKind<'Msg>) =
        let defects = ctx.Defects

        match kind with
        | FormFieldKind.Curve(_, _, value, x, y) ->
            let xOk = Fuaran.UI.HostPrelude.Knots.isScale x.Min x.Max
            let yOk = Fuaran.UI.HostPrelude.Knots.isScale y.Min y.Max

            if not xOk then
                defects.Add(PreEmitDefect.CurveScaleEmpty(nodeId, fieldId, "x", x.Min, x.Max))

            if not yOk then
                defects.Add(PreEmitDefect.CurveScaleEmpty(nodeId, fieldId, "y", y.Min, y.Max))

            match value with
            | Some(Binding.Static(Some knots)) ->
                match Fuaran.UI.HostPrelude.Knots.read knots with
                | Error why -> defects.Add(PreEmitDefect.CurveKnotsInvalid(nodeId, fieldId, why))
                | Ok pairs ->
                    match Fuaran.UI.HostPrelude.Knots.check pairs with
                    | Some why -> defects.Add(PreEmitDefect.CurveKnotsInvalid(nodeId, fieldId, why))
                    | None when xOk && yOk ->
                        match Fuaran.UI.HostPrelude.Knots.outside (x.Min, x.Max) (y.Min, y.Max) pairs with
                        | Some why -> defects.Add(PreEmitDefect.CurveKnotOutsideScale(nodeId, fieldId, why))
                        | None -> ()
                    | None -> ()
            | _ -> ()
        | _ -> ()

    /// FUARAN205 / FUARAN206 — `Slider` bounds (`min < max`, finite, `step > 0`)
    /// and optional static value range check (Phase 3180, D81).
    let sliderValue (ctx: WalkContext) (nodeId: string) (fieldId: string) (kind: FormFieldKind<'Msg>) =
        let defects = ctx.Defects

        let isFinite x =
            not (System.Double.IsNaN x) && not (System.Double.IsInfinity x)

        match kind with
        | FormFieldKind.Slider(mx, mn, _, step, _, value) ->
            let boundsFinite = isFinite mn && isFinite mx

            if not boundsFinite then
                defects.Add(PreEmitDefect.SliderInvalidBounds(nodeId, fieldId, "min and max must be finite numbers"))
            elif mn >= mx then
                defects.Add(PreEmitDefect.SliderInvalidBounds(nodeId, fieldId, "min must be strictly less than max"))

            match step with
            | Some st when not (isFinite st) || st <= 0.0 ->
                defects.Add(PreEmitDefect.SliderInvalidBounds(nodeId, fieldId, "step must be a finite positive number"))
            | _ -> ()

            match value |> Option.map FieldValue.number with
            | Some(Binding.Static(Some v)) when boundsFinite && mn < mx && (not (isFinite v) || v < mn || v > mx) ->
                defects.Add(PreEmitDefect.SliderValueOutOfRange(nodeId, fieldId, v, mn, mx))
            | _ -> ()
        | _ -> ()

    // FUARAN069: an interactive input whose handler is
    // omitted needs a writable value binding for the write-back
    // default to target; anything else is an inert control. Filter
    // chips are exempt — a handler-free chip always writes its own
    // `$filters.<name>`, so it can never be inert.
    let form (ctx: WalkContext) (n: Node<'Msg>) (spec: FormSpec<'Msg>) : unit =
        let defects = ctx.Defects
        let writeBackKeys = ctx.Acc.WriteBackKeys
        let compareStateReads = ctx.Acc.CompareStateReads
        let formOwnedStateKeys = ctx.Acc.FormOwnedStateKeys
        let nodeIdStr = n.Id

        let checkField (field: FormField<'Msg>) =
            // FUARAN085: a handler-free field whose value is
            // directly `State(key, _)` WRITES that key — record it so
            // post-walk we can flag two writers on one key. An OMITTED
            // value slot (`None`) is the Phase 596 symmetric auto-bind and
            // writes `$state.<field id>` — record the field id as the key
            // (this is the shape a decoded / AI-authored field takes).
            let recordWriteBack (value: Binding<JVal> option) (handlerAbsent: bool) =
                if handlerAbsent then
                    match value with
                    | Some(Binding.State(key, _)) -> holdIn ctx.Acc writeBackKeys n (key, nodeIdStr, field.Id)
                    | None -> holdIn ctx.Acc writeBackKeys n (field.Id, nodeIdStr, field.Id)
                    | Some _ -> ()

            // Phase 2177 — the generated projections reach every field kind.
            recordWriteBack
                (Generated.FormFieldKind.value field.Kind)
                (Generated.FormFieldKind.onChange field.Kind).IsNone

            // ── The declared-rule family (FUARAN099/100/101) ──
            //
            // A field OWNS a state key when the key is its own id (the
            // auto-bind puts its value there) or its value binding names
            // one directly. Recorded for every field, rule or no rule,
            // because a compare on field A is satisfied by field B's
            // ownership and the two are seen in either order.
            formOwnedStateKeys.Add field.Id |> ignore

            let recordOwnedKey (value: Binding<JVal> option) =
                match value with
                | Some(Binding.State(key, _)) -> formOwnedStateKeys.Add key |> ignore
                | _ -> ()

            recordOwnedKey (Generated.FormFieldKind.value field.Kind)

            match field.Rule with
            | None -> ()
            | Some rule ->
                // What this control can honour. `compare` is absent from the
                // table on purpose: it is a comparison of the field's VALUE,
                // which every control has. The name is the one a message
                // shows the author, so it is the wire discriminator.
                let control, honoursFormat, honoursTextBounds =
                    match field.Kind with
                    | FormFieldKind.Text _ -> "Text", true, true
                    | FormFieldKind.TextArea _ -> "TextArea", false, true
                    | FormFieldKind.Number _ -> "Number", false, false
                    | FormFieldKind.Checkbox _ -> "Checkbox", false, false
                    | FormFieldKind.Toggle _ -> "Toggle", false, false
                    | FormFieldKind.Choice _ -> "Choice", false, false
                    | FormFieldKind.RangedNumber _ -> "RangedNumber", false, false
                    | FormFieldKind.Range _ -> "Range", false, false
                    | FormFieldKind.SegmentedChoice _ -> "SegmentedChoice", false, false
                    | FormFieldKind.DateTime _ -> "DateTime", false, false
                    | FormFieldKind.DateTimeRange _ -> "DateTimeRange", false, false
                    // The combobox is a choice-shaped control,
                    // so it honours neither the text bounds nor `format`,
                    // exactly as `Choice` does. `allowFreeText` does NOT
                    // change that: what the reader types is still a
                    // selection expressed by typing, and a rule asking for
                    // an email format on a suggestion list is the confusion
                    // this table exists to name.
                    | FormFieldKind.Combobox _ -> "Combobox", false, false
                    // Neither new control honours a text bound
                    // or a `format`. A rating is a number on a scale it
                    // declares itself; a colour's own format is fixed by the
                    // control and enforced by the decoder, the validator and
                    // the submission floor, so a `format` slot on it would be
                    // a second, weaker statement of a rule the control
                    // already holds absolutely.
                    | FormFieldKind.Rating _ -> "Rating", false, false
                    | FormFieldKind.Color _ -> "Color", false, false
                    // A token field's VALUE is a list, and
                    // every slot in this table constrains a single piece of
                    // text: `minLength` over a list has two readings (how
                    // many tokens, or how long each is) and `format` has no
                    // reading at all. Rather than pick one silently, the
                    // control honours neither and an author asking for one
                    // is told. The constraint a token field DOES carry is
                    // its own — `allowFreeText` over the suggestion set,
                    // enforced by the renderer, the validator and the
                    // server-side floor.
                    | FormFieldKind.Tokens _ -> "Tokens", false, false
                    // Phase 2755 — a knot list is the `Tokens` line one level
                    // further: a list of numeric pairs, which no text bound or
                    // `format` constrains. Its own rule (the knot rule and the
                    // declared scales) is held by the decoder, FUARAN-curve
                    // codes below and the submission floor.
                    | FormFieldKind.Curve _ -> "Curve", false, false
                    // Phase 3180 — single-thumb slider carries numeric bounds on
                    // the kind itself (`min`/`max`/`step`).
                    | FormFieldKind.Slider _ -> "Slider", false, false

                let unhonourable (slot: RuleSlot) =
                    defects.Add(PreEmitDefect.RuleSlotUnhonourable(nodeIdStr, field.Id, slot, control))

                if rule.Format.IsSome && not honoursFormat then
                    unhonourable RuleSlot.Format

                if rule.Pattern.IsSome && not honoursTextBounds then
                    unhonourable RuleSlot.Pattern

                if rule.MinLength.IsSome && not honoursTextBounds then
                    unhonourable RuleSlot.MinLength

                if rule.MaxLength.IsSome && not honoursTextBounds then
                    unhonourable RuleSlot.MaxLength

                match rule.Compare with
                | None -> ()
                | Some cmp ->
                    match cmp.Against with
                    | Binding.State(key, _) when key <> "" ->
                        holdIn ctx.Acc compareStateReads n (nodeIdStr, field.Id, key)
                    | Binding.Static _ ->
                        // FUARAN101 — the operand is a literal, so the only
                        // question is whether the control already declares
                        // the equivalent bound. `gte`/`gt` duplicate a
                        // lower bound, `lte`/`lt` an upper one; `eq`/`neq`
                        // duplicate neither and are silent.
                        let lower, upper =
                            match field.Kind with
                            | FormFieldKind.RangedNumber(_, _, mn, mx, _) ->
                                (if mn.IsSome then Some "min" else None), (if mx.IsSome then Some "max" else None)
                            | FormFieldKind.Range(_, _, mn, mx, _) ->
                                (if mn.IsSome then Some "min" else None), (if mx.IsSome then Some "max" else None)
                            | FormFieldKind.DateTime(_, _, _, mn, mx, _) ->
                                (if mn.IsSome then Some "min" else None), (if mx.IsSome then Some "max" else None)
                            | FormFieldKind.DateTimeRange(_, _, _, mn, mx, _) ->
                                (if mn.IsSome then Some "min" else None), (if mx.IsSome then Some "max" else None)
                            | FormFieldKind.Slider _ -> Some "min", Some "max"
                            | _ -> None, None

                        let duplicated =
                            match cmp.Op with
                            | CompareOp.Gt
                            | CompareOp.Gte -> lower
                            | CompareOp.Lt
                            | CompareOp.Lte -> upper
                            | CompareOp.Eq
                            | CompareOp.Neq -> None

                        match duplicated with
                        | Some bound ->
                            defects.Add(
                                PreEmitDefect.CompareDuplicatesBound(nodeIdStr, field.Id, control + "." + bound)
                            )
                        | None -> ()
                    | _ -> ()

            // An OMITTED value slot is always live: the Phase 596 auto-bind
            // gives the write-back default `$state.<field id>` to write to.
            let valueLive (value: Binding<JVal> option) =
                match value with
                | None -> true
                | Some b -> isWriteBackTarget b

            let inert =
                match field.Kind with
                // RATING IS EXEMPT, and this is a decision
                // rather than an omission.
                //
                // A handler-less rating with a static value was reported
                // inert, so a tree that DECODES cleanly failed pre-emit —
                // and the question the 1129 findings left open was which of
                // the two was right. The tree answers it: BOTH renderers
                // implement the read-only rating as a designed rendition
                // rather than tolerating it. On exactly this predicate
                // (`onChange.IsNone && not (isWriteBackTarget value)`) the
                // server emits `fuaran-rating-static` with `role="img"` and
                // an `aria-label` carrying the score, and the client hands
                // `RatingControl` `interactive = false`, which switches its
                // ARIA from `slider` to `img` and drops the keyboard model.
                // A rendition with its own class, its own role and its own
                // recorded accessibility decision is not an accident the
                // validator should be warning about.
                //
                // And the reading generalises: "4 stars, as scored" is a
                // legitimate thing for a form to SHOW beside the fields a
                // reader fills in, where "a text box nobody can type into"
                // is not. FUARAN069's premise — that an interactive control
                // with nowhere to write is a mistake — simply does not hold
                // for the one control family that has a non-interactive
                // rendition by design.
                //
                // `Color` deliberately keeps the rule: `<input type="color">`
                // IS the control on every host, there is no static rendition
                // of it, and a colour input nobody can change is the defect
                // FUARAN069 describes.
                | FormFieldKind.Rating _ -> false
                // Every other kind: a handler-free field whose value slot no
                // write-back can reach (Phase 2177 — the generated projections,
                // so a new kind is judged here with no arm to add).
                | kind ->
                    (Generated.FormFieldKind.onChange kind).IsNone
                    && not (valueLive (Generated.FormFieldKind.value kind))

            comboboxWithoutOptions ctx nodeIdStr field.Id field.Kind
            ratingAndColourValue ctx nodeIdStr field.Id field.Kind
            tokensValue ctx nodeIdStr field.Id field.Kind
            curveValue ctx nodeIdStr field.Id field.Kind
            sliderValue ctx nodeIdStr field.Id field.Kind

            if inert then
                defects.Add(PreEmitDefect.InertControl(nodeIdStr, sprintf "FormField(%s)" field.Id))

        spec.Fields |> List.iter checkField

    let select (ctx: WalkContext) (n: Node<'Msg>) (spec: SelectSpec<'Msg>) : unit =
        let defects = ctx.Defects
        let nodeIdStr = n.Id

        // FUARAN164 (Phase 1962) — a multi-select never reads `Value`; every
        // conformant decoder drops the one this record would emit.
        if spec.Multiple && spec.Value.IsSome then
            defects.Add(PreEmitDefect.MultiSelectValueIgnored nodeIdStr)

        if spec.Multiple then
            let valuesLive =
                match spec.Values with
                | Some values -> isWriteBackTarget values
                | None -> false

            if spec.OnChangeMulti.IsNone && not valuesLive then
                defects.Add(PreEmitDefect.InertControl(nodeIdStr, "Select(multiple)"))
        elif spec.OnChange.IsNone && not (spec.Value |> Option.exists isWriteBackTarget) then
            defects.Add(PreEmitDefect.InertControl(nodeIdStr, "Select"))

    let filters (ctx: WalkContext) (n: Node<'Msg>) (spec: FiltersSpec<'Msg>) : unit =
        // A filter chip carries an ordinary `FormFieldKind`
        // since the 0.2.0 unification, so an empty static combobox is the
        // same defect here as on a form field and is reported by the same
        // rule. Split out of the no-op group below for that one check; the
        // rest of a Filters node is still walked elsewhere.
        spec.Items
        |> List.iter (fun item ->
            comboboxWithoutOptions ctx n.Id item.Name item.Kind
            // The same argument, one control family further:
            // a chip's rating and colour carry the same value rules a
            // field's do, and a walk that saw only forms would leave the
            // chip route unjudged.
            ratingAndColourValue ctx n.Id item.Name item.Kind
            tokensValue ctx n.Id item.Name item.Kind
            curveValue ctx n.Id item.Name item.Kind
            sliderValue ctx n.Id item.Name item.Kind)

    let fileUpload (ctx: WalkContext) (n: Node<'Msg>) (spec: FileUploadSpec<'Msg>) : unit =
        let defects = ctx.Defects
        // FUARAN121 — a declared ingress gesture with nothing
        // to consume it. Split out of the no-op group for this one check.
        if spec.OnSelect.IsNone && (spec.DropTarget || spec.AcceptPaste) then
            let gestures =
                match spec.DropTarget, spec.AcceptPaste with
                | true, true -> "dropTarget and acceptPaste"
                | true, false -> "dropTarget"
                | _ -> "acceptPaste"

            defects.Add(PreEmitDefect.UploadGestureWithoutHandler(n.Id, gestures))

        // FUARAN134 — a capture device the accept list cannot
        // select. Independent of FUARAN121 above: a handler-less capture
        // upload is BOTH defects, and each names a different repair.
        match spec.Capture with
        | Some source when not (MediaCapture.acceptSelectsDevice source spec.Accept) ->
            defects.Add(PreEmitDefect.CaptureAcceptMismatch(n.Id, string source, spec.Accept))
        | _ -> ()

/// A binding's case as a finding names it ("a State binding", "inline rows").
let private bindingCaseName (b: Binding<'T>) : string =
    match b with
    | Binding.Static(Some _) -> "inline rows (a Static binding)"
    | Binding.Static None -> "an empty Static binding"
    | Binding.Query _ -> "a Query binding"
    | Binding.Filter _ -> "a Filter binding"
    | Binding.Selection _ -> "a Selection binding"
    | Binding.State _ -> "a State binding"
    | Binding.Now _ -> "a Now binding"
    | Binding.Computed _ -> "a Computed binding"
    | Binding.Local _ -> "a Local binding"
    | Binding.Format _ -> "a Format binding"
    | Binding.I18n _ -> "an I18n binding"
    | Binding.Transform _ -> "a Transform binding"
    | Binding.Expr _ -> "an Expr binding"
    | Binding.Invoke _ -> "an Invoke binding"

/// `Chart`: schema grounding of fields and annotations against the source it lowers.
module private ChartRules =

    /// Phase 3126 (D90) — what a chart's `series` may say: FUARAN172 for a member
    /// a series' own mark does not read, FUARAN208 for the list's shape, FUARAN209
    /// for the right axis, FUARAN210 for shares.
    let private seriesShape (ctx: WalkContext) (nodeId: string) (kindName: string) (spec: ChartSpec<'Msg>) : unit =
        let defects = ctx.Defects
        let series = spec.Series |> Option.defaultValue []
        let kindOf = ChartColumns.seriesKind spec.Kind

        let cartesian = ChartColumns.seriesOverCategories spec.Kind

        let shape problem =
            defects.Add(PreEmitDefect.ChartSeriesShape(nodeId, problem))

        if spec.Series.IsSome then
            if List.isEmpty series then
                shape "states an empty series list, which plots nothing; name a series, or drop the member"

            if not (List.isEmpty spec.YFields) then
                shape "names its series in both yFields and series; a chart uses one of them, so drop yFields"

            if spec.Interval.IsSome then
                shape
                    "declares interval beside series; an interval goes on the series it belongs to, so move it to series[i].interval"

        series
        |> List.countBy _.Field
        |> List.iter (fun (field, count) ->
            if count > 1 then
                shape (
                    sprintf
                        "names '%s' in %d series; a mark is known by its column and its category, so a chart plots a column once"
                        field
                        count
                ))

        // The fact column, where nothing the chart draws is one datum: a line or an
        // area is one mark over every row.
        let drawsData =
            match spec.Series, spec.Kind with
            | _, (ChartKind.Pie | ChartKind.Donut | ChartKind.Scatter | ChartKind.Heatmap | ChartKind.Histogram) -> true
            | _, kind when ChartMarks.isOne kind -> true
            | None, kind -> kind = ChartKind.Bar
            | Some _, _ -> series |> List.exists (fun s -> kindOf s = ChartSeriesKind.Bar)

        if spec.FactField.IsSome && not drawsData then
            defects.Add(
                PreEmitDefect.ChartChannelKindUnsupported(
                    nodeId,
                    "factField",
                    kindName,
                    "a bar, a scatter point, a slice and a heatmap cell"
                )
            )

            locateLast ctx "factField"

        series
        |> List.iteri (fun i s ->
            let at = sprintf "series[%d]." i
            let kind = kindOf s

            let kindText =
                match kind with
                | ChartSeriesKind.Bar -> "Bar"
                | ChartSeriesKind.Line -> "Line"
                | ChartSeriesKind.Area -> "Area"

            let refuse slot accepts =
                defects.Add(PreEmitDefect.ChartChannelKindUnsupported(nodeId, at + slot, kindText, accepts))
                locateLast ctx (at + slot)

            if s.StackGroup.IsSome && kind = ChartSeriesKind.Line then
                refuse "stackGroup" "Bar and Area series"

            if s.FactField.IsSome && kind <> ChartSeriesKind.Bar then
                refuse "factField" "Bar series"

            if s.Interval.IsSome && ChartColumns.isStacked spec s then
                shape (
                    sprintf
                        "draws an interval on '%s', which is stacked, so its ends are not where its mark ends; drop the interval, or unstack the series"
                        s.Field
                )

                locateLast ctx (at + "interval"))

        let secondary = series |> List.filter ChartColumns.isSecondary

        let axis problem =
            defects.Add(PreEmitDefect.ChartSecondaryAxisShape(nodeId, problem))

        if cartesian then
            if List.isEmpty secondary then
                let describing =
                    [ "y2Title", spec.Y2Title.IsSome
                      "y2Format", spec.Y2Format.IsSome
                      "y2Scale", spec.Y2Scale.IsSome ]

                for name, declared in describing do
                    if declared then
                        axis (
                            sprintf
                                "declares %s and reads no series against the right axis; set a series' axis to Secondary, or drop %s"
                                name
                                name
                        )

                        locateLast ctx name
            else
                if secondary.Length = series.Length then
                    axis "reads every series against the right axis; keep one on the left, whose gridlines they share"

                if spec.FacetField.IsSome then
                    axis
                        "reads a series against the right axis in a facet grid, whose panels share one value scale; drop facetField, or read every series against the left axis"

        if spec.Normalized && cartesian then
            let share problem =
                defects.Add(PreEmitDefect.ChartNormalizedShape(nodeId, problem))

            let stacked, loose =
                match spec.Series with
                | Some _ -> series |> List.partition (ChartColumns.isStacked spec)
                | None -> [], []

            let anyStack =
                match spec.Series with
                | Some _ -> not (List.isEmpty stacked)
                | None -> spec.Stacked && spec.Kind <> ChartKind.Line

            if not anyStack then
                share
                    "stacks nothing, so there is no total to take a share of; set stacked, or give its bars or areas a stackGroup"
            else
                for s in loose |> List.filter (ChartColumns.isSecondary >> not) do
                    share (
                        sprintf
                            "reads '%s' against the left axis, which measures shares, without stacking it; stack it, or read it against the right axis"
                            s.Field
                    )

                for s in stacked |> List.filter ChartColumns.isSecondary do
                    share (
                        sprintf
                            "stacks '%s' on the right axis; shares are drawn on the left axis alone, so read it there, or drop its stack"
                            s.Field
                    )

                // The left axis runs from 0 to 1, so a line or a band beyond it has
                // nowhere to be drawn.
                for annotation in spec.Annotations |> Option.defaultValue [] do
                    let values =
                        match annotation with
                        | ChartAnnotation.ReferenceLine(value, _) -> [ value ]
                        | ChartAnnotation.RangeBand(ChartAnnotationRange.ValueRange(a, b), _) -> [ a; b ]
                        | _ -> []

                    match values |> List.tryFind (fun v -> v < 0.0 || v > 1.0) with
                    | Some value ->
                        share (
                            sprintf
                                "annotates its value axis at %g, which is no share; state a share between 0 and 1, or drop the annotation"
                                value
                        )
                    | None -> ()

                // Only STATIC rows are judged: a bound column's values are not
                // known here, and the lowering refuses the picture when they come.
                match spec.Source with
                | Binding.Static(Some rows) ->
                    let fields =
                        match spec.Series with
                        | Some _ -> stacked |> List.map _.Field
                        | None -> spec.YFields

                    let withheld (row: Row) =
                        match spec.WithheldField with
                        | Some f -> HostPrelude.RowProjection.value row f = CellValue.Bool true
                        | None -> false

                    for field in fields do
                        rows
                        |> Seq.filter (withheld >> not)
                        |> Seq.tryPick (fun row ->
                            match HostPrelude.RowProjection.value row field with
                            | CellValue.Numeric v when v < 0.0 -> Some(sprintf "%g" v)
                            | CellValue.Decimal text when float text < 0.0 -> Some text
                            | _ -> None)
                        |> Option.iter (fun text ->
                            share (
                                sprintf
                                    "holds the negative value %s in '%s'; a share of a total has no meaning below zero, so drop normalized"
                                    text
                                    field
                            ))
                | _ -> ()

    /// The numbers a STATIC table draws from one column, each with the text a defect
    /// names it by. A withheld row's value is its own secret and is never read, so no
    /// defect can state it.
    let private drawnNumbers (spec: ChartSpec<'Msg>) (field: string) : (float * string) list =
        match spec.Source with
        | Binding.Static(Some rows) ->
            let withheld (row: Row) =
                match spec.WithheldField with
                | Some f -> HostPrelude.RowProjection.value row f = CellValue.Bool true
                | None -> false

            rows
            |> Seq.filter (withheld >> not)
            |> Seq.choose (fun row ->
                match HostPrelude.RowProjection.value row field with
                | CellValue.Numeric v -> Some(v, sprintf "%g" v)
                | CellValue.Decimal text -> Some(float text, text)
                | _ -> None)
            |> List.ofSeq
        | _ -> []

    /// Phase 3127 (D91) — FUARAN212: what a value axis may be scaled by.
    let private valueScales (ctx: WalkContext) (nodeId: string) (spec: ChartSpec<'Msg>) : unit =
        let axis (name: string) (side: string) (scale: ChartYScale option) (secondary: bool) =
            let refuse problem =
                ctx.Defects.Add(PreEmitDefect.ChartValueScale(nodeId, problem))
                locateLast ctx name

            let named =
                match scale with
                | Some ChartYScale.FitData -> "FitData"
                | Some ChartYScale.Log10 -> "Log10"
                | Some(ChartYScale.SymLog _) -> "SymLog"
                | Some ChartYScale.Temporal -> "Temporal"
                | Some ChartYScale.Instant -> "Instant"
                | Some ChartYScale.IncludeZero
                | None -> ""

            let dated = scale = Some ChartYScale.Temporal || scale = Some ChartYScale.Instant

            (match scale with
             | Some(ChartYScale.SymLog threshold) when not (threshold > 0.0) || System.Double.IsInfinity threshold ->
                 refuse (
                     sprintf
                         "declares a %s SymLog whose linearThreshold is %g; it is a distance from zero, so state a finite number above 0"
                         name
                         threshold
                 )
             | _ -> ())

            if dated then
                if spec.Kind <> ChartKind.RangeBar || secondary then
                    refuse (
                        sprintf
                            "declares %s %s, and nothing it draws is a date on its %s axis; only a RangeBar's two ends are, so drop %s"
                            name
                            named
                            side
                            name
                    )
            elif named <> "" then
                match ChartColumns.zeroBased spec secondary with
                | Some(field, what) ->
                    let subject = if field = "" then what else sprintf "'%s', %s" field what

                    refuse (
                        sprintf
                            "declares %s %s and reads %s against the %s axis, which shows its value only on a linear axis from zero; draw it as a line, or drop %s"
                            name
                            named
                            subject
                            side
                            name
                    )
                | None -> ()

            if scale = Some ChartYScale.Log10 then
                let columns =
                    match spec.Series with
                    | Some stated ->
                        stated
                        |> List.filter (fun s -> ChartColumns.isSecondary s = secondary)
                        |> List.collect (fun s ->
                            s.Field
                            :: (s.Interval
                                |> Option.map (fun iv -> [ iv.Low; iv.High ])
                                |> Option.defaultValue []))
                    | None ->
                        spec.YFields
                        @ Option.toList spec.OutlierField
                        @ Option.toList spec.Series2
                        @ (spec.Interval
                           |> Option.map (fun iv -> [ iv.Low; iv.High ])
                           |> Option.defaultValue [])

                columns
                |> List.tryPick (fun field ->
                    drawnNumbers spec field
                    |> List.tryPick (fun (v, text) -> if v <= 0.0 then Some(field, text) else None))
                |> Option.iter (fun (field, text) ->
                    refuse (
                        sprintf
                            "holds %s in '%s', which has no place on the %s axis's logarithmic scale; a logarithm needs a value above zero, so use SymLog, or leave the row out"
                            text
                            field
                            side
                    ))

                // An annotation is read against the left axis.
                if not secondary then
                    spec.Annotations
                    |> Option.defaultValue []
                    |> List.collect (fun a ->
                        match a with
                        | ChartAnnotation.ReferenceLine(value, _) -> [ value ]
                        | ChartAnnotation.RangeBand(ChartAnnotationRange.ValueRange(a, b), _) -> [ a; b ]
                        | _ -> [])
                    |> List.tryFind (fun v -> v <= 0.0)
                    |> Option.iter (fun v ->
                        refuse (
                            sprintf
                                "annotates its logarithmic value axis at %g, which has no place on it; state a value above zero, or drop the annotation"
                                v
                        ))

        if
            spec.Kind = ChartKind.Scatter
            || spec.Kind = ChartKind.Line
            || spec.Kind = ChartKind.Bar
            || spec.Kind = ChartKind.Area
            || spec.Kind = ChartKind.BoxPlot
            || spec.Kind = ChartKind.RangeBar
            || spec.Kind = ChartKind.Dumbbell
            || spec.Kind = ChartKind.Slope
        then
            axis "yScale" "left" spec.YScale false

            if ChartColumns.seriesOverCategories spec.Kind then
                axis "y2Scale" "right" spec.Y2Scale true

    /// Phase 3130 (D95) — what a box plot, a range bar, a treemap, a flow diagram, a map
    /// (Phase 3131, D96) or one of Phase 2656's six statistical and comparison kinds (D106)
    /// may say: FUARAN172 for a member the kind does not read, FUARAN218 for columns,
    /// kind-specific members and static rows that are not what it draws.
    let private marksShape (ctx: WalkContext) (nodeId: string) (kindName: string) (spec: ChartSpec<'Msg>) : unit =
        let unread (at: string) (declared: bool) (accepts: string) =
            if declared then
                ctx.Defects.Add(PreEmitDefect.ChartChannelKindUnsupported(nodeId, at, kindName, accepts))
                locateLast ctx at

        let refuse at problem =
            ctx.Defects.Add(PreEmitDefect.ChartMarkShape(nodeId, problem))
            locateLast ctx at

        let hasAxes =
            match spec.Kind with
            | ChartKind.BoxPlot
            | ChartKind.RangeBar
            | ChartKind.Dumbbell
            | ChartKind.Waterfall
            | ChartKind.Slope
            | ChartKind.CorrespondenceMap -> true
            | _ -> false

        let hasLegend =
            match spec.Kind with
            | ChartKind.Fan
            | ChartKind.NestedFunnel
            | ChartKind.Dumbbell
            | ChartKind.Waterfall
            | ChartKind.Slope
            | ChartKind.CorrespondenceMap -> true
            | _ -> false

        let noDataLabels = spec.Kind = ChartKind.BoxPlot || spec.Kind = ChartKind.RangeBar

        unread "xScale" spec.XScale.IsSome "Bar, Line, Area and Scatter"
        unread "stacked" spec.Stacked "Bar and Area"

        unread
            "annotations"
            (spec.Annotations |> Option.exists (List.isEmpty >> not))
            "Bar, Line, Area, Scatter and Histogram"

        unread
            "legendPosition"
            (not hasLegend
             && spec.LegendPosition.IsSome
             && spec.LegendPosition <> Some ChartLegendPosition.EndsWithSeries)
            "a kind whose series or slices have names of their own to key"

        unread
            "dataLabels"
            (noDataLabels && spec.DataLabels = Some ChartDataLabels.Ends)
            "every kind but BoxPlot and RangeBar"

        unread "xTitle" (not hasAxes && spec.XTitle.IsSome) "a kind with an x axis"
        unread "yTitle" (not hasAxes && spec.YTitle.IsSome) "a kind with a value axis"

        if ChartMarks.onTime spec && spec.ValueFormat.IsSome then
            refuse
                "valueFormat"
                "declares valueFormat for ends that are dates, which the axis writes itself; drop valueFormat"

        match ChartMarks.fieldProblem spec, spec.Source with
        // A chart that states series is refused for those, and may name any number of columns.
        | Some problem, _ ->
            if spec.Series.IsNone then
                refuse "yFields" problem
        | None, source ->
            match ChartMarks.regionProblem spec, ChartMarks.promotedSpecProblem spec, source with
            | Some problem, _, _ -> refuse "regions" problem
            | None, Some(at, problem), _ -> refuse at problem
            | None, None, Binding.Static(Some rows) ->
                ChartMarks.problem spec (List.ofSeq rows) |> Option.iter (refuse "source")
            | None, None, _ -> ()

    /// Phase 3127 (D91) — FUARAN213: a histogram draws bins it is given.
    let private histogramShape (ctx: WalkContext) (nodeId: string) (spec: ChartSpec<'Msg>) : unit =
        let refuse at problem =
            ctx.Defects.Add(PreEmitDefect.ChartHistogramShape(nodeId, problem))
            locateLast ctx at

        if spec.XScale.IsSome then
            refuse "xScale" "declares xScale; its scale is its bins', so drop it"

        if spec.Series.IsNone && spec.YFields.Length <> 1 then
            refuse
                "yFields"
                (sprintf
                    "names %d value columns; a bin has one bar, so name the one column that holds each bin's value"
                    spec.YFields.Length)

        match spec.BinEndField, spec.Source with
        | None, _ ->
            refuse
                "xField"
                "names no binEndField; its rows are already binned, so name the column that holds where each bin ends, as xField names where it starts"
        | Some endField, Binding.Static(Some rows) ->
            let bound (row: Row) (field: string) =
                match HostPrelude.RowProjection.value row field with
                | CellValue.Numeric v -> Some v
                | CellValue.Decimal text -> Some(float text)
                | _ -> None

            rows
            |> Seq.map (fun row -> bound row spec.XField, bound row endField)
            |> List.ofSeq
            |> ChartBins.firstProblem
            |> Option.iter (fun (i, problem) ->
                refuse
                    "xField"
                    (sprintf
                        "has a bin %d that %s; the bins come in ascending order, side by side or apart, and all one width"
                        (i + 1)
                        (ChartBins.words problem)))
        | _ -> ()

    /// Phase 3127 (D91) — FUARAN214: what a donut's hole may be and hold.
    let private donutShape (ctx: WalkContext) (nodeId: string) (spec: ChartSpec<'Msg>) : unit =
        let refuse at problem =
            ctx.Defects.Add(PreEmitDefect.ChartDonutShape(nodeId, problem))
            locateLast ctx at

        match spec.InnerRadius with
        | Some r when not (r > 0.0 && r < 1.0) ->
            refuse
                "innerRadius"
                (sprintf
                    "declares innerRadius %g; it is the hole's share of the radius, so state a number above 0 and below 1"
                    r)
        | _ -> ()

        match spec.CentreLabel, spec.WithheldField, spec.Source with
        | Some _, Some field, Binding.Static(Some rows) when
            rows
            |> Seq.exists (fun row -> HostPrelude.RowProjection.value row field = CellValue.Bool true)
            ->
            refuse
                "centreLabel"
                "writes its total in the centre while a slice is withheld; the total would give that slice's value away, so drop centreLabel"
        | _ -> ()

    /// Phase 3128 (D92) — the keys a reader's window and selection are held under: which
    /// chart has an axis for one (FUARAN172, FUARAN207), and what a key may be (FUARAN215).
    let private stateKeys (ctx: WalkContext) (nodeId: string) (kindName: string) (spec: ChartSpec<'Msg>) : unit =
        let refuse at problem =
            ctx.Defects.Add(PreEmitDefect.ChartStateKeys(nodeId, problem))
            locateLast ctx at

        for at, key in
            [ "viewportStateKey", spec.ViewportStateKey
              "brushStateKey", spec.BrushStateKey ] do
            match key with
            | None -> ()
            | Some key ->
                (match ChartColumns.noWindow spec with
                 | None -> ()
                 | Some _ when spec.Kind = ChartKind.Bar && spec.Orientation = Orientation.Horizontal ->
                     ctx.Defects.Add(PreEmitDefect.ChartHorizontalUnsupported(nodeId, at))
                     locateLast ctx at
                 | Some _ ->
                     ctx.Defects.Add(
                         PreEmitDefect.ChartChannelKindUnsupported(
                             nodeId,
                             at,
                             kindName,
                             "a Bar, Line, Area, Scatter or Histogram of one panel"
                         )
                     )

                     locateLast ctx at)

                if System.String.IsNullOrWhiteSpace key then
                    refuse at (sprintf "declares an empty %s; name the State key it is held under" at)
                elif StateKeyPolicy.isHostReserved key then
                    refuse
                        at
                        (sprintf
                            "declares %s '%s'; a key under 'host.' is the host's own, so a reader's gesture would be refused"
                            at
                            key)

        (match spec.ViewportStateKey, spec.BrushStateKey with
         | Some viewport, Some brush when viewport = brush && viewport <> "" ->
             refuse
                 "brushStateKey"
                 (sprintf
                     "holds its window and its selection both under '%s', so selecting would zoom; name two keys"
                     brush)
         | _ -> ())

        if spec.ShowNavigator && spec.ViewportStateKey.IsNone then
            refuse
                "showNavigator"
                "declares showNavigator without viewportStateKey; the navigator moves a window, so name the State key it is held under"

    /// Phase 3129 (D94) — what a reader may drag (FUARAN217), each handle for the first
    /// thing wrong with it.
    let private handles (ctx: WalkContext) (nodeId: string) (spec: ChartSpec<'Msg>) : unit =
        spec.Handles
        |> List.iteri (fun i _ ->
            match ChartColumns.handleProblem spec i with
            | Some problem ->
                ctx.Defects.Add(PreEmitDefect.ChartHandleInvalid(nodeId, sprintf "handles[%d] %s" i problem))
                locateLast ctx (sprintf "handles[%d]" i)
            | None -> ())

    let check (ctx: WalkContext) (n: Node<'Msg>) (spec: ChartSpec<'Msg>) : unit =
        let defects = ctx.Defects
        let producedSchemaOf = ctx.ProducedSchemaOf
        // FUARAN086–089: schema-grounded chart validation. An
        // ungrounded field reference is the LANGUAGE's defect to catch
        // before lowering — a wrong field name otherwise lowers to a
        // silently flat/empty chart.
        let nodeIdStr = n.Id

        // A continuous axis of dates, or of instants (Phase 3127, D91).
        let temporalX =
            match spec.XScale with
            | Some ChartXScale.Temporal
            | Some ChartXScale.Instant -> true
            | Some ChartXScale.Category
            | None -> false

        let placeOf = ChartColumns.timePlace spec

        let placeable (iso: string) : bool = (placeOf iso).IsSome

        let kindName =
            match spec.Kind with
            | ChartKind.Line -> "Line"
            | ChartKind.Bar -> "Bar"
            | ChartKind.Area -> "Area"
            | ChartKind.Pie -> "Pie"
            | ChartKind.Scatter -> "Scatter"
            | ChartKind.Heatmap -> "Heatmap"
            | ChartKind.Donut -> "Donut"
            | ChartKind.Histogram -> "Histogram"
            | ChartKind.BoxPlot -> "BoxPlot"
            | ChartKind.RangeBar -> "RangeBar"
            | ChartKind.Treemap -> "Treemap"
            | ChartKind.Sankey -> "Sankey"
            | ChartKind.Choropleth -> "Choropleth"
            | ChartKind.Fan -> "Fan"
            | ChartKind.NestedFunnel -> "NestedFunnel"
            | ChartKind.Dumbbell -> "Dumbbell"
            | ChartKind.Waterfall -> "Waterfall"
            | ChartKind.Slope -> "Slope"
            | ChartKind.CorrespondenceMap -> "CorrespondenceMap"

        // FUARAN168 — an empty YFields derives its series from a Query's rows
        // (Phase 2568) and is admitted over nothing else.
        (match ChartColumns.isDerived spec, spec.Source with
         | true, Binding.Query _
         | false, _ -> ()
         | true, other -> defects.Add(PreEmitDefect.ChartSeriesUnnamed(nodeIdStr, bindingCaseName other)))

        // FUARAN088 — pie needs exactly one series (the 638 lowering
        // refuses multi-series geometry rather than truncating). A derived list
        // (an empty YFields, Phase 2568) is counted only when the rows arrive,
        // so it is not judged here: the lowering refuses a pie it derives
        // other than one series for.
        (match spec.Kind with
         | ChartKind.Pie
         | ChartKind.Donut when spec.YFields.Length > 1 ->
             defects.Add(PreEmitDefect.ChartPieSeriesShape(nodeIdStr, spec.YFields.Length))
         | _ -> ())

        // FUARAN169 — a declared scale is read by the kinds that fill by value: a Heatmap
        // (Phase 2655) and a Choropleth (Phase 3131).
        (match spec.Kind, spec.Scale with
         | (ChartKind.Heatmap | ChartKind.Choropleth), _
         | _, None -> ()
         | _, Some _ -> defects.Add(PreEmitDefect.ChartScaleMeaningless(nodeIdStr, kindName)))

        // FUARAN170 — a heatmap names its row field and its value field, in that
        // order (Phase 2655). An EMPTY list is FUARAN168's or a Query's, judged
        // above, never a heatmap grid.
        (match spec.Kind with
         | ChartKind.Heatmap when spec.Series.IsNone && spec.YFields.Length <> 2 ->
             defects.Add(PreEmitDefect.ChartHeatmapFieldShape(nodeIdStr, spec.YFields.Length))
         | _ -> ())

        // FUARAN172 — a mark channel on a kind that does not read it (Phase
        // 2654, D39). Each channel names the kinds that read it, so the
        // repair hint can say where it belongs.
        let channelOn (channel: string) (declared: bool) (accepts: ChartKind list) (acceptsText: string) =
            if declared && not (List.contains spec.Kind accepts) then
                defects.Add(PreEmitDefect.ChartChannelKindUnsupported(nodeIdStr, channel, kindName, acceptsText))

        let referenceXDeclared =
            spec.Annotations
            |> Option.defaultValue []
            |> List.exists (fun a ->
                match a with
                | ChartAnnotation.ReferenceLineX _ -> true
                | _ -> false)

        channelOn
            "interval"
            spec.Interval.IsSome
            [ ChartKind.Bar
              ChartKind.Line
              ChartKind.Area
              ChartKind.Scatter
              ChartKind.Dumbbell
              ChartKind.Slope ]
            "Bar, Line, Area, Scatter, Dumbbell and Slope"

        channelOn "sizeField" spec.SizeField.IsSome [ ChartKind.Scatter ] "Scatter"

        channelOn
            "pathField"
            spec.PathField.IsSome
            [ ChartKind.Scatter; ChartKind.CorrespondenceMap ]
            "Scatter and CorrespondenceMap"

        channelOn
            "a ReferenceLineX annotation"
            // The kinds `ChartMarks` reads take no annotation, which `marksShape` says once.
            (referenceXDeclared && not (ChartMarks.isOne spec.Kind))
            [ ChartKind.Scatter; ChartKind.Histogram ]
            "Scatter and Histogram"

        channelOn
            "sortBy"
            spec.SortBy.IsSome
            [ ChartKind.Bar
              ChartKind.Line
              ChartKind.Area
              ChartKind.Pie
              ChartKind.Donut
              ChartKind.BoxPlot
              ChartKind.RangeBar
              ChartKind.Fan
              ChartKind.Dumbbell
              ChartKind.Slope ]
            "Bar, Line, Area, Pie, Donut, BoxPlot, RangeBar, Fan, Dumbbell and Slope"

        // Phase 2843 (D86) — the LAYOUT members ride the same refusal: a
        // horizontal frame is a Bar's, and a facet grid shares a value and a
        // category scale, which a Pie and a Heatmap do not draw.
        channelOn
            "a Horizontal orientation"
            (spec.Orientation = Orientation.Horizontal)
            [ ChartKind.Bar; ChartKind.BoxPlot; ChartKind.RangeBar; ChartKind.Dumbbell ]
            "Bar, BoxPlot, RangeBar and Dumbbell"

        channelOn
            "facetField"
            spec.FacetField.IsSome
            [ ChartKind.Bar; ChartKind.Line; ChartKind.Area; ChartKind.Scatter ]
            "Bar, Line, Area and Scatter"

        // Phase 3126 (D90) — `series` and what reads it are a Cartesian chart's
        // over one category axis; a pie, a scatter and a heatmap own their frame.
        let cartesian = [ ChartKind.Bar; ChartKind.Line; ChartKind.Area ]
        channelOn "series" spec.Series.IsSome cartesian "Bar, Line and Area"
        channelOn "normalized" spec.Normalized cartesian "Bar, Line and Area"
        channelOn "y2Title" spec.Y2Title.IsSome cartesian "Bar, Line and Area"
        channelOn "y2Format" spec.Y2Format.IsSome cartesian "Bar, Line and Area"
        channelOn "y2Scale" spec.Y2Scale.IsSome cartesian "Bar, Line and Area"

        channelOn
            "yScale"
            spec.YScale.IsSome
            (ChartKind.Scatter
             :: ChartKind.BoxPlot
             :: ChartKind.RangeBar
             :: ChartKind.Dumbbell
             :: ChartKind.Slope
             :: cartesian)
            "Bar, Line, Area, Scatter, BoxPlot, RangeBar, Dumbbell and Slope"

        channelOn "innerRadius" spec.InnerRadius.IsSome [ ChartKind.Donut ] "Donut"
        channelOn "centreLabel" spec.CentreLabel.IsSome [ ChartKind.Donut; ChartKind.Fan ] "Donut and Fan"
        channelOn "binEndField" spec.BinEndField.IsSome [ ChartKind.Histogram ] "Histogram"
        channelOn "outlierField" spec.OutlierField.IsSome [ ChartKind.BoxPlot ] "BoxPlot"
        channelOn "groupField" spec.GroupField.IsSome [ ChartKind.Treemap ] "Treemap"
        channelOn "regions" (not spec.Regions.IsEmpty) [ ChartKind.Choropleth ] "Choropleth"

        channelOn
            "series2"
            spec.Series2.IsSome
            [ ChartKind.Fan; ChartKind.NestedFunnel; ChartKind.Dumbbell; ChartKind.Slope ]
            "Fan, NestedFunnel, Dumbbell and Slope"

        channelOn "stages" spec.Stages.IsSome [ ChartKind.NestedFunnel ] "NestedFunnel"
        channelOn "funnelBase" spec.FunnelBase.IsSome [ ChartKind.NestedFunnel ] "NestedFunnel"
        channelOn "steps" spec.Steps.IsSome [ ChartKind.Waterfall ] "Waterfall"
        channelOn "moverThreshold" spec.MoverThreshold.IsSome [ ChartKind.Slope ] "Slope"
        channelOn "rowField" spec.RowField.IsSome [ ChartKind.CorrespondenceMap ] "CorrespondenceMap"
        channelOn "columnField" spec.ColumnField.IsSome [ ChartKind.CorrespondenceMap ] "CorrespondenceMap"
        channelOn "inertia" spec.Inertia.IsSome [ ChartKind.CorrespondenceMap ] "CorrespondenceMap"

        // Phase 3127 (D91) — what a LINE is drawn by: refused where no mark is one.
        let onLines (channel: string) (at: string) (declared: bool) (reads: bool) (accepts: string) =
            if declared && not reads then
                defects.Add(PreEmitDefect.ChartChannelKindUnsupported(nodeIdStr, channel, kindName, accepts))
                locateLast ctx at

        let lines = ChartColumns.drawsLines spec
        onLines "curve" "curve" spec.Curve.IsSome lines "Line and Area series"
        onLines "markers" "markers" spec.Markers lines "Line and Area series"

        onLines
            "legendPosition 'EndsWithSeries'"
            "legendPosition"
            (spec.LegendPosition = Some ChartLegendPosition.EndsWithSeries)
            (ChartColumns.onlyLines spec && spec.FacetField.IsNone)
            "a chart of one panel whose every series is a line or an area"

        // FUARAN207 — what a horizontal Bar's transposed frame does not draw.
        (match spec.Kind, spec.Orientation with
         | ChartKind.Bar, Orientation.Horizontal ->
             let annotations = spec.Annotations |> Option.defaultValue []

             let has (pick: ChartAnnotation -> bool) = annotations |> List.exists pick

             if
                 has (fun a ->
                     match a with
                     | ChartAnnotation.EventMarker _ -> true
                     | _ -> false)
             then
                 defects.Add(PreEmitDefect.ChartHorizontalUnsupported(nodeIdStr, "an EventMarker annotation"))

             if
                 has (fun a ->
                     match a with
                     | ChartAnnotation.RangeBand _ -> true
                     | _ -> false)
             then
                 defects.Add(PreEmitDefect.ChartHorizontalUnsupported(nodeIdStr, "a RangeBand annotation"))

             if temporalX then
                 defects.Add(PreEmitDefect.ChartHorizontalUnsupported(nodeIdStr, "a temporal x axis"))

             // Phase 3126 (D90) — a transposed frame draws bars from one value
             // axis: a line or an area through a ranked list joins rows that have
             // no order, and a second value axis would have no side to stand on.
             for s in spec.Series |> Option.defaultValue [] do
                 (match ChartColumns.seriesKind spec.Kind s with
                  | ChartSeriesKind.Bar -> ()
                  | ChartSeriesKind.Line ->
                      defects.Add(
                          PreEmitDefect.ChartHorizontalUnsupported(nodeIdStr, sprintf "the line series '%s'" s.Field)
                      )
                  | ChartSeriesKind.Area ->
                      defects.Add(
                          PreEmitDefect.ChartHorizontalUnsupported(nodeIdStr, sprintf "the area series '%s'" s.Field)
                      ))

                 if ChartColumns.isSecondary s then
                     defects.Add(
                         PreEmitDefect.ChartHorizontalUnsupported(
                             nodeIdStr,
                             sprintf "the right-axis series '%s'" s.Field
                         )
                     )
         | _ -> ())

        seriesShape ctx n.Id kindName spec
        stateKeys ctx n.Id kindName spec
        handles ctx n.Id spec
        valueScales ctx n.Id spec

        (match spec.Kind with
         | ChartKind.Histogram -> histogramShape ctx n.Id spec
         | ChartKind.Donut -> donutShape ctx n.Id spec
         | kind when ChartMarks.isOne kind -> marksShape ctx n.Id kindName spec
         | _ -> ())

        // FUARAN173 — an interval belongs to exactly one series.
        (match spec.Interval with
         | Some _ when spec.Series.IsNone && spec.YFields.Length <> 1 ->
             defects.Add(PreEmitDefect.ChartIntervalSeriesShape(nodeIdStr, spec.YFields.Length))
         | _ -> ())

        // FUARAN174 — a temporal axis orders its rows by date already.
        if spec.SortBy.IsSome && temporalX then
            defects.Add(PreEmitDefect.ChartSortByTemporal nodeIdStr)

        // FUARAN089 — Stacked is dead intent outside Bar/Area.
        let stacks =
            spec.Series
            |> Option.defaultValue []
            |> List.exists (ChartColumns.isStacked spec)

        (match spec.Kind with
         | ChartKind.Line
         | ChartKind.Scatter
         | ChartKind.Pie
         | ChartKind.Donut
         | ChartKind.Histogram
         | ChartKind.BoxPlot
         | ChartKind.RangeBar
         | ChartKind.Treemap
         | ChartKind.Sankey
         | ChartKind.Choropleth
         | ChartKind.Fan
         | ChartKind.NestedFunnel
         | ChartKind.Dumbbell
         | ChartKind.Waterfall
         | ChartKind.Slope
         | ChartKind.CorrespondenceMap when spec.Stacked && not stacks ->
             defects.Add(PreEmitDefect.ChartStackedMeaningless(nodeIdStr, kindName))
         | _ -> ())

        // FUARAN137 — a non-finite annotation
        // value, read off the SPEC's own literal rather than off the data,
        // which is why it needs no schema window and is total over every
        // source shape.
        //
        // The ordinal in each subject is per CASE, matching the `<n>` in the
        // mark id, so the finding names the mark the picture would have
        // drawn. It is counted over ALL of the case's annotations rather
        // than over the surviving ones: a non-finite value is a defect to
        // repair, not a member to renumber around, and a fix must not
        // silently move its neighbours' identities.
        let referenceValues =
            spec.Annotations
            |> Option.defaultValue []
            |> List.choose (fun a ->
                match a with
                | ChartAnnotation.ReferenceLine(v, _) -> Some v
                | _ -> None)

        /// The band arm's ENDS, each with its own subject, so a pair with
        /// one bad end names that end. Phase 1492's argument for prose
        /// subjects in one line: `range band 0 (to)` is a repair
        /// instruction where a bare `0` is a riddle.
        let bandValues =
            spec.Annotations
            |> Option.defaultValue []
            |> List.choose (fun a ->
                match a with
                | ChartAnnotation.RangeBand(range, _) -> Some range
                | _ -> None)
            |> List.mapi (fun i range ->
                match range with
                | ChartAnnotationRange.ValueRange(f, t) ->
                    [ sprintf "range band %d (from)" i, f; sprintf "range band %d (to)" i, t ]
                | _ -> [])
            |> List.concat

        let nonFiniteSpelling (v: float) : string option =
            if System.Double.IsNaN v then
                Some "NaN"
            elif System.Double.IsPositiveInfinity v then
                Some "Infinity"
            elif System.Double.IsNegativeInfinity v then
                Some "-Infinity"
            else
                Option.None

        // Phase 2654 — the x reference lines, numbered per case like the
        // value-axis lines, on the same finite rule.
        let referenceXValues =
            spec.Annotations
            |> Option.defaultValue []
            |> List.choose (fun a ->
                match a with
                | ChartAnnotation.ReferenceLineX(v, _) -> Some v
                | _ -> None)

        (referenceValues |> List.mapi (fun i v -> sprintf "reference line %d" i, v))
        @ bandValues
        @ (referenceXValues |> List.mapi (fun i v -> sprintf "x reference line %d" i, v))
        |> List.iter (fun (subject, v) ->
            match nonFiniteSpelling v with
            | Some spelling -> defects.Add(PreEmitDefect.ChartAnnotationNonFinite(nodeIdStr, subject, spelling))
            | Option.None -> ())

        // FUARAN138/139/140 — the event marker's X ADDRESS,
        // §4l rule 1's declared-not-sniffed posture made a refusal.
        //
        // PIE IS SILENT, matching the lowering, which neutralises the whole
        // annotation family there (Phase 1490's treatment, itself Phase
        // 882's for `xScale`): the polar arm HAS no x axis, so there is no
        // axis form for an address to match or mismatch, and a code that
        // fired on one would be reporting the absence of a space rather than
        // a defect in the document.
        (match spec.Kind with
         | ChartKind.Pie
         | ChartKind.Donut -> ()
         // Phase 3130 (D95): refused whole, by `marksShape`.
         | kind when ChartMarks.isOne kind -> ()
         | _ ->
             // The x is a BAND axis on exactly the arms the lowering draws
             // bands on: not Scatter, whose x is a
             // continuous numeric measure, and not a temporal declaration,
             // whose x is a continuous calendar. The two forms are named for
             // the reader here rather than derived at each use, because the
             // message quotes them.
             let bandX =
                 not temporalX
                 && (match spec.Kind with
                     | ChartKind.Scatter
                     | ChartKind.Histogram -> false
                     | _ -> true)

             let axisForm =
                 if temporalX then "temporal"
                 elif bandX then "band (category)"
                 else "continuous numeric"

             /// The x labels the lowering will draw, when — and ONLY when —
             /// the rows are literally in the tree. `Binding.Static(Some …)`
             /// is the closed window; a `Ref`, a `Query` or a pipeline is an
             /// open one and the grounding stands down rather than guessing
             /// (the FUARAN086 posture). The projection is
             /// `HostPrelude.RowProjection`, which is the SAME function the
             /// lowering labels bands with — a second one would refuse keys
             /// the picture goes on to draw.
             let staticKeys: string list option =
                 match spec.Source with
                 | Binding.Static(Some rows) ->
                     Some(
                         rows
                         |> Seq.map (fun r -> HostPrelude.RowProjection.string_ r spec.XField)
                         |> List.ofSeq
                     )
                 | _ -> Option.None

             /// How many rows carry a category key — `None` when the window
             /// is open, which is the case the rules stand down on.
             let occurrencesOf (key: string) : int option =
                 staticKeys
                 |> Option.map (fun keys -> keys |> List.filter (fun k -> k = key) |> List.length)

             /// One x address, grounded and form-checked. Phase 1492 lifted
             /// this out of the marker's own loop so the RANGE BAND's two
             /// ends go through the identical rule: an address is an address,
             /// and a second copy of three refusals is how two of them end up
             /// disagreeing about what "grounded" means.
             let checkAddress (subject: string) (at: ChartAnnotationX) : unit =
                 match at with
                 | ChartAnnotationX.Category key ->
                     if not bandX then
                         defects.Add(
                             PreEmitDefect.ChartAnnotationAxisMismatch(nodeIdStr, subject, "category", axisForm)
                         )
                     else
                         match occurrencesOf key with
                         | Option.None -> ()
                         | Some hits ->
                             if hits <> 1 then
                                 defects.Add(PreEmitDefect.ChartAnnotationKeyUngrounded(nodeIdStr, subject, key, hits))
                 | ChartAnnotationX.Date iso ->
                     // Both facts are reported when both hold: a date that
                     // does not parse AND sits under a band axis has two
                     // separate repairs, and naming one would leave the
                     // author fixing it twice.
                     if not (placeable iso) then
                         defects.Add(PreEmitDefect.ChartAnnotationDateUnparseable(nodeIdStr, subject, iso))

                     if not temporalX then
                         defects.Add(PreEmitDefect.ChartAnnotationAxisMismatch(nodeIdStr, subject, "date", axisForm))

             // Phase 2654 — an x reference line is a NUMERIC x address, so on a
             // Scatter whose x is temporal it is the same mismatch (FUARAN139):
             // a date there is `EventMarker`'s address. Off Scatter it is
             // FUARAN172's, judged above.
             (match spec.Kind with
              | ChartKind.Scatter when temporalX ->
                  spec.Annotations
                  |> Option.defaultValue []
                  |> List.choose (fun a ->
                      match a with
                      | ChartAnnotation.ReferenceLineX _ -> Some()
                      | _ -> Option.None)
                  |> List.iteri (fun i () ->
                      defects.Add(
                          PreEmitDefect.ChartAnnotationAxisMismatch(
                              nodeIdStr,
                              sprintf "x reference line %d" i,
                              "numeric",
                              axisForm
                          )
                      ))
              | _ -> ())

             // FUARAN141 — the band pair's ORDER, decided on the
             // axis each pair addresses.
             //
             // A CATEGORY pair is ordered by the ROWS, so it is decided here
             // and only under the closed static window; a DATE pair is
             // ordered by the calendar and a VALUE pair by arithmetic, so
             // both of those are also decided at the wire boundary and this
             // is the authoring path's half of the two-populations argument
             // FUARAN137 makes.
             //
             // AN UNGROUNDED END RAISES NO ORDERING FINDING. `checkAddress`
             // has already said the key names no band, and an interval with
             // one end nowhere has no order to be wrong about — reporting
             // both would be two findings for one repair.
             let outOfOrder (a: ChartAnnotationX) (b: ChartAnnotationX) : bool =
                 match a, b with
                 | ChartAnnotationX.Category ka, ChartAnnotationX.Category kb when bandX ->
                     match staticKeys, occurrencesOf ka, occurrencesOf kb with
                     | Some keys, Some 1, Some 1 ->
                         match
                             keys |> List.tryFindIndex (fun k -> k = ka), keys |> List.tryFindIndex (fun k -> k = kb)
                         with
                         | Some x, Some y -> x > y
                         | _ -> false
                     | _ -> false
                 | ChartAnnotationX.Date ia, ChartAnnotationX.Date ib when temporalX ->
                     // `(y, m, d)` tuples compare exactly as the days they
                     // name, so the order is decided without a day-number
                     // conversion the validator would otherwise have to own
                     // a second copy of.
                     match placeOf ia, placeOf ib with
                     | Some pa, Some pb -> pa > pb
                     | _ -> false
                 | _ -> false

             let addressText (at: ChartAnnotationX) : string =
                 match at with
                 | ChartAnnotationX.Category key -> key
                 | ChartAnnotationX.Date iso -> iso

             spec.Annotations
             |> Option.defaultValue []
             |> List.choose (fun a ->
                 match a with
                 | ChartAnnotation.RangeBand(range, _) -> Some range
                 | _ -> Option.None)
             |> List.iteri (fun i range ->
                 match range with
                 | ChartAnnotationRange.ValueRange(f, t) ->
                     if f > t then
                         defects.Add(
                             PreEmitDefect.ChartAnnotationRangeUnordered(
                                 nodeIdStr,
                                 sprintf "range band %d" i,
                                 sprintf "%g" f,
                                 sprintf "%g" t
                             )
                         )
                 | ChartAnnotationRange.XRange(a, b) ->
                     checkAddress (sprintf "range band %d (from)" i) a
                     checkAddress (sprintf "range band %d (to)" i) b

                     if outOfOrder a b then
                         defects.Add(
                             PreEmitDefect.ChartAnnotationRangeUnordered(
                                 nodeIdStr,
                                 sprintf "range band %d" i,
                                 addressText a,
                                 addressText b
                             )
                         ))

             spec.Annotations
             |> Option.defaultValue []
             |> List.choose (fun a ->
                 match a with
                 | ChartAnnotation.EventMarker(at, _) -> Some at
                 | _ -> Option.None)
             |> List.iteri (fun i at -> checkAddress (sprintf "event marker %d" i) at))

        // FUARAN086/087 — grounding over the schema the source PRODUCES
        //, which since `Fuaran.Compute.DataFrame` 0.18.0 shipped
        // `SchemaWalk` is the whole pipeline rather than the empty one. The
        // grid rule below shares the window and the helper: refuse under a
        // CLOSED walk, stand down under an open one.
        //
        // The walk separates two facts the hand-derivation could not: whether
        // a column EXISTS (`has`) and whether its type is DECIDABLE
        // (`typeOf`). A `Derive`d column the typer cannot decide exists with a
        // data-dependent type (a decided one is typed, Fuaran.Compute 0.37.0), so
        // it grounds FUARAN086 and is silent for FUARAN087/097 — reporting a
        // type mismatch about a type nobody can name would be a guess, and the
        // walk declines to guess precisely so this rule need not either.
        // As at the grid rule below: the pair comes off the
        // shared walk's site enumeration, not a re-match of `spec.Source`.
        (match producedSchemaOf nodeIdStr with
         | Some produced ->
             if SchemaWalk.isClosed produced then
                 // The produced set, read once and carried on every finding —
                 // the same shape the grid rule takes, so the two twins say
                 // the same thing about the same walk.
                 let schemaColumns = SchemaWalk.names produced

                 let colType (name: string) : ColumnType option = SchemaWalk.typeOf name produced

                 // A decimal column plots (Phase 2006): the lowering reads it as the
                 // nearest double at its one screen-coordinate conversion. A 64-bit
                 // integer does not: it is never read through a float unless a pipeline
                 // casts it, so a chart reads it only after a cast.
                 let numeric (t: ColumnType) : bool =
                     match t with
                     | ColumnType.IntType
                     | ColumnType.FloatType
                     | ColumnType.DecimalType
                     | ColumnType.BoolType -> true
                     | ColumnType.Int64Type -> false
                     | _ -> false

                 // FUARAN097 — a temporal x-axis is a DECLARATION,
                 // and this is where the language grounds it. `date` and
                 // `timestamp` are both honoured (a timestamp's time-of-day is
                 // discarded by the lowering, which is a documented narrowing,
                 // not a mismatch); anything else cannot parse as a date, so
                 // every row's x would read as the epoch.
                 let dated (t: ColumnType) : bool =
                     match t with
                     | ColumnType.DateType
                     | ColumnType.TimestampType _ -> true
                     | ColumnType.Int64Type -> false
                     | _ -> false

                 if not (SchemaWalk.has spec.XField produced) then
                     defects.Add(PreEmitDefect.ChartFieldUngrounded(nodeIdStr, spec.XField, schemaColumns))
                     locateLast ctx "xField"
                 else
                     match colType spec.XField with
                     // Present, type data-dependent (an undecided `Derive`): the
                     // field is grounded and nothing typed can be said.
                     | None -> ()
                     | Some t ->
                         if temporalX && not (dated t) then
                             defects.Add(PreEmitDefect.ChartTemporalXNotDate(nodeIdStr, spec.XField, ColumnType.tag t))
                             locateLast ctx "xField"

                         // FUARAN087's x arm is NARROWED by a temporal declaration:
                         // a temporal Scatter reads its x as dates, so a date
                         // column there is correct rather than "not numeric", and
                         // FUARAN097 above is the rule that governs it. Without the
                         // narrowing a correctly-authored time-series scatter would
                         // raise a mismatch about the very column it declared.
                         // A histogram's x is where each bin starts, a number whatever
                         // the chart declares its x to mean (Phase 3127).
                         let numericX =
                             match spec.Kind with
                             | ChartKind.Histogram
                             | ChartKind.CorrespondenceMap -> true
                             | ChartKind.Scatter -> not temporalX
                             | _ -> false

                         if numericX && not (numeric t) then
                             defects.Add(PreEmitDefect.ChartFieldTypeMismatch(nodeIdStr, spec.XField, ColumnType.tag t))
                             locateLast ctx "xField"

                 let seriesAt (i: int) =
                     if spec.Series.IsSome then
                         sprintf "series[%d].field" i
                     else
                         sprintf "yFields[%d]" i

                 ChartColumns.series spec
                 |> List.iteri (fun i yf ->
                     if not (SchemaWalk.has yf produced) then
                         defects.Add(PreEmitDefect.ChartFieldUngrounded(nodeIdStr, yf, schemaColumns))
                         locateLast ctx (seriesAt i)
                     // A range bar's ends on an axis of dates are dates (Phase 3130, D95).
                     elif ChartMarks.onTime spec then
                         match colType yf with
                         | Some t when not (dated t) ->
                             defects.Add(
                                 PreEmitDefect.ChartMarkShape(
                                     nodeIdStr,
                                     sprintf
                                         "reads '%s' as dates, and that column holds %s; name a date column, or drop yScale"
                                         yf
                                         (ColumnType.tag t)
                                 )
                             )

                             locateLast ctx (seriesAt i)
                         | _ -> ()
                     // On a Heatmap, yFields[0] is the categorical row field (FUARAN170) and only
                     // yFields[1] is the numeric value field, so FUARAN087 exempts yFields[0] while
                     // FUARAN086 above still grounds it against the closed schema. A Sankey's
                     // yFields[0] is where a flow goes, a name too (Phase 3130).
                     elif not ((spec.Kind = ChartKind.Heatmap || spec.Kind = ChartKind.Sankey) && i = 0) then
                         match colType yf with
                         | Some t when not (numeric t) ->
                             defects.Add(PreEmitDefect.ChartFieldTypeMismatch(nodeIdStr, yf, ColumnType.tag t))
                             locateLast ctx (seriesAt i)
                         | _ -> ())

                 // Phase 2809 (D38) — the withheld flag column is grounded like
                 // every other chart field (FUARAN086), and a decidable type that
                 // is not boolean can never withhold anything (FUARAN171).
                 (match spec.WithheldField with
                  | None -> ()
                  | Some wf when not (SchemaWalk.has wf produced) ->
                      defects.Add(PreEmitDefect.ChartFieldUngrounded(nodeIdStr, wf, schemaColumns))
                      locateLast ctx "withheldField"
                  | Some wf ->
                      match colType wf with
                      | Some ColumnType.BoolType
                      | None -> ()
                      | Some t ->
                          defects.Add(PreEmitDefect.ChartWithheldFieldNotBoolean(nodeIdStr, wf, ColumnType.tag t))
                          locateLast ctx "withheldField")

                 // Phase 2654 (D39) — every column another member names is
                 // grounded like the series (FUARAN086). One read as a NUMBER (an
                 // interval's end, the size, the sort key, the path order) is
                 // judged for type too (FUARAN087); a facet or a fact is read as
                 // text, so any type is admitted.
                 for channel in ChartColumns.channels spec do
                     if not (SchemaWalk.has channel.Column produced) then
                         defects.Add(PreEmitDefect.ChartFieldUngrounded(nodeIdStr, channel.Column, schemaColumns))
                         locateLast ctx channel.At
                     else
                         match colType channel.Column with
                         | Some t when channel.Numeric && not (numeric t) ->
                             defects.Add(
                                 PreEmitDefect.ChartFieldTypeMismatch(nodeIdStr, channel.Column, ColumnType.tag t)
                             )

                             locateLast ctx channel.At
                         | _ -> ()
         | _ -> ())

/// Media, embeds, trees and links: the content kinds that carry their own rules.
module private ContentRules =

    // FUARAN108: a media transport with no accessible name.
    //
    // Only a LITERAL is judged. A `Bound` or `I18n` label resolves at render
    // time from data this walk cannot see, so calling it empty would be a
    // guess — the same restraint FUARAN092 shows for a bound `href` two arms
    // below. What is left is the case that is decidable and is also the case
    // that actually happens: `Defaults.media` carries the empty literal so
    // the record can be constructed, and an author who fills `Src` and
    // forgets `Label` ships exactly this.
    //
    // Whitespace counts as empty. A label of `" "` is not a name a listener
    // can act on, and admitting it would make the rule trivially evadable by
    // a space — which is worse than not having the rule, because the
    // document would then carry a green gate saying it had been checked.
    let media (ctx: WalkContext) (n: Node<'Msg>) (spec: MediaSpec) : unit =
        let defects = ctx.Defects

        match spec.Label with
        | TextSource.Literal s when s.Trim() = "" -> defects.Add(PreEmitDefect.MediaWithoutLabel n.Id)
        | _ -> ()

        // FUARAN113: the same judgement, per track. Reported
        // INDEPENDENTLY of FUARAN108 rather than short-circuiting on it - a
        // node can carry both defects, and a walk that reported only the
        // node-level one would send an author back for a second pass after
        // fixing it.
        spec.Tracks
        |> List.iteri (fun i t ->
            match t.Label with
            | TextSource.Literal s when s.Trim() = "" -> defects.Add(PreEmitDefect.TrackWithoutLabel(n.Id, i))
            | _ -> ())

    // FUARAN115 / FUARAN116: the embed's two rules, reported
    // independently of each other for FUARAN113's reason — a node can carry
    // both, and a walk that stopped at the first would send an author back
    // for a second pass. Whitespace counts as empty on FUARAN108's argument:
    // a title of `" "` is not a name a reader can act on, and admitting it
    // would make the rule evadable by a space, which is worse than not
    // having it because the document would then carry a green gate.
    let embed (ctx: WalkContext) (n: Node<'Msg>) (spec: EmbedSpec) : unit =
        let defects = ctx.Defects

        match spec.Title with
        | TextSource.Literal s when s.Trim() = "" -> defects.Add(PreEmitDefect.EmbedWithoutTitle n.Id)
        | _ -> ()

        match spec.Src, spec.SrcDoc with
        | None, None -> defects.Add(PreEmitDefect.EmbedSourceShape(n.Id, "neither 'src' nor 'srcDoc' is set"))
        | Some _, Some _ -> defects.Add(PreEmitDefect.EmbedSourceShape(n.Id, "both 'src' and 'srcDoc' are set"))
        | _ -> ()

        match spec.SrcDoc with
        | Some rawHtml ->
            if not (List.isEmpty spec.Permissions) then
                defects.Add(PreEmitDefect.EmbedInlinePermissionsDisallowed n.Id)

            match EmissionGrammar.findSrcDocUnsafeReason rawHtml with
            | Some reason -> defects.Add(PreEmitDefect.EmbedUnsafeSrcDoc(n.Id, reason))
            | None -> ()
        | None ->
            if
                List.contains EmbedPermission.AllowScripts spec.Permissions
                && List.contains EmbedPermission.AllowSameOrigin spec.Permissions
            then
                defects.Add(PreEmitDefect.EmbedSandboxWeakened n.Id)

    // FUARAN126 / FUARAN127: the tree's two rules, reported
    // independently of each other for FUARAN113's reason — a tree can carry
    // both, and a walk that stopped at the first would send an author back
    // for a second pass.
    //
    // Both walk the WHOLE hierarchy, not just the top level. Duplicate ids
    // are judged across every level rather than per sibling group, because
    // the State keys they name are flat: the expanded set is a set of ids
    // with no path in it, so two rows sharing a name at different depths are
    // exactly as ambiguous as two sharing it side by side.
    //
    // Both sets take the DEFAULT comparer, matching every other `seen` /
    // `reported` pair in this file. Naming `StringComparer.Ordinal`
    // explicitly says the same thing on .NET and does not compile under
    // Fable at all — this module is in the Fable-compiled tier, so the
    // explicit spelling would have made the whole client pipeline
    // unbuildable to state a default that already holds on both.
    let tree (ctx: WalkContext) (n: Node<'Msg>) (spec: TreeSpec<'Msg>) : unit =
        let defects = ctx.Defects
        let seen = System.Collections.Generic.HashSet<string>()

        let rec walkItems (items: TreeItem list) =
            for item in items do
                // One finding at each row after the first that repeats an id
                // (WIRE_FORMAT §27.8.2's rule for every repetition): the count
                // of findings is the count of rows to change.
                if not (seen.Add item.Id) then
                    defects.Add(PreEmitDefect.TreeItemIdDuplicated(n.Id, item.Id))

                match item.Label with
                | TextSource.Literal s when s.Trim() = "" ->
                    defects.Add(PreEmitDefect.TreeItemWithoutLabel(n.Id, item.Id))
                | _ -> ()

                walkItems item.Children

        walkItems spec.Items

    // FUARAN092: email protection declared over an href that
    // is statically known not to be a mailto:. Bound hrefs (Query / State
    // / …) resolve at runtime and are not judged here.
    let link (ctx: WalkContext) (n: Node<'Msg>) (spec: LinkSpec) : unit =
        let defects = ctx.Defects

        match spec.Protection, spec.Href with
        | Some LinkProtection.Email, Binding.Static(Some href) when
            not (href.StartsWith("mailto:", System.StringComparison.Ordinal))
            ->
            defects.Add(PreEmitDefect.ProtectedNonMailtoLink n.Id)
        | Some LinkProtection.Email, Binding.Static None -> defects.Add(PreEmitDefect.ProtectedNonMailtoLink n.Id)
        | _ -> ()

    // Phase 3076 — `DrawingSpec.Manipulation` pre-emit invariants (FUARAN184–FUARAN189).
    let drawing (ctx: WalkContext) (n: Node<'Msg>) (spec: DrawingSpec) : unit =
        let isFinite (v: float) =
            not (System.Double.IsNaN v) && not (System.Double.IsInfinity v)

        let defects = ctx.Defects

        // Phase 3126 (D90) — FUARAN211, once per distinct problem: a drawing whose
        // shapes share one bad dash has one thing to repair.
        drawingStyles spec
        |> List.choose (_.StrokeDash >> Option.bind EmissionGrammar.strokeDashProblem)
        |> List.distinct
        |> List.iter (fun problem -> defects.Add(PreEmitDefect.DrawingStrokeDashInvalid(n.Id, problem)))

        let vb = spec.ViewBox

        let isViewBoxDegenerate =
            not (isFinite vb.MinX)
            || not (isFinite vb.MinY)
            || not (isFinite vb.Width)
            || not (isFinite vb.Height)
            || vb.Width <= 0.0
            || vb.Height <= 0.0

        let manipSeenKeys =
            System.Collections.Generic.Dictionary<string, ResizeArray<string>>()

        match spec.Manipulation with
        | None -> ()
        | Some m ->
            if isViewBoxDegenerate then
                defects.Add(PreEmitDefect.DrawingManipulationViewBoxDegenerate(n.Id, vb.Width, vb.Height))

            let channels =
                [ "x", m.X; "y", m.Y; "panX", m.PanX; "panY", m.PanY; "zoom", m.Zoom ]
                |> List.choose (fun (name, opt) -> opt |> Option.map (fun b -> name, b))

            if List.isEmpty channels then
                defects.Add(PreEmitDefect.DrawingManipulationEmpty n.Id)
            else
                for (channel, b) in channels do
                    let key = b.StateKey

                    if System.String.IsNullOrWhiteSpace key then
                        defects.Add(
                            PreEmitDefect.DrawingManipulationStateKeyInvalid(
                                n.Id,
                                channel,
                                key,
                                "stateKey must be non-empty"
                            )
                        )
                    elif StateKeyPolicy.isHostReserved key then
                        defects.Add(
                            PreEmitDefect.DrawingManipulationStateKeyInvalid(
                                n.Id,
                                channel,
                                key,
                                "stateKey must not start with 'host.'"
                            )
                        )
                    else
                        match manipSeenKeys.TryGetValue key with
                        | true, list -> list.Add channel
                        | false, _ ->
                            let list = ResizeArray<string>()
                            list.Add channel
                            manipSeenKeys[key] <- list

                    let isZoom = channel = "zoom"

                    let checkFiniteBound (fieldName: string) (v: float option) =
                        match v with
                        | Some x when not (isFinite x) ->
                            defects.Add(
                                PreEmitDefect.DrawingManipulationBoundsInvalid(
                                    n.Id,
                                    channel,
                                    sprintf "%s must be a finite number" fieldName
                                )
                            )

                            false
                        | _ -> true

                    let minFinite = checkFiniteBound "min" b.Min
                    let maxFinite = checkFiniteBound "max" b.Max
                    let initFinite = checkFiniteBound "initial" b.Initial

                    if isZoom then
                        let minPosOk =
                            match b.Min with
                            | Some lo when minFinite && lo <= 0.0 ->
                                defects.Add(
                                    PreEmitDefect.DrawingManipulationBoundsInvalid(
                                        n.Id,
                                        channel,
                                        sprintf "zoom min (%g) must be strictly positive" lo
                                    )
                                )

                                false
                            | _ -> true

                        let maxPosOk =
                            match b.Max with
                            | Some hi when maxFinite && hi <= 0.0 ->
                                defects.Add(
                                    PreEmitDefect.DrawingManipulationBoundsInvalid(
                                        n.Id,
                                        channel,
                                        sprintf "zoom max (%g) must be strictly positive" hi
                                    )
                                )

                                false
                            | _ -> true

                        if minFinite && maxFinite && minPosOk && maxPosOk then
                            let effMin = b.Min |> Option.defaultValue 0.25
                            let effMax = b.Max |> Option.defaultValue 4.0

                            if effMin > effMax then
                                defects.Add(
                                    PreEmitDefect.DrawingManipulationBoundsInvalid(
                                        n.Id,
                                        channel,
                                        sprintf "effective zoom bounds [%g, %g] have min > max" effMin effMax
                                    )
                                )
                            else
                                match b.Initial with
                                | Some init when initFinite && (init < effMin || init > effMax) ->
                                    defects.Add(
                                        PreEmitDefect.DrawingManipulationBoundsInvalid(
                                            n.Id,
                                            channel,
                                            sprintf
                                                "initial (%g) lies outside effective zoom bounds [%g, %g]"
                                                init
                                                effMin
                                                effMax
                                        )
                                    )
                                | _ -> ()
                    else
                        let orderOk =
                            match b.Min, b.Max with
                            | Some lo, Some hi when minFinite && maxFinite && lo > hi ->
                                defects.Add(
                                    PreEmitDefect.DrawingManipulationBoundsInvalid(
                                        n.Id,
                                        channel,
                                        sprintf "min (%g) is greater than max (%g)" lo hi
                                    )
                                )

                                false
                            | _ -> true

                        if orderOk && initFinite then
                            match b.Initial with
                            | Some init ->
                                let belowMin =
                                    match b.Min with
                                    | Some lo when minFinite && init < lo -> true
                                    | _ -> false

                                let aboveMax =
                                    match b.Max with
                                    | Some hi when maxFinite && init > hi -> true
                                    | _ -> false

                                if belowMin || aboveMax then
                                    defects.Add(
                                        PreEmitDefect.DrawingManipulationBoundsInvalid(
                                            n.Id,
                                            channel,
                                            sprintf "initial (%g) lies outside declared bounds" init
                                        )
                                    )
                            | None -> ()

                    match b.Sensitivity with
                    | Some s when not (isFinite s) ->
                        defects.Add(
                            PreEmitDefect.DrawingManipulationParamInvalid(
                                n.Id,
                                channel,
                                "sensitivity must be a finite non-zero number"
                            )
                        )
                    | Some s when s = 0.0 ->
                        defects.Add(
                            PreEmitDefect.DrawingManipulationParamInvalid(n.Id, channel, "sensitivity must be non-zero")
                        )
                    | _ -> ()

                    match b.Step with
                    | Some st when not (isFinite st) ->
                        defects.Add(
                            PreEmitDefect.DrawingManipulationParamInvalid(
                                n.Id,
                                channel,
                                "step must be a finite strictly positive number"
                            )
                        )
                    | Some st when st <= 0.0 ->
                        defects.Add(
                            PreEmitDefect.DrawingManipulationParamInvalid(
                                n.Id,
                                channel,
                                sprintf "step (%g) must be strictly positive" st
                            )
                        )
                    | _ -> ()

                for kv in manipSeenKeys do
                    if kv.Value.Count > 1 then
                        defects.Add(
                            PreEmitDefect.DrawingManipulationDuplicateStateKey(n.Id, kv.Key, List.ofSeq kv.Value)
                        )

        if not (List.isEmpty spec.Handles) then
            if isViewBoxDegenerate then
                defects.Add(PreEmitDefect.DrawingHandlesViewBoxDegenerate(n.Id, vb.Width, vb.Height))

            if spec.Handles.Length > Defaults.maxDrawingHandles then
                defects.Add(
                    PreEmitDefect.DrawingHandlesLimitExceeded(n.Id, spec.Handles.Length, Defaults.maxDrawingHandles)
                )

            let seenIds = System.Collections.Generic.HashSet<string>()

            let handleSeenKeys =
                System.Collections.Generic.Dictionary<string, ResizeArray<string>>()

            let recordHandleKey (idx: int) (h: DrawingHandle) (axisField: string) (keyOpt: string option) =
                match keyOpt with
                | None -> ()
                | Some k ->
                    if System.String.IsNullOrWhiteSpace k then
                        defects.Add(
                            PreEmitDefect.DrawingHandleStateKeyInvalid(
                                n.Id,
                                idx,
                                h.Id,
                                axisField,
                                k,
                                "stateKey must be non-empty"
                            )
                        )
                    elif StateKeyPolicy.isHostReserved k then
                        defects.Add(
                            PreEmitDefect.DrawingHandleStateKeyInvalid(
                                n.Id,
                                idx,
                                h.Id,
                                axisField,
                                k,
                                "stateKey must not start with 'host.'"
                            )
                        )
                    else
                        let owner = sprintf "handles[%d].%s" idx axisField

                        match handleSeenKeys.TryGetValue k with
                        | true, list -> list.Add owner
                        | false, _ ->
                            let list = ResizeArray<string>()
                            list.Add owner
                            handleSeenKeys[k] <- list

            let checkAxisBounds
                (idx: int)
                (h: DrawingHandle)
                (axisName: string)
                (coordOpt: float option)
                (boundsOpt: RangePair option)
                =
                let coordFinite =
                    match coordOpt with
                    | Some c when not (isFinite c) ->
                        defects.Add(
                            PreEmitDefect.DrawingHandleBoundsInvalid(
                                n.Id,
                                idx,
                                h.Id,
                                axisName,
                                sprintf "%s must be a finite number" axisName
                            )
                        )

                        false
                    | _ -> true

                match boundsOpt with
                | None -> ()
                | Some b ->
                    let minFinite = isFinite b.Min
                    let maxFinite = isFinite b.Max

                    if not minFinite || not maxFinite then
                        defects.Add(
                            PreEmitDefect.DrawingHandleBoundsInvalid(
                                n.Id,
                                idx,
                                h.Id,
                                axisName,
                                sprintf "%sBounds min and max must be finite numbers" axisName
                            )
                        )
                    elif b.Min > b.Max then
                        defects.Add(
                            PreEmitDefect.DrawingHandleBoundsInvalid(
                                n.Id,
                                idx,
                                h.Id,
                                axisName,
                                sprintf "%sBounds min (%g) is greater than max (%g)" axisName b.Min b.Max
                            )
                        )
                    else
                        match coordOpt with
                        | Some c when coordFinite && (c < b.Min || c > b.Max) ->
                            defects.Add(
                                PreEmitDefect.DrawingHandleBoundsInvalid(
                                    n.Id,
                                    idx,
                                    h.Id,
                                    axisName,
                                    sprintf "%s (%g) lies outside %sBounds [%g, %g]" axisName c axisName b.Min b.Max
                                )
                            )
                        | _ -> ()

            // Phase 3129 (D94) — a scale states two values and where they stand; anything
            // less has no inverse, and a drag along it would have no value.
            let checkScale (idx: int) (h: DrawingHandle) (axis: string) (scale: DrawingScale option) bounds =
                let detail =
                    match scale with
                    | None -> None
                    | Some s when not (DrawingScales.isInvertible s) ->
                        Some "it needs two different values, each of which it can place, at two different places"
                    | Some s when
                        bounds
                        |> Option.exists (fun (b: RangePair) -> not (DrawingScales.hasPlaceFor s.Kind b.Min))
                        ->
                        Some(sprintf "it has no place for the lower of its %sBounds" axis)
                    | Some _ -> None

                match detail with
                | Some detail -> defects.Add(PreEmitDefect.DrawingHandleScaleInvalid(n.Id, idx, h.Id, axis, detail))
                | None -> ()

            for idx, h in spec.Handles |> List.indexed do
                if System.String.IsNullOrWhiteSpace h.Id then
                    defects.Add(PreEmitDefect.DrawingHandleIdInvalid(n.Id, idx, h.Id, "handle id must be non-empty"))
                elif not (seenIds.Add h.Id) then
                    defects.Add(PreEmitDefect.DrawingHandleIdInvalid(n.Id, idx, h.Id, "duplicate handle id on drawing"))

                match h.Label with
                | TextSource.Literal s when System.String.IsNullOrWhiteSpace s ->
                    defects.Add(PreEmitDefect.DrawingHandleLabelEmpty(n.Id, idx, h.Id))
                | _ -> ()

                if h.XStateKey.IsNone && h.YStateKey.IsNone then
                    defects.Add(PreEmitDefect.DrawingHandleNoBoundAxis(n.Id, idx, h.Id))

                recordHandleKey idx h "xStateKey" h.XStateKey
                recordHandleKey idx h "yStateKey" h.YStateKey

                checkAxisBounds idx h "x" h.X h.XBounds
                checkAxisBounds idx h "y" h.Y h.YBounds
                checkScale idx h "x" h.XScale h.XBounds
                checkScale idx h "y" h.YScale h.YBounds

                match h.Step with
                | Some st when not (isFinite st) ->
                    defects.Add(
                        PreEmitDefect.DrawingHandleParamInvalid(
                            n.Id,
                            idx,
                            h.Id,
                            "step must be a finite strictly positive number"
                        )
                    )
                | Some st when st <= 0.0 ->
                    defects.Add(
                        PreEmitDefect.DrawingHandleParamInvalid(
                            n.Id,
                            idx,
                            h.Id,
                            sprintf "step (%g) must be strictly positive" st
                        )
                    )
                | _ -> ()

                match h.HitRadius with
                | Some r when not (isFinite r) ->
                    defects.Add(
                        PreEmitDefect.DrawingHandleParamInvalid(
                            n.Id,
                            idx,
                            h.Id,
                            "hitRadius must be a finite strictly positive number"
                        )
                    )
                | Some r when r <= 0.0 ->
                    defects.Add(
                        PreEmitDefect.DrawingHandleParamInvalid(
                            n.Id,
                            idx,
                            h.Id,
                            sprintf "hitRadius (%g) must be strictly positive" r
                        )
                    )
                | _ -> ()

            for kv in handleSeenKeys do
                let allOwners = ResizeArray<string>()

                match manipSeenKeys.TryGetValue kv.Key with
                | true, mChannels ->
                    for ch in mChannels do
                        allOwners.Add("manipulation." + ch)
                | false, _ -> ()

                for hOwner in kv.Value do
                    allOwners.Add hOwner

                if allOwners.Count > 1 then
                    defects.Add(PreEmitDefect.DrawingHandleDuplicateStateKey(n.Id, kv.Key, List.ofSeq allOwners))

/// Custom kinds and `Switch`: the kinds that compose other subtrees.
module private CompositionRules =

    let custom (ctx: WalkContext) (n: Node<'Msg>) (spec: CustomSpec) : unit =
        let defects = ctx.Defects
        let customCheck = ctx.CustomCheck

        if spec.ModuleId = "" || spec.ComponentId = "" then
            defects.Add(PreEmitDefect.EmptyCustomKindIdentifier(spec.ModuleId, spec.ComponentId))

        customCheck n.Id spec.ModuleId spec.ComponentId spec.Props
        |> Option.iter defects.Add

    let switch (ctx: WalkContext) (walk: Node<'Msg> -> unit) (n: Node<'Msg>) (spec: SwitchSpec<'Msg>) : unit =
        let defects = ctx.Defects
        let nodeIdStr = n.Id

        // FUARAN083: an empty-key State
        // selector is ungrounded — the switch can never resolve a case, so
        // it is stuck on `default`. Any other Binding is grounded by
        // construction (a Selection/Filter/Query names its source).
        match spec.On with
        | Binding.State("", _) -> defects.Add(PreEmitDefect.UngroundedSwitchStateKey nodeIdStr)
        | _ -> ()

        // FUARAN147: `match` XOR `when`, per case. The decoder
        // refuses both shapes on the wire; this is the same rule for a tree
        // authored in F#, which never meets the decoder.
        spec.Cases
        |> List.iteri (fun i c ->
            match c.Match, c.When with
            | Some _, Some _ -> defects.Add(PreEmitDefect.SwitchCaseSelectorShape(nodeIdStr, i, true))
            | None, None -> defects.Add(PreEmitDefect.SwitchCaseSelectorShape(nodeIdStr, i, false))
            | _ -> ())

        // FUARAN082: duplicate `match` values make the later
        // case dead (first-match-wins). One finding at each case after the
        // first that repeats a value (WIRE_FORMAT §27.8.2's rule for every
        // repetition): the count of findings is the count of dead cases.
        //
        // Over the MATCH cases only. Two predicate cases are
        // not duplicates of each other: `when` carries a binding, two
        // bindings that happen to be equal today may resolve differently
        // tomorrow, and structural equality of two predicates is not the
        // question this rule asks. A predicate case is skipped rather than
        // folded in under a synthetic key.
        let seen = System.Collections.Generic.HashSet<string>()

        for c in spec.Cases do
            match c.Match with
            | Some m when not (seen.Add m) -> defects.Add(PreEmitDefect.DuplicateSwitchMatch(nodeIdStr, m))
            | _ -> ()

        // FUARAN128: a declared interval with nothing for a
        // tick to do. Two shapes reach it and only two — a selector that is
        // not a state key, and fewer than two cases. Reported in that
        // order and only ONE per node, because they are one defect with one
        // fix and two findings on the same switch would bury it.
        //
        // A NON-POSITIVE interval is deliberately absent: the decoder
        // refuses it, so no decoded tree carries one, and an in-process
        // author who constructs one gets the same refusal the moment the
        // tree is encoded.
        match spec.AutoAdvanceMs with
        | Some _ ->
            match spec.On with
            | Binding.State _ ->
                if List.length spec.Cases < 2 then
                    defects.Add(PreEmitDefect.DeadAutoAdvance(nodeIdStr, AutoAdvanceDefect.NotEnoughCases))
            | _ -> defects.Add(PreEmitDefect.DeadAutoAdvance(nodeIdStr, AutoAdvanceDefect.NoWritableSelector))
        | None -> ()

        // The case children + default participate in the tree-wide NodeId
        // uniqueness + empty-id surface, so walk them all.
        spec.Cases |> List.iter (fun c -> walk c.Child)
        walk spec.Default

/// The cross-tree rules: each a pure function of the tree's binding facts and the
/// walk's accumulators, run after the walk in a fixed order (the report order is
/// part of the contract).
module private CrossTreeRules =

    /// A rule's findings, each beside the fact that raised it (`Fact`, set by
    /// the rule before it adds a finding), which the walk resolves to the node
    /// occurrence that held the fact.
    type Raised() =
        let items = ResizeArray<PreEmitDefect * objnull>()
        member val Fact: objnull = null with get, set
        member this.Add(d: PreEmitDefect) = items.Add((d, this.Fact))
        member _.Items: (PreEmitDefect * objnull) list = List.ofSeq items

    // ── Cross-tree binding checks ──
    // FUARAN070 / FUARAN071: every `Binding.Selection` read must target an
    // existing node (error), and that node should be a selection-producing
    // kind (warn) — `Binding.Selection` reaches parity with the declared-edge
    // checks the filter channel got in 421/424.
    let selectionReads
        (facts: BindingWalk.TreeBindingFacts)
        (acc: WalkAccumulators)
        (options: ValidateOptions)
        : (PreEmitDefect * objnull) list =
        let defects = Raised()

        for u in facts.Uses do
            defects.Fact <- box u

            match u.Use with
            | BindingWalk.BindingUse.Selection target ->
                match Map.tryFind target facts.Nodes with
                | None -> defects.Add(PreEmitDefect.DanglingSelection(u.Reader, target))
                | Some isProducer ->
                    if not isProducer then
                        defects.Add(PreEmitDefect.SelectionOverNonProducer(u.Reader, target))
            // FUARAN155 — a `Format.DateTime` with neither style. The
            // walk records the fact where it reaches the slot; the verdict is
            // decided here so the code sits with the rest of the vocabulary.
            | BindingWalk.BindingUse.UnstyledDateFormat -> defects.Add(PreEmitDefect.UnstyledDateFormat u.Reader)
            | _ -> ()

        defects.Items

    // FUARAN110 — an accessibility reference naming a node the tree
    // does not carry. Judged against `facts.Nodes`, the SAME node universe the
    // dangling-`Selection` check immediately above uses, so "a node in this
    // tree" means one thing in this module rather than two — notably it agrees
    // about the boundaries a walk does not cross (a `Mount` guest's interior is
    // a separate id space, and a reference into one is genuinely dangling from
    // the host tree's point of view).
    let danglingAccessibilityReferences
        (facts: BindingWalk.TreeBindingFacts)
        (acc: WalkAccumulators)
        (options: ValidateOptions)
        : (PreEmitDefect * objnull) list =
        let defects = Raised()
        let accessibilityRefUses = acc.AccessibilityRefUses

        for fact in accessibilityRefUses do
            let readerId, slot, target = fact
            defects.Fact <- box fact

            if not (Map.containsKey target facts.Nodes) then
                defects.Add(PreEmitDefect.DanglingAccessibilityReference(readerId, slot, target))

        defects.Items

    // FUARAN122 — a popover anchored at an id the tree does not
    // carry. Judged against `facts.Nodes`, the same node universe the two checks
    // above use, so an anchor and an `aria-describedby` agree about what "a node
    // in this tree" means. This is the half a decoder structurally cannot do:
    // `ModalSpec.anchor` admits any string on the wire precisely because
    // resolving it is a whole-tree question, and that split is recorded in the
    // decoder beside the field.
    let danglingPopoverAnchors
        (facts: BindingWalk.TreeBindingFacts)
        (acc: WalkAccumulators)
        (options: ValidateOptions)
        : (PreEmitDefect * objnull) list =
        let defects = Raised()
        let popoverAnchorUses = acc.PopoverAnchorUses

        for fact in popoverAnchorUses do
            let popoverId, target = fact
            defects.Fact <- box fact

            if not (Map.containsKey target facts.Nodes) then
                defects.Add(PreEmitDefect.PopoverWithoutAnchor(popoverId, Some target))

        defects.Items

    // FUARAN129 — a transfer end with no counterpart. Judged over
    // the whole tree, because that is the only place the question has an answer:
    // one grid's declaration is meaningless on its own, and the PAIRING is the
    // capability.
    //
    // At most ONE finding per grid, and the IN condition is reported first when
    // a two-way grid trips both, because a grid declaring both ends of one key
    // in a tree where nothing else names it has ONE fix, and two findings on it
    // would bury that fix.
    // A grid's OWN declarations are excluded when judging it, and that exclusion
    // is the rule rather than a refinement of it: a two-way column declares both
    // ends of one key, so counting itself would make a lone grid on an otherwise
    // empty board pair with itself and report nothing — while the only gesture
    // it admits is a drop on the grid the drag began in, which is a REORDER and
    // is Phase 934's, not a transfer at all.
    let deadTransferPairings
        (facts: BindingWalk.TreeBindingFacts)
        (acc: WalkAccumulators)
        (options: ValidateOptions)
        : (PreEmitDefect * objnull) list =
        let defects = Raised()
        let transferDeclarations = acc.TransferDeclarations

        let releasesTo (key: string) (exceptGrid: string) =
            transferDeclarations
            |> Seq.exists (fun (gridId, out, _) -> gridId <> exceptGrid && out = Some key)

        let acceptsFrom (key: string) (exceptGrid: string) =
            transferDeclarations
            |> Seq.exists (fun (gridId, _, inKey) -> gridId <> exceptGrid && inKey = Some key)

        for fact in transferDeclarations do
            let gridId, outKey, inKey = fact
            defects.Fact <- box fact

            match inKey, outKey with
            | Some k, _ when not (releasesTo k gridId) ->
                defects.Add(PreEmitDefect.DeadTransferPairing(gridId, k, TransferDefect.NoSource))
            | _, Some k when not (acceptsFrom k gridId) ->
                defects.Add(PreEmitDefect.DeadTransferPairing(gridId, k, TransferDefect.NoTarget))
            | _ -> ()

        defects.Items

    // FUARAN072 / FUARAN073: every wire-survivable `Action.Call` either
    // dispatches through a closure, or lands its response where a reader
    // looks.
    let droppedCallResults
        (facts: BindingWalk.TreeBindingFacts)
        (acc: WalkAccumulators)
        (options: ValidateOptions)
        : (PreEmitDefect * objnull) list =
        let defects = Raised()

        let readQueryNames =
            facts.Uses
            |> List.choose (fun u ->
                match u.Use with
                | BindingWalk.BindingUse.Query(name, _) -> Some name
                | _ -> None)
            |> Set.ofList

        for c in facts.Calls do
            defects.Fact <- box c

            match c.HasOnResult, c.Into with
            | false, None -> defects.Add(PreEmitDefect.CallResultDropped(c.Reader, c.Endpoint))
            | _, Some(CallResultTarget.Query name) when not (Set.contains name readQueryNames) ->
                defects.Add(PreEmitDefect.OrphanQueryFetch(c.Reader, name))
            | _ -> ()

        defects.Items

    // ── The 421/424 filter consumption union (the consolidated deferral) ──
    // FUARAN074: a declared chip nothing consumes (a `Binding.Filter` read
    // outside the declaring chip, a `Query.dependsOn` reference, or a
    // `Transform` param source each count). FUARAN075: a DECLARED edge
    // (`dependsOn` / a param's Filter source) naming a filter no chip
    // declares. FUARAN076: a `params` entry the pipeline never references.
    let filterConsumption
        (facts: BindingWalk.TreeBindingFacts)
        (acc: WalkAccumulators)
        (options: ValidateOptions)
        : (PreEmitDefect * objnull) list =
        let defects = Raised()
        let gridOwnStateKeys = acc.GridOwnStateKeys

        let declaredFilterNames = facts.DeclaredFilters |> List.map snd |> Set.ofList

        for fact in facts.DeclaredFilters do
            let ownerNodeId, name = fact
            defects.Fact <- box fact

            let consumed =
                facts.Uses
                |> List.exists (fun u ->
                    match u.Use with
                    | BindingWalk.BindingUse.Filter n -> n = name && u.Reader <> ownerNodeId
                    | BindingWalk.BindingUse.TransformParamFilter n -> n = name
                    | BindingWalk.BindingUse.Query(_, dependsOn) -> List.contains name dependsOn
                    | _ -> false)

            if not consumed then
                defects.Add(PreEmitDefect.DecorativeFilter(ownerNodeId, name))

        for u in facts.Uses do
            defects.Fact <- box u

            match u.Use with
            | BindingWalk.BindingUse.TransformParamFilter n when not (Set.contains n declaredFilterNames) ->
                defects.Add(PreEmitDefect.DanglingFilterReference(u.Reader, n))
            | BindingWalk.BindingUse.Query(_, dependsOn) ->
                for n in dependsOn do
                    if
                        not (Set.contains n declaredFilterNames)
                        && not (gridOwnStateKeys.Contains((u.Reader, n)))
                    then
                        defects.Add(PreEmitDefect.DanglingFilterReference(u.Reader, n))
            | BindingWalk.BindingUse.TransformParam(n, false) ->
                defects.Add(PreEmitDefect.UnreferencedTransformParam(u.Reader, n))
            | _ -> ()

        defects.Items

    // FUARAN085 — two handler-free write-back writers on one state key.
    let duplicateWriteBackKeys
        (facts: BindingWalk.TreeBindingFacts)
        (acc: WalkAccumulators)
        (options: ValidateOptions)
        : (PreEmitDefect * objnull) list =
        let defects = Raised()
        let writeBackKeys = acc.WriteBackKeys

        // One finding at each writer after the first, at that writer (§27.8.2).
        for key, writers in writeBackKeys |> Seq.groupBy (fun (key, _, _) -> key) do
            let writers = List.ofSeq writers
            let ws = writers |> List.map (fun (_, nid, fid) -> nid, fid)

            for writer in List.tail writers do
                let _, nid, fid = writer
                defects.Fact <- box writer
                defects.Add(PreEmitDefect.DuplicateWriteBackKey(key, nid, fid, ws))

        defects.Items

    // ── FUARAN098 — a `SetState` writing a key nothing reads ──
    // 866's fake-affordance property, middle enforcement tier. The top tier is
    // structural (the renderer owns each admitted affordance, so its two ends
    // cannot be mis-paired) and the bottom is unenforceable and named as such
    // (`Notify` on a dead channel, `Invoke` of an unregistered capability, both
    // crossing the host boundary). This is the authored shape in between.
    //
    // The rule reasons from the ABSENCE of a read, so it stands down wherever
    // absence is not evidence: a `Binding.Computed` closure is handed the whole
    // state bag, and a registered `Custom` renderer is host code that may read
    // anything. Under either, "nothing reads this key" is unprovable rather than
    // false, and the fuaran-core#90 rule applies — refuse only what is PROVABLY
    // wrong.
    let unreadStateWrites
        (facts: BindingWalk.TreeBindingFacts)
        (acc: WalkAccumulators)
        (options: ValidateOptions)
        : (PreEmitDefect * objnull) list =
        let defects = Raised()

        if not facts.StateKeys.OpaqueReader then
            let reported = System.Collections.Generic.HashSet<string>()

            for fact in facts.StateKeys.Writes do
                let writerNodeId, key = fact
                defects.Fact <- box fact
                // Host-reserved keys are exempt through the Phase 782/1550 guard's
                // own rule rather than a second list beside it: a write there is
                // REFUSED at dispatch on every path, so its defect is that it is
                // unaddressable, not that it is unread — FUARAN149 below is the
                // finding that says so. `isReserved` rather than `isHostReserved`
                // since Phase 1550: a key the host declared BY NAME is refused
                // exactly as a prefixed one is, so it earns the same exemption for
                // the same reason.
                let unread = not (Set.contains key facts.StateKeys.Reads)

                if
                    unread
                    && not (StateKeyPolicy.isReserved key)
                    && reported.Add(writerNodeId + "\u0000" + key)
                then
                    defects.Add(PreEmitDefect.SetStateNoReader(writerNodeId, key))

        defects.Items

    // ── FUARAN149 — the host-reserved namespace from the authoring side ──
    //. Two shapes, one code; `PreEmitDefect.ReservedStateKeyWrite`
    // carries why they are one rule and what each is worth.
    //
    // Shape 1 needs no stand-down clause: a write to a reserved key is refused
    // at dispatch whatever else the tree holds, so no opaque reader or writer
    // can make it not so.
    //
    // Shape 2 reasons from the ABSENCE of a read exactly as FUARAN098 does, so
    // it inherits that stand-down — and adds its own: it is silent unless the
    // host has declared a reserved key the `host.` prefix does not already
    // cover. Without that, "this unread key might be the host's" is a guess
    // about a host the validator cannot see, and the fuaran-core#90 rule
    // applies — report only what is PROVABLY worth reporting. Every tree that
    // passes today therefore passes unchanged: the declaration is empty in
    // every process that has not opted in.
    let reservedStateKeyWrites
        (facts: BindingWalk.TreeBindingFacts)
        (acc: WalkAccumulators)
        (options: ValidateOptions)
        : (PreEmitDefect * objnull) list =
        let defects = Raised()

        let reportedReserved = System.Collections.Generic.HashSet<string>()

        for fact in facts.StateKeys.Writes do
            let writerNodeId, key = fact
            defects.Fact <- box fact

            if
                StateKeyPolicy.isReserved key
                && reportedReserved.Add(writerNodeId + dedupKeySep + key)
            then
                defects.Add(PreEmitDefect.ReservedStateKeyWrite(writerNodeId, key, true))

        if
            not facts.StateKeys.OpaqueReader
            && not (Set.isEmpty (StateKeyPolicy.preConventionReservedKeys ()))
        then
            for fact in facts.StateKeys.Writes do
                let writerNodeId, key = fact
                defects.Fact <- box fact

                if
                    not (StateKeyPolicy.isReserved key)
                    && not (Set.contains key facts.StateKeys.Reads)
                    && reportedReserved.Add(writerNodeId + dedupKeySep + key)
                then
                    defects.Add(PreEmitDefect.ReservedStateKeyWrite(writerNodeId, key, false))

        defects.Items

    // ── FUARAN103 — a `Switch` selecting on a key nothing can write ──
    // The read-side twin of the rule above, and the shape every emission in its
    // source cluster had. It reasons from the ABSENCE of a write, so it stands
    // down wherever absence is not evidence: any closure in the tree produces an
    // arbitrary action at dispatch time, a registered `Custom` renderer is host
    // code, and a `Mount` guest is a tree this walk never sees. Under any of
    // them the fuaran-core#90 rule applies — refuse only what is PROVABLY wrong.
    let switchKeysWithoutWriter
        (facts: BindingWalk.TreeBindingFacts)
        (acc: WalkAccumulators)
        (options: ValidateOptions)
        : (PreEmitDefect * objnull) list =
        let defects = Raised()

        if not facts.StateKeys.OpaqueWriter then
            let reportedSwitch = System.Collections.Generic.HashSet<string>()

            for fact in facts.StateKeys.SwitchSelectors do
                let switchNodeId, key = fact
                defects.Fact <- box fact
                // A host-reserved key (Phase 782, widened to the declared list by
                // The whole `isReserved` family below reads the same
                // widening) is the host's to write by definition, so its absence
                // from the tree's writers is expected rather than a defect — the
                // same exemption FUARAN098 takes, for the mirror-image reason. An
                // EMPTY key is FUARAN083's case, not this one; reporting both would
                // say the same thing twice.
                if
                    key <> ""
                    && not (Set.contains key facts.StateKeys.WriteKeys)
                    && not (StateKeyPolicy.isReserved key)
                    && reportedSwitch.Add(switchNodeId + dedupKeySep + key)
                then
                    defects.Add(PreEmitDefect.SwitchKeyNoWriter(switchNodeId, key))

        defects.Items

    // ── FUARAN148 — a visibility predicate nothing can make true ──
    //
    // The silent HIDE. Same mechanism as FUARAN105 below and the same standing
    // down: it reasons from the ABSENCE of a write, so any opacity in the tree
    // silences it. What makes it worth its own code rather than a note on 105 is
    // the CONSEQUENCE — a Transform over an unfillable source renders a wrong
    // number, which a reader can at least see and doubt; a visibility predicate
    // that cannot be made true renders nothing at all.
    //
    // **This code is REFERENCE-ONLY, and the other four hosts' abstention is
    // recorded in ONE named place: each host's own `validator-coverage.json`
    // `abstained` entry.** Not here, and not in a comment on any
    // host — the corpus's `validator/README.md` fixes the rule ("an abstention
    // with a stated reason is a decision; an unlisted code is drift"), the
    // declaration is what `node validator/check-coverage.mjs` reads, and a
    // comment would be invisible to both. Until 1665 the code was UNLISTED in
    // all four, so it fell to each file's `abstentionDefault` — "an honest 'not
    // yet'" — which mischaracterises it: the grounds are the same principled
    // ones those files already state for FUARAN103 / FUARAN105 (the rule reasons
    // from the ABSENCE of a write anywhere in the tree, and no other host has a
    // tree-wide write projection to reason from). Do not re-derive that here;
    // read the four entries.
    let visibilityWithoutWriter
        (facts: BindingWalk.TreeBindingFacts)
        (acc: WalkAccumulators)
        (options: ValidateOptions)
        : (PreEmitDefect * objnull) list =
        let defects = Raised()

        if not facts.StateKeys.OpaqueWriter then
            let reportedVisible = System.Collections.Generic.HashSet<string>()

            for fact in facts.StateKeys.VisibleStateSources do
                let nodeId, key = fact
                defects.Fact <- box fact

                if
                    key <> ""
                    && not (Set.contains key facts.StateKeys.WriteKeys)
                    && not (StateKeyPolicy.isReserved key)
                    && reportedVisible.Add(nodeId + dedupKeySep + key)
                then
                    defects.Add(PreEmitDefect.VisibleStateNoWriter(nodeId, key))

        defects.Items

    // ── FUARAN105 — a Transform over an unfillable State source ──
    //
    // The silent zero. `Binding.State`'s `defaultValue` is a per-reader
    // FALLBACK, not a slot seed (`BindingResolver.fs`), so a Transform whose own
    // source declares no default resolves from an unwritten slot: the decoder's
    // initial snapshot is `TransformLive.emptySource`, and a `groupBy`/`count`
    // over it renders zero — correct-looking, permanent, and reported by
    // nothing. The shape is exactly the one the shared-data-source charter
    // sighted: a grid carrying the rows on its own `defaultValue` beside a badge
    // deriving from the same key without one.
    //
    // It reasons from the ABSENCE of a write, so it takes the same stand-down
    // FUARAN103 does — an opaque writer makes "nothing writes this" unprovable
    // rather than false, and a host-reserved key is the host's to write.
    //
    // **A sibling reader's default IS consulted since Phase 1075.** Under the
    // seeding rule a declaration anywhere in the tree fills the slot for every
    // reader, so the rule widens to charter §6's wording — it fires where NO
    // reader seeds the key. 865 could not read it that way, because under the
    // per-reader fallback a sibling's default never reached the Transform and
    // standing down on one would have silenced the rule on exactly the pair the
    // charter was written about.
    let inertTransformSources
        (facts: BindingWalk.TreeBindingFacts)
        (acc: WalkAccumulators)
        (options: ValidateOptions)
        : (PreEmitDefect * objnull) list =
        let defects = Raised()

        if not facts.StateKeys.OpaqueWriter then
            let reportedTransform = System.Collections.Generic.HashSet<string>()

            // An EMPTY declaration is not a rescuer: `defaultValue: []` leaves the
            // slot exactly as unseeded, which is the silent zero this rule names.
            let seededKeys =
                facts.StateKeys.Seeds
                |> List.filter (fun (d: BindingWalk.StateSeedDecl) -> not (BindingWalk.isEmptySeed d.Fingerprint))
                |> List.map (fun d -> d.Key)
                |> Set.ofList

            for fact in facts.StateKeys.TransformInertSources do
                let readerNodeId, key = fact
                defects.Fact <- box fact
                // An EMPTY key names no slot at all; it is a malformed source rather
                // than an unfillable one, and reporting it here would say nothing
                // the author can act on.
                if
                    key <> ""
                    && not (Set.contains key seededKeys)
                    && not (Set.contains key facts.StateKeys.WriteKeys)
                    && not (StateKeyPolicy.isReserved key)
                    && reportedTransform.Add(readerNodeId + " " + key)
                then
                    defects.Add(PreEmitDefect.TransformSourceInert(readerNodeId, key))

        defects.Items

    // ── FUARAN106 — two declarations of one seeded slot ──
    //
    // Decidable from the tree ALONE: both declarations are in hand, and a key
    // has one slot. Runs unconditionally — no opaque-writer stand-down, because
    // the rule reasons about a PRESENCE (two disagreeing declarations) rather
    // than an absence, so nothing a host might do later makes the disagreement
    // stop being one.
    //
    // A host-reserved key is exempt for the same reason it is everywhere else:
    // the seeding pass refuses to seed one, so two declarations
    // there conflict over a slot neither can fill, which is a different defect
    // and not this one.
    let conflictingStateSeeds
        (facts: BindingWalk.TreeBindingFacts)
        (acc: WalkAccumulators)
        (options: ValidateOptions)
        : (PreEmitDefect * objnull) list =
        let defects = Raised()

        let seedsByKey =
            facts.StateKeys.Seeds
            |> List.filter (fun (d: BindingWalk.StateSeedDecl) ->
                d.Key <> ""
                && not (StateKeyPolicy.isReserved d.Key)
                // `defaultValue: []` declares nothing — it is the value an unseeded
                // slot already has, and today it is also the only way a Transform's
                // source slot can spell "I read this key and carry no data of my
                // own". Reporting it as a disagreement would raise an Error on
                // exactly the document the seeding rule exists to make work.
                && not (BindingWalk.isEmptySeed d.Fingerprint))
            |> List.groupBy (fun d -> d.Key)

        for (key, decls) in seedsByKey do
            match decls with
            | first :: rest ->
                // The first declaration is the one that takes effect, so each later
                // one that disagrees with it is discarded: one finding at EACH, at
                // that declaration (§27.8.2). One that agrees changes nothing.
                for later in rest do
                    if later.Fingerprint <> first.Fingerprint then
                        defects.Fact <- box later
                        defects.Add(PreEmitDefect.ConflictingStateSeeds(key, first.Reader, later.Reader))
            | [] -> ()

        defects.Items

    // ── FUARAN107 — two inline copies of one table ──
    //
    // The charter's two-copies lint. Two entries that share a state key are
    // the SHARING this phase exists to make possible rather than a duplication.
    let duplicateInlineTables
        (facts: BindingWalk.TreeBindingFacts)
        (acc: WalkAccumulators)
        (options: ValidateOptions)
        : (PreEmitDefect * objnull) list =
        let defects = Raised()

        let inlineTables = facts.StateKeys.InlineTables

        if not (List.isEmpty inlineTables) then
            let tables = Array.ofList inlineTables

            // Phase 2054 — a copy can only be one of an EQUAL table, so each table is
            // compared against the tables in its own equality class rather than
            // against every other one structurally, which made this rule quadratic
            // in table size times table count on every tree. A class keeps walk
            // order.
            let equalClass =
                let classes =
                    System.Collections.Generic.Dictionary<Fuaran.Core.Table, ResizeArray<int>>(HashIdentity.Structural)

                tables
                |> Array.mapi (fun i d ->
                    let members =
                        match classes.TryGetValue d.Table with
                        | true, ms -> ms
                        | false, _ ->
                            let ms = ResizeArray<int>()
                            classes[d.Table] <- ms
                            ms

                    members.Add i
                    members)

            // One finding at EACH later copy, at that copy, naming the first
            // earlier copy of it (§27.8.2): x, x, x is two findings, never one per
            // pair. A copy on the same reader, and two readers of one shared key
            // (the shape the seeding rule creates), are not copies of each other.
            for j in 0 .. tables.Length - 1 do
                let b = tables[j]

                let isCopyOf (i: int) =
                    let a = tables[i]
                    i < j && a.Reader <> b.Reader && not (a.SeedKey.IsSome && a.SeedKey = b.SeedKey)

                match Seq.tryFind isCopyOf equalClass[j] with
                | Some i ->
                    let a = tables[i]

                    let seedKey =
                        match a.SeedKey, b.SeedKey with
                        | Some k, _ -> Some k
                        | _, Some k -> Some k
                        | None, None -> None

                    defects.Fact <- box b
                    defects.Add(PreEmitDefect.DuplicateInlineTable(a.Reader, b.Reader, seedKey))
                | None -> ()

        defects.Items

    // ── FUARAN099 — a cross-field compare naming a key nothing can reach ──
    //
    // The predicate's operand is a read, and a read of a key that no form field
    // owns and no writer in the tree sets is not a comparison that fails — it is
    // a comparison that never happens, on a field the author believes is
    // constrained.
    //
    // It reasons from an ABSENCE, so it takes the same stand-down FUARAN103
    // does: any closure in the tree writes arbitrary keys at dispatch time, so
    // under an opaque writer "nothing writes this" is unprovable rather than
    // false, and the fuaran-core#90 rule applies. `formOwnedStateKeys` is
    // deliberately tree-wide rather than per-form: a compare that reads a key
    // owned by a DIFFERENT form is unusual, not wrong, and refusing it here
    // would be the walk deciding a layout question.
    let unreachableCompareKeys
        (facts: BindingWalk.TreeBindingFacts)
        (acc: WalkAccumulators)
        (options: ValidateOptions)
        : (PreEmitDefect * objnull) list =
        let defects = Raised()
        let compareStateReads = acc.CompareStateReads
        let formOwnedStateKeys = acc.FormOwnedStateKeys

        if not facts.StateKeys.OpaqueWriter then
            let reportedCompare = System.Collections.Generic.HashSet<string>()

            for fact in compareStateReads do
                let formNodeId, fieldId, key = fact
                defects.Fact <- box fact

                if
                    not (formOwnedStateKeys.Contains key)
                    && not (Set.contains key facts.StateKeys.WriteKeys)
                    && not (StateKeyPolicy.isReserved key)
                    && reportedCompare.Add(formNodeId + dedupKeySep + fieldId + dedupKeySep + key)
                then
                    defects.Add(PreEmitDefect.CompareKeyUnreachable(formNodeId, fieldId, key))

        defects.Items

    // ── FUARAN112 — a closure-carrying action on a tree bound for the wire ──
    //
    // Runs only under `forTransport`, for the reason given at the parameter.
    // The facts come from the ONE walk `BindingWalk.collect` already performs
    // over every action slot, so a new closure-bearing `Action` case is
    // classified there (exhaustively, no wildcard) rather than escaping here.
    //
    // Deduplicated on (node, slot): a `Chain` holding two `Dispatch`es is one
    // repair on one node, and reporting it twice would tell the author there
    // are two things wrong with it.
    let wireLossyClosures
        (facts: BindingWalk.TreeBindingFacts)
        (acc: WalkAccumulators)
        (options: ValidateOptions)
        : (PreEmitDefect * objnull) list =
        let defects = Raised()
        let forTransport = options.ForTransport

        if forTransport then
            let reportedClosure = System.Collections.Generic.HashSet<string>()

            for (c: BindingWalk.ClosureUse) in facts.Closures do
                defects.Fact <- box c

                if reportedClosure.Add(c.Reader + " " + c.Slot) then
                    defects.Add(PreEmitDefect.WireLossyActionClosure(c.Reader, c.Slot))

        defects.Items

    /// Every cross-tree rule, in report order.
    let all
        : (BindingWalk.TreeBindingFacts -> WalkAccumulators -> ValidateOptions -> (PreEmitDefect * objnull) list) list =
        [ selectionReads
          danglingAccessibilityReferences
          danglingPopoverAnchors
          deadTransferPairings
          droppedCallResults
          filterConsumption
          duplicateWriteBackKeys
          unreadStateWrites
          reservedStateKeyWrites
          switchKeysWithoutWriter
          visibilityWithoutWriter
          inertTransformSources
          conflictingStateSeeds
          duplicateInlineTables
          unreachableCompareKeys
          wireLossyClosures ]

/// The nodes `n` holds, each with the JSONPath step from `n`'s object to the
/// held node's object in the canonical wire document, in the order that
/// document lists them (WIRE_FORMAT §27.8.2, document order): the envelope
/// `fallback`, then the kind's own positions (`kind.children[i]`, `kind.child`,
/// `kind.cases[i].child`, `kind.args.<name>.tree`, …), then `state.onEmpty` and
/// `state.onLoading` — the member order of the canonical node object and of
/// `StateBehaviour`.
///
/// The positions come from `NodeChildren.slots`, the tier's one enumeration of
/// where a node holds another, so a new held position reaches this report with
/// no edit here; only the label-to-member spelling below is this function's,
/// and the corpus test that compares these paths with the encoded document's
/// is what pins it. A member is `.name` however its key is spelled (§29.3).
let private wirePositions (n: Node<'Msg>) : (string * Node<'Msg>) list =
    let step (slot: NodeChildren.Slot<'Msg>) : int * string =
        let label = slot.Label
        let rest = label.Substring(label.IndexOf '.' + 1)

        match slot.Position with
        | NodeChildren.Position.Fallback -> 0, ".fallback"
        | NodeChildren.Position.StateArm -> (if label = "state.onEmpty" then 2 else 3), "." + label
        | NodeChildren.Position.Argument ->
            // `FragmentRef.args[name]` / `Mount.inputs[name]` — a `SlotArg`
            // value, whose tree rides its `tree` member.
            let bracket = rest.IndexOf '['
            let name = rest.Substring(bracket + 1, rest.Length - bracket - 2)
            1, ".kind." + rest.Substring(0, bracket) + "." + name + ".tree"
        // A `FragmentDecl` body is enumerated as a one-element ordered list
        // (`FragmentDecl.body[0]`) but encoded as the single member `body`.
        | NodeChildren.Position.Ordered when rest = "body[0]" -> 1, ".kind.body"
        | NodeChildren.Position.Ordered
        | NodeChildren.Position.Arm -> 1, ".kind." + rest

    NodeChildren.slots n
    |> List.map (fun slot ->
        let rank, path = step slot
        rank, path, slot.Node)
    |> List.sortBy (fun (rank, _, _) -> rank)
    |> List.map (fun (_, path, held) -> path, held)

/// The `source`-slot Transform sites of a tree, indexed by READER — the window
/// the schema-grounding rules and the binding-check report both judge through,
/// built in one place so the two cannot disagree about which readers it holds.
///
/// First-wins on a repeated id, matching the tree order the rules read in.
let private sourceSitesOf (facts: BindingWalk.TreeBindingFacts) : Map<string, BindingWalk.TransformSiteFacts> =
    facts.TransformSites
    |> List.filter (fun (d: BindingWalk.TransformSiteDecl) -> d.Site.Slot = Some "source")
    |> List.fold
        (fun acc d ->
            if Map.containsKey d.Reader acc then
                acc
            else
                Map.add d.Reader d.Site acc)
        Map.empty

/// What one walk of `validateLocated` found, and where.
type private Walked =
    {
        /// Every defect, in report order.
        Defects: PreEmitDefect list
        /// Defect index -> the node a grounding rule judged and the slot it named.
        GroundingSlots: System.Collections.Generic.Dictionary<int, string>
        /// Defect index -> the id and JSONPath of the occurrence that raised it.
        RaisedBy: System.Collections.Generic.Dictionary<int, string * string option>
    }

/// The ONE walk behind every `validate*` entry point: per node, the shared node
/// rules then the kind's rule family; after the walk, the cross-tree rules; last,
/// the emission-budget breaches. Every entry point is an options preset, so no two
/// can drift. `holders` (from `BindingWalk.collectHeld`, for these `treeFacts`)
/// lets a cross-tree finding judged from a binding fact be located at the
/// occurrence holding that fact; without it only the walk's own facts are.
let private validateLocated
    (options: ValidateOptions)
    (treeFacts: BindingWalk.TreeBindingFacts)
    (holders: BindingWalk.FactHolders option)
    (node: Node<'Msg>)
    : Walked =
    let meter = options.Meter

    let customCheck: string -> string -> string -> Map<string, JVal> -> PreEmitDefect option =
        match options.Registry with
        | Some registry ->
            fun nodeId moduleId componentId props ->
                match registry.ValidateProps(moduleId, componentId, props) with
                | [] -> None
                | propDefects ->
                    Some(PreEmitDefect.CustomPropSchemaViolation(nodeId, moduleId, componentId, propDefects))
        | None -> fun _ _ _ _ -> None

    let defects = ResizeArray<PreEmitDefect>()

    let acc =
        { WriteBackKeys = ResizeArray()
          CompareStateReads = ResizeArray()
          FormOwnedStateKeys = System.Collections.Generic.HashSet<string>()
          AccessibilityRefUses = ResizeArray()
          PopoverAnchorUses = ResizeArray()
          TransferDeclarations = ResizeArray()
          GridOwnStateKeys = System.Collections.Generic.HashSet<string * string>()
          Holders = BindingWalk.FactHolders(HashIdentity.Reference) }

    let recordNodeId (raw: string) =
        if raw = "" then
            defects.Add PreEmitDefect.EmptyNodeId

    // The depth bound on this walk. `walkBody` below is the
    // recursion; `walk` is the counter around it, so the guard sits
    // on every recursion site at once rather than on the forty-odd `List.iter
    // walk` calls individually. Measured, this walk overflows the .NET default
    // 1 MB stack at 294 levels in Release and 151 in Debug, so an unbounded tree
    // took the process down with a `StackOverflowException` — uncatchable, hence
    // no defect list, hence no "structured error, never an exception".
    //
    // A local mutable is the right shape here rather than a threaded parameter:
    // `walk` is a closure created fresh per `validateLocated` call, so the counter
    // is per-invocation and cannot be shared across threads.
    let mutable depth = 0
    // One defect, not one per over-deep node — an over-deep subtree would
    // otherwise emit thousands of identical entries and bury the real report.
    let mutable depthReported = false

    // ── The ONE enumeration of this tree's Transform sites ──
    //
    // The binding facts are collected ONCE per validation, before the per-node
    // walk (or handed in by a caller already holding them — `validateWithFacts`),
    // so the per-node rules that need a Transform site read them here and the
    // cross-tree rules read the same facts after the walk.
    //
    // Indexed by READER, restricted to the sites the reading node's own arm
    // named as its `source` slot. That restriction is the window: the rules
    // judge the reader's own `source` DIRECTLY, so a Transform nested inside a
    // `Format` or a `Local` is never their subject, and the walk declines to
    // tag one for that reason (see
    // `BindingWalk.tagSourceSite`).
    //
    // First-wins on a repeated id, matching the tree order the rules read in;
    // a duplicated node id is FUARAN's own defect (`DuplicateNodeId`) and not
    // this index's to re-report.
    let sourceSites = sourceSitesOf treeFacts

    /// The schema a reader's `source` slot PRODUCES, when the walk enumerated a
    /// non-live Transform there. `None` on every other shape — a live source
    /// (whose `initial` snapshot is a decode-time table, not a statement about
    /// the rows a later write will put under the key), a plain binding, or a
    /// reader whose slot the walk does not name.
    let producedSchemaOf (readerId: string) : SchemaKnowledge option =
        match Map.tryFind readerId sourceSites with
        | Some site when not site.IsLive -> Some(producedSchema site.Source site.Pipeline)
        | _ -> None

    let selectionTargets =
        treeFacts.Uses
        |> List.choose (fun u ->
            match u.Use with
            | BindingWalk.BindingUse.Selection target -> Some target
            | _ -> None)
        |> Set.ofList

    let ctx =
        { Options = options
          Defects = defects
          CustomCheck = customCheck
          ProducedSchemaOf = producedSchemaOf
          IsSelectionTarget = fun id -> Set.contains id selectionTargets
          Acc = acc
          GroundingSlots = System.Collections.Generic.Dictionary<int, string>() }


    // ── Where the walk is (WIRE_FORMAT §27.8.2) ──
    //
    // A finding is located at the occurrence that RAISED it, so the walk keeps
    // its own position: the JSONPath of the node it is visiting and the held
    // positions of that node not yet walked. A node is matched to its position
    // by identity, so two equal subtrees are two occurrences; `None` is a node
    // walked from no held position of the node being visited.
    let mutable here: (string option * ResizeArray<string * Node<'Msg>>) list = []

    // Defect index -> the id and path of the visit that raised it. The
    // innermost visit claims a defect first, so a defect raised while a held
    // node is visited is that node's, never its parent's.
    let raisedBy = System.Collections.Generic.Dictionary<int, string * string option>()

    // Every id's occurrences, in visit order, which is document order: the
    // envelope `fallback` (walked by the node rules, before the kind), the
    // kind's positions in member and index order, then the state alternatives.
    let occurrences =
        System.Collections.Generic.Dictionary<string, ResizeArray<string option>>()

    // Each visited node object -> its id and path, by reference: what a fact's
    // holder resolves to, so a cross-tree finding is at the occurrence holding
    // the fact that raised it.
    let visits =
        System.Collections.Generic.Dictionary<obj, string * string option>(HashIdentity.Reference)

    let isNodeStaticallyHidden (n: Node<'Msg>) : bool =
        let visHidden =
            match n.Visible with
            | Some(Binding.Static(Some false)) -> true
            | _ -> false

        let a11yHidden =
            match n.Accessibility with
            | Some a ->
                match a.Hidden with
                | Some(Binding.Static(Some true)) -> true
                | _ -> false
            | None -> false

        visHidden || a11yHidden

    let mutable hiddenDepth = 0
    let mutable mainDepth = 0
    let mutable firstMainId: string option = None
    let mutable activeMainId: string option = None

    let rec walk (n: Node<'Msg>) =
        depth <- depth + 1

        let path =
            match here with
            | [] -> Some "$"
            | (parentPath, pending) :: _ ->
                match pending.FindIndex(fun (_, held) -> obj.ReferenceEquals(held, n)) with
                | -1 -> None
                | i ->
                    let step, _ = pending[i]
                    pending.RemoveAt i
                    parentPath |> Option.map (fun p -> p + step)

        let first = defects.Count

        if depth > WireLimits.MaxDepth then
            if not depthReported then
                depthReported <- true
                defects.Add(PreEmitDefect.MaxDepthExceeded(n.Id, WireLimits.MaxDepth))
        else
            if not (visits.ContainsKey(n :> obj)) then
                visits[n :> obj] <- (n.Id, path)

            if n.Id <> "" then
                match occurrences.TryGetValue n.Id with
                | true, paths -> paths.Add path
                | false, _ -> occurrences[n.Id] <- ResizeArray [ path ]

            let selfHidden = isNodeStaticallyHidden n
            let effectivelyHidden = hiddenDepth > 0 || selfHidden

            let isNonHiddenMain =
                not effectivelyHidden
                && match n.Kind with
                   | NodeKind.Box s -> s.Role = BoxRole.Main
                   | _ -> false

            if isNonHiddenMain then
                if mainDepth > 0 then
                    defects.Add(
                        PreEmitDefect.MainLandmarkDuplicateOrNested(
                            n.Id,
                            sprintf
                                "is nested inside ancestor main landmark '%s'"
                                (activeMainId |> Option.defaultValue "")
                        )
                    )
                else
                    match firstMainId with
                    | Some prevId ->
                        defects.Add(
                            PreEmitDefect.MainLandmarkDuplicateOrNested(
                                n.Id,
                                sprintf "duplicates main landmark '%s'" prevId
                            )
                        )
                    | None -> firstMainId <- Some n.Id

            let prevMainId = activeMainId

            if selfHidden then
                hiddenDepth <- hiddenDepth + 1

            if isNonHiddenMain then
                mainDepth <- mainDepth + 1
                activeMainId <- Some n.Id

            here <- (path, ResizeArray(wirePositions n)) :: here
            walkBody n
            here <- List.tail here

            if isNonHiddenMain then
                mainDepth <- mainDepth - 1
                activeMainId <- prevMainId

            if selfHidden then
                hiddenDepth <- hiddenDepth - 1

        for i in first .. defects.Count - 1 do
            if not (raisedBy.ContainsKey i) then
                raisedBy[i] <- (n.Id, path)

        depth <- depth - 1

    and walkBody (n: Node<'Msg>) =
        recordNodeId n.Id

        // FUARAN158-161 — the host emission budget, metered on
        // THIS walk: one visit per node, however many limits are declared.
        match meter with
        | Some m -> m.Visit(n, depth)
        | None -> ()

        NodeRules.check ctx walk n

        // Per-kind: the kind's rule family, then its children.
        match n.Kind with
        | NodeKind.Box spec -> LayoutRules.box ctx walk n spec
        | NodeKind.SplitPanel spec -> LayoutRules.splitPanel ctx walk n spec
        | NodeKind.Tabs spec -> LayoutRules.tabs ctx walk n spec
        | NodeKind.Stepper spec -> spec.Children |> List.iter walk
        | NodeKind.SummaryList spec -> spec.Children |> List.iter walk
        | NodeKind.Disclosure spec -> LayoutRules.disclosure ctx walk n spec
        | NodeKind.Modal spec -> LayoutRules.modal ctx walk n spec
        | NodeKind.ScrollArea spec -> spec.Children |> List.iter walk
        | NodeKind.DataGrid spec -> GridRules.check ctx n spec
        | NodeKind.Skeleton spec -> LayoutRules.skeleton ctx n spec
        // Display kinds are leaves; future kind-specific invariants (e.g.
        // HeadingLevel ∈ [1..6]) land here.
        | NodeKind.Heading _
        | NodeKind.Markdown _
        | NodeKind.Text _
        | NodeKind.Metric _
        | NodeKind.Badge _
        | NodeKind.Sparkline _
        | NodeKind.Callout _
        | NodeKind.Progress _
        | NodeKind.Icon _
        | NodeKind.LabelValueRow _
        | NodeKind.Fact _
        | NodeKind.Image _
        | NodeKind.List _
        | NodeKind.Toast _
        | NodeKind.CodeBlock _
        | NodeKind.Math _
        | NodeKind.Divider _ -> ()
        | NodeKind.Drawing spec -> ContentRules.drawing ctx n spec
        | NodeKind.Media spec -> ContentRules.media ctx n spec
        | NodeKind.Embed spec -> ContentRules.embed ctx n spec
        | NodeKind.Tree spec -> ContentRules.tree ctx n spec
        | NodeKind.Link spec -> ContentRules.link ctx n spec
        | NodeKind.Form spec -> FormRules.form ctx n spec
        | NodeKind.Select spec -> FormRules.select ctx n spec
        | NodeKind.Filters spec -> FormRules.filters ctx n spec
        | NodeKind.FileUpload spec -> FormRules.fileUpload ctx n spec
        | NodeKind.Button spec ->
            if spec.OnClick.IsNone && List.isEmpty spec.Menu then
                ctx.Defects.Add(
                    PreEmitDefect.ButtonMenuInvalid(n.Id, "neither onClick nor a non-empty menu is supplied")
                )

            if spec.Menu.Length > WireLimits.MaxButtonMenuItems then
                ctx.Defects.Add(
                    PreEmitDefect.ButtonMenuInvalid(
                        n.Id,
                        sprintf
                            "menu has %d items, exceeding the maximum of %d (WIRE_FORMAT §21.13)"
                            spec.Menu.Length
                            WireLimits.MaxButtonMenuItems
                    )
                )

            spec.Menu
            |> List.iteri (fun i item ->
                if isEmptyTextSource item.Label then
                    ctx.Defects.Add(
                        PreEmitDefect.ButtonMenuInvalid(n.Id, sprintf "menu[%d].label must be non-empty" i)
                    )

                match item.Icon with
                | Some icon when System.String.IsNullOrWhiteSpace icon ->
                    ctx.Defects.Add(
                        PreEmitDefect.ButtonMenuInvalid(n.Id, sprintf "menu[%d].icon must be non-empty when present" i)
                    )
                | _ -> ())
        | NodeKind.Toggle _ -> ()
        | NodeKind.Chart spec -> ChartRules.check ctx n spec
        // The other visualisations are leaves with no pre-emit invariants yet.
        | NodeKind.Map _ -> ()
        | NodeKind.Custom spec -> CompositionRules.custom ctx n spec
        | NodeKind.ErrorBoundary spec ->
            // The boundary's `Child` + `Fallback`
            // subtrees both participate in the tree-wide NodeId uniqueness
            // check + empty-id surface. Nested boundaries are permitted —
            // each inner boundary's child + fallback walks normally. No
            // boundary-specific defect at v1 (the AI may legitimately emit
            // structurally identical child + fallback shapes during
            // exploratory authoring).
            walk spec.Child
            walk spec.Fallback
        | NodeKind.Switch spec -> CompositionRules.switch ctx walk n spec
        | NodeKind.FragmentDecl spec ->
            // The decl's `Body` participates in the
            // tree-wide NodeId uniqueness check. Note that uniqueness here
            // is *pre-expansion* — at render time the renderer namespaces
            // interior ids by the ref's id, so the same body referenced by
            // two refs produces DOM-unique ids without an authoring
            // duplicate. Name-level uniqueness + unresolved/cyclic ref
            // checks are AST-walk concerns and live in the validator
            // (FUARAN056 / FUARAN057 / FUARAN058).
            walk spec.Body
        // A fragment reference's slot arguments are part of the document that
        // carries them (§8.1, Phase 2858): their ids share its one id space and
        // every rule judges them. The referenced BODY is the boundary, and it
        // is not held here.
        | NodeKind.FragmentRef _ ->
            NodeChildren.children (set [ NodeChildren.Position.Argument ]) n
            |> List.iter walk
        // Mount (§4o) is an opaque isolation boundary — the guest interior is
        // a separate scope with its own id space, produced host-side by the
        // guest loader, so it is not walked into the host tree's NodeId
        // uniqueness check. The mount node's own id was already recorded via
        // `recordNodeId n.Id`.
        | NodeKind.Mount _ -> ()

        // The state alternatives (`state.onEmpty`, `state.onLoading`) are
        // members of the node object, so they are part of the document
        // (§8.1, §27.8.2): walked like any subtree, for every rule, after the
        // kind, in member order.
        match n.State with
        | Some sb ->
            sb.OnEmpty |> Option.iter walk
            sb.OnLoading |> Option.iter walk
        | None -> ()

    walk node

    // FUARAN-DUP-ID — every id held more than once, ONE finding at each
    // occurrence after the first, in document order, located at that
    // occurrence (§27.8.2): the count of findings is the count of nodes to
    // change. Each carries the id and its total count. Raised here rather
    // than among the cross-tree rules because only the walk knows where each
    // occurrence is; it is the first of them in report order, as it was.
    for KeyValue(id, paths) in occurrences do
        for k in 1 .. paths.Count - 1 do
            raisedBy[defects.Count] <- (id, paths[k])
            defects.Add(PreEmitDefect.DuplicateNodeId(id, paths.Count))
    // FUARAN162 — the serialized size, measured once, after the
    // walk, and only over a tree the walk completed (see `HostLimitMeter.Finish`).
    match meter with
    | Some m -> m.Finish(node, not depthReported)
    | None -> ()

    // The cross-tree rules, in report order. Each finding is raised by a fact,
    // and the fact's holder is the occurrence that raised it (§27.8.2): a node
    // the walk visited, so the finding is located there. A fact held where the
    // walk does not go (a `Mount` input's tree) locates nothing.
    let holderOf (fact: objnull) : obj option =
        match fact with
        | null -> None
        | fact ->
            match acc.Holders.TryGetValue fact with
            | true, holder -> Some holder
            | false, _ ->
                holders
                |> Option.bind (fun hs ->
                    match hs.TryGetValue fact with
                    | true, holder -> Some holder
                    | false, _ -> None)

    for rule in CrossTreeRules.all do
        for d, fact in rule treeFacts acc options do
            match holderOf fact with
            | Some holder ->
                match visits.TryGetValue holder with
                | true, visit -> raisedBy[defects.Count] <- visit
                | false, _ -> ()
            | None -> ()

            defects.Add d

    // FUARAN158-162 — appended last, so every finding a tree
    // produced before the host declared a budget keeps its position.
    match meter with
    | Some m ->
        for breach in m.Breaches do
            defects.Add(hostLimitDefect m.Limits.Identity breach)
    | None -> ()

    { Defects = List.ofSeq defects
      GroundingSlots = ctx.GroundingSlots
      RaisedBy = raisedBy }

let private asResult (defects: PreEmitDefect list) : Result<unit, PreEmitDefect list> =
    if List.isEmpty defects then Ok() else Error defects

/// `validateWith` over binding facts the caller already holds — so a caller that
/// also reads the wiring graph, the structural query or the binding-check report
/// walks the tree's bindings ONCE (`BindingWalk.collectFacts`) and reads that
/// walk every way it needs.
///
/// `facts` MUST be `BindingWalk.collectFacts node` for this same `node`: the
/// cross-tree rules judge the facts, the per-node rules judge the tree, and
/// facts from another tree make the two disagree. Under that precondition the
/// result is exactly `validateWith options node`'s.
let validateWithFacts
    (options: ValidateOptions)
    (facts: BindingWalk.TreeFacts)
    (node: Node<'Msg>)
    : Result<unit, PreEmitDefect list> =
    (validateLocated options facts.Bindings None node).Defects |> asResult

/// Walk `node` under `options` and surface every pre-emit defect — the one entry
/// point every other `validate*` name is a preset of. Combine freely: a transport
/// walk under a narrowed policy with a registry is one record, not a missing
/// overload.
let validateWith (options: ValidateOptions) (node: Node<'Msg>) : Result<unit, PreEmitDefect list> =
    (validateLocated options (BindingWalk.collect node) None node).Defects
    |> asResult

// ─── The page-document mode (Phase 2522, WIRE_FORMAT §32) ────────────────────
//
// A page document is a tree plus a sidecar of requests keyed by string, and its
// safety rests on two rules the ordinary walk does not judge, because an
// ordinary tree may legitimately carry its own rows: every data-bearing slot is
// a `Binding.Query` naming a request in the sidecar (FUARAN166), and no
// data-bearing slot carries inline data (FUARAN167). The data-bearing slots are
// the four kinds' value-carrying positions and no others; a `Text` bound to a
// query is a label, and the document's decoder already holds every query in the
// tree to the sidecar.

/// What a binding is, as the page rules name it.
/// A `Static` here is the empty one: `pageSlotDefects` judges a valued `Static`
/// as inline rows (FUARAN167) before asking this.
let private pageBindingFound (b: Binding<'T>) : string =
    match b with
    | Binding.Static _ -> "an empty Static binding"
    | Binding.Query(name, _, _) -> "a Query on '" + name + "', which names no request in the sidecar"
    | other -> bindingCaseName other

/// The page rules over ONE node's data-bearing slots.
let private pageSlotDefects (requestKeys: Set<string>) (n: Node<'Msg>) : PreEmitDefect list =
    let kind = wireKindName n.Kind

    let judge (slot: string) (b: Binding<'T>) : PreEmitDefect list =
        match b with
        | Binding.Query(name, _, _) when Set.contains name requestKeys -> []
        | Binding.Static(Some _) -> [ PreEmitDefect.PageInlineRows(n.Id, kind, slot) ]
        | other -> [ PreEmitDefect.PageSourceNotRequest(n.Id, kind, slot, pageBindingFound other) ]

    match n.Kind with
    | NodeKind.Chart spec -> judge "source" spec.Source
    | NodeKind.Sparkline spec -> judge "source" spec.Source
    | NodeKind.Metric spec ->
        judge "value" spec.Value
        @ (spec.Trend |> Option.map (judge "trend") |> Option.defaultValue [])
        @ (spec.Comparisons
           |> List.mapi (fun i c -> judge (sprintf "comparisons[%d].value" i) c.Value)
           |> List.concat)
    | NodeKind.DataGrid spec ->
        // A grid holding `staticRows` is one inline-data finding, not two: its
        // `source` is then the empty slot the static form leaves.
        let rows =
            match spec.StaticRows with
            | Some _ -> [ PreEmitDefect.PageInlineRows(n.Id, kind, "staticRows") ]
            | None -> judge "source" spec.Source

        rows
        @ (spec.RowTotal |> Option.map (judge "rowTotal") |> Option.defaultValue [])
    | _ -> []

/// The two page-document rules alone (FUARAN166, FUARAN167), over every node the
/// tree holds at any position — the ordered children, the arms, the state
/// alternatives, the fallback and slot arguments — in depth-first pre-order.
/// `requestKeys` is the page's sidecar key set.
let pageRuleDefects (requestKeys: Set<string>) (node: Node<'Msg>) : PreEmitDefect list =
    let acc = ResizeArray<PreEmitDefect>()

    let rec walk (n: Node<'Msg>) =
        acc.AddRange(pageSlotDefects requestKeys n)
        NodeChildren.children NodeChildren.Reach.keyed n |> List.iter walk

    walk node
    List.ofSeq acc

/// Every `Chart` of a tree by node id, at any position the tree holds a node
/// (Phase 3014): the chart a page projection names is found here, by the rules
/// and by the computation alike. An id held twice keeps its first chart in walk
/// order.
let chartsById (node: Node<'Msg>) : Map<string, ChartSpec<'Msg>> =
    let rec walk (acc: Map<string, ChartSpec<'Msg>>) (n: Node<'Msg>) =
        let acc =
            match n.Kind with
            | NodeKind.Chart spec when not (Map.containsKey n.Id acc) -> Map.add n.Id spec acc
            | _ -> acc

        NodeChildren.children NodeChildren.Reach.keyed n |> List.fold walk acc

    walk Map.empty node

/// The projection rules (Phase 3014, Phase 3368, WIRE_FORMAT §32.10): each of a
/// page's projections, in key order. `requestKeys` is the page's sidecar keys of
/// every kind but `projection`; `projections` the projection requests by key.
/// For `sum`, `distinct` and `difference`: FUARAN181 when `node` is not a chart
/// bound to `source` (and nothing further is asked of that projection), then for
/// each column it names, in the order written, FUARAN182 when the chart does not
/// declare it and FUARAN183 when a number is read off its `xField`. For
/// `pipeline` (read through no chart): FUARAN220 when `source` is not in
/// `requestKeys`, FUARAN221 for each step outside `ProjectionPipeline.admittedVerbs`
/// in step order, and FUARAN222 when `steps` exceeds `ProjectionPipeline.MaxSteps`.
let projectionDefects
    (requestKeys: Set<string>)
    (projections: (string * PageProjection) list)
    (node: Node<'Msg>)
    : PreEmitDefect list =
    let charts = chartsById node

    let kindName (k: ProjectionKind) =
        match k with
        | ProjectionKind.Sum _ -> "sum"
        | ProjectionKind.Distinct _ -> "distinct"
        | ProjectionKind.Difference _ -> "difference"
        | ProjectionKind.Pipeline _ -> "pipeline"
        | ProjectionKind.Notes _ -> "notes"
        | ProjectionKind.Complete _ -> "complete"

    projections
    |> List.sortWith (fun (a, _) (b, _) -> System.String.CompareOrdinal(a, b))
    |> List.collect (fun (key, p) ->
        match p.Kind with
        | ProjectionKind.Pipeline(steps, _) ->
            let sourceDefects =
                if Set.contains p.Source requestKeys then
                    []
                else
                    [ PreEmitDefect.ProjectionPipelineSourceInvalid(key, p.Source) ]

            let verbDefects =
                steps
                |> List.choose (fun step ->
                    let verb = ProjectionPipeline.verbOf step

                    if Set.contains verb ProjectionPipeline.admittedVerbs then
                        None
                    else
                        Some(PreEmitDefect.ProjectionPipelineVerbDisallowed(key, verb)))

            let boundDefects =
                if steps.Length > ProjectionPipeline.MaxSteps then
                    [ PreEmitDefect.ProjectionPipelineBoundExceeded(key, steps.Length, ProjectionPipeline.MaxSteps) ]
                else
                    []

            sourceDefects @ verbDefects @ boundDefects
        | ProjectionKind.Notes _
        | ProjectionKind.Complete _ ->
            if Set.contains p.Source requestKeys then
                []
            else
                [ PreEmitDefect.ProjectionAccountSourceInvalid(key, kindName p.Kind, p.Source) ]
        | ProjectionKind.Sum _
        | ProjectionKind.Distinct _
        | ProjectionKind.Difference _ ->
            let nodeId = defaultArg p.Node ""

            let bound =
                match p.Node |> Option.bind (fun id -> Map.tryFind id charts) with
                | Some spec ->
                    match spec.Source with
                    | Binding.Query(name, _, _) when name = p.Source && Set.contains p.Source requestKeys -> Some spec
                    | _ -> None
                | _ -> None

            match bound with
            | None -> [ PreEmitDefect.ProjectionSourceUnbound(key, nodeId, p.Source) ]
            | Some spec ->
                let series = ChartColumns.series spec

                let judge (numeric: bool) (operand: ProjectionOperand) =
                    match operand with
                    | ProjectionOperand.Field name when name = spec.XField && not (List.contains name series) ->
                        if numeric then
                            [ PreEmitDefect.ProjectionFieldNotNumeric(key, nodeId, name, kindName p.Kind) ]
                        else
                            []
                    | ProjectionOperand.Field name when not (List.contains name series) ->
                        [ PreEmitDefect.ProjectionFieldUndeclared(key, nodeId, name) ]
                    | ProjectionOperand.Series index when not (List.isEmpty series) && index >= series.Length ->
                        [ PreEmitDefect.ProjectionFieldUndeclared(key, nodeId, sprintf "series[%d]" index) ]
                    | _ -> []

                match p.Kind with
                | ProjectionKind.Sum operand -> judge true operand
                | ProjectionKind.Distinct operand -> judge false operand
                | ProjectionKind.Difference(from, toward, _) -> judge true from @ judge true toward
                | ProjectionKind.Pipeline _
                | ProjectionKind.Notes _
                | ProjectionKind.Complete _ -> [])

/// The page-document mode: `validateWith options` over the tree, then the two
/// page rules (`pageRuleDefects`) under the page's sidecar key set, every
/// defect of both in one list.
///
/// Phase 3014 — inside a page, a `Query`'s `dependsOn` names PAGE PARAMETERS,
/// state keys and filter names alike (WIRE_FORMAT §32.1), so the ordinary
/// walk's FUARAN075, which reads it as a filter edge a chip must declare, is not
/// raised for it here. A `Transform` param read from a filter keeps the rule: it
/// is a filter edge in a page as everywhere else.
let validatePage
    (options: ValidateOptions)
    (requestKeys: Set<string>)
    (node: Node<'Msg>)
    : Result<unit, PreEmitDefect list> =
    let facts = BindingWalk.collect node

    let edges (pick: BindingWalk.BindingUse -> string list) =
        facts.Uses
        |> List.collect (fun u -> pick u.Use |> List.map (fun name -> u.Reader, name))
        |> Set.ofList

    let pageParameters =
        Set.difference
            (edges (function
                | BindingWalk.BindingUse.Query(_, dependsOn) -> dependsOn
                | _ -> []))
            (edges (function
                | BindingWalk.BindingUse.TransformParamFilter name -> [ name ]
                | _ -> []))

    let ordinary =
        (validateLocated options facts None node).Defects
        |> List.filter (function
            | PreEmitDefect.DanglingFilterReference(reader, name) -> not (Set.contains (reader, name) pageParameters)
            | _ -> true)

    asResult (ordinary @ pageRuleDefects requestKeys node)


/// Walk `node` (depth-first, pre-order) and surface every pre-emit defect.
/// Returns `Ok ()` on a clean tree; `Error defects` carries every defect
/// found (NOT short-circuited on the first one) so the AI can repair the
/// tree in a single turn rather than discovering defects one at a time.
let validate (node: Node<'Msg>) : Result<unit, PreEmitDefect list> =
    validateWith ValidateOptions.defaults node

/// `validate` + custom-prop schema enforcement (**FUARAN068**): every
/// `NodeKind.Custom` whose `(moduleId, componentId)` is registered has its
/// prop bag checked against the declared `PropSchema` via
/// `CustomRegistry.ValidateProps` — the shipped path that makes a registered
/// custom kind validated like a built-in, instead of a surface the host must
/// remember to call separately. An UNregistered custom kind passes untouched
/// (the registry only speaks for what it knows); a host with no registry
/// keeps calling the plain `validate`.
let validateWithRegistry (registry: CustomRegistry) (node: Node<'Msg>) : Result<unit, PreEmitDefect list> =
    validateWith
        { ValidateOptions.defaults with
            Registry = Some registry }
        node

/// `validate` + the **FUARAN104** kind-admission lint (Phase 1020): every node
/// whose wire discriminator falls outside `policy` is reported, so an authoring
/// host learns before emit that the deployment it names will refuse the tree.
///
/// **Advisory here; the decode boundary is the enforcement point.** A tree that
/// passes this has not been admitted by anything — it has merely not been
/// refused by a walk the emitter chose to run. The claim "this deployment's wire
/// boundary admits no escape hatches" is made by
/// `JsonDecode.decodeNodeWithPolicy`, on the receiving side, over bytes rather
/// than over a tree the same process built.
let validateWithPolicy (policy: DecodePolicy) (node: Node<'Msg>) : Result<unit, PreEmitDefect list> =
    validateWith
        { ValidateOptions.defaults with
            Policy = policy }
        node

/// `validateWithRegistry` + the kind-admission lint — the both-declared form.
/// A profile that excludes only part of the guest boundary (`Mount` but not
/// `Custom`, say) still wants its registered custom kinds prop-checked, and
/// making the host pick one of the two walks would leave whichever it dropped
/// unrun.
let validateWithRegistryAndPolicy
    (registry: CustomRegistry)
    (policy: DecodePolicy)
    (node: Node<'Msg>)
    : Result<unit, PreEmitDefect list> =
    validateWith
        { ValidateOptions.defaults with
            Registry = Some registry
            Policy = policy }
        node

/// `validate` + the **FUARAN112** wire-lossy-closure lint (Phase 577): every
/// `Action.Dispatch`, `Action.Call(onResult = Some _)` and
/// `Action.ReadFileBody(onRead = Some _)` in the tree is reported, because each
/// carries host code the canonical encoder renders as `"<closure>"`.
///
/// **Call this when the tree is bound for the wire, and only then.** The flag is
/// not a strictness dial: it is the caller stating that the tree will be
/// serialised, which is the fact the rule needs and cannot derive. A tree
/// rendered in process by the Fable host keeps its closures and is correct;
/// `validate` says nothing about them, deliberately.
///
/// **Advisory here; the refusal lives with the encoder.**
/// `CanonicalJson.encodeNodeForTransport` returns `Error` on exactly this set,
/// at the moment of encoding, which is where the loss would actually happen. A
/// tree that passes this has not been proved wire-faithful — it has merely not
/// been refused by a walk the author chose to run.
let validateForTransport (node: Node<'Msg>) : Result<unit, PreEmitDefect list> =
    validateWith
        { ValidateOptions.defaults with
            ForTransport = true }
        node

/// `validate` + the host emission budget (**FUARAN158-162**, Phase 1817): every
/// limit `meter` declares is measured on the SAME walk that finds every other
/// defect, and each one exceeded is reported naming the limit, the measured
/// value and the first offending node — so an emitter repairs from the message
/// alone.
///
/// The meter is the caller's so the caller can read what was USED as well as
/// what was exceeded (`meter.Measurement`) — "312 of 400 nodes" is how an
/// emitter learns how close it came. One meter measures one tree; create a
/// fresh one per call.
///
/// Emission limits protect a reader from an HONEST tree that is more than this
/// host renders well; they neither replace nor loosen the decode-side
/// `WireLimits`, which protect it from a hostile one (see `HostLimits.fs`).
let validateWithMeter (meter: HostLimitMeter) (node: Node<'Msg>) : Result<unit, PreEmitDefect list> =
    validateWith
        { ValidateOptions.defaults with
            Meter = Some meter }
        node

/// `validateWithMeter` over a fresh meter for `limits`. Under
/// `HostLimits.unbounded` the result is byte-for-byte `validate`'s.
let validateWithLimits (limits: HostLimits) (node: Node<'Msg>) : Result<unit, PreEmitDefect list> =
    validateWithMeter (HostLimitMeter limits) node

// ── Phase 2312 — the pre-emit walk as Core sees it ──────────────────────────
//
// A pre-emit defect enters the tier's one finding shape (`Finding`) here, and
// leaves for Core only through `Finding.toCore`. The recipe certification and
// the fast-path law support drive Core's `verifyFunction` with this walk as
// their validity oracle; both read it through `ruleFamily` / `toDefect`, never
// through a lowering of their own.

/// The code-table arguments that name the node a defect is about, most specific
/// first. A finding about a repetition names the later occurrence it is raised
/// at (`secondNodeId`), never the first. A defect naming none (an empty id) names
/// no node.
let private nodeArguments =
    [ "nodeId"; "readerNodeId"; "declaringNodeId"; "secondNodeId" ]

/// A pre-emit defect in the tier's one finding shape, located at the node its
/// code-table arguments name (`None` when it names none). The code, severity and
/// message are exactly `describe`'s.
let findingOf (d: PreEmitDefect) : Finding<string option> =
    let _, args = describeArgs d
    let code, severity, message = describe d

    { Code = code
      Severity = severity
      Location =
        nodeArguments
        |> List.tryPick (fun name -> List.tryFind (fst >> (=) name) args |> Option.map snd)
      Message = message
      Remedy = None
      AvailableFields = None }

/// The JSONPath of the node occurrence that raised defect `i` of a walk, in the
/// canonical wire document (WIRE_FORMAT §27.8.2, §29.3). A finding raised while
/// the walk visited a node is at that visit's path, and a finding a cross-tree
/// rule judged from a fact is at the occurrence holding the fact: two nodes
/// sharing an id are two occurrences, and the one that raised it is the one
/// named. Nothing is looked up by id. `None` where no visited occurrence raised
/// it (a fact held inside a `Mount` input's tree), or where the occurrence that
/// raised it is not the node the finding names.
let private occurrenceOf (walked: Walked) (i: int) (d: PreEmitDefect) : string option =
    match walked.RaisedBy.TryGetValue i with
    | true, (visited, path) ->
        match (findingOf d).Location with
        | Some id when id <> visited -> None
        | _ -> path
    | false, _ -> None

/// `validate`, with each defect located: every pre-emit defect of `node` under
/// the default options, in report order, beside the JSONPath of the node
/// occurrence that raised it (see WIRE_FORMAT §27.8.2), a finding judged across
/// the tree included. `None` only where no occurrence of the document raised it
/// (see `occurrenceOf`). The defects are exactly `validate`'s.
let validateWithPaths (node: Node<'Msg>) : (PreEmitDefect * string option) list =
    let facts, holders = BindingWalk.collectHeld node
    let walked = validateLocated ValidateOptions.defaults facts (Some holders) node

    walked.Defects |> List.mapi (fun i d -> d, occurrenceOf walked i d)

/// A pre-emit defect as Core's `Defect`, its node read through `locate` — the
/// one lowering (`Finding.toCore` over `findingOf`), for a caller that keys
/// nodes other than by the raw id string.
let toDefect (locate: string option -> 'Id option) (d: PreEmitDefect) : Defect<'Id> =
    (Finding.toCore locate (findingOf d)).Defect

/// The pre-emit walk as ONE Core rule family over the tree, its findings lowered
/// by `toDefect locate` — the validity oracle Core's `verifyFunction` drives. The
/// witness is unused: the walk reaches every node the language holds, keyed
/// positions included, which a structural witness does not report.
let ruleFamily<'Msg, 'Id> (locate: string option -> 'Id option) : RuleFamily<Node<'Msg>, 'Id> =
    Validator.wholeTree "Fuaran.UI.PreEmitValidate" (fun _ root ->
        match validate root with
        | Ok() -> []
        | Error defects -> defects |> List.map (toDefect locate))

// ── Phase 1889 — the binding-check report: every chart and grid, graded ──
//
// FUARAN086 / FUARAN087 / FUARAN097 / FUARAN114 already refuse a chart or grid
// whose column references its own source provably cannot satisfy (Phases 640,
// 882, 1149, widened to the whole pipeline by 1486). What `validate` cannot say
// is the other half of the same fact: WHICH readers it judged, and which it
// stood down over. A reader over a `Query`, a `State`, a `Ref` with no declared
// schema or a `pivot` passes `validate` exactly as a proven-correct one does, so
// "no finding" read two ways. This report separates them.
//
// It is a REPORT beside `validate`, not a new rule inside it: it mints no code
// and changes no verdict. Every diagnostic it carries IS one of `validate`'s
// own findings, located — a JSONPath into the canonical wire document naming
// the slot the author wrote (`$.kind.children[1].kind.yFields[0]`) — and
// accompanied by the schema the source does produce, typed. A model repairing a
// binding by name needs both; the finding alone names the node, not the slot.
//
// Paths address the canonical wire document (`Generated.encodeNodeJson`) a host
// actually receives, whatever container kinds sit above the reader. Since
// Phase 2054 they are computed without encoding it: the node's path from the
// tree's own held positions, and the slot from the rule that raised the
// finding, at the moment it raised it.

/// Why a reader's column references could not be judged. Each case is a
/// statement about the SOURCE, never about the reader — the reader is not
/// refused, and nothing here is a defect.
[<RequireQualifiedAccess>]
type UncheckedReason =
    /// The source is a Transform whose produced column set is OPEN: a
    /// `DataSource.Ref` this validator has no host to resolve, or a `pivot`
    /// whose value columns are named by the data. `why` is the walk's own
    /// account (`Fuaran.Compute.SchemaWalk.reason`).
    | OpenSchema of why: string
    /// The source is a LIVE Transform: its embedded table is a decode-time
    /// snapshot, not a statement about the rows a later write will carry.
    | LiveSource
    /// The source is not a Transform at all — a `Query`, `State`, `Static`,
    /// `Selection`, … — so there is no static schema to derive. `sourceKind` is
    /// the source binding's wire `$type`.
    | NoStaticSchema of sourceKind: string
    /// A `DataGrid` carrying `staticRows`: its rows are in the tree, and no
    /// source is read.
    | StaticRows

/// How far a reader's column references were judged.
[<RequireQualifiedAccess>]
type BindingGrade =
    /// The produced column set is CLOSED: every reference was judged, and an
    /// absence is a fact.
    | Checked
    /// Nothing negative can be said about this reader; it is never refused.
    | Unchecked of UncheckedReason

/// One column of the schema a source produces. `Type` is the column-type tag
/// (`int`, `float`, `decimal`, `bool`, `string`, `date`, `timestamp`), or `None` where
/// the type is data-dependent (a `derive` the typer cannot decide).
type ProducedColumn = { Name: string; Type: string option }

/// One of `validate`'s findings about a reader, located in the wire document.
type BindingDiagnostic =
    {
        Code: string
        Severity: Severity
        Message: string
        /// JSONPath of the slot the finding is about — the `xField`, the
        /// `yFields` entry, the column's `field`, or the `rowKeyField`.
        Path: string
        Defect: PreEmitDefect
    }

/// One chart or grid, its grade, and what `validate` found about it.
type BindingCheck =
    {
        NodeId: string
        /// The reader's kind: `Chart` or `DataGrid`.
        Reader: string
        /// JSONPath of the reader's `source` slot (for a `staticRows` grid, of
        /// the `staticRows` slot).
        Path: string
        Grade: BindingGrade
        /// The columns the source produces, in schema order: the whole set when
        /// `Checked`, the visible part of an open set otherwise (empty when there
        /// is no schema at all).
        Produced: ProducedColumn list
        Diagnostics: BindingDiagnostic list
    }

let private jField (key: string) (v: JVal) : JVal option =
    match v with
    | JObj members -> members |> List.tryFind (fun (k, _) -> k = key) |> Option.map snd
    | _ -> None

/// Every Chart / DataGrid node in `node`, in canonical-document order, with the
/// JSONPath of its node object. Read off the typed tree rather than off an
/// encoding of it: the report used to encode the whole tree and walk the
/// document only to learn these paths.
let private readerNodes (node: Node<'Msg>) : (string * string * string * Node<'Msg>) list =
    let found = ResizeArray<string * string * string * Node<'Msg>>()

    let rec go (path: string) (n: Node<'Msg>) =
        match n.Kind with
        | NodeKind.Chart _ -> found.Add(n.Id, "Chart", path, n)
        | NodeKind.DataGrid _ -> found.Add(n.Id, "DataGrid", path, n)
        | _ -> ()

        for step, held in wirePositions n do
            go (path + step) held

    go "$" node
    List.ofSeq found

/// The `$type` of a reader's `source` binding as the wire spells it — read from
/// the canonical encoding of the reader's own kind, so the spelling has one
/// author. Only a reader with no static schema reaches this.
let private sourceWireType (kind: NodeKind<'Msg>) : string =
    match
        Generated.encodeNodeKindJson kind
        |> jField "source"
        |> Option.bind (jField "$type")
    with
    | Some(JStr t) -> t
    | _ -> "absent"

/// The column-grounding findings a binding-check diagnostic can carry, with the
/// reader kind each one is raised on.
let private groundingReader (d: PreEmitDefect) : (string * string) option =
    match d with
    | PreEmitDefect.ChartFieldUngrounded(n, _, _)
    | PreEmitDefect.ChartFieldTypeMismatch(n, _, _)
    | PreEmitDefect.ChartTemporalXNotDate(n, _, _)
    | PreEmitDefect.ChartWithheldFieldNotBoolean(n, _, _) -> Some(n, "Chart")
    | PreEmitDefect.GridFieldUngrounded(n, _, _)
    | PreEmitDefect.PillFieldUngrounded(n, _, _, _) -> Some(n, "DataGrid")
    | _ -> None

/// `bindingChecks` over binding facts the caller already holds — the report,
/// `validateWithFacts`, the wiring graph and the structural query can all read
/// one `BindingWalk.collectFacts` walk. `facts` MUST be that walk over this same
/// `node`; under that precondition the result is exactly `bindingChecks node`'s.
let bindingChecksWithFacts (facts: BindingWalk.TreeFacts) (node: Node<'Msg>) : BindingCheck list =
    let sites = sourceSitesOf facts.Bindings
    let walked = validateLocated ValidateOptions.defaults facts.Bindings None node

    // Each grounding finding, located at the slot its rule named when it raised
    // it, under the occurrence whose visit raised it (Phase 2252: the rules judge
    // every occurrence of a repeated reader id) — grouped by the reader it
    // names, in report order within a reader.
    let byReader =
        System.Collections.Generic.Dictionary<string * string, ResizeArray<PreEmitDefect * string option * string>>()

    walked.Defects
    |> List.iteri (fun i d ->
        match groundingReader d, walked.GroundingSlots.TryGetValue i with
        | Some key, (true, slot) ->
            let occurrence = occurrenceOf walked i d

            match byReader.TryGetValue key with
            | true, found -> found.Add(d, occurrence, slot)
            | false, _ ->
                let found = ResizeArray()
                found.Add(d, occurrence, slot)
                byReader[key] <- found
        | _ -> ())

    let produced (knowledge: SchemaKnowledge) : ProducedColumn list =
        SchemaWalk.columns knowledge
        |> List.map (fun c ->
            { Name = c.Name
              Type = c.Type |> Option.map ColumnType.tag })

    let readers = readerNodes node

    let seen = System.Collections.Generic.HashSet<string>()

    readers
    |> List.filter (fun (id, _, _, _) -> seen.Add id)
    |> List.map (fun (id, reader, path, n) ->
        let kindPath = path + ".kind"

        let staticRows =
            match n.Kind with
            | NodeKind.DataGrid g -> g.StaticRows.IsSome
            | _ -> false

        let grade, columns =
            if staticRows then
                BindingGrade.Unchecked UncheckedReason.StaticRows, []
            else
                match Map.tryFind id sites with
                | Some site when site.IsLive -> BindingGrade.Unchecked UncheckedReason.LiveSource, []
                | Some site ->
                    let knowledge = producedSchema site.Source site.Pipeline

                    match SchemaWalk.reason knowledge with
                    | None -> BindingGrade.Checked, produced knowledge
                    | Some why -> BindingGrade.Unchecked(UncheckedReason.OpenSchema why), produced knowledge
                | None -> BindingGrade.Unchecked(UncheckedReason.NoStaticSchema(sourceWireType n.Kind)), []

        let diagnostics =
            match byReader.TryGetValue((id, reader)) with
            | true, found ->
                found
                |> Seq.map (fun (d, occurrence, slot) ->
                    let code, severity, message = describe d

                    { Code = code
                      Severity = severity
                      Message = message
                      Path = defaultArg occurrence path + ".kind." + slot
                      Defect = d })
                |> List.ofSeq
            | false, _ -> []

        { NodeId = id
          Reader = reader
          Path = kindPath + (if staticRows then ".staticRows" else ".source")
          Grade = grade
          Produced = columns
          Diagnostics = diagnostics })

/// Every chart and grid in `node`, graded, with `validate`'s findings about each
/// located by JSONPath and paired with the schema its source produces.
///
/// A reader is `Checked` exactly when the FUARAN086 / FUARAN114 rules could
/// judge it — the same window, reached through the same site enumeration — so
/// the report and the rules cannot disagree about which readers were judged. A
/// repeated node id is reported once, at its first occurrence, whose source the
/// rules read; a finding the rules raise on a later occurrence is located at
/// that occurrence's own slot.
let bindingChecks (node: Node<'Msg>) : BindingCheck list =
    bindingChecksWithFacts (BindingWalk.collectFacts node) node
