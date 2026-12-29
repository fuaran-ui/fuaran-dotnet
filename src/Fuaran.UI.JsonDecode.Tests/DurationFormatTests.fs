module Fuaran.UI.JsonDecode.Tests.DurationFormat

// `box` of a literal is nullable-typed under the F# 10 nullness rules; the
// Row cells below are known non-null (same waiver Fixtures.fs carries).
#nowarn "3261"

// ============================================================================
//  Phase 819 (`CellFormat.Duration` + `CellFormat.RelativeTime` +
//  `Format.Duration`) and Phase 821 (the standalone `Icon` display kind).
//
//  Three layers:
//   1. Wire round-trips — encode → decode → re-encode byte-equality over the
//      new vocabulary (the same assertion the corpus suite runs, exercised
//      here directly against the F# fixture values so the typed decode is
//      also inspectable).
//   2. Duration decomposition — the ONE shared hand-rolled implementation in
//      `Fuaran.UI.Renderer.Formatting` (Compact / Clock / Long, <1min, >=1h,
//      zero, negative). Locale-independent by design, so the expectations
//      are exact strings.
//   2b. The same reads at any magnitude, with RelativeTime and Since
//      (Phase 3305).
//   3. Didactic rejects — an unknown `DurationStyle` / `IconSize` names the
//      allowed cases (the decoder's teaching contract).
// ============================================================================

open Expecto
open Fuaran.UI.Types
open Fuaran.UI.Ops
open Fuaran.UI.OpStream.Abstractions

module Formatting = Fuaran.UI.Renderer.Formatting

// ─── Helpers ─────────────────────────────────────────────────────────────

let private roundTripped (n: Node<obj>) : string * Node<obj> =
    let wire = CanonicalJson.encodeNode n

    match JsonDecode.decodeNodeObj wire with
    | Ok decoded ->
        let reencoded = CanonicalJson.encodeNode decoded
        Expect.equal reencoded wire "round-trip preserves canonical-JSON byte form"
        wire, decoded
    | Error e -> failtestf "decode failed: %s at %s — %s" e.Code e.Path e.Message

// ─── 1. Wire round-trips ─────────────────────────────────────────────────

[<Tests>]
let wireRoundTrips =
    testList
        "Phase 819/821 — wire round-trips"
        [ testCase "Metric with CellFormat.Duration value + cell RelativeTime trend round-trips" (fun () ->
              let wire, decoded = roundTripped Fixtures.metricDuration

              Expect.stringContains
                  wire
                  "\"format\":{\"$type\":\"Duration\",\"style\":\"Compact\",\"unit\":\"Minutes\"}"
                  "Duration discriminator with alphabetical field order (style before unit) on the wire"

              Expect.stringContains
                  wire
                  "\"trendFormat\":{\"$type\":\"RelativeTime\",\"unit\":\"Minute\"}"
                  "RelativeTime discriminator on the wire"

              // `CellFormat` carries a closure arm (`Custom`), so the DU has
              // no structural equality — assert the typed shape by pattern.
              match decoded.Kind with
              | NodeKind.Metric spec ->
                  match spec.Format with
                  | CellFormat.Duration(DurationUnit.Minutes, DurationStyle.Compact) -> ()
                  | other -> failtestf "typed Duration format did not survive decode: %A" other

                  match spec.TrendFormat with
                  | Some(CellFormat.RelativeTime RelativeTimeUnit.Minute) -> ()
                  | other -> failtestf "typed cell RelativeTime trend format did not survive decode: %A" other
              | other -> failtestf "expected a Metric, got %A" other)

          testCase "grid column with CellFormat.RelativeTime round-trips" (fun () ->
              let col: ColumnErased<obj> =
                  { Fuaran.UI.Defaults.columnErased with
                      Label = "Last seen"
                      Field = Some "lastSeen"
                      Format = CellFormat.RelativeTime RelativeTimeUnit.Hour
                      Kind = CellKindErased.Numeric }

              let grid: Node<obj> =
                  { Id = "grid-relative-1"
                    Kind =
                      NodeKind.DataGrid(
                          { Fuaran.UI.Defaults.dataGrid with
                              Source =
                                  Binding.Static(
                                      Some(Seq.ofList [ (Map.ofList [ "lastSeen", box -3 ]: Map<string, obj>) ])
                                  )
                              RowKeyField = Some "lastSeen"
                              Columns = [ col ] }
                      )
                    State = None
                    Style = None
                    Accessibility = None
                    Motion = None
                    Fallback = None
                    ExtraAttributes = None
                    KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
                    Tooltip = None
                    Visible = None }

              let _, decoded = roundTripped grid

              match decoded.Kind with
              | NodeKind.DataGrid spec ->
                  match spec.Columns |> List.map _.Format with
                  | [ CellFormat.RelativeTime RelativeTimeUnit.Hour ] -> ()
                  | other -> failtestf "typed column RelativeTime format did not survive decode: %A" other
              | other -> failtestf "expected a DataGrid, got %A" other)

          testCase "Binding.Format with Format.Duration round-trips" (fun () ->
              let n: Node<obj> =
                  { Id = "fmt-duration-1"
                    Kind =
                      NodeKind.Markdown(
                          { Citations = []
                            Text =
                              TextSource.Bound(
                                  Binding.Format(
                                      Binding.Static(Some 4830.0),
                                      Format.Duration(DurationUnit.Seconds, DurationStyle.Clock),
                                      LocaleSource.Ambient
                                  )
                              ) }
                      )
                    State = None
                    Style = None
                    Accessibility = None
                    Motion = None
                    Fallback = None
                    ExtraAttributes = None
                    KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
                    Tooltip = None
                    Visible = None }

              let wire, decoded = roundTripped n

              Expect.stringContains
                  wire
                  "{\"$type\":\"Duration\",\"style\":\"Clock\",\"unit\":\"Seconds\"}"
                  "alphabetical field order (style before unit) on the wire"

              match decoded.Kind with
              | NodeKind.Markdown { Text = TextSource.Bound(Binding.Format(_, fmt, _)) } ->
                  Expect.equal
                      fmt
                      (Format.Duration(DurationUnit.Seconds, DurationStyle.Clock))
                      "typed Format.Duration survives decode"
              | other -> failtestf "expected a Markdown with a bound Format, got %A" other)

          testCase "unlabelled (decorative) Icon round-trips" (fun () ->
              let wire, decoded = roundTripped Fixtures.iconDecorative

              Expect.stringContains wire "\"$type\":\"Icon\"" "Icon discriminator on the wire"
              Expect.stringContains wire "\"size\":\"Large\"" "non-default size emitted"
              Expect.isFalse (wire.Contains "\"style\"") "default style omitted"
              Expect.isFalse (wire.Contains "\"label\"") "absent label omitted (decorative)"

              match decoded.Kind with
              | NodeKind.Icon spec ->
                  Expect.equal spec.Icon "sparkles" "icon name survives decode"
                  Expect.equal spec.Size IconSize.Large "size survives decode"
                  Expect.equal decoded.Style None "omitted style decodes to None"
                  Expect.equal spec.Label None "no label — decorative"
              | other -> failtestf "expected an Icon, got %A" other)

          testCase "labelled Icon round-trips (default size omitted)" (fun () ->
              let labelled: Node<obj> =
                  { Id = "icon-labelled-1"
                    Kind =
                      NodeKind.Icon(
                          { Fuaran.UI.Defaults.icon with
                              Icon = "check-circle"
                              Size = IconSize.Medium
                              Label = Some "Payment received" }
                      )
                    State = None
                    Style =
                      Some
                          { Fuaran.UI.Defaults.style with
                              Tone = ToneVariant.Success }
                    Accessibility = None
                    Motion = None
                    Fallback = None
                    ExtraAttributes = None
                    KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
                    Tooltip = None
                    Visible = None }

              let wire, decoded = roundTripped labelled

              Expect.isFalse (wire.Contains "\"size\"") "default Medium size omitted"
              Expect.stringContains wire "\"label\":\"Payment received\"" "label emitted"
              Expect.stringContains wire "\"tone\":\"Success\"" "non-default tone emitted"

              match decoded.Kind with
              | NodeKind.Icon spec ->
                  Expect.equal spec.Size IconSize.Medium "omitted size decodes to Medium"
                  Expect.equal spec.Label (Some "Payment received") "label survives decode"
                  Expect.equal (decoded.Style |> Option.map _.Tone) (Some ToneVariant.Success) "tone survives decode"
              | other -> failtestf "expected an Icon, got %A" other) ]

// ─── 2. Duration decomposition (shared Compact / Clock / Long impl) ──────

[<Tests>]
let durationDecomposition =
    let compact = Formatting.formatDuration DurationUnit.Seconds DurationStyle.Compact
    let clock = Formatting.formatDuration DurationUnit.Seconds DurationStyle.Clock
    let long = Formatting.formatDuration DurationUnit.Seconds DurationStyle.Long

    testList
        "Phase 819 — duration decomposition"
        [ testCase "Compact: >=1h renders hours + minutes" (fun () ->
              Expect.equal (compact 4800.0) "1h 20m" "80 minutes"
              Expect.equal (compact 7500.0) "2h 5m" "125 minutes"
              Expect.equal (compact 7200.0) "2h" "whole hours drop the zero minutes")

          testCase "Compact: <1h renders minutes + seconds" (fun () ->
              Expect.equal (compact 330.0) "5m 30s" "five and a half minutes"
              Expect.equal (compact 300.0) "5m" "whole minutes drop the zero seconds"
              Expect.equal (compact 42.0) "42s" "under a minute"
              Expect.equal (compact 0.0) "0s" "zero")

          testCase "Compact: unit scaling (Minutes / Hours sources)" (fun () ->
              Expect.equal
                  (Formatting.formatDuration DurationUnit.Minutes DurationStyle.Compact 80.0)
                  "1h 20m"
                  "80 minutes"

              Expect.equal
                  (Formatting.formatDuration DurationUnit.Hours DurationStyle.Compact 1.5)
                  "1h 30m"
                  "1.5 hours")

          testCase "Clock: h:mm:ss from one hour, m:ss below" (fun () ->
              Expect.equal (clock 4800.0) "1:20:00" ">=1h pads minutes + seconds"
              Expect.equal (clock 3661.0) "1:01:01" "single-digit components pad"
              Expect.equal (clock 330.0) "5:30" "<1h renders m:ss"
              Expect.equal (clock 42.0) "0:42" "under a minute keeps the minute slot"
              Expect.equal (clock 0.0) "0:00" "zero")

          testCase "Long: English words, singular/plural, zero components omitted" (fun () ->
              Expect.equal (long 4800.0) "1 hour 20 minutes" "singular hour, plural minutes"
              Expect.equal (long 7200.0) "2 hours" "zero minutes omitted"
              Expect.equal (long 90.0) "1 minute 30 seconds" "minutes + seconds"
              Expect.equal (long 3661.0) "1 hour 1 minute 1 second" "all singular"
              Expect.equal (long 0.0) "0 minutes" "zero")

          testCase "negative durations prefix a minus sign" (fun () ->
              Expect.equal (compact -4800.0) "-1h 20m" "compact"
              Expect.equal (clock -330.0) "-5:30" "clock"
              Expect.equal (long -90.0) "-1 minute 30 seconds" "long") ]

// ─── 2b. A count of time units is read whole (Phase 3305) ────────────────
//
//  Duration, RelativeTime and Since read their count exactly at any magnitude,
//  and an infinity or a NaN is its word alone. `tests/fable-laws` law 7 holds the
//  browser build to the same texts.

let private durationOf (style: DurationStyle) (unit: DurationUnit) =
    Formatting.formatNumber (CellFormat.Duration(unit, style))

let private relativeDays =
    Formatting.formatNumber (CellFormat.RelativeTime RelativeTimeUnit.Day)

/// (value, compact, clock, long, relative) - durations in seconds, relative in days.
let private countRows =
    [ infinity, "Infinity", "Infinity", "Infinity", "Infinity"
      -infinity, "-Infinity", "-Infinity", "-Infinity", "-Infinity"
      nan, "NaN", "NaN", "NaN", "NaN"
      3e9, "833333h 20m", "833333:20:00", "833333 hours 20 minutes", "in 3000000000 days"
      -3e9, "-833333h 20m", "-833333:20:00", "-833333 hours 20 minutes", "3000000000 days ago"
      2147483646.0, "596523h 14m", "596523:14:06", "596523 hours 14 minutes 6 seconds", "in 2147483646 days"
      2147483647.0, "596523h 14m", "596523:14:07", "596523 hours 14 minutes 7 seconds", "in 2147483647 days"
      2147483648.0, "596523h 14m", "596523:14:08", "596523 hours 14 minutes 8 seconds", "in 2147483648 days"
      -2147483647.0, "-596523h 14m", "-596523:14:07", "-596523 hours 14 minutes 7 seconds", "2147483647 days ago"
      -2147483648.0, "-596523h 14m", "-596523:14:08", "-596523 hours 14 minutes 8 seconds", "2147483648 days ago"
      -2147483649.0, "-596523h 14m", "-596523:14:09", "-596523 hours 14 minutes 9 seconds", "2147483649 days ago" ]

[<Tests>]
let wholeCounts =
    testList
        "Phase 3305 — a count of time units is read whole"
        [ for (value, compact, clock, long, relative) in countRows do
              testCase (sprintf "%.0f on the number-format path" value) (fun () ->
                  Expect.equal (durationOf DurationStyle.Compact DurationUnit.Seconds value) compact "compact"
                  Expect.equal (durationOf DurationStyle.Clock DurationUnit.Seconds value) clock "clock"
                  Expect.equal (durationOf DurationStyle.Long DurationUnit.Seconds value) long "long"
                  Expect.equal (relativeDays value) relative "relative time")

              testCase (sprintf "%.0f on the Format-binding path" value) (fun () ->
                  let bound format = Formatting.format "en-US" format value

                  Expect.equal
                      (bound (Format.Duration(DurationUnit.Seconds, DurationStyle.Compact)))
                      compact
                      "duration"

                  Expect.equal (bound (Format.RelativeTime RelativeTimeUnit.Day)) relative "relative time"

                  Expect.equal
                      (bound (Format.Since(Some RelativeTimeUnit.Second)))
                      (relative.Replace("day", "second"))
                      "since")

          testCase "the digits are exact past 64 bits" (fun () ->
              Expect.equal (relativeDays 1e22) "in 10000000000000000000000 days" "1e22 days"

              Expect.equal (durationOf DurationStyle.Compact DurationUnit.Hours 1e15) "1000000000000000h" "1e15 hours"

              Expect.equal
                  (durationOf DurationStyle.Compact DurationUnit.Seconds 1e22)
                  "2777777777777777777h 46m"
                  "1e22 seconds")

          testCase "a duration whose seconds leave the float range is an infinity" (fun () ->
              Expect.equal (durationOf DurationStyle.Long DurationUnit.Hours 1e308) "Infinity" "positive"
              Expect.equal (durationOf DurationStyle.Long DurationUnit.Hours -1e308) "-Infinity" "negative")

          testCase "rounding stays half to even, and Since still truncates" (fun () ->
              Expect.equal (durationOf DurationStyle.Compact DurationUnit.Seconds 2.5) "2s" "tie to even"

              Expect.equal
                  (durationOf DurationStyle.Clock DurationUnit.Seconds 2147483649.5)
                  "596523:14:10"
                  "past 2^31"

              Expect.equal (relativeDays 3000000000.5) "in 3000000000 days" "tie to even past 2^31"

              Expect.equal
                  (Formatting.sinceUnitAndCount (Some RelativeTimeUnit.Second) 3000000000.9)
                  (RelativeTimeUnit.Second, 3000000000.0)
                  "Since truncates past 2^31"

              // Half a second ago is a count of zero, and never a negative zero.
              let _, count = Formatting.sinceUnitAndCount (Some RelativeTimeUnit.Second) -0.5

              Expect.equal (1.0 / count) infinity "positive zero") ]

// ─── 3. Didactic rejects ─────────────────────────────────────────────────

[<Tests>]
let didacticRejects =
    testList
        "Phase 819/821 — didactic rejects"
        [ testCase "unknown DurationStyle names the allowed cases" (fun () ->
              let wire =
                  """{"id":"m1","kind":{"$type":"Metric","format":{"$type":"Duration","style":"Fast","unit":"Minutes"},"label":"x","value":{"$type":"Static","value":5}}}"""

              match JsonDecode.decodeNodeObj wire with
              | Ok _ -> failtest "an unknown DurationStyle must be rejected"
              | Error e ->
                  Expect.equal e.Code "UNKNOWN_DU_CASE" "the unknown-enum class"
                  Expect.stringContains e.Path ".format.style" "the error path names the slot"

                  Expect.equal
                      e.ExpectedShape
                      (Some "Compact | Clock | Long")
                      "the didactic hint lists the allowed styles")

          testCase "unknown DurationUnit names the allowed cases" (fun () ->
              let wire =
                  """{"id":"m1","kind":{"$type":"Metric","format":{"$type":"Duration","style":"Compact","unit":"Days"},"label":"x","value":{"$type":"Static","value":5}}}"""

              match JsonDecode.decodeNodeObj wire with
              | Ok _ -> failtest "an unknown DurationUnit must be rejected"
              | Error e ->
                  Expect.equal e.Code "UNKNOWN_DU_CASE" "the unknown-enum class"
                  Expect.equal e.ExpectedShape (Some "Seconds | Minutes | Hours") "the didactic hint lists the units")

          testCase "unknown IconSize names the allowed cases" (fun () ->
              let wire = """{"id":"i1","kind":{"$type":"Icon","icon":"sparkles","size":"Huge"}}"""

              match JsonDecode.decodeNodeObj wire with
              | Ok _ -> failtest "an unknown IconSize must be rejected"
              | Error e ->
                  Expect.equal e.Code "UNKNOWN_DU_CASE" "the unknown-enum class"
                  Expect.stringContains e.Path ".size" "the error path names the slot"
                  Expect.equal e.ExpectedShape (Some "Small | Medium | Large") "the didactic hint lists the sizes") ]
