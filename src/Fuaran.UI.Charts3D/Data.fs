namespace Fuaran.UI.Charts3D

open Fuaran.UI
open Fuaran.UI.Types

module internal Words =
    /// Words from a caller whose language has null.
    let orEmpty (words: string) : string =
        if isNull (box words) then "" else words

/// One value of a grid, or why there is none.
[<RequireQualifiedAccess>]
type Reading =
    /// A value. One that is no finite number is `Missing`.
    | Value of float
    /// There is no value here. A surface has a hole.
    | Missing
    /// There is a value and the reader may not have it. A surface has a hole here too; the
    /// summary and the table say that something is withheld, and nothing says what.
    | Withheld

/// One point of a cloud.
type Point =
    {
        X: float
        Y: float
        Z: float
        /// What the point is coloured by, where the cloud is coloured.
        Value: float option
        /// The point in words, or `""`.
        Name: string
        /// The reader may not have this point: it is counted and is not drawn.
        IsWithheld: bool
    }

    /// A point with no colour and no name.
    static member At(x: float, y: float, z: float) : Point =
        { X = x
          Y = y
          Z = z
          Value = None
          Name = ""
          IsWithheld = false }

    /// The point, coloured by `value`.
    member point.WithValue(value: float) : Point = { point with Value = Some value }

    /// The point, named.
    member point.WithName(name: string) : Point =
        { point with Name = Words.orEmpty name }

    /// The point, withheld.
    member point.Withhold() : Point = { point with IsWithheld = true }

/// Distances to a surface at every place of a grid: below zero inside it, above zero outside.
type DistanceGrid =
    {
        X: float array
        Y: float array
        Z: float array
        /// The distances, `x` running fastest and `z` slowest, so that the one at `X.[i]`,
        /// `Y.[j]`, `Z.[k]` is at `i + X.Length * (j + Y.Length * k)`. One that is no finite
        /// number is missing.
        Distances: float array
    }

/// The axis a slice is taken across: the slice is flat along the other two.
[<RequireQualifiedAccess>]
type SliceAcross =
    | X
    | Y
    | Z

/// What is drawn. The third axis (`Z`, or a surface's value) is up on the screen.
[<RequireQualifiedAccess>]
type Data3D =
    /// A value at every place of a grid: `values.[j].[i]` is the reading at `x.[i]`, `y.[j]`.
    | Surface of x: float array * y: float array * values: Reading array array
    /// Points, each at its own place.
    | Points of points: Point array
    /// One layer of a grid of distances: `at` is the place of the layer along the axis it is
    /// taken `across`, counted from zero.
    | Slice of grid: DistanceGrid * across: SliceAcross * at: int

    /// A surface from numbers alone. One that is no finite number is missing.
    static member SurfaceOf(x: float array, y: float array, values: float array array) : Data3D =
        Data3D.Surface(x, y, values |> Array.map (Array.map Reading.Value))

/// How a surface is painted.
[<RequireQualifiedAccess>]
type SurfacePaint =
    /// Each cell in the colour of its value, by the chart's scale, and keyed. A colour that says
    /// a value is never lightened or darkened to look round.
    | ByValue
    /// One `#rrggbb` colour, lighter and darker as it faces a light: its form and nothing else.
    | Shaded of colour: string

/// How a three-axis chart is titled, written and first seen. Start from `Chart3DSpec.Titled`.
type Chart3DSpec =
    {
        Title: TextSource option
        /// What each axis is of, with its unit: `ValueTitle` is the one that points up.
        XTitle: string
        YTitle: string
        ValueTitle: string
        /// What a point's colour is of, where a cloud is coloured.
        ColourTitle: string
        XFormat: Format option
        YFormat: Format option
        ValueFormat: Format option
        /// The scale a value is coloured by. Without one a slice is coloured either side of zero
        /// and anything else from its lowest value to its highest.
        Scale: ChartScale option
        Paint: SurfacePaint
        /// Where it is seen from before anyone turns it, in radians: `Yaw` round the axis that
        /// points up, and `Pitch` above the floor (below it, where negative).
        Yaw: float
        Pitch: float
        /// The start of the two `State` keys a reader's turning is kept in, `<key>.yaw` and
        /// `<key>.pitch`. Without it the picture is still.
        StateKey: string option
    }

    /// A chart titled `title` of three axes, seen from in front, a little to one side and
    /// above, so that what rises along either axis is seen to rise.
    static member Titled(title: string, xTitle: string, yTitle: string, valueTitle: string) : Chart3DSpec =
        { Title =
            if Words.orEmpty title = "" then
                None
            else
                Some(TextSource.Literal title)
          XTitle = Words.orEmpty xTitle
          YTitle = Words.orEmpty yTitle
          ValueTitle = Words.orEmpty valueTitle
          ColourTitle = ""
          XFormat = None
          YFormat = None
          ValueFormat = None
          Scale = None
          Paint = SurfacePaint.ByValue
          Yaw = -0.6
          Pitch = 0.5
          StateKey = None }

    /// How the numbers of each axis are written.
    member spec.WithFormats(x: Format option, y: Format option, value: Format option) : Chart3DSpec =
        { spec with
            XFormat = x
            YFormat = y
            ValueFormat = value }

    /// The scale its values are coloured by.
    member spec.WithScale(scale: ChartScale) : Chart3DSpec = { spec with Scale = Some scale }

    /// What the colour of a cloud's points is of.
    member spec.WithColourTitle(title: string) : Chart3DSpec =
        { spec with
            ColourTitle = Words.orEmpty title }

    /// A surface in one `#rrggbb` colour, shaded for its form.
    member spec.WithShading(colour: string) : Chart3DSpec =
        { spec with
            Paint = SurfacePaint.Shaded(Words.orEmpty colour) }

    /// Where it is first seen from, in radians.
    member spec.WithView(yaw: float, pitch: float) : Chart3DSpec = { spec with Yaw = yaw; Pitch = pitch }

    /// Let a reader turn it, keeping where they turned it to in `<key>.yaw` and `<key>.pitch`.
    member spec.WithTurning(key: string) : Chart3DSpec =
        { spec with
            StateKey = Some(Words.orEmpty key) }
