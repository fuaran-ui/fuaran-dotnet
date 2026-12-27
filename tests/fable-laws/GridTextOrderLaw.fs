module FableLaws.GridTextOrderLaw

// ============================================================================
//  Law 26 (Phase 3279): a sorted grid's text rows stand in one order on both
//  pipelines, and it is the order the evaluator gives a pipeline that derives
//  `lower` and sorts by it. A runtime's own lower-casing differs from the
//  evaluator's fixed table, and from the next runtime's, so the cases name
//  letters that would move were either pipeline to ask its runtime. Each case
//  states the ascending order, and descending is its reverse.
// ============================================================================

open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer

type GridTextOrderLaw = { Lines: string list; Violations: int }

let private cases: (string * string list) list =
    [ "dotted-i", [ "\u0130a"; "ib" ]
      "final-sigma", [ "\u03bf\u03b4\u03bf\u03c2"; "\u039f\u0394\u039f\u03a3" ]
      "a7cb", [ "\ua7cba"; "\u0265a" ]
      "a7cf", [ "\ua7ceb"; "\ua7cfa" ]
      "above-ffff", [ "\U0001f600"; "\uff21" ]
      "ascii", [ "Acme"; "alpha"; "beta"; "Zed" ]
      "latin", [ "zoo"; "\u00df"; "\u00c9cole"; "\u00e9lan"; "\u017dan" ] ]

let private columns: ColumnErased<unit> list =
    [ { Defaults.columnErased with
          Label = "Name"
          Field = Some "name" } ]

let private sorted (direction: SortDirection) (texts: string list) : string list =
    texts
    |> List.map (fun text -> Map.ofList [ "name", box text ])
    |> GridModel.sortRowsByDescriptor columns (Some(0, direction))
    |> List.map (fun row -> BindingResolver.projectRowFieldString row "name")

let private codeUnits (texts: string list) : string =
    texts
    |> List.map (fun text -> text |> Seq.map (fun c -> string (int c)) |> String.concat ".")
    |> String.concat " "

let gridTextOrderLaw () : GridTextOrderLaw =
    let rows =
        [ for name, ascending in cases do
              for label, direction, given, expected in
                  [ "asc", SortDirection.Asc, List.rev ascending, ascending
                    "desc", SortDirection.Desc, ascending, List.rev ascending ] do
                  let got = sorted direction given
                  let holds = got = expected

                  sprintf "GRID-TEXT-ORDER %s %s %s %s" (if holds then "ok" else "FAIL") name label (codeUnits got),
                  (if holds then 0 else 1) ]

    { Lines = rows |> List.map fst
      Violations = rows |> List.sumBy snd }
