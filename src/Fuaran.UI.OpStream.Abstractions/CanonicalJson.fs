module Fuaran.UI.OpStream.Abstractions.CanonicalJson

// ============================================================================
//  Canonical-JSON encoder.
//
//  Pinned algorithm in docs/migrations/12-Z-op-stream.md. Two consumers:
//
//   1. Hash chain (server-side). `HashChain.computeHash` calls `encodeOp`
//      to produce the canonical string that feeds SHA-256.
//
//   2. AI pre-emit self-check (Fable-side). Authors call `encodeNode tree`
//      and pipe the result through `ArgsJsonContract.validate` to catch
//      wire-shape violations cheaper than the apply-engine envelope.
//
//  One design (Phase 2061): every payload is built as a `JVal` by the
//  GENERATED structural layer (`Fuaran.UI.Generated.encode*Json`), the op
//  envelope is a `JVal` built here, and the whole is rendered once by
//  `Canonical.write Rendering.CrossHost` — Ordinal-sorted keys, the canonical
//  string escape and the pinned float layout, the same rendering a node gets.
//  This file owns only the op codec's POLICY: which op cases exist, the §16
//  projection of the Node-bearing payloads, and how an obj-erased payload is
//  spelled.
//
//  Fable-compatible: no reflection, no `System.Security.*`.
//
//  Closure rendering: function-typed payloads (Binding accessors, Action
//  callbacks, FormFieldKind onChange handlers, CellKindErased actions,
//  Column.Value projections, etc.) render as the sentinel `"<closure>"`.
//  This is the v1 limitation called out in the migration doc — two ops
//  differing only in opaque `'Msg` / closure payloads hash identically.
//
//  obj-typed values: best-effort dispatch. Recognised primitives (string,
//  bool, integer, float, timestamps) encode as their JSON value; a
//  `ReplaceBinding`'s `Static` value the decoder's own shapes describe is
//  written as carried (Phase 2944), and its `State` default still holding a
//  null is not written (Phase 2953); anything else renders as the sentinel
//  `"<opaque>"`. No reflection over arbitrary types.
// ============================================================================

open System
open System.Runtime.CompilerServices
open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Ops.Types

let private opaqueSentinel = "<opaque>"

// ─── The obj-erased payload ───────────────────────────────────────────────
//
// `PropValue.Native` and `ReplaceBinding`'s `Binding<obj>` payload positions
// carry in-process values. The recognised primitives spell as their JSON value;
// anything else — a host domain type, a list, a `JVal` boxed as `obj` —
// collapses to `"<opaque>"`, which preserves canonicalisation without inventing
// content the encoder cannot see (the residual-opaque boundary, WIRE_FORMAT.md
// §"Typed Static payloads"). One position is narrower: a `ReplaceBinding`'s
// `Static` value (see `bindingJson`).
//
// A NULL reference in a position that writes one (`UpdateProp`'s value, a
// `Filter` / `Selection` `defaultValue`) is NOT opaque: it is UNENCODABLE, and
// the op's text carries the bare `null` token no reader accepts, so a consumer
// that parses the encoding reports the op as one the codec cannot encode
// (the program loop's `unencodable-op`) rather than receiving a value it would
// read as data. The `JVal` model has no `null`, so the payload stands in as
// `nullMarker` — a string carrying a lone surrogate, which no encodable string
// holds — and `encodeOp` re-spells that one token. (`Static.value` and
// `State.defaultValue` omit a null payload instead: Phase 677's absence rule.)
//
// An `int64` outside Int32 rides as a double — exact, with the same digits, up
// to 2^53, which is all a reader keeps of a longer integer token anyway (Phase
// 2061's ruling, recorded in its outcome).

let private nullMarker = string (char 0xD800) + "null"

let private floatJson (f: float) : JVal =
    // A non-finite double rides as its quoted sentinel string (WIRE_FORMAT §5),
    // built here so the value stays renderable by the guarded writer.
    if Double.IsNaN f then JStr "NaN"
    elif Double.IsPositiveInfinity f then JStr "Infinity"
    elif Double.IsNegativeInfinity f then JStr "-Infinity"
    else JFloat f

let private int64Json (n: int64) : JVal =
    if n >= int64 Int32.MinValue && n <= int64 Int32.MaxValue then
        JInt(int n)
    else
        JFloat(float n)

let private payloadJson (v: obj | null) : JVal =
    match v with
    | null -> JStr nullMarker
    | :? string as s -> JStr s
    | :? bool as b -> JBool b
    | :? int as n -> JInt n
    | :? int64 as n -> int64Json n
    | :? float as f -> floatJson f
    | :? float32 as f -> floatJson (float f)
    | :? DateTimeOffset as t -> int64Json (t.ToUnixTimeSeconds())
    | :? DateTime as t -> int64Json (DateTimeOffset(t.ToUniversalTime(), TimeSpan.Zero).ToUnixTimeSeconds())
    | _ -> JStr opaqueSentinel

/// `UpdateProp`'s two-population payload: `Wire` is already a `JVal`; `Native`
/// keeps the best-effort scalar encode above.
let private propValueJson (v: PropValue) : JVal =
    match v with
    | PropValue.Native o -> payloadJson o
    | PropValue.Wire j -> j

// ─── The ReplaceBinding payload ───────────────────────────────────────────
//
// The binding encodes through the generated layer, so an op's binding and a
// node's binding are one encoder. Ahead of it, this projection spells two
// in-process constructions as the canonical ABSENCE the format requires:
//
//   - a null `Static.value` / `State.defaultValue` — absence is structural and
//     `null` appears nowhere in a canonical emission (WIRE_FORMAT §2, Phase
//     677). A null `Filter` / `Selection` `defaultValue` is left to the
//     payload encoder, which spells it unencodable (see `nullMarker`);
//   - an EMPTY `Query.dependsOn` / `Transform.params` / `Expr.params` list —
//     each is "omitted when empty" (§3.3).
//
// Identity on every binding a decoder produces, so decoded ops pay nothing.

let private present (v: 'T option) : 'T option =
    match v with
    | Some p when isNull (box p) -> None
    | other -> other

let private nonEmpty (xs: 'a list option) : 'a list option =
    match xs with
    | Some [] -> None
    | other -> other

let rec private canonicalBinding<'T> (b: Binding<'T>) : Binding<'T> =
    let parameters (ps: TransformParam list option) : TransformParam list option =
        nonEmpty ps
        |> Option.map (
            List.map (fun p ->
                { p with
                    From = canonicalBinding<JVal> p.From })
        )

    match b with
    | Binding.Static v -> Binding.Static(present v)
    | Binding.Query(name, accessor, dependsOn) -> Binding.Query(name, accessor, nonEmpty dependsOn)
    | Binding.Filter(name, defaultValue) -> Binding.Filter(name, defaultValue)
    | Binding.Selection(nodeId, accessor, defaultValue, field) ->
        Binding.Selection(nodeId, accessor, defaultValue, field)
    | Binding.State(key, defaultValue) -> Binding.State(key, present defaultValue)
    | Binding.Local(flushOn, format, initialFrom, onCommit, parse, codec, commitTo) ->
        Binding.Local(flushOn, format, canonicalBinding<'T> initialFrom, onCommit, parse, codec, commitTo)
    | Binding.Format(source, format, locale) -> Binding.Format(canonicalBinding<float> source, format, locale)
    | Binding.I18n(key, args) ->
        Binding.I18n(key, args |> Option.map (Map.map (fun _ arg -> canonicalBinding<JVal> arg)))
    | Binding.Transform(source, pipeline, ps) ->
        let source =
            match source with
            | TransformSource.Live(live, initial) -> TransformSource.Live(canonicalBinding<JVal> live, initial)
            | data -> data

        Binding.Transform(source, pipeline, parameters ps)
    | Binding.Expr(expr, ps) -> Binding.Expr(expr, parameters ps)
    | Binding.Now _
    | Binding.Computed _
    | Binding.Invoke _ -> b

// ─── A ReplaceBinding's Static value — written as carried ─────────────────
//
// Phase 2944 (WIRE_FORMAT §5, ruled 2026-12-02): the op does not type its
// `Static` value, so an object or an array the op decoded is written as carried —
// the decoder's own shapes (`Map<string,obj>`, `obj list`) re-encoded canonically,
// rule 3 inside it — and never replaced by `"<opaque>"`, since an op whose bytes
// do not hold its value cannot be replayed. A value still holding a null after
// rule 3 is not written at all. A host's own in-process object the wire cannot
// decompose keeps `"<opaque>"` (rule 11). An in-process list or map of readable
// values is indistinguishable from a decoded one, and is written the same way.
//
// Phase 2953 (§5 rule 4): a `State` default the op decoded that still holds a null
// after rule 3 (a null array element) is not written either, and is then no default.
// A default rule 3 leaves something of is the op's kept slot's to write, at its own
// path (`JsonDecode`'s `structuredDefaults`); a string default, `"<opaque>"` among
// them, is a readable scalar and is untouched.

[<Sealed>]
type private Carried(value: JVal) =
    member _.Value = value

let private bindingPayloadJson (v: obj | null) : JVal =
    match v with
    | :? Carried as c -> c.Value
    | _ -> payloadJson v

let private undecomposed (v: obj) : bool =
    not (v :? string) && payloadJson v = JStr opaqueSentinel

let private writtenAsCarried (b: Binding<obj>) : Binding<obj> =
    match b with
    | Binding.Static(Some v) when undecomposed v ->
        match Fuaran.UI.Ops.JsonDecode.Coerce.staticValue v with
        | None -> b
        | Some None -> Binding.Static None
        | Some(Some j) -> Binding.Static(Some(Carried j :> obj))
    | Binding.State(key, Some v) when undecomposed v ->
        match Fuaran.UI.Ops.JsonDecode.Coerce.staticValue v with
        | Some None -> Binding.State(key, None)
        | _ -> b
    | _ -> b

let private bindingJson (b: Binding<obj>) : JVal =
    Fuaran.UI.Generated.encodeBindingJson bindingPayloadJson (writtenAsCarried (canonicalBinding b))

// ─── Node / kind / envelope-record encoding — the GENERATED encoder ────────
//
// Phase 694: `Fuaran.UI.Generated` owns node / kind / state / style encoding
// (proven byte-identical over the wire corpus).
//
// The §16 canonical-form projection (`Introspect.canonicalForm`) runs ABOVE
// the structural encoder — the policy half (an explicit auto-binding value, an
// all-default style, an all-None state each re-encode as the canonical
// ABSENCE). Identity on already-canonical trees, so decoded trees pay nothing.
//
// THE INVARIANT: every payload which can CONTAIN a `Node` routes through the
// projection. Three do — `nodeJson`, `nodeKindJson`, `stateBehaviourJson` — and
// the third only since the cross-host fuzz exchange caught it bypassing them
// (see its own note below). The rest carry no `Node` and so have nothing to
// project: `SemanticStyle` is bare enum fields (its omit-when-default is
// structural, owned by the generated encoder); `PropValue` is a scalar /
// `"<opaque>"` `Native` or an already-canonical `Wire` JVal; `Binding` resolves
// to values. Adding a Node-bearing payload to any of them means adding the
// projection in the same change.

// ─── Phase 2880 — kept members (WIRE_FORMAT §15.8) ─────────────────────────
//
// A node's `KeptMembers` hold the members its JSON carried that its shape does not
// declare, by path inside the node. The generated encoder writes none of them (the slot is
// host-only), so they are spliced into its `JVal` here, before render; the renderer sorts
// every object's keys, so each lands at its ordinal place among the declared ones (§15.8
// rule 1). A child node's members are its own: the walk below finds each child's place
// through `NodeChildren.slots`, the one enumeration of where a node holds another.

/// The wire path of a `NodeChildren` slot label (`fallback`, `state.onLoading`,
/// `Box.children[2]`, `ErrorBoundary.child`, `Switch.cases[0].child`, `Switch.default`,
/// `FragmentRef.args[k]`, `Mount.inputs[k]`). A label that begins with a kind's name is a
/// position inside `kind`; a slot argument's node is its entry's `tree`. A kind member that
/// holds ONE node (a `FragmentDecl` body) is labelled as a list of one (`FragmentDecl.body[0]`)
/// and is that member on the wire.
let private slotWirePath (label: string) : PathSegment list option =
    let singleNode (name: string) =
        match label.IndexOf '.' with
        | dot when dot > 0 ->
            Map.tryFind (label.Substring(0, dot)) Fuaran.UI.Ops.WireShapes.kinds
            |> Option.exists (List.contains (name, Fuaran.UI.Ops.WireShapes.Shape.Node))
        | _ -> false

    let rec tokens (text: string) (acc: PathSegment list) : PathSegment list option =
        let text = if text.StartsWith "." then text.Substring 1 else text

        if text = "" then
            Some(List.rev acc)
        else
            let stop = text.IndexOfAny [| '.'; '[' |]

            let name, tail =
                if stop < 0 then
                    text, ""
                else
                    text.Substring(0, stop), text.Substring stop

            let acc = PathSegment.Key name :: acc

            if tail.StartsWith "[" then
                match tail.IndexOf ']' with
                | close when close > 0 ->
                    let inner = tail.Substring(1, close - 1)
                    let after = tail.Substring(close + 1)

                    match name with
                    | "args"
                    | "inputs" -> tokens after (PathSegment.Key "tree" :: PathSegment.Key inner :: acc)
                    | _ when
                        inner = "0"
                        && acc = [ PathSegment.Key name; PathSegment.Key "kind" ]
                        && singleNode name
                        ->
                        tokens after acc
                    | _ ->
                        match Int32.TryParse inner with
                        | true, ix -> tokens after (PathSegment.Index ix :: acc)
                        | _ -> None
                | _ -> None
            else
                tokens tail acc

    match label.IndexOf '.' with
    | dot when dot > 0 && Char.IsUpper label.[0] -> tokens (label.Substring(dot + 1)) [ PathSegment.Key "kind" ]
    | _ -> tokens label []

/// `j` with `f` applied to the value at `path`; a path that does not resolve leaves `j`.
let rec private updateAt (path: PathSegment list) (f: JVal -> JVal) (j: JVal) : JVal =
    match path, j with
    | [], _ -> f j
    | PathSegment.Key k :: rest, JObj members ->
        JObj(
            members
            |> List.map (fun (mk, v) -> if mk = k then mk, updateAt rest f v else mk, v)
        )
    | PathSegment.Index i :: rest, JArr items ->
        JArr(items |> List.mapi (fun ix v -> if ix = i then updateAt rest f v else v))
    | _ -> j

/// The declared members of an object of shape `s` holding `o`: its `$type` picks a kind's, an
/// op's or a union case's table, and a node's is the envelope's.
let private declaredMembers
    (s: Fuaran.UI.Ops.WireShapes.Shape)
    (o: JVal)
    : (string * Fuaran.UI.Ops.WireShapes.Shape) list option =
    let tag () =
        match o with
        | JObj members ->
            match List.tryFind (fun (k, _) -> k = "$type") members with
            | Some(_, JStr t) -> Some t
            | _ -> None
        | _ -> None

    match s with
    | Fuaran.UI.Ops.WireShapes.Shape.Node -> Some Fuaran.UI.Ops.WireShapes.node
    | Fuaran.UI.Ops.WireShapes.Shape.Kind ->
        tag () |> Option.bind (fun t -> Map.tryFind t Fuaran.UI.Ops.WireShapes.kinds)
    | Fuaran.UI.Ops.WireShapes.Shape.Op -> tag () |> Option.bind (fun t -> Map.tryFind t Fuaran.UI.Ops.WireShapes.ops)
    | Fuaran.UI.Ops.WireShapes.Shape.Record r -> Map.tryFind r Fuaran.UI.Ops.WireShapes.records
    | Fuaran.UI.Ops.WireShapes.Shape.Union u ->
        Map.tryFind u Fuaran.UI.Ops.WireShapes.unions
        |> Option.bind (fun cases -> tag () |> Option.bind (fun t -> Map.tryFind t cases))
    | _ -> None

/// `members` with the compact spelling that stands for member `k` written in full, when a kept
/// member must enter `k`: a `Switch` writes `on`'s `State` with no default as `stateKey` (§3.2),
/// and a default the string selector cannot read is carried under `on` (§5), so the binding is
/// written as `on` with its default (Phase 2946). `None` where `k` has no compact spelling here.
let private expandCompact (k: string) (members: (string * JVal) list) : (string * JVal) list option =
    let isSwitch =
        List.exists (fun (mk, x) -> mk = "$type" && x = JStr "Switch") members

    match k, List.tryFind (fun (mk, _) -> mk = "stateKey") members with
    | "on", Some(_, JStr key) when isSwitch ->
        Some(
            (members |> List.filter (fun (mk, _) -> mk <> "stateKey"))
            @ [ "on", JObj [ "$type", JStr "State"; "key", JStr key ] ]
        )
    | _ -> None

/// `j`, an object of shape `s`, with the member at `path` set to `v`. An enclosing record the
/// generated encoding omitted because it is at its default (a style holding no declared member)
/// is written with the member, at its ordinal place (§15.8), and an enclosing binding the
/// generated encoding wrote in a compact spelling is written in full (`expandCompact`). Any other
/// absent enclosing object leaves `j`: an entry whose object an op replaced is gone from the slot
/// already (§15.8, what an op does), and a union case has no default spelling to write.
let rec private setIn (s: Fuaran.UI.Ops.WireShapes.Shape) (path: PathSegment list) (v: JVal) (j: JVal) : JVal =
    match path, j with
    | [ PathSegment.Key k ], JObj members -> JObj((members |> List.filter (fun (mk, _) -> mk <> k)) @ [ k, v ])
    | PathSegment.Key k :: rest, JObj members ->
        let child =
            match s with
            | Fuaran.UI.Ops.WireShapes.Shape.Map entry -> Some entry
            | _ ->
                declaredMembers s j
                |> Option.bind (List.tryFind (fun (n, _) -> n = k))
                |> Option.map snd
            |> Option.defaultValue Fuaran.UI.Ops.WireShapes.Shape.Leaf

        if List.exists (fun (mk, _) -> mk = k) members then
            JObj(
                members
                |> List.map (fun (mk, x) -> if mk = k then mk, setIn child rest v x else mk, x)
            )
        else
            match child, rest with
            | Fuaran.UI.Ops.WireShapes.Shape.Record _, PathSegment.Key _ :: _ ->
                JObj(members @ [ k, setIn child rest v (JObj []) ])
            | _ ->
                match expandCompact k members with
                | Some expanded -> setIn s path v (JObj expanded)
                | None -> j
    | PathSegment.Index i :: rest, JArr items ->
        let item =
            match s with
            | Fuaran.UI.Ops.WireShapes.Shape.List item -> item
            | _ -> Fuaran.UI.Ops.WireShapes.Shape.Leaf

        JArr(items |> List.mapi (fun ix x -> if ix = i then setIn item rest v x else x))
    | _ -> j

/// A node's encoding with every node's kept members written back, its own and its children's.
let rec private withKept<'Msg> (n: Node<'Msg>) (j: JVal) : JVal =
    let own =
        Fuaran.UI.HostPrelude.KeptMembers.entries n.KeptMembers
        |> List.fold (fun acc (path, v) -> setIn Fuaran.UI.Ops.WireShapes.Shape.Node path v acc) j

    Fuaran.UI.NodeChildren.slots n
    |> List.fold
        (fun acc slot ->
            match slotWirePath slot.Label with
            | Some path -> updateAt path (withKept slot.Node) acc
            | None -> acc)
        own

let private nodeJson<'Msg> (n: Node<'Msg>) : JVal =
    let canonical = Fuaran.UI.Ops.Introspect.canonicalForm n
    withKept canonical (Fuaran.UI.Generated.encodeNodeJson canonical)

/// A kind's encoding with the kept members of every node it holds written back (an
/// `EditNode`'s new kind can hold children). The kind's own kept members ride in the op's
/// slot, since a kind alone has no node to hold them: `kept` is that slot's entries under the
/// kind. A form field's or a filter chip's value holding one of them is written, with the
/// object, whatever it equals (WIRE_FORMAT §15.8 rule 5, inside an op since Phase 2926), as
/// `Introspect.canonicalForm` spares one a node's slot holds; the §16 collapse takes the rest.
let private nodeKindJson<'Msg> (kept: (PathSegment list * JVal) list) (k: NodeKind<'Msg>) : JVal =
    let holdsKept (items: string) (i: int) =
        let at =
            [ PathSegment.Key items
              PathSegment.Index i
              PathSegment.Key "kind"
              PathSegment.Key "value" ]

        kept
        |> List.exists (fun (p, _) -> List.length p > at.Length && List.truncate at.Length p = at)

    let spare (pick: int -> bool) (original: 'a list) (collapsed: 'a list) =
        List.mapi2 (fun i o c -> if pick i then o else c) original collapsed

    let canonical =
        match k, Fuaran.UI.Ops.Introspect.canonicalFormKind k with
        | NodeKind.Form o, NodeKind.Form c ->
            NodeKind.Form
                { c with
                    Fields = spare (holdsKept "fields") o.Fields c.Fields }
        | NodeKind.Filters o, NodeKind.Filters c ->
            NodeKind.Filters
                { c with
                    Items = spare (holdsKept "items") o.Items c.Items }
        | _, c -> c

    let encoded = Fuaran.UI.Generated.encodeNodeKindJson canonical

    let scratch: Node<'Msg> =
        { Id = "«kind-scratch»"
          Kind = canonical
          State = None
          Style = None
          Accessibility = None
          Motion = None
          Fallback = None
          ExtraAttributes = None
          KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
          Tooltip = None
          Visible = None }

    match Fuaran.UI.NodeChildren.slots scratch with
    | [] -> encoded
    | slots ->
        slots
        |> List.fold
            (fun acc slot ->
                match slotWirePath slot.Label with
                | Some(PathSegment.Key "kind" :: path) -> updateAt path (withKept slot.Node) acc
                | _ -> acc)
            encoded

/// `StateBehaviour` carries `onLoading` / `onEmpty` **Node** payloads, so it
/// needs the §16 projection exactly as the two encoders above do — it once
/// spliced the raw record straight into the structural encoder, and a
/// `TreeOp.UpdateState` whose state node was (say) a `Filters` strip with an
/// explicit self-referential auto binding therefore emitted PRE-canonical
/// bytes on the one op path that skipped the projection. Found by the
/// cross-host fuzz exchange; pinned deterministically in
/// `Fuaran.UI.OpStream.Tests/CanonicalFormOpTests.fs`.
///
/// The projection maps over the two Node slots rather than routing a scratch
/// envelope through `canonicalForm` (the `canonicalFormKind` shape), because
/// `canonicalForm` collapses an all-`None` state to absence — correct for a
/// node's own `State` field, wrong for an op that explicitly SETS one, where
/// there is no absence to collapse to. `OnError` is `ErrorPayload -> Node`:
/// no node to project until it is applied. Nested state inside the spliced
/// nodes is reached by `canonicalForm`'s own recursion.
///
/// The two nodes keep their own kept members (Phase 2880), as every node does.
let private stateBehaviourJson<'Msg> (s: StateBehaviour<'Msg>) : JVal =
    let onLoading = s.OnLoading |> Option.map Fuaran.UI.Ops.Introspect.canonicalForm
    let onEmpty = s.OnEmpty |> Option.map Fuaran.UI.Ops.Introspect.canonicalForm

    let keep (key: string) (n: Node<'Msg> option) (j: JVal) =
        match n with
        | Some node -> updateAt [ PathSegment.Key key ] (withKept node) j
        | None -> j

    Fuaran.UI.Generated.encodeStateBehaviourJson
        { s with
            OnLoading = onLoading
            OnEmpty = onEmpty }
    |> keep "onLoading" onLoading
    |> keep "onEmpty" onEmpty

/// Phase 2291 — the `PatchStyle` payload: exactly the members the delta sets,
/// each a bare token string. Unlike the `SemanticStyle` encoder a default token
/// is NOT omitted: in a delta it is the edit.
let private styleDeltaJson (d: StyleDelta) : JVal =
    JObj(StyleDelta.wireMembers d |> List.map (fun (k, v) -> k, JStr v))

// ─── TreeOp encoder ───────────────────────────────────────────────────────

let private nodeIdJson (NodeId raw) : JVal = JStr raw

/// An op's encoding, given its kept-member slot's entries (`[]` for an op an author built):
/// they decide which of an `EditNode`'s new kind's values are written (§15.8 rule 5).
let rec private treeOpJsonKept<'Msg> (kept: (PathSegment list * JVal) list) (op: TreeOp<'Msg>) : JVal =
    let under (prefix: PathSegment list) =
        kept
        |> List.choose (fun (p, v) ->
            if List.length p > prefix.Length && List.truncate prefix.Length p = prefix then
                Some(List.skip prefix.Length p, v)
            else
                None)

    match op with
    | TreeOp.EditNode(target, newKind) ->
        Canonical.typed
            "EditNode"
            [ "newKind", nodeKindJson (under [ PathSegment.Key "newKind" ]) newKind
              "target", nodeIdJson target ]
    | TreeOp.UpdateProp(target, path, value) ->
        Canonical.typed "UpdateProp" [ "path", JStr path; "target", nodeIdJson target; "value", propValueJson value ]
    | TreeOp.ReplaceBinding(target, slot, binding) ->
        Canonical.typed
            "ReplaceBinding"
            [ "binding", bindingJson binding
              "slot", JStr slot
              "target", nodeIdJson target ]
    | TreeOp.UpdateStyle(target, style) ->
        Canonical.typed
            "UpdateStyle"
            [ "style", Fuaran.UI.Generated.encodeSemanticStyleJson style
              "target", nodeIdJson target ]
    | TreeOp.PatchStyle(target, delta) ->
        Canonical.typed "PatchStyle" [ "style", styleDeltaJson delta; "target", nodeIdJson target ]
    | TreeOp.UpdateState(target, state) ->
        Canonical.typed "UpdateState" [ "state", stateBehaviourJson state; "target", nodeIdJson target ]
    | TreeOp.UpdateAccessibility(target, accessibility) ->
        Canonical.typed
            "UpdateAccessibility"
            [ "accessibility", Fuaran.UI.Generated.encodeAccessibilityJson accessibility
              "target", nodeIdJson target ]
    | TreeOp.UpdateTooltip(target, tooltip) ->
        Canonical.typed
            "UpdateTooltip"
            [ "target", nodeIdJson target
              match tooltip with
              | Some text -> "tooltip", Fuaran.UI.Generated.encodeTextSourceJson text
              | None -> () ]
    | TreeOp.AppendText(target, delta) ->
        Canonical.typed "AppendText" [ "delta", JStr delta; "target", nodeIdJson target ]
    | TreeOp.InsertChild(parentId, child) ->
        Canonical.typed "InsertChild" [ "child", nodeJson child; "parentId", nodeIdJson parentId ]
    | TreeOp.RemoveNode target -> Canonical.typed "RemoveNode" [ "target", nodeIdJson target ]
    | TreeOp.MoveNode(target, newParentId) ->
        Canonical.typed "MoveNode" [ "newParentId", nodeIdJson newParentId; "target", nodeIdJson target ]
    | TreeOp.ReorderChildren(parentId, newOrder) ->
        Canonical.typed
            "ReorderChildren"
            [ "newOrder", JArr(List.map nodeIdJson newOrder)
              "parentId", nodeIdJson parentId ]
    | TreeOp.ReplaceRoot node -> Canonical.typed "ReplaceRoot" [ "node", nodeJson node ]
    | TreeOp.Batch ops ->
        Canonical.typed
            "Batch"
            [ "ops",
              JArr(
                  ops
                  |> List.mapi (fun i m -> treeOpJsonKept (under [ PathSegment.Key "ops"; PathSegment.Index i ]) m)
              ) ]

let private treeOpJson<'Msg> (op: TreeOp<'Msg>) : JVal = treeOpJsonKept [] op

// The public entry points below are one-line calls into this renderer, which
// the F# optimiser would otherwise inline into a CONSUMER's assembly, carrying a
// reference to `Rendering.CrossHost` (in `Fuaran.Core.Text`) into code that never
// referenced it: a consumer compiling against this package would then need a
// reference it did not ask for. `NoInlining` on each keeps the dependency here.
let private render (v: JVal) : string = Canonical.write Rendering.CrossHost v

/// The rendered `nullMarker` token, re-spelled as the bare `null` an
/// unencodable payload writes. Only an op holding a null payload carries it.
let private nullMarkerToken = render (JStr nullMarker)

let private renderOp (v: JVal) : string =
    let text = render v

    if text.Contains nullMarkerToken then
        text.Replace(nullMarkerToken, "null")
    else
        text

// ─── Public surface ───────────────────────────────────────────────────────

/// Encode a `Node<'Msg>` to its canonical JSON string. Fable-compatible —
/// no reflection, no `System.Security.*`. Closure-bearing payloads render
/// as the `"<closure>"` sentinel (v1 limitation, see migration doc).
///
/// Pairs with `ArgsJsonContract.validate` as the AI pre-emit self-check —
/// `encodeNode tree |> ArgsJsonContract.validate` catches wire-shape
/// violations cheaper than the apply-engine envelope.
///
/// **Which encoder a tool that emits wire JSON uses (Phase 1921).** THIS one:
/// the bytes an AI tool, a CLI verb or any other emitter hands out as a node's
/// wire JSON are `encodeNode`'s, the encoding the wire-format corpus certifies
/// and every other host's parity tables are cut against. `Generated.encodeNode`
/// is the STRUCTURAL encoder: it spells whatever tree it is given, so over a
/// tree the §16 projection would rewrite (an explicit auto-binding value, an
/// all-default style, an all-`None` state) it emits bytes no other host
/// produces. An emitter below this layer, which cannot reach the projection
/// (`SchemaForm.deriveWire` in `Fuaran.UI`), may use the structural encoder only
/// over trees it constructs canonically, and pins that with a test comparing
/// its bytes with this function's — `SchemaFormParityTests` is the instance.
[<MethodImpl(MethodImplOptions.NoInlining)>]
let encodeNode<'Msg> (node: Node<'Msg>) : string = render (nodeJson node)

/// One place a tree would lose behaviour on the way to the wire (Phase 577):
/// the node carrying the closure, and which slot holds it.
///
/// `Slot` is spelled with `SlotCapability`'s `Type.slot` names
/// (`"Action.Dispatch.msg"`, `"Action.Call.onResult"`,
/// `"Action.ReadFileBody.onRead"`), so a report from here names the same slot
/// the survivability table, the validator's FUARAN112 and the §4 placeholder
/// enumeration name.
type LossyPath = { NodeId: string; Slot: string }

/// Encode a `Node<'Msg>` for TRANSPORT — the same canonical bytes as
/// `encodeNode`, but refusing a tree whose interaction would not survive the
/// round trip.
///
/// **Why this is a second function rather than a flag on the first.**
/// `encodeNode` feeds the hash chain, and its closure-blindness there is
/// DELIBERATE: two ops differing only in an opaque `'Msg` payload hash
/// identically, by design, because the chain records the shape of a change and
/// not the identity of the host code that requested it. Making that path refuse
/// would break the property it exists to have. What was missing was a path
/// where the author's INTENT is known — and calling a function named for
/// transport is that intent, stated at the one moment it can be.
///
/// Refuses on the `Action` DU's three closure slots — `Dispatch`'s `msg`,
/// `Call`'s `onResult`, `ReadFileBody`'s `onRead` — each of which decodes to an
/// inert placeholder, so the affordance arrives able to fire and unable to do
/// anything. Every offending path is returned, not the first: an author repairs
/// a tree in one pass or discovers its defects one turn at a time.
///
/// **The loss leaves no trace in the bytes**, which is why it has to be caught
/// here. `encodeNode` emits the discriminator and DROPS the payload — a
/// `Dispatch` becomes `{"$type":"Dispatch"}` — and `"<closure>"` is the
/// DECODER's reconstruction. A downstream reader of the emission cannot tell a
/// `Dispatch` that lost a message from one that never carried a payload, so the
/// encoding side is the last place the question is answerable at all.
///
/// **What it does NOT claim.** Other slots erase too (a `FormFieldKind.onChange`,
/// a `TabsSpec.onSelect`) and are not refused, because the renderers'
/// write-back default reconstructs their behaviour from the control's own
/// writable binding — the closure is lost and the interaction is not.
/// `Binding.Computed` is likewise untouched here; it is FUARAN084's subject.
/// A tree this function accepts carries no *unrecoverable* interaction, which
/// is a narrower claim than "nothing about it erased".
///
/// The wire-representable way to reach a host is `Action.Notify` or
/// `Action.Call` with `into:`; typed dispatch is obtained by binding handlers
/// to the artifact's declared action holes, host-side.
let encodeNodeForTransport<'Msg> (node: Node<'Msg>) : Result<string, LossyPath list> =
    let facts = Fuaran.UI.BindingWalk.collect node

    // Deduplicated on (node, slot) so a `Chain` of two `Dispatch`es is one
    // repair rather than two reports of it. Ordered by the walk, which is
    // depth-first pre-order, so the paths read in tree order.
    let seen = System.Collections.Generic.HashSet<string>()

    let lossy =
        facts.Closures
        |> List.filter (fun c -> seen.Add(c.Reader + " " + c.Slot))
        |> List.map (fun c -> { NodeId = c.Reader; Slot = c.Slot })

    match lossy with
    | [] -> Ok(encodeNode node)
    | paths -> Error paths

/// Encode a `TreeOp<'Msg>` to its canonical JSON string. Server-side hash
/// chain calls this to feed SHA-256; the encoded form is also useful for
/// op-stream sinks that persist as JSON text (Sqlite `op_json` column).
[<MethodImpl(MethodImplOptions.NoInlining)>]
let encodeOp<'Msg> (op: TreeOp<'Msg>) : string = renderOp (treeOpJson op)

/// Encode a decoded op with its kept members written back (WIRE_FORMAT §15.8, Phase 2880):
/// `encodeOp`'s bytes plus each member of the op's slot at its ordinal place, so a host that
/// decodes a replicated op with `JsonDecode.decodeOpKept` and re-encodes it here reproduces
/// the producer's bytes, and the hash chain with them. An op whose slot is empty encodes
/// exactly as `encodeOp`.
[<MethodImpl(MethodImplOptions.NoInlining)>]
let encodeOpKept<'Msg> (op: KeptOp<'Msg>) : string =
    let kept = Fuaran.UI.HostPrelude.KeptMembers.entries op.KeptMembers

    kept
    |> List.fold (fun acc (path, v) -> setIn Fuaran.UI.Ops.WireShapes.Shape.Op path v acc) (treeOpJsonKept kept op.Op)
    |> renderOp

/// Encode an `OpResultEnvelope` to its canonical JSON string. Used by the
/// Sqlite sink for the `result_envelope_json` column.
[<MethodImpl(MethodImplOptions.NoInlining)>]
let encodeResultEnvelopeShape (status: string) (errorCode: string option) (errorMessage: string option) : string =
    render (
        JObj(
            ("status", JStr status)
            :: ([ errorCode |> Option.map (fun c -> "errorCode", JStr c)
                  errorMessage |> Option.map (fun m -> "errorMessage", JStr m) ]
                |> List.choose id)
        )
    )
