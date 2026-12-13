module Fuaran.UI.Renderer.Server.Tests.RowLayoutFixtureTests

// ============================================================================
//  Phase 2875 — fixture render test for reference stylesheet row alignment,
//  table cell unbroken-token wrapping, and unified control label styling.
// ============================================================================

open System
open System.IO
open System.Text.RegularExpressions
open Expecto

open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.Server

let private longToken =
    "https://artifacts.example.org/deployments/2026-12-13/releases/v0.116.0/sha256_0123456789abcdef0123456789abcdef0123456789abcdef/manifest.json"

let private col (label: string) (field: string option) (kind: CellKindErased<obj>) : ColumnErased<obj> =
    { Defaults.columnErased with
        Label = label
        Field = field
        Kind = kind }

let private makeGrid (id: string) (spec: DataGridSpec<obj>) : Node<obj> =
    { Fuaran.table id Defaults.table with
        Kind = NodeKind.DataGrid spec
        Accessibility = Defaults.Accessibility.grid }

let private buildFixtureTree () : Node<obj> =
    let inlineRow =
        Fuaran.stack
            "row-inline"
            { Defaults.stack with
                Orientation = Orientation.Horizontal
                Children =
                    [ Fuaran.badge
                          "row-badge"
                          { Defaults.badge with
                              Label = TextSource.Literal "Active"
                              Variant = BadgeVariant.Brand }
                      Fuaran.text "row-text" "Deployment ready"
                      Fuaran.button
                          "row-btn"
                          { Defaults.button with
                              Label = TextSource.Literal "Deploy"
                              Variant = ButtonVariant.Primary
                              OnClick = Action.Notify("deploy", Fuaran.Core.JStr "") } ] }

    let unequalCardsRow =
        Fuaran.stack
            "row-cards"
            { Defaults.stack with
                Orientation = Orientation.Horizontal
                Children =
                    [ Fuaran.card
                          "card-short"
                          { Defaults.card with
                              Heading = Some(TextSource.Literal "Short Card")
                              Children = [ Fuaran.text "short-body" "One line." ] }
                      Fuaran.card
                          "card-tall"
                          { Defaults.card with
                              Heading = Some(TextSource.Literal "Tall Card")
                              Children =
                                  [ Fuaran.text "tall-1" "Line 1."
                                    Fuaran.text "tall-2" "Line 2."
                                    Fuaran.text "tall-3" "Line 3."
                                    Fuaran.text "tall-4" "Line 4." ] } ] }

    let staticTable =
        Fuaran.tableWithColumns
            "tbl-static"
            [ col "Service" (Some "service") CellKindErased.Text
              col "Artifact" (Some "artifact") CellKindErased.Text
              col
                  "Status"
                  (Some "status")
                  (CellKindErased.TonedPill("status", Map.ofList [ "OK", ToneVariant.Success ], ToneVariant.Default)) ]
            { Defaults.table with
                Headers =
                    [ TextSource.Literal "Service"
                      TextSource.Literal "Artifact"
                      TextSource.Literal "Status" ]
                Rows =
                    [ [ TextSource.Literal "gateway"
                        TextSource.Literal longToken
                        TextSource.Literal "OK" ] ] }

    let rows: Row seq =
        seq { Map.ofList [ "id", box "r1"; "status", box "Active"; "token", box longToken ] }

    let boundGrid =
        makeGrid
            "tbl-grid"
            { Defaults.dataGrid with
                Source = Binding.Static(Some rows)
                Columns =
                    [ col
                          "Badge"
                          None
                          (CellKindErased.Custom(fun _ ->
                              Fuaran.badge
                                  "grid-badge"
                                  { Defaults.badge with
                                      Label = TextSource.Literal "Pending"
                                      Variant = BadgeVariant.Warning }))
                      col "Text" None (CellKindErased.Custom(fun _ -> Fuaran.text "grid-text" "Waiting review"))
                      col "Artifact" (Some "token") CellKindErased.Text
                      col
                          "Button"
                          None
                          (CellKindErased.Custom(fun _ ->
                              Fuaran.button
                                  "grid-btn"
                                  { Defaults.button with
                                      Label = TextSource.Literal "Approve"
                                      Variant = ButtonVariant.Primary
                                      OnClick = Action.Notify("approve", Fuaran.Core.JStr "") })) ] }

    let controlsColumn =
        Fuaran.stack
            "controls-col"
            { Defaults.stack with
                Orientation = Orientation.Vertical
                Children =
                    [ Fuaran.select
                          "ctrl-select"
                          { Defaults.select with
                              Label = TextSource.Literal "Select control"
                              Source =
                                  Binding.Static(
                                      Some
                                          [ { Value = "prod"
                                              Label = TextSource.Literal "Production" } ]
                                  ) }
                      Fuaran.filters
                          "ctrl-filters"
                          [ { Name = "chip"
                              Label = TextSource.Literal "Chip filter"
                              Kind = FilterField.text "chip" } ]
                      Fuaran.form
                          "ctrl-form"
                          { Defaults.form with
                              Fields =
                                  [ { Defaults.formField with
                                        Id = "ctrl-checkbox"
                                        Label = TextSource.Literal "Checkbox control"
                                        Kind =
                                            FormFieldKind.checkboxControl (Binding.State("ctrl-checkbox", Some false)) }
                                    { Defaults.formField with
                                        Id = "ctrl-text"
                                        Label = TextSource.Literal "Text field control"
                                        Kind = FormFieldKind.textControl (Binding.State("ctrl-text", Some "")) } ]
                              SubmitLabel = TextSource.Literal "Submit"
                              OnSubmit = Action.Notify("submit", Fuaran.Core.JStr "") }
                      Fuaran.fileUpload
                          "ctrl-upload"
                          { Defaults.fileUpload with
                              Label = TextSource.Literal "Upload control"
                              OnSelect = Some(fun _ -> Action.Notify("upload", Fuaran.Core.JStr "")) } ] }

    Fuaran.dashboard
        "fixture-root"
        { Defaults.dashboard with
            Children =
                [ inlineRow
                  unequalCardsRow
                  Fuaran.card
                      "card-static"
                      { Defaults.card with
                          Heading = Some(TextSource.Literal "Static Table")
                          Children = [ staticTable ] }
                  Fuaran.card
                      "card-grid"
                      { Defaults.card with
                          Heading = Some(TextSource.Literal "Bound Grid")
                          Children = [ boundGrid ] }
                  Fuaran.card
                      "card-controls"
                      { Defaults.card with
                          Heading = Some(TextSource.Literal "Controls")
                          Children = [ controlsColumn ] } ] }

let private tryCanonicalCssPath () : string option =
    let rec climb (dir: DirectoryInfo) =
        if isNull (box dir) then
            None
        else
            let candidate =
                Path.Combine(dir.FullName, "src", "Fuaran.UI.Renderer", "content", "fuaran-reference.css")

            if File.Exists candidate then
                Some candidate
            else
                climb dir.Parent

    climb (DirectoryInfo(AppContext.BaseDirectory))

[<Tests>]
let tests =
    testList
        "RowLayoutFixture"
        [ test "fixture tree renders layout row, card row, static table, bound grid, and all labelled controls" {
              let html = Render.render BindingResolver.empty (buildFixtureTree ())

              // Layout row of inline children (badge, text, button)
              Expect.stringContains html "fuaran-layout-stack fuaran-stack-horizontal" "horizontal stack present"
              Expect.stringContains html "fuaran-kind-badge" "badge kind wrapper present"
              Expect.stringContains html "fuaran-kind-text" "text kind wrapper present"
              Expect.stringContains html "fuaran-kind-button" "button kind wrapper present"

              // Row of unequal-height cards
              Expect.stringContains html "fuaran-box-section" "card role class present"
              Expect.stringContains html "fuaran-appearance-outline" "card outline appearance class present"
              Expect.stringContains html "fuaran-surface-region" "card region surface class present"

              // Static table and bound grid with long unbroken token
              Expect.stringContains html "class=\"fuaran-table\"" "static table emitted"
              Expect.stringContains html "class=\"fuaran-table-cell\"" "static table cell emitted"
              Expect.stringContains html "class=\"fuaran-grid\"" "bound grid emitted"
              Expect.stringContains html "class=\"fuaran-grid-cell\"" "bound grid cell emitted"
              Expect.stringContains html longToken "unbroken token preserved in table and grid cells"

              // All labelled control families
              Expect.stringContains html "class=\"fuaran-select-label\"" "select label present"
              Expect.stringContains html "class=\"fuaran-filter-label\"" "filter chip label present"
              Expect.stringContains html "class=\"fuaran-form-label\" for=\"ctrl-checkbox\"" "checkbox label present"
              Expect.stringContains html "class=\"fuaran-form-label\" for=\"ctrl-text\"" "text field label present"
              Expect.stringContains html "class=\"fuaran-file-upload-label\"" "file upload label present"
          }

          test "canonical reference stylesheet carries row-alignment, table-wrap, and unified label rules" {
              match tryCanonicalCssPath () with
              | None -> failtest "could not locate src/Fuaran.UI.Renderer/content/fuaran-reference.css"
              | Some cssPath ->
                  let css = Regex.Replace(File.ReadAllText cssPath, @"/\*[\s\S]*?\*/", "")
                  Expect.stringContains css "align-items: baseline;" "inline row baseline alignment"
                  Expect.stringContains css "table-layout: fixed;" "fixed table layout for column containment"
                  Expect.stringContains css "overflow-wrap: anywhere;" "unbroken token cell wrapping"
                  Expect.stringContains css "vertical-align: baseline;" "table cell baseline alignment"
                  Expect.stringContains css ".fuaran-select-label," "shared control label selector"
                  Expect.stringContains css ".fuaran-filter-label," "shared filter label selector"
                  Expect.stringContains css ".fuaran-file-upload-label" "shared file-upload label selector"
          } ]
