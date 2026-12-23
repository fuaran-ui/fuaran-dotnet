module Fuaran.UI.Tests.Charts3DTests

open System
open System.IO
open System.Reflection
open System.Xml.Linq
open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Charts3D
open Fuaran.UI.Drawing3D
open Fuaran.UI.OpStream.Abstractions
open Fuaran.UI.Renderer
open Fuaran.UI.Tests.Charts3DCases

let private sourceOf (project: string) : string =
    match Fuaran.Tests.CorpusRoot.tryRepoRoot () with
    | Some root -> Path.Combine(root, "src", project)
    | None -> failtest "the sources were not found"

let private attribute (name: string) (element: XElement) : string =
    match element.Attribute(XName.Get name) with
    | null -> ""
    | found -> found.Value

let private text =
    function
    | TextSource.Literal s -> s
    | _ -> ""

let private svg (drawing: DrawingSpec) : string =
    DrawingSvg.render BindingResolver.empty text drawing

/// What a picture is, all of it.
let private wire (node: Node<unit>) : string = CanonicalJson.encodeNode node

let private polygons (drawing: DrawingSpec) =
    drawing.Shapes
    |> List.choose (function
        | Shape.Polygon(points, style) -> Some(points, style)
        | _ -> None)

let private circles (drawing: DrawingSpec) =
    drawing.Shapes
    |> List.choose (function
        | Shape.Circle(x, y, r, style) -> Some(x, y, r, style)
        | _ -> None)

let private literalPaint =
    function
    | Some(Binding.Static(Some p)) -> p
    | _ -> ""

let private style = Fuaran.UI.Charts.ChartStyle.defaults

let private prepared (spec: Chart3DSpec) (data: Data3D) =
    match Lowering.prepare style spec data with
    | Ok prepared -> prepared
    | Error problem -> failtest problem

let private plot: ChartGeometry.Box =
    { X0 = 0.0
      Y0 = 0.0
      X1 = 500.0
      Y1 = 320.0 }

/// Every quarter from above and below, along each axis, and at each end of the pitch.
let private allRound =
    [ for yaw in 0..15 do
          for pitch in [ -1.3; -0.9; -0.4; 0.0; 0.02; 0.4; 0.9; 1.3 ] -> float yaw * Math.PI / 8.0, pitch ]

/// Whether a point is inside a polygon as it is filled.
let private within (points: DrawPoint list) (x: float) (y: float) : bool =
    let mutable winding = 0

    for a, b in List.pairwise (points @ [ List.head points ]) do
        let side = (b.X - a.X) * (y - a.Y) - (x - a.X) * (b.Y - a.Y)

        if a.Y <= y && b.Y > y && side > 0.0 then
            winding <- winding + 1
        elif a.Y > y && b.Y <= y && side < 0.0 then
            winding <- winding - 1

    winding <> 0

/// How far off a triangle is at a place on the canvas, where it covers it.
let private depthAt (corners: (DrawPoint * float) list) (x: float) (y: float) : float option =
    match corners with
    | [ a, da; b, db; c, dc ] ->
        let area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y)

        if abs area < 1e-6 then
            None
        else
            let u = ((b.X - x) * (c.Y - y) - (c.X - x) * (b.Y - y)) / area
            let v = ((c.X - x) * (a.Y - y) - (a.X - x) * (c.Y - y)) / area
            let w = 1.0 - u - v

            if u >= 0.0 && v >= 0.0 && w >= 0.0 then
                Some(1.0 / (u / da + v / db + w / dc))
            else
                None
    | _ -> None

/// A sheet as steep and as uneven as numbers can make it, each cell told by its tip.
let private ragged (seed: int) =
    let random = Random seed
    let n = 9

    let places () =
        Array.init n (fun _ -> 0.2 + random.NextDouble())
        |> Array.scan (+) 0.0
        |> Array.truncate n

    let x, y = places (), places ()

    let values =
        Array.init n (fun _ -> Array.init n (fun _ -> random.NextDouble() * 10.0))

    let axis (title: string) (v: float array) =
        match Lowering.axis style title None v with
        | Ok axis -> axis
        | Error problem -> failtest problem

    let box: AxisBox =
        { X = axis "x" x
          Y = axis "y" y
          Up = axis "z" (Array.concat values)
          Half = AxisBox.sides 1.0 1.0 1.0 }

    let sheet: Lowering.Sheet =
        { Across = x
          Along = y
          At = fun i j -> Some values.[j].[i]
          Place = fun i j v -> AxisBox.place box x.[i] y.[j] v
          Fill = fun _ -> "#000000"
          Ground =
            Some(
                x |> Array.map (fun x -> (AxisBox.place box x y.[0] 0.0).X),
                y |> Array.map (fun y -> (AxisBox.place box x.[0] y 0.0).Z)
            )
          Shaded = false
          Lines = true
          Tip = fun i j _ -> $"{i},{j}" }

    box, sheet, (fun i j -> AxisBox.place box x.[i] y.[j] values.[j].[i])

/// How often the cell seen at the middle of a cell is not the nearest one there, over the ragged
/// sheets from all round, with the cells painted in the order `reorder` leaves them in.
let private wrongCells
    (reorder: ((int * int) * (DrawPoint * float) list) list -> ((int * int) * (DrawPoint * float) list) list)
    =
    let mutable wrong = 0
    let mutable looked = 0

    for seed in 1..3 do
        let box, sheet, place = ragged seed
        let marks = Lowering.sheetMarks sheet

        for yaw, pitch in allRound do
            let view = AxisBox.view box plot yaw pitch

            let painted =
                marks view
                |> List.choose (function
                    | Shape.Polygon(_, style) ->
                        let ij = (style.Tip |> Option.map text |> Option.defaultValue "").Split ','
                        let i, j = int ij.[0], int ij.[1]

                        Some(
                            (i, j),
                            [ i, j; i + 1, j; i + 1, j + 1; i, j + 1 ]
                            |> List.map (fun (i, j) -> AxisBox.onCanvas view (place i j))
                        )
                    | _ -> None)
                |> reorder

            for _, corners in painted do
                let x = corners |> List.averageBy (fun (p, _) -> p.X)
                let y = corners |> List.averageBy (fun (p, _) -> p.Y)

                // A cell bends one way or the other, so each is as near as its nearer half says
                // at the least and as far as its further half at the most.
                let over =
                    painted
                    |> List.choose (fun (_, corners) ->
                        match corners with
                        | [ a; b; c; d ] when within (corners |> List.map fst) x y ->
                            match
                                [ [ a; b; c ]; [ a; c; d ]; [ a; b; d ]; [ b; c; d ] ]
                                |> List.choose (fun t -> depthAt t x y)
                            with
                            | [] -> None
                            | depths -> Some(List.min depths, List.max depths)
                        | _ -> None)

                match List.tryLast over with
                | Some(near, _) ->
                    looked <- looked + 1

                    if over |> List.exists (fun (_, far) -> far < near - 0.005) then
                        wrong <- wrong + 1
                | None -> ()

    Expect.isGreaterThan looked 10_000 "enough places were looked at"
    wrong

[<Tests>]
let tests =
    testList
        "Fuaran.UI.Charts3D"
        [ testList
              "the package"
              [ test "depends on the charts and the 3D lowering, and ships its sources" {
                    let project =
                        Path.Combine(sourceOf "Fuaran.UI.Charts3D", "Fuaran.UI.Charts3D.fsproj")

                    let elements = (XDocument.Load project).Descendants() |> List.ofSeq

                    let included (name: string) =
                        elements
                        |> List.filter (fun e -> e.Name.LocalName = name)
                        |> List.map (fun e -> attribute "Include" e)

                    Expect.equal
                        (included "ProjectReference" |> List.map (fun p -> p.Split('\\') |> Array.last))
                        [ "Fuaran.UI.fsproj"
                          "Fuaran.UI.Charts.fsproj"
                          "Fuaran.UI.Drawing3D.fsproj"
                          "Fuaran.UI.Renderer.Core.fsproj" ]
                        "what it references"

                    Expect.equal (included "PackageReference") [ "FSharp.Core" ] "and no package"

                    Expect.isTrue
                        (elements
                         |> List.exists (fun e -> e.Name.LocalName = "Content" && attribute "PackagePath" e = "fable\\"))
                        "its sources are packed for Fable"
                }

                test "nothing that a document is made of knows of it" {
                    for project in
                        [ "Fuaran.UI"
                          "Fuaran.UI.Charts"
                          "Fuaran.UI.Renderer.Core"
                          "Fuaran.UI.Drawing3D" ] do
                        for file in Directory.GetFiles(sourceOf project, "*.fs*") do
                            if Path.GetExtension file = ".fsproj" then
                                Expect.isFalse
                                    ((File.ReadAllText file).Contains "Charts3D.fsproj")
                                    $"{Path.GetFileName file} does not reference it"

                    let kinds =
                        Reflection.FSharpType.GetUnionCases typeof<ChartKind> |> Array.map _.Name

                    Expect.isFalse
                        (kinds |> Array.exists (fun k -> k.Contains "3D" || k.Contains "Surface"))
                        "no chart kind on the wire is three-dimensional"
                }

                test "it draws no 3D bar, pie or ribbon, and says so" {
                    let names =
                        typeof<Chart3D>.Assembly.GetExportedTypes()
                        |> Array.collect (fun t -> Array.append [| t.Name |] (t.GetMembers() |> Array.map _.Name))
                        |> Array.map _.ToLowerInvariant()

                    for word in [ "bar"; "pie"; "ribbon"; "column"; "donut" ] do
                        // A record of a table has columns; nothing public here is named for one.
                        Expect.isEmpty (names |> Array.filter (fun n -> n.Contains word)) $"no public name has '{word}'"

                    let description =
                        (XDocument.Load(Path.Combine(sourceOf "Fuaran.UI.Charts3D", "Fuaran.UI.Charts3D.fsproj")))
                            .Descendants(XName.Get "Description")
                        |> Seq.head

                    Expect.stringContains description.Value "no 3D bar, pie or ribbon" "the package's own words"
                } ]

          testList
              "what is drawn"
              [ test "the third axis is up, the first right and the second away" {
                    let box = (prepared yieldSpec (surface 5)).Box
                    let at x y z = AxisBox.place box x y z
                    Expect.isGreaterThan (at 0.0 10.0 60.0).Y (at 0.0 10.0 50.0).Y "a higher value is higher"
                    Expect.isGreaterThan (at 30.0 10.0 50.0).X (at 0.0 10.0 50.0).X "more of the first is further right"
                    Expect.isLessThan (at 0.0 30.0 50.0).Z (at 0.0 10.0 50.0).Z "more of the second is further off"

                    let turned =
                        Vec3.cross
                            (Vec3.sub (at 1.0 10.0 50.0) (at 0.0 10.0 50.0))
                            (Vec3.sub (at 0.0 11.0 50.0) (at 0.0 10.0 50.0))

                    Expect.isGreaterThan turned.Y 0.0 "and no mirror was made of the data"
                }

                test "from where the author stands, what rises is seen to rise" {
                    let chart = prepared yieldSpec (surface 5)
                    let view = AxisBox.view chart.Box plot yieldSpec.Yaw yieldSpec.Pitch

                    let y a b c =
                        (AxisBox.onCanvas view (AxisBox.place chart.Box a b c) |> fst).Y

                    for a, b in [ 0.0, 10.0; 60.0, 10.0; 60.0, 40.0; 0.0, 40.0 ] do
                        Expect.isLessThan (y a b 80.0) (y a b 45.0 - 30.0) "a value is well above a lower one"

                    Expect.isLessThan (y 60.0 10.0 50.0) (y 0.0 10.0 50.0) "along the first axis the floor rises"
                    Expect.isLessThan (y 0.0 40.0 50.0) (y 0.0 10.0 50.0) "and along the second"
                }

                test "a cell is hidden by a nearer one and by nothing else, from all round" {
                    Expect.equal (wrongCells id) 0 "every place shows the nearest cell"

                    let byMeanDepth cells =
                        cells |> List.sortBy (fun (_, corners) -> -(corners |> List.averageBy snd))

                    Expect.isGreaterThan
                        (wrongCells byMeanDepth)
                        100
                        "which an order by each cell's middle does not do, so this can tell"
                }

                test "the walls are behind the data and the words are outside the box, from all round" {
                    let chart = prepared yieldSpec (surface 5)
                    let box = chart.Box

                    let corners =
                        [ for x in [ -1.0; 1.0 ] do
                              for y in [ -1.0; 1.0 ] do
                                  for z in [ -1.0; 1.0 ] ->
                                      Vec3.create (x * box.Half.X) (y * box.Half.Y) (z * box.Half.Z) ]

                    for yaw, pitch in allRound do
                        let view = AxisBox.view box plot yaw pitch
                        let far corner = Vec3.length (Vec3.sub corner view.Eye)

                        let nearest = corners |> List.sortBy far
                        let near, _ = AxisBox.onCanvas view nearest.[0]
                        // Seen square on, two corners are as near as one another, and one is a wall's.
                        let alone = far nearest.[1] - far nearest.[0] > 1e-6

                        let ends =
                            AxisBox.walls style box view
                            |> List.collect (function
                                | Shape.Curve(commands, _) ->
                                    commands
                                    |> List.choose (function
                                        | CurveCommand.MoveTo p
                                        | CurveCommand.LineTo p -> Some p
                                        | _ -> None)
                                | _ -> [])

                        Expect.isFalse
                            (alone && List.contains near ends)
                            $"no wall meets the nearest corner at {yaw}, {pitch}"

                        let seen = corners |> List.map (AxisBox.onCanvas view >> fst)

                        for label in AxisBox.words style box view do
                            match label with
                            | Shape.Label(x, y, TextSource.Literal t, drawn) ->
                                let wide, tall = TextMetrics.width drawn.FontSize.Value t, drawn.FontSize.Value

                                let left, right, top, foot =
                                    x - wide / 2.0, x + wide / 2.0, y - tall * 0.8, y + tall * 0.2

                                Expect.isTrue
                                    (left >= 0.0 && right <= 500.0 && top >= -2.0 && foot <= 322.0)
                                    $"'{t}' is on the canvas at {yaw}, {pitch}"

                                // Some line has every corner of the box on one side and all the words on the other.
                                let apart =
                                    seq { 0..359 }
                                    |> Seq.exists (fun d ->
                                        let a = float d * Math.PI / 180.0
                                        let along (px, py) = px * cos a + py * sin a
                                        let boxMost = seen |> List.map (fun p -> along (p.X, p.Y)) |> List.max

                                        let least =
                                            [ left, top; right, top; left, foot; right, foot ]
                                            |> List.map along
                                            |> List.min

                                        least >= boxMost)

                                Expect.isTrue apart $"'{t}' is outside the box at {yaw}, {pitch}"
                            | _ -> failtest "a word is a label"
                }

                test "every axis is named, except one that is seen end on" {
                    for name, spec, data in
                        [ "surface", yieldSpec, surface 5
                          "slice", sliceSpec, Data3D.Slice(ball 7, SliceAcross.Z, 3) ] do
                        let chart = prepared spec data
                        let mutable short = 0

                        for yaw, pitch in allRound do
                            let titles =
                                AxisBox.words style chart.Box (AxisBox.view chart.Box plot yaw pitch)
                                |> List.filter (function
                                    | Shape.Label(_, _, TextSource.Literal t, _) -> t.EndsWith ")"
                                    | _ -> false)

                            Expect.isGreaterThanOrEqual titles.Length 2 $"{name} at {yaw}, {pitch}"

                            if titles.Length = 2 && abs pitch >= 0.4 && abs pitch < 1.0 then
                                short <- short + 1

                        Expect.equal short 0 $"{name}: all three wherever none is end on"
                }

                test "a value's colour is a stop of the ramp, never lightened or darkened" {
                    let spec = yieldSpec.WithScale(ChartScale.Sequential(Some 0.0, Some 100.0))
                    let cells = (Chart3D.Create(spec, surface 12)).Drawing |> polygons
                    Expect.equal cells.Length 121 "a cell between each four readings"

                    for _, drawn in cells do
                        Expect.contains style.SequentialRamp (literalPaint drawn.Fill) "a stop"

                    let slice = Chart3D.Create(sliceSpec, Data3D.Slice(ball 15, SliceAcross.Y, 7))

                    for _, drawn in polygons slice.Drawing do
                        Expect.contains
                            style.DivergingRamp
                            (literalPaint drawn.Fill)
                            "a slice's are either side of zero"
                }

                test "one colour is shaded for its form and has no key" {
                    let shaded = (Chart3D.Create(yieldSpec.WithShading "#4477aa", surface 12)).Drawing

                    let fills =
                        polygons shaded |> List.map (snd >> _.Fill >> literalPaint) |> List.distinct

                    Expect.isGreaterThan fills.Length 5 "lighter and darker"

                    Expect.isFalse
                        (shaded.Shapes
                         |> List.exists (function
                             | Shape.Rectangle _ -> true
                             | _ -> false))
                        "no ramp keys it"
                }

                test "a slice is flat, crosses the box where it was taken and is lined where the distance is zero" {
                    for across, layer in [ SliceAcross.X, 6; SliceAcross.Y, 7; SliceAcross.Z, 9 ] do
                        let chart = Chart3D.Create(sliceSpec, Data3D.Slice(ball 15, across, layer))
                        Expect.isNone chart.Problem "it is drawn"
                        Expect.equal (polygons chart.Drawing).Length 196 "all its cells"

                        let curves =
                            chart.Drawing.Shapes
                            |> List.choose (function
                                | Shape.Curve(c, _) -> Some c.Length
                                | _ -> None)

                        Expect.equal curves.Length 3 "the walls' lines, the walls' edges and the line at zero"
                        Expect.isGreaterThan (List.last curves) 20 "which goes round the solid"

                    let grid = ball 15

                    let clear =
                        { grid with
                            Distances = grid.Distances |> Array.map (fun d -> abs d + 1.0) }

                    let outside = Chart3D.Create(sliceSpec, Data3D.Slice(clear, SliceAcross.Z, 7))
                    Expect.stringContains outside.Summary "No place is inside" "and no line where nothing is inside"
                    Expect.isFalse ((svg outside.Drawing).Contains "line: 0") "nor a word of one"
                }

                test "points are painted furthest first, and nearer ones larger" {
                    let spec = sampleSpec
                    let data = scatter 300
                    let chart = prepared spec (Data3D.Points data)

                    for yaw, pitch in allRound do
                        let view = AxisBox.view chart.Box plot yaw pitch

                        let radii =
                            chart.Marks view
                            |> List.choose (function
                                | Shape.Circle(_, _, r, _) -> Some r
                                | _ -> None)

                        Expect.equal radii.Length data.Length "each of them once"
                        Expect.sequenceEqual radii (List.sort radii) "from the furthest"
                } ]

          testList
              "what is missing and what is withheld"
              [ test "is a hole, and a reading alone among holes is a dot" {
                    let whole = (Chart3D.Create(yieldSpec, surface 13)).Drawing
                    let chart = Chart3D.Create(yieldSpec, holed)
                    // One missing reading takes four cells, two side by side withheld take six, and a
                    // corner of three by three takes the nine cells that touch it, with a dot in it.
                    Expect.equal (polygons whole).Length 144 "whole"
                    Expect.equal (polygons chart.Drawing).Length (144 - 4 - 6 - 9) "with its holes"
                    Expect.equal (circles chart.Drawing).Length 1 "the reading with no cell"
                    Expect.stringContains chart.Summary "2 values withheld. 9 values missing" "and it is said"

                    Expect.stringContains (svg chart.Drawing) "2 values withheld, 9 values missing" "under the plot too"
                }

                test "a withheld point is counted, and nothing says a word of it" {
                    let spec = sampleSpec

                    let withSecret (secret: Point) =
                        Chart3D.Create(spec, Data3D.Points(Array.append (scatter 20) [| secret.Withhold() |]))

                    let one =
                        withSecret ((Point.At(999.0, -77.0, 1234.5).WithValue 5555.0).WithName "Alice")

                    let other = withSecret (Point.At(1.0, 1.0, 1.0))

                    Expect.equal
                        (svg (one.DrawingAt(1.0, 0.3)))
                        (svg (other.DrawingAt(1.0, 0.3)))
                        "one picture, whatever is withheld"

                    Expect.equal one.Summary other.Summary "one summary"
                    Expect.stringContains one.Summary "1 point withheld" "which counts it"
                    Expect.equal one.Table.Value.Rows other.Table.Value.Rows "one table"
                    Expect.equal (List.last one.Table.Value.Rows) (List.replicate 5 "withheld") "whose row says so"
                }

                test "a point with no place is counted and one with no colour is a ring" {
                    let chart =
                        Chart3D.Create(
                            sampleSpec,
                            Data3D.Points(
                                Array.append (scatter 5) [| Point.At(nan, 1.0, 1.0); Point.At(1.0, 1.0, 1.0) |]
                            )
                        )

                    Expect.stringContains
                        chart.Summary
                        "1 point without a place. 1 point with no colour"
                        "both are said"

                    let rings =
                        circles chart.Drawing
                        |> List.filter (fun (_, _, _, s) -> literalPaint s.Fill = "none")

                    Expect.equal rings.Length 1 "one ring"
                    Expect.equal (circles chart.Drawing).Length 6 "of six points"
                }

                test "nothing to draw is said, never an empty box" {
                    let x, y, values = hill 4

                    for name, data in
                        [ "all missing", Data3D.SurfaceOf(x, y, values |> Array.map (Array.map (fun _ -> nan)))
                          "all withheld",
                          Data3D.Surface(x, y, values |> Array.map (Array.map (fun _ -> Reading.Withheld)))
                          "no points", Data3D.Points [||]
                          "a withheld point", Data3D.Points [| Point.At(1.0, 2.0, 3.0).Withhold() |] ] do
                        let chart = Chart3D.Create(yieldSpec.WithTurning "v", data)
                        Expect.isSome chart.Problem name
                        Expect.isNone chart.Table name
                        Expect.isEmpty chart.StateKeys name
                        Expect.isNone chart.Drawing.Manipulation $"{name}: nothing to turn"
                        Expect.stringContains (svg chart.Drawing) "Chart not rendered: there is no" name
                } ]

          testList
              "limits"
              [ test "the largest of each is drawn whole, and one past it is refused with its number" {
                    let largest = Chart3D.Create(yieldSpec, surface 51)
                    Expect.equal (polygons largest.Drawing).Length Chart3DLimits.MaxCells "every cell"

                    let crowd =
                        Chart3D.Create(sampleSpec, Data3D.Points(scatter Chart3DLimits.MaxPoints))

                    Expect.equal (circles crowd.Drawing).Length Chart3DLimits.MaxPoints "every point"

                    for drawing in [ largest.Drawing; crowd.Drawing ] do
                        Expect.isLessThan drawing.Shapes.Length Limits.maxPrimitives "with its box and its words"

                    Expect.equal
                        (Chart3D.Create(yieldSpec, surface 52)).Problem
                        (Some "Chart not rendered: 2601 cells exceeds the limit of 2500.")
                        "a surface"

                    Expect.equal
                        (Chart3D.Create(sampleSpec, Data3D.Points(scatter 2501))).Problem
                        (Some "Chart not rendered: 2501 points exceeds the limit of 2500.")
                        "a cloud"

                    Expect.isSome (Chart3D.Create(sliceSpec, Data3D.Slice(ball 52, SliceAcross.X, 0))).Problem "a slice"
                }

                test "the largest is short enough to be sent as text, however long its words" {
                    let long = String('&', 400)
                    let spec = Chart3DSpec.Titled(long, long, long, long).WithColourTitle long
                    let x, y, values = hill 51
                    let far = values |> Array.map (Array.map (fun v -> v * 1.234567e280))

                    let crowd =
                        scatter 2500
                        |> Array.map (fun p ->
                            { p.WithName long with
                                X = p.X * 1.234567e200 })

                    for data in
                        [ Data3D.SurfaceOf(x, y, far)
                          Data3D.Points crowd
                          surface 51
                          Data3D.Points(scatter 2500) ] do
                        let chart = Chart3D.Create(spec, data)
                        Expect.isNone chart.Problem "it is drawn"
                        let length = (svg chart.Drawing).Length
                        Expect.isLessThan length DrawingSvg.defaultMaxOutputChars "under what a page is sent"
                        Expect.isGreaterThan length 100_000 "and it is there"
                }

                test "what cannot be drawn is refused in words, and nothing throws" {
                    let x, y, values = hill 4
                    let grid = ball 4

                    for part, data in
                        [ "2 rows of readings for 4", Data3D.SurfaceOf(x, y, Array.truncate 2 values)
                          "row 1 has 3 readings for 4", Data3D.SurfaceOf(x, y, values |> Array.map (Array.truncate 3))
                          "fewer than two places",
                          Data3D.SurfaceOf([| 1.0 |], y, values |> Array.map (Array.truncate 1))
                          "fewer than two places", Data3D.SurfaceOf([||], [||], [||])
                          "do not rise", Data3D.SurfaceOf(Array.rev x, y, values)
                          "is no number", Data3D.SurfaceOf([| 0.0; 1.0; 2.0; infinity |], y, values)
                          "too large", Data3D.SurfaceOf([| -1.7e308; 0.0; 1.0; 1.7e308 |], y, values)
                          "too close together",
                          Data3D.SurfaceOf([| 1e17; 1e17 + 16.0; 1e17 + 32.0; 1e17 + 48.0 |], y, values)
                          "there are 5 distances",
                          Data3D.Slice(
                              { grid with
                                  Distances = Array.truncate 5 grid.Distances },
                              SliceAcross.X,
                              0
                          )
                          "no layer 4 of 4", Data3D.Slice(grid, SliceAcross.X, 4)
                          "no layer -1", Data3D.Slice(grid, SliceAcross.Z, -1) ] do
                        let chart = Chart3D.Create(yieldSpec, data)

                        match chart.Problem with
                        | Some problem -> Expect.stringContains problem part "why"
                        | None ->
                            // Numbers close together may still have an axis; then all of it is drawn.
                            Expect.equal part "too close together" "it was drawn"

                        Expect.isNonEmpty chart.Drawing.Shapes "and something is shown"

                    Expect.isSome
                        (Chart3D.Create(yieldSpec.WithShading "red\"/><script>", surface 4)).Problem
                        "no paint but a colour"

                    let flat =
                        Chart3D.Create(
                            yieldSpec,
                            Data3D.SurfaceOf(x, y, values |> Array.map (Array.map (fun _ -> 5.0)))
                        )

                    Expect.equal (polygons flat.Drawing).Length 9 "one value everywhere is a flat sheet"

                    Expect.isNone
                        (Chart3D.Create(sampleSpec, Data3D.Points [| Point.At(1.0, 2.0, 3.0) |])).Problem
                        "one point is a cloud"
                }

                test "a scene says what it holds past the 3D lowering's limits" {
                    let mark = Primitive3D.Point3D(Vec3.zero, 1.0, Style3D.defaults)

                    let line n =
                        Primitive3D.Polyline3D(List.replicate n Vec3.zero, Style3D.defaults)

                    let scene primitives =
                        Scene3D.create Limits.defaultViewBox primitives

                    let cut primitives = Scene3D.cut (scene primitives)
                    Expect.equal (cut []) { Primitives = 0; Points = 0 } "nothing"

                    Expect.equal
                        (cut (List.replicate Limits.maxPrimitives mark))
                        { Primitives = 0; Points = 0 }
                        "at the limit"

                    let past = List.replicate (Limits.maxPrimitives + 7) mark
                    Expect.equal (cut past) { Primitives = 7; Points = 0 } "past it"

                    Expect.equal
                        (Project.project Camera3D.defaults (scene past)).Shapes.Length
                        Limits.maxPrimitives
                        "which is what is not drawn"

                    Expect.equal
                        (cut
                            [ line (Limits.maxPolylinePoints + 3)
                              Primitive3D.Polygon3D(
                                  List.replicate (Limits.maxPolygonVertices + 2) Vec3.zero,
                                  Style3D.defaults
                              ) ])
                        { Primitives = 0; Points = 5 }
                        "points too"
                } ]

          testList
              "turning"
              [ test "is off until it is asked for" {
                    let chart = Chart3D.Create(yieldSpec, surface 5)
                    Expect.isNone chart.Drawing.Manipulation "a still picture"
                    Expect.isEmpty chart.StateKeys "and no state"

                    Expect.equal
                        (wire (chart.NodeFrom("a", fun _ -> Some 1.0)))
                        (wire (chart.Node "a"))
                        "whatever a state says"

                    for key in [ ""; "  "; "fuaran.host.view" ] do
                        let chart = Chart3D.Create(yieldSpec.WithTurning key, surface 5)

                        Expect.equal
                            chart.Drawing.Manipulation.IsSome
                            (not chart.StateKeys.IsEmpty)
                            "keys and turning go together"

                        if key.Trim() = "" then
                            Expect.isEmpty chart.StateKeys "a blank key is none"
                }

                test "starts where the author stands and stops short of the poles" {
                    let chart =
                        Chart3D.Create((yieldSpec.WithView(0.25, 9.0)).WithTurning "view", surface 5)

                    Expect.equal chart.StateKeys [ "view.yaw"; "view.pitch" ] "its two keys"
                    let turning = chart.Drawing.Manipulation.Value
                    let x, y = turning.X.Value, turning.Y.Value
                    Expect.equal (x.StateKey, x.Initial) ("view.yaw", Some 0.25) "round"
                    Expect.equal (x.Min, x.Max) (None, None) "without end"

                    Expect.equal
                        (y.StateKey, y.Initial, y.Min, y.Max)
                        ("view.pitch", Some 1.3, Some -1.3, Some 1.3)
                        "up and down"

                    Expect.isTrue
                        (turning.Reset && turning.Zoom.IsNone && turning.PanX.IsNone)
                        "and back, and nothing else"
                    // Dragging right by `d` adds `d * Sensitivity`: the front of the box follows it.
                    let box = (prepared yieldSpec (surface 5)).Box

                    let front yaw pitch =
                        (AxisBox.onCanvas (AxisBox.view box plot yaw pitch) (Vec3.create 0.0 0.0 box.Half.Z)
                         |> fst)

                    Expect.isGreaterThan
                        (front (0.25 + x.Sensitivity.Value * 40.0) 0.5).X
                        (front 0.25 0.5).X
                        "the front follows a drag right"

                    Expect.isGreaterThan (0.5 + y.Sensitivity.Value * 40.0) 0.5 "a drag down looks from higher"
                }

                test "shows the picture the state says, and the author's where it says nothing" {
                    let chart = Chart3D.Create(yieldSpec.WithTurning "view", surface 5)

                    let from values =
                        wire (chart.NodeFrom("a", (fun key -> Map.tryFind key (Map.ofList values))))

                    Expect.equal (from []) (wire (chart.Node "a")) "nothing"

                    Expect.equal
                        (from [ "view.yaw", 1.5; "view.pitch", 0.2 ])
                        (wire (chart.NodeAt("a", 1.5, 0.2)))
                        "both"

                    Expect.equal (from [ "view.yaw", 1.5 ]) (wire (chart.NodeAt("a", 1.5, 0.5))) "one"
                    Expect.equal (from [ "view.yaw", nan; "view.pitch", infinity ]) (wire (chart.Node "a")) "no number"
                    Expect.equal (from [ "view.pitch", 50.0 ]) (wire (chart.NodeAt("a", -0.6, 1.3))) "past the pole"
                    Expect.notEqual (from [ "view.yaw", 1.5 ]) (wire (chart.Node "a")) "and they are not one picture"
                }

                test "a page with no script shows one picture of it, named and described" {
                    let chart = Chart3D.Create(yieldSpec, surface 5)

                    let html =
                        Fuaran.UI.Renderer.Server.Render.render BindingResolver.empty (chart.Node "yield")

                    Expect.stringContains html "Crop yield by water and nitrogen" "its title"
                    Expect.stringContains html chart.Summary "its summary"
                    Expect.isFalse (html.Contains "tabindex") "and no tab stop"
                } ]

          testList
              "in words"
              [ test "the summary gives the extremes and where they are" {
                    let x, y = [| 0.0; 1.0; 2.0 |], [| 10.0; 20.0 |]

                    let chart =
                        Chart3D.Create(
                            Chart3DSpec.Titled("T", "East", "North", "Height"),
                            Data3D.SurfaceOf(x, y, [| [| 1.0; 2.0; 3.0 |]; [| 4.0; -5.5; 3.5 |] |])
                        )

                    Expect.equal
                        chart.Summary
                        "Surface of Height over East and North, 3 by 2 readings. Highest 4 at East 0, North 20. Lowest -5.5 at East 1, North 20."
                        "in full"

                    Expect.equal
                        (chart.Drawing.Description |> Option.map text)
                        (Some chart.Summary)
                        "which describes the drawing"

                    let table = chart.Table.Value
                    Expect.equal table.Columns [ "East"; "North"; "Height" ] "the table's columns"
                    Expect.equal table.Rows.[4] [ "1"; "20"; "-5.5" ] "and a row of it"
                    Expect.equal table.RowCount 6 "and how many"
                }

                test "a long table is cut where a chart's is, and says how long it was" {
                    let table = (Chart3D.Create(yieldSpec, surface 40)).Table.Value
                    Expect.equal table.Rows.Length Fuaran.UI.Charts.tableRowLimit "cut"
                    Expect.equal table.RowCount 1600 "of"
                }

                test "numbers are written as each axis says" {
                    let spec = yieldSpec.WithFormats(None, None, Some(Format.Percent(Some 1)))
                    let x, y, values = hill 5

                    let chart =
                        Chart3D.Create(
                            spec,
                            Data3D.SurfaceOf(x, y, values |> Array.map (Array.map (fun v -> v / 100.0)))
                        )

                    Expect.stringContains chart.Summary "%" "in the summary"
                    Expect.stringContains (svg chart.Drawing) "%</text>" "and on the axis"
                } ]

          test "one camera gives one picture on both pipelines" {
              Expect.sequenceEqual (Charts3DCases.lines ()) Charts3DCases.expected "the lines the Fable law prints too"
          } ]
