module FableLaws.NativeDiffLaw

// ============================================================================
//  Law 18 (Phase 2683): `TreeOpDiff` emits the same ops on both pipelines for
//  an edit that only the in-process (`PropValue.Native`) population can carry —
//  a `TextSource` that is not `Literal`, and a structured `CellFormat` — and
//  the ops it emits rebuild the new tree.
//
//  The diff proposes a field-level `UpdateProp` and keeps it only when applying
//  it reproduces the new kind (propose-then-verify), else falls to `EditNode`.
//  The apply engine reads a `Native` value through `coerceField`, which on .NET
//  took the value as it was and under Fable ran the wire decoder over it, so the
//  same diff could verify on one pipeline and fall to the floor on the other.
//  Each line prints the emitted op kinds and the digest of their canonical
//  encoding, and whether folding them over the old tree reproduced the new one.
// ============================================================================

open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Ops
open Fuaran.UI.Ops.Types
open Fuaran.UI.OpStream.Abstractions
open Fuaran.UI.OpStream.Replay

type NativeDiffLaw = { Lines: string list; Violations: int }

let private metricJson =
    """{"id":"m","kind":{"$type":"Metric","format":{"$type":"Currency","code":"GBP"},"label":"Revenue","value":{"$type":"Static","value":1}}}"""

let private opKind (op: TreeOp<obj>) : string =
    match op with
    | TreeOp.UpdateProp(_, path, PropValue.Native _) -> "UpdateProp:" + path + ":Native"
    | TreeOp.UpdateProp(_, path, PropValue.Wire _) -> "UpdateProp:" + path + ":Wire"
    | TreeOp.EditNode _ -> "EditNode"
    | other -> TreeOp.kindName other

let private withMetric (edit: MetricSpec -> MetricSpec) (n: Node<obj>) : Node<obj> =
    match n.Kind with
    | NodeKind.Metric spec ->
        { n with
            Kind = NodeKind.Metric(edit spec) }
    | _ -> n

let private cases: (string * (MetricSpec -> MetricSpec)) list =
    [ "bound-label",
      fun s ->
          { s with
              Label = TextSource.Bound(Binding.State("metric.label", Some "Takings")) }
      "i18n-label",
      (fun s ->
          { s with
              Label = TextSource.I18n("metric.label", Map.empty) })
      "percent-format",
      (fun s ->
          { s with
              Format = CellFormat.Percent(Some 1, None) })
      "number-format",
      (fun s ->
          { s with
              Format = CellFormat.Number(Some 2, None) }) ]

let nativeDiffLaw () : NativeDiffLaw =
    match JsonDecode.decodeNodeObj metricJson with
    | Error e ->
        { Lines = [ "NATIVE-DIFF FAIL tree does not decode " + e.Code ]
          Violations = 1 }
    | Ok before ->
        let rows =
            cases
            |> List.map (fun (name, edit) ->
                let after = withMetric edit before
                let ops = TreeOpDiff.diff before after

                let rebuilt =
                    ops |> List.fold (fun acc op -> acc |> Result.bind (Apply.apply op)) (Ok before)

                let roundTrips =
                    match rebuilt with
                    | Ok n -> CanonicalJson.encodeNode n = CanonicalJson.encodeNode after
                    | Error _ -> false

                let kinds = ops |> List.map opKind |> String.concat ","

                let digest =
                    ops |> List.map CanonicalJson.encodeOp |> String.concat "\n" |> Hash.sha256Hex

                sprintf
                    "NATIVE-DIFF %s %s ops=%s roundtrip=%b %s"
                    (if roundTrips then "ok" else "FAIL")
                    name
                    kinds
                    roundTrips
                    digest,
                (if roundTrips then 0 else 1))

        { Lines = rows |> List.map fst
          Violations = rows |> List.sumBy snd }
