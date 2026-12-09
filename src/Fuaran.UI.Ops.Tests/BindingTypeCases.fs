module Fuaran.UI.Ops.Tests.BindingTypeCases

// ============================================================================
//  Phase 2683 — a `ReplaceBinding` whose inner value is not the slot's type is
//  refused the same way on both pipelines.
//
//  The apply engine used to refuse such a binding by catching the
//  `InvalidCastException` an `unbox` raises on .NET. Under Fable `unbox` is a
//  no-op that raises nothing, so the same op was ADMITTED there, carrying a
//  string in a float slot. These cases are the reproduction: each applies one
//  op to one tree and states the outcome by hand, the refusal's code AND its
//  message, so a pipeline that refuses for a different reason is as red as one
//  that admits.
//
//  Each case is reached two ways where the wire can carry it: decoded from the
//  op's JSON, and built in process. The wire decoder does NOT coerce a
//  binding's payload per slot — it cannot, since it decodes the op before any
//  tree names the slot's type — so the divergence was reachable from the wire,
//  not only from native construction.
//
//  The .NET suite (`BindingTypeTests.fs`) and the Fable law harness
//  (`tests/fable-laws/BindingTypeLaw.fs`, which links this file) run the SAME
//  cases. NOTHING HERE MAY USE A CONSTRUCT FABLE CANNOT LOWER: no Expecto, no
//  reflection, no file access.
// ============================================================================

open Fuaran.UI.Types
open Fuaran.UI.Ops
open Fuaran.UI.Ops.Types
open Fuaran.UI.OpStream.Abstractions

/// One child of each kind whose slots the cases write.
let treeJson: string =
    """{"id":"root","kind":{"$type":"Box","children":["""
    + """{"id":"m","kind":{"$type":"Metric","label":"Revenue","value":{"$type":"Static","value":1}}},"""
    + """{"id":"s","kind":{"$type":"Stepper","activeStep":{"$type":"Static","value":1},"children":[{"id":"s1","kind":{"$type":"Markdown","text":"a"}}]}},"""
    + """{"id":"d","kind":{"$type":"Disclosure","children":[{"id":"d1","kind":{"$type":"Markdown","text":"b"}}],"defaultOpen":false,"heading":"More","open":{"$type":"Static","value":false}}},"""
    + """{"id":"i","kind":{"$type":"Image","alt":"x","src":{"$type":"Static","value":"/a.png"}}},"""
    + """{"id":"sel","kind":{"$type":"Select","label":"Region","onChange":"<closure>","source":{"$type":"Static","value":[{"label":"UK","value":"uk"}]},"value":{"$type":"Static","value":"uk"}}},"""
    + """{"id":"g","kind":{"$type":"DataGrid","columns":[{"kind":{"$type":"Text"},"label":"Channel","value":"<closure>"}],"rowKey":"<closure>","source":{"$type":"Static","value":[{"channel":"Direct"}]}}},"""
    + """{"id":"map","kind":{"$type":"Map","centreLatitude":51.5,"centreLongitude":-0.12,"source":{"$type":"Static","value":[{"label":"London","latitude":51.5,"longitude":-0.12}]},"zoom":6}},"""
    + """{"id":"sp","kind":{"$type":"Sparkline","source":{"$type":"Static","value":[1,2,3]}}}"""
    + """],"layout":{"$type":"Auto"},"role":"Dashboard"}}"""

/// What a case's op must do.
type Expect =
    /// Refused with this code and exactly this message.
    | Refused of code: string * message: string
    /// Applied. The written tree is printed by the law, so the byte comparison
    /// between the pipelines judges what was written.
    | Applied

type Case =
    {
        Name: string
        /// The op, decoded from its wire JSON or built in process.
        Op: unit -> Result<TreeOp<obj>, string>
        Expect: Expect
    }

let private wire (json: string) () : Result<TreeOp<obj>, string> =
    JsonDecode.decodeOp json |> Result.mapError (fun e -> e.Code + " at " + e.Path)

let private native (op: TreeOp<obj>) () : Result<TreeOp<obj>, string> = Ok op

let private replace (target: string) (slot: string) (b: Binding<obj>) : TreeOp<obj> =
    TreeOp.ReplaceBinding(NodeId target, slot, b)

let private staticOf (v: 'T) : Binding<obj> =
    Binding.Static(Some(box v |> Unchecked.nonNull))

/// A `Static` holding `null` (Phase 2956), which only an in-process value can carry.
let private staticNull: Binding<obj> =
    Binding.Static(Some(Unchecked.defaultof<obj>))

let private mismatch (kindSlot: string) (reason: string) : Expect =
    Refused("KindMismatch", "Binding inner value does not match " + kindSlot + " expected type: " + reason)

let private notA (typeName: string) =
    "a Static value that is not of type " + typeName

let cases: Case list =
    [
      // ── the reproduction: a value of the wrong type in a Static ───────────
      { Name = "wire string in a float slot"
        Op =
          wire """{"$type":"ReplaceBinding","binding":{"$type":"Static","value":"abc"},"slot":"Value","target":"m"}"""
        Expect = mismatch "Metric.Value" (notA "float") }
      { Name = "native string in a float slot"
        Op = native (replace "m" "Value" (staticOf ("abc")))
        Expect = mismatch "Metric.Value" (notA "float") }
      { Name = "wire fraction in an int slot"
        Op =
          wire
              """{"$type":"ReplaceBinding","binding":{"$type":"Static","value":1.5},"slot":"ActiveStep","target":"s"}"""
        Expect = mismatch "Stepper.ActiveStep" (notA "int") }
      { Name = "wire string in a bool slot"
        Op = wire """{"$type":"ReplaceBinding","binding":{"$type":"Static","value":"yes"},"slot":"Open","target":"d"}"""
        Expect = mismatch "Disclosure.Open" (notA "bool") }
      { Name = "wire number in a string slot"
        Op = wire """{"$type":"ReplaceBinding","binding":{"$type":"Static","value":42},"slot":"Src","target":"i"}"""
        Expect = mismatch "Image.Src" (notA "string") }
      { Name = "wire string in an options slot"
        Op =
          wire
              """{"$type":"ReplaceBinding","binding":{"$type":"Static","value":"abc"},"slot":"Source","target":"sel"}"""
        Expect = mismatch "Select.Source" (notA "SelectOption list") }
      { Name = "native number in an options slot"
        Op = native (replace "sel" "Source" (staticOf (5.0)))
        Expect = mismatch "Select.Source" (notA "SelectOption list") }
      { Name = "wire string in a rows slot"
        Op =
          wire """{"$type":"ReplaceBinding","binding":{"$type":"Static","value":"abc"},"slot":"Source","target":"g"}"""
        Expect = mismatch "Grid.Source" (notA "Row seq") }
      { Name = "wire number in a rows slot"
        Op = wire """{"$type":"ReplaceBinding","binding":{"$type":"Static","value":5},"slot":"Source","target":"g"}"""
        Expect = mismatch "Grid.Source" (notA "Row seq") }
      { Name = "wire string in a markers slot"
        Op =
          wire
              """{"$type":"ReplaceBinding","binding":{"$type":"Static","value":"abc"},"slot":"Source","target":"map"}"""
        Expect = mismatch "Map.Source" (notA "MapMarker list") }
      { Name = "wire string in a float-list slot"
        Op =
          wire """{"$type":"ReplaceBinding","binding":{"$type":"Static","value":"abc"},"slot":"Source","target":"sp"}"""
        Expect = mismatch "Sparkline.Source" (notA "float list") }
      { Name = "native null in a float slot"
        Op = native (replace "m" "Value" staticNull)
        Expect = mismatch "Metric.Value" "a Static holding null is not a value of the slot's type" }

      // ── a default no rule reads is carried, never written as a wrong type ─
      { Name = "wire State default the float rule cannot read"
        Op =
          wire
              """{"$type":"ReplaceBinding","binding":{"$type":"State","defaultValue":"abc","key":"k"},"slot":"Value","target":"m"}"""
        Expect = Applied }

      // ── controls: values of the slot's type are written ───────────────────
      { Name = "wire float in a float slot"
        Op = wire """{"$type":"ReplaceBinding","binding":{"$type":"Static","value":99.5},"slot":"Value","target":"m"}"""
        Expect = Applied }
      { Name = "native float in a float slot"
        Op = native (replace "m" "Value" (staticOf (2.5)))
        Expect = Applied }
      { Name = "wire integer in an int slot"
        Op =
          wire """{"$type":"ReplaceBinding","binding":{"$type":"Static","value":3},"slot":"ActiveStep","target":"s"}"""
        Expect = Applied }
      { Name = "native options in an options slot"
        Op =
          native (
              replace
                  "sel"
                  "Source"
                  (staticOf (
                      [ ({ Label = TextSource.Literal "France"
                           Value = "fr" }
                        : SelectOption) ]
                  ))
          )
        Expect = Applied }
      { Name = "native markers in a markers slot"
        Op =
          native (
              replace
                  "map"
                  "Source"
                  (staticOf (
                      [ ({ Label = TextSource.Literal "Paris"
                           Latitude = 48.86
                           Longitude = 2.35 }
                        : MapMarker) ]
                  ))
          )
        Expect = Applied }
      { Name = "wire rows in a rows slot"
        Op =
          wire
              """{"$type":"ReplaceBinding","binding":{"$type":"Static","value":[{"channel":"Referral"}]},"slot":"Source","target":"g"}"""
        Expect = Applied } ]

/// What applying a case's op to the tree did: `refused <code> <message>`, or
/// `applied` and the written tree's canonical JSON.
let outcome (case: Case) : string =
    match JsonDecode.decodeNodeObj treeJson, case.Op() with
    | Error e, _ -> "tree does not decode: " + e.Code + " at " + e.Path
    | _, Error why -> "op does not decode: " + why
    | Ok root, Ok op ->
        match Apply.apply op root with
        | Error e -> "refused " + ApplyErrorCode.name e.Code + " " + e.Message
        | Ok written -> "applied " + CanonicalJson.encodeNode written

/// Whether an outcome is the one the case states.
let holds (case: Case) (got: string) : bool =
    match case.Expect with
    | Refused(code, message) -> got = "refused " + code + " " + message
    | Applied -> got.StartsWith "applied "
