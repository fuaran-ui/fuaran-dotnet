namespace Fuaran.UI.Charts3D

open System
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Drawing3D
open Fuaran.UI.Renderer

/// The most one picture draws. Each is under the most primitives `Fuaran.UI.Drawing3D` lowers
/// from one scene, with room for the box, its ticks and its words, and keeps the picture under
/// the size a page with no script is sent as text. Data past a limit is refused with its number,
/// never drawn in part.
[<RequireQualifiedAccess>]
module Chart3DLimits =
    /// The most cells of a surface or a slice, a cell being the ground between four readings.
    [<Literal>]
    let MaxCells = 2_500

    /// The most points of a cloud.
    [<Literal>]
    let MaxPoints = 2_500

    /// How far above or below the floor, in radians, a picture is seen from at most.
    [<Literal>]
    let MaxPitch = AxisBox.MaxPitch

/// What is worked out once, whatever the camera.
type internal Prepared =
    {
        Title: TextSource option
        Summary: string
        Table: Accessibility.ChartTable
        Box: AxisBox
        /// The lines of words under the plot.
        Note: string list
        /// The colour scale, and a value on it in words.
        Key: (Charts.ColourScale * (float -> string)) option
        /// The data as a view shows it, in the order it is painted.
        Marks: View -> Shape list
    }

module internal Lowering =
    let private steadyDepth (depth: float) : float = floor (depth * 1e5 + 0.5)

    let private solid (fill: string) (stroke: string) (width: float) (tip: string) : DrawStyle =
        { Defaults.drawStyle with
            Fill = Some(Binding.Static(Some fill))
            Stroke = Some(Binding.Static(Some stroke))
            StrokeWidth = Some(Binding.Static(Some width))
            Tip = if tip = "" then None else Some(TextSource.Literal tip) }

    /// The most characters the words of a picture's marks come to. Past it none has any: they are
    /// in the table, and a picture too long to send is no picture.
    [<Literal>]
    let private MostTipText = 300_000

    /// What each mark says when it is pointed at, or nothing where there is too much to say.
    let private tips (count: int) (tip: int -> string) : int -> string =
        let words = Array.init count tip

        if words |> Array.sumBy _.Length > MostTipText then
            fun _ -> ""
        else
            fun k -> words.[k]

    let private counted (count: int) (one: string) (many: string) : string list =
        if count = 0 then []
        elif count = 1 then [ "1 " + one ]
        else [ string count + " " + many ]

    let axis
        (style: Charts.ChartStyle)
        (title: string)
        (format: Format option)
        (values: float array)
        : Result<Axis, string> =
        let low, high, step, ticks =
            Charts.Parts.axis style.TargetTickCount (Array.min values) (Array.max values)

        if Limits.isFinite low && Limits.isFinite high && high > low && ticks.Length < 32 then
            Ok
                { Title = title
                  Low = low
                  High = high
                  Ticks = ticks |> List.map (fun v -> v, Charts.Parts.tickText format step v) }
        else
            Error(
                "the values of "
                + title
                + " are too large, or too close together, to draw on an axis"
            )

    /// The value a cell is drawn in: the mean of its corners.
    let private middle (a: float) (b: float) (c: float) (d: float) : float = a / 4.0 + b / 4.0 + c / 4.0 + d / 4.0

    /// A flat or a raised sheet of readings over a grid.
    [<NoComparison; NoEquality>]
    type Sheet =
        {
            Across: float array
            Along: float array
            /// The reading at `Across.[i]`, `Along.[j]`, or none.
            At: int -> int -> float option
            /// Where that reading stands.
            Place: int -> int -> float -> Vec3
            Fill: float -> string
            Shaded: bool
            Lines: bool
            Tip: int -> int -> float -> string
            /// Where its columns and its rows stand along the world's X and Z, where it stands
            /// over the ground; none where it is flat and nothing in it hides anything else.
            Ground: (float array * float array) option
        }

    /// The cells of one side of a grid, those furthest from the eye first. A cell is behind
    /// another only where it is no nearer along either side, so painting by this order along
    /// both sides hides exactly what is behind, however steep the sheet: a surface is one value
    /// over each place, and a line of sight that has gone under it does not come back over.
    let private farToNear (edges: float array) (eye: float) : int array =
        [| 0 .. edges.Length - 2 |]
        |> Array.sortBy (fun i ->
            let lo, hi = min edges.[i] edges.[i + 1], max edges.[i] edges.[i + 1]
            -(max 0.0 (max (lo - eye) (eye - hi))), i)

    let sheetMarks (sheet: Sheet) : View -> Shape list =
        let nu, nv = sheet.Across.Length, sheet.Along.Length
        let values = Array.init nv (fun j -> Array.init nu (fun i -> sheet.At i j))

        let places =
            values
            |> Array.mapi (fun j row -> row |> Array.mapi (fun i v -> v |> Option.map (sheet.Place i j)))

        // A cell is drawn where all four of its corners are read; elsewhere there is a hole.
        let cells =
            Array.init (nv - 1) (fun j ->
                Array.init (nu - 1) (fun i ->
                    match values.[j].[i], values.[j].[i + 1], values.[j + 1].[i + 1], values.[j + 1].[i] with
                    | Some a, Some b, Some c, Some d ->
                        let mean = middle a b c d
                        let fill = sheet.Fill mean

                        let normal =
                            if sheet.Shaded then
                                Vec3.cross
                                    (Vec3.sub places.[j + 1].[i + 1].Value places.[j].[i].Value)
                                    (Vec3.sub places.[j + 1].[i].Value places.[j].[i + 1].Value)
                            else
                                Vec3.zero

                        Some(fill, normal, mean)
                    | _ -> None))

        let tip =
            tips ((nu - 1) * (nv - 1)) (fun k ->
                let i, j = k % (nu - 1), k / (nu - 1)

                match cells.[j].[i] with
                | Some(_, _, mean) -> sheet.Tip i j mean
                | None -> "")

        let drawn i j =
            i >= 0 && j >= 0 && i < nu - 1 && j < nv - 1 && cells.[j].[i].IsSome

        // A reading with a hole on every side of it is in no cell, and is drawn as a dot.
        let alone =
            values
            |> Array.mapi (fun j row ->
                row
                |> Array.mapi (fun i v ->
                    v.IsSome
                    && not (drawn i j || drawn (i - 1) j || drawn i (j - 1) || drawn (i - 1) (j - 1))))

        fun view ->
            let seen =
                places |> Array.map (Array.map (Option.map (AxisBox.onCanvas view >> fst)))

            let paint (fill: string) (normal: Vec3) =
                if sheet.Shaded then
                    let toCamera = Vec3.sub (view.Camera.Orient normal) (view.Camera.Orient Vec3.zero)

                    let light = Project.directionalIntensity Scene3D.defaultLightDirection toCamera true

                    Project.shadeColor (floor (light * 1000.0 + 0.5) / 1000.0) fill
                else
                    fill

            let rows, columns =
                match sheet.Ground with
                | Some(across, along) -> farToNear along view.Eye.Z, farToNear across view.Eye.X
                | None -> [| 0 .. nv - 2 |], [| 0 .. nu - 2 |]

            [ for j in rows do
                  for i in columns do
                      match cells.[j].[i] with
                      | Some(fill, normal, _) ->
                          let fill = paint fill normal
                          let edge = if sheet.Lines then Project.shadeColor 0.7 fill else fill

                          yield
                              Shape.Polygon(
                                  [ seen.[j].[i].Value
                                    seen.[j].[i + 1].Value
                                    seen.[j + 1].[i + 1].Value
                                    seen.[j + 1].[i].Value ],
                                  solid fill edge 0.5 (tip (j * (nu - 1) + i))
                              )
                      | None ->
                          // A dot belongs to one of the holes round it.
                          for dj in 0..1 do
                              for di in 0..1 do
                                  let ownI, ownJ = min (i + di) (nu - 2), min (j + dj) (nv - 2)

                                  if ownI = i && ownJ = j && alone.[j + dj].[i + di] then
                                      let v = values.[j + dj].[i + di].Value
                                      let at = seen.[j + dj].[i + di].Value
                                      let fill = sheet.Fill v

                                      yield
                                          Shape.Circle(at.X, at.Y, 2.5, solid fill (Project.shadeColor 0.7 fill) 0.5 "") ]

    /// The line where a sheet of distances is zero, cell by cell, as pairs of places.
    let zeroLine (sheet: Sheet) : (Vec3 * Vec3) list =
        let place (i: int) (j: int) = sheet.Place i j 0.0

        /// Where the distance is zero between two neighbours on either side of it.
        let between (i0, j0, a: float) (i1, j1, b: float) =
            let t = a / (a - b)
            Vec3.add (place i0 j0) (Vec3.scale t (Vec3.sub (place i1 j1) (place i0 j0)))

        [ for j in 0 .. sheet.Along.Length - 2 do
              for i in 0 .. sheet.Across.Length - 2 do
                  match sheet.At i j, sheet.At (i + 1) j, sheet.At (i + 1) (j + 1), sheet.At i (j + 1) with
                  | Some a, Some b, Some c, Some d ->
                      let corners = [| i, j, a; i + 1, j, b; i + 1, j + 1, c; i, j + 1, d |]

                      let inside (_, _, v: float) = v < 0.0

                      let crossing k =
                          let from, till = corners.[k], corners.[(k + 1) % 4]

                          if inside from <> inside till then
                              Some(between from till)
                          else
                              None

                      match List.choose crossing [ 0; 1; 2; 3 ] with
                      | [ p; q ] -> yield p, q
                      | [ p; q; r; s ] ->
                          // Opposite corners are inside: the middle says whether they are joined.
                          if (middle a b c d < 0.0) = (a < 0.0) then
                              yield p, q
                              yield r, s
                          else
                              yield s, p
                              yield q, r
                      | _ -> ()
                  | _ -> () ]

    let private highestAndLowest (values: (float * 'at) list) : ((float * 'at) * (float * 'at)) option =
        match values with
        | [] -> None
        | _ -> Some(values |> List.maxBy fst, values |> List.minBy fst)

    /// Rising and finite, with two places at least.
    let private gridSide (name: string) (places: float array) : string option =
        if places.Length < 2 then
            Some(name + " has fewer than two places")
        elif places |> Array.exists (Limits.isFinite >> not) then
            Some("a place of " + name + " is no number")
        elif places |> Array.pairwise |> Array.exists (fun (a, b) -> a >= b) then
            Some("the places of " + name + " do not rise")
        else
            None

    let private named (title: string) (fallback: string) : string = if title = "" then fallback else title

    let private tooMany (what: string) (count: int) (limit: int) : string =
        $"{count} {what} exceeds the limit of {limit}"

    let private hex (c: char) =
        (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')

    let private scaleOf (style: Charts.ChartStyle) (scale: ChartScale option) (format: Format option) values =
        let scale = Charts.Parts.colourScale style scale values
        let _, _, step, _ = Charts.Parts.axis style.TargetTickCount scale.Low scale.High
        scale, Charts.Parts.tickText format step

    /// A cell's own value in words: a mean, so to a hundredth of the step its axis is ticked by.
    let private meanText
        (style: Charts.ChartStyle)
        (format: Format option)
        (low: float)
        (high: float)
        : float -> string =
        let _, _, step, _ = Charts.Parts.axis style.TargetTickCount low high
        Charts.Parts.tickText format (step / 100.0)

    let private fillOf (scale: Charts.ColourScale) (v: float) : string =
        if scale.Ramp.Length = 0 then
            "none"
        else
            scale.Ramp.[scale.BinOf v]

    let private table (spec: Chart3DSpec) (what: string) (columns: string list) (rows: string list seq) count =
        { Caption = spec.Title |> Option.defaultValue (TextSource.Literal(what + " data"))
          Columns = columns
          Fields = columns
          Rows = rows |> Seq.truncate Charts.tableRowLimit |> List.ofSeq
          RowCount = count }
        : Accessibility.ChartTable

    let private sentence (clauses: string list) : string = String.concat ". " clauses + "."

    let private refuseIf (problem: string option) : Result<unit, string> =
        match problem with
        | Some words -> Error words
        | None -> Ok()

    // ── The three pictures ──────────────────────────────────────────────────────

    let private surface (style: Charts.ChartStyle) (spec: Chart3DSpec) (x: float array) (y: float array) readings =
        let xName, yName, name =
            named spec.XTitle "X", named spec.YTitle "Y", named spec.ValueTitle "Value"

        let shapeProblem =
            [ gridSide xName x
              gridSide yName y
              (if Array.length readings <> y.Length then
                   Some $"there are {Array.length readings} rows of readings for {y.Length} places of {yName}"
               else
                   None)
              readings
              |> Array.tryFindIndex (fun (row: Reading array) -> row.Length <> x.Length)
              |> Option.map (fun j ->
                  $"row {j + 1} has {readings.[j].Length} readings for {x.Length} places of {xName}")
              (let cells = (x.Length - 1) * (y.Length - 1)

               if cells > Chart3DLimits.MaxCells then
                   Some(tooMany "cells" cells Chart3DLimits.MaxCells)
               else
                   None)
              (match spec.Paint with
               | SurfacePaint.Shaded colour when
                   not (colour.Length = 7 && colour.[0] = '#' && colour.Substring 1 |> Seq.forall hex)
                   ->
                   Some "the colour to shade it in is not #rrggbb"
               | _ -> None) ]
            |> List.tryPick id

        refuseIf shapeProblem
        |> Result.bind (fun () ->
            let at i j =
                match readings.[j].[i] with
                | Reading.Value v when Limits.isFinite v -> Some v
                | _ -> None

            let present =
                [ for j in 0 .. y.Length - 1 do
                      for i in 0 .. x.Length - 1 do
                          match at i j with
                          | Some v -> yield v, (x.[i], y.[j])
                          | None -> () ]

            let withheld =
                readings
                |> Array.sumBy (Array.filter (fun r -> r = Reading.Withheld) >> Array.length)

            let missing = x.Length * y.Length - present.Length - withheld

            let gaps =
                counted withheld ("value " + Charts.Parts.withheldText) ("values " + Charts.Parts.withheldText)
                @ counted missing "value missing" "values missing"

            match highestAndLowest present with
            | None -> Error(String.concat ", " ("there is no value to draw" :: gaps))
            | Some((high, highAt), (low, lowAt)) ->
                let values = present |> List.map fst

                axis style spec.XTitle spec.XFormat x
                |> Result.bind (fun xAxis ->
                    axis style spec.YTitle spec.YFormat y
                    |> Result.bind (fun yAxis ->
                        axis style spec.ValueTitle spec.ValueFormat (List.toArray values)
                        |> Result.map (fun up ->
                            let box =
                                { X = xAxis
                                  Y = yAxis
                                  Up = up
                                  Half = AxisBox.sides 1.0 1.0 0.7 }

                            let key =
                                match spec.Paint with
                                | SurfacePaint.ByValue -> Some(scaleOf style spec.Scale spec.ValueFormat values)
                                | SurfacePaint.Shaded _ -> None

                            let xText, yText =
                                Charts.Parts.exactText spec.XFormat, Charts.Parts.exactText spec.YFormat

                            let text = Charts.Parts.exactText spec.ValueFormat

                            let where (px, py) =
                                $"{text (fst px)} at {Charts.Parts.said xName} {xText (fst py)}, {Charts.Parts.said yName} {yText (snd py)}"

                            let xWords, yWords = Array.map xText x, Array.map yText y

                            { Title = spec.Title
                              Summary =
                                sentence (
                                    [ $"Surface of {Charts.Parts.said name} over {Charts.Parts.said xName} and {Charts.Parts.said yName}, {x.Length} by {y.Length} readings"
                                      $"Highest {where ((high, ()), highAt)}"
                                      $"Lowest {where ((low, ()), lowAt)}" ]
                                    @ gaps
                                )
                              Table =
                                table
                                    spec
                                    "Surface"
                                    [ xName; yName; name ]
                                    (seq {
                                        for j in 0 .. y.Length - 1 do
                                            for i in 0 .. x.Length - 1 do
                                                [ xWords.[i]
                                                  yWords.[j]
                                                  (match readings.[j].[i] with
                                                   | Reading.Withheld -> Charts.Parts.withheldText
                                                   | _ -> at i j |> Option.map text |> Option.defaultValue "") ]
                                    })
                                    (x.Length * y.Length)
                              Box = box
                              Note = gaps
                              Key = key
                              Marks =
                                sheetMarks
                                    { Across = x
                                      Along = y
                                      At = at
                                      Place = fun i j v -> AxisBox.place box x.[i] y.[j] v
                                      Fill =
                                        (match spec.Paint, key with
                                         | SurfacePaint.Shaded colour, _ -> fun _ -> colour
                                         | _, Some(scale, _) -> fillOf scale
                                         | _ -> fun _ -> "none")
                                      Ground =
                                        Some(
                                            x |> Array.map (fun x -> (AxisBox.place box x y.[0] low).X),
                                            y |> Array.map (fun y -> (AxisBox.place box x.[0] y low).Z)
                                        )
                                      Shaded = key.IsNone
                                      Lines = true
                                      Tip =
                                        let mean = meanText style spec.ValueFormat low high

                                        fun i j v ->
                                            $"{xWords.[i]} to {xWords.[i + 1]}, {yWords.[j]} to {yWords.[j + 1]}: {mean v}" } }))))

    let private points (style: Charts.ChartStyle) (spec: Chart3DSpec) (all: Point array) =
        let xName, yName, name, colourName =
            named spec.XTitle "X", named spec.YTitle "Y", named spec.ValueTitle "Value", named spec.ColourTitle "Colour"

        let withheld = all |> Array.filter _.IsWithheld |> Array.length

        let shown =
            all
            |> Array.filter (fun p ->
                not p.IsWithheld
                && Limits.isFinite p.X
                && Limits.isFinite p.Y
                && Limits.isFinite p.Z)

        let coloured (p: Point) =
            p.Value |> Option.filter Limits.isFinite

        let values = shown |> Array.choose coloured |> List.ofArray
        let bare = if values.IsEmpty then 0 else shown.Length - values.Length

        let gaps =
            counted withheld ("point " + Charts.Parts.withheldText) ("points " + Charts.Parts.withheldText)
            @ counted (all.Length - withheld - shown.Length) "point without a place" "points without a place"
            @ counted bare "point with no colour" "points with no colour"

        if all.Length > Chart3DLimits.MaxPoints then
            Error(tooMany "points" all.Length Chart3DLimits.MaxPoints)
        elif shown.Length = 0 then
            Error(String.concat ", " ("there is no point to draw" :: gaps))
        else
            axis style spec.XTitle spec.XFormat (shown |> Array.map _.X)
            |> Result.bind (fun xAxis ->
                axis style spec.YTitle spec.YFormat (shown |> Array.map _.Y)
                |> Result.bind (fun yAxis ->
                    axis style spec.ValueTitle spec.ValueFormat (shown |> Array.map _.Z)
                    |> Result.map (fun up ->
                        let box =
                            { X = xAxis
                              Y = yAxis
                              Up = up
                              Half = AxisBox.sides 1.0 1.0 0.8 }

                        let key =
                            if values.IsEmpty then
                                None
                            else
                                Some(scaleOf style spec.Scale None values)

                        let xText, yText, zText =
                            Charts.Parts.exactText spec.XFormat,
                            Charts.Parts.exactText spec.YFormat,
                            Charts.Parts.exactText spec.ValueFormat

                        let colourText = Charts.Parts.exactText None

                        let placeWords (p: Point) =
                            $"{Charts.Parts.said xName} {xText p.X}, {Charts.Parts.said yName} {yText p.Y}, {Charts.Parts.said name} {zText p.Z}"

                        let where (p: Point) =
                            (if p.Name = "" then "" else Charts.Parts.said p.Name + ", ") + placeWords p

                        let hasNames = all |> Array.exists (fun p -> p.Name <> "")

                        let tip =
                            tips shown.Length (fun k ->
                                let p = shown.[k]

                                where p
                                + (match coloured p with
                                   | Some v -> $", {Charts.Parts.said colourName} {colourText v}"
                                   | None -> ""))

                        let paint =
                            shown
                            |> Array.mapi (fun k p ->
                                let filled fill =
                                    solid fill (Project.shadeColor 0.7 fill) 0.5 (tip k)

                                match key, coloured p with
                                | Some(scale, _), Some v -> filled (fillOf scale v)
                                | Some _, None -> solid "none" style.Ink 1.0 (tip k)
                                | None, _ -> filled style.Palette.[0])

                        let places = shown |> Array.map (fun p -> AxisBox.place box p.X p.Y p.Z)
                        let radius = if shown.Length > 400 then 2.5 else 4.0

                        { Title = spec.Title
                          Summary =
                            sentence (
                                [ (if shown.Length = 1 then
                                       "1 point"
                                   else
                                       $"{shown.Length} points")
                                  + $" of {Charts.Parts.said name} over {Charts.Parts.said xName} and {Charts.Parts.said yName}"
                                  "Highest at " + where (shown |> Array.maxBy _.Z)
                                  "Lowest at " + where (shown |> Array.minBy _.Z) ]
                                @ (if values.IsEmpty then
                                       []
                                   else
                                       [ $"{Charts.Parts.said colourName} from {colourText (List.min values)} to {colourText (List.max values)}" ])
                                @ gaps
                            )
                          Table =
                            table
                                spec
                                "Points"
                                [ if hasNames then
                                      "Name"
                                  xName
                                  yName
                                  name
                                  if not values.IsEmpty then
                                      colourName ]
                                (all
                                 |> Seq.map (fun p ->
                                     let say (words: string) =
                                         if p.IsWithheld then Charts.Parts.withheldText else words

                                     let number text (v: float) =
                                         say (if Limits.isFinite v then text v else "")

                                     [ if hasNames then
                                           say p.Name
                                       number xText p.X
                                       number yText p.Y
                                       number zText p.Z
                                       if not values.IsEmpty then
                                           say (coloured p |> Option.map colourText |> Option.defaultValue "") ]))
                                all.Length
                          Box = box
                          Note = (if values.IsEmpty then [] else [ "colour: " + colourName ]) @ gaps
                          Key = key
                          Marks =
                            fun view ->
                                let _, middle = AxisBox.onCanvas view Vec3.zero
                                let seen = places |> Array.map (AxisBox.onCanvas view)

                                AxisBox.stems style box view places
                                @ (seen
                                   |> Array.mapi (fun k (at, depth) -> -(steadyDepth depth), k, at, depth)
                                   |> Array.sortBy (fun (far, k, _, _) -> far, k)
                                   |> Array.map (fun (_, k, at, depth) ->
                                       Shape.Circle(
                                           at.X,
                                           at.Y,
                                           Charts.Parts.round2 (radius * middle / depth),
                                           paint.[k]
                                       ))
                                   |> List.ofArray) })))

    let private slice (style: Charts.ChartStyle) (spec: Chart3DSpec) (grid: DistanceGrid) (across: SliceAcross) layer =
        let xName, yName, zName, name =
            named spec.XTitle "X", named spec.YTitle "Y", named spec.ValueTitle "Z", named spec.ColourTitle "Distance"

        let nx, ny, nz = grid.X.Length, grid.Y.Length, grid.Z.Length

        // The slice's own two sides, then the side it is across.
        let u, uName, uFormat, v, vName, vFormat, w, wName, wFormat, index =
            match across with
            | SliceAcross.X ->
                grid.Y,
                yName,
                spec.YFormat,
                grid.Z,
                zName,
                spec.ValueFormat,
                grid.X,
                xName,
                spec.XFormat,
                (fun i j -> layer + nx * (i + ny * j))
            | SliceAcross.Y ->
                grid.X,
                xName,
                spec.XFormat,
                grid.Z,
                zName,
                spec.ValueFormat,
                grid.Y,
                yName,
                spec.YFormat,
                (fun i j -> i + nx * (layer + ny * j))
            | SliceAcross.Z ->
                grid.X,
                xName,
                spec.XFormat,
                grid.Y,
                yName,
                spec.YFormat,
                grid.Z,
                zName,
                spec.ValueFormat,
                (fun i j -> i + nx * (j + ny * layer))

        let problem =
            [ gridSide xName grid.X
              gridSide yName grid.Y
              gridSide zName grid.Z
              (if grid.Distances.Length <> nx * ny * nz then
                   Some $"there are {grid.Distances.Length} distances for {nx} by {ny} by {nz} places"
               else
                   None)
              (if layer < 0 || layer >= w.Length then
                   Some $"there is no layer {layer} of {w.Length} along {wName}"
               else
                   None)
              (let cells = (u.Length - 1) * (v.Length - 1)

               if cells > Chart3DLimits.MaxCells then
                   Some(tooMany "cells" cells Chart3DLimits.MaxCells)
               else
                   None) ]
            |> List.tryPick id

        refuseIf problem
        |> Result.bind (fun () ->
            let at i j =
                let d = grid.Distances.[index i j]
                if Limits.isFinite d then Some d else None

            let present =
                [ for j in 0 .. v.Length - 1 do
                      for i in 0 .. u.Length - 1 do
                          match at i j with
                          | Some d -> yield d, (u.[i], v.[j])
                          | None -> () ]

            let missing = u.Length * v.Length - present.Length
            let gaps = counted missing "distance missing" "distances missing"

            match highestAndLowest present with
            | None -> Error(String.concat ", " ("there is no distance to draw" :: gaps))
            | Some((high, highAt), (low, lowAt)) ->
                axis style spec.XTitle spec.XFormat grid.X
                |> Result.bind (fun xAxis ->
                    axis style spec.YTitle spec.YFormat grid.Y
                    |> Result.bind (fun yAxis ->
                        axis style spec.ValueTitle spec.ValueFormat grid.Z
                        |> Result.map (fun up ->
                            let span (axis: Axis) = axis.High - axis.Low
                            let long = max (span xAxis) (max (span yAxis) (span up))
                            // As it is in space, but no side so short that it cannot be seen.
                            let side axis = max 0.1 (span axis / long)

                            let box =
                                { X = xAxis
                                  Y = yAxis
                                  Up = up
                                  Half = AxisBox.sides (side xAxis) (side yAxis) (side up) }

                            let values = present |> List.map fst

                            let scale =
                                spec.Scale |> Option.orElse (Some(ChartScale.Diverging(Some 0.0, None, None)))

                            let key, keyText = scaleOf style scale None values
                            let text = Charts.Parts.exactText None
                            let uText, vText = Charts.Parts.exactText uFormat, Charts.Parts.exactText vFormat
                            let level = w.[layer]
                            let levelText = Charts.Parts.exactText wFormat level
                            let uWords, vWords = Array.map uText u, Array.map vText v

                            let where (d: float) (pu, pv) =
                                $"{text d} at {uName} {uText pu}, {vName} {vText pv}"

                            let sheet =
                                { Across = u
                                  Along = v
                                  At = at
                                  Place =
                                    fun i j _ ->
                                        match across with
                                        | SliceAcross.X -> AxisBox.place box level u.[i] v.[j]
                                        | SliceAcross.Y -> AxisBox.place box u.[i] level v.[j]
                                        | SliceAcross.Z -> AxisBox.place box u.[i] v.[j] level
                                  Fill = fillOf key
                                  Ground = None
                                  Shaded = false
                                  Lines = false
                                  Tip =
                                    let mean = meanText style None low high

                                    fun i j d ->
                                        $"{uWords.[i]} to {uWords.[i + 1]}, {vWords.[j]} to {vWords.[j + 1]}: {mean d}" }

                            let cells, zero = sheetMarks sheet, zeroLine sheet
                            let within = present |> List.filter (fun (d, _) -> d < 0.0) |> List.length

                            { Title = spec.Title
                              Summary =
                                sentence (
                                    [ $"Slice of {Charts.Parts.said name} at {Charts.Parts.said wName} {levelText}, {u.Length} by {v.Length} places over {Charts.Parts.said uName} and {Charts.Parts.said vName}"
                                      (if within = 0 then "No place is inside"
                                       elif within = 1 then "1 place is inside"
                                       else $"{within} places are inside")
                                      $"Highest {where high highAt}"
                                      $"Lowest {where low lowAt}" ]
                                    @ gaps
                                )
                              Table =
                                table
                                    spec
                                    "Slice"
                                    [ uName; vName; name ]
                                    (seq {
                                        for j in 0 .. v.Length - 1 do
                                            for i in 0 .. u.Length - 1 do
                                                [ uWords.[i]
                                                  vWords.[j]
                                                  at i j |> Option.map text |> Option.defaultValue "" ]
                                    })
                                    (u.Length * v.Length)
                              Box = box
                              Note =
                                [ $"at {wName} {levelText}"
                                  "colour: " + name
                                  if not zero.IsEmpty then
                                      "line: " + text 0.0 ]
                                @ gaps
                              Key = Some(key, keyText)
                              Marks =
                                fun view ->
                                    cells view
                                    @ AxisBox.lines
                                        view
                                        zero
                                        (Charts.Parts.line style 1.0 (2.0 * style.AxisStrokeWidth)) }))))

    let prepare (style: Charts.ChartStyle) (spec: Chart3DSpec) (data: Data3D) : Result<Prepared, string> =
        match data with
        | Data3D.Surface(x, y, values) -> surface style spec x y values
        | Data3D.Points all -> points style spec all
        | Data3D.Slice(grid, across, at) -> slice style spec grid across at

    /// One picture: the walls behind the data, the data, and over them the words and the key.
    let draw (style: Charts.ChartStyle) (prepared: Prepared) (yaw: float) (pitch: float) : DrawingSpec =
        let frame, around = Charts.Parts.frame style prepared.Title prepared.Note

        let reserve, key =
            match prepared.Key with
            | Some(scale, text) -> Charts.Parts.rampColumn style scale text
            | None -> 0.0, (fun _ _ _ -> [])

        let plot =
            { frame with
                X1 = Charts.Parts.round2 (frame.X1 - reserve) }

        let view = AxisBox.view prepared.Box plot yaw pitch

        AxisBox.walls style prepared.Box view
        @ prepared.Marks view
        @ AxisBox.words style prepared.Box view
        @ key plot.X1 plot.Y0 plot.Y1
        @ around
        |> Charts.Parts.drawing style prepared.Title prepared.Summary

/// A chart of data with three real axes, ready to be drawn from anywhere round it.
///
/// `Chart3D.Create(spec, data)` reads the data once. `Drawing` is one still picture. `Node` is
/// the same picture in a document, and where `spec.StateKey` is set a reader can turn it by
/// pointer, touch or keys: a view that calls `NodeFrom` with its state again whenever that state
/// moves shows it turned, and a page with no script shows it from wherever the state it was
/// drawn with says.
[<Sealed>]
type Chart3D private (style: Charts.ChartStyle, spec: Chart3DSpec, prepared: Result<Prepared, string>) =
    static let pitchWithin (pitch: float) =
        Limits.clampFinite -AxisBox.MaxPitch AxisBox.MaxPitch 0.5 pitch

    let start: CameraState =
        CameraState.fromValues spec.Yaw (pitchWithin spec.Pitch) 0.0 0.0 1.0

    let keys =
        spec.StateKey
        |> Option.map _.Trim()
        |> Option.filter (fun key -> key <> "")
        |> Option.map (fun key -> CameraManipulationKeys.orbitOnly (key + ".yaw") (key + ".pitch"))

    /// The turning a reader may do, where the chart is drawn and its key is one a document may use.
    let turning =
        match keys, prepared with
        | Some keys, Ok _ ->
            let manipulation =
                Camera3D.manipulation
                    keys
                    { CameraManipulationConfig.defaults with
                        InitialYaw = start.Yaw
                        InitialPitch = start.Pitch
                        MinPitch = -AxisBox.MaxPitch
                        MaxPitch = AxisBox.MaxPitch
                        // Across the canvas is half a turn.
                        OrbitSensitivity = Math.PI / style.Width }

            match manipulation.X, manipulation.Y with
            | Some x, Some y ->
                // A drag there moves the eye. Here it moves the data, which stays under the
                // pointer: right turns its front to the right, and down tips its top this way.
                let follow (axis: DrawingAxisBinding) =
                    { axis with
                        Sensitivity = axis.Sensitivity |> Option.map (~-) }

                Some(
                    keys,
                    { manipulation with
                        X = Some(follow x)
                        Y = Some(follow y) }
                )
            | _ -> None
        | _ -> None

    let words =
        match prepared with
        | Ok prepared -> prepared.Summary
        | Error problem -> "Chart not rendered: " + problem + "."

    /// The chart in the charts' own default style.
    static member Create(spec: Chart3DSpec, data: Data3D) : Chart3D =
        Chart3D.CreateIn(Charts.ChartStyle.defaults, spec, data)

    /// The chart in `style`, which is a 2D chart's.
    static member CreateIn(style: Charts.ChartStyle, spec: Chart3DSpec, data: Data3D) : Chart3D =
        Chart3D(style, spec, Lowering.prepare style spec data)

    /// Why it is not drawn, where it is not.
    member _.Problem: string option =
        match prepared with
        | Ok _ -> None
        | Error _ -> Some words

    /// The chart in words, which is its drawing's description: what it is of, its highest and
    /// lowest values and where they are, and what is missing or withheld.
    member _.Summary: string = words

    /// The numbers it is drawn from, as a 2D chart's table is: at most `Charts.tableRowLimit`
    /// rows, and how many there are. None where it is not drawn.
    member _.Table: Accessibility.ChartTable option =
        match prepared with
        | Ok prepared -> Some prepared.Table
        | Error _ -> None

    /// The two state keys a reader's turning is kept in, yaw and then pitch; none where it is
    /// still. A view that watches them knows when to draw again.
    member _.StateKeys: string list =
        match turning with
        | Some(keys, _) -> Option.toList keys.YawKey @ Option.toList keys.PitchKey
        | None -> []

    /// The picture seen from `yaw` round the upright axis and `pitch` above the floor, in radians.
    member _.DrawingAt(yaw: float, pitch: float) : DrawingSpec =
        match prepared with
        | Ok prepared ->
            let yaw = if Limits.isFinite yaw then yaw else start.Yaw

            { Lowering.draw style prepared yaw (pitchWithin pitch) with
                Manipulation = turning |> Option.map snd }
        | Error _ -> Charts.Parts.refusal style spec.Title words

    /// The picture from where the author stands.
    member chart.Drawing: DrawingSpec = chart.DrawingAt(start.Yaw, start.Pitch)

    /// The picture in a document, from where the author stands.
    member chart.Node<'Msg>(id: string) : Node<'Msg> = Fuaran.drawingSpec id chart.Drawing

    /// The picture in a document, seen from `yaw` and `pitch`.
    member chart.NodeAt<'Msg>(id: string, yaw: float, pitch: float) : Node<'Msg> =
        Fuaran.drawingSpec id (chart.DrawingAt(yaw, pitch))

    /// The picture in a document, from wherever `read` says a reader has turned it to: the
    /// number a state key holds, or none, which is where the author stands.
    member chart.NodeFrom<'Msg>(id: string, read: string -> float option) : Node<'Msg> =
        let state =
            match turning with
            | Some(keys, _) -> CameraState.fromReader keys start read
            | None -> start

        chart.NodeAt(id, state.Yaw, state.Pitch)
