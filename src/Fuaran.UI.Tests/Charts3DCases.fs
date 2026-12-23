module Fuaran.UI.Tests.Charts3DCases

// ============================================================================
//  Phase 3131 (D97) — a chart with three real axes is the same picture on both
//  pipelines, from the same camera.
//
//  The charts the .NET suite (`Charts3DTests.fs`) draws, and a line for each
//  view of each: how many shapes, a sum over every number and word in them, and
//  the first of them written out. The Fable law harness
//  (`tests/fable-laws/Charts3DLaw.fs`) links this file and prints the same
//  lines, so the two are held to the same bytes from angles that are not round.
//  No Expecto and no `System.IO` here: it must compile under Fable.
// ============================================================================

open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Charts3D

/// A hill over a slope, `n` readings a side.
let hill (n: int) : float array * float array * float array array =
    let x = Array.init n (fun i -> float i * 60.0 / float (n - 1))
    let y = Array.init n (fun j -> 10.0 + float j * 30.0 / float (n - 1))

    let height (u: float) (v: float) =
        let a, b = (u - 38.0) / 14.0, (v - 28.0) / 8.0
        40.0 + 30.0 / (1.0 + a * a + b * b) + u / 4.0 + v / 3.0

    x, y, y |> Array.map (fun v -> x |> Array.map (fun u -> height u v))

let yieldSpec: Chart3DSpec =
    Chart3DSpec.Titled("Crop yield by water and nitrogen", "Water (mm)", "Nitrogen (kg/ha)", "Yield (t/ha)")

let surface (n: int) : Data3D = hill n |> Data3D.SurfaceOf

/// The hill with a value missing, two withheld, and a corner of it that leaves one reading alone.
let holed: Data3D =
    let x, y, values = hill 13

    let reading j i (v: float) =
        if i = 3 && j = 4 then
            Reading.Missing
        elif i >= 8 && i <= 9 && j = 9 then
            Reading.Withheld
        elif i > 9 && j < 3 && not (i = 11 && j = 1) then
            Reading.Value nan
        else
            Reading.Value v

    Data3D.Surface(x, y, values |> Array.mapi (fun j row -> row |> Array.mapi (reading j)))

/// Points scattered by whole-number steps, the same on both pipelines.
let scatter (count: int) : Point array =
    Array.init count (fun k ->
        let part (step: int) =
            float ((k * step + 7 * k * k) % 101) / 100.0

        let a, b, c = part 37, part 59, part 83

        Point.At(a * 10.0, b * 5.0, a * 4.0 + b * 3.0 + c * 2.0).WithValue(c * 100.0).WithName($"Sample {k + 1}"))

let sampleSpec: Chart3DSpec =
    Chart3DSpec.Titled("Samples by size and age", "Size (cm)", "Age (years)", "Mass (kg)").WithColourTitle
        "moisture (%)"

/// Distances to a ball standing on a smaller one, `n` places a side.
let ball (n: int) : DistanceGrid =
    let axis (lo: float) (hi: float) =
        Array.init n (fun i -> lo + (hi - lo) * float i / float (n - 1))

    let x, y, z = axis -3.0 3.0, axis -2.0 2.0, axis 0.0 4.0

    let from (a: float, b: float, c: float) (r: float) (u: float, v: float, w: float) =
        sqrt ((u - a) * (u - a) + (v - b) * (v - b) + (w - c) * (w - c)) - r

    { X = x
      Y = y
      Z = z
      Distances =
        [| for w in z do
               for v in y do
                   for u in x -> min (from (0.0, 0.0, 1.5) 1.2 (u, v, w)) (from (1.4, 0.0, 2.6) 0.8 (u, v, w)) |] }

let sliceSpec: Chart3DSpec =
    Chart3DSpec.Titled("Bracket, distance to surface", "X (mm)", "Y (mm)", "Z (mm)").WithColourTitle "distance (mm)"

let charts: (string * Chart3D) list =
    [ "surface", Chart3D.Create(yieldSpec, surface 12)
      "shaded", Chart3D.Create(yieldSpec.WithShading "#4477aa", surface 9)
      "holed", Chart3D.Create(yieldSpec, holed)
      "cloud", Chart3D.Create(sampleSpec, Data3D.Points(scatter 40))
      "slice", Chart3D.Create(sliceSpec, Data3D.Slice(ball 15, SliceAcross.Y, 7)) ]

/// Yaw and pitch, none of them round: from each side, from below, and close to a pole.
let views: (float * float) list =
    [ -0.6, 0.5; 0.7391, 0.4213; 2.2187, -0.6171; 3.9019, 1.2873; 5.4443, -1.2911 ]

/// A number in hundredths, which is what every coordinate is rounded to.
let private hundredths (v: float) : string = string (int (round (v * 100.0)))

let private styleWords (style: DrawStyle) : string =
    let paint =
        function
        | Some(Binding.Static(Some p)) -> p
        | _ -> "-"

    let number =
        function
        | Some(Binding.Static(Some(v: float))) -> hundredths v
        | _ -> "-"

    let tip =
        match style.Tip with
        | Some(TextSource.Literal t) -> t
        | _ -> "-"

    String.concat
        ","
        [ paint style.Fill
          paint style.Stroke
          number style.StrokeWidth
          number style.Opacity
          tip ]

let private pointWords (p: DrawPoint) : string = hundredths p.X + "," + hundredths p.Y

let shapeWords (shape: Shape) : string =
    match shape with
    | Shape.Polygon(points, style) ->
        "G "
        + String.concat " " (points |> List.map pointWords)
        + " "
        + styleWords style
    | Shape.Circle(x, y, r, style) -> $"C {hundredths x},{hundredths y},{hundredths r} {styleWords style}"
    | Shape.Rectangle(x, y, w, h, _, style) ->
        $"R {hundredths x},{hundredths y},{hundredths w},{hundredths h} {styleWords style}"
    | Shape.Label(x, y, TextSource.Literal text, style) ->
        $"L {hundredths x},{hundredths y} \"{text}\" {styleWords style}"
    | Shape.Curve(commands, style) ->
        "P "
        + (commands
           |> List.map (function
               | CurveCommand.MoveTo p -> "M" + pointWords p
               | CurveCommand.LineTo p -> "L" + pointWords p
               | _ -> "?")
           |> String.concat " ")
        + " "
        + styleWords style
    | _ -> "?"

/// A sum over the words of every shape, in order.
let private sum (words: string list) : int =
    let mutable total = 7

    for word in words do
        for c in word do
            total <- (total * 31 + int c) % 60000011

    total

/// One line a view of a chart: its shapes, their sum, and one shape of its data in words.
let lines () : string list =
    [ for name, chart in charts do
          for yaw, pitch in views do
              let words = (chart.DrawingAt(yaw, pitch)).Shapes |> List.map shapeWords

              let first =
                  words
                  |> List.find (fun w -> w.StartsWith "G" || (name = "cloud" && w.StartsWith "C"))

              yield $"CHART3D {name} {hundredths yaw} {hundredths pitch} shapes={words.Length} sum={sum words} {first}" ]

/// What both pipelines must print, captured from the .NET lowering.
let expected: string list =
    [ "CHART3D surface -60 50 shapes=147 sum=35221166 G 31187,16571 32178,16373 31459,15999 30475,16289 #5caacb,#40778e,50,-,54.545455 to 60, 37.272727 to 40: 73.7"
      "CHART3D surface 74 42 shapes=147 sum=29824208 G 28464,19903 29367,19839 30202,19407 29298,19453 #bcdae8,#8499a2,50,-,0 to 5.454545, 37.272727 to 40: 56.9"
      "CHART3D surface 222 -62 shapes=148 sum=43008659 G 28468,29997 27728,29274 28677,28723 29413,29476 #e8f2f7,#a2a9ad,50,-,0 to 5.454545, 10 to 12.727273: 47.1"
      "CHART3D surface 390 129 shapes=143 sum=6681270 G 30421,13203 29482,12313 28578,13030 29526,13910 #bcdae8,#8499a2,50,-,54.545455 to 60, 10 to 12.727273: 62.3"
      "CHART3D surface 544 -129 shapes=144 sum=30780510 G 29299,29135 30154,30047 29206,30834 28348,29977 #5caacb,#40778e,50,-,54.545455 to 60, 37.272727 to 40: 73.7"
      "CHART3D shaded -60 50 shapes=83 sum=44236615 G 33346,16704 34719,16514 33724,15999 32365,16395 #3f6d9c,#2c4c6d,50,-,52.5 to 60, 36.25 to 40: 73.9"
      "CHART3D shaded 74 42 shapes=83 sum=28214977 G 30410,20077 31658,19964 32814,19381 31563,19453 #4070a0,#2d4e70,50,-,0 to 7.5, 36.25 to 40: 57.2"
      "CHART3D shaded 222 -62 shapes=84 sum=46285504 G 30733,29997 29711,28996 31023,28215 32036,29278 #1c3045,#142230,50,-,0 to 7.5, 10 to 13.75: 47.6"
      "CHART3D shaded 390 129 shapes=79 sum=32476144 G 33039,13539 31747,12313 30499,13299 31807,14503 #376089,#274360,50,-,52.5 to 60, 10 to 13.75: 62.5"
      "CHART3D shaded 544 -129 shapes=80 sum=30850564 G 31600,28452 32777,29749 31471,30834 30289,29651 #2c4c6d,#1f354c,50,-,52.5 to 60, 36.25 to 40: 73.9"
      "CHART3D holed -60 50 shapes=153 sum=18641989 G 31135,16020 31997,15838 31372,15513 30516,15766 #5caacb,#40778e,50,-,55 to 60, 37.5 to 40: 73.7"
      "CHART3D holed 74 42 shapes=153 sum=18273881 G 28595,19183 29380,19130 30106,18753 29320,18791 #bcdae8,#8499a2,50,-,0 to 5, 37.5 to 40: 56.8"
      "CHART3D holed 222 -62 shapes=154 sum=21146223 G 28533,28802 27889,28174 28714,27697 29354,28349 #e8f2f7,#a2a9ad,50,-,0 to 5, 10 to 12.5: 46.9"
      "CHART3D holed 390 129 shapes=149 sum=39492412 G 32773,15159 31952,14357 31191,14960 32022,15765 #bcdae8,#8499a2,50,-,40 to 45, 10 to 12.5: 59.9"
      "CHART3D holed 544 -129 shapes=150 sum=27847086 G 29313,28124 30058,28912 29233,29597 28487,28852 #5caacb,#40778e,50,-,55 to 60, 37.5 to 40: 73.7"
      "CHART3D cloud -60 50 shapes=71 sum=19764765 C 31385,15157,363 #e8f2f7,#a2a9ad,50,-,Sample 10, Size (cm) 9.2, Age (years) 4.4, Mass (kg) 6.34, moisture (%) 1"
      "CHART3D cloud 74 42 shapes=71 sum=53117592 C 29622,18137,342 #bcdae8,#8499a2,50,-,Sample 19, Size (cm) 0.5, Age (years) 4.9, Mass (kg) 3.64, moisture (%) 25"
      "CHART3D cloud 222 -62 shapes=72 sum=11999765 C 28560,29890,365 #e8f2f7,#a2a9ad,50,-,Sample 1, Size (cm) 0, Age (years) 0, Mass (kg) 0, moisture (%) 0"
      "CHART3D cloud 390 129 shapes=69 sum=33448718 C 38893,22249,361 #e8f2f7,#a2a9ad,50,-,Sample 1, Size (cm) 0, Age (years) 0, Mass (kg) 0, moisture (%) 0"
      "CHART3D cloud 544 -129 shapes=70 sum=17684120 C 27317,25691,358 #5caacb,#40778e,50,-,Sample 25, Size (cm) 7.2, Age (years) 4.75, Mass (kg) 7.03, moisture (%) 65"
      "CHART3D slice -60 50 shapes=228 sum=8126289 G 23813,27308 24731,26965 24698,26391 23774,26731 #c9a26c,#c9a26c,50,-,-3 to -2.571429, 0 to 0.285714: 1.90"
      "CHART3D slice 74 42 shapes=228 sum=5214028 G 24921,23253 25583,23544 25562,22964 24897,22678 #c9a26c,#c9a26c,50,-,-3 to -2.571429, 0 to 0.285714: 1.90"
      "CHART3D slice 222 -62 shapes=229 sum=20504169 G 33834,27608 33311,27254 33286,26696 33805,27055 #c9a26c,#c9a26c,50,-,-3 to -2.571429, 0 to 0.285714: 1.90"
      "CHART3D slice 390 129 shapes=226 sum=8758517 G 34572,26514 33887,25884 33935,25768 34628,26405 #c9a26c,#c9a26c,50,-,-3 to -2.571429, 0 to 0.285714: 1.90"
      "CHART3D slice 544 -129 shapes=227 sum=57592837 G 24666,16879 25431,17691 25493,17536 24739,16735 #c9a26c,#c9a26c,50,-,-3 to -2.571429, 0 to 0.285714: 1.90" ]
