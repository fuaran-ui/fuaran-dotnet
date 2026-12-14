namespace Fuaran.UI.ColourDesigner

#nowarn "3261"

open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.ThemeManifest

/// Active colour-scheme mode for theme resolution.
[<RequireQualifiedAccess>]
type ThemeMode =
    | Light
    | Dark

/// Functions over `ThemeMode`.
module ThemeMode =

    /// Both theme modes in canonical order (`Light`, `Dark`).
    let all: ThemeMode list = [ ThemeMode.Light; ThemeMode.Dark ]

    /// Wire and JSON token for a `ThemeMode`.
    let toString (mode: ThemeMode) : string =
        match mode with
        | ThemeMode.Light -> "Light"
        | ThemeMode.Dark -> "Dark"

    /// Lowercase path segment for a `ThemeMode` (`"light"` or `"dark"`).
    let slug (mode: ThemeMode) : string =
        match mode with
        | ThemeMode.Light -> "light"
        | ThemeMode.Dark -> "dark"

    /// Parse a `ThemeMode` case-insensitively.
    let tryParse (s: string) : ThemeMode option =
        if isNull s then
            None
        else
            match s.Trim().ToLowerInvariant() with
            | "light" -> Some ThemeMode.Light
            | "dark" -> Some ThemeMode.Dark
            | _ -> None

/// Concrete structural surface layer against which colours and contrast floors resolve.
[<RequireQualifiedAccess>]
type ConcreteSurface =
    | Canvas
    | Region
    | Sunken
    | Chrome
    | Overlay

/// Functions over `ConcreteSurface`.
module ConcreteSurface =

    /// All five concrete surfaces in canonical order.
    let all: ConcreteSurface list =
        [ ConcreteSurface.Canvas
          ConcreteSurface.Region
          ConcreteSurface.Sunken
          ConcreteSurface.Chrome
          ConcreteSurface.Overlay ]

    /// Wire and JSON token for a `ConcreteSurface`.
    let toString (surface: ConcreteSurface) : string =
        match surface with
        | ConcreteSurface.Canvas -> "Canvas"
        | ConcreteSurface.Region -> "Region"
        | ConcreteSurface.Sunken -> "Sunken"
        | ConcreteSurface.Chrome -> "Chrome"
        | ConcreteSurface.Overlay -> "Overlay"

    /// Lowercase CSS and DTCG slug for a `ConcreteSurface`.
    let cssSlug (surface: ConcreteSurface) : string =
        match surface with
        | ConcreteSurface.Canvas -> "canvas"
        | ConcreteSurface.Region -> "region"
        | ConcreteSurface.Sunken -> "sunken"
        | ConcreteSurface.Chrome -> "chrome"
        | ConcreteSurface.Overlay -> "overlay"

    /// Parse a `ConcreteSurface` case-insensitively.
    let tryParse (s: string) : ConcreteSurface option =
        if isNull s then
            None
        else
            match s.Trim().ToLowerInvariant() with
            | "canvas" -> Some ConcreteSurface.Canvas
            | "region" -> Some ConcreteSurface.Region
            | "sunken" -> Some ConcreteSurface.Sunken
            | "chrome" -> Some ConcreteSurface.Chrome
            | "overlay" -> Some ConcreteSurface.Overlay
            | _ -> None

/// Authoring-side surface role (`Auto` delegates to container/landmark rules or inherits enclosing surface).
[<RequireQualifiedAccess>]
type DesignerSurface =
    | Auto
    | Canvas
    | Region
    | Sunken
    | Chrome
    | Overlay

/// Functions over `DesignerSurface`.
module DesignerSurface =

    /// Project a non-`Auto` `DesignerSurface` to its `ConcreteSurface`.
    let toConcrete (surface: DesignerSurface) : ConcreteSurface option =
        match surface with
        | DesignerSurface.Auto -> None
        | DesignerSurface.Canvas -> Some ConcreteSurface.Canvas
        | DesignerSurface.Region -> Some ConcreteSurface.Region
        | DesignerSurface.Sunken -> Some ConcreteSurface.Sunken
        | DesignerSurface.Chrome -> Some ConcreteSurface.Chrome
        | DesignerSurface.Overlay -> Some ConcreteSurface.Overlay

    /// Lift a `ConcreteSurface` to `DesignerSurface`.
    let ofConcrete (surface: ConcreteSurface) : DesignerSurface =
        match surface with
        | ConcreteSurface.Canvas -> DesignerSurface.Canvas
        | ConcreteSurface.Region -> DesignerSurface.Region
        | ConcreteSurface.Sunken -> DesignerSurface.Sunken
        | ConcreteSurface.Chrome -> DesignerSurface.Chrome
        | ConcreteSurface.Overlay -> DesignerSurface.Overlay

    /// Wire and JSON token for a `DesignerSurface`.
    let toString (surface: DesignerSurface) : string =
        match surface with
        | DesignerSurface.Auto -> "Auto"
        | DesignerSurface.Canvas -> "Canvas"
        | DesignerSurface.Region -> "Region"
        | DesignerSurface.Sunken -> "Sunken"
        | DesignerSurface.Chrome -> "Chrome"
        | DesignerSurface.Overlay -> "Overlay"

    /// Parse a `DesignerSurface` case-insensitively.
    let tryParse (s: string) : DesignerSurface option =
        if isNull s then
            None
        else
            match s.Trim().ToLowerInvariant() with
            | "auto" -> Some DesignerSurface.Auto
            | other -> ConcreteSurface.tryParse other |> Option.map ofConcrete

/// Concrete fill and boundary treatment resolved for a component against its enclosing surface.
[<RequireQualifiedAccess>]
type ConcreteAppearance =
    | Plain
    | Subtle
    | Outline
    | Solid

/// Functions over `ConcreteAppearance`.
module ConcreteAppearance =

    /// All four concrete appearances in canonical order.
    let all: ConcreteAppearance list =
        [ ConcreteAppearance.Plain
          ConcreteAppearance.Subtle
          ConcreteAppearance.Outline
          ConcreteAppearance.Solid ]

    /// Wire and JSON token for a `ConcreteAppearance`.
    let toString (appearance: ConcreteAppearance) : string =
        match appearance with
        | ConcreteAppearance.Plain -> "Plain"
        | ConcreteAppearance.Subtle -> "Subtle"
        | ConcreteAppearance.Outline -> "Outline"
        | ConcreteAppearance.Solid -> "Solid"

    /// Lowercase CSS slug for a `ConcreteAppearance`.
    let cssSlug (appearance: ConcreteAppearance) : string =
        match appearance with
        | ConcreteAppearance.Plain -> "plain"
        | ConcreteAppearance.Subtle -> "subtle"
        | ConcreteAppearance.Outline -> "outline"
        | ConcreteAppearance.Solid -> "solid"

    /// Parse a `ConcreteAppearance` case-insensitively.
    let tryParse (s: string) : ConcreteAppearance option =
        if isNull s then
            None
        else
            match s.Trim().ToLowerInvariant() with
            | "plain" -> Some ConcreteAppearance.Plain
            | "subtle" -> Some ConcreteAppearance.Subtle
            | "outline" -> Some ConcreteAppearance.Outline
            | "solid" -> Some ConcreteAppearance.Solid
            | _ -> None

/// Authoring-side appearance (`Auto` delegates to the active design language's rule table).
[<RequireQualifiedAccess>]
type DesignerAppearance =
    | Auto
    | Plain
    | Subtle
    | Outline
    | Solid

/// Functions over `DesignerAppearance`.
module DesignerAppearance =

    /// Project a non-`Auto` `DesignerAppearance` to its `ConcreteAppearance`.
    let toConcrete (appearance: DesignerAppearance) : ConcreteAppearance option =
        match appearance with
        | DesignerAppearance.Auto -> None
        | DesignerAppearance.Plain -> Some ConcreteAppearance.Plain
        | DesignerAppearance.Subtle -> Some ConcreteAppearance.Subtle
        | DesignerAppearance.Outline -> Some ConcreteAppearance.Outline
        | DesignerAppearance.Solid -> Some ConcreteAppearance.Solid

    /// Lift a `ConcreteAppearance` to `DesignerAppearance`.
    let ofConcrete (appearance: ConcreteAppearance) : DesignerAppearance =
        match appearance with
        | ConcreteAppearance.Plain -> DesignerAppearance.Plain
        | ConcreteAppearance.Subtle -> DesignerAppearance.Subtle
        | ConcreteAppearance.Outline -> DesignerAppearance.Outline
        | ConcreteAppearance.Solid -> DesignerAppearance.Solid

    /// Wire and JSON token for a `DesignerAppearance`.
    let toString (appearance: DesignerAppearance) : string =
        match appearance with
        | DesignerAppearance.Auto -> "Auto"
        | DesignerAppearance.Plain -> "Plain"
        | DesignerAppearance.Subtle -> "Subtle"
        | DesignerAppearance.Outline -> "Outline"
        | DesignerAppearance.Solid -> "Solid"

    /// Parse a `DesignerAppearance` case-insensitively.
    let tryParse (s: string) : DesignerAppearance option =
        if isNull s then
            None
        else
            match s.Trim().ToLowerInvariant() with
            | "auto" -> Some DesignerAppearance.Auto
            | other -> ConcreteAppearance.tryParse other |> Option.map ofConcrete

/// Designer-side semantic landmark container roles orthogonal to layout mode.
[<RequireQualifiedAccess>]
type DesignerBoxRole =
    | Group
    | Section
    | Main
    | Navigation
    | Aside
    | Header
    | Footer

/// Functions over `DesignerBoxRole`.
module DesignerBoxRole =

    /// All landmark box roles in canonical order.
    let all: DesignerBoxRole list =
        [ DesignerBoxRole.Group
          DesignerBoxRole.Section
          DesignerBoxRole.Main
          DesignerBoxRole.Navigation
          DesignerBoxRole.Aside
          DesignerBoxRole.Header
          DesignerBoxRole.Footer ]

    /// Wire and JSON token for a `DesignerBoxRole`.
    let toString (role: DesignerBoxRole) : string =
        match role with
        | DesignerBoxRole.Group -> "Group"
        | DesignerBoxRole.Section -> "Section"
        | DesignerBoxRole.Main -> "Main"
        | DesignerBoxRole.Navigation -> "Navigation"
        | DesignerBoxRole.Aside -> "Aside"
        | DesignerBoxRole.Header -> "Header"
        | DesignerBoxRole.Footer -> "Footer"

    /// Parse a `DesignerBoxRole` case-insensitively (also accepting legacy `"Card"` and `"Dashboard"` as `Section`).
    let tryParse (s: string) : DesignerBoxRole option =
        if isNull s then
            None
        else
            match s.Trim().ToLowerInvariant() with
            | "group" -> Some DesignerBoxRole.Group
            | "section"
            | "card"
            | "dashboard" -> Some DesignerBoxRole.Section
            | "main" -> Some DesignerBoxRole.Main
            | "navigation"
            | "nav" -> Some DesignerBoxRole.Navigation
            | "aside" -> Some DesignerBoxRole.Aside
            | "header" -> Some DesignerBoxRole.Header
            | "footer" -> Some DesignerBoxRole.Footer
            | _ -> None

    /// Map a `Fuaran.UI.Types.BoxRole` to its matching `DesignerBoxRole`.
    let ofLegacyBoxRole (role: BoxRole) : DesignerBoxRole =
        match role with
        | BoxRole.Group -> DesignerBoxRole.Group
        | BoxRole.Section -> DesignerBoxRole.Section
        | BoxRole.Main -> DesignerBoxRole.Main
        | BoxRole.Navigation -> DesignerBoxRole.Navigation
        | BoxRole.Aside -> DesignerBoxRole.Aside
        | BoxRole.Header -> DesignerBoxRole.Header
        | BoxRole.Footer -> DesignerBoxRole.Footer

/// Luminance polarity of a concrete surface (allowing e.g. a dark `Chrome` navigation rail inside `Light` mode).
[<RequireQualifiedAccess>]
type SurfacePolarity =
    | LightSurface
    | DarkSurface

/// Functions over `SurfacePolarity`.
module SurfacePolarity =

    /// Wire and JSON token for `SurfacePolarity`.
    let toString (p: SurfacePolarity) : string =
        match p with
        | SurfacePolarity.LightSurface -> "LightSurface"
        | SurfacePolarity.DarkSurface -> "DarkSurface"

    /// Parse a `SurfacePolarity` case-insensitively.
    let tryParse (s: string) : SurfacePolarity option =
        if isNull s then
            None
        else
            match s.Trim().ToLowerInvariant() with
            | "lightsurface"
            | "light" -> Some SurfacePolarity.LightSurface
            | "darksurface"
            | "dark" -> Some SurfacePolarity.DarkSurface
            | _ -> None

/// Spacing and control density profile for a compiled theme.
[<RequireQualifiedAccess>]
type DensityProfile =
    | Compact
    | Standard
    | Spacious

/// Functions over `DensityProfile`.
module DensityProfile =

    /// Wire and JSON token for `DensityProfile`.
    let toString (d: DensityProfile) : string =
        match d with
        | DensityProfile.Compact -> "Compact"
        | DensityProfile.Standard -> "Standard"
        | DensityProfile.Spacious -> "Spacious"

    /// Parse a `DensityProfile` case-insensitively.
    let tryParse (s: string) : DensityProfile option =
        if isNull s then
            None
        else
            match s.Trim().ToLowerInvariant() with
            | "compact" -> Some DensityProfile.Compact
            | "standard" -> Some DensityProfile.Standard
            | "spacious" -> Some DensityProfile.Spacious
            | _ -> None

    /// Convert from `Fuaran.UI.Types.StyleWeight`.
    let ofStyleWeight (w: StyleWeight) : DensityProfile =
        match w with
        | StyleWeight.Compact -> DensityProfile.Compact
        | StyleWeight.Standard -> DensityProfile.Standard
        | StyleWeight.Spacious -> DensityProfile.Spacious

    /// Convert to `Fuaran.UI.Types.StyleWeight`.
    let toStyleWeight (d: DensityProfile) : StyleWeight =
        match d with
        | DensityProfile.Compact -> StyleWeight.Compact
        | DensityProfile.Standard -> StyleWeight.Standard
        | DensityProfile.Spacious -> StyleWeight.Spacious

/// Controls how extensively brand identity and accent hues appear across chrome surfaces and callouts.
[<RequireQualifiedAccess>]
type ChromaticDistribution =
    /// Editorial / instrument: neutral chrome and surfaces, focal accents only.
    | Restrained
    /// Tinted chrome rail + subtle tonal callouts/badges.
    | Balanced
    /// Deep chromatic structural chrome + rich secondary tints.
    | Expressive

/// Functions over `ChromaticDistribution`.
module ChromaticDistribution =

    /// All chromatic distribution modes in canonical order.
    let all: ChromaticDistribution list =
        [ ChromaticDistribution.Restrained
          ChromaticDistribution.Balanced
          ChromaticDistribution.Expressive ]

    /// Wire and JSON token for `ChromaticDistribution`.
    let toString (d: ChromaticDistribution) : string =
        match d with
        | ChromaticDistribution.Restrained -> "Restrained"
        | ChromaticDistribution.Balanced -> "Balanced"
        | ChromaticDistribution.Expressive -> "Expressive"

    /// Parse a `ChromaticDistribution` case-insensitively.
    let tryParse (s: string) : ChromaticDistribution option =
        if isNull s then
            None
        else
            match s.Trim().ToLowerInvariant() with
            | "restrained" -> Some ChromaticDistribution.Restrained
            | "balanced" -> Some ChromaticDistribution.Balanced
            | "expressive" -> Some ChromaticDistribution.Expressive
            | _ -> None

/// Visual separation strategy applied to semantic `Section` and `Aside` containers.
[<RequireQualifiedAccess>]
type SeparationStrategy =
    /// Editorial: transparent fill/border/rule; proximity and type hierarchy carry grouping.
    | Whitespace
    /// Swiss modernist: transparent fill/border + 1px hairline top/start rules.
    | Rules
    /// Architectural: Region/Sunken subtle fill, 0px border, 0px rule.
    | TonalSurfaces
    /// Technical instrument: Canvas fill + crisp 1px structural border.
    | Borders
    /// Layered app: Region fill + ambient/key shadow.
    | Elevation

/// Functions over `SeparationStrategy`.
module SeparationStrategy =

    /// All five separation strategies in canonical order.
    let all: SeparationStrategy list =
        [ SeparationStrategy.Whitespace
          SeparationStrategy.Rules
          SeparationStrategy.TonalSurfaces
          SeparationStrategy.Borders
          SeparationStrategy.Elevation ]

    /// Wire and JSON token for `SeparationStrategy`.
    let toString (s: SeparationStrategy) : string =
        match s with
        | SeparationStrategy.Whitespace -> "Whitespace"
        | SeparationStrategy.Rules -> "Rules"
        | SeparationStrategy.TonalSurfaces -> "TonalSurfaces"
        | SeparationStrategy.Borders -> "Borders"
        | SeparationStrategy.Elevation -> "Elevation"

    /// Parse a `SeparationStrategy` case-insensitively.
    let tryParse (s: string) : SeparationStrategy option =
        if isNull s then
            None
        else
            match s.Trim().ToLowerInvariant() with
            | "whitespace" -> Some SeparationStrategy.Whitespace
            | "rules" -> Some SeparationStrategy.Rules
            | "tonalsurfaces"
            | "tonal-surfaces"
            | "tonal_surfaces" -> Some SeparationStrategy.TonalSurfaces
            | "borders" -> Some SeparationStrategy.Borders
            | "elevation" -> Some SeparationStrategy.Elevation
            | _ -> None

/// Richer perceptual and structural theme constraints evaluated by `Fuaran.UI.ColourDesigner`
/// and promoted into first-class `Fuaran.UI.ThemeManifest.InvariantKind` cases.
[<RequireQualifiedAccess>]
type DesignerInvariant =
    /// Non-text UI control or indicator contrast floor (e.g. `3.0` for borders, focus rings, selection bars).
    | NonTextContrastFloor of role: string * againstRole: string * minRatio: float
    /// Permitted OKLCH lightness interval `[Min, Max]` on a resolved colour token or slot.
    | LightnessEnvelope of token: string * envelope: LightnessEnvelope
    /// Permitted OKLCH chroma interval `[Min, Max]` on a resolved colour token or slot.
    | ChromaEnvelope of token: string * envelope: ChromaEnvelope
    /// Minimum pairwise OKLab `DeltaE * 100` separation between two semantic colour roles (e.g. `Brand` vs `Critical`).
    | PerceptualSeparation of roleA: string * roleB: string * minDeltaE: float * includeCvd: bool
    /// Heatmap or analytical colour ramp gate (step separation, monotonicity or midpoint neutrality, and label contrast).
    | RampValid of rampToken: string * kind: RampKind * labelToken: string

/// Soft-weighted `DesignerInvariant` pairing a constraint with its Draco weight.
type WeightedDesignerInvariant =
    { Invariant: DesignerInvariant
      Weight: float }

/// Conversion and wire helpers for `DesignerInvariant`, delegating directly to `Fuaran.UI.ThemeManifest.InvariantKind`.
module DesignerInvariant =

    let private tryField (name: string) (fields: (string * JVal) list) : JVal option =
        fields |> List.tryPick (fun (k, v) -> if k = name then Some v else None)

    let private asString (v: JVal) : string option =
        match v with
        | JStr s -> Some s
        | _ -> None

    let private asBool (v: JVal) : bool option =
        match v with
        | JBool b -> Some b
        | _ -> None

    /// Project a `DesignerInvariant` directly into its promoted `Fuaran.UI.ThemeManifest.InvariantKind` carrier.
    let toManifestInvariant (weight: float) (inv: DesignerInvariant) : Invariant =
        let kindVal =
            match inv with
            | DesignerInvariant.NonTextContrastFloor(role, againstRole, minRatio) ->
                InvariantKind.NonTextContrastFloor(role, againstRole, minRatio)
            | DesignerInvariant.LightnessEnvelope(token, env) ->
                InvariantKind.LightnessEnvelope(token, env.Min, env.Max)
            | DesignerInvariant.ChromaEnvelope(token, env) -> InvariantKind.ChromaEnvelope(token, env.Min, env.Max)
            | DesignerInvariant.PerceptualSeparation(roleA, roleB, minDeltaE, includeCvd) ->
                InvariantKind.PerceptualSeparation(roleA, roleB, minDeltaE, includeCvd)
            | DesignerInvariant.RampValid(rampToken, rk, labelToken) ->
                InvariantKind.RampValid(rampToken, rk, labelToken)

        Invariant.createWeighted weight kindVal

    /// Canonical wire discriminator for a `DesignerInvariant`, delegated to `ThemeManifest.Invariant.kind`.
    let kind (inv: DesignerInvariant) : string =
        toManifestInvariant Invariant.DefaultWeight inv |> Invariant.kind

    /// Create a `WeightedDesignerInvariant` with default weight `1.0`.
    let create (inv: DesignerInvariant) : WeightedDesignerInvariant =
        { Invariant = inv
          Weight = Invariant.DefaultWeight }

    /// Create a `WeightedDesignerInvariant` with an explicit weight.
    let createWeighted (weight: float) (inv: DesignerInvariant) : WeightedDesignerInvariant =
        { Invariant = inv; Weight = weight }

    /// Project a `WeightedDesignerInvariant` into a `Fuaran.UI.ThemeManifest.Invariant`.
    let weightedToManifestInvariant (w: WeightedDesignerInvariant) : Invariant =
        toManifestInvariant w.Weight w.Invariant

    /// Attempt to recover a `WeightedDesignerInvariant` from a `Fuaran.UI.ThemeManifest.Invariant`.
    /// Returns `Ok None` for non-perceptual manifest `InvariantKind` cases or unrecognised `Unknown` kinds,
    /// `Ok (Some ...)` when one of the five promoted kinds validates within designer bounds, and `Error` when
    /// one of the five kinds carries out-of-range or empty member payloads.
    let tryFromManifestInvariant (inv: Invariant) : Result<WeightedDesignerInvariant option, string> =
        let wrap (d: DesignerInvariant) =
            Ok(Some { Invariant = d; Weight = inv.Weight })

        let validateNonText (role: string) (against: string) (ratio: float) =
            if role <> "" && against <> "" && ratio >= 1.0 && ratio <= 21.0 then
                wrap (DesignerInvariant.NonTextContrastFloor(role, against, ratio))
            else
                Error
                    "NonTextContrastFloor requires non-empty 'role', non-empty 'againstRole', and 'minRatio' in [1.0, 21.0]."

        let validateLightness (tok: string) (lo: float) (hi: float) =
            if tok <> "" && lo >= 0.0 && hi <= 1.0 && lo <= hi then
                wrap (DesignerInvariant.LightnessEnvelope(tok, { Min = lo; Max = hi }))
            else
                Error "LightnessEnvelope requires non-empty 'token' and 0.0 <= 'min' <= 'max' <= 1.0."

        let validateChroma (tok: string) (lo: float) (hi: float) =
            if tok <> "" && lo >= 0.0 && lo <= hi then
                wrap (DesignerInvariant.ChromaEnvelope(tok, { Min = lo; Max = hi }))
            else
                Error "ChromaEnvelope requires non-empty 'token' and 0.0 <= 'min' <= 'max'."

        let validateSeparation (a: string) (b: string) (minDe: float) (cvd: bool) =
            if a <> "" && b <> "" && minDe >= 0.0 then
                wrap (DesignerInvariant.PerceptualSeparation(a, b, minDe, cvd))
            else
                Error
                    "PerceptualSeparation requires non-empty 'roleA', non-empty 'roleB', 'minDeltaE' >= 0.0, and boolean 'includeCvd'."

        let validateRamp (rt: string) (rk: RampKind) (lt: string) =
            if rt <> "" && lt <> "" then
                wrap (DesignerInvariant.RampValid(rt, rk, lt))
            else
                Error
                    "RampValid requires non-empty 'rampToken', 'rampKind' ('Sequential' or 'Diverging'), and non-empty 'labelToken'."

        match inv.Kind with
        | InvariantKind.ContrastFloor _
        | InvariantKind.UsageBudget _
        | InvariantKind.MotionVoice _
        | InvariantKind.ChartSeriesDistinct -> Ok None
        | InvariantKind.NonTextContrastFloor(role, against, ratio) -> validateNonText role against ratio
        | InvariantKind.LightnessEnvelope(tok, lo, hi) -> validateLightness tok lo hi
        | InvariantKind.ChromaEnvelope(tok, lo, hi) -> validateChroma tok lo hi
        | InvariantKind.PerceptualSeparation(a, b, minDe, cvd) -> validateSeparation a b minDe cvd
        | InvariantKind.RampValid(rt, rk, lt) -> validateRamp rt rk lt
        | InvariantKind.Unknown(k, members) ->
            match k with
            | "NonTextContrastFloor" ->
                match
                    tryField "role" members |> Option.bind asString,
                    tryField "againstRole" members |> Option.bind asString,
                    tryField "minRatio" members |> Option.bind JVal.asFloat
                with
                | Some role, Some against, Some ratio -> validateNonText role against ratio
                | _ ->
                    Error
                        "NonTextContrastFloor requires non-empty 'role', non-empty 'againstRole', and 'minRatio' in [1.0, 21.0]."
            | "LightnessEnvelope" ->
                match
                    tryField "token" members |> Option.bind asString,
                    tryField "min" members |> Option.bind JVal.asFloat,
                    tryField "max" members |> Option.bind JVal.asFloat
                with
                | Some tok, Some lo, Some hi -> validateLightness tok lo hi
                | _ -> Error "LightnessEnvelope requires non-empty 'token' and 0.0 <= 'min' <= 'max' <= 1.0."
            | "ChromaEnvelope" ->
                match
                    tryField "token" members |> Option.bind asString,
                    tryField "min" members |> Option.bind JVal.asFloat,
                    tryField "max" members |> Option.bind JVal.asFloat
                with
                | Some tok, Some lo, Some hi -> validateChroma tok lo hi
                | _ -> Error "ChromaEnvelope requires non-empty 'token' and 0.0 <= 'min' <= 'max'."
            | "PerceptualSeparation" ->
                match
                    tryField "roleA" members |> Option.bind asString,
                    tryField "roleB" members |> Option.bind asString,
                    tryField "minDeltaE" members |> Option.bind JVal.asFloat,
                    tryField "includeCvd" members |> Option.bind asBool
                with
                | Some a, Some b, Some minDe, Some cvd -> validateSeparation a b minDe cvd
                | _ ->
                    Error
                        "PerceptualSeparation requires non-empty 'roleA', non-empty 'roleB', 'minDeltaE' >= 0.0, and boolean 'includeCvd'."
            | "RampValid" ->
                let parseRampKind (s: string) =
                    match s.Trim().ToLowerInvariant() with
                    | "sequential" -> Some RampKind.Sequential
                    | "diverging" -> Some RampKind.Diverging
                    | _ -> None

                match
                    tryField "rampToken" members |> Option.bind asString,
                    tryField "rampKind" members |> Option.bind asString |> Option.bind parseRampKind,
                    tryField "labelToken" members |> Option.bind asString
                with
                | Some rt, Some rk, Some lt -> validateRamp rt rk lt
                | _ ->
                    Error
                        "RampValid requires non-empty 'rampToken', 'rampKind' ('Sequential' or 'Diverging'), and non-empty 'labelToken'."
            | _ -> Ok None

/// Total 7-tone container indexed by `ToneVariant`.
type ToneMap<'T> =
    { Default: 'T
      Subdued: 'T
      Brand: 'T
      Success: 'T
      Warning: 'T
      Critical: 'T
      Info: 'T }

/// Functions over `ToneMap`.
module ToneMap =

    /// All seven `ToneVariant` values in canonical order.
    let allTones: ToneVariant list =
        [ ToneVariant.Default
          ToneVariant.Subdued
          ToneVariant.Brand
          ToneVariant.Success
          ToneVariant.Warning
          ToneVariant.Critical
          ToneVariant.Info ]

    /// Lowercase CSS token slug for a `ToneVariant`.
    let toneSlug (tone: ToneVariant) : string =
        match tone with
        | ToneVariant.Default -> "default"
        | ToneVariant.Subdued -> "subdued"
        | ToneVariant.Brand -> "brand"
        | ToneVariant.Success -> "success"
        | ToneVariant.Warning -> "warning"
        | ToneVariant.Critical -> "critical"
        | ToneVariant.Info -> "info"

    /// Parse a `ToneVariant` case-insensitively.
    let tryParseTone (s: string) : ToneVariant option =
        if isNull s then
            None
        else
            match s.Trim().ToLowerInvariant() with
            | "default" -> Some ToneVariant.Default
            | "subdued" -> Some ToneVariant.Subdued
            | "brand" -> Some ToneVariant.Brand
            | "success" -> Some ToneVariant.Success
            | "warning" -> Some ToneVariant.Warning
            | "critical" -> Some ToneVariant.Critical
            | "info" -> Some ToneVariant.Info
            | _ -> None

    /// Look up the entry for `tone`.
    let get (tone: ToneVariant) (m: ToneMap<'T>) : 'T =
        match tone with
        | ToneVariant.Default -> m.Default
        | ToneVariant.Subdued -> m.Subdued
        | ToneVariant.Brand -> m.Brand
        | ToneVariant.Success -> m.Success
        | ToneVariant.Warning -> m.Warning
        | ToneVariant.Critical -> m.Critical
        | ToneVariant.Info -> m.Info

    /// Return a copy of `m` with `tone` updated to `value`.
    let set (tone: ToneVariant) (value: 'T) (m: ToneMap<'T>) : ToneMap<'T> =
        match tone with
        | ToneVariant.Default -> { m with Default = value }
        | ToneVariant.Subdued -> { m with Subdued = value }
        | ToneVariant.Brand -> { m with Brand = value }
        | ToneVariant.Success -> { m with Success = value }
        | ToneVariant.Warning -> { m with Warning = value }
        | ToneVariant.Critical -> { m with Critical = value }
        | ToneVariant.Info -> { m with Info = value }

    /// Build a `ToneMap` by evaluating `f` on every `ToneVariant`.
    let init (f: ToneVariant -> 'T) : ToneMap<'T> =
        { Default = f ToneVariant.Default
          Subdued = f ToneVariant.Subdued
          Brand = f ToneVariant.Brand
          Success = f ToneVariant.Success
          Warning = f ToneVariant.Warning
          Critical = f ToneVariant.Critical
          Info = f ToneVariant.Info }

    /// Map `f` across all seven tones.
    let map (f: ToneVariant -> 'T -> 'U) (m: ToneMap<'T>) : ToneMap<'U> = init (fun t -> f t (get t m))

    /// Enumerate `(ToneVariant, value)` pairs in canonical order.
    let toList (m: ToneMap<'T>) : (ToneVariant * 'T) list =
        allTones |> List.map (fun t -> t, get t m)

/// Total 5-surface container indexed by `ConcreteSurface`.
type SurfaceMap<'T> =
    { Canvas: 'T
      Region: 'T
      Sunken: 'T
      Chrome: 'T
      Overlay: 'T }

/// Functions over `SurfaceMap`.
module SurfaceMap =

    /// Look up the entry for `surface`.
    let get (surface: ConcreteSurface) (m: SurfaceMap<'T>) : 'T =
        match surface with
        | ConcreteSurface.Canvas -> m.Canvas
        | ConcreteSurface.Region -> m.Region
        | ConcreteSurface.Sunken -> m.Sunken
        | ConcreteSurface.Chrome -> m.Chrome
        | ConcreteSurface.Overlay -> m.Overlay

    /// Return a copy of `m` with `surface` updated to `value`.
    let set (surface: ConcreteSurface) (value: 'T) (m: SurfaceMap<'T>) : SurfaceMap<'T> =
        match surface with
        | ConcreteSurface.Canvas -> { m with Canvas = value }
        | ConcreteSurface.Region -> { m with Region = value }
        | ConcreteSurface.Sunken -> { m with Sunken = value }
        | ConcreteSurface.Chrome -> { m with Chrome = value }
        | ConcreteSurface.Overlay -> { m with Overlay = value }

    /// Build a `SurfaceMap` by evaluating `f` on every `ConcreteSurface`.
    let init (f: ConcreteSurface -> 'T) : SurfaceMap<'T> =
        { Canvas = f ConcreteSurface.Canvas
          Region = f ConcreteSurface.Region
          Sunken = f ConcreteSurface.Sunken
          Chrome = f ConcreteSurface.Chrome
          Overlay = f ConcreteSurface.Overlay }

    /// Map `f` across all five concrete surfaces.
    let map (f: ConcreteSurface -> 'T -> 'U) (m: SurfaceMap<'T>) : SurfaceMap<'U> = init (fun s -> f s (get s m))

    /// Enumerate `(ConcreteSurface, value)` pairs in canonical order.
    let toList (m: SurfaceMap<'T>) : (ConcreteSurface * 'T) list =
        ConcreteSurface.all |> List.map (fun s -> s, get s m)

/// Error categories returned by bounded JSON codecs across `Fuaran.UI.ColourDesigner`.
[<RequireQualifiedAccess>]
type CodecErrorCode =
    | MalformedJson
    | LimitExceeded
    | WrongType
    | MissingField
    | UnknownToken
    | OutOfRange
    | CycleDetected

/// Structured refusal from a bounded `Fuaran.UI.ColourDesigner` JSON decoder.
type CodecError =
    { Code: CodecErrorCode
      Path: string
      Message: string }

/// Internal and public bounded JSON codec helpers enforcing `WIRE_FORMAT §21.1` limits.
module JsonCodec =

    /// Default `WIRE_FORMAT §21.1` syntactic limits (`MaxJsonDepth = 256`, `MaxDocumentBytes = 33,554,432`,
    /// `MaxStringLength = 1,048,576`, `MaxArrayLength = 100,000`).
    let defaultLimits: JsonLimits =
        { MaxDepth = Fuaran.UI.WireLimits.MaxJsonDepth
          MaxStringLength = Fuaran.UI.WireLimits.MaxStringLength
          MaxArrayLength = Fuaran.UI.WireLimits.MaxArrayLength
          MaxObjectMembers = Fuaran.UI.WireLimits.MaxArrayLength
          MaxDocumentBytes = Fuaran.UI.WireLimits.MaxDocumentBytes }

    /// Format a `CodecError` as a human-readable diagnostic sentence.
    let renderError (err: CodecError) : string =
        sprintf "[%A at %s] %s" err.Code err.Path err.Message

    /// Build a `CodecError`.
    let fail (code: CodecErrorCode) (path: string) (message: string) : Result<'T, CodecError> =
        Error
            { Code = code
              Path = path
              Message = message }

    /// Tiny Fable-portable computation-expression builder over `Result<'T, CodecError>`.
    type CodecResultBuilder() =
        member _.Bind(m: Result<'T, CodecError>, f: 'T -> Result<'U, CodecError>) : Result<'U, CodecError> =
            Result.bind f m

        member _.Return(x: 'T) : Result<'T, CodecError> = Ok x

        member _.ReturnFrom(m: Result<'T, CodecError>) : Result<'T, CodecError> = m

    /// Computation-expression builder instance for flat `let!` JSON decoding.
    let codecResult = CodecResultBuilder()

    /// Parse untrusted JSON text under `limits` through `Fuaran.Core.Json.read` (Fable-portable, bounded before allocation/recursion).
    let readBounded (limits: JsonLimits) (json: string) : Result<JVal, CodecError> =
        if isNull json then
            fail CodecErrorCode.MalformedJson "$" "JSON input string is null."
        elif
            limits.MaxDocumentBytes >= 0
            && Hash.utf8ByteCount json > limits.MaxDocumentBytes
        then
            fail
                CodecErrorCode.LimitExceeded
                "$"
                (sprintf
                    "Document of %d UTF-8 bytes exceeds MaxDocumentBytes = %d."
                    (Hash.utf8ByteCount json)
                    limits.MaxDocumentBytes)
        else
            let opts: ReadOptions =
                { Null = EraseMemberNull
                  Limits = limits }

            match Json.read opts json with
            | Ok root -> Ok root
            | Error refusal ->
                let de = DecodeError.ofJsonRefusal refusal

                let code =
                    if not (isNull de.Expected) && de.Expected.StartsWith "within the " then
                        CodecErrorCode.LimitExceeded
                    else
                        CodecErrorCode.MalformedJson

                let path = "$"
                fail code path (DecodeError.render de)

    /// Render a `JVal` to cross-host canonical JSON (`Ordinal`-sorted keys, canonical float layout).
    let writeCanonical (value: JVal) : string =
        Canonical.write Rendering.CrossHost value

    let asObj (path: string) (v: JVal) : Result<(string * JVal) list, CodecError> =
        match v with
        | JObj fields -> Ok fields
        | _ -> fail CodecErrorCode.WrongType path "Expected a JSON object."

    let asArr (path: string) (v: JVal) : Result<JVal list, CodecError> =
        match v with
        | JArr items -> Ok items
        | _ -> fail CodecErrorCode.WrongType path "Expected a JSON array."

    let asStr (path: string) (v: JVal) : Result<string, CodecError> =
        match v with
        | JStr s -> Ok s
        | _ -> fail CodecErrorCode.WrongType path "Expected a JSON string."

    let asNonEmptyStr (path: string) (v: JVal) : Result<string, CodecError> =
        match v with
        | JStr s when s.Trim() <> "" -> Ok s
        | JStr _ -> fail CodecErrorCode.OutOfRange path "Expected a non-empty string."
        | _ -> fail CodecErrorCode.WrongType path "Expected a JSON string."

    let asFloatVal (path: string) (v: JVal) : Result<float, CodecError> =
        match JVal.asFloat v with
        | Some f when not (System.Double.IsNaN f || System.Double.IsInfinity f) -> Ok f
        | _ -> fail CodecErrorCode.WrongType path "Expected a finite JSON number."

    let asIntVal (path: string) (v: JVal) : Result<int, CodecError> =
        match v with
        | JInt i -> Ok i
        | JFloat f when not (System.Double.IsNaN f || System.Double.IsInfinity f) && floor f = f -> Ok(int f)
        | _ -> fail CodecErrorCode.WrongType path "Expected a JSON integer."

    let asBoolVal (path: string) (v: JVal) : Result<bool, CodecError> =
        match v with
        | JBool b -> Ok b
        | _ -> fail CodecErrorCode.WrongType path "Expected a JSON boolean."

    let tryField (name: string) (fields: (string * JVal) list) : JVal option =
        fields |> List.tryPick (fun (k, v) -> if k = name then Some v else None)

    let reqField
        (path: string)
        (name: string)
        (fields: (string * JVal) list)
        (decode: string -> JVal -> Result<'T, CodecError>)
        : Result<'T, CodecError> =
        let childPath = path + "." + name

        match tryField name fields with
        | Some v -> decode childPath v
        | None -> fail CodecErrorCode.MissingField childPath (sprintf "Required field '%s' is missing." name)

    let optField
        (path: string)
        (name: string)
        (fields: (string * JVal) list)
        (decode: string -> JVal -> Result<'T, CodecError>)
        : Result<'T option, CodecError> =
        let childPath = path + "." + name

        match tryField name fields with
        | None -> Ok None
        | Some v -> decode childPath v |> Result.map Some

    let dfltField
        (path: string)
        (name: string)
        (defaultValue: 'T)
        (fields: (string * JVal) list)
        (decode: string -> JVal -> Result<'T, CodecError>)
        : Result<'T, CodecError> =
        optField path name fields decode
        |> Result.map (Option.defaultValue defaultValue)

    let decodeList
        (path: string)
        (decodeItem: string -> JVal -> Result<'T, CodecError>)
        (v: JVal)
        : Result<'T list, CodecError> =
        match asArr path v with
        | Error e -> Error e
        | Ok items ->
            let arr = items |> List.toArray
            let acc = ResizeArray<'T>(arr.Length)
            let mutable err: CodecError option = None
            let last = arr.Length - 1

            for i = 0 to last do
                if err.IsNone then
                    match decodeItem (sprintf "%s[%d]" path i) arr[i] with
                    | Ok x -> acc.Add x
                    | Error e -> err <- Some e

            match err with
            | Some e -> Error e
            | None ->
                let lastOut = acc.Count - 1

                Ok
                    [ for i = 0 to lastOut do
                          yield acc[i] ]

    /// Format a finite float to deterministic cross-host decimal text (up to 4 fractional digits,
    /// no trailing zeroes, no scientific notation, `-0` normalised to `"0"`).
    let formatDecimal (x: float) : string =
        if System.Double.IsNaN x || System.Double.IsInfinity x then
            "0"
        else
            let clamped = max -200000.0 (min 200000.0 x)
            let scaled = int (System.Math.Round(clamped * 10000.0))

            if scaled = 0 then
                "0"
            else
                let sign = if scaled < 0 then "-" else ""
                let absScaled = abs scaled
                let intPart = absScaled / 10000
                let fracPart = absScaled % 10000

                if fracPart = 0 then
                    sign + string intPart
                else
                    let fracStr = (string (10000 + fracPart)).Substring(1).TrimEnd('0')
                    sign + string intPart + "." + fracStr

    let encodeOklch (c: Oklch) : JVal =
        JObj [ "c", JFloat c.C; "h", JFloat c.H; "l", JFloat c.L ]

    let decodeOklch (path: string) (v: JVal) : Result<Oklch, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "l" f asFloatVal
            |> Result.bind (fun l ->
                reqField path "c" f asFloatVal
                |> Result.bind (fun c ->
                    reqField path "h" f asFloatVal
                    |> Result.bind (fun h ->
                        if l < 0.0 || l > 1.0 || c < 0.0 then
                            fail CodecErrorCode.OutOfRange path "OKLCH requires L in [0.0, 1.0] and C >= 0.0."
                        else
                            Ok
                                { L = l
                                  C = c
                                  H = Oklch.normalizeHue h }))))

    let encodeLightnessEnvelope (env: LightnessEnvelope) : JVal =
        JObj [ "max", JFloat env.Max; "min", JFloat env.Min ]

    let decodeLightnessEnvelope (path: string) (v: JVal) : Result<LightnessEnvelope, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "min" f asFloatVal
            |> Result.bind (fun lo ->
                reqField path "max" f asFloatVal
                |> Result.bind (fun hi ->
                    if lo < 0.0 || hi > 1.0 || lo > hi then
                        fail CodecErrorCode.OutOfRange path "LightnessEnvelope requires 0.0 <= min <= max <= 1.0."
                    else
                        Ok { Min = lo; Max = hi })))

    let encodeChromaEnvelope (env: ChromaEnvelope) : JVal =
        JObj [ "max", JFloat env.Max; "min", JFloat env.Min ]

    let decodeChromaEnvelope (path: string) (v: JVal) : Result<ChromaEnvelope, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "min" f asFloatVal
            |> Result.bind (fun lo ->
                reqField path "max" f asFloatVal
                |> Result.bind (fun hi ->
                    if lo < 0.0 || lo > hi then
                        fail CodecErrorCode.OutOfRange path "ChromaEnvelope requires 0.0 <= min <= max."
                    else
                        Ok { Min = lo; Max = hi })))

    let encodeToneMap (encodeItem: 'T -> JVal) (m: ToneMap<'T>) : JVal =
        JObj
            [ "brand", encodeItem m.Brand
              "critical", encodeItem m.Critical
              "default", encodeItem m.Default
              "info", encodeItem m.Info
              "subdued", encodeItem m.Subdued
              "success", encodeItem m.Success
              "warning", encodeItem m.Warning ]

    let decodeToneMap
        (decodeItem: string -> JVal -> Result<'T, CodecError>)
        (path: string)
        (v: JVal)
        : Result<ToneMap<'T>, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "default" f decodeItem
            |> Result.bind (fun d ->
                reqField path "subdued" f decodeItem
                |> Result.bind (fun sub ->
                    reqField path "brand" f decodeItem
                    |> Result.bind (fun br ->
                        reqField path "success" f decodeItem
                        |> Result.bind (fun suc ->
                            reqField path "warning" f decodeItem
                            |> Result.bind (fun warn ->
                                reqField path "critical" f decodeItem
                                |> Result.bind (fun crit ->
                                    reqField path "info" f decodeItem
                                    |> Result.map (fun inf ->
                                        { Default = d
                                          Subdued = sub
                                          Brand = br
                                          Success = suc
                                          Warning = warn
                                          Critical = crit
                                          Info = inf }))))))))

    let encodeSurfaceMap (encodeItem: 'T -> JVal) (m: SurfaceMap<'T>) : JVal =
        JObj
            [ "canvas", encodeItem m.Canvas
              "chrome", encodeItem m.Chrome
              "overlay", encodeItem m.Overlay
              "region", encodeItem m.Region
              "sunken", encodeItem m.Sunken ]

    let decodeSurfaceMap
        (decodeItem: string -> JVal -> Result<'T, CodecError>)
        (path: string)
        (v: JVal)
        : Result<SurfaceMap<'T>, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "canvas" f decodeItem
            |> Result.bind (fun canvas ->
                reqField path "region" f decodeItem
                |> Result.bind (fun region ->
                    reqField path "sunken" f decodeItem
                    |> Result.bind (fun sunken ->
                        reqField path "chrome" f decodeItem
                        |> Result.bind (fun chrome ->
                            reqField path "overlay" f decodeItem
                            |> Result.map (fun overlay ->
                                { Canvas = canvas
                                  Region = region
                                  Sunken = sunken
                                  Chrome = chrome
                                  Overlay = overlay }))))))

    let encodeSpacing (s: Spacing) : JVal =
        JObj
            [ "lg", JStr s.Lg
              "md", JStr s.Md
              "sm", JStr s.Sm
              "xl", JStr s.Xl
              "xs", JStr s.Xs ]

    let decodeSpacing (path: string) (v: JVal) : Result<Spacing, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "xs" f asNonEmptyStr
            |> Result.bind (fun xs ->
                reqField path "sm" f asNonEmptyStr
                |> Result.bind (fun sm ->
                    reqField path "md" f asNonEmptyStr
                    |> Result.bind (fun md ->
                        reqField path "lg" f asNonEmptyStr
                        |> Result.bind (fun lg ->
                            reqField path "xl" f asNonEmptyStr
                            |> Result.map (fun xl ->
                                { Xs = xs
                                  Sm = sm
                                  Md = md
                                  Lg = lg
                                  Xl = xl }))))))

    let encodeFontScale (fs: FontScale) : JVal =
        JObj
            [ "2xl", JStr fs.XXl
              "3xl", JStr fs.XXXl
              "base", JStr fs.Base
              "lg", JStr fs.Lg
              "sm", JStr fs.Sm
              "xl", JStr fs.Xl
              "xs", JStr fs.Xs ]

    let decodeFontScale (path: string) (v: JVal) : Result<FontScale, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "xs" f asNonEmptyStr
            |> Result.bind (fun xs ->
                reqField path "sm" f asNonEmptyStr
                |> Result.bind (fun sm ->
                    reqField path "base" f asNonEmptyStr
                    |> Result.bind (fun b ->
                        reqField path "lg" f asNonEmptyStr
                        |> Result.bind (fun lg ->
                            reqField path "xl" f asNonEmptyStr
                            |> Result.bind (fun xl ->
                                reqField path "2xl" f asNonEmptyStr
                                |> Result.bind (fun xxl ->
                                    reqField path "3xl" f asNonEmptyStr
                                    |> Result.map (fun xxxl ->
                                        { Xs = xs
                                          Sm = sm
                                          Base = b
                                          Lg = lg
                                          Xl = xl
                                          XXl = xxl
                                          XXXl = xxxl }))))))))

    let encodeFontWeight (fw: FontWeight) : JVal =
        JObj
            [ "bold", JInt fw.Bold
              "medium", JInt fw.Medium
              "regular", JInt fw.Regular
              "semibold", JInt fw.Semibold ]

    let decodeFontWeight (path: string) (v: JVal) : Result<FontWeight, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "regular" f asIntVal
            |> Result.bind (fun reg ->
                reqField path "medium" f asIntVal
                |> Result.bind (fun med ->
                    reqField path "semibold" f asIntVal
                    |> Result.bind (fun semi ->
                        reqField path "bold" f asIntVal
                        |> Result.map (fun bold ->
                            { Regular = reg
                              Medium = med
                              Semibold = semi
                              Bold = bold })))))

    let encodeLineHeight (lh: LineHeight) : JVal =
        JObj
            [ "normal", JFloat lh.Normal
              "relaxed", JFloat lh.Relaxed
              "tight", JFloat lh.Tight ]

    let decodeLineHeight (path: string) (v: JVal) : Result<LineHeight, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "tight" f asFloatVal
            |> Result.bind (fun t ->
                reqField path "normal" f asFloatVal
                |> Result.bind (fun n ->
                    reqField path "relaxed" f asFloatVal
                    |> Result.map (fun r -> { Tight = t; Normal = n; Relaxed = r }))))

    let encodeRadius (r: Radius) : JVal =
        JObj [ "full", JStr r.Full; "lg", JStr r.Lg; "md", JStr r.Md; "sm", JStr r.Sm ]

    let decodeRadius (path: string) (v: JVal) : Result<Radius, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "sm" f asNonEmptyStr
            |> Result.bind (fun sm ->
                reqField path "md" f asNonEmptyStr
                |> Result.bind (fun md ->
                    reqField path "lg" f asNonEmptyStr
                    |> Result.bind (fun lg ->
                        reqField path "full" f asNonEmptyStr
                        |> Result.map (fun full ->
                            { Sm = sm
                              Md = md
                              Lg = lg
                              Full = full })))))

    let encodeButtonSize (bs: ButtonSize) : JVal =
        JObj [ "fontSize", JStr bs.FontSize; "padX", JStr bs.PadX; "padY", JStr bs.PadY ]

    let decodeButtonSize (path: string) (v: JVal) : Result<ButtonSize, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "padY" f asNonEmptyStr
            |> Result.bind (fun py ->
                reqField path "padX" f asNonEmptyStr
                |> Result.bind (fun px ->
                    reqField path "fontSize" f asNonEmptyStr
                    |> Result.map (fun fs -> { PadY = py; PadX = px; FontSize = fs }))))

    let encodeBreakpoints (bp: Breakpoints) : JVal =
        JObj [ "lg", JStr bp.Lg; "md", JStr bp.Md; "sm", JStr bp.Sm ]

    let decodeBreakpoints (path: string) (v: JVal) : Result<Breakpoints, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "sm" f asNonEmptyStr
            |> Result.bind (fun sm ->
                reqField path "md" f asNonEmptyStr
                |> Result.bind (fun md ->
                    reqField path "lg" f asNonEmptyStr
                    |> Result.map (fun lg -> { Sm = sm; Md = md; Lg = lg }))))

/// Perceptual lightness/chroma envelopes and contrast targets governing one `(ThemeMode, ConcreteSurface)` context.
type SurfaceEnvelopeSpec =
    { Polarity: SurfacePolarity
      PreferredSurface: Oklch
      UsesIdentityHue: bool
      SurfaceLightness: LightnessEnvelope
      SurfaceChroma: ChromaEnvelope
      PrimaryInkLightness: LightnessEnvelope
      PrimaryInkChroma: ChromaEnvelope
      MinPrimaryInkContrast: float
      SecondaryInkLightness: LightnessEnvelope
      SecondaryInkChroma: ChromaEnvelope
      MinSecondaryInkContrast: float
      MutedInkLightness: LightnessEnvelope
      MutedInkChroma: ChromaEnvelope
      MinMutedInkContrast: float
      ToneFgLightness: LightnessEnvelope
      ToneFgChroma: ChromaEnvelope
      MinToneFgContrast: float
      SolidBgLightness: LightnessEnvelope
      SolidBgChroma: ChromaEnvelope
      MinOnSolidContrast: float
      SubtleTintDeltaL: float
      SubtleChromaScale: float
      ControlBorderMinContrast: float
      HoverLightnessShift: float
      ActiveLightnessShift: float }

/// Default seed and identity-tracking behaviour for one semantic `ToneVariant`.
type ToneGrammarSpec =
    { PreferredOklch: Oklch
      TracksIdentityHue: bool
      BaselineCanvasSubtleBgHex: string option
      BaselineCanvasSubtleBorderHex: string option
      BaselineCanvasFgHex: string option
      BaselineCanvasOutlineBorderHex: string option
      BaselineCanvasSolidBgHex: string option
      BaselineCanvasOnSolidHex: string option
      BaselineHoverSubtleBgHex: string option
      BaselineActiveSubtleBgHex: string option
      BaselineHoverFgHex: string option
      BaselineActiveFgHex: string option
      BaselineFocusBorderHex: string option
      BaselineHoverBorderHex: string option
      BaselineActiveBorderHex: string option
      BaselineDisabledBgHex: string option
      BaselineDisabledFgHex: string option
      BaselineDisabledBorderHex: string option }

/// Rule lowering `BoxRole` to a default `ConcreteSurface` when `DesignerSurface.Auto` is specified on a `Box`.
type BoxSurfaceRule =
    { BoxRole: DesignerBoxRole
      Surface: ConcreteSurface }

/// Pattern-matching rule lowering `(NodeKind, BoxRole, ToneVariant, ConcreteSurface)` to a `ConcreteAppearance`
/// when `DesignerAppearance.Auto` is specified. `None` on any filter axis acts as a wildcard.
type AutoAppearanceRule =
    { NodeKind: string option
      BoxRole: DesignerBoxRole option
      Tone: ToneVariant option
      Surface: ConcreteSurface option
      Appearance: ConcreteAppearance }

/// Typography voices and scale parameters declared by a design language.
type TypographyGrammarSpec =
    { DisplayFontFamily: string
      ReadingFontFamily: string
      SansFontFamily: string
      MonoFontFamily: string
      BaseSizePx: float
      ScaleRatio: float
      LineHeightBias: float
      TrackingBiasEm: float
      FontScale: FontScale
      FontWeight: FontWeight
      LineHeight: LineHeight }

/// Spacing, radius, border, focus-ring, tab, separation, and breakpoint geometry declared by a design language.
type GeometryGrammarSpec =
    { SpacingCompact: Spacing
      SpacingStandard: Spacing
      SpacingSpacious: Spacing
      Radius: Radius
      BorderWidth: string
      ButtonSizeCompact: ButtonSize
      ButtonSizeStandard: ButtonSize
      ButtonSizeSpacious: ButtonSize
      FocusRingWidth: string
      FocusRingOffset: string
      FocusRingStyle: string
      BaselineFocusRingColorHex: string option
      TabPaddingY: string
      TabPaddingX: string
      TabIndicatorHeight: string
      Breakpoints: Breakpoints
      DefaultSeparation: SeparationStrategy
      SecondarySeparationMix: SeparationStrategy option
      ReadingMeasureRem: float
      GutterCompact: string
      GutterStandard: string
      GutterSpacious: string
      ElevationShadowSm: string
      ElevationShadowMd: string }

/// Analytical chart series and sequential/diverging ramp parameters declared by a design language.
type ChartGrammarSpec =
    { DefaultSeriesHex: string list
      PositiveHex: string
      NegativeHex: string
      NeutralHex: string
      SequentialStops: int
      SequentialStartHue: float
      SequentialEndHue: float
      DivergingStops: int
      DivergingLowHue: float
      DivergingHighHue: float
      AllPairsDeltaEFloor: float }

/// Pure-data design-language constitution (`*.design-language.json`) serialisable across CLI, AI-tool, and
/// browser Studio boundaries under `WIRE_FORMAT §21.1` limits with zero dynamic assembly loading.
type DesignLanguageSpec =
    { Id: string
      Version: string
      Name: string
      Description: string
      LightSurfaces: SurfaceMap<SurfaceEnvelopeSpec>
      DarkSurfaces: SurfaceMap<SurfaceEnvelopeSpec>
      Tones: ToneMap<ToneGrammarSpec>
      BoxSurfaceRules: BoxSurfaceRule list
      AppearanceRules: AutoAppearanceRule list
      DefaultAppearance: ConcreteAppearance
      DefaultAccentOklch: Oklch option
      DefaultChromaticDistribution: ChromaticDistribution
      DefaultTonalDepth: float
      Typography: TypographyGrammarSpec
      Geometry: GeometryGrammarSpec
      Charts: ChartGrammarSpec
      ManifestInvariants: Invariant list
      DesignerInvariants: WeightedDesignerInvariant list }

/// Typed F# witness alias for `DesignLanguageSpec`, enabling in-process F# design-language packages and
/// pure-data JSON `--grammar` files to share one representation.
type DesignLanguageWitness = DesignLanguageSpec

/// Operations and `WIRE_FORMAT §21.1`-bounded canonical JSON codec for `DesignLanguageSpec`.
module DesignLanguageSpec =

    open JsonCodec

    /// Look up the `SurfaceEnvelopeSpec` for `(mode, surface)`.
    let surfaceEnvelope (mode: ThemeMode) (surface: ConcreteSurface) (spec: DesignLanguageSpec) : SurfaceEnvelopeSpec =
        match mode with
        | ThemeMode.Light -> SurfaceMap.get surface spec.LightSurfaces
        | ThemeMode.Dark -> SurfaceMap.get surface spec.DarkSurfaces

    /// Resolve `DesignerSurface` for `(nodeKind, boxRoleOpt)` against `parentSurface` using `boxRules`
    /// (§4.3 step 1 deterministic surface resolution).
    let resolveConcreteSurfaceWithRules
        (boxRules: BoxSurfaceRule list)
        (parentSurface: ConcreteSurface)
        (nodeKind: string)
        (boxRoleOpt: DesignerBoxRole option)
        (requestedSurface: DesignerSurface)
        : ConcreteSurface =
        match DesignerSurface.toConcrete requestedSurface with
        | Some explicitSurface -> explicitSurface
        | None ->
            let kindNorm =
                if isNull nodeKind then
                    ""
                else
                    nodeKind.Trim().ToLowerInvariant()

            if kindNorm = "modal" then
                ConcreteSurface.Overlay
            elif kindNorm = "box" then
                match boxRoleOpt with
                | Some role ->
                    boxRules
                    |> List.tryPick (fun r -> if r.BoxRole = role then Some r.Surface else None)
                    |> Option.defaultValue parentSurface
                | None -> parentSurface
            else
                parentSurface

    /// Resolve `DesignerSurface` for `(nodeKind, boxRoleOpt)` using `spec.BoxSurfaceRules`.
    let resolveConcreteSurface
        (spec: DesignLanguageSpec)
        (parentSurface: ConcreteSurface)
        (nodeKind: string)
        (boxRoleOpt: DesignerBoxRole option)
        (requestedSurface: DesignerSurface)
        : ConcreteSurface =
        resolveConcreteSurfaceWithRules spec.BoxSurfaceRules parentSurface nodeKind boxRoleOpt requestedSurface

    /// Resolve `DesignerAppearance` for `(nodeKind, boxRoleOpt, tone, concreteSurface)` using `rules` and `fallback`
    /// (§4.3 step 2 deterministic appearance resolution).
    let resolveConcreteAppearanceWithRules
        (rules: AutoAppearanceRule list)
        (fallback: ConcreteAppearance)
        (nodeKind: string)
        (boxRoleOpt: DesignerBoxRole option)
        (tone: ToneVariant)
        (concreteSurface: ConcreteSurface)
        : ConcreteAppearance =
        match rules with
        | [] -> fallback
        | _ ->
            let kindNorm =
                if isNull nodeKind then
                    ""
                else
                    nodeKind.Trim().ToLowerInvariant()

            let matchesRule (r: AutoAppearanceRule) =
                let kindOk =
                    match r.NodeKind with
                    | None -> true
                    | Some "*" -> true
                    | Some k -> k.Trim().ToLowerInvariant() = kindNorm

                let roleOk =
                    match r.BoxRole with
                    | None -> true
                    | Some expectedRole -> boxRoleOpt = Some expectedRole

                let toneOk =
                    match r.Tone with
                    | None -> true
                    | Some expectedTone -> expectedTone = tone

                let surfOk =
                    match r.Surface with
                    | None -> true
                    | Some expectedSurf -> expectedSurf = concreteSurface

                kindOk && roleOk && toneOk && surfOk

            rules
            |> List.tryPick (fun r -> if matchesRule r then Some r.Appearance else None)
            |> Option.defaultValue fallback

    /// Resolve `DesignerAppearance` using `spec.AppearanceRules` and `spec.DefaultAppearance`.
    let resolveConcreteAppearance
        (spec: DesignLanguageSpec)
        (nodeKind: string)
        (boxRoleOpt: DesignerBoxRole option)
        (tone: ToneVariant)
        (concreteSurface: ConcreteSurface)
        (requestedAppearance: DesignerAppearance)
        : ConcreteAppearance =
        match DesignerAppearance.toConcrete requestedAppearance with
        | Some explicitAppearance -> explicitAppearance
        | None ->
            resolveConcreteAppearanceWithRules
                spec.AppearanceRules
                spec.DefaultAppearance
                nodeKind
                boxRoleOpt
                tone
                concreteSurface

    let private encodeSurfaceEnvelope (e: SurfaceEnvelopeSpec) : JVal =
        JObj
            [ "activeLightnessShift", JFloat e.ActiveLightnessShift
              "controlBorderMinContrast", JFloat e.ControlBorderMinContrast
              "hoverLightnessShift", JFloat e.HoverLightnessShift
              "minMutedInkContrast", JFloat e.MinMutedInkContrast
              "minOnSolidContrast", JFloat e.MinOnSolidContrast
              "minPrimaryInkContrast", JFloat e.MinPrimaryInkContrast
              "minSecondaryInkContrast", JFloat e.MinSecondaryInkContrast
              "minToneFgContrast", JFloat e.MinToneFgContrast
              "mutedInkChroma", encodeChromaEnvelope e.MutedInkChroma
              "mutedInkLightness", encodeLightnessEnvelope e.MutedInkLightness
              "polarity", JStr(SurfacePolarity.toString e.Polarity)
              "preferredSurface", encodeOklch e.PreferredSurface
              "primaryInkChroma", encodeChromaEnvelope e.PrimaryInkChroma
              "primaryInkLightness", encodeLightnessEnvelope e.PrimaryInkLightness
              "secondaryInkChroma", encodeChromaEnvelope e.SecondaryInkChroma
              "secondaryInkLightness", encodeLightnessEnvelope e.SecondaryInkLightness
              "solidBgChroma", encodeChromaEnvelope e.SolidBgChroma
              "solidBgLightness", encodeLightnessEnvelope e.SolidBgLightness
              "subtleChromaScale", JFloat e.SubtleChromaScale
              "subtleTintDeltaL", JFloat e.SubtleTintDeltaL
              "surfaceChroma", encodeChromaEnvelope e.SurfaceChroma
              "surfaceLightness", encodeLightnessEnvelope e.SurfaceLightness
              "toneFgChroma", encodeChromaEnvelope e.ToneFgChroma
              "toneFgLightness", encodeLightnessEnvelope e.ToneFgLightness
              "usesIdentityHue", JBool e.UsesIdentityHue ]

    let private decodeSurfaceEnvelope (path: string) (v: JVal) : Result<SurfaceEnvelopeSpec, CodecError> =
        codecResult {
            let! f = asObj path v

            let! polarity =
                reqField path "polarity" f (fun p j ->
                    asStr p j
                    |> Result.bind (fun s ->
                        match SurfacePolarity.tryParse s with
                        | Some pol -> Ok pol
                        | None -> fail CodecErrorCode.UnknownToken p (sprintf "Unknown SurfacePolarity '%s'." s)))

            let! pref = reqField path "preferredSurface" f decodeOklch
            let! usesId = dfltField path "usesIdentityHue" false f asBoolVal
            let! surfL = reqField path "surfaceLightness" f decodeLightnessEnvelope
            let! surfC = reqField path "surfaceChroma" f decodeChromaEnvelope
            let! pInkL = reqField path "primaryInkLightness" f decodeLightnessEnvelope
            let! pInkC = reqField path "primaryInkChroma" f decodeChromaEnvelope
            let! minP = reqField path "minPrimaryInkContrast" f asFloatVal
            let! sInkL = reqField path "secondaryInkLightness" f decodeLightnessEnvelope
            let! sInkC = reqField path "secondaryInkChroma" f decodeChromaEnvelope
            let! minS = reqField path "minSecondaryInkContrast" f asFloatVal
            let! mInkL = reqField path "mutedInkLightness" f decodeLightnessEnvelope
            let! mInkC = reqField path "mutedInkChroma" f decodeChromaEnvelope
            let! minM = reqField path "minMutedInkContrast" f asFloatVal
            let! tfL = reqField path "toneFgLightness" f decodeLightnessEnvelope
            let! tfC = reqField path "toneFgChroma" f decodeChromaEnvelope
            let! minTf = reqField path "minToneFgContrast" f asFloatVal
            let! sbL = reqField path "solidBgLightness" f decodeLightnessEnvelope
            let! sbC = reqField path "solidBgChroma" f decodeChromaEnvelope
            let! minOs = reqField path "minOnSolidContrast" f asFloatVal
            let! stDl = reqField path "subtleTintDeltaL" f asFloatVal
            let! stCs = reqField path "subtleChromaScale" f asFloatVal
            let! cbMc = reqField path "controlBorderMinContrast" f asFloatVal
            let! hovS = reqField path "hoverLightnessShift" f asFloatVal
            let! actS = reqField path "activeLightnessShift" f asFloatVal

            return
                { Polarity = polarity
                  PreferredSurface = pref
                  UsesIdentityHue = usesId
                  SurfaceLightness = surfL
                  SurfaceChroma = surfC
                  PrimaryInkLightness = pInkL
                  PrimaryInkChroma = pInkC
                  MinPrimaryInkContrast = minP
                  SecondaryInkLightness = sInkL
                  SecondaryInkChroma = sInkC
                  MinSecondaryInkContrast = minS
                  MutedInkLightness = mInkL
                  MutedInkChroma = mInkC
                  MinMutedInkContrast = minM
                  ToneFgLightness = tfL
                  ToneFgChroma = tfC
                  MinToneFgContrast = minTf
                  SolidBgLightness = sbL
                  SolidBgChroma = sbC
                  MinOnSolidContrast = minOs
                  SubtleTintDeltaL = stDl
                  SubtleChromaScale = stCs
                  ControlBorderMinContrast = cbMc
                  HoverLightnessShift = hovS
                  ActiveLightnessShift = actS }
        }

    let private optStrField key (v: string option) : (string * JVal) option = v |> Option.map (fun s -> key, JStr s)

    let private encodeToneGrammar (t: ToneGrammarSpec) : JVal =
        JObj(
            [ Some("preferredOklch", encodeOklch t.PreferredOklch)
              Some("tracksIdentityHue", JBool t.TracksIdentityHue)
              optStrField "baselineCanvasSubtleBgHex" t.BaselineCanvasSubtleBgHex
              optStrField "baselineCanvasSubtleBorderHex" t.BaselineCanvasSubtleBorderHex
              optStrField "baselineCanvasFgHex" t.BaselineCanvasFgHex
              optStrField "baselineCanvasOutlineBorderHex" t.BaselineCanvasOutlineBorderHex
              optStrField "baselineCanvasSolidBgHex" t.BaselineCanvasSolidBgHex
              optStrField "baselineCanvasOnSolidHex" t.BaselineCanvasOnSolidHex
              optStrField "baselineHoverSubtleBgHex" t.BaselineHoverSubtleBgHex
              optStrField "baselineActiveSubtleBgHex" t.BaselineActiveSubtleBgHex
              optStrField "baselineHoverFgHex" t.BaselineHoverFgHex
              optStrField "baselineActiveFgHex" t.BaselineActiveFgHex
              optStrField "baselineFocusBorderHex" t.BaselineFocusBorderHex
              optStrField "baselineHoverBorderHex" t.BaselineHoverBorderHex
              optStrField "baselineActiveBorderHex" t.BaselineActiveBorderHex
              optStrField "baselineDisabledBgHex" t.BaselineDisabledBgHex
              optStrField "baselineDisabledFgHex" t.BaselineDisabledFgHex
              optStrField "baselineDisabledBorderHex" t.BaselineDisabledBorderHex ]
            |> List.choose id
        )

    let private decodeHexOpt
        (path: string)
        (name: string)
        (f: (string * JVal) list)
        : Result<string option, CodecError> =
        optField path name f (fun p j ->
            asStr p j
            |> Result.bind (fun s ->
                match Oklch.tryParseHex s with
                | Some srgb -> Ok(Oklch.toHex srgb)
                | None -> fail CodecErrorCode.OutOfRange p (sprintf "Expected valid #rrggbb hex colour, got '%s'." s)))

    let private decodeToneGrammar (path: string) (v: JVal) : Result<ToneGrammarSpec, CodecError> =
        codecResult {
            let! f = asObj path v
            let! pref = reqField path "preferredOklch" f decodeOklch
            let! tracks = reqField path "tracksIdentityHue" f asBoolVal
            let! subBg = decodeHexOpt path "baselineCanvasSubtleBgHex" f
            let! subBorder = decodeHexOpt path "baselineCanvasSubtleBorderHex" f
            let! fg = decodeHexOpt path "baselineCanvasFgHex" f
            let! outBorder = decodeHexOpt path "baselineCanvasOutlineBorderHex" f
            let! solidBg = decodeHexOpt path "baselineCanvasSolidBgHex" f
            let! onSolid = decodeHexOpt path "baselineCanvasOnSolidHex" f
            let! hovBg = decodeHexOpt path "baselineHoverSubtleBgHex" f
            let! actBg = decodeHexOpt path "baselineActiveSubtleBgHex" f
            let! hovFg = decodeHexOpt path "baselineHoverFgHex" f
            let! actFg = decodeHexOpt path "baselineActiveFgHex" f
            let! focB = decodeHexOpt path "baselineFocusBorderHex" f
            let! hovB = decodeHexOpt path "baselineHoverBorderHex" f
            let! actB = decodeHexOpt path "baselineActiveBorderHex" f
            let! disBg = decodeHexOpt path "baselineDisabledBgHex" f
            let! disFg = decodeHexOpt path "baselineDisabledFgHex" f
            let! disB = decodeHexOpt path "baselineDisabledBorderHex" f

            return
                { PreferredOklch = pref
                  TracksIdentityHue = tracks
                  BaselineCanvasSubtleBgHex = subBg
                  BaselineCanvasSubtleBorderHex = subBorder
                  BaselineCanvasFgHex = fg
                  BaselineCanvasOutlineBorderHex = outBorder
                  BaselineCanvasSolidBgHex = solidBg
                  BaselineCanvasOnSolidHex = onSolid
                  BaselineHoverSubtleBgHex = hovBg
                  BaselineActiveSubtleBgHex = actBg
                  BaselineHoverFgHex = hovFg
                  BaselineActiveFgHex = actFg
                  BaselineFocusBorderHex = focB
                  BaselineHoverBorderHex = hovB
                  BaselineActiveBorderHex = actB
                  BaselineDisabledBgHex = disBg
                  BaselineDisabledFgHex = disFg
                  BaselineDisabledBorderHex = disB }
        }

    /// Encode a `BoxSurfaceRule` to `JVal`.
    let encodeBoxSurfaceRule (r: BoxSurfaceRule) : JVal =
        JObj
            [ "boxRole", JStr(DesignerBoxRole.toString r.BoxRole)
              "surface", JStr(ConcreteSurface.toString r.Surface) ]

    /// Decode a `BoxSurfaceRule` from `JVal`.
    let decodeBoxSurfaceRule (path: string) (v: JVal) : Result<BoxSurfaceRule, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "boxRole" f (fun p j ->
                asStr p j
                |> Result.bind (fun s ->
                    match DesignerBoxRole.tryParse s with
                    | Some r -> Ok r
                    | None -> fail CodecErrorCode.UnknownToken p (sprintf "Unknown DesignerBoxRole '%s'." s)))
            |> Result.bind (fun role ->
                reqField path "surface" f (fun p j ->
                    asStr p j
                    |> Result.bind (fun s ->
                        match ConcreteSurface.tryParse s with
                        | Some surf -> Ok surf
                        | None -> fail CodecErrorCode.UnknownToken p (sprintf "Unknown ConcreteSurface '%s'." s)))
                |> Result.map (fun surf -> { BoxRole = role; Surface = surf })))

    /// Encode an `AutoAppearanceRule` to `JVal`.
    let encodeAutoAppearanceRule (r: AutoAppearanceRule) : JVal =
        JObj(
            [ Some("appearance", JStr(ConcreteAppearance.toString r.Appearance))
              r.BoxRole |> Option.map (fun br -> "boxRole", JStr(DesignerBoxRole.toString br))
              r.NodeKind |> Option.map (fun nk -> "nodeKind", JStr nk)
              r.Surface |> Option.map (fun s -> "surface", JStr(ConcreteSurface.toString s))
              r.Tone |> Option.map (fun t -> "tone", JStr(ManifestRole.toneToString t)) ]
            |> List.choose id
        )

    /// Decode an `AutoAppearanceRule` from `JVal`.
    let decodeAutoAppearanceRule (path: string) (v: JVal) : Result<AutoAppearanceRule, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            optField path "nodeKind" f asNonEmptyStr
            |> Result.bind (fun nk ->
                optField path "boxRole" f (fun p j ->
                    asStr p j
                    |> Result.bind (fun s ->
                        match DesignerBoxRole.tryParse s with
                        | Some r -> Ok r
                        | None -> fail CodecErrorCode.UnknownToken p (sprintf "Unknown DesignerBoxRole '%s'." s)))
                |> Result.bind (fun br ->
                    optField path "tone" f (fun p j ->
                        asStr p j
                        |> Result.bind (fun s ->
                            match ToneMap.tryParseTone s with
                            | Some t -> Ok t
                            | None -> fail CodecErrorCode.UnknownToken p (sprintf "Unknown ToneVariant '%s'." s)))
                    |> Result.bind (fun tone ->
                        optField path "surface" f (fun p j ->
                            asStr p j
                            |> Result.bind (fun s ->
                                match ConcreteSurface.tryParse s with
                                | Some surf -> Ok surf
                                | None ->
                                    fail CodecErrorCode.UnknownToken p (sprintf "Unknown ConcreteSurface '%s'." s)))
                        |> Result.bind (fun surf ->
                            reqField path "appearance" f (fun p j ->
                                asStr p j
                                |> Result.bind (fun s ->
                                    match ConcreteAppearance.tryParse s with
                                    | Some app -> Ok app
                                    | None ->
                                        fail
                                            CodecErrorCode.UnknownToken
                                            p
                                            (sprintf "Unknown ConcreteAppearance '%s'." s)))
                            |> Result.map (fun app ->
                                { NodeKind = nk
                                  BoxRole = br
                                  Tone = tone
                                  Surface = surf
                                  Appearance = app }))))))

    let private encodeTypography (t: TypographyGrammarSpec) : JVal =
        JObj
            [ "baseSizePx", JFloat t.BaseSizePx
              "displayFontFamily", JStr t.DisplayFontFamily
              "fontScale", encodeFontScale t.FontScale
              "fontWeight", encodeFontWeight t.FontWeight
              "lineHeight", encodeLineHeight t.LineHeight
              "lineHeightBias", JFloat t.LineHeightBias
              "monoFontFamily", JStr t.MonoFontFamily
              "readingFontFamily", JStr t.ReadingFontFamily
              "sansFontFamily", JStr t.SansFontFamily
              "scaleRatio", JFloat t.ScaleRatio
              "trackingBiasEm", JFloat t.TrackingBiasEm ]

    let private decodeTypography (path: string) (v: JVal) : Result<TypographyGrammarSpec, CodecError> =
        codecResult {
            let! f = asObj path v
            let! disp = reqField path "displayFontFamily" f asNonEmptyStr
            let! sans = reqField path "sansFontFamily" f asNonEmptyStr
            let! reading = dfltField path "readingFontFamily" sans f asNonEmptyStr
            let! mono = reqField path "monoFontFamily" f asNonEmptyStr
            let! basePx = dfltField path "baseSizePx" 14.0 f asFloatVal
            let! ratio = dfltField path "scaleRatio" 1.20 f asFloatVal
            let! lhBias = dfltField path "lineHeightBias" 0.0 f asFloatVal
            let! trBias = dfltField path "trackingBiasEm" 0.0 f asFloatVal
            let! fs = reqField path "fontScale" f decodeFontScale
            let! fw = reqField path "fontWeight" f decodeFontWeight
            let! lh = reqField path "lineHeight" f decodeLineHeight

            if basePx < 13.0 || basePx > 20.0 then
                return! fail CodecErrorCode.OutOfRange (path + ".baseSizePx") "baseSizePx must lie in [13.0, 20.0]."
            elif ratio < 1.125 || ratio > 1.333 then
                return! fail CodecErrorCode.OutOfRange (path + ".scaleRatio") "scaleRatio must lie in [1.125, 1.333]."
            elif lhBias < -0.25 || lhBias > 0.50 then
                return!
                    fail
                        CodecErrorCode.OutOfRange
                        (path + ".lineHeightBias")
                        "lineHeightBias must lie in [-0.25, 0.50]."
            elif trBias < -0.05 || trBias > 0.10 then
                return!
                    fail
                        CodecErrorCode.OutOfRange
                        (path + ".trackingBiasEm")
                        "trackingBiasEm must lie in [-0.05, 0.10]."
            else
                return
                    { DisplayFontFamily = disp
                      ReadingFontFamily = reading
                      SansFontFamily = sans
                      MonoFontFamily = mono
                      BaseSizePx = basePx
                      ScaleRatio = ratio
                      LineHeightBias = lhBias
                      TrackingBiasEm = trBias
                      FontScale = fs
                      FontWeight = fw
                      LineHeight = lh }
        }

    let private encodeGeometry (g: GeometryGrammarSpec) : JVal =
        JObj(
            [ g.BaselineFocusRingColorHex
              |> Option.map (fun h -> "baselineFocusRingColorHex", JStr h)
              Some("borderWidth", JStr g.BorderWidth)
              Some("breakpoints", encodeBreakpoints g.Breakpoints)
              Some("buttonSizeCompact", encodeButtonSize g.ButtonSizeCompact)
              Some("buttonSizeSpacious", encodeButtonSize g.ButtonSizeSpacious)
              Some("buttonSizeStandard", encodeButtonSize g.ButtonSizeStandard)
              Some("defaultSeparation", JStr(SeparationStrategy.toString g.DefaultSeparation))
              Some("elevationShadowMd", JStr g.ElevationShadowMd)
              Some("elevationShadowSm", JStr g.ElevationShadowSm)
              Some("focusRingOffset", JStr g.FocusRingOffset)
              Some("focusRingStyle", JStr g.FocusRingStyle)
              Some("focusRingWidth", JStr g.FocusRingWidth)
              Some("gutterCompact", JStr g.GutterCompact)
              Some("gutterSpacious", JStr g.GutterSpacious)
              Some("gutterStandard", JStr g.GutterStandard)
              Some("radius", encodeRadius g.Radius)
              Some("readingMeasureRem", JFloat g.ReadingMeasureRem)
              g.SecondarySeparationMix
              |> Option.map (fun s -> "secondarySeparationMix", JStr(SeparationStrategy.toString s))
              Some("spacingCompact", encodeSpacing g.SpacingCompact)
              Some("spacingSpacious", encodeSpacing g.SpacingSpacious)
              Some("spacingStandard", encodeSpacing g.SpacingStandard)
              Some("tabIndicatorHeight", JStr g.TabIndicatorHeight)
              Some("tabPaddingX", JStr g.TabPaddingX)
              Some("tabPaddingY", JStr g.TabPaddingY) ]
            |> List.choose id
        )

    let private decodeGeometry (path: string) (v: JVal) : Result<GeometryGrammarSpec, CodecError> =
        let decodeSep p j =
            asStr p j
            |> Result.bind (fun s ->
                match SeparationStrategy.tryParse s with
                | Some sep -> Ok sep
                | None -> fail CodecErrorCode.UnknownToken p (sprintf "Unknown SeparationStrategy '%s'." s))

        codecResult {
            let! f = asObj path v
            let! spC = reqField path "spacingCompact" f decodeSpacing
            let! spS = reqField path "spacingStandard" f decodeSpacing
            let! spL = reqField path "spacingSpacious" f decodeSpacing
            let! rad = reqField path "radius" f decodeRadius
            let! bw = reqField path "borderWidth" f asNonEmptyStr
            let! bsC = reqField path "buttonSizeCompact" f decodeButtonSize
            let! bsS = reqField path "buttonSizeStandard" f decodeButtonSize
            let! bsL = reqField path "buttonSizeSpacious" f decodeButtonSize
            let! frW = reqField path "focusRingWidth" f asNonEmptyStr
            let! frO = reqField path "focusRingOffset" f asNonEmptyStr
            let! frS = reqField path "focusRingStyle" f asNonEmptyStr
            let! frHex = decodeHexOpt path "baselineFocusRingColorHex" f
            let! tbY = reqField path "tabPaddingY" f asNonEmptyStr
            let! tbX = reqField path "tabPaddingX" f asNonEmptyStr
            let! tbH = reqField path "tabIndicatorHeight" f asNonEmptyStr
            let! bp = reqField path "breakpoints" f decodeBreakpoints
            let! defSep = dfltField path "defaultSeparation" SeparationStrategy.Borders f decodeSep
            let! secSep = optField path "secondarySeparationMix" f decodeSep
            let! measure = dfltField path "readingMeasureRem" 56.0 f asFloatVal
            let! gutC = dfltField path "gutterCompact" "1rem" f asNonEmptyStr
            let! gutS = dfltField path "gutterStandard" "clamp(1rem, 3vw, 2rem)" f asNonEmptyStr
            let! gutL = dfltField path "gutterSpacious" "clamp(1.25rem, 4vw, 2.5rem)" f asNonEmptyStr
            let! shSm = dfltField path "elevationShadowSm" "0 1px 2px rgba(0, 0, 0, 0.08)" f asNonEmptyStr
            let! shMd = dfltField path "elevationShadowMd" "0 4px 12px rgba(0, 0, 0, 0.12)" f asNonEmptyStr

            if measure < 42.0 || measure > 68.0 then
                return!
                    fail
                        CodecErrorCode.OutOfRange
                        (path + ".readingMeasureRem")
                        "readingMeasureRem must lie in [42.0, 68.0]."
            else
                return
                    { SpacingCompact = spC
                      SpacingStandard = spS
                      SpacingSpacious = spL
                      Radius = rad
                      BorderWidth = bw
                      ButtonSizeCompact = bsC
                      ButtonSizeStandard = bsS
                      ButtonSizeSpacious = bsL
                      FocusRingWidth = frW
                      FocusRingOffset = frO
                      FocusRingStyle = frS
                      BaselineFocusRingColorHex = frHex
                      TabPaddingY = tbY
                      TabPaddingX = tbX
                      TabIndicatorHeight = tbH
                      Breakpoints = bp
                      DefaultSeparation = defSep
                      SecondarySeparationMix = secSep
                      ReadingMeasureRem = measure
                      GutterCompact = gutC
                      GutterStandard = gutS
                      GutterSpacious = gutL
                      ElevationShadowSm = shSm
                      ElevationShadowMd = shMd }
        }

    let private encodeCharts (c: ChartGrammarSpec) : JVal =
        JObj
            [ "allPairsDeltaEFloor", JFloat c.AllPairsDeltaEFloor
              "defaultSeriesHex", JArr(c.DefaultSeriesHex |> List.map JStr)
              "divergingHighHue", JFloat c.DivergingHighHue
              "divergingLowHue", JFloat c.DivergingLowHue
              "divergingStops", JInt c.DivergingStops
              "negativeHex", JStr c.NegativeHex
              "neutralHex", JStr c.NeutralHex
              "positiveHex", JStr c.PositiveHex
              "sequentialEndHue", JFloat c.SequentialEndHue
              "sequentialStartHue", JFloat c.SequentialStartHue
              "sequentialStops", JInt c.SequentialStops ]

    let private decodeHexRequired (path: string) (v: JVal) : Result<string, CodecError> =
        asStr path v
        |> Result.bind (fun s ->
            match Oklch.tryParseHex s with
            | Some srgb -> Ok(Oklch.toHex srgb)
            | None -> fail CodecErrorCode.OutOfRange path (sprintf "Expected valid #rrggbb hex colour, got '%s'." s))

    let private decodeCharts (path: string) (v: JVal) : Result<ChartGrammarSpec, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "defaultSeriesHex" f (fun p j -> decodeList p decodeHexRequired j)
            |> Result.bind (fun series ->
                if series.IsEmpty || series.Length > AnalyticalPalettes.MaxCategoricalSeries then
                    fail
                        CodecErrorCode.OutOfRange
                        (path + ".defaultSeriesHex")
                        "Chart series must contain between 1 and 8 #rrggbb colours."
                else
                    reqField path "positiveHex" f decodeHexRequired
                    |> Result.bind (fun pos ->
                        reqField path "negativeHex" f decodeHexRequired
                        |> Result.bind (fun neg ->
                            reqField path "neutralHex" f decodeHexRequired
                            |> Result.bind (fun neu ->
                                reqField path "sequentialStops" f asIntVal
                                |> Result.bind (fun seqStops ->
                                    reqField path "sequentialStartHue" f asFloatVal
                                    |> Result.bind (fun seqStart ->
                                        reqField path "sequentialEndHue" f asFloatVal
                                        |> Result.bind (fun seqEnd ->
                                            reqField path "divergingStops" f asIntVal
                                            |> Result.bind (fun divStops ->
                                                reqField path "divergingLowHue" f asFloatVal
                                                |> Result.bind (fun divLow ->
                                                    reqField path "divergingHighHue" f asFloatVal
                                                    |> Result.bind (fun divHigh ->
                                                        reqField path "allPairsDeltaEFloor" f asFloatVal
                                                        |> Result.map (fun floorDe ->
                                                            { DefaultSeriesHex = series
                                                              PositiveHex = pos
                                                              NegativeHex = neg
                                                              NeutralHex = neu
                                                              SequentialStops = seqStops
                                                              SequentialStartHue =
                                                                Oklch.normalizeHue seqStart
                                                              SequentialEndHue = Oklch.normalizeHue seqEnd
                                                              DivergingStops = divStops
                                                              DivergingLowHue = Oklch.normalizeHue divLow
                                                              DivergingHighHue = Oklch.normalizeHue divHigh
                                                              AllPairsDeltaEFloor = floorDe }))))))))))))

    /// Encode a list of manifest and designer invariants as a canonical `JVal` array using v1 `ThemeManifest` invariant shape.
    let encodeCombinedInvariants (manifestInvs: Invariant list) (designerInvs: WeightedDesignerInvariant list) : JVal =
        let combined =
            manifestInvs
            @ (designerInvs |> List.map DesignerInvariant.weightedToManifestInvariant)

        let m =
            { ThemeManifest.empty with
                Invariants = combined }

        match Encode.toJson m with
        | JObj fields -> tryField "invariants" fields |> Option.defaultValue (JArr [])
        | _ -> JArr []

    /// Decode a `JVal` array of invariants into `(Invariant list * WeightedDesignerInvariant list)`.
    let decodeCombinedInvariants
        (path: string)
        (v: JVal)
        : Result<Invariant list * WeightedDesignerInvariant list, CodecError> =
        asArr path v
        |> Result.bind (fun items ->
            let wrapper = JObj [ "tokens", JObj []; "invariants", JArr items ]
            let parsed = Decode.ofJson wrapper
            let manifestAcc = ResizeArray<Invariant>()
            let designerAcc = ResizeArray<WeightedDesignerInvariant>()
            let mutable err: CodecError option = None
            let invArr = parsed.Invariants |> List.toArray
            let last = invArr.Length - 1

            for i = 0 to last do
                if err.IsNone then
                    let inv = invArr[i]

                    match DesignerInvariant.tryFromManifestInvariant inv with
                    | Ok(Some dInv) -> designerAcc.Add dInv
                    | Ok None -> manifestAcc.Add inv
                    | Error msg ->
                        err <-
                            Some
                                { Code = CodecErrorCode.OutOfRange
                                  Path = sprintf "%s[%d]" path i
                                  Message = msg }

            match err with
            | Some e -> Error e
            | None ->
                let lastM = manifestAcc.Count - 1
                let lastD = designerAcc.Count - 1

                Ok(
                    [ for i = 0 to lastM do
                          yield manifestAcc[i] ],
                    [ for i = 0 to lastD do
                          yield designerAcc[i] ]
                ))

    /// Build the canonical `JVal` AST for a `DesignLanguageSpec`.
    let toJson (spec: DesignLanguageSpec) : JVal =
        JObj(
            [ Some("$type", JStr "DesignLanguageSpec")
              Some("appearanceRules", JArr(spec.AppearanceRules |> List.map encodeAutoAppearanceRule))
              Some("boxSurfaceRules", JArr(spec.BoxSurfaceRules |> List.map encodeBoxSurfaceRule))
              Some("charts", encodeCharts spec.Charts)
              Some("darkSurfaces", encodeSurfaceMap encodeSurfaceEnvelope spec.DarkSurfaces)
              spec.DefaultAccentOklch
              |> Option.map (fun a -> "defaultAccentOklch", encodeOklch a)
              Some("defaultAppearance", JStr(ConcreteAppearance.toString spec.DefaultAppearance))
              Some(
                  "defaultChromaticDistribution",
                  JStr(ChromaticDistribution.toString spec.DefaultChromaticDistribution)
              )
              Some("defaultTonalDepth", JFloat spec.DefaultTonalDepth)
              Some("description", JStr spec.Description)
              Some("geometry", encodeGeometry spec.Geometry)
              Some("id", JStr spec.Id)
              Some("invariants", encodeCombinedInvariants spec.ManifestInvariants spec.DesignerInvariants)
              Some("lightSurfaces", encodeSurfaceMap encodeSurfaceEnvelope spec.LightSurfaces)
              Some("name", JStr spec.Name)
              Some("tones", encodeToneMap encodeToneGrammar spec.Tones)
              Some("typography", encodeTypography spec.Typography)
              Some("version", JStr spec.Version) ]
            |> List.choose id
        )

    /// Encode a `DesignLanguageSpec` (`*.design-language.json`) to canonical cross-host JSON.
    let encode (spec: DesignLanguageSpec) : string = writeCanonical (toJson spec)

    /// Decode a `DesignLanguageSpec` from a parsed `JVal` AST.
    let ofJson (root: JVal) : Result<DesignLanguageSpec, CodecError> =
        let decodeDist p j =
            asStr p j
            |> Result.bind (fun s ->
                match ChromaticDistribution.tryParse s with
                | Some d -> Ok d
                | None -> fail CodecErrorCode.UnknownToken p (sprintf "Unknown ChromaticDistribution '%s'." s))

        codecResult {
            let! f = asObj "$" root
            let! tagOpt = optField "$" "$type" f asStr

            match tagOpt with
            | Some tag when tag <> "DesignLanguageSpec" ->
                return!
                    fail
                        CodecErrorCode.WrongType
                        "$.$type"
                        (sprintf "Expected '$type' to be 'DesignLanguageSpec', got '%s'." tag)
            | _ ->
                let! idStr = reqField "$" "id" f asNonEmptyStr
                let! ver = reqField "$" "version" f asNonEmptyStr
                let! name = reqField "$" "name" f asNonEmptyStr
                let! desc = dfltField "$" "description" "" f asStr
                let! lightS = reqField "$" "lightSurfaces" f (decodeSurfaceMap decodeSurfaceEnvelope)
                let! darkS = reqField "$" "darkSurfaces" f (decodeSurfaceMap decodeSurfaceEnvelope)
                let! tones = reqField "$" "tones" f (decodeToneMap decodeToneGrammar)
                let! boxRules = reqField "$" "boxSurfaceRules" f (fun p j -> decodeList p decodeBoxSurfaceRule j)
                let! appRules = reqField "$" "appearanceRules" f (fun p j -> decodeList p decodeAutoAppearanceRule j)

                let! dfltApp =
                    reqField "$" "defaultAppearance" f (fun p j ->
                        asStr p j
                        |> Result.bind (fun s ->
                            match ConcreteAppearance.tryParse s with
                            | Some a -> Ok a
                            | None ->
                                fail CodecErrorCode.UnknownToken p (sprintf "Unknown ConcreteAppearance '%s'." s)))

                let! dfltAccent = optField "$" "defaultAccentOklch" f decodeOklch
                let! dfltDist = dfltField "$" "defaultChromaticDistribution" ChromaticDistribution.Balanced f decodeDist
                let! dfltDepth = dfltField "$" "defaultTonalDepth" 0.5 f asFloatVal
                let! typo = reqField "$" "typography" f decodeTypography
                let! geom = reqField "$" "geometry" f decodeGeometry
                let! charts = reqField "$" "charts" f decodeCharts
                let! mInvs, dInvs = dfltField "$" "invariants" ([], []) f decodeCombinedInvariants

                if dfltDepth < 0.0 || dfltDepth > 1.0 then
                    return!
                        fail CodecErrorCode.OutOfRange "$.defaultTonalDepth" "defaultTonalDepth must lie in [0.0, 1.0]."
                else
                    return
                        { Id = idStr
                          Version = ver
                          Name = name
                          Description = desc
                          LightSurfaces = lightS
                          DarkSurfaces = darkS
                          Tones = tones
                          BoxSurfaceRules = boxRules
                          AppearanceRules = appRules
                          DefaultAppearance = dfltApp
                          DefaultAccentOklch = dfltAccent
                          DefaultChromaticDistribution = dfltDist
                          DefaultTonalDepth = dfltDepth
                          Typography = typo
                          Geometry = geom
                          Charts = charts
                          ManifestInvariants = mInvs
                          DesignerInvariants = dInvs }
        }

    /// Decode a `DesignLanguageSpec` (`*.design-language.json`) under explicit `JsonLimits`.
    let decodeWithLimits (limits: JsonLimits) (json: string) : Result<DesignLanguageSpec, CodecError> =
        readBounded limits json |> Result.bind ofJson

    /// Decode a `DesignLanguageSpec` (`*.design-language.json`) under `WIRE_FORMAT §21.1` syntactic limits.
    let decode (json: string) : Result<DesignLanguageSpec, CodecError> = decodeWithLimits defaultLimits json

    /// Return a copy of `spec` whose `Light` mode `Chrome` surface inverts to a dark structural surface
    /// (for dark navigation rails inside light-mode workspaces).
    let withInvertedLightChrome (spec: DesignLanguageSpec) : DesignLanguageSpec =
        let darkChrome = spec.DarkSurfaces.Chrome

        let invertedChrome =
            { darkChrome with
                Polarity = SurfacePolarity.DarkSurface
                UsesIdentityHue = true
                PreferredSurface =
                    { L = 0.22
                      C = 0.045
                      H = spec.Tones.Brand.PreferredOklch.H }
                SurfaceLightness = { Min = 0.16; Max = 0.28 }
                SurfaceChroma = { Min = 0.015; Max = 0.065 } }

        let updatedBoxRules =
            let withoutNav =
                spec.BoxSurfaceRules
                |> List.filter (fun r -> r.BoxRole <> DesignerBoxRole.Navigation)

            { BoxRole = DesignerBoxRole.Navigation
              Surface = ConcreteSurface.Chrome }
            :: withoutNav

        { spec with
            LightSurfaces =
                { spec.LightSurfaces with
                    Chrome = invertedChrome }
            BoxSurfaceRules = updatedBoxRules }
