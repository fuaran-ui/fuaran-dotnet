module Fuaran.UI.Ops.SchemaGen

// ============================================================================
//  Canonical wire-format JSON Schema generator (Draft 2020-12).
//
//  Phase 96. The third co-equal expression of the Fuaran UI wire-format
//  contract, alongside the encoder (Fuaran.UI.OpStream.Abstractions.CanonicalJson)
//  and the decoder (Fuaran.UI.Ops.JsonDecode). This module emits a machine-
//  readable JSON Schema that DESCRIBES the canonical JSON the encoder produces
//  (and the decoder accepts) — so external validators, editor tooling, and
//  provider-native constrained emission have a drop-in artefact without
//  reading F# source.
//
//  Design posture (mirrors the rest of the wire-format tier):
//    - This is a STRUCTURAL hand-walk of the same DU surface CanonicalJson
//      walks. It is NOT reflection-derived — Fable does not support reflection,
//      and JsonDecode itself is a hand-written mirror of CanonicalJson, so the
//      schema is the third hand-written mirror under the same forward-coupling
//      discipline (WIRE_FORMAT.md §11). Adding a NodeKind/Spec/TreeOp/Binding/
//      Action case updates encoder + decoder + corpus + THIS generator together.
//    - Fable-compatible: no reflection, no System.Text.Json, no captured state.
//      A tiny internal JSON value DU + a deterministic pretty-printer build the
//      schema string, the same way CanonicalJson hand-rolls instance JSON.
//    - The published artefact is `wire-format-fixtures/schema.json` at the
//      workspace root, generated from `wireFormatSchema` below (the corpus
//      emitter writes it). A stale-schema guard test re-derives the string and
//      asserts byte-equality with the committed file.
//
//  Schema shape:
//    - DU positions encode as `oneOf` of branch objects, each pinned by a
//      `$type` const discriminator — an unrecognised `$type` matches no branch
//      and the value is rejected, mirroring the decoder's UNKNOWN_DU_CASE /
//      WRONG_NODE_KIND surface.
//    - Bare-string enums (Orientation, ToneVariant, …) encode as
//      `{ "type":"string", "enum":[…] }`.
//    - Closure-bearing slots (§4) encode as the const `"<closure>"`.
//    - `Binding<'T>` is emitted ONCE PER INSTANTIATED ELEMENT TYPE (Phase 1068)
//      — `Binding_float`, `Binding_str`, `Binding_list_SelectOption`, … — so a
//      slot's `Static` payload is constrained by the type the slot declares.
//      The two element types that stay `true` (any JSON) are the §5 abstentions
//      the encoder genuinely cannot decompose: a structured JSON payload and a
//      HOSTED row feed. Phase 1140 adds the second axis — whether the `Static`
//      payload is PRESENT. The four scalar instantiations require it; the
//      collections and abstentions do not; and `Binding_str` splits, because
//      four control slots read an absent payload as "no selection" where every
//      other string slot refuses it.
//    - Optional (None-omitted) fields are absent from `required`; the schema
//      does not set `additionalProperties:false`, matching the decoder's
//      tolerance of unknown keys (rule 2 / field-lookup-by-name).
// ============================================================================

open System.Text

/// Stable identifier for the published schema. The `/v1/` segment pins the
/// wire-format major version (WIRE_FORMAT.md "Version: wire format v1").
[<Literal>]
let schemaId = "https://fuaran.dev/wire-format/v1/schema.json"

// ─── Internal JSON value DU + deterministic pretty-printer ──────────────────
//
// Key order is preserved as authored (deterministic by construction), so the
// generated string is byte-stable across runs / machines / .NET vs Fable — the
// property the stale-schema guard depends on.

type private J =
    | JStr of string
    | JInt of int
    | JRawNum of string
    | JBool of bool
    | JArr of J list
    | JObj of (string * J) list

/// A string as a JSON string literal, through Core's canonical escape (Phase 2026).
let private appendEscaped (sb: StringBuilder) (s: string) : unit =
    sb.Append '"' |> ignore
    Fuaran.Core.Json.escapeInto sb s
    sb.Append '"' |> ignore

let rec private writeJ (sb: StringBuilder) (indent: int) (j: J) : unit =
    match j with
    | JStr s -> appendEscaped sb s
    | JInt n -> sb.Append(string n) |> ignore
    | JRawNum s -> sb.Append s |> ignore
    | JBool b -> sb.Append(if b then "true" else "false") |> ignore
    | JArr [] -> sb.Append "[]" |> ignore
    | JArr items ->
        let childPad = String.replicate (indent + 2) " "
        sb.Append "[\n" |> ignore
        let mutable first = true

        for item in items do
            if not first then
                sb.Append ",\n" |> ignore

            first <- false
            sb.Append childPad |> ignore
            writeJ sb (indent + 2) item

        sb.Append '\n' |> ignore
        sb.Append(String.replicate indent " ") |> ignore
        sb.Append ']' |> ignore
    | JObj [] -> sb.Append "{}" |> ignore
    | JObj fields ->
        let childPad = String.replicate (indent + 2) " "
        sb.Append "{\n" |> ignore
        let mutable first = true

        for (key, value) in fields do
            if not first then
                sb.Append ",\n" |> ignore

            first <- false
            sb.Append childPad |> ignore
            appendEscaped sb key
            sb.Append ": " |> ignore
            writeJ sb (indent + 2) value

        sb.Append '\n' |> ignore
        sb.Append(String.replicate indent " ") |> ignore
        sb.Append '}' |> ignore

// ─── Schema-fragment builders ───────────────────────────────────────────────

/// `{ "$ref": "#/$defs/<name>" }`
let private ref (name: string) : J =
    JObj [ "$ref", JStr("#/$defs/" + name) ]

let private typed (t: string) : J = JObj [ "type", JStr t ]

let private str = typed "string"
let private integer = typed "integer"

/// A float slot (WIRE_FORMAT.md §5 / §7) — a JSON number, OR one of the three
/// quoted non-finite sentinels. JSON has no literal for NaN or an infinity, so
/// §5 spells them as strings and §7 requires a decoder to accept them back
/// **at a float slot**; a schema that said `type: number` here would refuse the
/// canonical output of every conformant host, which is the accept-fixtures-
/// validate-against-schema leg's whole point.
///
/// `integer` above is deliberately NOT widened, for the same reason the
/// decoder's integer path is not: §7 stops at the float slot, and the corpus
/// carries two integer controls (`Heading.level`, `Map.zoom`) that pin the
/// refusal. Widening both would have made the fixture that proves the boundary
/// pass for the wrong reason.
let private number =
    JObj
        [ "anyOf",
          JArr
              [ typed "number"
                JObj [ "enum", JArr [ JStr "NaN"; JStr "Infinity"; JStr "-Infinity" ] ] ] ]

/// A float slot NARROWED to the finite numbers — the bare JSON number, with
/// §7's three quoted sentinels refused (Phase 1490). Distinct from `number`
/// above, and the distinction is the point: §7's widening is right in general
/// and wrong at a slot whose value must name a place in a coordinate space,
/// where NaN and the infinities name none and would take the geometry derived
/// from them to NaN as well. `ChartAnnotation.ReferenceLine.value` is the first
/// such slot, and the decoder refuses the sentinels there for the same reason —
/// which is what keeps this schema an honest mirror of it.
let private finiteNumber = typed "number"

let private boolean = typed "boolean"
let private object_ = typed "object"

/// Any JSON value — `true` is the Draft 2020-12 "match anything" schema. Used
/// for opaque seams (`Binding.Static.value`, `PropValue.Native` payloads) the encoder
/// cannot decompose (WIRE_FORMAT.md §5 / §11 rule 11).
let private anyJson: J = JBool true

/// A structured JVal position (rule 12): any JSON value EXCEPT null — the wire
/// model has no null, and the decoder rejects it at these positions
/// (`WRONG_TYPE` naming the rule). Distinct from `anyJson`, which is reserved
/// for the §5 obj-erased opaque seams where a boxed null legitimately occurs.
/// The published schema expressing not-null here keeps it an honest mirror of
/// the decoder — the reject-null corpus fixtures fail schema validation too.
let private jsonValue: J = JObj [ "not", JObj [ "type", JStr "null" ] ]

/// A JSON object whose (arbitrary-keyed) values are structured JVal positions
/// — `Custom.props` (a null prop value violates rule 12).
let private jsonValueMap: J =
    JObj [ "type", JStr "object"; "additionalProperties", jsonValue ]

/// A structured JVal position that is NOT the binding form — a non-null JSON
/// value that is not an object carrying `$type` (Phase 1661).
///
/// This is the LITERAL arm of a discriminate-by-inspection slot, and stating the
/// exclusion is what keeps the published schema an honest mirror of the decoder:
/// `{"$type":"Nope"}` is a perfectly ordinary non-null JSON object, so a schema
/// that admitted it as a literal would validate a document the decoder refuses
/// with `UNKNOWN_DU_CASE` — and the reject vector that pins the refusal would
/// then pass the schema leg it is supposed to fail.
let private jsonValueNotBinding: J =
    JObj
        [ "allOf",
          JArr
              [ jsonValue
                JObj [ "not", JObj [ "type", JStr "object"; "required", JArr [ JStr "$type" ] ] ] ] ]

/// The closure sentinel slot (§4) — always exactly the string `"<closure>"`.
let private closure: J = JObj [ "const", JStr "<closure>" ]

/// An `UpdateProp` value (Phase 2951): a structured JVal position that is not the
/// closure placeholder. The sentinel stands in for a function (§4), and this is no
/// closure slot, so the decoder refuses it here and the schema states the same.
let private updatePropValue: J =
    JObj [ "allOf", JArr [ jsonValue; JObj [ "not", closure ] ] ]

let private arrayOf (item: J) : J =
    JObj [ "type", JStr "array"; "items", item ]

/// A bare-string enum DU (WIRE_FORMAT.md §3.5).
let private enumDef (cases: string list) : J =
    JObj [ "type", JStr "string"; "enum", JArr(cases |> List.map JStr) ]

/// An object record. `required` lists the always-emitted keys; optional
/// (None-omitted) keys appear in `props` but not `required`.
let private record (required: string list) (props: (string * J) list) : J =
    let baseFields = [ "type", JStr "object"; "properties", JObj props ]

    let fields =
        match required with
        | [] -> baseFields
        | _ -> baseFields @ [ "required", JArr(required |> List.map JStr) ]

    JObj fields

/// The `args` array of a `Binding.Invoke` / `Action.Invoke` — `InvokeArg` in the
/// IDL, which has no `$def` of its own and is reached only here. Both members
/// are IDL-`required`, the encoder emits both as strings, and the decoder reads
/// both with `requireField` + `requireString`; the slot was a bare `object_`
/// (Phase 283), which required and typed neither. Shared by the two positions
/// so they cannot drift from each other.
let private invokeArgs: J =
    arrayOf (record [ "addr"; "value" ] [ "addr", str; "value", str ])

/// A slot (Fuaran.Compute's `Slot<'T>`): the literal, or a `{"$param":"<name>"}`
/// reference resolved against the binding's `params`.
let private paramSlot (literal: J) : J =
    JObj [ "anyOf", JArr [ literal; record [ "$param" ] [ "$param", str ] ] ]

/// A seed slot (Fuaran.Compute 0.45.0): the literal is an int64 written as
/// decimal digits in a string, with no leading zero and no `-0`, so a seed
/// survives a host whose numbers are doubles. The decoder also refuses a value
/// outside the int64 range, which the pattern leaves unstated: the schema says
/// less than the decoder here, never something different.
let private seedSlot: J =
    paramSlot (JObj [ "type", JStr "string"; "pattern", JStr "^(0|-?[1-9][0-9]{0,18})$" ])

/// The members of a fit document (Fuaran.Compute 0.43.0, `DataFrameCodec`'s
/// `fitFields`), which a `fit` step carries at its top level and a `predict`
/// step nests under `fit` — one list, so the two positions cannot drift.
/// Expressions (`predictors[].expr`, `offset`) stay structural objects, as
/// `filter.pred` and `derive.expr` do. A slot (`ridge`, `control.maxIter` /
/// `tol`) is a `paramSlot`. `power` is required by the decoder exactly when
/// `family` is `tweedie`; that relation is left unstated, as `window.n`'s is,
/// so the schema says less than the decoder and never something different.
let private fitRequired: string list =
    [ "control"
      "family"
      "groupBy"
      "intercept"
      "link"
      "output"
      "predictors"
      "response" ]

let private fitMembers: (string * J) list =
    [ "control", record [ "maxIter"; "tol" ] [ "maxIter", paramSlot integer; "tol", paramSlot number ]
      "family",
      enumDef
          [ "gaussian"
            "poisson"
            "gamma"
            "tweedie"
            "quasiPoisson"
            "binomial"
            "quasiBinomial"
            "inverseGaussian"
            "negativeBinomial" ]
      "groupBy", arrayOf str
      "intercept", boolean
      "link",
      enumDef
          [ "identity"
            "log"
            "logit"
            "probit"
            "cloglog"
            "inverse"
            "inverseSquare"
            "sqrt" ]
      "offset", object_
      "output", enumDef [ "coefficients"; "summary"; "fitted"; "residuals" ]
      "power", number
      "predictors", arrayOf (record [ "expr"; "name" ] [ "expr", object_; "name", str ])
      "response", str
      "ridge", paramSlot number
      "stdErrors", enumDef [ "classical"; "hc0"; "hc1"; "hc2"; "hc3"; "robust" ]
      "theta", number
      "weights", str ]

/// Phase 863 — forbid an ENUMERATED set of near-miss property names on a
/// record, as `allOf: [{ "not": { "required": ["<name>"] } }, …]`.
///
/// This is the schema half of the decoder's near-miss didactics. The schema
/// deliberately does NOT set `additionalProperties: false` (see the header —
/// it mirrors the decoder's rule-2 tolerance of unknown keys), so a bare
/// property-name check is the only way to say "not this one" without
/// abandoning that tolerance wholesale. The corpus contract requires every
/// reject fixture to fail the schema as well as the decoder, and "must not
/// carry property X" is trivially expressible in Draft 2020-12 — so a
/// near-miss belongs here rather than in the schema-inexpressible exemption
/// list, which is reserved for rules the dialect genuinely cannot state (a
/// relation between two sibling values).
let private forbidding (names: string list) (r: J) : J =
    match r, names with
    | _, [] -> r
    | JObj fields, _ ->
        JObj(
            fields
            @ [ "allOf",
                JArr(
                    names
                    |> List.map (fun n -> JObj [ "not", JObj [ "required", JArr [ JStr n ] ] ])
                ) ]
        )
    | _ -> r

/// Phase 1962 — the single/multi `value` rule on `SelectSpec`, a relation
/// between two sibling keys that Draft 2020-12 states with `if`/`else`. A
/// single-select (`multiple` absent or `false`) REQUIRES `value`. A multi-select
/// (`"multiple":true`) carries its selection in `values`; a `value` beside it is
/// a §16 lenient accept the decoder normalises away (it is still a
/// `Binding_str_choice`, so a malformed one fails here as it does there).
let private selectValueRule (r: J) : J =
    match r with
    | JObj fields ->
        JObj(
            fields
            @ [ "if",
                JObj
                    [ "properties", JObj [ "multiple", JObj [ "const", JBool true ] ]
                      "required", JArr [ JStr "multiple" ] ]
                "else", JObj [ "required", JArr [ JStr "value" ] ] ]
        )
    | _ -> r

let private withDependentRequired (deps: (string * string list) list) (r: J) : J =
    match r, deps with
    | _, [] -> r
    | JObj fields, _ ->
        JObj(
            fields
            @ [ "dependentRequired", JObj(deps |> List.map (fun (k, vs) -> k, JArr(vs |> List.map JStr))) ]
        )
    | _ -> r

/// One `$type`-discriminated DU branch (WIRE_FORMAT.md §3). `$type` is pinned
/// by `const`, so an unrecognised discriminator matches no branch.
let private duCase (disc: string) (required: string list) (props: (string * J) list) : J =
    record ("$type" :: required) (("$type", JObj [ "const", JStr disc ]) :: props)

/// A DU position — `oneOf` of its branches.
let private union (branches: J list) : J = JObj [ "oneOf", JArr branches ]

/// A `Binding<'T>` slot (Phase 1068) — a `$ref` to the definition instantiated
/// at `elem`, not to one shared type-erased `Binding`. `elem` is the element
/// type's mangled name (`str` / `float` / `list_SelectOption` / …), spelled the
/// same way the IDL's own schema leg mangles a type argument so the two
/// artefacts' `$defs` carry the same names for the same instantiations.
let private binding (elem: string) : J = ref ("Binding_" + elem)

/// The `params` of a `Transform` or an `Expr`. `field` (Phase 3255) names one member of
/// the source's value, so it is never empty.
let private transformParams: J =
    arrayOf (
        record
            [ "from"; "name" ]
            [ "field", JObj [ "type", JStr "string"; "minLength", JInt 1 ]
              "from", binding "json"
              "name", str ]
    )

/// A choice-valued control's `value` slot (Phase 1140) — `Binding<string>`, as
/// `binding "str"` is, but pointing at the instantiation whose `Static` payload
/// is OPTIONAL because its absence is the value ("no selection"). The four slots
/// using it are the four `decodeBindingChoiceValue` reads: `Choice.value`,
/// `SegmentedChoice.value`, `Combobox.value`, `Select.value`. Every other
/// string-valued slot keeps `binding "str"`, where the decoder refuses a
/// valueless `Static`.
let private bindingChoiceValue: J = binding "str_choice"

/// A pair written as a two-element array (Phase 2928), each item `endSchema`.
let private pairArray (endSchema: J) : J =
    JObj
        [ "type", JStr "array"
          "minItems", JInt 2
          "maxItems", JInt 2
          "items", endSchema ]

/// A pair-valued control's `value` slot (Phase 2928) — `Range`'s `{min, max}`
/// and `DateTimeRange`'s `{from, to}`. The decoders read three shapes here: the
/// BARE pair object, which is the canonical static form and is taken as the pair
/// only when it carries no `$type` and BOTH ends; the two-element array, the
/// §16 lenient coercion every host accepts (`lenient-daterange-bare-array`); and
/// any binding at the pair's element type. An object without `$type` that lacks
/// an end is none of the three — every host refuses it for its missing
/// discriminator — so the slot is typed rather than left as any JSON, which let
/// a schema-bound emitter write half a pair. `def` names the pair record (both
/// ends required) and `endSchema` the schema of one end.
let private pairSlot (def: string) (endSchema: J) : J =
    JObj [ "anyOf", JArr [ forbidding [ "$type" ] (ref def); pairArray endSchema; binding def ] ]

/// The `Static` payload of a pair binding (Phase 2928): the pair record or the
/// two-element array, the two forms the slot's static parser reads.
let private pairPayload (def: string) (endSchema: J) : J =
    JObj [ "anyOf", JArr [ ref def; pairArray endSchema ] ]

/// Prepend an annotation-only `description` to a definition. Draft 2020-12
/// treats it as pure annotation — it constrains nothing and no validator's
/// verdict changes — so it is safe on any `$def`. Used sparingly: only where the
/// STRUCTURE of a definition under-states its contract and a reader (or a
/// schema-walking emitter) would otherwise have to guess.
///
/// Every `$def` in this module is built by `record` / `union` / `enumDef`, all of
/// which return a `JObj`, so the second arm is unreachable rather than lenient.
/// It returns the schema untouched rather than throwing because this module's
/// output is a module-level `let`: a throw here would fail at ASSEMBLY LOAD, in
/// every consumer at once, for a defect a compiler change would have to
/// introduce.
let private described (text: string) (schema: J) : J =
    match schema with
    | JObj members -> JObj(("description", JStr text) :: members)
    | other -> other

/// Whether an instantiation's `Static` arm REQUIRES its payload (Phase 1140).
///
/// Phase 1068 typed each instantiation's payload; what it left untyped was the
/// payload's PRESENCE, so `{"$type":"Static"}` validated against `Binding_float`
/// exactly as it validated against `Binding_json` — while the decoder routes a
/// missing `value` through the slot's own parser (Phase 677, "absence is
/// structural") and the answer differs per slot. This is that fork, stated.
type private StaticPayload =
    /// The slot's parser has no reading for an absent payload, so `value` is in
    /// `required`: the four scalar element types, whose `requireString` /
    /// `requireFloat` / `requireInt` / `requireBool` refuse the `JNull` an
    /// absent key routes to (`WRONG_TYPE`).
    | Required
    /// Absence is meaningful at every slot pointing here, so `value` stays out
    /// of `required`: the collection instantiations (an absent payload
    /// normalises to the empty collection), the two any-JSON abstentions, and
    /// the choice-value contract below.
    | Absentable

/// One `Binding<'T>` definition, instantiated at a single element type
/// (Phase 1068). Every `'T`-typed wire slot — `Static.value` and the three
/// `defaultValue`s — carries `elem` rather than the any-JSON envelope the single
/// shared definition had to use. That envelope was not a limit of the dialect:
/// the element type is present in the IDL at every slot, and discarding it left
/// the published schema unable to refuse a boolean at `Metric.trend` or a §7
/// sentinel at the integer `Stepper.activeStep` (Phase 1064 measured all four).
///
/// `self` is this instantiation's own `$defs` name: `Local.initialFrom` is a
/// `Binding<'T>` at the SAME element type, so it points back here. The two
/// slots that are NOT at `'T` keep their own fixed instantiations —
/// `Format.source` is always `Binding<float>` and `I18n.args` always
/// `Binding<JSON>` — which is the polymorphic recursion the IDL declares.
///
/// Two element types stay any-JSON on purpose, and that is abstention rather
/// than erasure: a JSON payload position (§ rule 12) and a HOSTED slot (grid /
/// chart row feeds) carry content the wire deliberately does not decompose —
/// "don't constrain content the encoder doesn't decompose" (§5 / §13). What
/// changed is that they are now *named* abstentions at their own slots instead
/// of every slot inheriting one.
///
/// `payload` (Phase 1140) is the second axis: whether this instantiation's
/// `Static` arm requires its `value`. Phase 677 made an absent payload
/// STRUCTURAL — the key is omitted rather than emitted as JSON null, for which
/// the wire model has no case — and routed it through the slot's own parser,
/// which is where the two answers diverge. The `defaultValue` slots are NOT on
/// this axis and stay optional throughout: an absent default is read as the
/// typed `None` before any parser sees it, so it is legal at every element type.
let private bindingDef (self: string) (payload: StaticPayload) (elem: J) : J =
    let staticRequired =
        match payload with
        | Required -> [ "value" ]
        | Absentable -> []

    union
        [ duCase "Static" staticRequired [ "value", elem ]
          // `dependsOn` (Phase 421) is optional (omitted-when-empty) — the declared filter edge.
          duCase "Query" [ "name" ] [ "dependsOn", arrayOf str; "name", str ]
          duCase "Filter" [ "name" ] [ "defaultValue", elem; "name", str ]
          // `defaultValue` (0.2.9, Phase 629) is optional — yielded until the
          // user first selects a row; the Filter.defaultValue convention.
          // `field` (0.2.10, Phase 632) is optional — the declarative
          // row-field projection off the clicked row.
          duCase "Selection" [ "nodeId" ] [ "defaultValue", elem; "field", str; "nodeId", str ]
          // Phase 677 — `defaultValue` is OPTIONAL for the same reason as `Static.value`.
          duCase "State" [ "key" ] [ "defaultValue", elem; "key", str ]
          duCase "Computed" [ "fn" ] [ "fn", closure ]
          // Phase 765 — the INSTANT is never serialised: it is furnished by the
          // host at resolve time. Phase 1533 — the declared `grain` is the one
          // wire field, optional, and omitted at its `Second` default, so
          // `{"$type":"Now"}` is still the whole form of a grain-less `Now`.
          duCase "Now" [] [ "grain", ref "TimeGrain" ]
          duCase
              "I18n"
              [ "key" ]
              [ "args", JObj [ "type", JStr "object"; "additionalProperties", binding "json" ]
                "key", str ]
          // Fuaran-UI Phase 1538 — `codec` and `commitTo` are the declarative
          // twins of the three closures, both optional. `onCommit` leaves the
          // REQUIRED list in the same change: it is an `opt` slot in the IDL and
          // always was, and a document that declares `commitTo` instead carries
          // no `onCommit` at all — so requiring it here would make every
          // declarative buffer schema-invalid while decoding perfectly.
          //
          // Two things this schema does NOT say, and the honest reason is that
          // they are not said rather than that they cannot be: that `onCommit`
          // and `commitTo` are mutually exclusive (`not: { required: [both] }`
          // would state it), and that only `Format.Number` is an admissible
          // codec (an `allOf` narrowing the shared `$ref` would). Both are
          // decode refusals carrying a code and a `$`-rooted path, both have a
          // reject vector in the corpus, and both are filed in
          // `schemaInexpressibleRejects` WITH this reason — the
          // `reject-int-slot-out-of-range` precedent — so the exemption fails
          // the moment the schema gains the power to refuse them rather than
          // quietly outliving it.
          duCase
              "Local"
              [ "flushOn"; "format"; "initialFrom"; "parse" ]
              [ "codec", ref "Format"
                "commitTo", str
                "flushOn", ref "LocalFlushTrigger"
                "format", closure
                "initialFrom", ref self
                "onCommit", closure
                "parse", closure ]
          // Locale-aware formatted binding (Phase 102). `source` is always a
          // Binding<float>; `format` / `locale` are the bounded DUs.
          duCase
              "Format"
              [ "format"; "locale"; "source" ]
              [ "format", ref "Format"
                "locale", ref "LocaleSource"
                "source", binding "float" ]
          // Declarative dataframe transform (Phase 282 — the Compute layer). `source` (a
          // Fuaran.Core.DataSource object) is a Fuaran.Core value whose detailed shape is owned +
          // certified by Fuaran.Core's own codec; the host schema describes it structurally
          // (object) without re-deriving Core's algebra schema — the same "don't constrain content
          // the encoder doesn't decompose" posture as an obj-erased JSON payload (§5 / §13).
          // `pipeline` NO LONGER takes that posture (Fuaran-UI Phase 1571): its steps are a closed,
          // `$type`-discriminated union the decoder enforces member by member, so the schema states
          // it — see the `TransformStep` definition for the three boundaries that stayed structural.
          // `params` (Phase 424) is optional (omitted-when-empty) — each entry binds a `ColExpr.Param`
          // name to a scalar `Binding` source; absent leaves the Phase 282 shape byte-identical.
          // `source` (Phase 818) is EITHER a Fuaran.Core DataSource object OR a live
          // binding-shaped source (`{"$type":"State"|"Selection"|"Query",…}` — preserved for
          // subscription-semantics re-evaluation); both are objects, so the structural
          // `object_` posture above covers the widened slot without re-deriving either shape.
          duCase
              "Transform"
              [ "pipeline"; "source" ]
              [ "params", transformParams
                "pipeline", arrayOf (ref "TransformStep")
                "source", object_ ]
          // Scalar logic over bound values (Fuaran-UI Phase 1534). `expr` is ONE Fuaran.Core
          // `ColExpr` in Core's own encoding — described structurally as an object, on the same
          // "don't constrain content the encoder doesn't decompose" posture `Transform.source` takes
          // above (and that `pipeline` took until Phase 1571 typed its steps), and for a sharper
          // reason too: the case's two refusals (no `col`; every `param` the expression reads is
          // bound by this binding's own `params`) are not expressible in JSON
          // Schema — the second is a cross-field constraint over a recursive structure. A schema
          // that described the shape and said nothing about the rules would read as a complete
          // account of the case and be a false one, so the rules stay where they can be stated and
          // enforced: §3.3 of the wire specification, and every host's decoder.
          // `params` is the SAME shape `Transform` carries, deliberately, and omitted-when-empty.
          duCase "Expr" [ "expr" ] [ "expr", object_; "params", transformParams ]
          // Invoke a host-registered compute capability (Phase 283). `capabilityId` references a
          // capability in the host registry; `args` are scalar `(addr, value)` pairs validated
          // host-side against the capability signature. The body is never on the wire.
          duCase "Invoke" [ "args"; "capabilityId" ] [ "args", invokeArgs; "capabilityId", str ] ]

/// A `$type`-discriminated branch whose spec fields are hoisted to the top level
/// — the flat wire carries no `spec` wrapper (WIRE_FORMAT.md §3.2). The value
/// must validate as the spec record AND carry the `$type` const, so we `allOf`
/// the discriminator with the spec `$ref` (the spec $def constrains its own
/// fields; neither side sets `additionalProperties:false`, so they compose).
let private duCaseHoisted (disc: string) (specDef: string) : J =
    JObj [ "allOf", JArr [ duCase disc [] []; ref specDef ] ]

// ─── $defs ──────────────────────────────────────────────────────────────────
//
// Authored in dependency-friendly reading order; `$ref` resolution is by name
// so order does not affect correctness. Field names + required/optional splits
// mirror CanonicalJson.fs exactly.

let private defs: (string * J) list =
    [
      // ── Bare-string enums (§3.5) ──────────────────────────────────────────
      "Orientation", enumDef [ "Vertical"; "Horizontal" ]
      "ToggleAppearance", enumDef [ "Switch"; "Checkbox" ]
      // Phase 812 — anti-scraper render strategy for a mailto Link.
      "LinkProtection", enumDef [ "email" ]
      "ImageVariant", enumDef [ "Default"; "Avatar"; "Rounded" ]
      // Phase 1077 — the three `Image` presentation vocabularies.
      "ImageFit", enumDef [ "Natural"; "Cover"; "Contain" ]
      // Phase 1110 — closed at four; `metadata` is deliberately not a case.
      "TrackKind", enumDef [ "Subtitles"; "Captions"; "Descriptions"; "Chapters" ]
      "ImageAspect", enumDef [ "Natural"; "Square"; "FourThree"; "ThreeTwo"; "SixteenNine" ]
      // Phase 1111 — closed at four. `Embed.aspectRatio` REUSES `ImageAspect`
      // above rather than minting a second def with identical cases.
      "EmbedPermission", enumDef [ "AllowScripts"; "AllowSameOrigin"; "AllowForms"; "AllowFullscreen" ]
      "ImageLoading", enumDef [ "Eager"; "Lazy" ]
      "ScrollOrientation", enumDef [ "Vertical"; "Horizontal"; "Both" ]
      // Phase 1119 — which overlay a `Modal` node is. Omitted at `Modal`, so the
      // member is NOT in `ModalSpec`'s required list.
      "ModalityKind", enumDef [ "Modal"; "Popover" ]
      // Phase 1536 — `Action.Navigate.target`. Two cases, closed; the HTML
      // `_self` / `_blank` / `_parent` / `_top` tokens are deliberately NOT in
      // the set, and the schema says so as flatly as the decoder does.
      "NavigateTarget", enumDef [ "Self"; "Blank" ]
      // Phase 1116 — closed at the two devices a file picker can stand in front
      // of. A screen is deliberately not a case: the HTML `capture` attribute
      // cannot express one, and the charter rules display capture Host chrome.
      "CaptureSource", enumDef [ "Camera"; "Microphone" ]
      "DateTimeVariant", enumDef [ "Date"; "Time"; "DateTime" ]
      // Phase 2755 — the curve's method, spelled as `Interpolate`'s own `kind`.
      "CurveMethod", enumDef [ "linear"; "step"; "monotoneCubic" ]
      "BoxKey",
      enumDef
          [ "ArrowUp"
            "ArrowDown"
            "ArrowLeft"
            "ArrowRight"
            "Enter"
            "Escape"
            "Home"
            "End" ]
      "KeyBinding", record [ "action"; "key" ] [ "action", ref "Action"; "key", ref "BoxKey" ]
      // Phase 2549 (D105) — per-row action button on a static table.
      "RowAction", record [ "action"; "label" ] [ "action", ref "Action"; "label", ref "TextSource" ]
      // Phase 864 — lower-case on the wire, the `LinkProtection` posture (Phase 3180 added `password`).
      "TextFormat", enumDef [ "email"; "url"; "tel"; "password" ]
      "CompareOp", enumDef [ "eq"; "neq"; "lt"; "lte"; "gt"; "gte" ]
      "MathDisplay", enumDef [ "Inline"; "Block" ]
      "ToneVariant", enumDef [ "Default"; "Subdued"; "Brand"; "Success"; "Warning"; "Critical"; "Info" ]
      "StyleWeight", enumDef [ "Compact"; "Standard"; "Spacious" ]
      "Emphasis", enumDef [ "Quiet"; "Normal"; "Loud" ]
      // Phase 867 - `Neutral` is RESERVED, not admitted: it is deliberately
      // absent here so a schema-guided emitter cannot produce it.
      "TrendPolarity", enumDef [ "HigherIsBetter"; "LowerIsBetter" ]
      "StyleRole", enumDef [ "None"; "Eyebrow"; "Data"; "Lede"; "Caption" ]
      "FontVoice", enumDef [ "Default"; "Display"; "Structural" ]
      "Appearance", enumDef [ "Auto"; "Plain"; "Subtle"; "Outline"; "Solid" ]
      "SurfaceRole", enumDef [ "Auto"; "Canvas"; "Region"; "Sunken"; "Chrome"; "Overlay" ]
      // Phase 1472 - lower-case on the wire, the `LiveRegionKind` posture.
      // `auto` is the identity and is omitted at it, but it stays spellable so a
      // document may state the default explicitly.
      "TextDirection", enumDef [ "auto"; "ltr"; "rtl" ]
      "ChartKind",
      enumDef
          [ "Line"
            "Bar"
            "Area"
            "Pie"
            "Scatter"
            "Heatmap"
            "Donut"
            "Histogram"
            "BoxPlot"
            "RangeBar"
            "Treemap"
            "Sankey"
            "Choropleth"
            "Fan"
            "NestedFunnel"
            "Dumbbell"
            "Waterfall"
            "Slope"
            "CorrespondenceMap" ]
      "FunnelBase", enumDef [ "Reach"; "Conversion" ]
      "WaterfallStepKind", enumDef [ "Start"; "Delta"; "Subtotal"; "Total" ]
      "ChartLegendPosition", enumDef [ "Top"; "Right"; "Bottom"; "None"; "EndsWithSeries" ]
      "ChartDataLabels", enumDef [ "Off"; "Ends" ]
      "ChartXScale", enumDef [ "Category"; "Temporal"; "Instant" ]
      "ChartSeriesKind", enumDef [ "Bar"; "Line"; "Area" ]
      "ChartSeriesAxis", enumDef [ "Primary"; "Secondary" ]
      "ChartSeriesRole", enumDef [ "Actual"; "Forecast"; "Comparison" ]
      "LiveRegionKind", enumDef [ "polite"; "assertive"; "off" ]
      "HashStrictness", enumDef [ "StrictReplay"; "AdvisoryWarning"; "Enforced" ]
      // Locale-aware formatting enums (Phase 102).
      "DateStyle", enumDef [ "Short"; "Medium"; "Long"; "Full" ]
      // Phase 1810 — the time-of-day half of `Format.DateTime`'s style pair.
      "TimeStyle", enumDef [ "Short"; "Medium"; "Long"; "Full" ]
      "RelativeTimeUnit", enumDef [ "Second"; "Minute"; "Hour"; "Day"; "Week"; "Month"; "Year" ]
      // The `Binding.Now` grain (Phase 1533) — a strict subset of
      // `RelativeTimeUnit`: a calendar instant has no truncation to a week, a
      // month or a year that five hosts agree on.
      "TimeGrain", enumDef [ "Second"; "Minute"; "Hour"; "Day" ]
      // Duration formatting enums (Phase 819).
      "DurationUnit", enumDef [ "Seconds"; "Minutes"; "Hours" ]
      "DurationStyle", enumDef [ "Compact"; "Clock"; "Long" ]
      // Icon display-kind size class (Phase 821).
      "IconSize", enumDef [ "Small"; "Medium"; "Large" ]
      // Action.ReadFileBody encoding (Phase 136).
      "FileReadEncoding", enumDef [ "Text"; "Base64"; "DataUrl" ]
      // AriaRole encodes as the raw ARIA string (named roles + Custom raw),
      // so any string is valid (§3.5).
      "AriaRole", str

      // ── TextSource (§3.3) ─────────────────────────────────────────────────
      // 0.2.0 — the CANONICAL Literal form is the bare JSON string; the
      // {"$type":"Literal"} envelope stays decode-accepted.
      "TextSource",
      JObj
          [ "oneOf",
            JArr
                [ str
                  union
                      [ duCase "Literal" [ "text" ] [ "text", str ]
                        duCase "Bound" [ "binding" ] [ "binding", binding "str" ]
                        // Phase 1661 — an `I18n` argument is a `Binding<JSON>`
                        // discriminated BY INSPECTION (§5): an object carrying
                        // `$type` is the binding arm, ANY other non-null JSON
                        // value is the literal arm. `anyOf`, not `oneOf`: the
                        // two arms are disjoint by construction (the literal arm
                        // excludes a `$type`-carrying object), but `oneOf` would
                        // additionally require the binding arm's own internal
                        // `oneOf` to stay non-overlapping under composition, and
                        // nothing here needs that promise.
                        duCase
                            "I18n"
                            [ "args"; "key" ]
                            [ "args",
                              JObj
                                  [ "type", JStr "object"
                                    "additionalProperties",
                                    JObj [ "anyOf", JArr [ binding "json"; jsonValueNotBinding ] ] ]
                              "key", str ] ] ] ]

      // ── Binding<'T> (§3.3) — ONE DEFINITION PER INSTANTIATED ELEMENT TYPE ─
      //
      // Phase 1068. Every `Binding` slot used to be one `$ref` to a single
      // type-erased `#/$defs/Binding` whose `Static` arm was `"value": true`,
      // so a boolean at `Metric.trend`, a non-sentinel string at
      // `Metric.value` and a §7 sentinel at the integer `Stepper.activeStep`
      // were all structurally well-formed by every rule the schema stated
      // while the decoder refused all four (Phase 1064's measurement, pinned
      // inversely so the finding could not go quiet). The element type was
      // never lost on the way — the IDL carries it at every slot — so this
      // was expressible in Draft 2020-12 and simply not expressed.
      //
      // Phase 429's typed `Static` payloads (options / values / series /
      // markers) and fuaran#665's grid/chart ROW feeds are what these
      // instantiations name: the element record shapes (`SelectOption`,
      // `MapMarker`) were already defined below and are now REACHED from
      // their slots rather than sitting beside them. The rows feed stays
      // any-JSON — see `bindingDef` for why that is abstention, not erasure.
      //
      // Phase 1140 completes the pair: 1068 typed each instantiation's payload,
      // this names whether the payload is THERE. `Static.value` was optional in
      // all ten, so `{"$type":"Static"}` — the shape a schema-driven emitter
      // produces when it fills a kind's required fields and nothing else, which
      // is every such emitter, because required-ness is the only signal the
      // dialect gives it — validated at `Metric.value` and was then refused by
      // the decoder with `WRONG_TYPE`. The four scalar instantiations now
      // REQUIRE it.
      //
      // The valueless form stays legal where the decoder means something by it,
      // and that is why this is a SPLIT rather than a tightening: `Binding_str`
      // served two contracts. `Choice`/`SegmentedChoice`/`Combobox`/`Select`
      // read an absent payload as "no selection" (`decodeBindingChoiceValue` →
      // `Static None`) where `TextArea.value` / `Link.href` / `Image.src` refuse
      // it, so those four slots point at their own `Binding_str_choice` and a
      // required-key edit to `Binding_str` — which would have started refusing
      // four shipped accept fixtures (`controls-closure`, `form-segmented`,
      // `multiselect-1`, `multiselect-chip-list-param`) — is not what happened.
      //
      // Names are sorted so this block reads as an enumeration; the `$defs`
      // object is order-free (resolution is by name).
      //
      // Phase 2928 — the two pair instantiations. The payload is REQUIRED: the
      // pair's static parser has no reading for an absent one.
      "Binding_DateTimeRangePair", bindingDef "Binding_DateTimeRangePair" Required (pairPayload "DateTimeRangePair" str)
      "Binding_RangePair", bindingDef "Binding_RangePair" Required (pairPayload "RangePair" number)
      "Binding_bool", bindingDef "Binding_bool" Required boolean
      "Binding_float", bindingDef "Binding_float" Required number
      "Binding_hosted", bindingDef "Binding_hosted" Absentable anyJson
      "Binding_int", bindingDef "Binding_int" Required integer
      "Binding_json", bindingDef "Binding_json" Absentable anyJson
      "Binding_list_MapMarker", bindingDef "Binding_list_MapMarker" Absentable (arrayOf (ref "MapMarker"))
      "Binding_list_SelectOption", bindingDef "Binding_list_SelectOption" Absentable (arrayOf (ref "SelectOption"))
      "Binding_list_float", bindingDef "Binding_list_float" Absentable (arrayOf number)
      // Phase 2755 — a knot list, `[[x, y], …]`: at least two pairs, each exactly
      // two numbers, which the `Static` payload states as keywords. That `x`
      // strictly increases is a relation between items no keyword names; it is
      // a decode-time refusal (`schemaInexpressibleRejects`).
      "Binding_list_list_float",
      bindingDef
          "Binding_list_list_float"
          Absentable
          (JObj
              [ "type", JStr "array"
                "minItems", JInt 2
                "items",
                JObj
                    [ "type", JStr "array"
                      "minItems", JInt 2
                      "maxItems", JInt 2
                      "items", number ] ])
      "Binding_list_str", bindingDef "Binding_list_str" Absentable (arrayOf str)
      "Binding_str", bindingDef "Binding_str" Required str

      // The choice-value contract (Phase 1140) — `Binding<string>` at the four
      // control slots that read an ABSENT `Static` payload as "no selection".
      // Structurally it is `Binding_str` with `value` out of `required`; the
      // `description` carries what the structure cannot, namely that absence
      // MEANS something here rather than being unconstrained, so an emitter
      // walking the schema can tell "may omit" from "omit to mean no selection".
      //
      // `Local.initialFrom` points back at `self`, so a `Local` nested under a
      // choice slot keeps the choice contract — which is correct: it is the same
      // slot, one level down.
      "Binding_str_choice",
      described
          "Binding<string> at a choice-valued control (Choice / SegmentedChoice / Combobox / Select). The Static payload is OPTIONAL and its absence is the value: no selection. Every other string-valued slot uses Binding_str, where the payload is required."
          (bindingDef "Binding_str_choice" Absentable str)

      // ── The Transform pipeline algebra (Fuaran-UI Phase 1571) ─────────────
      //
      // `Binding.Transform.pipeline` was `arrayOf anyJson` — the step shapes the
      // decoder enforces reached the schema as untyped, so the published
      // artefact said nothing about them, the generated catalogue taught
      // `pipeline:any[]` on all eleven `Binding_*` rows, and a schema-bound
      // emitter had no constraint to honour. The 2026-09-07 comparative rerun
      // lost a task to `source.pipeline: missing field: fn` — a `window` step
      // with no `fn` — which is exactly what a typed union refuses.
      //
      // The steps are `Fuaran.Compute.Transform` cases (the `Fuaran.Compute.DataFrame` package), tagged by
      // `DataFrameCodec.encodeTransform` / read back by `decodeTransform`; the
      // tags below are that DU's, and `SchemaConformanceTests` pins the union
      // EXHAUSTIVE against the DU itself (reflection over its cases), so a case
      // added to Core with no arm here is red rather than silently untyped.
      //
      // Three boundaries, each a decision rather than an omission:
      //
      //  1. `pred` / `expr` / `source` stay structural objects. `ColExpr` is a
      //     recursive algebra owned + certified by Core's own codec, and typing
      //     it here would put a second, larger derivation of it in a published
      //     artefact — the "don't re-derive Core's algebra" posture the
      //     `Binding.Expr` case takes for the same slot, and the same reason.
      //     The demand this phase answers is at the STEP level.
      //  2. The §16 lenient spellings are NOT carried — the flat filter short
      //     form (`{column, op, param|value}`), `by` for `keys`, `column` /
      //     `descending` / `direction` on a sort key, `aggregations` / `op` /
      //     `as` / `avg` on an aggregate, `count` for `n`, `predicate` for
      //     `pred`, the legacy `cumSum` window tag. The schema has carried the
      //     canonical form only since it was cut (see the §16 note in
      //     `SchemaConformanceTests`), the lenient corpus family is not on the
      //     schema-validation leg, and a schema-bound emitter steered to the
      //     canonical spelling is steered to the better one.
      //  3. `window.n` is OPTIONAL here where the decoder requires it exactly
      //     when `fn` is `ntile`. That relation IS expressible — `if`/`then` on
      //     the `fn` const — and is deliberately not expressed: `if`/`then` sits
      //     outside the keyword subsets the provider structured-output dialects
      //     accept, so stating it risks the whole schema being refused at the
      //     provider, which costs more than one unstated bound. The schema says
      //     LESS than the decoder here, never something DIFFERENT.
      "TransformStep",
      union
          [ duCase "filter" [ "pred" ] [ "pred", object_ ]
            // `0.28.0` — the member is `columns`, not `cols`: a member whose only
            // honest name is "the columns" is spelled out in full. `cols` stays a
            // DECODE alias and is deliberately absent here — the schema describes
            // what a model should EMIT, and offering both spellings would teach the
            // one the encoder never writes.
            duCase "project" [ "columns" ] [ "columns", arrayOf (ref "TransformRename") ]
            duCase "derive" [ "expr"; "name" ] [ "expr", object_; "name", str ]
            duCase "groupBy" [ "aggs"; "keys" ] [ "aggs", arrayOf (ref "TransformAgg"); "keys", arrayOf str ]
            duCase
                "join"
                [ "how"; "on"; "source" ]
                [ "how", ref "JoinKind"
                  "on", arrayOf (ref "TransformRename")
                  "source", object_ ]
            duCase
                "window"
                [ "as"; "fn"; "of"; "orderBy"; "partitionBy" ]
                [ "as", str
                  "fn", ref "WindowFn"
                  "n", integer
                  "of", str
                  "orderBy", arrayOf (ref "TransformSortKey")
                  "partitionBy", arrayOf str ]
            duCase
                "pivot"
                [ "agg"; "index"; "on"; "values" ]
                [ "agg", ref "AggFn"; "index", arrayOf str; "on", str; "values", str ]
            duCase "unpivot" [ "idVars"; "valueVars" ] [ "idVars", arrayOf str; "valueVars", arrayOf str ]
            duCase "sort" [ "by" ] [ "by", arrayOf (ref "TransformSortKey") ]
            duCase "distinct" [] []
            duCase "limit" [ "n" ] [ "n", integer; "offset", integer ]
            duCase "union" [ "source" ] [ "source", object_ ]
            duCase "intersect" [ "source" ] [ "source", object_ ]
            duCase "except" [ "source" ] [ "source", object_ ]
            // Fuaran.Compute 0.43.0 — a named function the pipeline carries. A
            // parameter's `default` is a typed cell (`{"$type":"Int","value":…}`)
            // or a `{"$param":…}` reference: an object either way.
            duCase
                "define"
                [ "body"; "name"; "params" ]
                [ "body", object_
                  "name", str
                  "params", arrayOf (record [ "name" ] [ "default", object_; "name", str ]) ]
            // Fuaran.Compute 0.43.0 — a regression fit; its members are the
            // shared fit document (`TransformFitSpec`).
            duCase "fit" fitRequired fitMembers
            // Fuaran.Compute 0.43.0 — scoring rows against a fitted model. The
            // interval's `level` is a slot, as `ridge` is.
            duCase
                "predict"
                [ "fit"; "model"; "scale" ]
                [ "fit", ref "TransformFitSpec"
                  "interval",
                  record
                      [ "kind"; "level" ]
                      [ "kind", enumDef [ "confidence"; "prediction" ]; "level", paramSlot number ]
                  "model",
                  record [ "from"; "source" ] [ "from", enumDef [ "training"; "coefficients" ]; "source", object_ ]
                  "scale", enumDef [ "link"; "response" ] ]
            // Fuaran.Compute 0.45.0 — a seeded k-means clustering. Every member
            // is required: the wire carries no default. A feature's `expr` stays
            // a structural object, as `fit.predictors[].expr` does.
            duCase
                "kmeans"
                [ "features"
                  "groupBy"
                  "k"
                  "maxIterations"
                  "output"
                  "restarts"
                  "seed"
                  "silhouette"
                  "standardise" ]
                [ "features", arrayOf (record [ "expr"; "name" ] [ "expr", object_; "name", str ])
                  "groupBy", arrayOf str
                  "k", paramSlot integer
                  "maxIterations", integer
                  "output", enumDef [ "assignments"; "centres"; "summary" ]
                  "restarts", integer
                  "seed", seedSlot
                  "silhouette", boolean
                  "standardise", boolean ]
            // Fuaran.Compute 0.45.0 — a seeded bootstrap resampling. `cluster`
            // and `level` may be absent; `aggregates` is `groupBy`'s vocabulary.
            duCase
                "bootstrap"
                [ "aggregates"; "groupBy"; "output"; "replicates"; "seed" ]
                [ "aggregates", arrayOf (ref "TransformAgg")
                  "cluster", str
                  "groupBy", arrayOf str
                  "level", number
                  "output", enumDef [ "replicates"; "summary" ]
                  "replicates", paramSlot integer
                  "seed", seedSlot ]
            // Fuaran.Compute 0.55.0 (fuaran-core#852) — the two downsamplings of
            // an ordered series. `x`, `y` and the count are required; `withheld`
            // names a bool column and is absent where the spec names none.
            duCase
                "lttb"
                [ "threshold"; "x"; "y" ]
                [ "threshold", paramSlot integer; "withheld", str; "x", str; "y", str ]
            duCase
                "envelopeBin"
                [ "buckets"; "x"; "y" ]
                [ "buckets", paramSlot integer; "withheld", str; "x", str; "y", str ] ]

      // The fit document a `predict` step nests under `fit` — the `fit` step's
      // own members without its `$type`.
      "TransformFitSpec", record fitRequired fitMembers

      // A column rename pair — `project.columns` and `join.on` both carry it, and
      // both read `a` / `b` through the same `pairOf`. `a` / `b` name a POSITION in
      // a pair rather than a column, which is why the `0.28.0` spelling rule does
      // not reach them.
      "TransformRename", record [ "a"; "b" ] [ "a", str; "b", str ]

      // One aggregate of a `groupBy`. Its `fn` is the SECOND position reading
      // that member name, and the decoder spells both absences identically
      // (`missing field: fn`), so the rerun's message alone does not say which
      // slot it came from — the failing task is the running-total probe, which
      // is why the block above names `window`. Both are required here.
      "TransformAgg", record [ "fn"; "name"; "of" ] [ "fn", ref "AggFn"; "name", str; "of", str ]

      // One ordering key — `sort.by` and `window.orderBy`. `dir` is optional
      // because a directionless key is unambiguously ascending (the SQL
      // default), which is what the decoder reads it as.
      // `0.28.0` — the member is `column`, not `col`, for the same reason
      // `project.columns` is spelled out. `col` stays a decode alias and is not
      // offered here. Note this is a MEMBER name: the `col` EXPRESSION's `$type`
      // tag names a kind of expression and is untouched.
      "TransformSortKey", record [ "column" ] [ "column", str; "dir", ref "SortDir" ]

      "SortDir", enumDef [ "asc"; "desc" ]
      "JoinKind", enumDef [ "inner"; "left"; "right"; "outer"; "semi"; "anti" ]
      "AggFn",
      enumDef
          [ "sum"
            "mean"
            "min"
            "max"
            "count"
            "median"
            "stddev"
            "first"
            "last"
            "countDistinct" ]
      "WindowFn",
      enumDef
          [ "rowNumber"
            "rank"
            "lag"
            "lead"
            "cumulSum"
            "rollingMean"
            "denseRank"
            "competitionRank"
            "ntile"
            "cumulMax"
            "cumulMin"
            "rollingSum" ]

      "LocalFlushTrigger",
      union
          [ duCase "OnBlur" [] []
            duCase "OnSubmit" [] []
            duCase "OnCommitAction" [] []
            duCase "OnDebounce" [ "milliseconds" ] [ "milliseconds", integer ] ]

      // ── Action<'Msg> (§3.3) ───────────────────────────────────────────────
      // `Call.onResult` is optional since Phase 428 (present as the closure
      // sentinel when F#-authored); `into` is the declarative result target
      // (omitted when absent) — see `CallResultTarget`.
      "CallResultTarget",
      union
          [ duCase "State" [ "key" ] [ "key", str ]
            duCase "Query" [ "name" ] [ "name", str ] ]

      "Action",
      union
          [ duCase "Dispatch" [] []
            duCase "Call" [ "endpoint" ] [ "endpoint", str; "onResult", closure; "into", ref "CallResultTarget" ]
            duCase "Notify" [ "channel"; "payload" ] [ "channel", str; "payload", jsonValue ]
            // Phase 1536 — the route is a `TextSource`, not a bare string, so a
            // route may be computed from bound state. `TextSource`'s own schema
            // carries the bare-string Literal shorthand, so the pre-1536
            // spelling is still valid against this schema. `target` is optional
            // (omitted at `Self`) and therefore absent from the required list.
            //
            // What the schema does NOT express, stated rather than left to be
            // inferred: the `href` / `url` / `to` aliases the decoder accepts
            // (§16 leniency is a decoder contract, not a document one — a
            // schema that admitted them would declare four canonical spellings
            // where the format has one).
            duCase "Navigate" [ "route" ] [ "route", ref "TextSource"; "target", ref "NavigateTarget" ]
            // Phase 818 — `value` XOR `valueFrom` (a Binding evaluated at
            // dispatch time): both leave `required`, and the `oneOf` over the
            // two required-lists is the exclusive-or itself — neither-present
            // fails (the decoder's MISSING_FIELD) AND both-present fails (the
            // decoder's didactic), so the schema mirrors the decoder on both
            // edges. (The Switch stateKey/on precedent uses `anyOf` because
            // its decoder tolerates both; SetState's does not.)
            JObj
                [ "allOf",
                  JArr
                      [ duCase "SetState" [ "key" ] [ "key", str; "value", jsonValue; "valueFrom", binding "json" ]
                        JObj
                            [ "oneOf",
                              JArr
                                  [ JObj [ "required", JArr [ JStr "value" ] ]
                                    JObj [ "required", JArr [ JStr "valueFrom" ] ] ] ] ] ]
            duCase "AiTool" [ "args"; "toolName" ] [ "args", jsonValue; "toolName", str ]
            duCase "Chain" [ "ops" ] [ "ops", arrayOf (ref "Action") ]
            duCase "CommitLocal" [ "nodeId" ] [ "nodeId", str ]
            // Phase 1126 — the payload is a `TextSource`, not a bare string:
            // a reader may copy a bound value. `TextSource`'s own schema carries
            // the bare-string Literal shorthand, so the pre-1126 spelling is
            // still valid against this schema.
            duCase "WriteToClipboard" [ "text" ] [ "text", ref "TextSource" ]
            duCase
                "ReadFileBody"
                // `onRead` leaves `required` (Phase 1568): the IDL declares it
                // `opt` and the decoder reads it with `tryField`, so a
                // continuation-free read is a document the schema must admit.
                [ "encoding"; "fileRef" ]
                [ "encoding", ref "FileReadEncoding"; "fileRef", str; "onRead", closure ]
            // Invoke a host-registered compute capability as an effect (Phase 283) — same wire shape
            // as `Binding.Invoke`.
            duCase "Invoke" [ "args"; "capabilityId" ] [ "args", invokeArgs; "capabilityId", str ]
            // Phase 1124 — payload-free, and the ONLY branch in this union that
            // closes the object. `additionalProperties: false` is not a
            // tightening for its own sake: it is how the schema mirrors the
            // decoder, which refuses a member here rather than dropping it,
            // because there is no printing parameter a document may state. The
            // other branches stay open for the ordinary reason — an
            // unrecognised member there is one a reader has not learned yet.
            JObj
                [ "type", JStr "object"
                  "properties", JObj [ "$type", JObj [ "const", JStr "Print" ] ]
                  "required", JArr [ JStr "$type" ]
                  "additionalProperties", JBool false ]
            // Phase 1537 — the second RECURSIVE branch of this union (`Chain` is
            // the first): both continuations are `$ref`s back to `Action`.
            //
            // What the schema does NOT express, stated rather than left to be
            // inferred: the DEPTH-ONE bound. Refusing a `Confirm` inside a
            // continuation is a decoder policy, and a recursive `$ref` cannot
            // say "anything but this branch" without either duplicating the
            // whole union under a second name or leaning on a negation every
            // Draft 2020-12 validator implements differently. The decoder is the
            // authority (`reject/action-confirm-nested`), exactly as it is for
            // the `href`/`url`/`to` aliases one branch up — a document this
            // schema admits and the decoder refuses is the same relationship
            // §16 leniency already has, read the other way round.
            duCase
                "Confirm"
                [ "onConfirm"; "prompt" ]
                [ "onCancel", ref "Action"
                  "onConfirm", ref "Action"
                  "prompt", ref "TextSource" ]
            // Phase 1537 — a node id, the `CommitLocal` shape one branch up.
            duCase "Focus" [ "nodeId" ] [ "nodeId", str ]
            // Phase 2107 — the core's selection and guard. `Choose` is the third
            // recursive branch; its conditions are Bindings exactly as
            // `SetState.valueFrom` is. The confirm depth-one bound reaches into
            // its arms in the decoder, which (as above) the schema cannot state.
            duCase
                "Choose"
                [ "condition"; "whenTrue" ]
                [ "condition", binding "json"
                  "exit", binding "json"
                  "whenFalse", ref "Action"
                  "whenTrue", ref "Action" ]
            duCase "Require" [ "condition" ] [ "condition", binding "json" ] ]

      // ── CellFormat / ColumnWidth (§3.3) ───────────────────────────────────
      //
      // Phase 1843 — there is deliberately no `CellValue` definition here.
      // `CellValue` is a HOST type (Phase 1789): a column's value is the
      // closure `Row -> CellValue`, so the wire carries only the `"<closure>"`
      // sentinel and no position references a `CellValue` shape. Emitting one
      // published a dead definition in the artefact a new host is most likely
      // to generate code from. `Fuaran.UI.Tests.HostTypeDecoder` pins that
      // every `$defs` entry is reachable from the schema root.
      "CellFormat",
      union
          [ duCase "None" [] []
            // Phase 2490 — the three figure cases carry an optional `locale`.
            duCase "Number" [] [ "decimals", integer; "locale", ref "LocaleSource" ]
            // Phase 2499 — `Currency` carries the optional `decimals` too.
            duCase "Currency" [ "code" ] [ "code", str; "decimals", integer; "locale", ref "LocaleSource" ]
            duCase "Percent" [] [ "decimals", integer; "locale", ref "LocaleSource" ]
            duCase "SignificantDigits" [ "digits" ] [ "digits", integer ]
            duCase "DateTime" [ "format" ] [ "format", str ]
            // Phase 819 — duration cells + cell-level relative time.
            duCase "Duration" [ "style"; "unit" ] [ "style", ref "DurationStyle"; "unit", ref "DurationUnit" ]
            duCase "RelativeTime" [ "unit" ] [ "unit", ref "RelativeTimeUnit" ]
            duCase "Custom" [ "fn" ] [ "fn", closure ] ]

      "ColumnWidth",
      union
          [ duCase "Auto" [] []
            duCase "Fixed" [ "pixels" ] [ "pixels", integer ]
            duCase "Flex" [ "weight" ] [ "weight", number ] ]

      // ── Format / LocaleSource (Phase 102) ─────────────────────────────────
      "Format",
      union
          [ duCase "Number" [] [ "decimals", integer ]
            duCase "Currency" [ "isoCode" ] [ "isoCode", str; "decimals", integer ]
            duCase "Percent" [] [ "decimals", integer ]
            // Phase 1810 — neither style is required on the wire: `timeStyle`
            // alone is a time of day, both a date-time. Neither present is
            // FUARAN155's subject, a validator rule rather than a schema one.
            duCase "DateTime" [] [ "dateStyle", ref "DateStyle"; "timeStyle", ref "TimeStyle" ]
            duCase "RelativeTime" [ "unit" ] [ "unit", ref "RelativeTimeUnit" ]
            // Phase 819 — locale-independent duration formatting.
            duCase "Duration" [ "style"; "unit" ] [ "style", ref "DurationStyle"; "unit", ref "DurationUnit" ]
            // Phase 1533 — the instant-reading twin of `RelativeTime`. `unit` is
            // OPTIONAL and its absence is the auto-selection request, not a
            // default, so it is not in the required list.
            duCase "Since" [] [ "unit", ref "RelativeTimeUnit" ] ]

      "LocaleSource", union [ duCase "Ambient" [] []; duCase "Explicit" [ "tag" ] [ "tag", str ] ]

      // Phase 2928 — the two pair records the pair-valued controls carry, both
      // ends required (`pairSlot`).
      "DateTimeRangePair", record [ "from"; "to" ] [ "from", str; "to", str ]
      "RangePair", record [ "max"; "min" ] [ "max", number; "min", number ]

      // ── FormFieldKind / FilterKind (§3.3) ─────────────────────────────────
      // `onChange` is optional (Phase 426, the control write-back
      // default) — present as the `"<closure>"` const when an F#-authored
      // closure is set, omitted for a declarative (AI-authored) field — so each
      // stays in `props` but leaves every case's `required` list (the Phase 423
      // `FilterKind` treatment, generalised).
      "FormFieldKind",
      union
          [ duCase "Text" [] [ "onChange", closure; "value", binding "str" ]
            duCase "Number" [] [ "onChange", closure; "value", binding "float" ]
            duCase
                "Range"
                []
                // Phase 2928 — `value` is the bare `{min, max}` pair (both ends),
                // its two-element array, or a binding to a `RangePair` (`pairSlot`).
                [ "onChange", closure
                  "value", pairSlot "RangePair" number
                  "min", number
                  "max", number
                  "step", number ]
            duCase "Checkbox" [] [ "onChange", closure; "value", binding "bool" ]
            duCase "Toggle" [] [ "onChange", closure; "value", binding "bool" ]
            duCase
                "Choice"
                [ "options" ]
                [ "onChange", closure
                  "options", binding "list_SelectOption"
                  "value", bindingChoiceValue ]
            duCase
                "RangedNumber"
                []
                [ "onChange", closure
                  "value", binding "float"
                  "min", number
                  "max", number
                  "step", number ]
            duCase
                "SegmentedChoice"
                [ "options" ]
                [ "onChange", closure
                  "options", binding "list_SelectOption"
                  "orientation", ref "Orientation"
                  "value", bindingChoiceValue ]
            duCase "TextArea" [ "rows" ] [ "onChange", closure; "rows", integer; "value", binding "str" ]
            duCase
                "DateTime"
                [ "variant" ]
                [ "onChange", closure
                  "value", binding "str"
                  "variant", ref "DateTimeVariant"
                  "min", str
                  "max", str
                  "step", number ]
            // Phase 725 — the single-control date range. `value` carries the
            // ordered ISO-8601 (from, to) pair, canonically the bare
            // {from, to} object (like `Range`'s bare {min, max}). Phase 2928 —
            // the slot is that pair with both ends, its two-element array, or a
            // binding to a `DateTimeRangePair` (`pairSlot`); `from <= to` is a
            // relation the dialect cannot state (`reject-daterange-unordered`).
            duCase
                "DateTimeRange"
                [ "variant" ]
                [ "onChange", closure
                  "value", pairSlot "DateTimeRangePair" str
                  "variant", ref "DateTimeVariant"
                  "min", str
                  "max", str
                  "step", number ]
            // Phase 1113 — the typeahead / autocomplete control. `options` is
            // required (a combobox with no source is not a control); everything
            // else is optional, `allowFreeText` omitting at `false`.
            duCase
                "Combobox"
                [ "options" ]
                [ "allowFreeText", boolean
                  "onChange", closure
                  "options", binding "list_SelectOption"
                  "value", bindingChoiceValue ]
            // Phase 1130 — the star scale. `max` is required (a rating with no
            // declared ceiling is not a scale); `allowHalf` omits at `false`, so
            // it stays out of `required` on the Phase 460 discipline.
            duCase
                "Rating"
                [ "max" ]
                [ "allowHalf", boolean
                  "max", integer
                  "onChange", closure
                  "value", binding "float" ]
            // Phase 1130 — the colour control. Everything optional: an
            // unspecified value is the auto-bind, exactly as on every other
            // control. The `#rrggbb` shape is a decode-time refusal and a
            // validator rule rather than a schema pattern, because the value
            // slot is a `Binding` and only its `Static` case carries text at
            // all — a `pattern` here would either miss the bound case or refuse
            // it.
            duCase "Color" [] [ "onChange", closure; "value", binding "str" ]
            // Phase 1121 — the multi-token input. Everything optional: the
            // suggestion source is genuinely absent on a plain token box, and
            // `allowFreeText` omits at TRUE, so it stays out of `required` on the
            // Phase 460 discipline exactly as `allowFreeText` does on `Combobox`
            // — with the OPPOSITE default, which the schema cannot express and
            // the spec's omit-at-default table states instead.
            //
            // The cross-member refusal (`allowFreeText` false with no
            // `suggestions`) is a decode-time rule and not a schema constraint,
            // deliberately. A `dependentRequired` here would refuse the document
            // on ABSENCE of a member rather than on its value, and the shape
            // that has to be caught is the pair, which no per-member keyword
            // names.
            duCase
                "Tokens"
                []
                [ "allowFreeText", boolean
                  "onChange", closure
                  "suggestions", binding "list_SelectOption"
                  "value", binding "list_str" ]
            // Phase 2755 — the curve input. `x` and `y` are required (a control
            // that draws needs its two scales); `method` omits at `linear`, so it
            // stays out of `required` on the Phase 460 discipline. That a scale's
            // `min` lies below its `max` is a decode-time refusal, as `Rating`'s
            // `max` of at least 1 is.
            duCase
                "Curve"
                [ "x"; "y" ]
                [ "method", ref "CurveMethod"
                  "onChange", closure
                  "value", binding "list_list_float"
                  "x", record [ "max"; "min" ] [ "max", number; "min", number ]
                  "y", record [ "max"; "min" ] [ "max", number; "min", number ] ]
            // Phase 3180 (D81) — single-thumb continuous slider.
            duCase
                "Slider"
                [ "max"; "min" ]
                [ "max", finiteNumber
                  "min", finiteNumber
                  "onChange", closure
                  "step", JObj [ "type", JStr "number"; "exclusiveMinimum", JInt 0 ]
                  "unit", str
                  "value", binding "float" ] ]

      // `onChange` is optional (Phase 423) — present as the `"<closure>"` const when an F#-authored
      // closure is set, omitted for a declarative (AI-authored) chip — so it stays in `props` but
      // leaves every case's `required` list. `RangeFilter.value` rides as a typed `{min,max}` object
      // (the AI-authorable bounds), with the legacy `"<opaque>"` sentinel accepted for read-compat.
      // ── CellKindErased (§3.3) ─────────────────────────────────────────────
      "CellKindErased",
      union
          [ duCase "Text" [] []
            duCase "Numeric" [] []
            duCase "Date" [] []
            duCase "Editable" [] [ "onEdit", closure ]
            duCase "Checkbox" [ "get" ] [ "get", closure; "onToggle", closure ]
            // Phase 3363 (D107) — declarative row-field predicates on `Button` and `ButtonGroupItem`:
            // `whenField`, `disabledField`, and `labelField` must be non-blank strings; `whenEquals`
            // requires `whenField` (while `whenEquals: ""` with a valid `whenField` IS permitted).
            (let nonBlankStr = JObj [ "type", JStr "string"; "pattern", JStr "\\S" ]

             let withWhenEqualsGuard (schemaObj: J) =
                 match schemaObj with
                 | JObj fields ->
                     JObj(
                         fields
                         @ [ "if", JObj [ "required", JArr [ JStr "whenEquals" ] ]
                             "then", JObj [ "required", JArr [ JStr "whenField" ] ] ]
                     )
                 | other -> other

             withWhenEqualsGuard (
                 duCase
                     "Button"
                     [ "label" ]
                     [ "disabledField", nonBlankStr
                       "label", ref "TextSource"
                       "labelField", nonBlankStr
                       "onClick", closure
                       "whenEquals", str
                       "whenField", nonBlankStr ]
             ))
            duCase
                "ButtonGroup"
                [ "buttons" ]
                [ "buttons",
                  arrayOf (
                      let nonBlankStr = JObj [ "type", JStr "string"; "pattern", JStr "\\S" ]

                      match
                          record
                              [ "label" ]
                              [ "disabledField", nonBlankStr
                                "label", ref "TextSource"
                                "labelField", nonBlankStr
                                "onClick", closure
                                "whenEquals", str
                                "whenField", nonBlankStr ]
                      with
                      | JObj fields ->
                          JObj(
                              fields
                              @ [ "if", JObj [ "required", JArr [ JStr "whenEquals" ] ]
                                  "then", JObj [ "required", JArr [ JStr "whenField" ] ] ]
                          )
                      | other -> other
                  ) ]
            duCase "Link" [ "hrefFn"; "labelFn" ] [ "hrefFn", closure; "labelFn", closure ]
            duCase "Pill" [ "labelFn"; "toneFn" ] [ "labelFn", closure; "toneFn", closure ]
            // Phase 750 — the declarative pill. `default` is omitted-when-`Default`, so
            // it stays out of `required` (the Phase 460 discipline). `map` is a
            // string-keyed object of `ToneVariant`s — the `additionalProperties` shape
            // the i18n-args / fragment-args slots already use, which is what makes the
            // legal tone names externally checkable rather than decoder-only.
            duCase
                "TonedPill"
                [ "field"; "map" ]
                [ "default", ref "ToneVariant"
                  "field", str
                  "map", JObj [ "type", JStr "object"; "additionalProperties", ref "ToneVariant" ] ]
            duCase "Progress" [ "fractionFn" ] [ "fractionFn", closure; "labelFn", closure ]
            duCase "Custom" [ "fn" ] [ "fn", closure ] ]

      // ── Display specs ─────────────────────────────────────────────────────
      "MetricSpec",
      forbidding
          [ "tone"; "weight"; "emphasis" ]
          (record
              [ "label"; "value" ]
              [ "format", ref "CellFormat"
                "label", ref "TextSource"
                "value", binding "float"
                "trend", binding "float"
                "trendFormat", ref "CellFormat"
                // Phase 867 - omitted-when-default so it stays out of `required` and lives in `props`.
                "trendPolarity", ref "TrendPolarity"
                // Phase 2472 - further comparisons, omitted when empty.
                "comparisons", arrayOf (ref "MetricComparison")
                "icon", str
                "subtext", ref "TextSource" ])

      // Phase 2472 - one further comparison: label + value required; format and
      // polarity omit at their identity defaults, as the tile's own do.
      "MetricComparison",
      record
          [ "label"; "value" ]
          [ "format", ref "CellFormat"
            "label", ref "TextSource"
            "polarity", ref "TrendPolarity"
            "value", binding "float" ]

      "HeadingSpec",
      forbidding [ "variant" ] (record [ "level"; "text" ] [ "level", integer; "text", ref "TextSource" ])

      "MarkdownSpec",
      record
          [ "text" ]
          [ "text", ref "TextSource"
            // Phase 2591 - absent is the one spelling of none.
            "citations", JObj [ "type", JStr "array"; "minItems", JInt 1; "items", ref "MarkdownCitation" ] ]
      "TextSpec", record [ "text" ] [ "text", ref "TextSource" ]
      "TableCitation",
      record
          [ "column"; "reference"; "row" ]
          [ "column", JObj [ "type", JStr "integer"; "minimum", JInt 0 ]
            "label", ref "TextSource"
            "reference", str
            "row", JObj [ "type", JStr "integer"; "minimum", JInt 0 ] ]
      "MarkdownCitation",
      record
          [ "name"; "reference" ]
          [ "name", JObj [ "type", JStr "string"; "pattern", JStr "^[A-Za-z0-9_-]+$" ]
            "reference", str
            "label", ref "TextSource" ]

      "BadgeSpec", forbidding [ "variant" ] (record [ "label" ] [ "label", ref "TextSource" ])

      "LinkSpec",
      record
          [ "href"; "label" ]
          [ "href", binding "str"
            "label", ref "TextSource"
            "download", boolean
            "rel", str
            "target", str
            // Phase 812 — "email" marks a mailto: link whose address the
            // renderers must not emit in plaintext (SSR entity-encodes it).
            "protection", ref "LinkProtection" ]

      "ImageSpec",
      // Phase 1077 — `fit` / `aspectRatio` / `loading` are omitted-when-default;
      // out of `required`, present in `props`. Phase 1078 — `caption` is
      // optional content, absent-means-`None`; same position in the schema for
      // a different reason. Phase 1080 — `srcSet` is omitted-when-EMPTY, a third
      // reason for the same position: absent and `[]` denote the same document.
      // Phase 1079 — `expandable` is omitted-when-`false`, a fourth reason and
      // the plainest: the identity of a bool declaration is not declaring it.
      record
          [ "alt"; "src" ]
          [ "alt", ref "TextSource"
            "aspectRatio", ref "ImageAspect"
            "caption", ref "TextSource"
            "expandable", boolean
            "fit", ref "ImageFit"
            "loading", ref "ImageLoading"
            "src", binding "str"
            "srcSet", arrayOf (ref "SrcSetEntry")
            "variant", ref "ImageVariant" ]

      // Phase 1080 — one candidate rendition. `minimum: 1` is the schema's half
      // of the positive-width floor the policy decoder states; a schema that
      // admitted `0` while the decoder refused it would make the two documents
      // disagree about what the wire permits.
      "SrcSetEntry",
      record
          [ "src"; "width" ]
          [ "src", binding "str"
            "width", JObj [ "type", JStr "integer"; "minimum", JInt 1 ] ]

      // Phase 1076 — `controls` and `loop` are omitted-when-default and so sit
      // out of `required`, but for OPPOSITE reasons: `loop` omits at `false`,
      // `controls` at `true`. A schema cannot express that asymmetry and does
      // not try — it says only that the members are optional booleans, and the
      // defaults live in the normative text where the two polarities are
      // stated. `label` IS required, which is the a11y floor at its most
      // enforceable point.
      "MediaSpec",
      record
          [ "kind"; "label"; "src" ]
          [ "controls", boolean
            "kind", ref "MediaKind"
            "label", ref "TextSource"
            "loop", boolean
            "src", binding "str"
            // Phase 1110 — `tracks` is omitted-when-EMPTY (the `srcSet`
            // position) and `transcript` is optional content (the `caption`
            // position); both therefore sit out of `required`, again for two
            // different reasons the schema cannot tell apart.
            "tracks", arrayOf (ref "TrackEntry")
            "transcript", ref "TextSource" ]

      // Phase 1110 — one timed-text track. FOUR required members, which makes
      // this the strictest record in the schema; `default` is the only optional
      // one and it omits at `false`. `srcLang` is required for every kind, where
      // HTML asks for it only on subtitles — the schema states the wire's rule,
      // not the element's.
      "TrackEntry",
      record
          [ "kind"; "label"; "src"; "srcLang" ]
          [ "default", boolean
            "kind", ref "TrackKind"
            "label", ref "TextSource"
            "src", binding "str"
            "srcLang", str ]

      // Phase 1076 — `Video` carries the two video-only slots (`autoplay`
      // omitted at `false`, `poster` optional); `Audio` carries none, and the
      // empty case is the point rather than a gap.
      "MediaKind",
      union
          [ duCase "Video" [] [ "autoplay", boolean; "poster", binding "str" ]
            duCase "Audio" [] [] ]

      // Phase 1111 — `title` and `src` are required; `aspectRatio` omits at
      // `Natural` and `permissions` at EMPTY, so both sit out of `required`. The
      // schema cannot say that the empty permission list is TOTAL DENIAL rather
      // than an unset value, and does not try — that rule lives in the normative
      // text, where a default that is also a security posture can be stated as
      // one. Nor can it constrain `src` to `https`: the `embed` egress class is
      // a render obligation, and a schema that refused the bytes would make this
      // artefact stricter than the decoder it describes.
      "EmbedSpec",
      (match
          record
              [ "title" ]
              [ "aspectRatio", ref "ImageAspect"
                "permissions", arrayOf (ref "EmbedPermission")
                "src", binding "str"
                "srcDoc", str
                "title", ref "TextSource" ]
       with
       | JObj fields ->
           JObj(
               fields
               @ [ "if", JObj [ "required", JArr [ JStr "src" ] ]
                   "then", JObj [ "not", JObj [ "required", JArr [ JStr "srcDoc" ] ] ]
                   "else", JObj [ "required", JArr [ JStr "srcDoc" ] ] ]
           )
       | other -> other)

      // Phase 1120 — the first SELF-REFERENTIAL def in this artefact:
      // `TreeItem.children` is an array of `TreeItem`. JSON Schema references
      // are by name, so the recursion needs nothing beyond the `$ref` the
      // non-recursive record shapes already emit.
      //
      // What the schema CANNOT say is the part that matters, and it is stated
      // here rather than left to be noticed: it cannot express that row ids are
      // unique within a tree, and it cannot express the §21 item-depth bound. The
      // first is FUARAN126 and the second is a decoder refusal; a schema that
      // tried either would be describing a different language from the one the
      // decoder implements. `children` and `icon` sit out of `required` because
      // both are omitted — `children` at the empty list, which is most rows.
      "TreeItem",
      record
          [ "id"; "label" ]
          [ "children", arrayOf (ref "TreeItem")
            "icon", str
            "id", str
            "label", ref "TextSource" ]

      // Phase 1120 — `items` is the only required member. Both State keys are
      // optional strings and the schema says nothing about WHAT they hold: the
      // slot shapes (an array of row ids; a bare row id) are the host's state,
      // not this document's, so they are fixed in the normative text where a
      // reader can be told why, and nowhere here.
      "TreeSpec",
      record
          [ "items" ]
          [ "expandedStateKey", str
            "items", arrayOf (ref "TreeItem")
            "onSelect", closure
            "selectionStateKey", str ]

      "ListSpec", record [ "items" ] [ "items", arrayOf (ref "TextSource"); "ordered", boolean ]


      "ToastSpec",
      forbidding
          [ "tone" ]
          (record [ "message"; "open" ] [ "dismissable", boolean; "message", ref "TextSource"; "open", binding "bool" ])

      "CodeBlockSpec",
      record
          [ "code"; "language" ]
          [ "code", str
            "copyable", boolean
            "highlightLines", arrayOf integer
            "language", str
            "lineNumbers", boolean ]

      "MathSpec", record [ "display"; "source" ] [ "display", ref "MathDisplay"; "source", str ]

      "SparklineSpec", record [ "source" ] [ "source", binding "list_float" ]


      // Phase 1666 — `rows` carries §21.9's ceiling as a `maximum`, which makes
      // this the one §21 bound the schema can state. The others are properties
      // of the walk (depth, total nodes, document bytes) or of a length Draft
      // 2020-12 has no keyword for at the position that matters; a scalar
      // ceiling is exactly what `maximum` is. No `minimum`: the decoder refuses
      // only the ceiling (a negative count is an authoring defect, FUARAN152,
      // not a resource breach), and the schema is subordinate to the text.
      "SkeletonSpec",
      record
          [ "rows" ]
          [ "rows", JObj [ "type", JStr "integer"; "maximum", JInt Fuaran.UI.WireLimits.MaxSkeletonRows ] ]

      // Phase 821 — the standalone icon-only display kind. Only `icon` is
      // required: `size` omitted-when-Medium, `label` omitted-when-decorative.
      "IconSpec", forbidding [ "tone" ] (record [ "icon" ] [ "icon", str; "label", str; "size", ref "IconSize" ])

      "CalloutSpec",
      forbidding
          [ "tone" ]
          (record
              [ "body" ]
              [ "body", ref "TextSource"
                "dismissable", boolean
                "heading", ref "TextSource"
                "icon", str
                "onDismiss", ref "Action" ])

      "ProgressSpec",
      forbidding
          [ "tone" ]
          (record
              [ "fraction" ]
              [ "fraction", binding "float"
                "indeterminate", boolean
                "label", ref "TextSource"
                "caveat", ref "TextSource" ])

      "LabelValueRowSpec",
      forbidding
          [ "emphasis" ]
          (record
              [ "label"; "value" ]
              [ "format", ref "CellFormat"
                "label", ref "TextSource"
                "value", binding "float"
                "help", ref "TextSource" ])

      "FactSpec",
      forbidding
          [ "tone"; "emphasis" ]
          (record
              [ "label"; "value" ]
              [ "label", ref "TextSource"
                "value", ref "TextSource"
                "help", ref "TextSource"
                "icon", str
                "reference", str ])

      // ── Drawing (Phase 524) ───────────────────────────────────────────────
      // Geometry is static floats (a Drawing is a resolved artefact); only
      // DrawStyle carries Binding colours. The Shape DU is closed + typed — no
      // raw SVG / `Path` / `d` string (the typed-surface guard, §5).
      "ViewBox",
      record [ "height"; "minX"; "minY"; "width" ] [ "height", number; "minX", number; "minY", number; "width", number ]

      "DrawPoint", record [ "x"; "y" ] [ "x", number; "y", number ]

      "TextAnchor", enumDef [ "Start"; "Middle"; "End" ]

      "DrawStyle",
      record
          []
          [ "fill", binding "str"
            "stroke", binding "str"
            "strokeWidth", binding "float"
            "opacity", binding "float"
            // Text-only fields (Phase 528.1), all optional.
            "textAnchor", ref "TextAnchor"
            "fontSize", number
            "emphasis", ref "Emphasis"
            "fontFamily", str
            // Phase 642 — keyed mark identity, optional.
            "markId", str
            // Phase 3126 (D90) — the drawn fact's identity and the stroke's dash,
            // both optional.
            "factId", str
            "strokeDash", arrayOf number
            // Phase 877 — `Label` text rotation in degrees, optional.
            "rotation", number
            // Phase 883 — the shape's hover readout, emitted as an SVG
            // `<title>` child of the shape's own element; optional, and the one
            // style field that applies to every shape rather than only `Label`.
            "tip", ref "TextSource" ]

      "CurveCommand",
      union
          [ duCase "MoveTo" [ "to" ] [ "to", ref "DrawPoint" ]
            duCase "LineTo" [ "to" ] [ "to", ref "DrawPoint" ]
            duCase
                "CubicTo"
                [ "control1"; "control2"; "to" ]
                [ "control1", ref "DrawPoint"
                  "control2", ref "DrawPoint"
                  "to", ref "DrawPoint" ]
            duCase "QuadraticTo" [ "control"; "to" ] [ "control", ref "DrawPoint"; "to", ref "DrawPoint" ]
            duCase "Close" [] [] ]

      "Shape",
      union
          [ duCase "Group" [ "children"; "style" ] [ "children", arrayOf (ref "Shape"); "style", ref "DrawStyle" ]
            duCase
                "Rectangle"
                [ "height"; "style"; "width"; "x"; "y" ]
                [ "height", number
                  "style", ref "DrawStyle"
                  "width", number
                  "x", number
                  "y", number
                  "cornerRadius", number ]
            duCase
                "Line"
                [ "style"; "x1"; "x2"; "y1"; "y2" ]
                [ "style", ref "DrawStyle"
                  "x1", number
                  "x2", number
                  "y1", number
                  "y2", number ]
            duCase "Polyline" [ "points"; "style" ] [ "points", arrayOf (ref "DrawPoint"); "style", ref "DrawStyle" ]
            duCase "Polygon" [ "points"; "style" ] [ "points", arrayOf (ref "DrawPoint"); "style", ref "DrawStyle" ]
            duCase
                "Curve"
                [ "commands"; "style" ]
                [ "commands", arrayOf (ref "CurveCommand"); "style", ref "DrawStyle" ]
            duCase
                "Circle"
                [ "cx"; "cy"; "r"; "style" ]
                [ "cx", number; "cy", number; "r", number; "style", ref "DrawStyle" ]
            duCase
                "Ellipse"
                [ "cx"; "cy"; "rx"; "ry"; "style" ]
                [ "cx", number
                  "cy", number
                  "rx", number
                  "ry", number
                  "style", ref "DrawStyle" ]
            duCase
                "Label"
                [ "style"; "text"; "x"; "y" ]
                [ "style", ref "DrawStyle"; "text", ref "TextSource"; "x", number; "y", number ] ]

      "DrawingAxisBinding",
      record
          [ "stateKey" ]
          [ "initial", JObj [ "type", JStr "number" ]
            "max", JObj [ "type", JStr "number" ]
            "min", JObj [ "type", JStr "number" ]
            "sensitivity", JObj [ "type", JStr "number" ]
            "stateKey", JObj [ "type", JStr "string"; "minLength", JInt 1 ]
            "step", JObj [ "type", JStr "number"; "exclusiveMinimum", JInt 0 ] ]

      // Phase 3129 (D94) — whether a scale can be turned back into a value is the
      // validator's (FUARAN216).
      "DrawingScaleKind",
      union
          [ duCase "Linear" [] []
            duCase "Log10" [] []
            duCase "SymLog" [ "linearThreshold" ] [ "linearThreshold", number ]
            duCase "Day" [] []
            duCase "Instant" [] [ "zoned", boolean ] ]

      "DrawingScale",
      record
          [ "kind"; "placeFrom"; "placeTo"; "valueFrom"; "valueTo" ]
          [ "kind", ref "DrawingScaleKind"
            "placeFrom", number
            "placeTo", number
            "valueFrom", number
            "valueTo", number ]

      "DrawingHandle",
      (match
          record
              [ "id"; "label" ]
              [ "hitRadius", JObj [ "type", JStr "number"; "exclusiveMinimum", JInt 0 ]
                "id", JObj [ "type", JStr "string"; "minLength", JInt 1 ]
                "label", ref "TextSource"
                "step", JObj [ "type", JStr "number"; "exclusiveMinimum", JInt 0 ]
                "x", JObj [ "type", JStr "number" ]
                "xBounds", ref "RangePair"
                "xScale", ref "DrawingScale"
                "xStateKey", JObj [ "type", JStr "string"; "minLength", JInt 1 ]
                "y", JObj [ "type", JStr "number" ]
                "yBounds", ref "RangePair"
                "yScale", ref "DrawingScale"
                "yStateKey", JObj [ "type", JStr "string"; "minLength", JInt 1 ] ]
       with
       | JObj fields ->
           JObj(
               fields
               @ [ "anyOf",
                   JArr(
                       [ "xStateKey"; "yStateKey" ]
                       |> List.map (fun n -> JObj [ "required", JArr [ JStr n ] ])
                   ) ]
           )
       | other -> other)

      "DrawingManipulation",
      (match
          record
              []
              [ "panX", ref "DrawingAxisBinding"
                "panY", ref "DrawingAxisBinding"
                "reset", boolean
                "x", ref "DrawingAxisBinding"
                "y", ref "DrawingAxisBinding"
                "zoom", ref "DrawingAxisBinding" ]
       with
       | JObj fields ->
           JObj(
               fields
               @ [ "anyOf",
                   JArr(
                       [ "x"; "y"; "panX"; "panY"; "zoom" ]
                       |> List.map (fun n -> JObj [ "required", JArr [ JStr n ] ])
                   ) ]
           )
       | other -> other)

      "DrawingSpec",
      record
          [ "shapes"; "style"; "viewBox" ]
          [ "description", ref "TextSource"
            "handles",
            JObj
                [ "type", JStr "array"
                  "items", ref "DrawingHandle"
                  "maxItems", JInt Fuaran.UI.Defaults.maxDrawingHandles ]
            "manipulation", ref "DrawingManipulation"
            "shapes", arrayOf (ref "Shape")
            "style", ref "DrawStyle"
            "title", ref "TextSource"
            "viewBox", ref "ViewBox" ]

      "DividerSpec", record [] [ "label", ref "TextSource"; "orientation", ref "Orientation" ]

      "DisplayKind",
      union
          [ duCaseHoisted "Heading" "HeadingSpec"
            duCaseHoisted "Markdown" "MarkdownSpec"
            duCaseHoisted "Text" "TextSpec"
            duCaseHoisted "Metric" "MetricSpec"
            duCaseHoisted "Badge" "BadgeSpec"
            duCaseHoisted "Sparkline" "SparklineSpec"
            duCaseHoisted "Callout" "CalloutSpec"
            duCaseHoisted "Progress" "ProgressSpec"
            duCaseHoisted "Skeleton" "SkeletonSpec"
            duCaseHoisted "Icon" "IconSpec"
            duCaseHoisted "LabelValueRow" "LabelValueRowSpec"
            duCaseHoisted "Fact" "FactSpec"
            duCaseHoisted "Link" "LinkSpec"
            duCaseHoisted "Image" "ImageSpec"
            duCaseHoisted "Media" "MediaSpec"
            duCaseHoisted "Embed" "EmbedSpec"
            duCaseHoisted "Tree" "TreeSpec"
            duCaseHoisted "List" "ListSpec"
            duCaseHoisted "Toast" "ToastSpec"
            duCaseHoisted "CodeBlock" "CodeBlockSpec"
            duCaseHoisted "Math" "MathSpec"
            duCaseHoisted "Drawing" "DrawingSpec"
            duCaseHoisted "Divider" "DividerSpec" ]

      // ── Input specs ───────────────────────────────────────────────────────
      "SelectOption", record [ "label"; "value" ] [ "label", ref "TextSource"; "value", str ]

      // Phase 864 — the declared per-field constraint. `FormFieldKind` names the
      // CONTROL; `rule` names the ACCEPTED SET.
      "CompareRule", record [ "against"; "op" ] [ "against", binding "json"; "op", ref "CompareOp" ]

      // Two of the decoder's three refusals are expressible here and both are
      // stated rather than exempted. `anyOf` over the five constraint slots is
      // "a rule must constrain something" — a rule carrying only `message` is
      // the help-text failure wearing the new vocabulary's clothes, and it fails
      // the schema exactly as it fails the decoder. The THIRD refusal
      // (`minLength` above `maxLength`) is a relation between two sibling
      // values, which the dialect genuinely cannot state — so it, and only it,
      // joins `schemaInexpressibleRejects` beside the `DateRange` ordered-pair
      // rule it is modelled on.
      "FieldRule",
      (match
          record
              []
              [ "compare", ref "CompareRule"
                "format", ref "TextFormat"
                "maxLength", integer
                "message", ref "TextSource"
                "minLength", integer
                "pattern", str ]
       with
       | JObj fields ->
           JObj(
               fields
               @ [ "anyOf",
                   JArr(
                       [ "format"; "pattern"; "minLength"; "maxLength"; "compare" ]
                       |> List.map (fun n -> JObj [ "required", JArr [ JStr n ] ])
                   ) ]
           )
       | other -> other)

      "FormField",
      // `validation` / `constraints` / `validate` are the enumerated near misses
      // of `rule` (the Phase 863 discipline). Forbidden by name rather than by
      // `additionalProperties: false`, so rule 2's tolerance of genuinely-unknown
      // keys survives.
      forbidding
          [ "validation"; "constraints"; "validate" ]
          (record
              [ "id"; "kind"; "label" ]
              [ "id", str
                "kind", ref "FormFieldKind"
                "label", ref "TextSource"
                "required", boolean
                "help", ref "TextSource"
                "rule", ref "FieldRule"
                // Phase 2517 — the field's operable surface (WIRE_FORMAT §31.1).
                "affordance", ref "Affordance"
                // Phase 3364 (D108) — optional reactive disabled binding.
                "disabled", binding "bool" ])

      // Phase 2517 — the affordance a field-bearing node declares. Every member is
      // omit-at-default, so nothing is required. The slot rule on `patterns` /
      // `readPatterns` (§31.2) depends on the CARRYING kind and is the decoder's.
      "Affordance",
      record
          []
          [ "patterns", arrayOf str
            "readPatterns", arrayOf str
            "aliases", arrayOf (ref "AffordanceAlias")
            "description", str
            "clearable", boolean
            "neverControllable", boolean ]

      "AffordanceAlias", record [ "alias"; "value" ] [ "alias", str; "value", str ]

      "FormSpec",
      record
          [ "fields"; "onSubmit"; "submitLabel" ]
          [ "fields", arrayOf (ref "FormField")
            "onSubmit", ref "Action"
            "submitLabel", ref "TextSource"
            "disabled", binding "bool" ]

      "FilterSpec",
      record
          [ "kind"; "label"; "name" ]
          [ "kind", ref "FormFieldKind"
            "label", ref "TextSource"
            "name", str
            "disabled", binding "bool" ]

      "ButtonMenuItem",
      (let nonBlankStr = JObj [ "type", JStr "string"; "pattern", JStr "\\S" ]

       let nonBlankTextSource =
           JObj
               [ "$ref", JStr "#/$defs/TextSource"
                 "if", JObj [ "type", JStr "string" ]
                 "then", JObj [ "pattern", JStr "\\S" ] ]

       record
           [ "action"; "label" ]
           [ "action", ref "Action"
             "disabled", boolean
             "icon", nonBlankStr
             "label", nonBlankTextSource
             "tone", ref "ToneVariant" ])

      "ButtonSpec",
      (let baseRecord =
          forbidding
              [ "variant" ]
              (record
                  [ "label" ]
                  [ "label", ref "TextSource"
                    "onClick", ref "Action"
                    "icon", str
                    "disabled", binding "bool"
                    "affordance", ref "Affordance"
                    "menu",
                    JObj
                        [ "type", JStr "array"
                          "items", ref "ButtonMenuItem"
                          "maxItems", JInt Fuaran.UI.WireLimits.MaxButtonMenuItems ] ])

       let requireOnClickOrNonEmptyMenu =
           JArr
               [ JObj [ "required", JArr [ JStr "onClick" ] ]
                 JObj
                     [ "required", JArr [ JStr "menu" ]
                       "properties", JObj [ "menu", JObj [ "minItems", JInt 1 ] ] ] ]

       match baseRecord with
       | JObj fields -> JObj(fields @ [ "anyOf", requireOnClickOrNonEmptyMenu ])
       | other -> other)

      "ToggleSpec",
      record
          [ "label"; "value" ]
          [ "label", ref "TextSource"
            "value", binding "bool"
            "onChange", closure
            "disabled", binding "bool"
            "appearance", ref "ToggleAppearance"
            "affordance", ref "Affordance" ]

      "SelectSpec",
      record
          // `onChange` is optional since Phase 426 (the control write-back
          // default) — omitted for a declarative select; `onChangeMulti` is the
          // multi-select handler's own sentinel key (Phase 426; previously the
          // handler was never encoded).
          [ "label"; "source" ]
          [ "label", ref "TextSource"
            "onChange", closure
            "source", binding "list_SelectOption"
            "value", bindingChoiceValue
            "placeholder", ref "TextSource"
            "disabled", binding "bool"
            // Phase 291 — multi-select. Optional in the schema (omitted when
            // single-select), matching the decoder's tolerance.
            "multiple", boolean
            "values", binding "list_str"
            "onChangeMulti", closure
            "affordance", ref "Affordance"
            // Phase 2571 — the option groups, omit-at-default. The two refusals
            // (a value named twice, a value naming no static option) are
            // relations across the document the schema cannot state.
            "groups", arrayOf (ref "SelectOptionGroup") ]
      |> selectValueRule

      "SelectOptionGroup", record [ "label"; "values" ] [ "label", str; "values", arrayOf str ]

      "FileUploadSpec",
      record
          // `onSelect` leaves `required` (Phase 1568) — IDL-`opt`, decoder
          // `tryField`: a declarative upload with no host continuation is legal.
          [ "accept"; "label" ]
          [ "accept", arrayOf str
            "label", ref "TextSource"
            "multiple", boolean
            "onSelect", closure
            "disabled", binding "bool"
            // Phase 1115 — the ingress gestures. Out of `required`, matching the
            // decoder's omit-at-`false`: an absent member is the plain picker.
            "dropTarget", boolean
            "acceptPaste", boolean
            // Phase 1116 — likewise out of `required`: an absent member is the
            // ordinary picker, not a device the emitter forgot to name.
            "capture", ref "CaptureSource"
            // Phase 1117 — the host-registered destination id. Out of
            // `required`: an absent member is an upload whose selection never
            // leaves the client, which is what every pre-1117 document says.
            // `minLength: 1` is the schema's half of the decoder's one
            // judgement — `""` names an upload that can never stream, so it is
            // refused rather than read as absence. Whether a NON-EMPTY id is
            // registered is a fact about the host and no schema can state it.
            "destination", JObj [ "type", JStr "string"; "minLength", JInt 1 ]
            // Phase 1548 — the two declared ceilings. Out of `required`: an
            // absent member declares no ceiling, which is what every pre-1548
            // document says. `minimum: 1` is the schema's half of the decoder's
            // positivity floor — the `SrcSetEntry.width` shape — so the two
            // expressions of the contract agree; a ceiling of `0` names a
            // control that can accept nothing.
            "maxBytes", JObj [ "type", JStr "integer"; "minimum", JInt 1 ]
            "maxFiles", JObj [ "type", JStr "integer"; "minimum", JInt 1 ] ]

      "InputKind",
      union
          [ duCaseHoisted "Form" "FormSpec"
            duCase "Filters" [ "items" ] [ "items", arrayOf (ref "FilterSpec") ]
            duCaseHoisted "Button" "ButtonSpec"
            duCaseHoisted "Toggle" "ToggleSpec"
            duCaseHoisted "FileUpload" "FileUploadSpec"
            duCaseHoisted "Select" "SelectSpec" ]

      // ── Visualisation specs ───────────────────────────────────────────────
      // Phase 425 — `value` (closure) + `field` (declarative row-property name) are sibling optional
      // slots (both out of `required`); likewise `rowKey` + `rowKeyField` on the grid.
      "ColumnErased",
      // Phase 863 — `readOnly` is the column's one near miss; the decoder
      // refuses it didactically rather than aliasing it to `editable: false`.
      forbidding [ "readOnly" ]
      <| record
          // Phase 460 — `format`/`width` omitted-when-default (CellFormat.None / ColumnWidth.Auto);
          // out of `required`, they stay in `props`.
          [ "kind"; "label" ]
          [ "format", ref "CellFormat"
            "kind", ref "CellKindErased"
            "label", str
            "value", closure
            "field", str
            // Phase 861 — per-column sort narrowing on the bound path.
            "sortable", boolean
            // Phase 863 — per-column editability narrowing.
            "editable", boolean
            "width", ref "ColumnWidth" ]

      "GridSpec",
      // Phase 863 — the grid's near-miss set, refused here as it is at decode.
      // `sortable` is forbidden at GRID level only: it is a real field one
      // level down on `staticRows`, which is exactly why a model reaches for it
      // here.
      (forbidding
          [ "currentPage"
            "page"
            "pageIndex"
            "sortable"
            "onEdit"
            "behaviour"
            "behavior"
            // Phase 2902 — the export affordance's near misses (Phase 1125),
            // which the decoder refused while this schema accepted them.
            "export"
            "exportable_csv"
            "downloadable" ]
       << withDependentRequired [ "parentKeyField", [ "rowKeyField" ] ])
      <| record
          [ "columns"; "source" ]
          [ "columns", arrayOf (ref "ColumnErased")
            "editable", boolean
            "rowKey", closure
            "rowKeyField", str
            // Phase 818 — the grid-sort header affordance: the State key
            // carrying the `{column, direction}` sort descriptor a data-bound
            // grid's runtime sorts by (and whose sortable headers write).
            "sortStateKey", str
            // Phase 862 — declarative pagination. `pageStateKey` names the State
            // key carrying `{"page": N}` (1-based); `pageSize` is the rows per
            // page and carries `minimum: 1`, so the schema refuses a zero or
            // negative page exactly where the validator does. Both optional, so
            // the pre-862 shape validates unchanged.
            "pageSize", JObj [ "type", JStr "integer"; "minimum", JInt 1 ]
            "pageStateKey", str
            // Phase 863 — the declared edit destination.
            "editStateKey", str
            "editOpKey", str
            // Phase 934 — declarative row reorder; omit-when-false, as `editable`.
            "reorderable", JObj [ "type", JStr "boolean" ]
            // Phase 1123 — cross-container transfer: the two sides of ONE shared
            // State key. Both plain optional strings here, and that is the whole
            // of what a structural schema can say about them: whether any OTHER
            // grid declares the counterpart is a cross-node relation, which
            // Draft 2020-12 cannot state at all — so the pairing rule lives at
            // pre-emit (FUARAN129), beside `pageSize`-without-`pageStateKey` and
            // for the same reason.
            "transferInKey", str
            "transferOutKey", str
            // Phase 1473 — the grid's own two print-break declarations, on the
            // same omit-when-false convention. `keepRowsTogether` names the row
            // boundary, `repeatHeader` the header row group — the two the
            // container pair on `BoxSpec` structurally cannot reach.
            "keepRowsTogether", JObj [ "type", JStr "boolean" ]
            "repeatHeader", JObj [ "type", JStr "boolean" ]
            // Phase 1125 — the export affordance; omit-when-false like its
            // neighbours, and out of `required` for the same reason.
            "exportable", JObj [ "type", JStr "boolean" ]
            // Phase 1892 — the row window's State key and the declared total.
            // The window DESCRIPTOR lives in State and is validated by the
            // reader, so the schema describes only the key; `rowTotal` is a
            // `Binding<int>`, and whether it is read is a relation to the
            // source shape a structural schema cannot state.
            "windowStateKey", str
            "rowTotal", binding "int"
            // Phase 861 — the bound path's declared initial order. Same record
            // and same `minimum: 0` bound the `staticRows` spelling carries.
            "defaultSort",
            record
                [ "column"; "direction" ]
                [ "column", JObj [ "type", JStr "integer"; "minimum", JInt 0 ]
                  "direction", enumDef [ "asc"; "desc" ] ]
            "source", binding "hosted"
            "onRowClick", closure
            // Phase 3340 (D117) — hierarchical expandable multi-column treegrid fields.
            "parentKeyField", JObj [ "type", JStr "string"; "pattern", JStr "\\S" ]
            "expandedStateKey",
            JObj
                [ "type", JStr "string"
                  "pattern", JStr "\\S"
                  "not", JObj [ "pattern", JStr "^host\\." ] ]
            // Phase 393 — the static read-only mode (folded in from the retired `Table`).
            // Phase 801 — plus the optional declarative sort intent. `column` carries
            // `minimum: 0` so the schema rejects a negative header index exactly where
            // the decoder does; both fields are optional, so the pre-801 shape validates
            // unchanged.
            "staticRows",
            record
                [ "headers"; "rows" ]
                [ // Phase 2592 - absent is the one spelling of none.
                  "citations", JObj [ "type", JStr "array"; "minItems", JInt 1; "items", ref "TableCitation" ]
                  "defaultSort",
                  record
                      [ "column"; "direction" ]
                      [ "column", JObj [ "type", JStr "integer"; "minimum", JInt 0 ]
                        "direction", enumDef [ "asc"; "desc" ] ]
                  "headers", arrayOf (ref "TextSource")
                  // Phase 2549 (D105) — optional per-row action buttons (one entry per row).
                  "rowAction", arrayOf (ref "RowAction")
                  "rows", arrayOf (arrayOf (ref "TextSource"))
                  "sortable", boolean ] ]

      "ChartSpec",
      record
          [ "kind"; "source"; "xField"; "yFields" ]
          [ "kind", ref "ChartKind"
            "source", binding "hosted"
            "xField", str
            "yFields", arrayOf str
            // `stacked` (Phase 126) is carried; optional in the schema because
            // the IDL declares it `omitDefault false` (Phase 1585) — absence IS
            // the contract, so a `required` entry here would refuse documents
            // the estate's encoders now deliberately write.
            "stacked", boolean
            "title", ref "TextSource"
            // `valueFormat` (Phase 876) — the value axis's number format,
            // reusing the existing `Format` vocabulary; optional (absent means
            // the lowering's canonical default rendering).
            "valueFormat", ref "Format"
            // `xTitle` / `yTitle` / `subtitle` (Phase 878) — the axis names and
            // the muted line under the title; all optional, since an absent
            // axis title falls back to the capitalised field name.
            "xTitle", ref "TextSource"
            "yTitle", ref "TextSource"
            "subtitle", ref "TextSource"
            // `legendPosition` (Phase 880) — which edge the legend occupies, or
            // `None` to suppress it. Optional: absent means the host style's
            // default (`Right`), never "no legend".
            "legendPosition", ref "ChartLegendPosition"
            // `dataLabels` (Phase 881) — whether the values are written onto
            // the picture. Optional: absent means `Off`, which is also the
            // default. Two values only; there is no all-points mode by design.
            "dataLabels", ref "ChartDataLabels"
            // `xScale` (Phase 882) — what the x column MEANS: discrete
            // `Category` bands or `Temporal` dates on a continuous day-scale.
            // Optional: absent means `Category`, which is also the default.
            "xScale", ref "ChartXScale"
            // `annotations` (Phase 1490, §4l) — the data-addressed attachments,
            // one closed union so a further member is a case rather than a
            // fourth widening of this record. Optional: absent omits, and an
            // absent slot draws exactly the pre-1490 picture.
            "annotations", arrayOf (ref "ChartAnnotation")
            // `scale` (Phase 2655) — a heatmap's declared colour scale. Optional:
            // absent means sequential over the data's extent. Whether the kind
            // admits it is the validator's (FUARAN169), not the schema's.
            "scale", ref "ChartScale"
            // `withheldField` (Phase 2809, D38) — the column whose boolean `true`
            // marks a row withheld. Optional: absent means nothing is withheld.
            // Whether the column exists and is boolean is the validator's
            // (FUARAN086 / FUARAN171), not the schema's.
            "withheldField", str
            // The mark channels (Phase 2654, D39). Each is optional; which kinds
            // admit each, and whether the named columns exist, is the
            // validator's (FUARAN172-FUARAN174, FUARAN086), not the schema's.
            "interval", ref "ChartInterval"
            "sizeField", str
            "sortBy", record [ "field"; "direction" ] [ "field", str; "direction", enumDef [ "asc"; "desc" ] ]
            "pathField", str
            // The layout members (Phase 2843, D86). Which kinds admit each is
            // the validator's (FUARAN172, FUARAN207), not the schema's.
            "orientation", ref "Orientation"
            "facetField", str
            // Phase 2768 — the grid's export affordance, on the chart.
            "exportable", boolean
            // The stated series and what reads them (Phase 3126, D90). Which of
            // them a chart may carry together is the validator's (FUARAN172,
            // FUARAN207-FUARAN210), not the schema's.
            "series", arrayOf (ref "ChartSeriesSpec")
            "normalized", boolean
            "y2Title", ref "TextSource"
            "y2Format", ref "Format"
            "factField", str
            // Phase 3127 (D91). What each needs beside it is the validator's
            // (FUARAN172, FUARAN209, FUARAN212-FUARAN214), not the schema's.
            "yScale", ref "ChartYScale"
            "y2Scale", ref "ChartYScale"
            "curve", ref "CurveMethod"
            "markers", boolean
            "innerRadius", number
            "centreLabel", ref "TextSource"
            "binEndField", str
            // Phase 3128 (D92). What each needs beside it is the validator's
            // (FUARAN172, FUARAN207, FUARAN215), not the schema's.
            "viewportStateKey", str
            "brushStateKey", str
            "showNavigator", boolean
            "handles", arrayOf (ref "ChartHandle")
            // Phase 3130 (D95). Which kind reads each, and how many yFields it needs, is
            // the validator's (FUARAN172, FUARAN218), not the schema's.
            "outlierField", str
            "groupField", str
            // Phase 3131 (D96). What an outline must be is the validator's (FUARAN218).
            "regions", arrayOf (ref "ChartRegion")
            // Phase 2656 (D106). Which kind reads each, and what its value or rows must be,
            // is the validator's (FUARAN172, FUARAN218), not the schema's.
            "series2", str
            "stages", arrayOf str
            "funnelBase", ref "FunnelBase"
            "steps", arrayOf (ref "WaterfallStep")
            "moverThreshold", number
            "rowField", str
            "columnField", str
            "inertia", arrayOf number
            "onPointClick", closure ]

      "ChartInterval", record [ "low"; "high" ] [ "low", str; "high", str ]

      "ChartSeriesSpec",
      record
          [ "field" ]
          [ "field", str
            "label", ref "TextSource"
            "kind", ref "ChartSeriesKind"
            "axis", ref "ChartSeriesAxis"
            "stackGroup", str
            "interval", ref "ChartInterval"
            "role", ref "ChartSeriesRole"
            "factField", str ]

      // Phase 1490 (§4l) — the closed annotation union. `value` takes
      // `finiteNumber`, NOT the sentinel-widened `number` every other float slot
      // takes: §7's quoted `"NaN"` / `"Infinity"` sentinels are legal at a float
      // slot in general and are refused HERE, because a non-finite value names
      // no place on the value axis and would take the whole lowering's geometry
      // to NaN with it. The schema and the decoder therefore agree, which is the
      // property that makes a published schema worth having.
      "ChartAnnotation",
      union
          [ duCase "ReferenceLine" [ "value" ] [ "value", finiteNumber; "label", ref "TextSource" ]
            // Phase 1491 — the event marker. Its address is the separate
            // `ChartAnnotationX` union rather than two inline members, because
            // the range band addresses an x-axis band with a PAIR of exactly
            // these and a pair of an inline shape has nothing to be a pair of.
            duCase "EventMarker" [ "at" ] [ "at", ref "ChartAnnotationX"; "label", ref "TextSource" ]
            // Phase 1492 — the range band. Its address is a PAIR, and the pair's
            // own union carries the axis, so the schema never has to express
            // "these two members are typed by the value of that third one" —
            // a dependency Draft 2020-12 can only state as an `if`/`then`
            // ladder, and which this shape removes rather than encodes.
            duCase "RangeBand" [ "range" ] [ "range", ref "ChartAnnotationRange"; "label", ref "TextSource" ]
            // Phase 2654 — the reference line on a continuous x axis; finite on
            // the same rule as `ReferenceLine`'s value.
            duCase "ReferenceLineX" [ "value" ] [ "value", finiteNumber; "label", ref "TextSource" ] ]

      // Phase 1492 (§4l) — the range band's pair. Both `ValueRange` ends take
      // `finiteNumber` on `ReferenceLine`'s argument: §4l rule 3 has both enter
      // the value domain, so a sentinel would take `niceDomain` with it.
      //
      // WHAT THIS SCHEMA CANNOT SAY is that the pair is ORDERED — the decoder
      // refuses `from` after `to` and no Draft 2020-12 keyword compares two
      // sibling members. That is the `reject-daterange-unordered` limit, not a
      // new one, and it is why the reject vector for it joins
      // `schemaInexpressibleRejects`: the schema says LESS than the decoder,
      // which is honest, rather than something DIFFERENT, which is not.
      "ChartAnnotationRange",
      union
          [ duCase "ValueRange" [ "from"; "to" ] [ "from", finiteNumber; "to", finiteNumber ]
            duCase "XRange" [ "from"; "to" ] [ "from", ref "ChartAnnotationX"; "to", ref "ChartAnnotationX" ] ]

      // Phase 1491 (§4l) — the x address, in the two forms the axis already
      // distinguishes. The `iso` slot is a bare `type: string` here and NOT a
      // pattern: the decoder's refusal is calendar-aware (it rejects
      // `2026-02-30`), and a regex that admitted it would make the published
      // schema disagree with the decoder — which is exactly the property the
      // `finiteNumber` slot above exists to preserve. A schema that says LESS
      // than the decoder is honest; one that says something DIFFERENT is not.
      "ChartAnnotationX",
      union
          [ duCase "Category" [ "key" ] [ "key", str ]
            duCase "Date" [ "iso" ] [ "iso", str ] ]

      // Phase 2655 — the declared colour scale. Every bound is optional and takes
      // the sentinel-widened `number` the decoder reads: a non-finite bound is
      // read as absent by the lowering, so it names nothing wrong to refuse.
      "ChartScale",
      union
          [ duCase "Sequential" [] [ "min", number; "max", number ]
            duCase "Diverging" [] [ "midpoint", number; "min", number; "max", number ] ]

      // Phase 3127 (D91) — how a value axis is scaled. The threshold belongs to the
      // one case that reads it; whether it is one is the validator's (FUARAN212).
      "ChartYScale",
      union
          [ duCase "IncludeZero" [] []
            duCase "FitData" [] []
            duCase "Log10" [] []
            duCase "SymLog" [ "linearThreshold" ] [ "linearThreshold", number ]
            duCase "Temporal" [] []
            duCase "Instant" [] [] ]

      // Phase 3129 (D94) — one thing a reader may drag on a chart. What each needs beside
      // it is the validator's (FUARAN217).
      "ChartHandleMove",
      union
          [ duCase "ReferenceLine" [ "max"; "min"; "value" ] [ "max", number; "min", number; "value", number ]
            duCase "ReferenceLineX" [ "max"; "min"; "value" ] [ "max", number; "min", number; "value", number ]
            duCase "EventMarker" [ "at"; "max"; "min" ] [ "at", str; "max", str; "min", str ]
            duCase "Point" [ "max"; "min"; "series"; "x" ] [ "max", number; "min", number; "series", str; "x", str ] ]

      "ChartHandle",
      record
          [ "label"; "moves"; "stateKey" ]
          [ "label", ref "TextSource"
            "moves", ref "ChartHandleMove"
            "stateKey", str
            "step", number ]

      // Phase 3131 (D96) — one region of a map, its outline as rings of numbers.
      "ChartRegion",
      record
          [ "key"; "outline" ]
          [ "key", str
            "outline", arrayOf (arrayOf number)
            "label", ref "TextSource"
            "labelAt", ref "DrawPoint" ]

      // Phase 2656 (D106) — one step role declaration of a waterfall bridge.
      "WaterfallStep", record [ "key"; "kind" ] [ "key", str; "kind", ref "WaterfallStepKind" ]

      "MapMarker",
      record [ "label"; "latitude"; "longitude" ] [ "label", ref "TextSource"; "latitude", number; "longitude", number ]

      "MapSpec",
      record
          [ "centreLatitude"; "centreLongitude"; "source"; "zoom" ]
          [ "centreLatitude", number
            "centreLongitude", number
            "source", binding "list_MapMarker"
            "zoom", integer
            "onMarkerClick", closure ]

      "VisKind",
      union
          [ duCaseHoisted "DataGrid" "GridSpec"
            duCaseHoisted "Chart" "ChartSpec"
            duCaseHoisted "Map" "MapSpec" ]

      // ── Layout specs ──────────────────────────────────────────────────────
      // Phase 390 — the unified container. `layout` is a nested $type-DU
      // (Flex | Grid | Auto); `role` a string enum; `heading` optional.
      "BoxSpec",
      record
          [ "children"; "layout" ]
          [ "children", arrayOf (ref "Node")
            "heading", ref "TextSource"
            "layout", ref "BoxLayout"
            "role", enumDef [ "Group"; "Section"; "Main"; "Navigation"; "Aside"; "Header"; "Footer" ]
            // Phase 1473 — the print-break declarations. Out of `required`,
            // matching the decoder's omit-at-`false`: an absent flag is a
            // container that declares nothing about pagination.
            "keepTogether", boolean
            "breakBefore", boolean
            // Phase 3179 (D80) — optional container-scoped `--fuaran-*` CSS
            // custom-property overrides.
            "themeScope",
            JObj
                [ "type", JStr "object"
                  "propertyNames", JObj [ "pattern", JStr "^--fuaran-[a-z0-9-]+$" ]
                  "additionalProperties", str ]
            "keyBindings", arrayOf (ref "KeyBinding") ]

      "FlexLayout", record [ "direction" ] [ "direction", ref "Orientation"; "gap", integer; "wrap", boolean ]

      "GridTemplate", record [ "cols" ] [ "cols", integer; "gap", integer; "templateColumns", str ]

      // Phase 1082 — column-fill. `minimum: 1` is the schema's half of the
      // decoder's positive-column floor, so the two expressions of the contract
      // agree (the `srcSet` width precedent). No `templateColumns`: the case does
      // not carry one, and a schema that admitted it would describe a wire the
      // decoder refuses.
      "MasonryLayout", record [ "cols" ] [ "cols", JObj [ "type", JStr "integer"; "minimum", JInt 1 ]; "gap", integer ]

      "BoxLayout",
      union
          [ duCaseHoisted "Flex" "FlexLayout"
            duCaseHoisted "Grid" "GridTemplate"
            duCaseHoisted "Masonry" "MasonryLayout"
            duCase "Auto" [] [] ]

      "SplitPanelSpec",
      record
          [ "children"; "weight" ]
          [ "children", arrayOf (ref "Node")
            "weight", number
            // Phase 3342 (D119) — interactive resizable and collapsible SplitPanel fields.
            "weightStateKey",
            JObj
                [ "type", JStr "string"
                  "pattern", JStr "\\S"
                  "not", JObj [ "pattern", JStr "^host\\." ] ]
            "collapsedStateKey",
            JObj
                [ "type", JStr "string"
                  "pattern", JStr "\\S"
                  "not", JObj [ "pattern", JStr "^host\\." ] ]
            "minWeight", JObj [ "type", JStr "number"; "minimum", JRawNum "0.05"; "maximum", JRawNum "0.95" ]
            "maxWeight", JObj [ "type", JStr "number"; "minimum", JRawNum "0.05"; "maximum", JRawNum "0.95" ] ]

      "TabHeader", record [ "label" ] [ "label", ref "TextSource"; "icon", str; "disabled", binding "bool" ]

      "TabsSpec",
      record
          // 0.2.0 — `orientation` omitted-when-Horizontal.
          [ "children" ]
          [ "children", arrayOf (ref "Node")
            "orientation", ref "Orientation"
            // `activeIndex` (Phase 126) is carried; optional in the schema
            // because the IDL declares it `omitDefault (Binding.Static (Some 0))`
            // (Phase 1585) — absence IS the contract, so a `required` entry here
            // would refuse documents the estate's encoders now deliberately
            // write. `onSelect` / `onSelectTag` (Phase 426) are optional closures —
            // present as the sentinel when closure-authored, omitted for the
            // declarative (write-back) shape.
            "activeIndex", binding "int"
            "onSelect", closure
            "tabHeaders", arrayOf (ref "TabHeader")
            "tabTags", arrayOf str
            "activeTag", binding "str"
            "onSelectTag", closure ]

      "StepperSpec",
      record
          [ "children" ]
          [ "activeStep", binding "int"
            "children", arrayOf (ref "Node")
            // `onSelect` is now carried; optional in the schema to match the
            // decoder's tolerance of legacy wire that omits it (the closure
            // sentinel) — same treatment as Tabs `onSelect`.
            "onSelect", closure ]

      "SummaryListSpec", record [ "children" ] [ "children", arrayOf (ref "Node"); "heading", ref "TextSource" ]

      "DisclosureSpec",
      record
          // `onToggle` (Phase 426) is an optional closure — present as the
          // sentinel when closure-authored (previously never encoded), omitted
          // for the declarative (write-back) shape.
          [ "children"; "defaultOpen"; "heading"; "open" ]
          [ "children", arrayOf (ref "Node")
            "defaultOpen", boolean
            "heading", ref "TextSource"
            "open", binding "bool"
            "onToggle", closure ]

      "ModalSpec",
      record
          // `onDismiss` is optional since Phase 426 (the control write-back
          // default) — a declarative modal omits it and the renderer writes
          // `false` to a writable `open` slot on dismiss.
          //
          // Phase 1119 — `modality` omits at `Modal` and `anchor` is optional, so
          // neither joins the required set; a pre-1119 document validates against
          // this schema unchanged.
          [ "children"; "open" ]
          [ "children", arrayOf (ref "Node")
            "dismissable", boolean
            "onDismiss", ref "Action"
            "open", binding "bool"
            "heading", ref "TextSource"
            "modality", ref "ModalityKind"
            "anchor", str ]

      "ScrollAreaSpec",
      record
          [ "children"; "orientation" ]
          [ "children", arrayOf (ref "Node")
            "orientation", ref "ScrollOrientation"
            "maxHeight", integer
            "maxWidth", integer
            "followEnd", boolean ]

      "LayoutKind",
      union
          [ duCaseHoisted "Box" "BoxSpec"
            duCaseHoisted "SplitPanel" "SplitPanelSpec"
            duCaseHoisted "Tabs" "TabsSpec"
            duCaseHoisted "Stepper" "StepperSpec"
            duCaseHoisted "SummaryList" "SummaryListSpec"
            duCaseHoisted "Disclosure" "DisclosureSpec"
            duCaseHoisted "Modal" "ModalSpec"
            duCaseHoisted "ScrollArea" "ScrollAreaSpec" ]

      // ── Custom envelope (§3.2) ────────────────────────────────────────────
      "ContentHash",
      record [ "algorithm"; "hash"; "strictness" ] [ "algorithm", str; "hash", str; "strictness", ref "HashStrictness" ]

      // ── Parameterised-fragment surface (Phase 180) ────────────────────────
      "HoleValueSpace",
      union
          [ duCase "IntRange" [ "max"; "min" ] [ "max", integer; "min", integer ]
            duCase "FloatRange" [ "max"; "min" ] [ "max", number; "min", number ]
            duCase "StringLen" [ "maxLen"; "minLen" ] [ "maxLen", integer; "minLen", integer ]
            duCase "Enum" [ "choices" ] [ "choices", arrayOf str ]
            duCase "AnyString" [] [] ]

      // A self-describing boxed scalar — a value default or value argument.
      "Scalar",
      union
          [ duCase "Int" [ "value" ] [ "value", integer ]
            duCase "Float" [ "value" ] [ "value", number ]
            duCase "Bool" [ "value" ] [ "value", boolean ]
            duCase "Str" [ "value" ] [ "value", str ] ]

      "HoleDecl",
      union
          [ duCase "Value" [ "name"; "space" ] [ "name", str; "space", ref "HoleValueSpace"; "default", ref "Scalar" ]
            duCase "Slot" [ "name" ] [ "name", str; "kindConstraint", str ]
            duCase "Repeat" [ "countSpace"; "name" ] [ "countSpace", ref "HoleValueSpace"; "name", str ] ]

      "EffectClass",
      record
          [ "determinism"; "hostEffect" ]
          [ "determinism", enumDef [ "Deterministic"; "Clock"; "Random"; "Network" ]
            "hostEffect", enumDef [ "Pure"; "ReadsHost"; "WritesHost" ] ]

      // A bound argument at a FragmentRef — a value scalar (Int/Float/Bool/Str)
      // or a slot subtree. Also reused by `MountSpec.inputs` (§4o).
      "FragmentArg",
      union
          [ duCase "Int" [ "value" ] [ "value", integer ]
            duCase "Float" [ "value" ] [ "value", number ]
            duCase "Bool" [ "value" ] [ "value", boolean ]
            duCase "Str" [ "value" ] [ "value", str ]
            duCase "SlotArg" [ "tree" ] [ "tree", ref "Node" ] ]

      // The declared out-channel of a Mount (§4o.4). `direction` required;
      // `messageShape` optional (omitted at None per rule 4).
      "GuestChannel", record [ "direction" ] [ "direction", enumDef [ "OutOnly"; "TwoWay" ]; "messageShape", str ]

      // ── NodeKind (§3.2) ───────────────────────────────────────────────────
      // The four behavioural categories are flat on the wire: a node's `kind`
      // carries the primitive discriminator directly, so NodeKind is the union
      // of the four inner-kind $defs (each itself a $type-discriminated oneOf)
      // plus the structural primitives below. Every $type const across the four
      // inner kinds is globally unique (the historical "Grid" collision is gone:
      // since the Phase 390 Box merge, Grid is a BoxLayout mode and DataGrid is
      // the only grid-named kind), so exactly one branch matches any node.
      "NodeKind",
      union
          [ ref "LayoutKind"
            ref "DisplayKind"
            ref "InputKind"
            ref "VisKind"
            duCase
                "Custom"
                [ "componentId"; "moduleId"; "props" ]
                [ "componentId", str
                  "moduleId", str
                  "props", jsonValueMap
                  "contentHash", ref "ContentHash"
                  "exposedNodeIds", arrayOf str ]
            duCase "ErrorBoundary" [ "child"; "fallback" ] [ "child", ref "Node"; "fallback", ref "Node" ]
            // Binding-driven conditional child (Phase 392; selector widened by
            // Phase 768). The selector is `on` (any Binding) OR the compact
            // `stateKey` (the State form's canonical spelling) — exactly one is
            // required, expressed as an `anyOf` over the two `required` lists so
            // the both-absent reject fixture still fails the schema, keeping the
            // schema an honest mirror of the decoder's MISSING_FIELD.
            JObj
                [ "allOf",
                  JArr
                      [ duCase
                            "Switch"
                            [ "cases"; "default" ]
                            // Fuaran-UI Phase 1535 — a case selects on a literal
                            // `match` XOR a `when` predicate, and BOTH halves of
                            // that XOR are expressed here rather than one being
                            // left to the decoder: `anyOf` requires at least one
                            // (as the selector below already does), and `not` +
                            // `required` forbids the pair. Spelled that way and
                            // not as `oneOf` over two full case schemas, which
                            // would duplicate the property block and give it two
                            // places to drift.
                            [ "cases",
                              arrayOf (
                                  JObj
                                      [ "allOf",
                                        JArr
                                            [ record
                                                  [ "child" ]
                                                  [ "child", ref "Node"; "match", str; "when", binding "bool" ]
                                              JObj
                                                  [ "anyOf",
                                                    JArr
                                                        [ JObj [ "required", JArr [ JStr "match" ] ]
                                                          JObj [ "required", JArr [ JStr "when" ] ] ] ]
                                              JObj [ "not", JObj [ "required", JArr [ JStr "match"; JStr "when" ] ] ] ] ]
                              )
                              "default", ref "Node"
                              "stateKey", str
                              "on", binding "str"
                              // Phase 1122 — the timed-advance interval. The
                              // POSITIVE floor is expressed here as
                              // `minimum: 1` rather than left to the
                              // decoder alone, so the schema leg and the reject
                              // fixture agree: a `0` fails both, which is what
                              // keeps this file an honest mirror of the decoder
                              // rather than a looser second opinion.
                              "autoAdvanceMs", JObj [ "type", JStr "integer"; "minimum", JInt 1 ] ]
                        JObj
                            [ "anyOf",
                              JArr
                                  [ JObj [ "required", JArr [ JStr "stateKey" ] ]
                                    JObj [ "required", JArr [ JStr "on" ] ] ] ] ] ]
            duCase
                "FragmentDecl"
                [ "body"; "name" ]
                [ "body", ref "Node"
                  "name", str
                  "holes", arrayOf (ref "HoleDecl")
                  "effect", ref "EffectClass" ]
            duCase
                "FragmentRef"
                [ "name" ]
                [ "name", str
                  "args", JObj [ "type", JStr "object"; "additionalProperties", ref "FragmentArg" ] ]
            // Isolation/embedding boundary (§4o). `scopeId` + `channel` +
            // `capabilities` + the `onBubble` closure sentinel always present;
            // `inputs` (a FragmentArg map) additive.
            duCase
                "Mount"
                // `onBubble` leaves `required` (Phase 1568) — IDL-`opt`, decoder
                // `tryField`; a guest whose host declines its bubbles is legal.
                [ "capabilities"; "channel"; "scopeId" ]
                [ "capabilities", arrayOf str
                  "channel", ref "GuestChannel"
                  "onBubble", closure
                  "scopeId", str
                  "inputs", JObj [ "type", JStr "object"; "additionalProperties", ref "FragmentArg" ] ] ]

      // ── Node envelope (§3.1) ──────────────────────────────────────────────
      // StateBehaviour: all-optional (onError is the closure sentinel when
      // present). SemanticStyle: every field optional — tone/weight/emphasis
      // (Phase 460) join role/voice (Phase 147) and direction (Phase 1472) as
      // omitted-at-default.
      // Accessibility: all-optional.
      "StateBehaviour", record [] [ "onLoading", ref "Node"; "onEmpty", ref "Node"; "onError", closure ]

      "SemanticStyle",
      record
          []
          [ "appearance", ref "Appearance"
            "direction", ref "TextDirection"
            "emphasis", ref "Emphasis"
            "role", ref "StyleRole"
            "surface", ref "SurfaceRole"
            "tone", ref "ToneVariant"
            "voice", ref "FontVoice"
            "weight", ref "StyleWeight" ]

      // Phase 2291 — the `PatchStyle` payload: the same eight members, every one
      // optional, where ABSENCE means "leave this field as it is". A delta that
      // names no field is refused at decode (`WRONG_TYPE`), so the schema says
      // so too — `minProperties: 1`, which is what keeps the empty-patch reject
      // vector failing the schema leg as well as the decoder.
      "StyleDelta",
      (match
          record
              []
              [ "appearance", ref "Appearance"
                "direction", ref "TextDirection"
                "emphasis", ref "Emphasis"
                "role", ref "StyleRole"
                "surface", ref "SurfaceRole"
                "tone", ref "ToneVariant"
                "voice", ref "FontVoice"
                "weight", ref "StyleWeight" ]
       with
       | JObj fields -> JObj(fields @ [ "minProperties", JInt 1 ])
       | other -> other)

      "Accessibility",
      // Phase 959 — the trait's near-miss set, refused here as it is at decode.
      // Grouped by the slot each points at, in the decoder's declaration order,
      // so the two artefacts read as one table.
      forbidding
          [ "aria-label"
            "ariaLabel"
            "aria-labelledby"
            "ariaLabelledBy"
            "labelledby"
            "aria-describedby"
            "ariaDescribedBy"
            "describedby"
            "aria-role"
            "ariaRole"
            "aria-live"
            "ariaLive"
            "live"
            "liveregion"
            "aria-hidden"
            "ariaHidden" ]
      <| record
          []
          [ "label", binding "str"
            "labelledBy", str
            "describedBy", str
            "role", ref "AriaRole"
            "liveRegion", ref "LiveRegionKind"
            "hidden", binding "bool"
            // Phase 1812 — `speak`, the node's spoken rendering for a voice
            // surface: a `TextSource` like `tooltip`, optional, inert to every
            // visual renderer and never a source for `aria-label`.
            "speak", ref "TextSource" ]

      "Node",
      // `state` and `style` are optional on the flat wire — omitted when empty /
      // all-default, restored to their default on decode (WIRE_FORMAT §3.1).
      record
          [ "id"; "kind" ]
          [ "id", JObj [ "type", JStr "string"; "minLength", JInt 1 ]
            "kind", ref "NodeKind"
            "state", ref "StateBehaviour"
            "style", ref "SemanticStyle"
            "accessibility", ref "Accessibility"
            // Phase 1112 — the node-level tooltip trait, optional and omitted
            // when absent. `TextSource` rather than a bare string: the schema
            // describes the CANONICAL form the encoder produces, and the §16
            // bare-string shorthand the decoder also accepts is a lenient
            // profile this artefact deliberately does not widen to (the same
            // call every other `TextSource` slot already made).
            "tooltip", ref "TextSource"
            // Fuaran-UI Phase 1535 — the node-level visibility predicate,
            // optional and omitted when absent. A `Binding<bool>` like any
            // other; the RULE it carries (a resolved `false` removes the node,
            // an unresolved one renders it) is renderer semantics, which no
            // schema can state and \§3.1 does.
            "visible", binding "bool"
            // Phase 1812 — the author-declared `fallback`: a full `Node` a
            // reader BEHIND this node's kind renders in place of its labelled
            // placeholder (§3.1 / §15.3). Optional, omitted when absent, and a
            // self-reference on the node schema like `state.onEmpty` is.
            "fallback", ref "Node" ]

      // ── TreeOp (§3.4) ─────────────────────────────────────────────────────
      "TreeOp",
      union
          [ duCase "EditNode" [ "newKind"; "target" ] [ "newKind", ref "NodeKind"; "target", str ]
            duCase "UpdateProp" [ "path"; "target"; "value" ] [ "path", str; "target", str; "value", updatePropValue ]
            duCase
                "ReplaceBinding"
                [ "binding"; "slot"; "target" ]
                [ "binding", binding "json"; "slot", str; "target", str ]
            duCase "UpdateStyle" [ "style"; "target" ] [ "style", ref "SemanticStyle"; "target", str ]
            duCase "PatchStyle" [ "style"; "target" ] [ "style", ref "StyleDelta"; "target", str ]
            duCase "UpdateState" [ "state"; "target" ] [ "state", ref "StateBehaviour"; "target", str ]
            duCase
                "UpdateAccessibility"
                [ "accessibility"; "target" ]
                [ "accessibility", ref "Accessibility"; "target", str ]
            // `tooltip` is optional: its absence is the edit that clears the trait.
            duCase "UpdateTooltip" [ "target" ] [ "target", str; "tooltip", ref "TextSource" ]
            duCase "AppendText" [ "delta"; "target" ] [ "delta", str; "target", str ]
            // `position` / `newPosition` are the RETIRED positional slots (Phase
            // 681 removed them, Phase 687 closed the accept-and-ignore window).
            // Forbidden BY NAME for the same reason the `FormField` near misses
            // are: rule 2's tolerance of genuinely-unknown keys has to survive,
            // so `additionalProperties: false` is the wrong instrument. This is
            // the structural mirror of the decoders' `retiredPositionalField`
            // refusal — the schema and the hosts must agree, or a payload the
            // corpus calls a reject validates clean here.
            forbidding
                [ "position" ]
                (duCase "InsertChild" [ "child"; "parentId" ] [ "child", ref "Node"; "parentId", str ])
            duCase "RemoveNode" [ "target" ] [ "target", str ]
            forbidding
                [ "newPosition" ]
                (duCase "MoveNode" [ "newParentId"; "target" ] [ "newParentId", str; "target", str ])
            duCase "ReorderChildren" [ "newOrder"; "parentId" ] [ "newOrder", arrayOf str; "parentId", str ]
            duCase "ReplaceRoot" [ "node" ] [ "node", ref "Node" ]
            duCase "Batch" [ "ops" ] [ "ops", arrayOf (ref "TreeOp") ] ] ]

// ─── Public surface ───────────────────────────────────────────────────────

/// The canonical wire-format JSON Schema (Draft 2020-12) as a deterministic,
/// pretty-printed string. The top-level schema accepts either a `Node` or a
/// `TreeOp` (the two decode entry points); `$defs` exposes `Node` and `TreeOp`
/// directly for hosts that want to validate one shape specifically.
///
/// Generated, not hand-authored — re-derive and overwrite
/// `wire-format-fixtures/schema.json` whenever the contract changes (the
/// forward-coupling rule, WIRE_FORMAT.md §11). The stale-schema guard test
/// asserts byte-equality between this string and the committed artefact.
let wireFormatSchema: string =
    let root =
        JObj
            [ "$schema", JStr "https://json-schema.org/draft/2020-12/schema"
              "$id", JStr schemaId
              "title", JStr "Fuaran UI wire format (v1)"
              "description",
              JStr(
                  "Canonical JSON wire format for the Fuaran UI tree (Node) and tree edits (TreeOp), "
                  + "wire format v1. Generated from Fuaran.UI.Types via Fuaran.UI.Ops.SchemaGen; "
                  + "describes the output of CanonicalJson.encode* / the input JsonDecode.decode* accepts. "
                  + "See fuaran-dotnet/docs/WIRE_FORMAT.md."
              )
              "oneOf", JArr [ ref "Node"; ref "TreeOp" ]
              "$defs", JObj defs ]

    let sb = StringBuilder()
    writeJ sb 0 root
    sb.Append '\n' |> ignore
    sb.ToString()

// ─── Language vocabulary & subset schema projection ─────────────────────────
//
// Profile-agnostic introspection and schema narrowing over the definitions
// above. Holds no profile names, policy or document codec; downstream callers
// supply plain construct sets and metadata strings.

/// Structural requirement summary for one `NodeKind` on the wire.
type KindVocabulary =
    {
        /// Every wire member declared on this kind, excluding `$type`.
        AllFields: Set<string>
        /// Wire members unconditionally required on this kind, excluding `$type`.
        RequiredFields: Set<string>
        /// Disjunctive required groups (at least one member of each group must be admitted).
        AnyOfRequired: Set<string> list
    }

/// Structural inventory of the full language's wire constructs, derived from
/// `SchemaGen`'s own definitions and the compute codecs.
type LanguageVocabulary =
    {
        /// Optional node-envelope wire members (excluding structural `id` and `kind`).
        NodeFields: Set<string>
        /// Every `NodeKind` wire `$type` discriminator mapped to its wire field summary.
        Kinds: Map<string, KindVocabulary>
        /// Every `Binding` wire `$type` discriminator.
        Bindings: Set<string>
        /// `Binding` forms that evaluate a `Transform` pipeline over a data source.
        PipelineBindingForms: Set<string>
        /// `Binding` forms that evaluate a standalone scalar `ColExpr` with no row context.
        ScalarExprBindingForms: Set<string>
        /// `Binding` forms admissible directly in a `Transform.source` live-channel slot.
        LiveSourceBindingForms: Set<string>
        /// Every `DataSource` wire form (`"embedded"`, `"ref"`).
        DataSources: Set<string>
        /// Every `Transform` pipeline step wire `$type` discriminator.
        PipelineVerbs: Set<string>
        /// The subset of `PipelineVerbs` whose wire payload embeds `ColExpr`.
        ExprBearingVerbs: Set<string>
        /// Every `ColExpr` wire `$type` discriminator.
        ExprForms: Set<string>
        /// `ColExpr` forms that read a current row and are therefore inadmissible in scalar `Binding` expressions.
        RowScopedExprForms: Set<string>
    }

/// Category of a wire construct observed while inspecting a `Node` JSON value.
[<RequireQualifiedAccess>]
type WireConstructKind =
    | NodeKind
    | NodeField
    | KindField of kind: string
    | UnknownMember of holder: string
    | BindingForm
    | DataSourceForm
    | PipelineVerb
    | ExprForm

/// One wire construct observed in a `Node` JSON value, with its `$`-rooted path.
type WireConstruct =
    { Path: string
      Kind: WireConstructKind
      Name: string }

/// Narrowing parameters for emitting a closed, `Node`-rooted Draft 2020-12 JSON Schema
/// over an admitted subset of the wire vocabulary.
type SchemaSubset =
    { SchemaId: string
      Title: string
      Description: string
      NodeFields: Set<string>
      Kinds: Map<string, Set<string>>
      Bindings: Set<string>
      DataSources: Set<string>
      PipelineVerbs: Set<string>
      ExprForms: Set<string> }

/// Canonical wire form name of a `Fuaran.Core.DataSource`.
let dataSourceTag (ds: Fuaran.Core.DataSource) : string =
    match ds with
    | Fuaran.Core.DataSource.Embedded _ -> "embedded"
    | Fuaran.Core.DataSource.Ref _ -> "ref"

/// Canonical wire `$type` discriminator of a `Fuaran.Compute.Transform` step.
let transformVerbTag (step: Fuaran.Compute.Transform) : string =
    match step with
    | Fuaran.Compute.Filter _ -> "filter"
    | Fuaran.Compute.Project _ -> "project"
    | Fuaran.Compute.Derive _ -> "derive"
    | Fuaran.Compute.GroupBy _ -> "groupBy"
    | Fuaran.Compute.Join _ -> "join"
    | Fuaran.Compute.Window _ -> "window"
    | Fuaran.Compute.Pivot _ -> "pivot"
    | Fuaran.Compute.Unpivot _ -> "unpivot"
    | Fuaran.Compute.Sort _ -> "sort"
    | Fuaran.Compute.Distinct -> "distinct"
    | Fuaran.Compute.Limit _ -> "limit"
    | Fuaran.Compute.Union _ -> "union"
    | Fuaran.Compute.Intersect _ -> "intersect"
    | Fuaran.Compute.Except _ -> "except"
    | Fuaran.Compute.Define _ -> "define"
    | Fuaran.Compute.Fit _ -> "fit"
    | Fuaran.Compute.Predict _ -> "predict"
    | Fuaran.Compute.KMeans _ -> "kmeans"
    | Fuaran.Compute.Bootstrap _ -> "bootstrap"
    | Fuaran.Compute.Lttb _ -> "lttb"
    | Fuaran.Compute.EnvelopeBin _ -> "envelopeBin"

/// Canonical wire `$type` discriminator of a `Fuaran.Compute.ColExpr` node.
let colExprTag (expr: Fuaran.Compute.ColExpr) : string =
    match expr with
    | Fuaran.Compute.Col _ -> "col"
    | Fuaran.Compute.ColExpr.Lit _ -> "lit"
    | Fuaran.Compute.ColExpr.Param _ -> "param"
    | Fuaran.Compute.Binary _ -> "binary"
    | Fuaran.Compute.Not _ -> "not"
    | Fuaran.Compute.Coalesce _ -> "coalesce"
    | Fuaran.Compute.Case _ -> "case"
    | Fuaran.Compute.Cast _ -> "cast"
    | Fuaran.Compute.ApplyFn _ -> "apply"
    | Fuaran.Compute.InList _
    | Fuaran.Compute.InParam _ -> "in"
    | Fuaran.Compute.IsNull _ -> "isNull"
    | Fuaran.Compute.Now _ -> "now"
    | Fuaran.Compute.Quotient _ -> "quotient"
    | Fuaran.Compute.Rounded _ -> "rounded"
    | Fuaran.Compute.Convert _ -> "convert"
    | Fuaran.Compute.Arg _ -> "arg"
    | Fuaran.Compute.Call _ -> "invoke"
    | Fuaran.Compute.Interpolate _
    | Fuaran.Compute.InterpolateParam _
    | Fuaran.Compute.InterpolateBound _ -> "interpolate"

let private defsMap: Map<string, J> = Map.ofList defs

let private tryFindJField (key: string) (fields: (string * J) list) : J option =
    fields |> List.tryFind (fun (k, _) -> k = key) |> Option.map snd

let private isForbiddingNot (item: J) : bool =
    match item with
    | JObj [ "not", JObj [ "required", JArr [ JStr _ ] ] ] -> true
    | _ -> false

let private stripForbidding (j: J) : J =
    match j with
    | JObj fields when tryFindJField "properties" fields |> Option.isSome ->
        let cleaned =
            fields
            |> List.choose (fun (k, v) ->
                if k = "allOf" then
                    match v with
                    | JArr items ->
                        let kept = items |> List.filter (not << isForbiddingNot)

                        if List.isEmpty kept then None else Some(k, JArr kept)
                    | _ -> Some(k, v)
                else
                    Some(k, v))

        JObj cleaned
    | _ -> j

let private tryExtractDisc (j: J) : string option =
    match j with
    | JObj fields ->
        match tryFindJField "properties" fields with
        | Some(JObj props) ->
            match tryFindJField "$type" props with
            | Some(JObj [ "const", JStr disc ]) -> Some disc
            | _ -> None
        | _ -> None
    | _ -> None

let private tryExtractRefName (j: J) : string option =
    match j with
    | JObj [ "$ref", JStr s ] when s.StartsWith("#/$defs/", System.StringComparison.Ordinal) ->
        Some(s.Substring "#/$defs/".Length)
    | _ -> None

/// Inline `duCaseHoisted disc specDef` (`allOf [ duCase disc [] [], ref specDef ]`)
/// into a single flat object with `"$type": {"const": disc}` prepended to `specDef`'s
/// `properties` and `required`, so `additionalProperties: false` composes cleanly.
let private flattenHoistedBranch (lu: Map<string, J>) (branch: J) : J =
    match branch with
    | JObj [ "allOf", JArr [ head; tail ] ] ->
        match tryExtractDisc head, tryExtractRefName tail with
        | Some disc, Some specName ->
            match Map.tryFind specName lu with
            | Some specJ ->
                match stripForbidding specJ with
                | JObj specFields ->
                    let existingProps =
                        match tryFindJField "properties" specFields with
                        | Some(JObj ps) -> ps
                        | _ -> []

                    let existingReq =
                        match tryFindJField "required" specFields with
                        | Some(JArr rs) ->
                            rs
                            |> List.choose (function
                                | JStr s -> Some s
                                | _ -> None)
                        | _ -> []

                    let mergedProps =
                        ("$type", JObj [ "const", JStr disc ])
                        :: (existingProps |> List.filter (fun (k, _) -> k <> "$type"))

                    let mergedReq =
                        "$type" :: (existingReq |> List.filter (fun k -> k <> "$type")) |> List.map JStr

                    let others =
                        specFields
                        |> List.filter (fun (k, _) -> k <> "type" && k <> "properties" && k <> "required")

                    JObj(
                        [ "type", JStr "object"
                          "properties", JObj mergedProps
                          "required", JArr mergedReq ]
                        @ others
                    )
                | other -> other
            | None -> branch
        | _ -> branch
    | _ -> branch

/// Flatten all 45 `NodeKind` branches from `NodeKind` and its four category `$defs`.
let private allNormalizedKindBranches (lu: Map<string, J>) : (string * J) list =
    let rawBranches =
        match Map.tryFind "NodeKind" lu with
        | Some(JObj fields) ->
            match tryFindJField "oneOf" fields with
            | Some(JArr items) ->
                items
                |> List.collect (fun item ->
                    match tryExtractRefName item with
                    | Some catName ->
                        match Map.tryFind catName lu with
                        | Some(JObj catFields) ->
                            match tryFindJField "oneOf" catFields with
                            | Some(JArr subItems) -> subItems
                            | _ -> [ item ]
                        | _ -> [ item ]
                    | None -> [ item ])
            | _ -> []
        | _ -> []

    rawBranches
    |> List.choose (fun b ->
        let flat = flattenHoistedBranch lu b

        match flat with
        | JObj [ "allOf", JArr(head :: _) ] -> tryExtractDisc head |> Option.map (fun d -> d, flat)
        | _ -> tryExtractDisc flat |> Option.map (fun d -> d, flat))

let private summarizeKindBranch (branch: J) : KindVocabulary =
    let extractPropsAndReq (objFields: (string * J) list) =
        let allProps =
            match tryFindJField "properties" objFields with
            | Some(JObj ps) -> ps |> List.map fst |> List.filter ((<>) "$type") |> Set.ofList
            | _ -> Set.empty

        let reqProps =
            match tryFindJField "required" objFields with
            | Some(JArr rs) ->
                rs
                |> List.choose (function
                    | JStr s when s <> "$type" -> Some s
                    | _ -> None)
                |> Set.ofList
            | _ -> Set.empty

        let ifElseGroups =
            match tryFindJField "if" objFields, tryFindJField "else" objFields with
            | Some(JObj ifF), Some(JObj elseF) ->
                let ifKeys =
                    match tryFindJField "required" ifF with
                    | Some(JArr rs) ->
                        rs
                        |> List.choose (function
                            | JStr s -> Some s
                            | _ -> None)
                    | _ -> []

                let elseKeys =
                    match tryFindJField "required" elseF with
                    | Some(JArr rs) ->
                        rs
                        |> List.choose (function
                            | JStr s -> Some s
                            | _ -> None)
                    | _ -> []

                let unionKeys = Set.ofList (ifKeys @ elseKeys)
                if Set.isEmpty unionKeys then [] else [ unionKeys ]
            | _ -> []

        allProps, reqProps, ifElseGroups

    let extractAnyOfGroups (extras: J list) : Set<string> list =
        extras
        |> List.collect (function
            | JObj fields ->
                match tryFindJField "anyOf" fields with
                | Some(JArr arms) ->
                    let keys =
                        arms
                        |> List.collect (function
                            | JObj armF ->
                                match tryFindJField "required" armF with
                                | Some(JArr rs) ->
                                    rs
                                    |> List.choose (function
                                        | JStr s -> Some s
                                        | _ -> None)
                                | _ -> []
                            | _ -> [])
                        |> Set.ofList

                    if Set.isEmpty keys then [] else [ keys ]
                | _ -> []
            | _ -> [])

    match stripForbidding branch with
    | JObj [ "allOf", JArr(JObj headFields :: extras) ] ->
        let allP, reqP, ifG = extractPropsAndReq headFields
        let anyG = extractAnyOfGroups extras

        { AllFields = allP
          RequiredFields = reqP
          AnyOfRequired = ifG @ anyG }
    | JObj fields ->
        let allP, reqP, ifG = extractPropsAndReq fields

        { AllFields = allP
          RequiredFields = reqP
          AnyOfRequired = ifG }
    | _ ->
        { AllFields = Set.empty
          RequiredFields = Set.empty
          AnyOfRequired = [] }

let private extractUnionTags (defName: string) : Set<string> =
    match Map.tryFind defName defsMap with
    | Some(JObj fields) ->
        match tryFindJField "oneOf" fields with
        | Some(JArr branches) -> branches |> List.choose tryExtractDisc |> Set.ofList
        | _ -> Set.empty
    | _ -> Set.empty

let private allColExprForms: string list =
    [ "apply"
      "arg"
      "binary"
      "case"
      "cast"
      "coalesce"
      "col"
      "convert"
      "in"
      "interpolate"
      "invoke"
      "isNull"
      "lit"
      "not"
      "now"
      "param"
      "quotient"
      "rounded" ]

let private exprBearingPipelineVerbs: Set<string> =
    Set.ofList [ "filter"; "derive"; "define"; "fit"; "predict"; "kmeans" ]

/// The full language's wire construct inventory, derived from `SchemaGen`'s definitions.
let languageVocabulary: LanguageVocabulary =
    let nodeFields =
        match Map.tryFind "Node" defsMap with
        | Some(JObj fields) ->
            match tryFindJField "properties" fields with
            | Some(JObj ps) ->
                ps
                |> List.map fst
                |> List.filter (fun k -> k <> "id" && k <> "kind")
                |> Set.ofList
            | _ -> Set.empty
        | _ -> Set.empty

    let kinds =
        allNormalizedKindBranches defsMap
        |> List.map (fun (disc, b) -> disc, summarizeKindBranch b)
        |> Map.ofList

    { NodeFields = nodeFields
      Kinds = kinds
      Bindings = extractUnionTags "Binding_json"
      PipelineBindingForms = Set.singleton "Transform"
      ScalarExprBindingForms = Set.singleton "Expr"
      LiveSourceBindingForms = Set.ofList [ "Query"; "Selection"; "State" ]
      DataSources = Set.ofList [ "embedded"; "ref" ]
      PipelineVerbs = extractUnionTags "TransformStep"
      ExprBearingVerbs = exprBearingPipelineVerbs
      ExprForms = Set.ofList allColExprForms
      RowScopedExprForms = Set.singleton "col" }

// ─── Wire construct inspection over a `Node` JSON value ─────────────────────

let private wireUnionAllowedMembers: Map<string, Map<string, Set<string>>> =
    let fromSchemaUnion defName =
        match Map.tryFind defName defsMap with
        | Some(JObj fields) ->
            match tryFindJField "oneOf" fields with
            | Some(JArr branches) ->
                branches
                |> List.choose (fun b ->
                    let flat = flattenHoistedBranch defsMap b

                    let inner =
                        match stripForbidding flat with
                        | JObj [ "allOf", JArr(head :: _) ] -> head
                        | other -> other

                    match inner with
                    | JObj f ->
                        match tryExtractDisc inner, tryFindJField "properties" f with
                        | Some disc, Some(JObj ps) -> Some(disc, ps |> List.map fst |> Set.ofList)
                        | _ -> None
                    | _ -> None)
                |> Map.ofList
            | _ -> Map.empty
        | _ -> Map.empty

    let bindingAllowed = fromSchemaUnion "Binding_json"
    let actionAllowed = fromSchemaUnion "Action"

    WireShapes.unions
    |> Map.map (fun uName cases ->
        if
            uName = "Binding"
            || uName.StartsWith("Binding[", System.StringComparison.Ordinal)
        then
            bindingAllowed
        elif uName = "Action" then
            actionAllowed
        else
            cases |> Map.map (fun _ fields -> fields |> List.map fst |> Set.ofList))

let private wireRecordAllowedMembers: Map<string, Set<string>> =
    WireShapes.records
    |> Map.map (fun _ fields -> fields |> List.map fst |> Set.ofList)

let private transformEmbeddedSources (step: Fuaran.Compute.Transform) : (string * Fuaran.Core.DataSource) list =
    match step with
    | Fuaran.Compute.Join(src, _, _) -> [ "source", src ]
    | Fuaran.Compute.Union src -> [ "source", src ]
    | Fuaran.Compute.Intersect src -> [ "source", src ]
    | Fuaran.Compute.Except src -> [ "source", src ]
    | Fuaran.Compute.Predict spec ->
        match spec.Model with
        | Fuaran.Compute.PredictModel.Training src
        | Fuaran.Compute.PredictModel.Coefficients src -> [ "model.source", src ]
    | Fuaran.Compute.Filter _
    | Fuaran.Compute.Project _
    | Fuaran.Compute.Derive _
    | Fuaran.Compute.GroupBy _
    | Fuaran.Compute.Window _
    | Fuaran.Compute.Pivot _
    | Fuaran.Compute.Unpivot _
    | Fuaran.Compute.Sort _
    | Fuaran.Compute.Distinct
    | Fuaran.Compute.Limit _
    | Fuaran.Compute.Define _
    | Fuaran.Compute.Fit _
    | Fuaran.Compute.KMeans _
    | Fuaran.Compute.Bootstrap _
    | Fuaran.Compute.Lttb _
    | Fuaran.Compute.EnvelopeBin _ -> []

let private fitEmbeddedExprs (prefix: string) (spec: Fuaran.Compute.FitSpec) : (string * Fuaran.Compute.ColExpr) list =
    let preds =
        spec.Predictors
        |> List.mapi (fun i (_, e) -> sprintf "%spredictors[%d].expr" prefix i, e)

    let off =
        match spec.Offset with
        | Some e -> [ prefix + "offset", e ]
        | None -> []

    preds @ off

let private transformEmbeddedExprs (step: Fuaran.Compute.Transform) : (string * Fuaran.Compute.ColExpr) list =
    match step with
    | Fuaran.Compute.Filter pred -> [ "pred", pred ]
    | Fuaran.Compute.Derive(_, expr) -> [ "expr", expr ]
    | Fuaran.Compute.Define fd -> [ "body", fd.Body ]
    | Fuaran.Compute.Fit spec -> fitEmbeddedExprs "" spec
    | Fuaran.Compute.Predict spec -> fitEmbeddedExprs "fit." spec.Fit
    | Fuaran.Compute.KMeans spec -> spec.Features |> List.mapi (fun i (_, e) -> sprintf "features[%d].expr" i, e)
    | Fuaran.Compute.Project _
    | Fuaran.Compute.GroupBy _
    | Fuaran.Compute.Join _
    | Fuaran.Compute.Window _
    | Fuaran.Compute.Pivot _
    | Fuaran.Compute.Unpivot _
    | Fuaran.Compute.Sort _
    | Fuaran.Compute.Distinct
    | Fuaran.Compute.Limit _
    | Fuaran.Compute.Union _
    | Fuaran.Compute.Intersect _
    | Fuaran.Compute.Except _
    | Fuaran.Compute.Bootstrap _
    | Fuaran.Compute.Lttb _
    | Fuaran.Compute.EnvelopeBin _ -> []

let private colExprChildren (expr: Fuaran.Compute.ColExpr) : Fuaran.Compute.ColExpr list =
    match expr with
    | Fuaran.Compute.Col _
    | Fuaran.Compute.ColExpr.Lit _
    | Fuaran.Compute.ColExpr.Param _
    | Fuaran.Compute.Now _
    | Fuaran.Compute.Arg _ -> []
    | Fuaran.Compute.Binary(_, l, r) -> [ l; r ]
    | Fuaran.Compute.Not x
    | Fuaran.Compute.Cast(_, x)
    | Fuaran.Compute.Convert(x, _)
    | Fuaran.Compute.Interpolate(x, _, _, _)
    | Fuaran.Compute.InterpolateParam(x, _, _, _)
    | Fuaran.Compute.InterpolateBound(x, _, _, _, _)
    | Fuaran.Compute.IsNull x
    | Fuaran.Compute.InParam(x, _)
    | Fuaran.Compute.Rounded(x, _) -> [ x ]
    | Fuaran.Compute.Quotient(a, b, _) -> [ a; b ]
    | Fuaran.Compute.Coalesce xs
    | Fuaran.Compute.ApplyFn(_, xs)
    | Fuaran.Compute.Call(_, xs) -> xs
    | Fuaran.Compute.Case(cases, elseExpr) -> (cases |> List.collect (fun (w, t) -> [ w; t ])) @ [ elseExpr ]
    | Fuaran.Compute.InList(x, items) -> x :: items

/// Enumerate every wire construct present in a parsed `Node` JSON value, in walk order.
let collectNodeConstructs (nodeJVal: Fuaran.Core.JVal) : WireConstruct list =
    let acc = ResizeArray<WireConstruct>()

    let emit path kind name =
        acc.Add(
            { Path = path
              Kind = kind
              Name = name }
        )

    let rec walkColExpr (path: string) (expr: Fuaran.Compute.ColExpr) =
        emit path WireConstructKind.ExprForm (colExprTag expr)
        colExprChildren expr |> List.iter (walkColExpr path)

    let rec walkParams (path: string) (v: Fuaran.Core.JVal) =
        match v with
        | Fuaran.Core.JArr items ->
            items
            |> List.iteri (fun i item ->
                let pPath = sprintf "%s[%d]" path i
                walkShape pPath (WireShapes.Shape.Record "TransformParam") item)
        | Fuaran.Core.JObj entries ->
            // Lenient §3.6 map shorthand `{ "<name>": <Binding> }`.
            for (k, bVal) in entries do
                walkBinding (path + "." + k) bVal
        | _ -> ()

    and walkTransformSource (path: string) (srcVal: Fuaran.Core.JVal) =
        match srcVal with
        | Fuaran.Core.JObj fields ->
            let tryField key =
                fields |> List.tryFind (fun (k, _) -> k = key) |> Option.map snd

            match tryField "$type" with
            | Some(Fuaran.Core.JStr(("State" | "Selection" | "Query") as _liveTag)) ->
                walkBinding path srcVal

                match tryField "defaultValue" with
                | Some(Fuaran.Core.JArr(_ :: _))
                | Some(Fuaran.Core.JObj _) -> emit (path + ".defaultValue") WireConstructKind.DataSourceForm "embedded"
                | _ -> ()
            | Some(Fuaran.Core.JStr _) ->
                // Any other `$type` wrapper (such as lenient `Static`) normalises to embedded data.
                emit path WireConstructKind.DataSourceForm "embedded"
            | _ ->
                if tryField "ref" |> Option.isSome then
                    emit path WireConstructKind.DataSourceForm "ref"

                    for (k, _) in fields do
                        if k <> "ref" && k <> "schema" then
                            emit (path + "." + k) (WireConstructKind.UnknownMember "DataSource") k
                else
                    emit path WireConstructKind.DataSourceForm "embedded"
        | _ ->
            // Lenient row-major array `[{...}]` normalises to embedded data.
            emit path WireConstructKind.DataSourceForm "embedded"

    and walkBinding (path: string) (v: Fuaran.Core.JVal) =
        match v with
        | Fuaran.Core.JObj fields ->
            let tryField key =
                fields |> List.tryFind (fun (k, _) -> k = key) |> Option.map snd

            match tryField "$type" with
            | Some(Fuaran.Core.JStr bTag) ->
                emit (path + ".$type") WireConstructKind.BindingForm bTag

                match Map.tryFind "Binding" wireUnionAllowedMembers |> Option.bind (Map.tryFind bTag) with
                | Some allowed ->
                    for (k, _) in fields do
                        if not (Set.contains k allowed) then
                            emit (path + "." + k) (WireConstructKind.UnknownMember("Binding." + bTag)) k
                | None -> ()

                if bTag = "Transform" then
                    match tryField "source" with
                    | Some srcVal -> walkTransformSource (path + ".source") srcVal
                    | None -> ()

                    match tryField "pipeline" with
                    | Some pipeVal ->
                        match Fuaran.Compute.DataFrameCodec.decodePipelineJson pipeVal with
                        | Ok steps ->
                            steps
                            |> List.iteri (fun i step ->
                                let stepPath = sprintf "%s.pipeline[%d]" path i
                                emit (stepPath + ".$type") WireConstructKind.PipelineVerb (transformVerbTag step)

                                for (slot, ds) in transformEmbeddedSources step do
                                    emit (stepPath + "." + slot) WireConstructKind.DataSourceForm (dataSourceTag ds)

                                for (slot, expr) in transformEmbeddedExprs step do
                                    walkColExpr (stepPath + "." + slot) expr)
                        | Error _ -> ()
                    | None -> ()

                    match tryField "params" with
                    | Some psVal -> walkParams (path + ".params") psVal
                    | None -> ()
                elif bTag = "Expr" then
                    match tryField "expr" with
                    | Some exprVal ->
                        match Fuaran.Compute.DataFrameCodec.decodeExpr exprVal with
                        | Ok expr -> walkColExpr (path + ".expr") expr
                        | Error _ -> ()
                    | None -> ()

                    match tryField "params" with
                    | Some psVal -> walkParams (path + ".params") psVal
                    | None -> ()
                else
                    match Map.tryFind "Binding" WireShapes.unions |> Option.bind (Map.tryFind bTag) with
                    | Some shapeFields ->
                        let shapeMap = Map.ofList shapeFields

                        for (k, fv) in fields do
                            if k <> "$type" then
                                match Map.tryFind k shapeMap with
                                | Some sh -> walkShape (path + "." + k) sh fv
                                | None -> ()
                    | None -> ()
            | _ ->
                // A `$type`-less object at a pair-binding slot is a static literal pair.
                emit path WireConstructKind.BindingForm "Static"
        | _ ->
            // A non-object (such as a two-element array at a pair-binding slot) is a static literal.
            emit path WireConstructKind.BindingForm "Static"

    and walkTextSource (path: string) (v: Fuaran.Core.JVal) =
        match v with
        | Fuaran.Core.JStr _ -> ()
        | Fuaran.Core.JObj fields ->
            let tryField key =
                fields |> List.tryFind (fun (k, _) -> k = key) |> Option.map snd

            match tryField "$type" with
            | Some(Fuaran.Core.JStr "Literal") ->
                for (k, _) in fields do
                    if k <> "$type" && k <> "text" then
                        emit (path + "." + k) (WireConstructKind.UnknownMember "TextSource.Literal") k
            | Some(Fuaran.Core.JStr "Bound") ->
                for (k, fv) in fields do
                    if k = "binding" then
                        walkBinding (path + ".binding") fv
                    elif k <> "$type" then
                        emit (path + "." + k) (WireConstructKind.UnknownMember "TextSource.Bound") k
            | Some(Fuaran.Core.JStr "I18n") ->
                emit (path + ".$type") WireConstructKind.BindingForm "I18n"

                for (k, fv) in fields do
                    if k = "args" then
                        match fv with
                        | Fuaran.Core.JObj argEntries ->
                            for (ak, av) in argEntries do
                                match av with
                                | Fuaran.Core.JObj af when af |> List.exists (fun (fk, _) -> fk = "$type") ->
                                    walkBinding (path + ".args." + ak) av
                                | _ -> ()
                        | _ -> ()
                    elif k <> "$type" && k <> "key" then
                        emit (path + "." + k) (WireConstructKind.UnknownMember "TextSource.I18n") k
            | _ -> ()
        | _ -> ()

    and walkShape (path: string) (shape: WireShapes.Shape) (v: Fuaran.Core.JVal) =
        match shape with
        | WireShapes.Shape.Leaf -> ()
        | WireShapes.Shape.Op -> ()
        | WireShapes.Shape.List inner ->
            match v with
            | Fuaran.Core.JArr items ->
                items
                |> List.iteri (fun i item -> walkShape (sprintf "%s[%d]" path i) inner item)
            | _ -> ()
        | WireShapes.Shape.Map inner ->
            match v with
            | Fuaran.Core.JObj entries ->
                for (k, ev) in entries do
                    walkShape (path + "." + k) inner ev
            | _ -> ()
        | WireShapes.Shape.Node ->
            match v with
            | Fuaran.Core.JObj fields ->
                let shapeMap = Map.ofList WireShapes.node

                for (k, fv) in fields do
                    if k = "id" then
                        ()
                    elif k = "kind" then
                        walkShape (path + ".kind") WireShapes.Shape.Kind fv
                    elif Set.contains k languageVocabulary.NodeFields then
                        emit (path + "." + k) WireConstructKind.NodeField k

                        match Map.tryFind k shapeMap with
                        | Some sh -> walkShape (path + "." + k) sh fv
                        | None -> ()
                    else
                        emit (path + "." + k) (WireConstructKind.UnknownMember "Node") k
            | _ -> ()
        | WireShapes.Shape.Kind ->
            match v with
            | Fuaran.Core.JObj fields ->
                let tryField key =
                    fields |> List.tryFind (fun (k, _) -> k = key) |> Option.map snd

                match tryField "$type" with
                | Some(Fuaran.Core.JStr kindTag) ->
                    emit (path + ".$type") WireConstructKind.NodeKind kindTag

                    let allowedFields =
                        match Map.tryFind kindTag languageVocabulary.Kinds with
                        | Some kv -> kv.AllFields
                        | None -> Set.empty

                    let shapeMap =
                        Map.tryFind kindTag WireShapes.kinds |> Option.defaultValue [] |> Map.ofList

                    for (k, fv) in fields do
                        if k <> "$type" then
                            if Set.contains k allowedFields then
                                emit (path + "." + k) (WireConstructKind.KindField kindTag) k

                                match Map.tryFind k shapeMap with
                                | Some sh -> walkShape (path + "." + k) sh fv
                                | None -> ()
                            else
                                emit (path + "." + k) (WireConstructKind.UnknownMember kindTag) k
                | _ -> ()
            | _ -> ()
        | WireShapes.Shape.Record recName ->
            match v with
            | Fuaran.Core.JObj fields ->
                let allowed =
                    Map.tryFind recName wireRecordAllowedMembers |> Option.defaultValue Set.empty

                let shapeMap =
                    Map.tryFind recName WireShapes.records |> Option.defaultValue [] |> Map.ofList

                for (k, fv) in fields do
                    if Set.contains k allowed then
                        match Map.tryFind k shapeMap with
                        | Some sh -> walkShape (path + "." + k) sh fv
                        | None -> ()
                    else
                        emit (path + "." + k) (WireConstructKind.UnknownMember recName) k
            | _ -> ()
        | WireShapes.Shape.Union uName ->
            if uName = "TextSource" then
                walkTextSource path v
            elif
                uName = "Binding"
                || uName.StartsWith("Binding[", System.StringComparison.Ordinal)
            then
                walkBinding path v
            else
                match v with
                | Fuaran.Core.JObj fields ->
                    let tryField key =
                        fields |> List.tryFind (fun (k, _) -> k = key) |> Option.map snd

                    match tryField "$type" with
                    | Some(Fuaran.Core.JStr cTag) ->
                        let allowed =
                            Map.tryFind uName wireUnionAllowedMembers
                            |> Option.bind (Map.tryFind cTag)
                            |> Option.defaultValue Set.empty

                        let shapeMap =
                            Map.tryFind uName WireShapes.unions
                            |> Option.bind (Map.tryFind cTag)
                            |> Option.defaultValue []
                            |> Map.ofList

                        for (k, fv) in fields do
                            if k <> "$type" then
                                if Set.contains k allowed then
                                    if
                                        uName = "FormFieldKind"
                                        && (cTag = "Range" || cTag = "DateTimeRange")
                                        && k = "value"
                                    then
                                        walkBinding (path + ".value") fv
                                    else
                                        match Map.tryFind k shapeMap with
                                        | Some sh -> walkShape (path + "." + k) sh fv
                                        | None -> ()
                                else
                                    emit (path + "." + k) (WireConstructKind.UnknownMember(uName + "." + cTag)) k
                    | _ -> ()
                | _ -> ()

    walkShape "$" WireShapes.Shape.Node nodeJVal
    List.ofSeq acc

// ─── Subset schema emitter ──────────────────────────────────────────────────

let private buildColExprDef (selfRefName: string) (admittedForms: Set<string>) : J =
    let exprRef = ref selfRefName

    let branches =
        [ if Set.contains "col" admittedForms then
              yield duCase "col" [ "name" ] [ "name", str ]
          if Set.contains "lit" admittedForms then
              yield duCase "lit" [ "cell" ] [ "cell", ref "ColCell" ]
          if Set.contains "param" admittedForms then
              yield duCase "param" [ "name" ] [ "name", str ]
          if Set.contains "binary" admittedForms then
              yield
                  duCase "binary" [ "left"; "op"; "right" ] [ "left", exprRef; "op", ref "BinaryOp"; "right", exprRef ]
          if Set.contains "not" admittedForms then
              yield duCase "not" [ "expr" ] [ "expr", exprRef ]
          if Set.contains "coalesce" admittedForms then
              yield duCase "coalesce" [ "exprs" ] [ "exprs", arrayOf exprRef ]
          if Set.contains "case" admittedForms then
              yield
                  duCase
                      "case"
                      [ "cases"; "else" ]
                      [ "cases", arrayOf (record [ "then"; "when" ] [ "then", exprRef; "when", exprRef ])
                        "else", exprRef ]
          if Set.contains "cast" admittedForms then
              yield duCase "cast" [ "expr"; "type" ] [ "expr", exprRef; "type", ref "ColumnType" ]
          if Set.contains "apply" admittedForms then
              yield duCase "apply" [ "args"; "fn" ] [ "args", arrayOf exprRef; "fn", ref "ScalarFn" ]
          if Set.contains "in" admittedForms then
              yield duCase "in" [ "expr"; "items" ] [ "expr", exprRef; "items", arrayOf exprRef ]
              yield duCase "in" [ "expr"; "param" ] [ "expr", exprRef; "param", str ]
          if Set.contains "isNull" admittedForms then
              yield duCase "isNull" [ "expr" ] [ "expr", exprRef ]
          if Set.contains "now" admittedForms then
              yield duCase "now" [ "grain" ] [ "grain", enumDef [ "date"; "timestamp" ] ]
          if Set.contains "quotient" admittedForms then
              yield
                  duCase
                      "quotient"
                      [ "dividend"; "divisor"; "rounding" ]
                      [ "dividend", exprRef; "divisor", exprRef; "rounding", ref "RoundingPolicy" ]
          if Set.contains "rounded" admittedForms then
              yield duCase "rounded" [ "expr"; "rounding" ] [ "expr", exprRef; "rounding", ref "RoundingPolicy" ]
          if Set.contains "convert" admittedForms then
              yield duCase "convert" [ "expr"; "unit" ] [ "expr", exprRef; "unit", str ]
          if Set.contains "arg" admittedForms then
              yield duCase "arg" [ "name" ] [ "name", str ]
          if Set.contains "invoke" admittedForms then
              yield duCase "invoke" [ "args"; "name" ] [ "args", arrayOf exprRef; "name", str ]
          if Set.contains "interpolate" admittedForms then
              yield
                  duCase
                      "interpolate"
                      [ "expr"; "kind"; "knots"; "outside" ]
                      [ "expr", exprRef
                        "kind", ref "CurveMethod"
                        "knots", arrayOf (pairArray number)
                        "outside", enumDef [ "clamp"; "null" ] ]

              yield
                  duCase
                      "interpolate"
                      [ "expr"; "kind"; "outside"; "param" ]
                      [ "expr", exprRef
                        "kind", ref "CurveMethod"
                        "outside", enumDef [ "clamp"; "null" ]
                        "param", str
                        "value", arrayOf (ref "ColCell") ] ]

    match branches with
    | [] -> JObj [ "not", JBool true ]
    | [ single ] -> single
    | many -> union many

let private computeAuxDefs: (string * J) list =
    [ "ColumnType",
      enumDef
          [ "int"
            "float"
            "bool"
            "string"
            "date"
            "timestamp"
            "timestamp_ms"
            "timestamp_us"
            "timestamp_ns"
            "decimal" ]
      "BinaryOp",
      enumDef
          [ "add"
            "sub"
            "mul"
            "div"
            "mod"
            "eq"
            "ne"
            "lt"
            "le"
            "gt"
            "ge"
            "and"
            "or"
            "contains"
            "startsWith"
            "endsWith" ]
      "ScalarFn",
      enumDef
          [ "abs"
            "round"
            "floor"
            "ceil"
            "length"
            "lower"
            "upper"
            "substr"
            "datePart"
            "concat"
            "trim"
            "replace"
            "dateDiffDays"
            "sqrt"
            "least"
            "greatest"
            "indexOf"
            "pow"
            "exp"
            "ln"
            "log10"
            "dateTrunc" ]
      "ColCell",
      union
          [ duCase "Null" [] []
            duCase "Int" [ "value" ] [ "value", integer ]
            duCase "Float" [ "value" ] [ "value", number ]
            duCase "Bool" [ "value" ] [ "value", boolean ]
            duCase "Str" [ "value" ] [ "value", str ]
            duCase "Date" [ "value" ] [ "value", str ]
            duCase "Timestamp" [ "value" ] [ "value", str ]
            duCase "Decimal" [ "value" ] [ "value", str ] ]
      "RoundingPolicy",
      record
          [ "mode"; "scale" ]
          [ "mode", enumDef [ "half-even"; "half-up"; "half-down"; "up"; "down"; "ceiling"; "floor" ]
            "scale", paramSlot integer ]
      "DataSourceSchemaField",
      record
          [ "name"; "type" ]
          [ "description", str
            "name", JObj [ "type", JStr "string"; "minLength", JInt 1 ]
            "source", str
            "type", ref "ColumnType"
            "unit", str ] ]

/// Recursively inline `duCaseHoisted` inside unions (such as `BoxLayout`) and close
/// every property-bearing object with `"additionalProperties": false`.
let rec private closeAndNormalize (lu: Map<string, J>) (j: J) : J =
    let flattened = flattenHoistedBranch lu j

    match stripForbidding flattened with
    | JObj fields ->
        let mappedFields = fields |> List.map (fun (k, v) -> k, closeAndNormalize lu v)
        let hasObjectType = tryFindJField "type" mappedFields = Some(JStr "object")
        let hasProps = tryFindJField "properties" mappedFields |> Option.isSome
        let hasAddProps = tryFindJField "additionalProperties" mappedFields |> Option.isSome

        if hasObjectType && hasProps && not hasAddProps then
            JObj(mappedFields @ [ "additionalProperties", JBool false ])
        else
            JObj mappedFields
    | JArr items -> JArr(items |> List.map (closeAndNormalize lu))
    | other -> other

let private filterRecordFields (keepKey: string -> bool) (objFields: (string * J) list) : (string * J) list =
    let filteredProps =
        match tryFindJField "properties" objFields with
        | Some(JObj ps) -> ps |> List.filter (fun (k, _) -> keepKey k)
        | _ -> []

    let filteredReq =
        match tryFindJField "required" objFields with
        | Some(JArr rs) ->
            rs
            |> List.choose (function
                | JStr s when keepKey s -> Some s
                | _ -> None)
        | _ -> []

    // Adjust `SelectSpec`-style `if`/`else` when `multiple` or `value` was pruned.
    let hasIfElse =
        tryFindJField "if" objFields |> Option.isSome
        && tryFindJField "else" objFields |> Option.isSome

    let extraReq, keepIfElse, forceMultipleTrue =
        if not hasIfElse then
            [], false, false
        elif not (keepKey "multiple") then
            (if keepKey "value" then [ "value" ] else []), false, false
        elif not (keepKey "value") then
            [ "multiple" ], false, true
        else
            [], true, false

    let finalProps =
        if forceMultipleTrue then
            filteredProps
            |> List.map (fun (k, v) ->
                if k = "multiple" then
                    k, JObj [ "const", JBool true ]
                else
                    k, v)
        else
            filteredProps

    let finalReq = (filteredReq @ extraReq) |> List.distinct |> List.map JStr

    let rest =
        objFields
        |> List.choose (fun (k, v) ->
            if
                k = "type"
                || k = "properties"
                || k = "required"
                || (not keepIfElse && (k = "if" || k = "else"))
            then
                None
            elif k = "dependentRequired" then
                match v with
                | JObj deps ->
                    let keptDeps =
                        deps
                        |> List.choose (fun (dk, dv) ->
                            if not (keepKey dk) then
                                None
                            else
                                match dv with
                                | JArr reqs ->
                                    let keptReqs =
                                        reqs
                                        |> List.choose (function
                                            | JStr s when keepKey s -> Some(JStr s)
                                            | _ -> None)

                                    if List.isEmpty keptReqs then
                                        None
                                    else
                                        Some(dk, JArr keptReqs)
                                | _ -> None)

                    if List.isEmpty keptDeps then
                        None
                    else
                        Some(k, JObj keptDeps)
                | _ -> None
            else
                Some(k, v))

    [ "type", JStr "object"; "properties", JObj finalProps ]
    @ (if List.isEmpty finalReq then
           []
       else
           [ "required", JArr finalReq ])
    @ rest

let private filterKindBranch (admittedFields: Set<string>) (branch: J) : J =
    let keepKey k =
        k = "$type" || Set.contains k admittedFields

    match stripForbidding branch with
    | JObj [ "allOf", JArr(JObj headFields :: extras) ] ->
        let baseFields = filterRecordFields keepKey headFields

        let narrowedExtras =
            extras
            |> List.choose (function
                | JObj f ->
                    match tryFindJField "anyOf" f with
                    | Some(JArr arms) ->
                        let keptArms =
                            arms
                            |> List.filter (function
                                | JObj armF ->
                                    match tryFindJField "required" armF with
                                    | Some(JArr rs) ->
                                        rs
                                        |> List.forall (function
                                            | JStr s -> keepKey s
                                            | _ -> false)
                                    | _ -> true
                                | _ -> true)

                        Some(Choice1Of2 keptArms)
                    | _ -> Some(Choice2Of2(JObj f))
                | other -> Some(Choice2Of2 other))

        let mutable promotedReq: string list = []
        let mutable keptAllOfExtras: J list = []

        for item in narrowedExtras do
            match item with
            | Choice1Of2 [ JObj armF ] ->
                match tryFindJField "required" armF with
                | Some(JArr rs) ->
                    for r in rs do
                        match r with
                        | JStr s -> promotedReq <- promotedReq @ [ s ]
                        | _ -> ()
                | _ -> ()
            | Choice1Of2 arms when not (List.isEmpty arms) ->
                keptAllOfExtras <- keptAllOfExtras @ [ JObj [ "anyOf", JArr arms ] ]
            | Choice1Of2 _ -> ()
            | Choice2Of2 e -> keptAllOfExtras <- keptAllOfExtras @ [ e ]

        let mergedHead =
            if List.isEmpty promotedReq then
                JObj baseFields
            else
                let existingReq =
                    match tryFindJField "required" baseFields with
                    | Some(JArr rs) ->
                        rs
                        |> List.choose (function
                            | JStr s -> Some s
                            | _ -> None)
                    | _ -> []

                let newReq = (existingReq @ promotedReq) |> List.distinct |> List.map JStr

                JObj(
                    (baseFields |> List.filter (fun (k, _) -> k <> "required"))
                    @ [ "required", JArr newReq ]
                )

        if List.isEmpty keptAllOfExtras then
            mergedHead
        else
            JObj [ "allOf", JArr(mergedHead :: keptAllOfExtras) ]
    | JObj fields -> JObj(filterRecordFields keepKey fields)
    | other -> other

let private rewriteTransformStep (stepBranch: J) : J =
    let replaceProp (propName: string) (newSchema: J) (fields: (string * J) list) =
        fields
        |> List.map (fun (k, v) ->
            if k = "properties" then
                match v with
                | JObj ps -> k, JObj(ps |> List.map (fun (pk, pv) -> if pk = propName then pk, newSchema else pk, pv))
                | _ -> k, v
            else
                k, v)

    match tryExtractDisc stepBranch, stepBranch with
    | Some "filter", JObj fields -> JObj(replaceProp "pred" (ref "ColExpr") fields)
    | Some "derive", JObj fields -> JObj(replaceProp "expr" (ref "ColExpr") fields)
    | Some("join" | "union" | "intersect" | "except"), JObj fields ->
        JObj(replaceProp "source" (ref "DataSource") fields)
    | Some "limit", JObj fields ->
        JObj(
            fields
            |> replaceProp "n" (paramSlot integer)
            |> replaceProp "offset" (paramSlot integer)
        )
    | Some "define", JObj fields ->
        let paramSchema =
            arrayOf (
                record
                    [ "name" ]
                    [ "default", JObj [ "anyOf", JArr [ ref "ColCell"; record [ "$param" ] [ "$param", str ] ] ]
                      "name", str ]
            )

        JObj(fields |> replaceProp "body" (ref "ColExpr") |> replaceProp "params" paramSchema)
    | Some "fit", JObj fields ->
        let predictorsSchema =
            arrayOf (record [ "expr"; "name" ] [ "expr", ref "ColExpr"; "name", str ])

        JObj(
            fields
            |> replaceProp "predictors" predictorsSchema
            |> replaceProp "offset" (ref "ColExpr")
        )
    | Some "predict", JObj fields ->
        let modelSchema =
            record [ "from"; "source" ] [ "from", enumDef [ "training"; "coefficients" ]; "source", ref "DataSource" ]

        JObj(replaceProp "model" modelSchema fields)
    | Some "kmeans", JObj fields ->
        let featuresSchema =
            arrayOf (record [ "expr"; "name" ] [ "expr", ref "ColExpr"; "name", str ])

        JObj(replaceProp "features" featuresSchema fields)
    | _ -> stepBranch

let rec private rewriteRefs (rename: string -> string) (j: J) : J =
    match j with
    | JObj [ "$ref", JStr s ] when s.StartsWith("#/$defs/", System.StringComparison.Ordinal) ->
        let target = s.Substring "#/$defs/".Length
        ref (rename target)
    | JObj fields -> JObj(fields |> List.map (fun (k, v) -> k, rewriteRefs rename v))
    | JArr items -> JArr(items |> List.map (rewriteRefs rename))
    | other -> other

let rec private collectRefs (acc: Set<string>) (j: J) : Set<string> =
    match j with
    | JObj [ "$ref", JStr s ] when s.StartsWith("#/$defs/", System.StringComparison.Ordinal) ->
        Set.add (s.Substring "#/$defs/".Length) acc
    | JObj fields -> fields |> List.fold (fun st (_, v) -> collectRefs st v) acc
    | JArr items -> items |> List.fold collectRefs acc
    | _ -> acc

/// Emit a closed, `Node`-rooted Draft 2020-12 JSON Schema for `subset`, pruning
/// `$defs` to definitions transitively reachable from the root `Node`.
let subsetNodeSchema (subset: SchemaSubset) : string =
    let scalarExprDefName =
        if Set.contains "col" subset.ExprForms then
            "ScalarColExpr"
        else
            "ColExpr"

    let narrowBindingDef (bDef: J) : J =
        match bDef with
        | JObj fields ->
            match tryFindJField "oneOf" fields with
            | Some(JArr branches) ->
                let kept =
                    branches
                    |> List.choose (fun br ->
                        match tryExtractDisc br with
                        | Some disc when Set.contains disc subset.Bindings ->
                            match disc, br with
                            | "Transform", JObj bf ->
                                let pipeSchema =
                                    if Set.isEmpty subset.PipelineVerbs then
                                        JObj [ "type", JStr "array"; "maxItems", JInt 0 ]
                                    else
                                        arrayOf (ref "TransformStep")

                                let updated =
                                    bf
                                    |> List.map (fun (k, v) ->
                                        if k = "properties" then
                                            match v with
                                            | JObj ps ->
                                                k,
                                                JObj(
                                                    ps
                                                    |> List.map (fun (pk, pv) ->
                                                        if pk = "source" then pk, ref "TransformSource"
                                                        elif pk = "pipeline" then pk, pipeSchema
                                                        else pk, pv)
                                                )
                                            | _ -> k, v
                                        else
                                            k, v)

                                Some(JObj updated)
                            | "Expr", JObj bf ->
                                let updated =
                                    bf
                                    |> List.map (fun (k, v) ->
                                        if k = "properties" then
                                            match v with
                                            | JObj ps ->
                                                k,
                                                JObj(
                                                    ps
                                                    |> List.map (fun (pk, pv) ->
                                                        if pk = "expr" then pk, ref scalarExprDefName else pk, pv)
                                                )
                                            | _ -> k, v
                                        else
                                            k, v)

                                Some(JObj updated)
                            | _ -> Some br
                        | _ -> None)

                match kept with
                | [] -> JObj [ "not", JBool true ]
                | [ single ] -> single
                | many -> union many
            | _ -> bDef
        | _ -> bDef

    let dataSourceBranches =
        [ if Set.contains "ref" subset.DataSources then
              yield
                  record
                      [ "ref" ]
                      [ "ref", JObj [ "type", JStr "string"; "minLength", JInt 1 ]
                        "schema", arrayOf (ref "DataSourceSchemaField") ]
          if Set.contains "embedded" subset.DataSources then
              yield
                  record
                      [ "columns" ]
                      [ "columns", JObj [ "type", JStr "object"; "additionalProperties", JObj [ "type", JStr "array" ] ]
                        "schema", arrayOf (ref "DataSourceSchemaField") ] ]

    let liveSourceBranches =
        match Map.tryFind "Binding_json" defsMap with
        | Some(JObj fields) ->
            match tryFindJField "oneOf" fields with
            | Some(JArr branches) ->
                branches
                |> List.filter (fun br ->
                    match tryExtractDisc br with
                    | Some(("Query" | "Selection" | "State") as tag) -> Set.contains tag subset.Bindings
                    | _ -> false)
            | _ -> []
        | _ -> []

    let toUnionOrSingle (branches: J list) : J =
        match branches with
        | [] -> JObj [ "not", JBool true ]
        | [ single ] -> single
        | many -> union many

    let narrowedTextSource: J =
        let objBranches =
            [ yield duCase "Literal" [ "text" ] [ "text", str ]
              if not (Set.isEmpty subset.Bindings) then
                  yield duCase "Bound" [ "binding" ] [ "binding", binding "str" ]
              if Set.contains "I18n" subset.Bindings then
                  yield
                      duCase
                          "I18n"
                          [ "args"; "key" ]
                          [ "args",
                            JObj
                                [ "type", JStr "object"
                                  "additionalProperties", JObj [ "anyOf", JArr [ binding "json"; jsonValueNotBinding ] ] ]
                            "key", str ] ]

        union (str :: objBranches)

    let narrowedNode: J =
        match Map.tryFind "Node" defsMap with
        | Some(JObj fields) ->
            let keepKey k =
                k = "id" || k = "kind" || Set.contains k subset.NodeFields

            JObj(filterRecordFields keepKey fields)
        | _ -> object_

    let narrowedNodeKind: J =
        allNormalizedKindBranches defsMap
        |> List.choose (fun (disc, branch) ->
            match Map.tryFind disc subset.Kinds with
            | Some admittedFields -> Some(filterKindBranch admittedFields branch)
            | None -> None)
        |> toUnionOrSingle

    let narrowedTransformStep: J =
        match Map.tryFind "TransformStep" defsMap with
        | Some(JObj fields) ->
            match tryFindJField "oneOf" fields with
            | Some(JArr branches) ->
                branches
                |> List.filter (fun br ->
                    match tryExtractDisc br with
                    | Some verb -> Set.contains verb subset.PipelineVerbs
                    | None -> false)
                |> List.map rewriteTransformStep
                |> toUnionOrSingle
            | _ -> object_
        | _ -> object_

    let narrowedFitSpec: J =
        let predictorsSchema =
            arrayOf (record [ "expr"; "name" ] [ "expr", ref "ColExpr"; "name", str ])

        let updatedMembers =
            fitMembers
            |> List.map (fun (k, v) ->
                if k = "predictors" then k, predictorsSchema
                elif k = "offset" then k, ref "ColExpr"
                else k, v)

        record fitRequired updatedMembers

    let rawCandidateDefs: (string * J) list =
        (defs
         |> List.map (fun (name, body) ->
             if name = "Node" then
                 name, narrowedNode
             elif name = "NodeKind" then
                 name, narrowedNodeKind
             elif name = "TextSource" then
                 name, narrowedTextSource
             elif name = "TransformStep" then
                 name, narrowedTransformStep
             elif name = "TransformFitSpec" then
                 name, narrowedFitSpec
             elif name.StartsWith("Binding_", System.StringComparison.Ordinal) then
                 name, narrowBindingDef body
             else
                 name, body))
        @ computeAuxDefs
        @ [ "DataSource", toUnionOrSingle dataSourceBranches
            "TransformSource", toUnionOrSingle (dataSourceBranches @ liveSourceBranches)
            "ColExpr", buildColExprDef "ColExpr" subset.ExprForms ]
        @ (if scalarExprDefName = "ScalarColExpr" then
               [ "ScalarColExpr", buildColExprDef "ScalarColExpr" (Set.remove "col" subset.ExprForms) ]
           else
               [])

    let rawLookup = Map.ofList rawCandidateDefs

    let closedDefs: (string * J) list =
        rawCandidateDefs
        |> List.map (fun (name, body) -> name, closeAndNormalize rawLookup body)

    let closedNodeRoot = closedDefs |> List.find (fun (n, _) -> n = "Node") |> snd

    // First reachability pass to see which `Binding_*` definitions are actually reached.
    let closedLookup = Map.ofList closedDefs

    let rec walkReach (seen: Set<string>) (frontier: Set<string>) : Set<string> =
        if Set.isEmpty frontier then
            seen
        else
            let nextSeen = Set.union seen frontier

            let discovered =
                frontier
                |> Seq.fold
                    (fun acc name ->
                        match Map.tryFind name closedLookup with
                        | Some body -> collectRefs acc body
                        | None -> acc)
                    Set.empty

            walkReach nextSeen (Set.difference discovered nextSeen)

    let initialRoots = collectRefs Set.empty closedNodeRoot
    let initiallyReached = walkReach Set.empty initialRoots

    let reachedBindings =
        closedDefs
        |> List.filter (fun (n, _) ->
            n.StartsWith("Binding_", System.StringComparison.Ordinal)
            && Set.contains n initiallyReached)

    // When every reached `Binding_*` instantiation has the exact same closed body
    // (for example, when `Static`, `State`, `Filter`, `Selection` and `Local` are all
    // excluded), collapse them into one `#/$defs/Binding` definition.
    let unifyBindings =
        match reachedBindings with
        | []
        | [ _ ] -> None
        | (_, firstBody) :: rest ->
            let canonicalFirst =
                rewriteRefs
                    (fun t ->
                        if t.StartsWith("Binding_", System.StringComparison.Ordinal) then
                            "Binding"
                        else
                            t)
                    firstBody

            let allEqual =
                rest
                |> List.forall (fun (_, b) ->
                    let canonicalB =
                        rewriteRefs
                            (fun t ->
                                if t.StartsWith("Binding_", System.StringComparison.Ordinal) then
                                    "Binding"
                                else
                                    t)
                            b

                    canonicalB = canonicalFirst)

            if allEqual then Some canonicalFirst else None

    let renameRef (t: string) =
        match unifyBindings with
        | Some _ when t.StartsWith("Binding_", System.StringComparison.Ordinal) -> "Binding"
        | _ -> t

    let rec hoistWireNumber (j: J) : J =
        if j = number then
            ref "WireNumber"
        else
            match j with
            | JObj fields -> JObj(fields |> List.map (fun (k, v) -> k, hoistWireNumber v))
            | JArr items -> JArr(items |> List.map hoistWireNumber)
            | other -> other

    let rec writeJCompact (sb: StringBuilder) (j: J) : unit =
        match j with
        | JStr s -> appendEscaped sb s
        | JInt n -> sb.Append(string n) |> ignore
        | JRawNum s -> sb.Append s |> ignore
        | JBool b -> sb.Append(if b then "true" else "false") |> ignore
        | JArr items ->
            sb.Append '[' |> ignore
            let mutable first = true

            for item in items do
                if not first then
                    sb.Append ',' |> ignore

                first <- false
                writeJCompact sb item

            sb.Append ']' |> ignore
        | JObj fields ->
            sb.Append '{' |> ignore
            let mutable first = true

            for (key, value) in fields do
                if not first then
                    sb.Append ',' |> ignore

                first <- false
                appendEscaped sb key
                sb.Append ':' |> ignore
                writeJCompact sb value

            sb.Append '}' |> ignore

    let finalRootNode = rewriteRefs renameRef closedNodeRoot |> hoistWireNumber

    let finalDefCandidates: (string * J) list =
        (match unifyBindings with
         | None -> closedDefs |> List.map (fun (n, b) -> n, hoistWireNumber b)
         | Some unifiedBody ->
             (closedDefs
              |> List.filter (fun (n, _) -> not (n.StartsWith("Binding_", System.StringComparison.Ordinal)))
              |> List.map (fun (n, b) -> n, rewriteRefs renameRef b |> hoistWireNumber))
             @ [ "Binding", hoistWireNumber unifiedBody ])
        @ [ "WireNumber", number ]

    let finalLookup = Map.ofList finalDefCandidates

    let rec walkFinalReach (seen: Set<string>) (frontier: Set<string>) : Set<string> =
        if Set.isEmpty frontier then
            seen
        else
            let nextSeen = Set.union seen frontier

            let discovered =
                frontier
                |> Seq.fold
                    (fun acc name ->
                        match Map.tryFind name finalLookup with
                        | Some body -> collectRefs acc body
                        | None -> acc)
                    Set.empty

            walkFinalReach nextSeen (Set.difference discovered nextSeen)

    let finalReached = walkFinalReach Set.empty (collectRefs Set.empty finalRootNode)

    let rootPropsAndReq =
        match finalRootNode with
        | JObj fields -> fields
        | _ -> [ "type", JStr "object" ]

    let prunedDefs =
        finalDefCandidates
        |> List.filter (fun (n, _) -> Set.contains n finalReached)
        |> List.sortBy fst

    let root =
        JObj(
            [ "$schema", JStr "https://json-schema.org/draft/2020-12/schema"
              "$id", JStr subset.SchemaId
              "title", JStr subset.Title
              "description", JStr subset.Description ]
            @ rootPropsAndReq
            @ [ "$defs", JObj prunedDefs ]
        )

    let sb = StringBuilder()
    writeJCompact sb root
    sb.Append '\n' |> ignore
    sb.ToString()
