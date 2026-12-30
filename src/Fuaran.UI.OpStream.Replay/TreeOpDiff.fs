namespace Fuaran.UI.OpStream.Replay

open System.Collections.Generic
open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Ops.Types
open Fuaran.UI.Ops.Introspect
open Fuaran.UI.OpStream.Abstractions

// ============================================================================
//  TreeOpDiff — the **TreeOp-emitting** tree diff (Phase 152; on Fuaran.Core's
//  `Diff` since Phase 2304).
//
//  The inverse of `Apply.apply`: given two `Node<'Msg>` snapshots, produce a
//  `TreeOp<'Msg> list` that, folded through the apply engine against the old
//  tree, reconstructs the new one. The server-driven step, the Program driver,
//  the DAG merge's replay delta and the undo witness all read it.
//
//  **Round-trip contract (the acceptance test):**
//    fold Apply.apply a (diff a b)  ≡  b   (canonical-JSON equality)
//  Closure-safe equality is canonical-JSON equality (closures render as the
//  `"<closure>"` sentinel) — NOT F# structural equality, which a
//  closure-bearing kind does not support.
//
//  **The diff is Core's (Phase 2304).** This file holds no diff algorithm of
//  its own. The SCRIPT is `Fuaran.Core.Diff.toOpsContainedWith` over the
//  tier's witnesses (`Introspect.nodeWitness` / `idWitness`), the canonical
//  node encoder over each node's childless shell, and the apply engine's own
//  container predicate (a kind holds children iff `getChildren` answers). So
//  Core's `Diff` theorems are the UI script's: a survivor that changed parent
//  is relocated by `MoveNode` — never removed and re-sent — removals come
//  last, and the order is applyable by construction (D103's placement rule:
//  a node that becomes or stays a container is rewritten first, a node that
//  becomes a leaf last, once its children have left).
//
//  What is genuinely the tier's is the LOWERING of that script onto `TreeOp`:
//    - `InsertChild` / `MoveNode` / `RemoveNode` / `ReorderChildren` map one
//      to one. Core inserts an added region top-down as childless shells; a
//      region with no survivor below it is emitted as ONE `InsertChild`
//      carrying the whole new subtree, which is what those shell inserts
//      build (each appends under its after-parent in after-order, and none of
//      those parents needs a reorder), in one op.
//    - `UpdateNode` (a survivor whose own content changed) has no `TreeOp`
//      spelling, so it lowers to the vertical ops: field-level `UpdateProp` /
//      `ReplaceBinding` where they reproduce the kind (propose-then-verify,
//      below), else the `EditNode` floor — carrying the children the node
//      HOLDS at that point of the script, which is what Core's `UpdateNode`
//      keeps — then `UpdateState` when the state moved, and the style edit;
//      `UpdateAccessibility` and `UpdateTooltip` last, each when its trait
//      moved (Phase 2527).
//    - a style change is ALWAYS field-level (Phase 2291): `PatchStyle` naming
//      the fields that moved, and the whole-record `UpdateStyle` only when
//      every one of them did (`styleEdit` below).
//
//  Core's refusals are the tier's by name (`tryDiff`): a tree that carries an
//  id twice is `DuplicateNodeId`, the apply engine's name for the same defect.
//  Two roots with different ids are NOT a refusal here: `ReplaceRoot` is the
//  one op that may swap the root id, and it is what every conformant host's
//  diff emits for that pair (the corpus `diff/goldens.json`).
//
//  **Closure-blindness (documented limitation, inherited).** A changed
//  `Action` / `Binding` closure that renders identically emits **no** op —
//  closures are the `"<closure>"` sentinel in the canonical shell, so two
//  nodes differing only in closure identity compare equal. Correct for the
//  DOM (identical markup); a consumer that cares about closure identity must
//  know this boundary.
//
//  **`visible` and `fallback` (documented limitation).** Both are on the
//  canonical surface and no `TreeOp` sets either, so an edit of one falls to the
//  `EditNode` floor, which reinstates the kind and leaves the slot as it was.
//  `ReplaceRoot` is the only op that reaches them, wholesale.
//
//  **What is NOT acceptable is a caller that cannot tell.** Phase 1526 set this
//  rule for the DAG merge, which took this diff as a merge node's replay delta
//  and replayed it before minting. Since Phase 2645 a merge node records its
//  reconciliation script instead of a diff, and `DagMerge.mergeDag` replays that
//  script and refuses the node when it does not reach the derived tree.
//
//  (`Motion` / `ExtraAttributes` are omitted from the canonical surface
//  entirely, so they are invisible to the round-trip — no gap there.)
//
//  FGP 2: FSharp.Core + Fuaran.Core + Fuaran.UI + Fuaran.UI.Ops +
//  OpStream.Abstractions only (CanonicalJson for the closure-safe shell) —
//  Fable-clean, no renderer dep.
// ============================================================================

module TreeOpDiff =

    // Stage 4b of the 692-694 swap: `Node.State` / `Node.Style` are OPTIONS
    // (`None` ≡ the old empty-state / default-style records — the canonical
    // encoder omits both spellings identically). The diff must not see the two
    // spellings as different, and the `UpdateState` / `UpdateStyle` ops still
    // carry the MATERIALISED records — so normalise at the boundary and the
    // emitted op sequence for any (a, b) pair is unchanged from pre-swap.
    let private styleOf<'Msg> (n: Node<'Msg>) : SemanticStyle =
        n.Style |> Option.defaultValue Fuaran.UI.Defaults.style

    /// The op that takes a node's style from `before` to `after` (Phase 2291):
    /// nothing when the two are equal; `PatchStyle` naming exactly the fields
    /// that moved; and the whole-record `UpdateStyle` only when EVERY field
    /// moved, the one case in which the record is the edit. So a lifted stream
    /// records a restyle at the granularity it happened, and two restyles of
    /// different fields on one node carry disjoint field sets.
    let styleEdit<'Msg> (id: NodeId) (before: SemanticStyle) (after: SemanticStyle) : TreeOp<'Msg> list =
        let delta = StyleDelta.between before after

        if StyleDelta.isEmpty delta then
            []
        elif StyleDelta.isTotal delta then
            [ TreeOp.UpdateStyle(id, after) ]
        else
            [ TreeOp.PatchStyle(id, delta) ]

    let private stateOf<'Msg> (n: Node<'Msg>) : StateBehaviour<'Msg> =
        n.State |> Option.defaultValue Fuaran.UI.Defaults.stateBehaviour

    /// An absent trait is the empty record, as `Apply` stores it.
    let private accessibilityOf<'Msg> (n: Node<'Msg>) : Accessibility =
        n.Accessibility |> Option.defaultValue Fuaran.UI.Defaults.Accessibility.empty

    // ── Closure-safe fast equality guards (Phase 2821) ───────────────────────
    //
    // Each predicate returns `true` ONLY when canonical-JSON equality is
    // guaranteed (never `true` for a closure mismatch, lone-surrogate vs U+FFFD
    // edge, or NaN). Returning `false` falls through to `NodeIndex.encodeShell`,
    // so byte-identity with the shell comparison is preserved while avoiding
    // shell encodes on unchanged scalar/record fields.
    let private sameStr (x: string) (y: string) : bool = obj.ReferenceEquals(x, y) || x = y

    let private sameStrOpt (x: string option) (y: string option) : bool =
        match x, y with
        | None, None -> true
        | Some a, Some b -> sameStr a b
        | _ -> false

    let private sameTextSource (x: TextSource) (y: TextSource) : bool =
        if obj.ReferenceEquals(box x, box y) then
            true
        else
            match x, y with
            | TextSource.Literal a, TextSource.Literal b -> sameStr a b
            | TextSource.I18n(k1, a1), TextSource.I18n(k2, a2) when Map.isEmpty a1 && Map.isEmpty a2 -> sameStr k1 k2
            | _ -> false

    let private sameTextSourceOpt (x: TextSource option) (y: TextSource option) : bool =
        match x, y with
        | None, None -> true
        | Some a, Some b -> sameTextSource a b
        | _ -> false

    let private sameCellFormat (x: CellFormat) (y: CellFormat) : bool =
        if obj.ReferenceEquals(box x, box y) then
            true
        else
            match x, y with
            | CellFormat.None, CellFormat.None -> true
            | CellFormat.Number(d1, l1), CellFormat.Number(d2, l2) -> d1 = d2 && l1 = l2
            | CellFormat.Currency(c1, d1, l1), CellFormat.Currency(c2, d2, l2) -> sameStr c1 c2 && d1 = d2 && l1 = l2
            | CellFormat.Percent(d1, l1), CellFormat.Percent(d2, l2) -> d1 = d2 && l1 = l2
            | CellFormat.SignificantDigits d1, CellFormat.SignificantDigits d2 -> d1 = d2
            | CellFormat.DateTime f1, CellFormat.DateTime f2 -> sameStr f1 f2
            | CellFormat.Duration(u1, s1), CellFormat.Duration(u2, s2) -> u1 = u2 && s1 = s2
            | CellFormat.RelativeTime u1, CellFormat.RelativeTime u2 -> u1 = u2
            | _ -> false

    /// The trait ops that take `a`'s envelope to `b`'s, each only when its trait
    /// moved. Closure-safe: the traits are compared by the canonical bytes of `b`
    /// carrying each side's value, and the materialised records make an absent
    /// accessibility and an empty one the same trait. `shellB` is
    /// `NodeIndex.encodeShell b`; a node with no accessibility or tooltip drift,
    /// the common case, pays no further encoding for either trait.
    let private traitEdits<'Msg> (a: Node<'Msg>) (b: Node<'Msg>) (shellB: string) : TreeOp<'Msg> list =
        let withAccessibility (n: Node<'Msg>) =
            NodeIndex.encodeShell
                { b with
                    Accessibility = Some(accessibilityOf n) }

        [ if
              not (obj.ReferenceEquals(box a.Accessibility, box b.Accessibility))
              && (a.Accessibility.IsSome || b.Accessibility.IsSome)
              && withAccessibility a <> withAccessibility b
          then
              TreeOp.UpdateAccessibility(NodeId b.Id, accessibilityOf b)
          if
              not (sameTextSourceOpt a.Tooltip b.Tooltip)
              && NodeIndex.encodeShell { b with Tooltip = a.Tooltip } <> shellB
          then
              TreeOp.UpdateTooltip(NodeId b.Id, b.Tooltip) ]


    // ── Kept members (WIRE_FORMAT §15.8, Phase 2880; D45 q3) ────────────────
    //
    // A kept member is in the canonical encoding, so it is in the diff's equality. No op
    // names one, so a change confined to kept members has no field-level op: inside the kind
    // it takes the `EditNode` floor, the op's slot carrying the new kind's members; on the
    // node envelope (every entry not under `kind`) no op rewrites the envelope, so the node is
    // removed and re-inserted at its seat, or the root replaced. The predicates below read the
    // kind's entries and the envelope's apart, so each change reaches its own floor.
    module private Kept =
        let private kindKey = PathSegment.Key "kind"

        let isKind (path: PathSegment list, _: JVal) =
            match path with
            | k :: _ when k = kindKey -> true
            | _ -> false

        /// The node's entries on its envelope (every entry not inside `kind`).
        let envelope<'Msg> (n: Node<'Msg>) =
            Fuaran.UI.HostPrelude.KeptMembers.entries n.KeptMembers
            |> List.filter (isKind >> not)

        /// The node's entries inside its kind, rooted at the kind.
        let kind<'Msg> (n: Node<'Msg>) =
            Fuaran.UI.HostPrelude.KeptMembers.under [ kindKey ] n.KeptMembers

        /// `a`'s kind entries beside `b`'s envelope entries: a node that differs from `b` in
        /// its kind's kept members only.
        let kindOfAEnvelopeOfB<'Msg> (a: Node<'Msg>) (b: Node<'Msg>) : Fuaran.UI.HostPrelude.KeptMembers =
            if
                Fuaran.UI.HostPrelude.KeptMembers.isEmpty a.KeptMembers
                && Fuaran.UI.HostPrelude.KeptMembers.isEmpty b.KeptMembers
            then
                a.KeptMembers
            else
                Fuaran.UI.HostPrelude.KeptMembers.ofEntries (
                    (Fuaran.UI.HostPrelude.KeptMembers.entries a.KeptMembers |> List.filter isKind)
                    @ envelope b
                )

        /// An `EditNode` to `newKind`, its slot carrying `after`'s kind entries.
        let editNode<'Msg> (id: NodeId) (newKind: NodeKind<'Msg>) (after: Node<'Msg>) : KeptOp<'Msg> =
            { Op = TreeOp.EditNode(id, newKind)
              KeptMembers =
                match kind after with
                | [] -> Fuaran.UI.HostPrelude.KeptMembers.empty
                | entries ->
                    Fuaran.UI.HostPrelude.KeptMembers.ofEntries (
                        entries |> List.map (fun (p, v) -> PathSegment.Key "newKind" :: p, v)
                    ) }

    // ── Own-content comparison (Phase 2063) ─────────────────────────────────
    //
    // Every comparison below is canonical-JSON equality over CHILDLESS shells
    // (`NodeIndex.encodeShell`), and `lowerUpdate` encodes each node's shell ONCE,
    // passing `b`'s shell down to the predicates that compare against it. Two
    // facts make that equivalent to the whole-node encodings it replaced:
    //   • a node's canonical JSON is an object whose members are its fields, so
    //     swapping one non-children field changes the whole-node bytes iff it
    //     changes the childless bytes — the children member is common to both;
    //   • equal canonical JSON parses to equal members, so two nodes with equal
    //     shells have equal kind own-fields, state, style, accessibility and
    //     tooltip — neither predicate below can then be `true`.

    /// `true` when the node's **kind own-fields** changed (the kind
    /// discriminator, or a scalar/binding field of the spec — children,
    /// state, style and the traits excluded). Closure-safe: compares the
    /// childless kinds via canonical JSON with state·style·accessibility·tooltip
    /// normalised to `b`'s, so only kind drift moves the needle. When this is
    /// `false`, the kind shape is identical
    /// and a wholesale `EditNode` (which would re-send the whole subtree) is
    /// unnecessary. `shellB` is `NodeIndex.encodeShell b`.
    let private kindChanged<'Msg> (a: Node<'Msg>) (b: Node<'Msg>) (shellB: string) : bool =
        NodeIndex.encodeShell
            { a with
                State = b.State
                Style = b.Style
                Accessibility = b.Accessibility
                Tooltip = b.Tooltip
                KeptMembers = Kept.kindOfAEnvelopeOfB a b }
        <> shellB

    /// `kindChanged` over the DECLARED kind alone: both sides' kept members set to `b`'s, so
    /// a change confined to the kind's kept members does not count (Phase 2880).
    let private declaredKindChanged<'Msg> (a: Node<'Msg>) (b: Node<'Msg>) (shellB: string) : bool =
        if
            obj.ReferenceEquals(box a.Kind, box b.Kind)
            && obj.ReferenceEquals(box a.Visible, box b.Visible)
            && obj.ReferenceEquals(box a.Fallback, box b.Fallback)
        then
            false
        else
            NodeIndex.encodeShell
                { a with
                    State = b.State
                    Style = b.Style
                    Accessibility = b.Accessibility
                    Tooltip = b.Tooltip
                    KeptMembers = b.KeptMembers }
            <> shellB

    /// `true` when the node's `State` block changed. Substituting `b`'s
    /// childless kind, style and traits into `a` leaves state and id as the
    /// only members that can differ from `b`'s shell, and `lowerUpdate` is only
    /// reached for equal ids. So the comparison isolates `State`, whether or
    /// not the kind changed. Closure-safe via canonical JSON; `shellB` is
    /// `NodeIndex.encodeShell b`.
    let private stateChanged<'Msg> (a: Node<'Msg>) (b: Node<'Msg>) (shellB: string) : bool =
        if
            obj.ReferenceEquals(box a.State, box b.State)
            && obj.ReferenceEquals(box a.Visible, box b.Visible)
            && obj.ReferenceEquals(box a.Fallback, box b.Fallback)
        then
            false
        else
            NodeIndex.encodeShell
                { a with
                    Kind = b.Kind
                    Style = b.Style
                    Accessibility = b.Accessibility
                    Tooltip = b.Tooltip
                    KeptMembers = b.KeptMembers }
            <> shellB

    /// Launder `box` to a non-null `obj` (F# 10 nullness: `box` yields
    /// `objnull`; `UpdateProp`'s `PropValue.Native` wants non-null).
    let private boxNN (v: 'T) : obj = box v |> Unchecked.nonNull

    /// Erase a typed `Binding<'T>` to the wire `Binding<obj>` that
    /// `ReplaceBinding` carries — the inverse of `Apply.castBinding`'s
    /// `unbox`-compose (here we `box`-compose). `castBinding` reshapes it back
    /// to `Binding<'T>` at apply time, so `box`→`unbox` round-trips the value;
    /// closures round-trip via the `"<closure>"` canonical sentinel.
    let rec private toObjBinding<'T> (b: Binding<'T>) : Binding<obj> =
        match b with
        | Binding.Static v -> Binding.Static(v |> Option.map boxNN)
        | Binding.Query(name, accessor, dependsOn) -> Binding.Query(name, accessor >> boxNN, dependsOn)
        | Binding.Filter(name, dv) -> Binding.Filter(name, dv |> Option.map boxNN)
        | Binding.Selection(id, accessor, dv, fld) ->
            Binding.Selection(id, accessor >> boxNN, dv |> Option.map boxNN, fld)
        | Binding.State(key, defaultValue) -> Binding.State(key, defaultValue |> Option.map boxNN)
        | Binding.Computed f -> Binding.Computed(f >> boxNN)
        | Binding.Now(accessor, grain) -> Binding.Now(accessor >> boxNN, grain)
        | Binding.I18n(key, args) -> Binding.I18n(key, args)
        // Fuaran-UI Phase 1538 — the two declared slots are wire data and cross
        // the erasure unchanged (the closures are what the erasure is about).
        | Binding.Local(flushOn, format, initialFrom, onCommit, parse, codec, commitTo) ->
            Binding.Local(
                flushOn,
                (fun (o: obj) -> format (unbox<'T> o)),
                toObjBinding initialFrom,
                onCommit |> Option.map (fun oc -> fun (o: obj) -> oc (unbox<'T> o)),
                (fun s -> parse s |> Result.map boxNN),
                codec,
                commitTo
            )
        | Binding.Format(source, format, locale) -> Binding.Format(source, format, locale)
        | Binding.Transform(source, pipeline, parameters) -> Binding.Transform(source, pipeline, parameters)
        // Fuaran-UI Phase 1534 — no 'T payload of its own (the evaluator produces the cell), so the
        // case erases unchanged, as `Transform` does above.
        | Binding.Expr(expr, parameters) -> Binding.Expr(expr, parameters)
        | Binding.Invoke(capabilityId, args) -> Binding.Invoke(capabilityId, args)

    // ── Per-field `UpdateProp` payloads (task 17) ───────────────────────────
    //
    // An `UpdateProp`'s `PropValue` chooses between two populations:
    //   • `PropValue.Wire jval` — the canonical JVal, **faithful in the op log**
    //     (survives serialise → replay), decoded back by `JsonDecode.Coerce.*`.
    //   • `PropValue.Native (box v)` — the in-process typed value; apply-exact,
    //     but a non-scalar Native persists as `"<opaque>"` in the log, so it is
    //     NOT log-replayable.
    // Each field emits `Wire` when it is losslessly wire-representable (scalars,
    // variant DUs, a `Literal` TextSource, a `Some` string/icon), keeps `Native`
    // for the in-process-only residue (a closure-bearing `Bound`/`I18n`
    // TextSource, a structured `CellFormat`), and **refuses to emit at all** for
    // a `Some → None` option transition (the `pv*Opt` encoders return `None`):
    // a JVal has no null form and the op decoder's value position rejects JSON
    // null, so "unset this optional field" is NOT expressible as a wire
    // `UpdateProp` — and boxing `None` produces a CLR null that canonical-encodes
    // as JSON `null`, an op the log could never replay. A skipped field means the
    // candidates cannot reproduce `b`, so `tryFieldLevel`'s propose-then-verify
    // (apply the candidates, accept only if the kind reproduces `b`) drops the
    // node to the always-correct `EditNode` floor. The same verify catches a
    // mis-encoded Wire value — coverage can regress, correctness cannot. The
    // variant-DU case strings **mirror `CanonicalJson.encode*`**; a case added
    // there but missed here degrades to the floor, never to a wrong op.
    let private pvInt (n: int) : PropValue = PropValue.Wire(JInt n)
    let private pvFloat (f: float) : PropValue = PropValue.Wire(JFloat f)
    let private pvBool (b: bool) : PropValue = PropValue.Wire(JBool b)

    let private pvText (t: TextSource) : PropValue =
        match t with
        | TextSource.Literal s -> PropValue.Wire(JStr s)
        | _ -> PropValue.Native(boxNN t)

    // Option-typed fields: `Some` encodes; `None` is inexpressible as an
    // UpdateProp (see the block comment) and skips → the EditNode floor.
    let private pvTextOpt (t: TextSource option) : PropValue option =
        match t with
        | Some(TextSource.Literal s) -> Some(PropValue.Wire(JStr s))
        // Box the whole option (non-null — it's a `Some`): Apply's fast path
        // unboxes the field's exact type, `TextSource option`.
        | Some _ -> Some(PropValue.Native(boxNN t))
        | None -> None

    let private pvStrOpt (s: string option) : PropValue option =
        match s with
        | Some v -> Some(PropValue.Wire(JStr v))
        | None -> None

    let private pvIconOpt (i: string option) : PropValue option =
        match i with
        | Some raw -> Some(PropValue.Wire(JStr raw))
        | None -> None

    let private pvOrientation (o: Orientation) : PropValue =
        PropValue.Wire(
            JStr(
                match o with
                | Orientation.Vertical -> "Vertical"
                | Orientation.Horizontal -> "Horizontal"
            )
        )

    let private pvTrendPolarity (p: TrendPolarity) : PropValue =
        PropValue.Wire(
            JStr(
                match p with
                | TrendPolarity.HigherIsBetter -> "HigherIsBetter"
                | TrendPolarity.LowerIsBetter -> "LowerIsBetter"
            )
        )

    /// Structured `CellFormat` — not yet given a per-field JVal encoder; kept
    /// on the `Native` population (log-opaque) until one lands. Isolated here so
    /// the call sites read uniformly with the wire-encoded fields.
    let private pvCellFormat (f: CellFormat) : PropValue = PropValue.Native(boxNN f)

    /// Best-effort per-kind **scalar/text field** extraction → granular
    /// `UpdateProp`s. For the covered kinds, emit `UpdateProp(id, field, bValue)`
    /// for each scalar field whose value differs (detected closure-safely by
    /// canonical-isolation: setting a's field to b's value changes a's childless
    /// shell, `shellA`, iff they differed — or, for a closure-free field with an
    /// injective encoding, by comparing the two values directly), and
    /// `ReplaceBinding(id, slot, binding)` for a covered binding slot that
    /// differs. Uncovered fields and kinds yield nothing (and so fall through to
    /// the `EditNode` floor via the verify in `tryFieldLevel`). The field names
    /// match `Apply`'s `UpdateProp` dispatch exactly; `tryUnbox`'s fast path
    /// resolves a `box`ed typed value directly.
    let private extractFieldUpdates<'Msg> (a: Node<'Msg>) (shellA: string) (b: Node<'Msg>) : TreeOp<'Msg> list =
        // Emit UpdateProp(field, b's `PropValue`) only when swapping a's field to
        // b's value actually changes a's canonical shell. When `same` already
        // proved canonical equality (Phase 2821), skip both record allocation and
        // `NodeIndex.encodeShell`. `tryFieldLevel`'s verify guarantees the
        // round-trip regardless of the population chosen.
        let propIf
            (same: bool)
            (field: string)
            (pv: unit -> PropValue)
            (aSwapped: unit -> Node<'Msg>)
            : TreeOp<'Msg> list =
            if same then
                []
            elif NodeIndex.encodeShell (aSwapped ()) <> shellA then
                [ TreeOp.UpdateProp(NodeId a.Id, field, pv ()) ]
            else
                []

        // Phase 2063 — the structural flavour, for a field whose value carries no
        // closure and whose canonical encoding is injective: an `int`, a `bool`,
        // or a payload-free variant DU (each is emitted by the generated encoder,
        // omit-when-default included, so distinct values never share bytes).
        // There `<>` on the values IS the shell comparison, without an encode.
        // Strings and floats are deliberately NOT here: the canonical render
        // aliases a lone surrogate with U+FFFD and `-0` with `0`, so structural
        // inequality could emit an op the shell comparison would not (they use
        // `propIf`, which skips on equality and falls back to `encodeShell` on
        // inequality).
        let scalar (field: string) (pv: PropValue) (differs: bool) : TreeOp<'Msg> list =
            if differs then
                [ TreeOp.UpdateProp(NodeId a.Id, field, pv) ]
            else
                []

        // Option-typed flavour: a `None` payload (an inexpressible `Some → None`
        // transition — see the `pv*Opt` encoders) emits nothing, so the verify in
        // `tryFieldLevel` fails to reproduce `b` and the node takes the `EditNode`
        // floor instead of logging an unreplayable null.
        let propOptIf
            (same: bool)
            (field: string)
            (pv: unit -> PropValue option)
            (aSwapped: unit -> Node<'Msg>)
            : TreeOp<'Msg> list =
            if same then
                []
            else
                match pv () with
                | Some v -> propIf false field (fun () -> v) aSwapped
                | None -> []

        // Emit ReplaceBinding(slot, b's erased binding) only when swapping a's
        // slot to b's binding actually changes a's canonical shell. Reference-equal
        // bindings skip erasure and shell encoding.
        let bindIf
            (same: bool)
            (slot: string)
            (bObj: unit -> Binding<obj>)
            (aSwapped: unit -> Node<'Msg>)
            : TreeOp<'Msg> list =
            if same then
                []
            elif NodeIndex.encodeShell (aSwapped ()) <> shellA then
                [ TreeOp.ReplaceBinding(NodeId a.Id, slot, bObj ()) ]
            else
                []

        match a.Kind, b.Kind with
        | NodeKind.Heading(sa), NodeKind.Heading(sb) ->
            scalar "Level" (pvInt sb.Level) (sa.Level <> sb.Level)
            @ propIf (sameTextSource sa.Text sb.Text) "Text" (fun () -> pvText sb.Text) (fun () ->
                { a with
                    Kind = NodeKind.Heading { sa with Text = sb.Text } })
        | NodeKind.Markdown(sa), NodeKind.Markdown(sb) ->
            propIf (sameTextSource sa.Text sb.Text) "Text" (fun () -> pvText sb.Text) (fun () ->
                { a with
                    Kind = NodeKind.Markdown { sa with Text = sb.Text } })
        | NodeKind.Text(sa), NodeKind.Text(sb) ->
            propIf (sameTextSource sa.Text sb.Text) "Text" (fun () -> pvText sb.Text) (fun () ->
                { a with
                    Kind = NodeKind.Text { sa with Text = sb.Text } })
        | NodeKind.Badge(sa), NodeKind.Badge(sb) ->
            propIf (sameTextSource sa.Label sb.Label) "Label" (fun () -> pvText sb.Label) (fun () ->
                { a with
                    Kind = NodeKind.Badge { sa with Label = sb.Label } })
        | NodeKind.Metric(sa), NodeKind.Metric(sb) ->
            // Scalar fields + the Source binding slot. The optional Trend slot
            // (Binding option) falls to the EditNode floor (ReplaceBinding only
            // sets Some).
            propIf (sameTextSource sa.Label sb.Label) "Label" (fun () -> pvText sb.Label) (fun () ->
                { a with
                    Kind = NodeKind.Metric { sa with Label = sb.Label } })
            @ propIf (sameCellFormat sa.Format sb.Format) "Format" (fun () -> pvCellFormat sb.Format) (fun () ->
                { a with
                    Kind = NodeKind.Metric { sa with Format = sb.Format } })
            @ scalar "TrendPolarity" (pvTrendPolarity sb.TrendPolarity) (sa.TrendPolarity <> sb.TrendPolarity)
            @ bindIf
                (obj.ReferenceEquals(box sa.Value, box sb.Value))
                "Value"
                (fun () -> toObjBinding sb.Value)
                (fun () ->
                    { a with
                        Kind = NodeKind.Metric { sa with Value = sb.Value } })
        | NodeKind.Callout(sa), NodeKind.Callout(sb) ->
            propOptIf (sameTextSourceOpt sa.Heading sb.Heading) "Heading" (fun () -> pvTextOpt sb.Heading) (fun () ->
                { a with
                    Kind = NodeKind.Callout { sa with Heading = sb.Heading } })
            @ propIf (sameTextSource sa.Body sb.Body) "Body" (fun () -> pvText sb.Body) (fun () ->
                { a with
                    Kind = NodeKind.Callout { sa with Body = sb.Body } })
            @ propOptIf (sameStrOpt sa.Icon sb.Icon) "Icon" (fun () -> pvIconOpt sb.Icon) (fun () ->
                { a with
                    Kind = NodeKind.Callout { sa with Icon = sb.Icon } })
            @ scalar "Dismissable" (pvBool sb.Dismissable) (sa.Dismissable <> sb.Dismissable)
        | NodeKind.Progress(sa), NodeKind.Progress(sb) ->
            propOptIf (sameTextSourceOpt sa.Label sb.Label) "Label" (fun () -> pvTextOpt sb.Label) (fun () ->
                { a with
                    Kind = NodeKind.Progress { sa with Label = sb.Label } })
            @ propOptIf (sameTextSourceOpt sa.Caveat sb.Caveat) "Caveat" (fun () -> pvTextOpt sb.Caveat) (fun () ->
                { a with
                    Kind = NodeKind.Progress { sa with Caveat = sb.Caveat } })
            @ scalar "Indeterminate" (pvBool sb.Indeterminate) (sa.Indeterminate <> sb.Indeterminate)
            @ bindIf
                (obj.ReferenceEquals(box sa.Fraction, box sb.Fraction))
                "Fraction"
                (fun () -> toObjBinding sb.Fraction)
                (fun () ->
                    { a with
                        Kind = NodeKind.Progress { sa with Fraction = sb.Fraction } })
        | NodeKind.LabelValueRow(sa), NodeKind.LabelValueRow(sb) ->
            propIf (sameTextSource sa.Label sb.Label) "Label" (fun () -> pvText sb.Label) (fun () ->
                { a with
                    Kind = NodeKind.LabelValueRow { sa with Label = sb.Label } })
            @ propIf (sameCellFormat sa.Format sb.Format) "Format" (fun () -> pvCellFormat sb.Format) (fun () ->
                { a with
                    Kind = NodeKind.LabelValueRow { sa with Format = sb.Format } })
            @ propOptIf (sameTextSourceOpt sa.Help sb.Help) "Help" (fun () -> pvTextOpt sb.Help) (fun () ->
                { a with
                    Kind = NodeKind.LabelValueRow { sa with Help = sb.Help } })
            @ bindIf
                (obj.ReferenceEquals(box sa.Value, box sb.Value))
                "Value"
                (fun () -> toObjBinding sb.Value)
                (fun () ->
                    { a with
                        Kind = NodeKind.LabelValueRow { sa with Value = sb.Value } })
        | NodeKind.Link(sa), NodeKind.Link(sb) ->
            propIf (sameTextSource sa.Label sb.Label) "Label" (fun () -> pvText sb.Label) (fun () ->
                { a with
                    Kind = NodeKind.Link { sa with Label = sb.Label } })
            @ propOptIf (sameStrOpt sa.Rel sb.Rel) "Rel" (fun () -> pvStrOpt sb.Rel) (fun () ->
                { a with
                    Kind = NodeKind.Link { sa with Rel = sb.Rel } })
            @ propOptIf (sameStrOpt sa.Target sb.Target) "Target" (fun () -> pvStrOpt sb.Target) (fun () ->
                { a with
                    Kind = NodeKind.Link { sa with Target = sb.Target } })
            @ scalar "Download" (pvBool sb.Download) (sa.Download <> sb.Download)
            @ bindIf (obj.ReferenceEquals(box sa.Href, box sb.Href)) "Href" (fun () -> toObjBinding sb.Href) (fun () ->
                { a with
                    Kind = NodeKind.Link { sa with Href = sb.Href } })
        | NodeKind.Sparkline(sa), NodeKind.Sparkline(sb) ->
            bindIf
                (obj.ReferenceEquals(box sa.Source, box sb.Source))
                "Source"
                (fun () -> toObjBinding sb.Source)
                (fun () ->
                    { a with
                        Kind = NodeKind.Sparkline { sa with Source = sb.Source } })
        | NodeKind.Skeleton(sa), NodeKind.Skeleton(sb) -> scalar "Rows" (pvInt sb.Rows) (sa.Rows <> sb.Rows)
        | NodeKind.Box(sa), NodeKind.Box(sb) ->
            // Phase 390 — diff the layout-mode fields (mirroring the retired
            // Stack/GridLayout diffs) + Heading. Propose-then-verify (below)
            // makes this safe: a mode or role change these granular ops can't
            // reproduce falls back to the EditNode floor, so replay stays exact.
            // `BoxLayout` cases are POSITIONAL since the swap —
            // `Flex(direction, wrap, gap)` / `Grid(cols, templateColumns, gap)`.
            // Field coverage is unchanged (Direction→"Orientation", Wrap, Cols,
            // TemplateColumns); a `gap` drift is uncovered here, so it fails the
            // propose-then-verify in `tryFieldLevel` and takes the EditNode
            // floor — exactly the pre-swap behaviour for an uncovered field.
            let layoutOps =
                match sa.Layout, sb.Layout with
                | BoxLayout.Flex(dirA, wrapA, _), BoxLayout.Flex(dirB, wrapB, _) ->
                    scalar "Orientation" (pvOrientation dirB) (dirA <> dirB)
                    @ scalar "Wrap" (pvBool wrapB) (wrapA <> wrapB)
                | BoxLayout.Grid(colsA, tmplA, gapA), BoxLayout.Grid(colsB, tmplB, _) ->
                    scalar "Cols" (pvInt colsB) (colsA <> colsB)
                    @ propOptIf (sameStrOpt tmplA tmplB) "TemplateColumns" (fun () -> pvStrOpt tmplB) (fun () ->
                        { a with
                            Kind =
                                NodeKind.Box
                                    { sa with
                                        Layout = BoxLayout.Grid(colsA, tmplB, gapA) } })
                // Masonry → Masonry diffs its one settable field. Without this
                // arm a column-count change between two masonry boxes falls to
                // `[]` and the diff silently reports no op, so a replay would
                // not reproduce it. Cross-MODE changes (Grid ↔ Masonry) stay in
                // the `_` arm deliberately: they are a layout REPLACEMENT, not a
                // field edit, and `UpdateProp` has no spelling for one.
                | BoxLayout.Masonry(colsA, _), BoxLayout.Masonry(colsB, _) ->
                    scalar "Cols" (pvInt colsB) (colsA <> colsB)
                | _ -> []

            layoutOps
            @ propOptIf (sameTextSourceOpt sa.Heading sb.Heading) "Heading" (fun () -> pvTextOpt sb.Heading) (fun () ->
                { a with
                    Kind = NodeKind.Box { sa with Heading = sb.Heading } })
        | NodeKind.SplitPanel(sa), NodeKind.SplitPanel(sb) ->
            propIf (sa.Weight = sb.Weight) "Weight" (fun () -> pvFloat sb.Weight) (fun () ->
                { a with
                    Kind = NodeKind.SplitPanel { sa with Weight = sb.Weight } })
        | NodeKind.Tabs(sa), NodeKind.Tabs(sb) ->
            scalar "Orientation" (pvOrientation sb.Orientation) (sa.Orientation <> sb.Orientation)
        | NodeKind.Divider(sa), NodeKind.Divider(sb) ->
            scalar "Orientation" (pvOrientation sb.Orientation) (sa.Orientation <> sb.Orientation)
            @ propOptIf (sameTextSourceOpt sa.Label sb.Label) "Label" (fun () -> pvTextOpt sb.Label) (fun () ->
                { a with
                    Kind = NodeKind.Divider { sa with Label = sb.Label } })
        | NodeKind.SummaryList(sa), NodeKind.SummaryList(sb) ->
            propOptIf (sameTextSourceOpt sa.Heading sb.Heading) "Heading" (fun () -> pvTextOpt sb.Heading) (fun () ->
                { a with
                    Kind = NodeKind.SummaryList { sa with Heading = sb.Heading } })
        | NodeKind.Disclosure(sa), NodeKind.Disclosure(sb) ->
            propIf (sameTextSource sa.Heading sb.Heading) "Heading" (fun () -> pvText sb.Heading) (fun () ->
                { a with
                    Kind = NodeKind.Disclosure { sa with Heading = sb.Heading } })
            @ scalar "DefaultOpen" (pvBool sb.DefaultOpen) (sa.DefaultOpen <> sb.DefaultOpen)
            @ bindIf (obj.ReferenceEquals(box sa.Open, box sb.Open)) "Open" (fun () -> toObjBinding sb.Open) (fun () ->
                { a with
                    Kind = NodeKind.Disclosure { sa with Open = sb.Open } })
        | NodeKind.Stepper(sa), NodeKind.Stepper(sb) ->
            bindIf
                (obj.ReferenceEquals(box sa.ActiveStep, box sb.ActiveStep))
                "ActiveStep"
                (fun () -> toObjBinding sb.ActiveStep)
                (fun () ->
                    { a with
                        Kind = NodeKind.Stepper { sa with ActiveStep = sb.ActiveStep } })
        // Visualisation (Grid/Chart/Map), Input (Button/Select/Form/FileUpload),
        // Custom / ErrorBoundary / Fragment*, and Dashboard fall through to the
        // EditNode floor (still correct via the verify in `tryFieldLevel`).
        | _ -> []

    /// Try to express a kind own-field change as granular `UpdateProp`s instead
    /// of a wholesale `EditNode`. **Propose-then-verify:** extract candidate
    /// field ops, apply them to `a`, and accept only if the result's kind
    /// own-fields equal `b`'s (`not (kindChanged …)`). If the candidates don't
    /// fully reproduce the kind (a binding/uncovered field also drifted, an
    /// unknown field, etc.), return `None` so the caller uses the always-correct
    /// `EditNode` floor — round-trip can never break.
    let private tryFieldLevel<'Msg>
        (a: Node<'Msg>)
        (shellA: string)
        (b: Node<'Msg>)
        (shellB: string)
        : TreeOp<'Msg> list option =
        match extractFieldUpdates a shellA b with
        | [] -> None
        | candidates ->
            let applied =
                candidates
                |> List.fold
                    (fun (n: Node<'Msg>) op ->
                        match Fuaran.UI.Ops.Apply.apply op n with
                        | Ok n' -> n'
                        // Swallowed on purpose: a candidate is emitted only for a field
                        // whose value differs from `b`'s, so one that fails to apply
                        // leaves that difference in place and the verify below rejects
                        // the whole set — the node takes the `EditNode` floor, and the
                        // error carries nothing the verify does not already decide.
                        | Error _ -> n)
                    a

            if not (kindChanged applied b shellB) then
                Some candidates
            else
                None


    // ── The lowering of Core's script (Phase 2304) ─────────────────────────

    /// A kind holds children in the script iff it holds a free list
    /// (`NodeIndex.holdsList`): every container the structural ops can grow and
    /// shrink, so the script is placed for the engine that will run it.
    let private canHold<'Msg> (n: Node<'Msg>) : bool = NodeIndex.holdsList n

    /// The ops a content change of one survivor lowers to — Core's `UpdateNode`
    /// spelt in the tier's vertical ops. `before` is the survivor in the old tree;
    /// `after` its counterpart in the new. Core places a node that is a container
    /// in `after` BEFORE every structural op, where it still holds `before`'s
    /// children, and a node that is a leaf in `after` AFTER them, where it holds
    /// none — so the `EditNode` floor carries `before`'s children in the first
    /// case and the leaf kind alone in the second, and keeps, as `UpdateNode`
    /// does, exactly the children the tree holds when it runs.
    let private lowerUpdate<'Msg> (before: Node<'Msg>) (after: Node<'Msg>) : KeptOp<'Msg> list =
        let id = NodeId after.Id
        let shellA = NodeIndex.encodeShell before
        let shellB = NodeIndex.encodeShell after

        // The new kind, holding the children the node holds here.
        let held () =
            if canHold after then
                withChildren after.Kind (NodeIndex.children before)
                |> Option.defaultValue after.Kind
            else
                after.Kind

        let envelopeEdits () =
            [ yield! styleEdit id (styleOf before) (styleOf after)
              if stateChanged before after shellB then
                  TreeOp.UpdateState(id, stateOf after)
              yield! traitEdits before after shellB ]
            |> List.map KeptOp.ofOp

        if declaredKindChanged before after shellB then
            match tryFieldLevel before shellA after shellB with
            | Some fieldOps ->
                // Granular field-level patch reproduced the kind own-fields — no
                // wholesale EditNode. Style compares via the materialised records
                // so `None` ≡ the default record (no spurious op).
                [ yield! fieldOps |> List.map KeptOp.ofOp; yield! envelopeEdits () ]
            | None ->
                // Floor. EditNode preserves the old state·style, so the state is set
                // explicitly and the style by the fields that moved.
                [ Kept.editNode id (held ()) after
                  KeptOp.ofOp (TreeOp.UpdateState(id, stateOf after))
                  yield! styleEdit id (styleOf before) (styleOf after) |> List.map KeptOp.ofOp
                  yield! traitEdits before after shellB |> List.map KeptOp.ofOp ]
        elif kindChanged before after shellB then
            // Only the kind's kept members moved (Phase 2880): the `EditNode` floor, its
            // slot carrying the new kind's, and nothing else the node did not change.
            [ Kept.editNode id (held ()) after; yield! envelopeEdits () ]
        else
            // Kind shape identical: only the state, style and traits can have
            // moved, each emitted only if it drifted.
            envelopeEdits ()

    /// The ids of a subtree as the diff reads it (the node and every free-list
    /// descendant, `NodeIndex.children`) — the ids Core's index keys, so the ids
    /// a survivor test reads.
    let rec private structuralIds<'Msg> (acc: Set<string>) (n: Node<'Msg>) : Set<string> =
        NodeIndex.children n |> List.fold structuralIds (Set.add n.Id acc)

    /// Lower Core's script onto `TreeOp`, in Core's order. `beforeById` and
    /// `afterById` map every un-pruned structural id to its ORIGINAL node in `a`
    /// and `b` (never a pruned container shell);
    /// an added region with no survivor below it is one `InsertChild` of the
    /// whole new subtree, and the shell inserts of its descendants are dropped.
    let private lowerScript<'Msg>
        (beforeById: Dictionary<string, Node<'Msg>>)
        (afterById: Dictionary<string, Node<'Msg>>)
        (script: SkeletonOp<Node<'Msg>, NodeId> list)
        : KeptOp<'Msg> list =
        let survives (id: string) = beforeById.ContainsKey id
        let mutable covered = Set.empty<string>

        [ for op in script do
              match op with
              | SkeletonOp.InsertChild(parent, shell) ->
                  if not (covered.Contains shell.Id) then
                      match afterById.TryGetValue shell.Id with
                      | true, whole ->
                          let region = structuralIds Set.empty whole

                          if region |> Set.exists survives then
                              KeptOp.ofOp (TreeOp.InsertChild(parent, shell))
                          else
                              covered <- Set.union covered region
                              KeptOp.ofOp (TreeOp.InsertChild(parent, whole))
                      | false, _ -> KeptOp.ofOp (TreeOp.InsertChild(parent, shell))
              | SkeletonOp.RemoveNode target -> KeptOp.ofOp (TreeOp.RemoveNode target)
              | SkeletonOp.MoveNode(target, newParent) -> KeptOp.ofOp (TreeOp.MoveNode(target, newParent))
              | SkeletonOp.ReorderChildren(parent, order) -> KeptOp.ofOp (TreeOp.ReorderChildren(parent, order))
              | SkeletonOp.UpdateNode afterPruned ->
                  match beforeById.TryGetValue afterPruned.Id with
                  | true, before ->
                      let after =
                          match afterById.TryGetValue afterPruned.Id with
                          | true, orig -> orig
                          | false, _ -> afterPruned

                      yield! lowerUpdate before after
                  // Unreachable: Core updates survivors only.
                  | false, _ -> ()
              // Unreachable: the diff emits a flat script.
              | SkeletonOp.Batch _ -> () ]

    /// Index a tree by id over its structural positions (Core's index).
    let private byIdDict<'Msg> (root: Node<'Msg>) : Dictionary<string, Node<'Msg>> =
        let d = Dictionary<string, Node<'Msg>>()

        for n in Tree.preorder NodeIndex.witness<'Msg> root do
            d.[n.Id] <- n

        d

    // ── Reference-equal subtree short-circuit & kept-member guard (Phase 2821) ──
    //
    // A subtree that is the exact same immutable `Node<'Msg>` object on both
    // sides cannot have changed in content, kept members, or descendant
    // structure. Walking `(a, b)` top-down over free-list containers lets us:
    //   1. drop matching reference-equal children when a container's child-id
    //      list is unchanged in order (so Core neither indexes nor encodes
    //      them, and work scales with changed subtrees);
    //   2. replace matching reference-equal children with a tiny leaf stub when
    //      their parent's child-id list changed (so Core still sees the exact
    //      child-id sequence for `ReorderChildren` without walking or encoding
    //      below the stub);
    //   3. record original `(a, b)` nodes for every un-pruned id and detect
    //      whether any un-pruned node (or non-structural descendant) carries
    //      `KeptMembers`, skipping `envelopeFloor`'s full-tree traversals when
    //      neither side carries any kept members.

    let private stubNode<'Msg> (id: string) : Node<'Msg> =
        { Id = id
          Kind = NodeKind.Divider Fuaran.UI.Defaults.divider
          Accessibility = None
          ExtraAttributes = None
          Fallback = None
          KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
          Motion = None
          State = None
          Style = None
          Tooltip = None
          Visible = None }

    let rec private hasKeptSubtree<'Msg> (n: Node<'Msg>) : bool =
        not (Fuaran.UI.HostPrelude.KeptMembers.isEmpty n.KeptMembers)
        || (descendantNodes n |> List.exists hasKeptSubtree)

    let private hasKeptOnUnprunedNode<'Msg> (n: Node<'Msg>) : bool =
        not (Fuaran.UI.HostPrelude.KeptMembers.isEmpty n.KeptMembers)
        || (if NodeIndex.holdsList n then
                Fuaran.UI.NodeChildren.children Fuaran.UI.NodeChildren.Reach.nonStructural n
                |> List.exists hasKeptSubtree
            else
                descendantNodes n |> List.exists hasKeptSubtree)

    let private hasUniqueIds<'Msg> (ns: Node<'Msg> list) : bool =
        match ns with
        | []
        | [ _ ] -> true
        | [ x; y ] -> x.Id <> y.Id
        | _ ->
            let seen = HashSet<string>()
            ns |> List.forall (fun n -> seen.Add n.Id)

    let rec private sameChildIdOrder<'Msg> (xs: Node<'Msg> list) (ys: Node<'Msg> list) : bool =
        match xs, ys with
        | [], [] -> true
        | x :: xt, y :: yt -> x.Id = y.Id && sameChildIdOrder xt yt
        | _ -> false

    type private PrunedPair<'Msg> =
        { Before: Node<'Msg>
          After: Node<'Msg>
          OrigBefore: Dictionary<string, Node<'Msg>>
          OrigAfter: Dictionary<string, Node<'Msg>>
          Stubs: Dictionary<string, Node<'Msg>>
          HasKept: bool }

    let private pruneReferenceEqual<'Msg> (a: Node<'Msg>) (b: Node<'Msg>) : PrunedPair<'Msg> =
        let origBefore = Dictionary<string, Node<'Msg>>()
        let origAfter = Dictionary<string, Node<'Msg>>()
        let stubs = Dictionary<string, Node<'Msg>>()
        let mutable hasKept = false

        let checkKept (n: Node<'Msg>) =
            if not hasKept && hasKeptOnUnprunedNode n then
                hasKept <- true

        let rec recordSubtree (target: Dictionary<string, Node<'Msg>>) (n: Node<'Msg>) =
            target.[n.Id] <- n
            checkKept n

            for c in NodeIndex.children n do
                recordSubtree target c

        let rebuild (n: Node<'Msg>) (children: Node<'Msg> list) : Node<'Msg> =
            match withChildren n.Kind children with
            | Some k -> { n with Kind = k }
            | None -> n

        let rec pruneNode (x: Node<'Msg>) (y: Node<'Msg>) : Node<'Msg> * Node<'Msg> =
            origBefore.[x.Id] <- x
            origAfter.[y.Id] <- y
            checkKept x
            checkKept y

            if NodeIndex.holdsList x && NodeIndex.holdsList y then
                let xs = NodeIndex.children x
                let ys = NodeIndex.children y

                if xs.IsEmpty && ys.IsEmpty then
                    x, y
                elif sameChildIdOrder xs ys && hasUniqueIds xs then
                    let mutable changed = false
                    let mutable xsRev = []
                    let mutable ysRev = []

                    let rec walkLockstep l1 l2 =
                        match l1, l2 with
                        | cA :: tA, cB :: tB ->
                            if obj.ReferenceEquals(box cA, box cB) then
                                changed <- true
                            else
                                let cA', cB' = pruneNode cA cB

                                if
                                    not (obj.ReferenceEquals(box cA', box cA))
                                    || not (obj.ReferenceEquals(box cB', box cB))
                                then
                                    changed <- true

                                xsRev <- cA' :: xsRev
                                ysRev <- cB' :: ysRev

                            walkLockstep tA tB
                        | _ -> ()

                    walkLockstep xs ys

                    if changed then
                        rebuild x (List.rev xsRev), rebuild y (List.rev ysRev)
                    else
                        x, y
                elif hasUniqueIds xs && hasUniqueIds ys then
                    let yById = Dictionary<string, Node<'Msg>>()

                    for cB in ys do
                        yById.[cB.Id] <- cB

                    let prunedY = Dictionary<string, Node<'Msg>>()
                    let mutable changed = false
                    let mutable xsRev = []

                    for cA in xs do
                        match yById.TryGetValue cA.Id with
                        | true, cB when obj.ReferenceEquals(box cA, box cB) ->
                            let stub = stubNode cA.Id
                            stubs.[cA.Id] <- stub
                            origBefore.[cA.Id] <- cA
                            origAfter.[cA.Id] <- cB
                            prunedY.[cA.Id] <- stub
                            changed <- true
                            xsRev <- stub :: xsRev
                        | true, cB ->
                            let cA', cB' = pruneNode cA cB

                            if
                                not (obj.ReferenceEquals(box cA', box cA))
                                || not (obj.ReferenceEquals(box cB', box cB))
                            then
                                changed <- true

                            prunedY.[cA.Id] <- cB'
                            xsRev <- cA' :: xsRev
                        | false, _ ->
                            recordSubtree origBefore cA
                            xsRev <- cA :: xsRev

                    let mutable ysRev = []

                    for cB in ys do
                        match prunedY.TryGetValue cB.Id with
                        | true, replacement -> ysRev <- replacement :: ysRev
                        | false, _ ->
                            recordSubtree origAfter cB
                            ysRev <- cB :: ysRev

                    if changed then
                        rebuild x (List.rev xsRev), rebuild y (List.rev ysRev)
                    else
                        x, y
                else
                    for c in xs do
                        recordSubtree origBefore c

                    for c in ys do
                        recordSubtree origAfter c

                    x, y
            else
                if NodeIndex.holdsList x then
                    for c in NodeIndex.children x do
                        recordSubtree origBefore c

                if NodeIndex.holdsList y then
                    for c in NodeIndex.children y do
                        recordSubtree origAfter c

                x, y

        let a', b' = pruneNode a b

        { Before = a'
          After = b'
          OrigBefore = origBefore
          OrigAfter = origAfter
          Stubs = stubs
          HasKept = hasKept }

    /// Core's refusal, under the tier's own name for the same defect.
    let private refusal (e: Rejection<NodeId>) : ApplyError =
        let raw (NodeId s) = s

        match e with
        | DuplicateId id ->
            { Code = ApplyErrorCode.DuplicateNodeId
              Message =
                $"The tree carries node id '{raw id}' more than once, so no id-addressed script reaches it (Fuaran.Core Rejection.DuplicateId)."
              Hint = ApplyHint.empty }
        | NotAContainer(target, kindTag) ->
            { Code = ApplyErrorCode.ChildlessKind
              Message =
                $"Node '{raw target}' ({kindTag}) holds children in the new tree but its kind cannot (Fuaran.Core Rejection.NotAContainer)."
              Hint =
                { ApplyHint.empty with
                    NodeKind = Some kindTag } }
        | IllegalChild(child, childKind, parent, parentKind, _) ->
            { Code = ApplyErrorCode.KindMismatch
              Message =
                $"Node '{raw child}' ({childKind}) sits under '{raw parent}' ({parentKind}), which may not hold it (Fuaran.Core Rejection.IllegalChild)."
              Hint = ApplyHint.empty }
        | RootIdMismatch(before, after) ->
            // `tryDiff` answers this pair with `ReplaceRoot` before Core is asked.
            { Code = ApplyErrorCode.KindMismatch
              Message =
                $"The roots carry different ids ('{raw before}', '{raw after}') (Fuaran.Core Rejection.RootIdMismatch)."
              Hint = ApplyHint.empty }
        // Since Fuaran.Core 0.39 (Phase 519) a diff refuses with the engine's `Rejection`; under the
        // contained scope it answers only the four cases above, so any other is a Core defect.
        | other ->
            invalidOp (sprintf "Fuaran.Core Diff.toOpsWith refused with %A, which a contained diff never answers" other)

    /// The envelope floor of a kept-member change (Phase 2880): for each survivor whose
    /// envelope entries moved, outermost first, `RemoveNode` then `InsertChild` of its new
    /// self at its seat (with a `ReorderChildren` when the seat is not the last). `None` when
    /// such a node is the root or sits where `InsertChild` cannot put it back (a state arm, a
    /// fallback, a case): the caller then replaces the root.
    let private envelopeFloor<'Msg> (a: Node<'Msg>) (b: Node<'Msg>) : KeptOp<'Msg> list option =
        let beforeById = byIdDict a

        let moved (n: Node<'Msg>) =
            match beforeById.TryGetValue n.Id with
            | true, old -> Kept.envelope old <> Kept.envelope n
            | false, _ -> false

        if moved b then
            None
        else
            // The free-list parent of every node, by id (the seats `InsertChild` reaches).
            let rec seats (acc: Map<string, Node<'Msg>>) (n: Node<'Msg>) =
                NodeIndex.children n
                |> List.fold (fun acc c -> seats (Map.add c.Id n acc) c) acc

            let parents = seats Map.empty b

            // Outermost first: a re-inserted node brings its whole new subtree.
            let rec flagged (n: Node<'Msg>) : Node<'Msg> list =
                if moved n then
                    [ n ]
                else
                    descendantNodes n |> List.collect flagged

            let targets = descendantNodes b |> List.collect flagged

            let ops =
                targets
                |> List.map (fun n ->
                    match Map.tryFind n.Id parents with
                    | None -> None
                    | Some parent ->
                        let order = NodeIndex.children parent |> List.map (fun c -> NodeId c.Id)

                        Some
                            [ KeptOp.ofOp (TreeOp.RemoveNode(NodeId n.Id))
                              KeptOp.ofOp (TreeOp.InsertChild(NodeId parent.Id, n))
                              if List.last order <> NodeId n.Id then
                                  KeptOp.ofOp (TreeOp.ReorderChildren(NodeId parent.Id, order)) ])

            if ops |> List.forall Option.isSome then
                Some(ops |> List.collect Option.get)
            else
                None

    /// Internal seam allowing test harnesses to observe shell-encoding calls without
    /// widening the public API surface.
    let internal tryDiffKeptWith<'Msg>
        (encode: Node<'Msg> -> string)
        (a: Node<'Msg>)
        (b: Node<'Msg>)
        : Result<KeptOp<'Msg> list, ApplyError> =
        if obj.ReferenceEquals(box a, box b) then
            Ok []
        elif a.Id <> b.Id then
            Ok [ KeptOp.ofOp (TreeOp.ReplaceRoot b) ]
        else
            let pruned = pruneReferenceEqual a b

            let effectiveEncode =
                if pruned.Stubs.Count = 0 then
                    encode
                else
                    fun (n: Node<'Msg>) ->
                        match pruned.Stubs.TryGetValue n.Id with
                        | true, stub when obj.ReferenceEquals(box n, box stub) -> ""
                        | _ -> encode n

            match
                Diff.toOpsWith
                    effectiveEncode
                    Policy.none
                    (OpScope.contained canHold NodeIndex.witness<'Msg> idWitness)
                    pruned.Before
                    pruned.After
            with
            | Ok [] -> Ok []
            | Ok script ->
                let lowered = lowerScript pruned.OrigBefore pruned.OrigAfter script

                if not pruned.HasKept then
                    Ok lowered
                else
                    match envelopeFloor a b with
                    | Some floor -> Ok(lowered @ floor)
                    | None -> Ok [ KeptOp.ofOp (TreeOp.ReplaceRoot b) ]
            | Error e -> Error(refusal e)

    /// Internal unpruned baseline for Phase 2821 equivalence property tests (compares
    /// byte-identical output with and without the reference-equal subtree short-circuit).
    let internal tryDiffKeptUnpruned<'Msg> (a: Node<'Msg>) (b: Node<'Msg>) : Result<KeptOp<'Msg> list, ApplyError> =
        if a.Id <> b.Id then
            Ok [ KeptOp.ofOp (TreeOp.ReplaceRoot b) ]
        else
            match
                Diff.toOpsWith
                    CanonicalJson.encodeNode
                    Policy.none
                    (OpScope.contained canHold NodeIndex.witness<'Msg> idWitness)
                    a
                    b
            with
            | Ok [] -> Ok []
            | Ok script ->
                let lowered = lowerScript (byIdDict a) (byIdDict b) script

                match envelopeFloor a b with
                | Some floor -> Ok(lowered @ floor)
                | None -> Ok [ KeptOp.ofOp (TreeOp.ReplaceRoot b) ]
            | Error e -> Error(refusal e)

    /// `tryDiff` with each op's kept-member slot (WIRE_FORMAT §15.8, Phase 2880): folding the
    /// script through `Apply.applyKept` against `a` reconstructs `b` with its kept members. A
    /// change confined to the kind's kept members takes the `EditNode` floor, its slot
    /// carrying the new kind's; one on a node's envelope removes and re-inserts the node at
    /// its seat, or replaces the root.
    let tryDiffKept<'Msg> (a: Node<'Msg>) (b: Node<'Msg>) : Result<KeptOp<'Msg> list, ApplyError> =
        tryDiffKeptWith CanonicalJson.encodeNode a b

    /// Diff `a` → `b` into an applyable `TreeOp` list, or Core's refusal under
    /// the tier's name for it. Folding an `Ok` script through `Apply.apply`
    /// against `a` reconstructs `b` (canonical equality, up to the two envelope
    /// slots no op expresses — see the preamble — and the kept members an op's slot
    /// carries, which `tryDiffKept` keeps). Two roots with different ids diff to
    /// `[ ReplaceRoot b ]`, the one op that may change the root id.
    let tryDiff<'Msg> (a: Node<'Msg>) (b: Node<'Msg>) : Result<TreeOp<'Msg> list, ApplyError> =
        tryDiffKept a b |> Result.map (List.map _.Op)

    /// Diff `a` → `b` into an applyable `TreeOp` list (`tryDiff`). A pair Core
    /// refuses — a tree carrying an id twice, which no id-addressed script can
    /// reach — diffs to the wholesale `[ ReplaceRoot b ]`, which reaches any
    /// `b`; a caller that must know the difference calls `tryDiff`.
    let diff<'Msg> (a: Node<'Msg>) (b: Node<'Msg>) : TreeOp<'Msg> list =
        match tryDiff a b with
        | Ok ops -> ops
        | Error _ -> [ TreeOp.ReplaceRoot b ]

    /// `diff` with each op's kept-member slot (`tryDiffKept`).
    let diffKept<'Msg> (a: Node<'Msg>) (b: Node<'Msg>) : KeptOp<'Msg> list =
        match tryDiffKept a b with
        | Ok ops -> ops
        | Error _ -> [ KeptOp.ofOp (TreeOp.ReplaceRoot b) ]

    /// Diff `a` → `b` as a single atomic unit: wraps the op list in `Batch`
    /// when there are ≥2 ops (one interaction = one atomic patch, per Phase
    /// 152), passes a single op through unwrapped, and yields `[]` unchanged.
    let diffBatched<'Msg> (a: Node<'Msg>) (b: Node<'Msg>) : TreeOp<'Msg> list =
        match diff a b with
        | []
        | [ _ ] as ops -> ops
        | many -> [ TreeOp.Batch many ]

    // ── Undo (Phase 2304) ──────────────────────────────────────────────────

    /// The op as a Core skeleton op, when it is one of the structural five
    /// (`InsertChild` / `RemoveNode` / `MoveNode` / `ReorderChildren`, and a
    /// `Batch` of them); `None` for a vertical op or a batch holding one.
    let rec private toSkeleton<'Msg> (op: TreeOp<'Msg>) : SkeletonOp<Node<'Msg>, NodeId> option =
        match op with
        | TreeOp.InsertChild(parent, child) -> Some(SkeletonOp.InsertChild(parent, child))
        | TreeOp.RemoveNode target -> Some(SkeletonOp.RemoveNode target)
        | TreeOp.MoveNode(target, newParent) -> Some(SkeletonOp.MoveNode(target, newParent))
        | TreeOp.ReorderChildren(parent, order) -> Some(SkeletonOp.ReorderChildren(parent, order))
        | TreeOp.Batch inner ->
            let mapped = inner |> List.choose toSkeleton

            if List.length mapped = List.length inner then
                Some(SkeletonOp.Batch mapped)
            else
                None
        | _ -> None

    /// A structural inverse back on `TreeOp`. Core's inverse of a structural op
    /// is structural; an `UpdateNode` cannot arise, and answers `None`.
    let rec private ofSkeleton<'Msg> (op: SkeletonOp<Node<'Msg>, NodeId>) : TreeOp<'Msg> option =
        match op with
        | SkeletonOp.InsertChild(parent, child) -> Some(TreeOp.InsertChild(parent, child))
        | SkeletonOp.RemoveNode target -> Some(TreeOp.RemoveNode target)
        | SkeletonOp.MoveNode(target, newParent) -> Some(TreeOp.MoveNode(target, newParent))
        | SkeletonOp.ReorderChildren(parent, order) -> Some(TreeOp.ReorderChildren(parent, order))
        | SkeletonOp.Batch inner ->
            let mapped = inner |> List.choose ofSkeleton

            if List.length mapped = List.length inner then
                Some(TreeOp.Batch mapped)
            else
                None
        | SkeletonOp.UpdateNode _ -> None

    /// The ops that undo `op` against the tree it was applied to (`pre`): for
    /// the structural five, Core's `Ops.invert` over the tier's witnesses, whose
    /// law is `apply (invert op pre) (apply op pre) = pre`; for a vertical op —
    /// and a structural one Core cannot address, such as a node held at a
    /// non-structural position, which the tier's engine reaches and Core's
    /// structural witness does not — the diff from the post-state back to
    /// `pre`. An op the apply engine refuses has no post-state and answers `[]`.
    let inverse<'Msg> (op: TreeOp<'Msg>) (pre: Node<'Msg>) : TreeOp<'Msg> list =
        match Fuaran.UI.Ops.Apply.apply op pre with
        | Error _ -> []
        | Ok post ->
            let viaCore =
                toSkeleton op
                |> Option.bind (fun skeleton ->
                    match Ops.invert nodeWitness<_> idWitness skeleton pre with
                    | Ok inv -> ofSkeleton inv
                    | Error _ -> None)

            match viaCore with
            | Some inv -> [ inv ]
            | None -> diff post pre
