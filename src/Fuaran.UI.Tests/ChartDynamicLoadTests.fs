module Fuaran.UI.Tests.ChartDynamicLoadTests

#nowarn "44" // `Action.Dispatch` is in-process only, used for point-click tests

// ============================================================================
//  Phase 3357 (D114) — `.NET` synchronous parity, `ChartContract` re-export
//  compatibility, theme-style forwarding before and after chart-host
//  initialisation, and renderer source hygiene for dynamic chart loading.
// ============================================================================

open System
open System.IO
open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer

/// A theme palette that clears every `ChartPalette.validate` gate and shares no
/// slot with `ChartStyle.defaults`.
let private customPalette =
    [ "#d9480f"
      "#1971c2"
      "#2f9e44"
      "#ae3ec9"
      "#c27c0e"
      "#4263eb"
      "#c2255c"
      "#0b8ba3" ]

let private themeWithSeries (series: string list) : Theme =
    { Defaults.theme with
        Charts =
            { Defaults.charts with
                Series = series |> List.map ColorVar.Hex } }

let private validTheme = themeWithSeries customPalette

let private invalidTheme =
    themeWithSeries
        [ "#3366cc"
          "#dc3912"
          "#ff9900"
          "#109618"
          "#990099"
          "#0099c6"
          "#dd4477"
          "#66aa00" ]

let private sampleRows: Row list =
    [ Map.ofList [ "region", ("North" :> obj); "sales", (120.0 :> obj) ]
      Map.ofList [ "region", ("South" :> obj); "sales", (85.0 :> obj) ] ]

let private sampleSpec<'Msg> : ChartSpec<'Msg> =
    { Defaults.chart<'Msg> with
        Kind = ChartKind.Bar
        Title = Some(TextSource.Literal "Regional sales")
        XField = "region"
        YFields = [ "sales" ]
        Source = Binding.Static(Some(Seq.ofList sampleRows)) }

[<Tests>]
let chartDynamicLoadTests =
    // Shares process-wide chart style, provenance, and ChartHost globals with
    // `hostInstalledPaletteTests` — sequence in the same Expecto group.
    testSequencedGroup "process-wide chart style"
    <| testList
        "Chart dynamic load — ChartContract, ChartHost & .NET parity (Phase 3357, D114)"
        [ test "ChartContract types and helpers preserve identity and compatibility with Fuaran.UI.Charts" {
              Expect.equal
                  typeof<Charts.ChartLayout>
                  typeof<ChartContract.ChartLayout>
                  "Charts.ChartLayout aliases ChartContract.ChartLayout"

              Expect.equal
                  typeof<Charts.ChartLimits>
                  typeof<ChartContract.ChartLimits>
                  "Charts.ChartLimits aliases ChartContract.ChartLimits"

              Expect.equal
                  typeof<Charts.ChartProvenance>
                  typeof<ChartContract.ChartProvenance>
                  "Charts.ChartProvenance aliases ChartContract.ChartProvenance"

              Expect.equal
                  Charts.ChartLayout.compactBreakpoint
                  ChartContract.ChartLayout.compactBreakpoint
                  "compactBreakpoint matches"

              Expect.equal
                  (Charts.ChartLayout.ofWidth 320.0)
                  ChartContract.ChartLayout.Compact
                  "narrow width -> Compact"

              Expect.equal (Charts.ChartLayout.ofWidth 640.0) ChartContract.ChartLayout.Wide "wide width -> Wide"
              Expect.equal (Charts.ChartLayout.name ChartContract.ChartLayout.Compact) "compact" "layout name matches"
              Expect.equal Charts.ChartLimits.defaults ChartContract.ChartLimits.defaults "ChartLimits.defaults matches"

              Expect.equal
                  Charts.ChartLimits.unlimited
                  ChartContract.ChartLimits.unlimited
                  "ChartLimits.unlimited matches"

              try
                  ChartContract.clearChartProvenance ()
                  Expect.equal (Charts.currentChartProvenance ()) Charts.ChartProvenance.Off "starts Off"
                  ChartContract.installChartProvenance ChartContract.ChartProvenance.SpecOnly

                  Expect.equal
                      (Charts.currentChartProvenance ())
                      Charts.ChartProvenance.SpecOnly
                      "ChartContract.installChartProvenance updates Charts.currentChartProvenance"

                  Expect.equal
                      (Charts.provenanceInForce None)
                      Charts.ChartProvenance.SpecOnly
                      "provenanceInForce reads the shared slot"

                  Expect.equal
                      (Charts.provenanceInForce (Some Charts.ChartProvenance.SpecAndData))
                      Charts.ChartProvenance.SpecAndData
                      "declared scope overrides process default"
              finally
                  Charts.clearChartProvenance ()
          }

          test "ChartHost is synchronously ready on .NET and backs Render.chartPointClick across generic Msg types" {
              try
                  Expect.isTrue (ChartHost.isReady ()) "ChartHost ships synchronously ready on .NET"

                  let mutable clickedString: string option = None

                  let specStr: ChartSpec<string> =
                      { sampleSpec<string> with
                          OnPointClick = Some(fun row -> Action.Dispatch(string row["region"])) }

                  Render.chartPointClick
                      (function
                      | Action.Dispatch m -> clickedString <- Some m
                      | _ -> ())
                      "sales-chart"
                      specStr
                      sampleRows
                      "sales|South"

                  Expect.equal clickedString (Some "South") "Render.chartPointClick resolves mark id synchronously"

                  // Clearing ChartHost makes chartPointClick a safe no-op; re-registering restores it
                  // and proves generic `IChartImpl.RowOfMarkId<'Msg>` avoids .NET generic-invariance casts.
                  ChartHost.clear ()
                  Expect.isFalse (ChartHost.isReady ()) "ChartHost.clear marks host not ready"

                  let mutable clearedHits = 0

                  Render.chartPointClick
                      (fun _ -> clearedHits <- clearedHits + 1)
                      "sales-chart"
                      specStr
                      sampleRows
                      "sales|North"

                  Expect.equal clearedHits 0 "chartPointClick is a no-op when ChartHost is cleared"

                  ChartHost.register (ChartHost.ofBundle ChartBundle.bundle)
                  Expect.isTrue (ChartHost.isReady ()) "ChartHost.register restores readiness"

                  let mutable clickedInt: int option = None

                  let specInt: ChartSpec<int> =
                      { sampleSpec<int> with
                          OnPointClick = Some(fun row -> Action.Dispatch(int (unbox<float> row["sales"]))) }

                  Render.chartPointClick
                      (function
                      | Action.Dispatch v -> clickedInt <- Some v
                      | _ -> ())
                      "sales-chart-int"
                      specInt
                      sampleRows
                      "sales|North"

                  Expect.equal clickedInt (Some 120) "re-registered ChartHost resolves marks for ChartSpec<int>"
              finally
                  ChartHost.register ChartHost.referenceRenderer
          }

          test "ChartLoweringMemo.stageVia stays generic and memoises across ChartSpec<'Msg> types" {
              let mutable calls = 0

              let countingStage limits spec rows =
                  calls <- calls + 1
                  Charts.stageWith limits spec rows

              let specStr: ChartSpec<string> = sampleSpec<string>

              let first =
                  Render.ChartLoweringMemo.stageVia
                      countingStage
                      specStr
                      sampleRows
                      ChartContract.ChartLimits.defaults
                      specStr
                      sampleRows

              let second =
                  Render.ChartLoweringMemo.stageVia
                      countingStage
                      specStr
                      sampleRows
                      ChartContract.ChartLimits.defaults
                      specStr
                      sampleRows

              Expect.equal calls 1 "second call hits memo without re-staging"
              Expect.isTrue (Object.ReferenceEquals(first, second)) "memo returns the identical StagedChart instance"
          }

          test "theme-style forwarding synchronises before and after ChartHost initialisation and resets on refusal" {
              try
                  Charts.clearChartStyle ()
                  Expect.isNone (ChartContract.currentPendingThemeTokens ()) "clearChartStyle clears pending tokens"

                  // 1. Install a valid theme while ChartHost is cleared (pre-init path).
                  ChartHost.clear ()
                  let findings = ChartContract.installChartStyleFromTheme validTheme
                  Expect.isEmpty findings "valid custom palette clears validation"

                  Expect.equal
                      (ChartContract.currentPendingThemeTokens ())
                      (Some validTheme.Charts)
                      "pending theme tokens slot holds validated tokens"

                  ChartHost.register (ChartHost.ofBundle ChartBundle.bundle)

                  let expectedStyle =
                      match Charts.chartStyleOfTheme validTheme with
                      | Ok s -> s
                      | Error e -> failtestf "expected valid theme style: %A" e

                  Expect.equal
                      (Charts.currentChartStyle ())
                      expectedStyle
                      "Charts.currentChartStyle reflects theme tokens installed via ChartContract"

                  let svg =
                      Charts.renderSvg BindingResolver.empty (fun _ -> "t") sampleSpec<obj> (Seq.ofList sampleRows)

                  Expect.stringContains svg "#d9480f" "lowered SVG uses first custom theme series colour"

                  // 2. Direct Charts.installChartStyle supersedes pending theme tokens.
                  Charts.installChartStyle Charts.ChartStyle.defaults

                  Expect.isNone
                      (ChartContract.currentPendingThemeTokens ())
                      "direct installChartStyle clears pending slot"

                  // 3. Invalid theme via ChartContract refuses, clears slot, and resets Charts to defaults.
                  Expect.isEmpty (ChartContract.installChartStyleFromTheme validTheme) "re-install valid theme"
                  let refused = ChartContract.installChartStyleFromTheme invalidTheme
                  Expect.isNonEmpty refused "invalid palette is refused"
                  Expect.isNone (ChartContract.currentPendingThemeTokens ()) "refusal clears pending theme tokens"

                  Expect.equal
                      (Charts.currentChartStyle ())
                      Charts.ChartStyle.defaults
                      "refusal restores shipped default ChartStyle"
              finally
                  Charts.clearChartStyle ()
                  ChartHost.register ChartHost.referenceRenderer
          }

          test "entry renderer sources stay under 1,200 lines and contain zero direct Charts or DrawingCanvas calls" {
              let clientDir = Path.Combine(AppContext.BaseDirectory, "renderer-sources", "client")
              Expect.isTrue (Directory.Exists clientDir) (sprintf "expected %s" clientDir)

              let renderFiles =
                  Directory.GetFiles(clientDir, "Render*.fs")
                  |> Array.filter (fun p ->
                      let name = Path.GetFileName p |> nonNull
                      name = "Render.fs" || name.StartsWith("Render.", StringComparison.Ordinal))

              Expect.isNonEmpty (List.ofArray renderFiles) "located Render*.fs files"

              for path in renderFiles do
                  let lines = File.ReadAllLines path

                  Expect.isLessThan
                      lines.Length
                      1200
                      (sprintf "%s must stay strictly under 1,200 lines (found %d)" (Path.GetFileName path) lines.Length)

              let forbiddenInEntryModules =
                  [ "Fuaran.UI.Charts.stageWith"
                    "Fuaran.UI.Charts.tryLowerSparkline"
                    "Fuaran.UI.Charts.renderStagedViewAt"
                    "Fuaran.UI.Charts.rowOfMarkId"
                    "Fuaran.UI.Charts.viewInState"
                    "Fuaran.UI.Charts.currentChartStyle"
                    "Fuaran.UI.Charts.installChartStyleFromTheme"
                    "DrawingCanvas."
                    "DrawingScene."
                    "ChartExplorationControl."
                    "Fuaran.UI.ChartExploration." ]

              for name in
                  [ "Render.Primitives.fs"
                    "Render.Memo.fs"
                    "Render.Controls.fs"
                    "Render.Layout.fs"
                    "Render.Document.fs"
                    "Render.DataViz.fs"
                    "Render.fs"
                    "ChartHost.fs" ] do
                  let full = Path.Combine(clientDir, name)
                  Expect.isTrue (File.Exists full) (sprintf "expected %s" full)

                  let codeOnly =
                      File.ReadAllLines full
                      |> Array.filter (fun line -> not (line.TrimStart().StartsWith("//", StringComparison.Ordinal)))
                      |> String.concat "\n"

                  for token in forbiddenInEntryModules do
                      Expect.isFalse (codeOnly.Contains token) (sprintf "%s must not reference %s directly" name token)
          } ]
