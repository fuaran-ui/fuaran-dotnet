namespace Fuaran.UI.Drawing3D

open System
open Fuaran.UI
open Fuaran.UI.Types

/// Explicit finite iteration and parameter bounds ensuring total, bounded
/// lowering on every input.
[<RequireQualifiedAccess>]
module Limits =
    /// Minimum tessellation segment count for circles and oriented disks.
    [<Literal>]
    let minSegments = 3

    /// Default tessellation segment count for circles and oriented disks.
    [<Literal>]
    let defaultCircleSegments = 48

    /// Maximum tessellation segment count for circles and oriented disks.
    [<Literal>]
    let maxCircleSegments = 128

    /// Maximum wireframe ring count for spheres.
    [<Literal>]
    let maxSphereRings = 16

    /// Maximum interior grid subdivision count along each axis of a plane patch.
    [<Literal>]
    let maxGridDivisions = 32

    /// Maximum number of emitted dash sub-strokes per dashed primitive.
    [<Literal>]
    let maxDashSegments = 128

    /// Maximum number of vertices kept from a single 3D polyline.
    [<Literal>]
    let maxPolylinePoints = 2048

    /// Maximum number of vertices kept from a single 3D polygon.
    [<Literal>]
    let maxPolygonVertices = 512

    /// Maximum number of primitives lowered from a single scene.
    [<Literal>]
    let maxPrimitives = 4096

    /// Minimum supported camera zoom factor.
    [<Literal>]
    let minZoom = 0.05

    /// Maximum supported camera zoom factor.
    [<Literal>]
    let maxZoom = 100.0

    /// Minimum supported camera distance from the focus target.
    [<Literal>]
    let minDistance = 0.01

    /// Minimum supported near clipping plane distance.
    [<Literal>]
    let minNearPlane = 1e-4

    /// Minimum vertical perspective field of view in degrees.
    [<Literal>]
    let minFovYDeg = 5.0

    /// Maximum vertical perspective field of view in degrees.
    [<Literal>]
    let maxFovYDeg = 170.0

    /// Fallback default viewBox used when a scene supplies a degenerate box.
    let defaultViewBox: ViewBox =
        { MinX = 0.0
          MinY = 0.0
          Width = 100.0
          Height = 100.0 }

    /// True when a double-precision float is finite (neither NaN nor infinite).
    let inline isFinite (v: float) : bool =
        not (Double.IsNaN v) && not (Double.IsInfinity v)

    /// Clamp a finite float into `[lo, hi]`, returning `fallback` when `v` is non-finite.
    let clampFinite (lo: float) (hi: float) (fallback: float) (v: float) : float =
        if isFinite v then max lo (min hi v) else fallback

    /// Clamp an integer into `[lo, hi]`.
    let clampInt (lo: int) (hi: int) (v: int) : int = max lo (min hi v)

/// A 3D Cartesian vector or point in right-handed `(X, Y, Z)` space.
type Vec3 =
    {
        /// Horizontal coordinate.
        X: float
        /// Vertical coordinate (`+Y` up in world and camera space).
        Y: float
        /// Depth coordinate (`+Z` toward the viewer at identity orientation).
        Z: float
    }

/// Pure vector operations over `Vec3`.
[<RequireQualifiedAccess>]
module Vec3 =
    /// Origin / zero vector `(0, 0, 0)`.
    let zero: Vec3 = { X = 0.0; Y = 0.0; Z = 0.0 }

    /// Unit vector along `+X`.
    let unitX: Vec3 = { X = 1.0; Y = 0.0; Z = 0.0 }

    /// Unit vector along `+Y`.
    let unitY: Vec3 = { X = 0.0; Y = 1.0; Z = 0.0 }

    /// Unit vector along `+Z`.
    let unitZ: Vec3 = { X = 0.0; Y = 0.0; Z = 1.0 }

    /// Construct a `Vec3` from its three components.
    let create (x: float) (y: float) (z: float) : Vec3 = { X = x; Y = y; Z = z }

    /// True when all three components are finite IEEE-754 doubles.
    let isFinite (v: Vec3) : bool =
        Limits.isFinite v.X && Limits.isFinite v.Y && Limits.isFinite v.Z

    /// Component-wise vector addition.
    let add (a: Vec3) (b: Vec3) : Vec3 =
        { X = a.X + b.X
          Y = a.Y + b.Y
          Z = a.Z + b.Z }

    /// Component-wise vector subtraction (`a - b`).
    let sub (a: Vec3) (b: Vec3) : Vec3 =
        { X = a.X - b.X
          Y = a.Y - b.Y
          Z = a.Z - b.Z }

    /// Negate all three components.
    let negate (v: Vec3) : Vec3 = { X = -v.X; Y = -v.Y; Z = -v.Z }

    /// Scalar multiplication.
    let scale (s: float) (v: Vec3) : Vec3 =
        { X = s * v.X
          Y = s * v.Y
          Z = s * v.Z }

    /// Euclidean dot product.
    let dot (a: Vec3) (b: Vec3) : float = a.X * b.X + a.Y * b.Y + a.Z * b.Z

    /// Right-handed 3D cross product (`a × b`).
    let cross (a: Vec3) (b: Vec3) : Vec3 =
        { X = a.Y * b.Z - a.Z * b.Y
          Y = a.Z * b.X - a.X * b.Z
          Z = a.X * b.Y - a.Y * b.X }

    /// Squared Euclidean length.
    let lengthSquared (v: Vec3) : float = dot v v

    /// Euclidean length.
    let length (v: Vec3) : float = sqrt (lengthSquared v)

    /// Euclidean distance between two points.
    let distance (a: Vec3) (b: Vec3) : float = length (sub a b)

    /// Normalise `v` to unit length, returning `None` when `v` is non-finite or
    /// effectively zero-length.
    let tryNormalize (v: Vec3) : Vec3 option =
        if not (isFinite v) then
            None
        else
            let len = length v

            if Limits.isFinite len && len > 1e-12 then
                let inv = 1.0 / len
                let n = scale inv v
                if isFinite n then Some n else None
            else
                None

    /// Total normalisation: returns unit-length `v`, or `fallback` when `v` is
    /// degenerate or non-finite.
    let normalize (fallback: Vec3) (v: Vec3) : Vec3 =
        match tryNormalize v with
        | Some n -> n
        | None ->
            match tryNormalize fallback with
            | Some f -> f
            | None -> unitZ

    /// Linear interpolation between `a` (`t = 0`) and `b` (`t = 1`).
    let lerp (t: float) (a: Vec3) (b: Vec3) : Vec3 =
        { X = a.X + (b.X - a.X) * t
          Y = a.Y + (b.Y - a.Y) * t
          Z = a.Z + (b.Z - a.Z) * t }

    /// Construct a deterministic right-handed orthonormal triad `(u, v, n)` where
    /// `n` is the normalised `normal` (falling back to `(unitX, unitY, unitZ)`
    /// on degenerate input).
    let orthonormalBasis (normal: Vec3) : Vec3 * Vec3 * Vec3 =
        match tryNormalize normal with
        | None -> unitX, unitY, unitZ
        | Some n ->
            let refAxis = if abs n.Y < 0.9 then unitY else unitX
            let u = normalize unitX (cross refAxis n)
            let v = normalize unitY (cross n u)
            u, v, n

/// Camera projection model.
[<RequireQualifiedAccess>]
type ProjectionMode =
    /// Perspective projection with vertical field of view in degrees (clamped to `[5.0, 170.0]`).
    | Perspective of fovYDeg: float
    /// Orthographic projection with half-height in world units (must be strictly positive).
    | Orthographic of halfHeight: float

/// Default projection presets.
[<RequireQualifiedAccess>]
module ProjectionMode =
    /// Standard 45-degree vertical field-of-view perspective projection.
    let defaultPerspective: ProjectionMode = ProjectionMode.Perspective 45.0

    /// Standard orthographic projection with half-height `4.0` world units.
    let defaultOrthographic: ProjectionMode = ProjectionMode.Orthographic 4.0

/// Visual presentation options for a `Primitive3D`.
type Style3D =
    {
        /// Optional stroke colour string (CSS colour or theme variable).
        Stroke: string option
        /// Optional fill colour string (CSS colour or theme variable).
        Fill: string option
        /// Optional stroke width in `viewBox` user units.
        StrokeWidth: float option
        /// Optional opacity in `[0.0, 1.0]`.
        Opacity: float option
        /// Optional `(dashLength, gapLength)` in `viewBox` user units, lowered to
        /// bounded `Shape.Curve` sub-strokes.
        DashPattern: (float * float) option
        /// Optional font size in `viewBox` user units (for labels and axis titles).
        FontSize: float option
        /// Optional font family stack (for labels and axis titles).
        FontFamily: string option
        /// Optional horizontal text alignment (for labels).
        TextAnchor: TextAnchor option
        /// Optional semantic emphasis weight (for labels).
        Emphasis: Emphasis option
        /// When true, applies camera-space directional Lambertian shading to filled
        /// surface primitives (`Polygon3D`, `Sphere3D`, `PlanePatch3D`, `OrientedDisk3D`).
        Shaded: bool
        /// When true, attenuates opacity smoothly with depth.
        DepthFade: bool
        /// When true, culls back-facing `Polygon3D`, `PlanePatch3D`, and `OrientedDisk3D`
        /// surfaces whose camera-space normal points away from the viewer.
        BackFaceCull: bool
        /// Optional hover tooltip text emitted as SVG `<title>`.
        Tip: TextSource option
        /// Optional mark identity emitted as `data-fuaran-mark`.
        MarkId: string option
    }

/// Builders over `Style3D`. Every `with*` function sets its field.
[<RequireQualifiedAccess>]
module Style3D =
    /// Minimal neutral default style.
    let defaults: Style3D =
        { Stroke = Some "#334155"
          Fill = None
          StrokeWidth = Some 0.6
          Opacity = None
          DashPattern = None
          FontSize = None
          FontFamily = None
          TextAnchor = None
          Emphasis = None
          Shaded = false
          DepthFade = false
          BackFaceCull = false
          Tip = None
          MarkId = None }

    /// Set the stroke colour.
    let withStroke (color: string) (style: Style3D) : Style3D = { style with Stroke = Some color }

    /// Clear the stroke colour.
    let withoutStroke (style: Style3D) : Style3D = { style with Stroke = None }

    /// Set the fill colour.
    let withFill (color: string) (style: Style3D) : Style3D = { style with Fill = Some color }

    /// Clear the fill colour.
    let withoutFill (style: Style3D) : Style3D = { style with Fill = None }

    /// Set the stroke width in `viewBox` user units.
    let withStrokeWidth (width: float) (style: Style3D) : Style3D =
        if Limits.isFinite width && width >= 0.0 then
            { style with StrokeWidth = Some width }
        else
            style

    /// Set the opacity, clamped to `[0.0, 1.0]`.
    let withOpacity (opacity: float) (style: Style3D) : Style3D =
        if Limits.isFinite opacity then
            { style with
                Opacity = Some(Limits.clampFinite 0.0 1.0 1.0 opacity) }
        else
            style

    /// Set the `(dashLength, gapLength)` dash pattern in `viewBox` user units.
    let withDashPattern (dashLength: float) (gapLength: float) (style: Style3D) : Style3D =
        if
            Limits.isFinite dashLength
            && Limits.isFinite gapLength
            && dashLength > 0.0
            && gapLength > 0.0
        then
            { style with
                DashPattern = Some(dashLength, gapLength) }
        else
            { style with DashPattern = None }

    /// Set the label font size in `viewBox` user units.
    let withFontSize (size: float) (style: Style3D) : Style3D =
        if Limits.isFinite size && size > 0.0 then
            { style with FontSize = Some size }
        else
            style

    /// Set the label font family.
    let withFontFamily (family: string) (style: Style3D) : Style3D = { style with FontFamily = Some family }

    /// Set the label text anchor.
    let withTextAnchor (anchor: TextAnchor) (style: Style3D) : Style3D = { style with TextAnchor = Some anchor }

    /// Set the label emphasis weight.
    let withEmphasis (emphasis: Emphasis) (style: Style3D) : Style3D = { style with Emphasis = Some emphasis }

    /// Enable or disable directional camera-space shading on surfaces.
    let withShaded (enabled: bool) (style: Style3D) : Style3D = { style with Shaded = enabled }

    /// Enable or disable smooth depth-based opacity fade.
    let withDepthFade (enabled: bool) (style: Style3D) : Style3D = { style with DepthFade = enabled }

    /// Enable or disable back-face culling on oriented surface primitives.
    let withBackFaceCull (enabled: bool) (style: Style3D) : Style3D = { style with BackFaceCull = enabled }

    /// Set a literal hover tooltip.
    let withTip (text: string) (style: Style3D) : Style3D =
        if String.IsNullOrEmpty text then
            { style with Tip = None }
        else
            { style with
                Tip = Some(TextSource.Literal text) }

    /// Set a `TextSource` hover tooltip.
    let withTipSource (tip: TextSource) (style: Style3D) : Style3D = { style with Tip = Some tip }

    /// Set the mark identity (`data-fuaran-mark`).
    let withMarkId (markId: string) (style: Style3D) : Style3D =
        if String.IsNullOrEmpty markId then
            { style with MarkId = None }
        else
            { style with MarkId = Some markId }

/// Domain-neutral 3D geometric primitives lowered into `Fuaran.UI.Types.Shape`.
[<RequireQualifiedAccess>]
type Primitive3D =
    /// A 3D point projected to a 2D circle of `radius` in `viewBox` user units.
    | Point3D of position: Vec3 * radius: float * style: Style3D
    /// A straight 3D line segment between `start` and `finish`.
    | Segment3D of start: Vec3 * finish: Vec3 * style: Style3D
    /// A directed 3D arrow from `start` to `finish` with a projected arrowhead
    /// of length `headLength` in `viewBox` user units.
    | Arrow3D of start: Vec3 * finish: Vec3 * headLength: float * style: Style3D
    /// An open 3D polygonal chain (bounded by `Limits.maxPolylinePoints`).
    | Polyline3D of points: Vec3 list * style: Style3D
    /// A closed 3D planar polygon (bounded by `Limits.maxPolygonVertices`).
    | Polygon3D of vertices: Vec3 list * style: Style3D
    /// A 3D circle centred at `center`, perpendicular to `normal`, of world
    /// `radius`, tessellated into `segments` chords (clamped to `[3, 128]`).
    | Circle3D of center: Vec3 * normal: Vec3 * radius: float * segments: int * style: Style3D
    /// A 3D sphere centred at `center` of world `radius`, lowered as a shaded
    /// silhouette circle with optional latitude/longitude wireframe rings
    /// (`wireframeRings` clamped to `[0, 16]`).
    | Sphere3D of center: Vec3 * radius: float * wireframeRings: int * style: Style3D
    /// A bounded rectangular patch on the plane through `center` with surface
    /// `normal`, world half-extents `(halfWidth, halfHeight)`, and optional
    /// interior grid `subdivisions` (clamped to `[0, 32]`).
    | PlanePatch3D of
        center: Vec3 *
        normal: Vec3 *
        halfWidth: float *
        halfHeight: float *
        subdivisions: int *
        style: Style3D
    /// A filled 3D circular disk centred at `center` with surface `normal`,
    /// world `radius`, tessellated into `segments` vertices (clamped to
    /// `[3, 128]`), optionally displaying its unit normal vector.
    | OrientedDisk3D of center: Vec3 * normal: Vec3 * radius: float * segments: int * showNormal: bool * style: Style3D
    /// Orthogonal world coordinate axes rooted at `origin` of world `length`,
    /// with optional `(xLabel, yLabel, zLabel)` captions.
    | Axes3D of origin: Vec3 * length: float * labels: (string * string * string) option * style: Style3D
    /// A 2D text label anchored at a projected 3D `position` with an explicit
    /// `(dx, dy)` offset in `viewBox` user units.
    | Label3D of position: Vec3 * text: TextSource * offset: (float * float) * style: Style3D

/// Convenience constructors for `Primitive3D` values.
[<RequireQualifiedAccess>]
module Primitive3D =
    /// Create a `Point3D` with viewBox radius `radius`.
    let point (position: Vec3) (radius: float) (style: Style3D) : Primitive3D =
        Primitive3D.Point3D(position, radius, style)

    /// Create a `Segment3D` between `start` and `finish`.
    let segment (start: Vec3) (finish: Vec3) (style: Style3D) : Primitive3D =
        Primitive3D.Segment3D(start, finish, style)

    /// Create an `Arrow3D` with default arrowhead length `3.2` viewBox units.
    let arrow (start: Vec3) (finish: Vec3) (style: Style3D) : Primitive3D =
        Primitive3D.Arrow3D(start, finish, 3.2, style)

    /// Create a `Polyline3D`.
    let polyline (points: Vec3 list) (style: Style3D) : Primitive3D = Primitive3D.Polyline3D(points, style)

    /// Create a `Polygon3D`.
    let polygon (vertices: Vec3 list) (style: Style3D) : Primitive3D = Primitive3D.Polygon3D(vertices, style)

    /// Create a `Circle3D` using `Limits.defaultCircleSegments`.
    let circle (center: Vec3) (normal: Vec3) (radius: float) (style: Style3D) : Primitive3D =
        Primitive3D.Circle3D(center, normal, radius, Limits.defaultCircleSegments, style)

    /// Create a `Sphere3D` with `wireframeRings = 0` (clean silhouette).
    let sphere (center: Vec3) (radius: float) (style: Style3D) : Primitive3D =
        Primitive3D.Sphere3D(center, radius, 0, style)

    /// Create a `PlanePatch3D` with optional grid subdivisions.
    let planePatch
        (center: Vec3)
        (normal: Vec3)
        (halfWidth: float)
        (halfHeight: float)
        (subdivisions: int)
        (style: Style3D)
        : Primitive3D =
        Primitive3D.PlanePatch3D(center, normal, halfWidth, halfHeight, subdivisions, style)

    /// Create an `OrientedDisk3D` using `Limits.defaultCircleSegments`.
    let orientedDisk (center: Vec3) (normal: Vec3) (radius: float) (showNormal: bool) (style: Style3D) : Primitive3D =
        Primitive3D.OrientedDisk3D(center, normal, radius, Limits.defaultCircleSegments, showNormal, style)

    /// Create standard RGB world axes labelled `("X", "Y", "Z")`.
    let axes (origin: Vec3) (length: float) : Primitive3D =
        Primitive3D.Axes3D(origin, length, Some("X", "Y", "Z"), Style3D.defaults |> Style3D.withoutStroke)

    /// Create a `Label3D` from a literal string at zero screen offset.
    let labelText (position: Vec3) (text: string) (style: Style3D) : Primitive3D =
        Primitive3D.Label3D(position, TextSource.Literal text, (0.0, 0.0), style)

    /// Create a `Label3D` from a `TextSource` and explicit viewBox offset.
    let label (position: Vec3) (text: TextSource) (offset: float * float) (style: Style3D) : Primitive3D =
        Primitive3D.Label3D(position, text, offset, style)

/// Complete immutable 3D scene description lowered into a `DrawingSpec`.
type Scene3D =
    {
        /// Ordered list of 3D primitives to lower (bounded by `Limits.maxPrimitives`).
        Primitives: Primitive3D list
        /// Target 2D SVG `ViewBox` user-space rectangle.
        ViewBox: ViewBox
        /// Optional background fill colour painted behind all projected geometry.
        Background: string option
        /// Root `DrawStyle` attached to the emitted `DrawingSpec`.
        RootStyle: DrawStyle
        /// Optional accessible drawing title (`<title>`).
        Title: TextSource option
        /// Optional accessible drawing description (`<desc>`).
        Description: TextSource option
        /// Optional directional light vector in camera space (normalised during lowering).
        LightDirection: Vec3 option
        /// Optional declarative 2D surface manipulation slot attached to `DrawingSpec.Manipulation`.
        Manipulation: DrawingManipulation option
        /// Optional draggable 2D control points attached to `DrawingSpec.Handles`.
        Handles: DrawingHandle list
    }

/// What a scene holds past the limits, none of which is drawn.
type Scene3DCut =
    {
        /// Primitives past `Limits.maxPrimitives`: the last ones of the scene's list.
        Primitives: int
        /// Points of its polylines past `Limits.maxPolylinePoints` each, and corners of its
        /// polygons past `Limits.maxPolygonVertices` each, among the primitives that are drawn.
        Points: int
    }

/// Builders over `Scene3D`. Every `with*` function sets; every `add*` function appends.
[<RequireQualifiedAccess>]
module Scene3D =
    /// Default directional light in camera space (upper-left-front key light).
    let defaultLightDirection: Vec3 =
        Vec3.normalize Vec3.unitZ (Vec3.create -0.4 0.7 0.6)

    /// An empty 3D scene over a `100 x 100` `ViewBox`.
    let empty: Scene3D =
        { Primitives = []
          ViewBox = Limits.defaultViewBox
          Background = None
          RootStyle = Defaults.drawStyle
          Title = None
          Description = None
          LightDirection = Some defaultLightDirection
          Manipulation = None
          Handles = [] }

    /// Create a scene with an explicit `ViewBox` and primitive list.
    let create (viewBox: ViewBox) (primitives: Primitive3D list) : Scene3D =
        { empty with
            ViewBox = viewBox
            Primitives = primitives }

    /// Set the target `ViewBox`.
    let withViewBox (viewBox: ViewBox) (scene: Scene3D) : Scene3D = { scene with ViewBox = viewBox }

    /// Set the background colour painted behind all projected geometry.
    let withBackground (color: string) (scene: Scene3D) : Scene3D = { scene with Background = Some color }

    /// Set the root `DrawStyle` on the emitted `DrawingSpec`.
    let withRootStyle (style: DrawStyle) (scene: Scene3D) : Scene3D = { scene with RootStyle = style }

    /// Set the accessible `<title>` from a `TextSource`.
    let withTitle (title: TextSource) (scene: Scene3D) : Scene3D = { scene with Title = Some title }

    /// Set the accessible `<title>` from a literal string.
    let withTitleText (title: string) (scene: Scene3D) : Scene3D =
        { scene with
            Title = Some(TextSource.Literal title) }

    /// Set the accessible `<desc>` from a `TextSource`.
    let withDescription (description: TextSource) (scene: Scene3D) : Scene3D =
        { scene with
            Description = Some description }

    /// Set the accessible `<desc>` from a literal string.
    let withDescriptionText (description: string) (scene: Scene3D) : Scene3D =
        { scene with
            Description = Some(TextSource.Literal description) }

    /// Set the camera-space directional light vector.
    let withLightDirection (direction: Vec3) (scene: Scene3D) : Scene3D =
        { scene with
            LightDirection = Some direction }

    /// Set the declarative 2D surface manipulation slot on the emitted `DrawingSpec`.
    let withManipulation (manipulation: DrawingManipulation) (scene: Scene3D) : Scene3D =
        { scene with
            Manipulation = Some manipulation }

    /// Clear any declarative 2D surface manipulation slot.
    let withoutManipulation (scene: Scene3D) : Scene3D = { scene with Manipulation = None }

    /// Set the declarative 2D handle list on the emitted `DrawingSpec`.
    let withHandles (handles: DrawingHandle list) (scene: Scene3D) : Scene3D = { scene with Handles = handles }

    /// Set the complete primitive list on the scene.
    let withPrimitives (primitives: Primitive3D list) (scene: Scene3D) : Scene3D =
        { scene with Primitives = primitives }

    /// Append a single primitive to the scene.
    let addPrimitive (primitive: Primitive3D) (scene: Scene3D) : Scene3D =
        { scene with
            Primitives = scene.Primitives @ [ primitive ] }

    /// Append multiple primitives to the scene.
    let addPrimitives (primitives: Primitive3D list) (scene: Scene3D) : Scene3D =
        { scene with
            Primitives = scene.Primitives @ primitives }

    /// Append a single draggable 2D handle to the scene.
    let addHandle (handle: DrawingHandle) (scene: Scene3D) : Scene3D =
        { scene with
            Handles = scene.Handles @ [ handle ] }

    /// Append multiple draggable 2D handles to the scene.
    let addHandles (handles: DrawingHandle list) (scene: Scene3D) : Scene3D =
        { scene with
            Handles = scene.Handles @ handles }

    /// How much of a scene its projection leaves out for being past a limit, which the drawing
    /// itself does not say. Nothing is cut where both counts are zero.
    let cut (scene: Scene3D) : Scene3DCut =
        let past (limit: int) (points: Vec3 list) = max 0 (points.Length - limit)

        { Primitives = max 0 (scene.Primitives.Length - Limits.maxPrimitives)
          Points =
            scene.Primitives
            |> List.truncate Limits.maxPrimitives
            |> List.sumBy (function
                | Primitive3D.Polyline3D(points, _) -> past Limits.maxPolylinePoints points
                | Primitive3D.Polygon3D(vertices, _) -> past Limits.maxPolygonVertices vertices
                | _ -> 0) }
