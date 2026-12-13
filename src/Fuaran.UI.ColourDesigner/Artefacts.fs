namespace Fuaran.UI.ColourDesigner

#nowarn "3261"

open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.ThemeManifest

/// WCAG contrast and perceptual separation floors requested by a `ChromaticBrief`.
type BriefContrastFloors =
    { TextContrastFloor: float
      PreferredTextContrast: float
      ControlContrastFloor: float
      BrandCriticalMinDeltaE: float }

/// Optional locked `#rrggbb` hex anchors for one semantic `ToneVariant`.
type LockedToneAnchor =
    { SubtleBgHex: string option
      FgHex: string option
      BorderHex: string option
      SolidBgHex: string option
      OnSolidHex: string option }

/// Curated house colour anchors preserved verbatim on `Light.Canvas` while surrounding surfaces,
/// interaction states, and `OnSolid` inks are solved deterministically around them.
type LockedColourAnchors =
    { PaperHex: string option
      PrimaryInkHex: string option
      SecondarySurfaceHex: string option
      SecondaryInkHex: string option
      StructuralChromeHex: string option
      BorderRuleHex: string option
      AccentGraphicalHex: string option
      AccentFgHex: string option
      ToneAnchors: Map<ToneVariant, LockedToneAnchor> }

/// Compatibility alias for `TypographyBrief` (`FontDesigner`).
type BriefTypographyOverrides = TypographyBrief

/// Analytical chart series and status colour settings on a `ChromaticBrief`.
type BriefChartPreset =
    { LockedSeriesHex: string list option
      PositiveHex: string option
      NegativeHex: string option
      NeutralHex: string option
      OptimisePermutation: bool }

/// Persistent human- and AI-authored chromatic, typographic, and spatial starting point (`*.brief.json`)
/// targeting a `DesignLanguageSpec`.
type ChromaticBrief =
    { Name: string
      Version: string
      Description: string option
      DesignLanguageId: string
      IdentityHue: float option
      IdentityChroma: float option
      AccentHue: float option
      AccentChroma: float option
      PaperTemperature: float
      TonalDepth: float
      ChromaticDistribution: ChromaticDistribution
      ContrastFloors: BriefContrastFloors
      LockedAnchors: LockedColourAnchors
      Typography: TypographyBrief
      Density: DensityProfile
      Spatial: SpatialBrief
      ChartPreset: BriefChartPreset
      CarriedInvariants: Invariant list }

/// Functions and `WIRE_FORMAT §21.1`-bounded canonical JSON codec for `ChromaticBrief`.
module ChromaticBrief =

    open JsonCodec

    /// Default WCAG AA/AAA and brand-vs-critical perceptual floors.
    let defaultContrastFloors: BriefContrastFloors =
        { TextContrastFloor = 4.5
          PreferredTextContrast = 7.0
          ControlContrastFloor = 3.0
          BrandCriticalMinDeltaE = Cvd.DefaultBrandCriticalMinDeltaE }

    /// Empty `LockedToneAnchor` with no locked stops.
    let emptyLockedToneAnchor: LockedToneAnchor =
        { SubtleBgHex = None
          FgHex = None
          BorderHex = None
          SolidBgHex = None
          OnSolidHex = None }

    /// Empty `LockedColourAnchors` with no locked colours.
    let emptyLockedAnchors: LockedColourAnchors =
        { PaperHex = None
          PrimaryInkHex = None
          SecondarySurfaceHex = None
          SecondaryInkHex = None
          StructuralChromeHex = None
          BorderRuleHex = None
          AccentGraphicalHex = None
          AccentFgHex = None
          ToneAnchors = Map.empty }

    /// Empty typography overrides (delegating all voices to the `DesignLanguageSpec`).
    let emptyTypographyOverrides: TypographyBrief = TypographyBrief.empty

    /// Default chart preset (delegating series to the `DesignLanguageSpec`).
    let defaultChartPreset: BriefChartPreset =
        { LockedSeriesHex = None
          PositiveHex = None
          NegativeHex = None
          NeutralHex = None
          OptimisePermutation = true }

    /// Construct a default `ChromaticBrief` targeting `designLanguageId`.
    let defaults (designLanguageId: string) : ChromaticBrief =
        { Name = "Default Theme"
          Version = "1.0.0"
          Description = None
          DesignLanguageId = designLanguageId
          IdentityHue = None
          IdentityChroma = None
          AccentHue = None
          AccentChroma = None
          PaperTemperature = 0.0
          TonalDepth = 0.5
          ChromaticDistribution = ChromaticDistribution.Balanced
          ContrastFloors = defaultContrastFloors
          LockedAnchors = emptyLockedAnchors
          Typography = TypographyBrief.empty
          Density = DensityProfile.Standard
          Spatial = SpatialBrief.empty
          ChartPreset = defaultChartPreset
          CarriedInvariants = [] }

    /// Parse a `#rgb`, `#rrggbb`, or `#rrggbbaa` colour string into canonical lowercase `#rrggbb`.
    let tryNormalizeHex (raw: string) : string option =
        if isNull raw then
            None
        else
            let s = raw.Trim()

            if s.Length = 4 && s[0] = '#' then
                let expanded =
                    "#"
                    + string s[1]
                    + string s[1]
                    + string s[2]
                    + string s[2]
                    + string s[3]
                    + string s[3]

                Oklch.tryParseHex expanded |> Option.map Oklch.toHex
            else
                Oklch.tryParseHex s |> Option.map Oklch.toHex

    let private optHex key (v: string option) : (string * JVal) option = v |> Option.map (fun h -> key, JStr h)

    let private decodeOptHex
        (path: string)
        (name: string)
        (f: (string * JVal) list)
        : Result<string option, CodecError> =
        optField path name f (fun p j ->
            asStr p j
            |> Result.bind (fun s ->
                match tryNormalizeHex s with
                | Some hex -> Ok hex
                | None -> fail CodecErrorCode.OutOfRange p (sprintf "Expected valid hex colour, got '%s'." s)))

    let private encodeToneAnchor (a: LockedToneAnchor) : JVal =
        JObj(
            [ optHex "borderHex" a.BorderHex
              optHex "fgHex" a.FgHex
              optHex "onSolidHex" a.OnSolidHex
              optHex "solidBgHex" a.SolidBgHex
              optHex "subtleBgHex" a.SubtleBgHex ]
            |> List.choose id
        )

    let private decodeToneAnchor (path: string) (v: JVal) : Result<LockedToneAnchor, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            decodeOptHex path "subtleBgHex" f
            |> Result.bind (fun subBg ->
                decodeOptHex path "fgHex" f
                |> Result.bind (fun fg ->
                    decodeOptHex path "borderHex" f
                    |> Result.bind (fun border ->
                        decodeOptHex path "solidBgHex" f
                        |> Result.bind (fun solidBg ->
                            decodeOptHex path "onSolidHex" f
                            |> Result.map (fun onSolid ->
                                { SubtleBgHex = subBg
                                  FgHex = fg
                                  BorderHex = border
                                  SolidBgHex = solidBg
                                  OnSolidHex = onSolid }))))))

    let private encodeLockedAnchors (la: LockedColourAnchors) : JVal =
        let tonePairs =
            ToneMap.allTones
            |> List.choose (fun t ->
                match Map.tryFind t la.ToneAnchors with
                | Some a when a <> emptyLockedToneAnchor -> Some(ToneMap.toneSlug t, encodeToneAnchor a)
                | _ -> None)

        JObj(
            [ optHex "accentFgHex" la.AccentFgHex
              optHex "accentGraphicalHex" la.AccentGraphicalHex
              optHex "borderRuleHex" la.BorderRuleHex
              optHex "paperHex" la.PaperHex
              optHex "primaryInkHex" la.PrimaryInkHex
              optHex "secondaryInkHex" la.SecondaryInkHex
              optHex "secondarySurfaceHex" la.SecondarySurfaceHex
              optHex "structuralChromeHex" la.StructuralChromeHex
              (if tonePairs.IsEmpty then
                   None
               else
                   Some("toneAnchors", JObj tonePairs)) ]
            |> List.choose id
        )

    let private decodeLockedAnchors (path: string) (v: JVal) : Result<LockedColourAnchors, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            decodeOptHex path "paperHex" f
            |> Result.bind (fun paper ->
                decodeOptHex path "primaryInkHex" f
                |> Result.bind (fun pInk ->
                    decodeOptHex path "secondarySurfaceHex" f
                    |> Result.bind (fun sSurf ->
                        decodeOptHex path "secondaryInkHex" f
                        |> Result.bind (fun sInk ->
                            decodeOptHex path "structuralChromeHex" f
                            |> Result.bind (fun chrome ->
                                decodeOptHex path "borderRuleHex" f
                                |> Result.bind (fun rule ->
                                    decodeOptHex path "accentGraphicalHex" f
                                    |> Result.bind (fun accG ->
                                        decodeOptHex path "accentFgHex" f
                                        |> Result.bind (fun accFg ->
                                            match tryField "toneAnchors" f with
                                            | None ->
                                                Ok
                                                    { PaperHex = paper
                                                      PrimaryInkHex = pInk
                                                      SecondarySurfaceHex = sSurf
                                                      SecondaryInkHex = sInk
                                                      StructuralChromeHex = chrome
                                                      BorderRuleHex = rule
                                                      AccentGraphicalHex = accG
                                                      AccentFgHex = accFg
                                                      ToneAnchors = Map.empty }
                                            | Some taVal ->
                                                asObj (path + ".toneAnchors") taVal
                                                |> Result.bind (fun tf ->
                                                    let mutable acc = Map.empty
                                                    let mutable err: CodecError option = None
                                                    let arr = tf |> List.toArray
                                                    let last = arr.Length - 1

                                                    for i = 0 to last do
                                                        if err.IsNone then
                                                            let k, child = arr[i]
                                                            let cPath = path + ".toneAnchors." + k

                                                            match ToneMap.tryParseTone k with
                                                            | None ->
                                                                err <-
                                                                    Some
                                                                        { Code = CodecErrorCode.UnknownToken
                                                                          Path = cPath
                                                                          Message =
                                                                            sprintf
                                                                                "Unknown ToneVariant '%s'."
                                                                                k }
                                                            | Some tone ->
                                                                match decodeToneAnchor cPath child with
                                                                | Ok anchor -> acc <- Map.add tone anchor acc
                                                                | Error e -> err <- Some e

                                                    match err with
                                                    | Some e -> Error e
                                                    | None ->
                                                        Ok
                                                            { PaperHex = paper
                                                              PrimaryInkHex = pInk
                                                              SecondarySurfaceHex = sSurf
                                                              SecondaryInkHex = sInk
                                                              StructuralChromeHex = chrome
                                                              BorderRuleHex = rule
                                                              AccentGraphicalHex = accG
                                                              AccentFgHex = accFg
                                                              ToneAnchors = acc }))))))))))

    /// Build the canonical `JVal` AST for a `ChromaticBrief`.
    let toJson (brief: ChromaticBrief) : JVal =
        let carriedJson =
            DesignLanguageSpec.encodeCombinedInvariants brief.CarriedInvariants []

        let spatialJson = SpatialBrief.toJson brief.Spatial

        JObj(
            [ Some("$type", JStr "ChromaticBrief")
              brief.AccentChroma |> Option.map (fun c -> "accentChroma", JFloat c)
              brief.AccentHue |> Option.map (fun h -> "accentHue", JFloat h)
              (if brief.CarriedInvariants.IsEmpty then
                   None
               else
                   Some("carriedInvariants", carriedJson))
              Some(
                  "chartPreset",
                  JObj(
                      [ brief.ChartPreset.LockedSeriesHex
                        |> Option.map (fun xs -> "lockedSeriesHex", JArr(xs |> List.map JStr))
                        optHex "negativeHex" brief.ChartPreset.NegativeHex
                        optHex "neutralHex" brief.ChartPreset.NeutralHex
                        Some("optimisePermutation", JBool brief.ChartPreset.OptimisePermutation)
                        optHex "positiveHex" brief.ChartPreset.PositiveHex ]
                      |> List.choose id
                  )
              )
              Some("chromaticDistribution", JStr(ChromaticDistribution.toString brief.ChromaticDistribution))
              Some(
                  "contrastFloors",
                  JObj
                      [ "brandCriticalMinDeltaE", JFloat brief.ContrastFloors.BrandCriticalMinDeltaE
                        "controlContrastFloor", JFloat brief.ContrastFloors.ControlContrastFloor
                        "preferredTextContrast", JFloat brief.ContrastFloors.PreferredTextContrast
                        "textContrastFloor", JFloat brief.ContrastFloors.TextContrastFloor ]
              )
              Some("density", JStr(DensityProfile.toString brief.Density))
              brief.Description |> Option.map (fun d -> "description", JStr d)
              Some("designLanguageId", JStr brief.DesignLanguageId)
              brief.IdentityChroma |> Option.map (fun c -> "identityChroma", JFloat c)
              brief.IdentityHue |> Option.map (fun h -> "identityHue", JFloat h)
              Some("lockedAnchors", encodeLockedAnchors brief.LockedAnchors)
              Some("name", JStr brief.Name)
              Some("paperTemperature", JFloat brief.PaperTemperature)
              (match spatialJson with
               | JObj [] -> None
               | _ -> Some("spatial", spatialJson))
              Some("tonalDepth", JFloat brief.TonalDepth)
              Some("typography", TypographyBrief.toJson brief.Typography)
              Some("version", JStr brief.Version) ]
            |> List.choose id
        )

    /// Encode a `ChromaticBrief` (`*.brief.json`) to canonical cross-host JSON.
    let encode (brief: ChromaticBrief) : string = writeCanonical (toJson brief)

    /// Decode a `ChromaticBrief` from a parsed `JVal` AST.
    let ofJson (root: JVal) : Result<ChromaticBrief, CodecError> =
        let decFloors p j =
            codecResult {
                let! cf = asObj p j
                let! tf = dfltField p "textContrastFloor" 4.5 cf asFloatVal
                let! pf = dfltField p "preferredTextContrast" 7.0 cf asFloatVal
                let! ctf = dfltField p "controlContrastFloor" 3.0 cf asFloatVal
                let! bc = dfltField p "brandCriticalMinDeltaE" Cvd.DefaultBrandCriticalMinDeltaE cf asFloatVal

                if
                    tf < 1.0
                    || tf > 21.0
                    || pf < 1.0
                    || pf > 21.0
                    || ctf < 1.0
                    || ctf > 21.0
                    || bc < 0.0
                then
                    return!
                        fail
                            CodecErrorCode.OutOfRange
                            p
                            "Contrast floors must lie in [1.0, 21.0] and brandCriticalMinDeltaE >= 0.0."
                else
                    return
                        { TextContrastFloor = tf
                          PreferredTextContrast = pf
                          ControlContrastFloor = ctf
                          BrandCriticalMinDeltaE = bc }
            }

        let decChart p j =
            codecResult {
                let! ch = asObj p j

                let! ser =
                    optField p "lockedSeriesHex" ch (fun sp sj ->
                        decodeList
                            sp
                            (fun ip ij ->
                                asStr ip ij
                                |> Result.bind (fun s ->
                                    match tryNormalizeHex s with
                                    | Some h -> Ok h
                                    | None -> fail CodecErrorCode.OutOfRange ip (sprintf "Invalid hex '%s'." s)))
                            sj)

                let! pos = decodeOptHex p "positiveHex" ch
                let! neg = decodeOptHex p "negativeHex" ch
                let! neu = decodeOptHex p "neutralHex" ch
                let! optP = dfltField p "optimisePermutation" true ch asBoolVal

                return
                    { LockedSeriesHex = ser
                      PositiveHex = pos
                      NegativeHex = neg
                      NeutralHex = neu
                      OptimisePermutation = optP }
            }

        let decDist p j =
            asStr p j
            |> Result.bind (fun s ->
                match ChromaticDistribution.tryParse s with
                | Some d -> Ok d
                | None -> fail CodecErrorCode.UnknownToken p (sprintf "Unknown ChromaticDistribution '%s'." s))

        codecResult {
            let! f = asObj "$" root
            let! tagOpt = optField "$" "$type" f asStr

            match tagOpt with
            | Some tag when tag <> "ChromaticBrief" ->
                return!
                    fail
                        CodecErrorCode.WrongType
                        "$.$type"
                        (sprintf "Expected '$type' to be 'ChromaticBrief', got '%s'." tag)
            | _ ->
                let! dlId = reqField "$" "designLanguageId" f asNonEmptyStr
                let! name = dfltField "$" "name" "Default Theme" f asNonEmptyStr
                let! ver = dfltField "$" "version" "1.0.0" f asNonEmptyStr
                let! desc = optField "$" "description" f asStr
                let! idHue = optField "$" "identityHue" f asFloatVal
                let! idChroma = optField "$" "identityChroma" f asFloatVal
                let! accHue = optField "$" "accentHue" f asFloatVal
                let! accChroma = optField "$" "accentChroma" f asFloatVal

                match idChroma, accChroma with
                | Some c, _ when c < 0.0 ->
                    return! fail CodecErrorCode.OutOfRange "$.identityChroma" "identityChroma must be >= 0.0."
                | _, Some ac when ac < 0.0 ->
                    return! fail CodecErrorCode.OutOfRange "$.accentChroma" "accentChroma must be >= 0.0."
                | _ ->
                    let! temp = dfltField "$" "paperTemperature" 0.0 f asFloatVal
                    let! depth = dfltField "$" "tonalDepth" 0.5 f asFloatVal

                    if temp < -1.0 || temp > 1.0 then
                        return!
                            fail
                                CodecErrorCode.OutOfRange
                                "$.paperTemperature"
                                "paperTemperature must lie in [-1.0, 1.0]."
                    elif depth < 0.0 || depth > 1.0 then
                        return! fail CodecErrorCode.OutOfRange "$.tonalDepth" "tonalDepth must lie in [0.0, 1.0]."
                    else
                        let! dist = dfltField "$" "chromaticDistribution" ChromaticDistribution.Balanced f decDist
                        let! floors = dfltField "$" "contrastFloors" defaultContrastFloors f decFloors
                        let! anchors = dfltField "$" "lockedAnchors" emptyLockedAnchors f decodeLockedAnchors
                        let! typo = dfltField "$" "typography" TypographyBrief.empty f TypographyBrief.decode

                        let! density =
                            dfltField "$" "density" DensityProfile.Standard f (fun p j ->
                                asStr p j
                                |> Result.bind (fun s ->
                                    match DensityProfile.tryParse s with
                                    | Some d -> Ok d
                                    | None ->
                                        fail CodecErrorCode.UnknownToken p (sprintf "Unknown DensityProfile '%s'." s)))

                        let! spatial = dfltField "$" "spatial" SpatialBrief.empty f SpatialBrief.decode
                        let! chart = dfltField "$" "chartPreset" defaultChartPreset f decChart

                        let! carried =
                            match tryField "carriedInvariants" f with
                            | None -> Ok []
                            | Some invVal ->
                                asArr "$.carriedInvariants" invVal
                                |> Result.map (fun items ->
                                    let wrapper = JObj [ "tokens", JObj []; "invariants", JArr items ]
                                    (Decode.ofJson wrapper).Invariants)

                        return
                            { Name = name
                              Version = ver
                              Description = desc
                              DesignLanguageId = dlId
                              IdentityHue = idHue |> Option.map Oklch.normalizeHue
                              IdentityChroma = idChroma
                              AccentHue = accHue |> Option.map Oklch.normalizeHue
                              AccentChroma = accChroma
                              PaperTemperature = temp
                              TonalDepth = depth
                              ChromaticDistribution = dist
                              ContrastFloors = floors
                              LockedAnchors = anchors
                              Typography = typo
                              Density = density
                              Spatial = spatial
                              ChartPreset = chart
                              CarriedInvariants = carried }
        }

    /// Decode a `ChromaticBrief` (`*.brief.json`) under explicit `JsonLimits`.
    let decodeWithLimits (limits: JsonLimits) (json: string) : Result<ChromaticBrief, CodecError> =
        readBounded limits json |> Result.bind ofJson

    /// Decode a `ChromaticBrief` (`*.brief.json`) under `WIRE_FORMAT §21.1` syntactic limits.
    let decode (json: string) : Result<ChromaticBrief, CodecError> = decodeWithLimits defaultLimits json

/// Ingestion and construction helpers for `ChromaticBrief`.
module Brief =

    let private normaliseStem (name: string) : string =
        name.TrimStart('-').Replace('.', '-').ToLowerInvariant()

    /// Seed a `ChromaticBrief` from an existing `Fuaran.UI.ThemeManifest.ThemeManifest`, locking its curated
    /// house hex colours, role bindings, contrast-floor invariants, typography tokens, and chart series while
    /// allowing `Compiler.compileBrief` to solve all missing surface contexts, `OnSolid` inks, interaction states,
    /// and analytical chart dimensions around them.
    let fromThemeManifest (designLanguageId: string) (manifest: ThemeManifest) : ChromaticBrief =
        let byStem =
            manifest.Tokens
            |> List.fold (fun acc t -> Map.add (normaliseStem t.Name) t.Value acc) Map.empty

        let tryHexByStem (stems: string list) : string option =
            stems
            |> List.tryPick (fun s -> Map.tryFind s byStem |> Option.bind ChromaticBrief.tryNormalizeHex)

        let tryHexByNamedRole (roleNames: string list) : string option =
            roleNames
            |> List.tryPick (fun rn ->
                manifest.Roles
                |> List.tryPick (fun b ->
                    match b.Role with
                    | ManifestRole.Named n when n.ToLowerInvariant() = rn.ToLowerInvariant() ->
                        ThemeManifest.tryGetToken b.TokenName manifest
                        |> Option.bind (fun t -> ChromaticBrief.tryNormalizeHex t.Value)
                    | _ -> None))

        let tryHexByToneRole (tone: ToneVariant) : string option =
            ThemeManifest.resolveRole tone manifest
            |> Option.bind (fun t -> ChromaticBrief.tryNormalizeHex t.Value)

        let toneAnchors =
            ToneMap.allTones
            |> List.choose (fun tone ->
                let slug = ToneMap.toneSlug tone

                let subBg =
                    match tryHexByStem [ sprintf "tone-%s-bg" slug; sprintf "color-%s-bg" slug ], tone with
                    | Some h, _ -> Some h
                    | None, ToneVariant.Default -> tryHexByNamedRole [ "page-surface"; "surface" ]
                    | None, ToneVariant.Subdued -> tryHexByNamedRole [ "muted-surface"; "muted" ]
                    | None, _ -> None

                let fg =
                    match tryHexByStem [ sprintf "tone-%s-fg" slug; sprintf "color-%s-fg" slug ], tone with
                    | Some h, _ -> Some h
                    | None, ToneVariant.Default ->
                        tryHexByNamedRole [ "body-text"; "text" ]
                        |> Option.orElseWith (fun () -> tryHexByToneRole tone)
                    | None, ToneVariant.Subdued ->
                        tryHexByNamedRole [ "muted-text" ]
                        |> Option.orElseWith (fun () -> tryHexByToneRole tone)
                    | None, _ -> tryHexByToneRole tone

                let border =
                    match tryHexByStem [ sprintf "tone-%s-border" slug; sprintf "color-%s-border" slug ], tone with
                    | Some h, _ -> Some h
                    | None, ToneVariant.Default -> tryHexByNamedRole [ "border"; "divider" ]
                    | None, _ -> None

                let solidBg = tryHexByStem [ sprintf "tone-%s-solid-bg" slug ]
                let onSolid = tryHexByStem [ sprintf "tone-%s-on-solid" slug ]

                let anchor: LockedToneAnchor =
                    { SubtleBgHex = subBg
                      FgHex = fg
                      BorderHex = border
                      SolidBgHex = solidBg
                      OnSolidHex = onSolid }

                if anchor = ChromaticBrief.emptyLockedToneAnchor then
                    None
                else
                    Some(tone, anchor))
            |> Map.ofList

        let defaultAnchor =
            Map.tryFind ToneVariant.Default toneAnchors
            |> Option.defaultValue ChromaticBrief.emptyLockedToneAnchor

        let subduedAnchor =
            Map.tryFind ToneVariant.Subdued toneAnchors
            |> Option.defaultValue ChromaticBrief.emptyLockedToneAnchor

        let brandAnchor =
            Map.tryFind ToneVariant.Brand toneAnchors
            |> Option.defaultValue ChromaticBrief.emptyLockedToneAnchor

        let brandSourceHex =
            brandAnchor.FgHex
            |> Option.orElse brandAnchor.SolidBgHex
            |> Option.orElse brandAnchor.BorderHex

        let derivedBrandLch = brandSourceHex |> Option.bind Oklch.tryFromHex

        let bodyContrastOverride =
            manifest.Invariants
            |> List.choose (fun inv ->
                match inv.Kind with
                | InvariantKind.ContrastFloor(role, ratio) when
                    ratio >= 1.0
                    && ratio <= 21.0
                    && (role.ToLowerInvariant() = "body-text"
                        || role.ToLowerInvariant() = "text"
                        || role.ToLowerInvariant() = "default")
                    ->
                    Some ratio
                | _ -> None)
            |> function
                | [] -> None
                | ratios -> Some(List.max ratios)

        let preferredFloor =
            match bodyContrastOverride with
            | Some r -> max ChromaticBrief.defaultContrastFloors.PreferredTextContrast r
            | None -> ChromaticBrief.defaultContrastFloors.PreferredTextContrast

        let textFloor =
            match bodyContrastOverride with
            | Some r when r > ChromaticBrief.defaultContrastFloors.TextContrastFloor ->
                ChromaticBrief.defaultContrastFloors.TextContrastFloor
            | _ -> ChromaticBrief.defaultContrastFloors.TextContrastFloor

        let tryFontToken stems =
            stems
            |> List.tryPick (fun s ->
                match Map.tryFind s byStem with
                | Some v when v.Trim() <> "" -> Some(v.Trim())
                | _ -> None)

        let displayFont =
            tryFontToken
                [ "typography-voice-display"
                  "font-family-display"
                  "font-display"
                  "typography-display" ]

        let sansFont =
            tryFontToken
                [ "typography-voice-sans"
                  "typography-voice-structural"
                  "font-family-sans"
                  "font-sans"
                  "typography-sans" ]

        let monoFont =
            tryFontToken [ "typography-voice-mono"; "font-family-mono"; "font-mono"; "typography-mono" ]

        let chartPreset =
            match ThemeManifest.chartTokens manifest with
            | None -> ChromaticBrief.defaultChartPreset
            | Some ct ->
                let hexOfCv =
                    function
                    | ColorVar.Hex h -> ChromaticBrief.tryNormalizeHex h
                    | _ -> None

                let lockedSeries = ct.Series |> List.choose hexOfCv

                { LockedSeriesHex =
                    if lockedSeries.Length = ct.Series.Length && not lockedSeries.IsEmpty then
                        Some lockedSeries
                    else
                        None
                  PositiveHex = hexOfCv ct.Positive
                  NegativeHex = hexOfCv ct.Negative
                  NeutralHex = hexOfCv ct.Neutral
                  OptimisePermutation = false }

        let paperTemp =
            match
                subduedAnchor.SubtleBgHex
                |> Option.orElse defaultAnchor.SubtleBgHex
                |> Option.bind Oklch.tryFromHex
            with
            | Some lch when lch.C >= 0.004 && lch.H >= 40.0 && lch.H <= 115.0 -> 0.35
            | Some lch when lch.C >= 0.004 && lch.H >= 200.0 && lch.H <= 285.0 -> -0.25
            | _ -> 0.0

        { Name =
            if manifest.Meta.Name = "" then
                "Seeded Theme"
            else
                manifest.Meta.Name
          Version =
            if manifest.Meta.Version = "" then
                "1.0.0"
            else
                manifest.Meta.Version
          Description = manifest.Meta.Description
          DesignLanguageId = designLanguageId
          IdentityHue = derivedBrandLch |> Option.map _.H
          IdentityChroma = derivedBrandLch |> Option.map _.C
          AccentHue = None
          AccentChroma = None
          PaperTemperature = paperTemp
          TonalDepth = 0.5
          ChromaticDistribution = ChromaticDistribution.Balanced
          ContrastFloors =
            { ChromaticBrief.defaultContrastFloors with
                TextContrastFloor = textFloor
                PreferredTextContrast = preferredFloor }
          LockedAnchors =
            { PaperHex = defaultAnchor.SubtleBgHex
              PrimaryInkHex = defaultAnchor.FgHex
              SecondarySurfaceHex = subduedAnchor.SubtleBgHex
              SecondaryInkHex = subduedAnchor.FgHex
              StructuralChromeHex = tryHexByStem [ "surface-chrome-bg"; "chrome-bg" ]
              BorderRuleHex = defaultAnchor.BorderHex
              AccentGraphicalHex = None
              AccentFgHex = None
              ToneAnchors = toneAnchors }
          Typography =
            { TypographyBrief.empty with
                DisplayFontFamily = displayFont
                SansFontFamily = sansFont
                MonoFontFamily = monoFont }
          Density = DensityProfile.Standard
          Spatial = SpatialBrief.empty
          ChartPreset = chartPreset
          CarriedInvariants = manifest.Invariants }

    /// Decode a v1 `ThemeManifest` JSON document under `WIRE_FORMAT §21.1` limits and construct a `ChromaticBrief`,
    /// additionally extracting any top-level `typography.faces` font-family declarations when present alongside `tokens`.
    let fromThemeManifestJson (designLanguageId: string) (manifestJson: string) : Result<ChromaticBrief, CodecError> =
        JsonCodec.readBounded JsonCodec.defaultLimits manifestJson
        |> Result.map (fun root ->
            let manifest = Decode.ofJson root
            let baseBrief = fromThemeManifest designLanguageId manifest

            let faceFamilies =
                match root with
                | JObj fields ->
                    match JsonCodec.tryField "typography" fields with
                    | Some(JObj typoFields) ->
                        match JsonCodec.tryField "faces" typoFields with
                        | Some(JArr faces) ->
                            faces
                            |> List.choose (function
                                | JObj ff ->
                                    match JsonCodec.tryField "family" ff with
                                    | Some(JStr fam) when fam.Trim() <> "" -> Some(fam.Trim())
                                    | _ -> None
                                | _ -> None)
                            |> List.distinct
                        | _ -> []
                    | _ -> []
                | _ -> []

            match baseBrief.Typography.DisplayFontFamily, baseBrief.Typography.SansFontFamily, faceFamilies with
            | None, None, first :: second :: _ ->
                { baseBrief with
                    Typography =
                        { baseBrief.Typography with
                            DisplayFontFamily = Some first
                            SansFontFamily = Some second } }
            | None, None, [ single ] ->
                { baseBrief with
                    Typography =
                        { baseBrief.Typography with
                            DisplayFontFamily = Some single
                            SansFontFamily = Some single } }
            | _ -> baseBrief)

/// One DTCG-compatible token inside a `ThemeSpecification` (`Value` may contain `{token.path}` aliases).
type SpecToken =
    { Name: string
      Type: string
      Value: string
      Description: string option }

/// Sparse per-component colour override inside a `ThemeSpecification`.
type ComponentStyleOverride =
    { Mode: ThemeMode option
      Surface: ConcreteSurface option
      NodeKind: string
      Tone: ToneVariant option
      Appearance: ConcreteAppearance option
      FillHex: string option
      InkHex: string option
      BorderHex: string option
      IconInkHex: string option }

/// Typed failure returned when resolving `{token.path}` aliases inside a `ThemeSpecification`.
[<RequireQualifiedAccess>]
type AliasError =
    | CycleDetected of chain: string list
    | UnresolvedAlias of fromToken: string * targetToken: string
    | MaxDepthExceeded of fromToken: string * maxHops: int

/// Functions over `AliasError`.
module AliasError =

    /// Human-readable description of an `AliasError`.
    let describe (err: AliasError) : string =
        match err with
        | AliasError.CycleDetected chain -> sprintf "Token alias cycle detected: %s." (String.concat " -> " chain)
        | AliasError.UnresolvedAlias(fromTok, targetTok) ->
            sprintf "Token '%s' references undeclared alias target '{%s}'." fromTok targetTok
        | AliasError.MaxDepthExceeded(fromTok, maxHops) ->
            sprintf "Token '%s' exceeded maximum alias resolution depth (%d hops)." fromTok maxHops

/// Versioned, AI-editable intermediate theme specification (`*.theme-spec.json`) supporting DTCG token groups,
/// `{token.path}` aliases, surface contexts, `Auto` rules, sparse component overrides, and weighted invariants.
type ThemeSpecification =
    { Meta: ManifestMeta
      DesignLanguageId: string
      DesignLanguageVersion: string
      ChromaticDistribution: ChromaticDistribution
      TonalDepth: float
      Typography: TypographyBrief
      Spatial: SpatialBrief
      Tokens: SpecToken list
      BoxSurfaceRules: BoxSurfaceRule list
      AppearanceRules: AutoAppearanceRule list
      DefaultAppearance: ConcreteAppearance
      ComponentOverrides: ComponentStyleOverride list
      ManifestInvariants: Invariant list
      DesignerInvariants: WeightedDesignerInvariant list }

/// Alias resolution and `WIRE_FORMAT §21.1`-bounded canonical JSON codec for `ThemeSpecification`.
module ThemeSpecification =

    open JsonCodec

    /// Maximum alias hop count before refusing a chain.
    [<Literal>]
    let MaxAliasHops = 32

    // Extract every `{token.path}` reference inside `value` as `(startIdx, endIdx, targetPath)`.
    let private findReferences (value: string) : Result<(int * int * string) list, string> =
        if isNull value || not (value.Contains "{") then
            Ok []
        else
            let refs = ResizeArray<int * int * string>()
            let mutable i = 0
            let n = value.Length
            let mutable malformed: string option = None

            while i < n && malformed.IsNone do
                if value[i] = '{' then
                    let closeIdx = value.IndexOf('}', i + 1)

                    if closeIdx < 0 then
                        malformed <- Some(sprintf "Unclosed '{' in token value '%s'." value)
                    else
                        let inner = value.Substring(i + 1, closeIdx - i - 1).Trim()

                        if inner = "" || inner.Contains "{" then
                            malformed <- Some(sprintf "Invalid empty or nested alias syntax in '%s'." value)
                        else
                            refs.Add(i, closeIdx, inner)
                            i <- closeIdx + 1
                else
                    i <- i + 1

            match malformed with
            | Some msg -> Error msg
            | None ->
                let last = refs.Count - 1

                Ok
                    [ for idx = 0 to last do
                          yield refs[idx] ]

    /// Resolve all `{token.path}` aliases in `spec.Tokens` deterministically, refusing cycles and dangling targets.
    let resolveAliases (spec: ThemeSpecification) : Result<Map<string, string>, AliasError> =
        let rawMap =
            spec.Tokens |> List.fold (fun acc t -> Map.add t.Name t.Value acc) Map.empty

        let mutable memo: Map<string, string> = Map.empty

        let rec resolveOne (visiting: string list) (hops: int) (tokenName: string) : Result<string, AliasError> =
            match Map.tryFind tokenName memo with
            | Some resolvedVal -> Ok resolvedVal
            | None ->
                if hops > MaxAliasHops then
                    Error(AliasError.MaxDepthExceeded(tokenName, MaxAliasHops))
                else
                    match Map.tryFind tokenName rawMap with
                    | None ->
                        let origin =
                            match visiting with
                            | caller :: _ -> caller
                            | [] -> tokenName

                        Error(AliasError.UnresolvedAlias(origin, tokenName))
                    | Some rawValue ->
                        match findReferences rawValue with
                        | Error _ -> Error(AliasError.UnresolvedAlias(tokenName, rawValue))
                        | Ok [] ->
                            memo <- Map.add tokenName rawValue memo
                            Ok rawValue
                        | Ok refs ->
                            let refArr = refs |> List.toArray
                            let resolvedTargets = Array.zeroCreate<string> refArr.Length
                            let mutable err: AliasError option = None
                            let lastRef = refArr.Length - 1

                            for ri = 0 to lastRef do
                                if err.IsNone then
                                    let _, _, target = refArr[ri]

                                    if target = tokenName || List.contains target visiting then
                                        let cycleChain =
                                            let revStack = List.rev (tokenName :: visiting)
                                            let dropUntilTarget = revStack |> List.skipWhile (fun x -> x <> target)

                                            dropUntilTarget @ [ target ]

                                        err <- Some(AliasError.CycleDetected cycleChain)
                                    elif not (Map.containsKey target rawMap) then
                                        err <- Some(AliasError.UnresolvedAlias(tokenName, target))
                                    else
                                        match resolveOne (tokenName :: visiting) (hops + 1) target with
                                        | Ok v -> resolvedTargets[ri] <- v
                                        | Error e -> err <- Some e

                            match err with
                            | Some e -> Error e
                            | None ->
                                // Reassemble string with all `{target}` spans substituted.
                                let sb = System.Text.StringBuilder(rawValue.Length)
                                let mutable cursor = 0

                                for ri = 0 to lastRef do
                                    let startIdx, closeIdx, _ = refArr[ri]

                                    if startIdx > cursor then
                                        sb.Append(rawValue.Substring(cursor, startIdx - cursor)) |> ignore

                                    sb.Append(resolvedTargets[ri]) |> ignore
                                    cursor <- closeIdx + 1

                                if cursor < rawValue.Length then
                                    sb.Append(rawValue.Substring(cursor)) |> ignore

                                let finalValue = sb.ToString()
                                memo <- Map.add tokenName finalValue memo
                                Ok finalValue

        let tokenNames = spec.Tokens |> List.map _.Name |> List.toArray
        let mutable firstError: AliasError option = None
        let lastTok = tokenNames.Length - 1

        for i = 0 to lastTok do
            if firstError.IsNone then
                match resolveOne [] 0 tokenNames[i] with
                | Ok _ -> ()
                | Error e -> firstError <- Some e

        match firstError with
        | Some e -> Error e
        | None -> Ok memo

    let private leafJson (t: SpecToken) : JVal =
        JObj(
            [ (if t.Type = "" then None else Some("$type", JStr t.Type))
              Some("$value", JStr t.Value)
              t.Description |> Option.map (fun d -> "$description", JStr d) ]
            |> List.choose id
        )

    let rec private buildDtcgGroup (entries: (string list * SpecToken) list) : JVal =
        let heads = entries |> List.map (fst >> List.head) |> List.distinct

        JObj
            [ for head in heads do
                  let members = entries |> List.filter (fun (segs, _) -> List.head segs = head)

                  let exactLeaf =
                      members
                      |> List.tryPick (fun (segs, tok) -> if segs.Length = 1 then Some tok else None)

                  let deeper =
                      members
                      |> List.choose (fun (segs, tok) -> if segs.Length > 1 then Some(List.tail segs, tok) else None)

                  match exactLeaf, deeper with
                  | Some tok, [] -> yield head, leafJson tok
                  | None, children -> yield head, buildDtcgGroup children
                  | Some tok, children ->
                      // Guard against path prefix collision by placing leaf under `_self`.
                      yield head, buildDtcgGroup (([ "_self" ], tok) :: children) ]

    let rec private walkDtcgTokens (prefix: string) (node: JVal) : SpecToken list =
        match node with
        | JObj fields ->
            match tryField "$value" fields with
            | Some(JStr v) ->
                let typ =
                    match tryField "$type" fields with
                    | Some(JStr s) -> s
                    | _ -> ""

                let desc =
                    match tryField "$description" fields with
                    | Some(JStr d) -> Some d
                    | _ -> None

                let cleanName =
                    if prefix.EndsWith "._self" then
                        prefix.Substring(0, prefix.Length - 6)
                    else
                        prefix

                [ { Name = cleanName
                    Type = typ
                    Value = v
                    Description = desc } ]
            | _ ->
                fields
                |> List.filter (fun (k, _) -> not (k.StartsWith "$"))
                |> List.collect (fun (k, child) ->
                    let childPrefix = if prefix = "" then k else prefix + "." + k
                    walkDtcgTokens childPrefix child)
        | _ -> []

    let private optHex key (v: string option) = v |> Option.map (fun h -> key, JStr h)

    /// Encode a `ComponentStyleOverride` to `JVal`.
    let encodeComponentOverride (ov: ComponentStyleOverride) : JVal =
        JObj(
            [ ov.Appearance
              |> Option.map (fun a -> "appearance", JStr(ConcreteAppearance.toString a))
              optHex "borderHex" ov.BorderHex
              optHex "fillHex" ov.FillHex
              optHex "iconInkHex" ov.IconInkHex
              optHex "inkHex" ov.InkHex
              ov.Mode |> Option.map (fun m -> "mode", JStr(ThemeMode.toString m))
              Some("nodeKind", JStr ov.NodeKind)
              ov.Surface |> Option.map (fun s -> "surface", JStr(ConcreteSurface.toString s))
              ov.Tone |> Option.map (fun t -> "tone", JStr(ManifestRole.toneToString t)) ]
            |> List.choose id
        )

    /// Decode a `ComponentStyleOverride` from `JVal`.
    let decodeComponentOverride (path: string) (v: JVal) : Result<ComponentStyleOverride, CodecError> =
        let decodeOptHex p name f =
            optField p name f (fun cp cj ->
                asStr cp cj
                |> Result.bind (fun s ->
                    match ChromaticBrief.tryNormalizeHex s with
                    | Some h -> Ok h
                    | None -> fail CodecErrorCode.OutOfRange cp (sprintf "Expected valid hex colour, got '%s'." s)))

        asObj path v
        |> Result.bind (fun f ->
            optField path "mode" f (fun p j ->
                asStr p j
                |> Result.bind (fun s ->
                    match ThemeMode.tryParse s with
                    | Some m -> Ok m
                    | None -> fail CodecErrorCode.UnknownToken p (sprintf "Unknown ThemeMode '%s'." s)))
            |> Result.bind (fun mode ->
                optField path "surface" f (fun p j ->
                    asStr p j
                    |> Result.bind (fun s ->
                        match ConcreteSurface.tryParse s with
                        | Some surf -> Ok surf
                        | None -> fail CodecErrorCode.UnknownToken p (sprintf "Unknown ConcreteSurface '%s'." s)))
                |> Result.bind (fun surf ->
                    reqField path "nodeKind" f asNonEmptyStr
                    |> Result.bind (fun nk ->
                        optField path "tone" f (fun p j ->
                            asStr p j
                            |> Result.bind (fun s ->
                                match ToneMap.tryParseTone s with
                                | Some t -> Ok t
                                | None ->
                                    fail CodecErrorCode.UnknownToken p (sprintf "Unknown ToneVariant '%s'." s)))
                        |> Result.bind (fun tone ->
                            optField path "appearance" f (fun p j ->
                                asStr p j
                                |> Result.bind (fun s ->
                                    match ConcreteAppearance.tryParse s with
                                    | Some a -> Ok a
                                    | None ->
                                        fail
                                            CodecErrorCode.UnknownToken
                                            p
                                            (sprintf "Unknown ConcreteAppearance '%s'." s)))
                            |> Result.bind (fun app ->
                                decodeOptHex path "fillHex" f
                                |> Result.bind (fun fill ->
                                    decodeOptHex path "inkHex" f
                                    |> Result.bind (fun ink ->
                                        decodeOptHex path "borderHex" f
                                        |> Result.bind (fun border ->
                                            decodeOptHex path "iconInkHex" f
                                            |> Result.map (fun iconInk ->
                                                { Mode = mode
                                                  Surface = surf
                                                  NodeKind = nk
                                                  Tone = tone
                                                  Appearance = app
                                                  FillHex = fill
                                                  InkHex = ink
                                                  BorderHex = border
                                                  IconInkHex = iconInk }))))))))))

    /// Build the canonical `JVal` AST for a `ThemeSpecification`.
    let toJson (spec: ThemeSpecification) : JVal =
        let tokensTree =
            if spec.Tokens.IsEmpty then
                JObj []
            else
                spec.Tokens
                |> List.sortBy _.Name
                |> List.map (fun t -> t.Name.Split('.') |> Array.toList, t)
                |> buildDtcgGroup

        let metaObj =
            JObj(
                [ Some("name", JStr spec.Meta.Name)
                  Some("version", JStr spec.Meta.Version)
                  spec.Meta.Description |> Option.map (fun d -> "description", JStr d) ]
                |> List.choose id
            )

        let spatialJson = SpatialBrief.toJson spec.Spatial
        let typoJson = TypographyBrief.toJson spec.Typography

        JObj(
            [ Some("$type", JStr "ThemeSpecification")
              Some(
                  "appearanceRules",
                  JArr(spec.AppearanceRules |> List.map DesignLanguageSpec.encodeAutoAppearanceRule)
              )
              Some("boxSurfaceRules", JArr(spec.BoxSurfaceRules |> List.map DesignLanguageSpec.encodeBoxSurfaceRule))
              Some("chromaticDistribution", JStr(ChromaticDistribution.toString spec.ChromaticDistribution))
              Some("componentOverrides", JArr(spec.ComponentOverrides |> List.map encodeComponentOverride))
              Some("defaultAppearance", JStr(ConcreteAppearance.toString spec.DefaultAppearance))
              Some("designLanguageId", JStr spec.DesignLanguageId)
              Some("designLanguageVersion", JStr spec.DesignLanguageVersion)
              Some(
                  "invariants",
                  DesignLanguageSpec.encodeCombinedInvariants spec.ManifestInvariants spec.DesignerInvariants
              )
              Some("meta", metaObj)
              (match spatialJson with
               | JObj [] -> None
               | _ -> Some("spatial", spatialJson))
              Some("tokens", tokensTree)
              Some("tonalDepth", JFloat spec.TonalDepth)
              (match typoJson with
               | JObj [] -> None
               | _ -> Some("typography", typoJson)) ]
            |> List.choose id
        )

    /// Encode a `ThemeSpecification` (`*.theme-spec.json`) to canonical cross-host JSON.
    let encode (spec: ThemeSpecification) : string = writeCanonical (toJson spec)

    /// Decode a `ThemeSpecification` from a parsed `JVal` AST.
    let ofJson (root: JVal) : Result<ThemeSpecification, CodecError> =
        let decDist p j =
            asStr p j
            |> Result.bind (fun s ->
                match ChromaticDistribution.tryParse s with
                | Some d -> Ok d
                | None -> fail CodecErrorCode.UnknownToken p (sprintf "Unknown ChromaticDistribution '%s'." s))

        asObj "$" root
        |> Result.bind (fun f ->
            optField "$" "$type" f asStr
            |> Result.bind (fun tagOpt ->
                match tagOpt with
                | Some tag when tag <> "ThemeSpecification" ->
                    fail
                        CodecErrorCode.WrongType
                        "$.$type"
                        (sprintf "Expected '$type' to be 'ThemeSpecification', got '%s'." tag)
                | _ ->
                    let decMeta p j =
                        asObj p j
                        |> Result.bind (fun mf ->
                            dfltField p "name" "" mf asStr
                            |> Result.bind (fun n ->
                                dfltField p "version" "" mf asStr
                                |> Result.bind (fun ver ->
                                    optField p "description" mf asStr
                                    |> Result.map (fun d ->
                                        { Name = n
                                          Version = ver
                                          Description = d }))))

                    dfltField "$" "meta" ManifestMeta.anonymous f decMeta
                    |> Result.bind (fun meta ->
                        reqField "$" "designLanguageId" f asNonEmptyStr
                        |> Result.bind (fun dlId ->
                            dfltField "$" "designLanguageVersion" "1.0.0" f asNonEmptyStr
                            |> Result.bind (fun dlVer ->
                                dfltField "$" "chromaticDistribution" ChromaticDistribution.Balanced f decDist
                                |> Result.bind (fun dist ->
                                    dfltField "$" "tonalDepth" 0.5 f asFloatVal
                                    |> Result.bind (fun depth ->
                                        if depth < 0.0 || depth > 1.0 then
                                            fail
                                                CodecErrorCode.OutOfRange
                                                "$.tonalDepth"
                                                "tonalDepth must lie in [0.0, 1.0]."
                                        else
                                            dfltField
                                                "$"
                                                "typography"
                                                TypographyBrief.empty
                                                f
                                                TypographyBrief.decode
                                            |> Result.bind (fun typo ->
                                                dfltField "$" "spatial" SpatialBrief.empty f SpatialBrief.decode
                                                |> Result.bind (fun spatial ->
                                                    reqField "$" "tokens" f (fun p j ->
                                                        asObj p j |> Result.map (fun _ -> walkDtcgTokens "" j))
                                                    |> Result.bind (fun tokens ->
                                                        dfltField "$" "boxSurfaceRules" [] f (fun p j ->
                                                            decodeList
                                                                p
                                                                DesignLanguageSpec.decodeBoxSurfaceRule
                                                                j)
                                                        |> Result.bind (fun boxRules ->
                                                            dfltField "$" "appearanceRules" [] f (fun p j ->
                                                                decodeList
                                                                    p
                                                                    DesignLanguageSpec.decodeAutoAppearanceRule
                                                                    j)
                                                            |> Result.bind (fun appRules ->
                                                                dfltField
                                                                    "$"
                                                                    "defaultAppearance"
                                                                    ConcreteAppearance.Plain
                                                                    f
                                                                    (fun p j ->
                                                                        asStr p j
                                                                        |> Result.bind (fun s ->
                                                                            match
                                                                                ConcreteAppearance.tryParse
                                                                                    s
                                                                            with
                                                                            | Some a -> Ok a
                                                                            | None ->
                                                                                fail
                                                                                    CodecErrorCode.UnknownToken
                                                                                    p
                                                                                    (sprintf
                                                                                        "Unknown ConcreteAppearance '%s'."
                                                                                        s)))
                                                                |> Result.bind (fun dfltApp ->
                                                                    dfltField
                                                                        "$"
                                                                        "componentOverrides"
                                                                        []
                                                                        f
                                                                        (fun p j ->
                                                                            decodeList
                                                                                p
                                                                                decodeComponentOverride
                                                                                j)
                                                                    |> Result.bind (fun overrides ->
                                                                        dfltField
                                                                            "$"
                                                                            "invariants"
                                                                            ([], [])
                                                                            f
                                                                            DesignLanguageSpec.decodeCombinedInvariants
                                                                        |> Result.map
                                                                            (fun (mInvs, dInvs) ->
                                                                                { Meta = meta
                                                                                  DesignLanguageId = dlId
                                                                                  DesignLanguageVersion =
                                                                                    dlVer
                                                                                  ChromaticDistribution =
                                                                                    dist
                                                                                  TonalDepth = depth
                                                                                  Typography = typo
                                                                                  Spatial = spatial
                                                                                  Tokens = tokens
                                                                                  BoxSurfaceRules =
                                                                                    boxRules
                                                                                  AppearanceRules =
                                                                                    appRules
                                                                                  DefaultAppearance =
                                                                                    dfltApp
                                                                                  ComponentOverrides =
                                                                                    overrides
                                                                                  ManifestInvariants =
                                                                                    mInvs
                                                                                  DesignerInvariants =
                                                                                    dInvs })))))))))))))))

    /// Decode a `ThemeSpecification` (`*.theme-spec.json`) under explicit `JsonLimits`.
    let decodeWithLimits (limits: JsonLimits) (json: string) : Result<ThemeSpecification, CodecError> =
        readBounded limits json |> Result.bind ofJson

    /// Decode a `ThemeSpecification` (`*.theme-spec.json`) under `WIRE_FORMAT §21.1` syntactic limits.
    let decode (json: string) : Result<ThemeSpecification, CodecError> = decodeWithLimits defaultLimits json

/// 10 surface-context baseline `#rrggbb` colour slots resolved per `(ThemeMode, ConcreteSurface)`.
type SurfaceBaselines =
    { SurfaceBg: string
      PrimaryInk: string
      SecondaryInk: string
      MutedInk: string
      DecorativeRule: string
      ControlBorder: string
      FocusRingColor: string
      SelectionBg: string
      SelectionInk: string
      SelectionIndicator: string }

/// 6 idle `#rrggbb` colour slots resolved per `(ThemeMode, ConcreteSurface, ToneVariant)` (`7 * 6 = 42` slots per surface).
type ResolvedToneIdle =
    { SubtleBg: string
      SubtleBorder: string
      Fg: string
      OutlineBorder: string
      SolidBg: string
      OnSolid: string }

/// 10 interaction-state `#rrggbb` colour slots resolved per `(ThemeMode, ConcreteSurface, ToneVariant)` (`7 * 10 = 70` slots per surface).
type ResolvedToneStates =
    { HoverSubtleBg: string
      ActiveSubtleBg: string
      HoverFg: string
      ActiveFg: string
      FocusBorder: string
      HoverSolidBg: string
      ActiveSolidBg: string
      DisabledBg: string
      DisabledFg: string
      DisabledBorder: string }

/// 6 secondary-accent `#rrggbb` colour slots resolved per `(ThemeMode, ConcreteSurface)`.
type ResolvedAccent =
    { SubtleBg: string
      Fg: string
      Graphical: string
      OutlineBorder: string
      SolidBg: string
      OnSolid: string }

/// 8 solver-verified code-syntax `#rrggbb` tokens for one `ThemeMode` (`>= 4.5:1` against `Bg`).
type ResolvedCodeSyntax =
    { Bg: string
      Fg: string
      Keyword: string
      String: string
      Number: string
      Comment: string
      Type: string
      Punctuation: string }

/// Complete 122-slot `#rrggbb` palette (`10` baselines + `42` idle tone slots + `70` state tone slots)
/// plus the 6 secondary `Accent` slots for one `(ThemeMode, ConcreteSurface)`.
type SurfacePalette =
    { Polarity: SurfacePolarity
      Baselines: SurfaceBaselines
      Tones: ToneMap<ResolvedToneIdle>
      States: ToneMap<ResolvedToneStates>
      Accent: ResolvedAccent }

/// 42 mode-invariant typography, spacing, geometry, and read-only chart CSS tokens (`122 + 42 = 164` distinct `--fuaran-*` stems).
type ResolvedScaleTokens =
    { FontDisplay: string
      FontSans: string
      FontMono: string
      FontScale: FontScale
      FontWeight: FontWeight
      LineHeight: LineHeight
      Spacing: Spacing
      Radius: Radius
      BorderWidth: string
      ButtonPadY: string
      ButtonPadX: string
      FocusRingWidth: string
      FocusRingOffset: string
      ChartSeriesHex: string list
      ChartPositiveHex: string
      ChartNegativeHex: string
      ChartNeutralHex: string }

/// Fable-portable analytical chart palette, status triple, and certified heatmap ramps projected from a `ResolvedTheme`.
type ResolvedChartStyle =
    { SeriesHex: string list
      PositiveHex: string
      NegativeHex: string
      NeutralHex: string
      SequentialRampHex: string list
      DivergingRampHex: string list
      RampLabelHex: string
      FontFamily: string }

/// Concrete fill or border paint resolved for a component.
[<RequireQualifiedAccess>]
type ResolvedPaint =
    | Transparent
    | SolidHex of string

/// Deterministic idle visual resolution of one semantic element (§4.3).
type ResolvedElementStyle =
    { ConcreteSurface: ConcreteSurface
      ConcreteAppearance: ConcreteAppearance
      Polarity: SurfacePolarity
      Fill: ResolvedPaint
      InkHex: string
      Border: ResolvedPaint
      IconInkHex: string }

/// Dense, alias-free compiler output (`*.resolved-theme.json`) carrying `2 modes * 5 surfaces * 122 colour slots = 1,220`
/// concrete `#rrggbb` colour values, `42` mode-invariant scale tokens, and `27` Design Studio tokens (`8` code syntax,
/// `6` secondary accent, `3` control heights, `2` measure/gutter, `8` live separation rules) for `191` distinct
/// `--fuaran-*` CSS variable names.
type ResolvedTheme =
    { Meta: ManifestMeta
      DesignLanguageId: string
      DesignLanguageVersion: string
      ChromaticDistribution: ChromaticDistribution
      TonalDepth: float
      Light: SurfaceMap<SurfacePalette>
      Dark: SurfaceMap<SurfacePalette>
      LightCodeSyntax: ResolvedCodeSyntax
      DarkCodeSyntax: ResolvedCodeSyntax
      Scale: ResolvedScaleTokens
      Typography: ResolvedTypography
      Spatial: ResolvedSpatial
      ButtonFontSize: string
      FocusRingStyle: string
      TabPaddingY: string
      TabPaddingX: string
      TabIndicatorHeight: string
      Breakpoints: Breakpoints
      LegacyHoverBorders: ToneMap<string>
      LegacyActiveBorders: ToneMap<string>
      SequentialRampHex: string list
      DivergingRampHex: string list
      RampLabelHex: string
      BoxSurfaceRules: BoxSurfaceRule list
      AppearanceRules: AutoAppearanceRule list
      DefaultAppearance: ConcreteAppearance
      ComponentOverrides: ComponentStyleOverride list
      ManifestInvariants: Invariant list
      DesignerInvariants: WeightedDesignerInvariant list }

/// Operations, element-style resolver (§4.3), and `WIRE_FORMAT §21.1`-bounded canonical JSON codec for `ResolvedTheme`.
module ResolvedTheme =

    open JsonCodec

    /// Number of colour slots per `(ThemeMode, ConcreteSurface)` (`10 + 42 + 70 = 122`).
    [<Literal>]
    let ColourSlotsPerSurface = 122

    /// Total number of concrete surface/tone colour values across `2 modes * 5 surfaces * 122 slots` (`1,220`).
    [<Literal>]
    let TotalColourValues = 1220

    /// Number of mode-invariant scale/geometry/chart CSS tokens (`42`).
    [<Literal>]
    let ScaleTokenCount = 42

    /// Number of Design Studio CSS tokens (`8` code syntax + `6` accent + `3` control height + `2` measure/gutter + `8` separation = `27`).
    [<Literal>]
    let DesignStudioTokenCount = 27

    /// Total distinct `--fuaran-*` CSS custom-property stems emitted on `:root` (`122 + 42 + 27 = 191`).
    [<Literal>]
    let TotalCssVariableCount = 191

    /// Look up the `SurfacePalette` for `(mode, surface)`.
    let surfacePalette (mode: ThemeMode) (surface: ConcreteSurface) (theme: ResolvedTheme) : SurfacePalette =
        match mode with
        | ThemeMode.Light -> SurfaceMap.get surface theme.Light
        | ThemeMode.Dark -> SurfaceMap.get surface theme.Dark

    /// Project a `SurfacePalette` into its exact 122 `("--fuaran-*", "#rrggbb")` CSS variable pairs in canonical order.
    let surfaceCssVariables (palette: SurfacePalette) : (string * string) list =
        let b = palette.Baselines

        [ // 10 surface context baselines
          "--fuaran-surface-bg", b.SurfaceBg
          "--fuaran-surface-ink", b.PrimaryInk
          "--fuaran-surface-secondary-ink", b.SecondaryInk
          "--fuaran-surface-muted-ink", b.MutedInk
          "--fuaran-surface-rule", b.DecorativeRule
          "--fuaran-surface-control-border", b.ControlBorder
          "--fuaran-focus-ring-color", b.FocusRingColor
          "--fuaran-selection-bg", b.SelectionBg
          "--fuaran-selection-fg", b.SelectionInk
          "--fuaran-selection-indicator", b.SelectionIndicator

          // 42 idle tone variables (7 tones * 6 slots)
          for tone, idle in ToneMap.toList palette.Tones do
              let t = ToneMap.toneSlug tone
              sprintf "--fuaran-tone-%s-bg" t, idle.SubtleBg
              sprintf "--fuaran-tone-%s-border" t, idle.SubtleBorder
              sprintf "--fuaran-tone-%s-fg" t, idle.Fg
              sprintf "--fuaran-tone-%s-outline-border" t, idle.OutlineBorder
              sprintf "--fuaran-tone-%s-solid-bg" t, idle.SolidBg
              sprintf "--fuaran-tone-%s-on-solid" t, idle.OnSolid

          // 70 interaction-state tone variables (7 tones * 10 slots)
          for tone, st in ToneMap.toList palette.States do
              let t = ToneMap.toneSlug tone
              sprintf "--fuaran-tone-%s-hover-bg" t, st.HoverSubtleBg
              sprintf "--fuaran-tone-%s-active-bg" t, st.ActiveSubtleBg
              sprintf "--fuaran-tone-%s-hover-fg" t, st.HoverFg
              sprintf "--fuaran-tone-%s-active-fg" t, st.ActiveFg
              sprintf "--fuaran-tone-%s-focus-border" t, st.FocusBorder
              sprintf "--fuaran-tone-%s-hover-solid-bg" t, st.HoverSolidBg
              sprintf "--fuaran-tone-%s-active-solid-bg" t, st.ActiveSolidBg
              sprintf "--fuaran-tone-%s-disabled-bg" t, st.DisabledBg
              sprintf "--fuaran-tone-%s-disabled-fg" t, st.DisabledFg
              sprintf "--fuaran-tone-%s-disabled-border" t, st.DisabledBorder ]

    let private jsFloatText (x: float) : string = if x = 0.0 then "0" else string x

    /// Project `ResolvedScaleTokens` into its 42 mode-invariant `("--fuaran-*", value)` CSS variable pairs
    /// (assuming an 8-slot categorical chart palette; fewer or up to 8 series slots emit `34 + k` pairs).
    let scaleCssVariables (scale: ResolvedScaleTokens) : (string * string) list =
        [ // 3 typography voices
          "--fuaran-font-display", scale.FontDisplay
          "--fuaran-font-sans", scale.FontSans
          "--fuaran-font-mono", scale.FontMono

          // 7 font sizes
          "--fuaran-text-xs", scale.FontScale.Xs
          "--fuaran-text-sm", scale.FontScale.Sm
          "--fuaran-text-base", scale.FontScale.Base
          "--fuaran-text-lg", scale.FontScale.Lg
          "--fuaran-text-xl", scale.FontScale.Xl
          "--fuaran-text-2xl", scale.FontScale.XXl
          "--fuaran-text-3xl", scale.FontScale.XXXl

          // 4 font weights
          "--fuaran-font-weight-regular", string scale.FontWeight.Regular
          "--fuaran-font-weight-medium", string scale.FontWeight.Medium
          "--fuaran-font-weight-semibold", string scale.FontWeight.Semibold
          "--fuaran-font-weight-bold", string scale.FontWeight.Bold

          // 3 line heights
          "--fuaran-line-height-tight", jsFloatText scale.LineHeight.Tight
          "--fuaran-line-height-normal", jsFloatText scale.LineHeight.Normal
          "--fuaran-line-height-relaxed", jsFloatText scale.LineHeight.Relaxed

          // 5 spacing stops
          "--fuaran-space-xs", scale.Spacing.Xs
          "--fuaran-space-sm", scale.Spacing.Sm
          "--fuaran-space-md", scale.Spacing.Md
          "--fuaran-space-lg", scale.Spacing.Lg
          "--fuaran-space-xl", scale.Spacing.Xl

          // 4 radii + 1 border width + 2 button paddings + 2 focus-ring dimensions
          "--fuaran-radius-sm", scale.Radius.Sm
          "--fuaran-radius-md", scale.Radius.Md
          "--fuaran-radius-lg", scale.Radius.Lg
          "--fuaran-radius-full", scale.Radius.Full
          "--fuaran-border-width", scale.BorderWidth
          "--fuaran-button-pad-y", scale.ButtonPadY
          "--fuaran-button-pad-x", scale.ButtonPadX
          "--fuaran-focus-ring-width", scale.FocusRingWidth
          "--fuaran-focus-ring-offset", scale.FocusRingOffset

          // 11 read-only chart variables (8 series + 3 status)
          for idx, hex in List.indexed scale.ChartSeriesHex do
              sprintf "--fuaran-chart-series-%d" (idx + 1), hex
          "--fuaran-chart-positive", scale.ChartPositiveHex
          "--fuaran-chart-negative", scale.ChartNegativeHex
          "--fuaran-chart-neutral", scale.ChartNeutralHex ]

    /// Project a `ResolvedAccent` into its exact 6 `--fuaran-accent-*` CSS custom-property pairs.
    let accentCssVariables (accent: ResolvedAccent) : (string * string) list =
        [ "--fuaran-accent-subtle-bg", accent.SubtleBg
          "--fuaran-accent-fg", accent.Fg
          "--fuaran-accent-graphical", accent.Graphical
          "--fuaran-accent-outline-border", accent.OutlineBorder
          "--fuaran-accent-solid-bg", accent.SolidBg
          "--fuaran-accent-on-solid", accent.OnSolid ]

    /// Project a `ResolvedCodeSyntax` into its exact 8 `--fuaran-code-*` CSS custom-property pairs.
    let codeSyntaxCssVariables (syntax: ResolvedCodeSyntax) : (string * string) list =
        [ "--fuaran-code-bg", syntax.Bg
          "--fuaran-code-fg", syntax.Fg
          "--fuaran-code-keyword", syntax.Keyword
          "--fuaran-code-string", syntax.String
          "--fuaran-code-number", syntax.Number
          "--fuaran-code-comment", syntax.Comment
          "--fuaran-code-type", syntax.Type
          "--fuaran-code-punctuation", syntax.Punctuation ]

    /// Look up the `ResolvedCodeSyntax` for `mode`.
    let codeSyntax (mode: ThemeMode) (theme: ResolvedTheme) : ResolvedCodeSyntax =
        match mode with
        | ThemeMode.Light -> theme.LightCodeSyntax
        | ThemeMode.Dark -> theme.DarkCodeSyntax

    /// Project the 27 Design Studio CSS custom-property pairs (`6` accent + `8` code syntax +
    /// `3` control heights + `2` measure/gutter + `8` live separation rules) for `(mode, surface)`.
    let designStudioCssVariables
        (mode: ThemeMode)
        (surface: ConcreteSurface)
        (theme: ResolvedTheme)
        : (string * string) list =
        let pal = surfacePalette mode surface theme

        accentCssVariables pal.Accent
        @ codeSyntaxCssVariables (codeSyntax mode theme)
        @ FontDesigner.controlHeightCssVariables theme.Typography
        @ SpatialDesigner.spatialCssVariables mode theme.Spatial

    /// Count all concrete colour values stored across `Light` and `Dark` surface palettes (`1,220`).
    let colourValueCount (theme: ResolvedTheme) : int =
        let countMode (m: SurfaceMap<SurfacePalette>) =
            SurfaceMap.toList m
            |> List.sumBy (fun (_, pal) -> (surfaceCssVariables pal).Length)

        countMode theme.Light + countMode theme.Dark

    /// Count the mode-invariant scale/geometry/chart CSS tokens (`42` with an 8-slot chart palette).
    let scaleTokenCount (theme: ResolvedTheme) : int = (scaleCssVariables theme.Scale).Length

    /// Deterministically resolve the concrete surface, concrete appearance, and idle `{Fill, Ink, Border, IconInk}`
    /// for a semantic UI node (§4.3 resolution algorithm).
    let resolveElementStyle
        (mode: ThemeMode)
        (parentSurface: ConcreteSurface)
        (nodeKind: string)
        (boxRoleOpt: DesignerBoxRole option)
        (tone: ToneVariant)
        (requestedAppearance: DesignerAppearance)
        (requestedSurface: DesignerSurface)
        (theme: ResolvedTheme)
        : ResolvedElementStyle =
        let concreteSurface =
            DesignLanguageSpec.resolveConcreteSurfaceWithRules
                theme.BoxSurfaceRules
                parentSurface
                nodeKind
                boxRoleOpt
                requestedSurface

        let concreteAppearance =
            match DesignerAppearance.toConcrete requestedAppearance with
            | Some explicitApp -> explicitApp
            | None ->
                DesignLanguageSpec.resolveConcreteAppearanceWithRules
                    theme.AppearanceRules
                    theme.DefaultAppearance
                    nodeKind
                    boxRoleOpt
                    tone
                    concreteSurface

        let palette = surfacePalette mode concreteSurface theme
        let toneIdle = ToneMap.get tone palette.Tones

        let baseFill, baseBorder, baseInk, baseIcon =
            match concreteAppearance with
            | ConcreteAppearance.Plain -> ResolvedPaint.Transparent, ResolvedPaint.Transparent, toneIdle.Fg, toneIdle.Fg
            | ConcreteAppearance.Subtle ->
                ResolvedPaint.SolidHex toneIdle.SubtleBg,
                ResolvedPaint.SolidHex toneIdle.SubtleBorder,
                toneIdle.Fg,
                toneIdle.Fg
            | ConcreteAppearance.Outline ->
                ResolvedPaint.Transparent, ResolvedPaint.SolidHex toneIdle.OutlineBorder, toneIdle.Fg, toneIdle.Fg
            | ConcreteAppearance.Solid ->
                ResolvedPaint.SolidHex toneIdle.SolidBg,
                ResolvedPaint.SolidHex toneIdle.SolidBg,
                toneIdle.OnSolid,
                toneIdle.OnSolid

        let kindNorm =
            if isNull nodeKind then
                ""
            else
                nodeKind.Trim().ToLowerInvariant()

        let matchingOverride =
            theme.ComponentOverrides
            |> List.tryFind (fun ov ->
                ov.NodeKind.Trim().ToLowerInvariant() = kindNorm
                && (ov.Mode.IsNone || ov.Mode = Some mode)
                && (ov.Surface.IsNone || ov.Surface = Some concreteSurface)
                && (ov.Tone.IsNone || ov.Tone = Some tone)
                && (ov.Appearance.IsNone || ov.Appearance = Some concreteAppearance))

        match matchingOverride with
        | None ->
            { ConcreteSurface = concreteSurface
              ConcreteAppearance = concreteAppearance
              Polarity = palette.Polarity
              Fill = baseFill
              InkHex = baseInk
              Border = baseBorder
              IconInkHex = baseIcon }
        | Some ov ->
            { ConcreteSurface = concreteSurface
              ConcreteAppearance = concreteAppearance
              Polarity = palette.Polarity
              Fill =
                match ov.FillHex with
                | Some h -> ResolvedPaint.SolidHex h
                | None -> baseFill
              InkHex = ov.InkHex |> Option.defaultValue baseInk
              Border =
                match ov.BorderHex with
                | Some h -> ResolvedPaint.SolidHex h
                | None -> baseBorder
              IconInkHex = ov.IconInkHex |> Option.orElse ov.InkHex |> Option.defaultValue baseIcon }

    let private decodeHex (path: string) (v: JVal) : Result<string, CodecError> =
        asStr path v
        |> Result.bind (fun s ->
            match Oklch.tryParseHex s with
            | Some srgb -> Ok(Oklch.toHex srgb)
            | None -> fail CodecErrorCode.OutOfRange path (sprintf "Expected #rrggbb hex colour, got '%s'." s))

    let private encodeBaselines (b: SurfaceBaselines) : JVal =
        JObj
            [ "controlBorder", JStr b.ControlBorder
              "decorativeRule", JStr b.DecorativeRule
              "focusRingColor", JStr b.FocusRingColor
              "mutedInk", JStr b.MutedInk
              "primaryInk", JStr b.PrimaryInk
              "secondaryInk", JStr b.SecondaryInk
              "selectionBg", JStr b.SelectionBg
              "selectionIndicator", JStr b.SelectionIndicator
              "selectionInk", JStr b.SelectionInk
              "surfaceBg", JStr b.SurfaceBg ]

    let private decodeBaselines (path: string) (v: JVal) : Result<SurfaceBaselines, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "surfaceBg" f decodeHex
            |> Result.bind (fun sBg ->
                reqField path "primaryInk" f decodeHex
                |> Result.bind (fun pInk ->
                    reqField path "secondaryInk" f decodeHex
                    |> Result.bind (fun sInk ->
                        reqField path "mutedInk" f decodeHex
                        |> Result.bind (fun mInk ->
                            reqField path "decorativeRule" f decodeHex
                            |> Result.bind (fun rule ->
                                reqField path "controlBorder" f decodeHex
                                |> Result.bind (fun cb ->
                                    reqField path "focusRingColor" f decodeHex
                                    |> Result.bind (fun frc ->
                                        reqField path "selectionBg" f decodeHex
                                        |> Result.bind (fun selBg ->
                                            reqField path "selectionInk" f decodeHex
                                            |> Result.bind (fun selInk ->
                                                reqField path "selectionIndicator" f decodeHex
                                                |> Result.map (fun selInd ->
                                                    { SurfaceBg = sBg
                                                      PrimaryInk = pInk
                                                      SecondaryInk = sInk
                                                      MutedInk = mInk
                                                      DecorativeRule = rule
                                                      ControlBorder = cb
                                                      FocusRingColor = frc
                                                      SelectionBg = selBg
                                                      SelectionInk = selInk
                                                      SelectionIndicator = selInd })))))))))))

    let private encodeToneIdle (t: ResolvedToneIdle) : JVal =
        JObj
            [ "fg", JStr t.Fg
              "onSolid", JStr t.OnSolid
              "outlineBorder", JStr t.OutlineBorder
              "solidBg", JStr t.SolidBg
              "subtleBg", JStr t.SubtleBg
              "subtleBorder", JStr t.SubtleBorder ]

    let private decodeToneIdle (path: string) (v: JVal) : Result<ResolvedToneIdle, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "subtleBg" f decodeHex
            |> Result.bind (fun sBg ->
                reqField path "subtleBorder" f decodeHex
                |> Result.bind (fun sB ->
                    reqField path "fg" f decodeHex
                    |> Result.bind (fun fg ->
                        reqField path "outlineBorder" f decodeHex
                        |> Result.bind (fun oB ->
                            reqField path "solidBg" f decodeHex
                            |> Result.bind (fun solBg ->
                                reqField path "onSolid" f decodeHex
                                |> Result.map (fun onSol ->
                                    { SubtleBg = sBg
                                      SubtleBorder = sB
                                      Fg = fg
                                      OutlineBorder = oB
                                      SolidBg = solBg
                                      OnSolid = onSol })))))))

    let private encodeToneStates (s: ResolvedToneStates) : JVal =
        JObj
            [ "activeFg", JStr s.ActiveFg
              "activeSolidBg", JStr s.ActiveSolidBg
              "activeSubtleBg", JStr s.ActiveSubtleBg
              "disabledBg", JStr s.DisabledBg
              "disabledBorder", JStr s.DisabledBorder
              "disabledFg", JStr s.DisabledFg
              "focusBorder", JStr s.FocusBorder
              "hoverFg", JStr s.HoverFg
              "hoverSolidBg", JStr s.HoverSolidBg
              "hoverSubtleBg", JStr s.HoverSubtleBg ]

    let private decodeToneStates (path: string) (v: JVal) : Result<ResolvedToneStates, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "hoverSubtleBg" f decodeHex
            |> Result.bind (fun hSb ->
                reqField path "activeSubtleBg" f decodeHex
                |> Result.bind (fun aSb ->
                    reqField path "hoverFg" f decodeHex
                    |> Result.bind (fun hFg ->
                        reqField path "activeFg" f decodeHex
                        |> Result.bind (fun aFg ->
                            reqField path "focusBorder" f decodeHex
                            |> Result.bind (fun fB ->
                                reqField path "hoverSolidBg" f decodeHex
                                |> Result.bind (fun hSol ->
                                    reqField path "activeSolidBg" f decodeHex
                                    |> Result.bind (fun aSol ->
                                        reqField path "disabledBg" f decodeHex
                                        |> Result.bind (fun dBg ->
                                            reqField path "disabledFg" f decodeHex
                                            |> Result.bind (fun dFg ->
                                                reqField path "disabledBorder" f decodeHex
                                                |> Result.map (fun dB ->
                                                    { HoverSubtleBg = hSb
                                                      ActiveSubtleBg = aSb
                                                      HoverFg = hFg
                                                      ActiveFg = aFg
                                                      FocusBorder = fB
                                                      HoverSolidBg = hSol
                                                      ActiveSolidBg = aSol
                                                      DisabledBg = dBg
                                                      DisabledFg = dFg
                                                      DisabledBorder = dB })))))))))))

    let private encodeAccent (a: ResolvedAccent) : JVal =
        JObj
            [ "fg", JStr a.Fg
              "graphical", JStr a.Graphical
              "onSolid", JStr a.OnSolid
              "outlineBorder", JStr a.OutlineBorder
              "solidBg", JStr a.SolidBg
              "subtleBg", JStr a.SubtleBg ]

    let private decodeAccent (path: string) (v: JVal) : Result<ResolvedAccent, CodecError> =
        codecResult {
            let! f = asObj path v
            let! subBg = reqField path "subtleBg" f decodeHex
            let! fg = reqField path "fg" f decodeHex
            let! graph = reqField path "graphical" f decodeHex
            let! outB = reqField path "outlineBorder" f decodeHex
            let! solBg = reqField path "solidBg" f decodeHex
            let! onSol = reqField path "onSolid" f decodeHex

            return
                { SubtleBg = subBg
                  Fg = fg
                  Graphical = graph
                  OutlineBorder = outB
                  SolidBg = solBg
                  OnSolid = onSol }
        }

    let private defaultCodeSyntaxLight: ResolvedCodeSyntax =
        { Bg = "#1e1e2e"
          Fg = "#cdd6f4"
          Keyword = "#93c5fd"
          String = "#6ee7b7"
          Number = "#fcd34d"
          Comment = "#a6adc8"
          Type = "#89dceb"
          Punctuation = "#bac2de" }

    let private defaultCodeSyntaxDark: ResolvedCodeSyntax =
        { Bg = "#11111b"
          Fg = "#cdd6f4"
          Keyword = "#93c5fd"
          String = "#6ee7b7"
          Number = "#fcd34d"
          Comment = "#a6adc8"
          Type = "#89dceb"
          Punctuation = "#bac2de" }

    let private encodeCodeSyntax (c: ResolvedCodeSyntax) : JVal =
        JObj
            [ "bg", JStr c.Bg
              "comment", JStr c.Comment
              "fg", JStr c.Fg
              "keyword", JStr c.Keyword
              "number", JStr c.Number
              "punctuation", JStr c.Punctuation
              "string", JStr c.String
              "type", JStr c.Type ]

    let private decodeCodeSyntax (path: string) (v: JVal) : Result<ResolvedCodeSyntax, CodecError> =
        codecResult {
            let! f = asObj path v
            let! bg = reqField path "bg" f decodeHex
            let! fg = reqField path "fg" f decodeHex
            let! kw = reqField path "keyword" f decodeHex
            let! str = reqField path "string" f decodeHex
            let! num = reqField path "number" f decodeHex
            let! com = reqField path "comment" f decodeHex
            let! typ = reqField path "type" f decodeHex
            let! punc = reqField path "punctuation" f decodeHex

            return
                { Bg = bg
                  Fg = fg
                  Keyword = kw
                  String = str
                  Number = num
                  Comment = com
                  Type = typ
                  Punctuation = punc }
        }

    let private encodeSurfacePalette (p: SurfacePalette) : JVal =
        JObj
            [ "accent", encodeAccent p.Accent
              "baselines", encodeBaselines p.Baselines
              "polarity", JStr(SurfacePolarity.toString p.Polarity)
              "states", encodeToneMap encodeToneStates p.States
              "tones", encodeToneMap encodeToneIdle p.Tones ]

    let private decodeSurfacePalette (path: string) (v: JVal) : Result<SurfacePalette, CodecError> =
        asObj path v
        |> Result.bind (fun f ->
            reqField path "polarity" f (fun p j ->
                asStr p j
                |> Result.bind (fun s ->
                    match SurfacePolarity.tryParse s with
                    | Some pol -> Ok pol
                    | None -> fail CodecErrorCode.UnknownToken p (sprintf "Unknown SurfacePolarity '%s'." s)))
            |> Result.bind (fun pol ->
                reqField path "baselines" f decodeBaselines
                |> Result.bind (fun baseL ->
                    reqField path "tones" f (decodeToneMap decodeToneIdle)
                    |> Result.bind (fun tones ->
                        reqField path "states" f (decodeToneMap decodeToneStates)
                        |> Result.bind (fun states ->
                            let fallbackAccent: ResolvedAccent =
                                { SubtleBg = tones.Brand.SubtleBg
                                  Fg = tones.Brand.Fg
                                  Graphical = tones.Brand.OutlineBorder
                                  OutlineBorder = tones.Brand.OutlineBorder
                                  SolidBg = tones.Brand.SolidBg
                                  OnSolid = tones.Brand.OnSolid }

                            dfltField path "accent" fallbackAccent f decodeAccent
                            |> Result.map (fun accent ->
                                { Polarity = pol
                                  Baselines = baseL
                                  Tones = tones
                                  States = states
                                  Accent = accent }))))))

    let private encodeScaleTokens (s: ResolvedScaleTokens) : JVal =
        JObj
            [ "borderWidth", JStr s.BorderWidth
              "buttonPadX", JStr s.ButtonPadX
              "buttonPadY", JStr s.ButtonPadY
              "chartNegativeHex", JStr s.ChartNegativeHex
              "chartNeutralHex", JStr s.ChartNeutralHex
              "chartPositiveHex", JStr s.ChartPositiveHex
              "chartSeriesHex", JArr(s.ChartSeriesHex |> List.map JStr)
              "focusRingOffset", JStr s.FocusRingOffset
              "focusRingWidth", JStr s.FocusRingWidth
              "fontDisplay", JStr s.FontDisplay
              "fontMono", JStr s.FontMono
              "fontSans", JStr s.FontSans
              "fontScale", encodeFontScale s.FontScale
              "fontWeight", encodeFontWeight s.FontWeight
              "lineHeight", encodeLineHeight s.LineHeight
              "radius", encodeRadius s.Radius
              "spacing", encodeSpacing s.Spacing ]

    let private decodeScaleTokens (path: string) (v: JVal) : Result<ResolvedScaleTokens, CodecError> =
        codecResult {
            let! f = asObj path v
            let! fd = reqField path "fontDisplay" f asNonEmptyStr
            let! fs = reqField path "fontSans" f asNonEmptyStr
            let! fm = reqField path "fontMono" f asNonEmptyStr
            let! fsc = reqField path "fontScale" f decodeFontScale
            let! fw = reqField path "fontWeight" f decodeFontWeight
            let! lh = reqField path "lineHeight" f decodeLineHeight
            let! sp = reqField path "spacing" f decodeSpacing
            let! rad = reqField path "radius" f decodeRadius
            let! bw = reqField path "borderWidth" f asNonEmptyStr
            let! bpy = reqField path "buttonPadY" f asNonEmptyStr
            let! bpx = reqField path "buttonPadX" f asNonEmptyStr
            let! frw = reqField path "focusRingWidth" f asNonEmptyStr
            let! fro = reqField path "focusRingOffset" f asNonEmptyStr
            let! cSeries = reqField path "chartSeriesHex" f (fun p j -> decodeList p decodeHex j)
            let! cPos = reqField path "chartPositiveHex" f decodeHex
            let! cNeg = reqField path "chartNegativeHex" f decodeHex
            let! cNeu = reqField path "chartNeutralHex" f decodeHex

            return
                { FontDisplay = fd
                  FontSans = fs
                  FontMono = fm
                  FontScale = fsc
                  FontWeight = fw
                  LineHeight = lh
                  Spacing = sp
                  Radius = rad
                  BorderWidth = bw
                  ButtonPadY = bpy
                  ButtonPadX = bpx
                  FocusRingWidth = frw
                  FocusRingOffset = fro
                  ChartSeriesHex = cSeries
                  ChartPositiveHex = cPos
                  ChartNegativeHex = cNeg
                  ChartNeutralHex = cNeu }
        }

    /// Build the canonical `JVal` AST for a `ResolvedTheme`.
    let toJson (theme: ResolvedTheme) : JVal =
        let metaObj =
            JObj(
                [ Some("name", JStr theme.Meta.Name)
                  Some("version", JStr theme.Meta.Version)
                  theme.Meta.Description |> Option.map (fun d -> "description", JStr d) ]
                |> List.choose id
            )

        JObj
            [ "$type", JStr "ResolvedTheme"
              "appearanceRules", JArr(theme.AppearanceRules |> List.map DesignLanguageSpec.encodeAutoAppearanceRule)
              "boxSurfaceRules", JArr(theme.BoxSurfaceRules |> List.map DesignLanguageSpec.encodeBoxSurfaceRule)
              "breakpoints", encodeBreakpoints theme.Breakpoints
              "buttonFontSize", JStr theme.ButtonFontSize
              "chromaticDistribution", JStr(ChromaticDistribution.toString theme.ChromaticDistribution)
              "componentOverrides",
              JArr(theme.ComponentOverrides |> List.map ThemeSpecification.encodeComponentOverride)
              "dark", encodeSurfaceMap encodeSurfacePalette theme.Dark
              "darkCodeSyntax", encodeCodeSyntax theme.DarkCodeSyntax
              "defaultAppearance", JStr(ConcreteAppearance.toString theme.DefaultAppearance)
              "designLanguageId", JStr theme.DesignLanguageId
              "designLanguageVersion", JStr theme.DesignLanguageVersion
              "divergingRampHex", JArr(theme.DivergingRampHex |> List.map JStr)
              "focusRingStyle", JStr theme.FocusRingStyle
              "invariants",
              DesignLanguageSpec.encodeCombinedInvariants theme.ManifestInvariants theme.DesignerInvariants
              "legacyActiveBorders", encodeToneMap JStr theme.LegacyActiveBorders
              "legacyHoverBorders", encodeToneMap JStr theme.LegacyHoverBorders
              "light", encodeSurfaceMap encodeSurfacePalette theme.Light
              "lightCodeSyntax", encodeCodeSyntax theme.LightCodeSyntax
              "meta", metaObj
              "rampLabelHex", JStr theme.RampLabelHex
              "scale", encodeScaleTokens theme.Scale
              "sequentialRampHex", JArr(theme.SequentialRampHex |> List.map JStr)
              "spatial", SpatialDesigner.resolvedToJson theme.Spatial
              "tabIndicatorHeight", JStr theme.TabIndicatorHeight
              "tabPaddingX", JStr theme.TabPaddingX
              "tabPaddingY", JStr theme.TabPaddingY
              "tonalDepth", JFloat theme.TonalDepth
              "typography", FontDesigner.resolvedToJson theme.Typography ]

    /// Encode a `ResolvedTheme` (`*.resolved-theme.json`) to canonical cross-host JSON.
    let encode (theme: ResolvedTheme) : string = writeCanonical (toJson theme)

    /// Decode a `ResolvedTheme` from a parsed `JVal` AST.
    let ofJson (root: JVal) : Result<ResolvedTheme, CodecError> =
        let decMeta p j =
            codecResult {
                let! mf = asObj p j
                let! n = dfltField p "name" "" mf asStr
                let! ver = dfltField p "version" "" mf asStr
                let! d = optField p "description" mf asStr

                return
                    { Name = n
                      Version = ver
                      Description = d }
            }

        let decDist p j =
            asStr p j
            |> Result.bind (fun s ->
                match ChromaticDistribution.tryParse s with
                | Some d -> Ok d
                | None -> fail CodecErrorCode.UnknownToken p (sprintf "Unknown ChromaticDistribution '%s'." s))

        codecResult {
            let! f = asObj "$" root
            let! tagOpt = optField "$" "$type" f asStr

            match tagOpt with
            | Some tag when tag <> "ResolvedTheme" ->
                return!
                    fail
                        CodecErrorCode.WrongType
                        "$.$type"
                        (sprintf "Expected '$type' to be 'ResolvedTheme', got '%s'." tag)
            | _ ->
                let! meta = dfltField "$" "meta" ManifestMeta.anonymous f decMeta
                let! dlId = reqField "$" "designLanguageId" f asNonEmptyStr
                let! dlVer = dfltField "$" "designLanguageVersion" "1.0.0" f asNonEmptyStr
                let! dist = dfltField "$" "chromaticDistribution" ChromaticDistribution.Balanced f decDist
                let! depth = dfltField "$" "tonalDepth" 0.5 f asFloatVal
                let! light = reqField "$" "light" f (decodeSurfaceMap decodeSurfacePalette)
                let! dark = reqField "$" "dark" f (decodeSurfaceMap decodeSurfacePalette)
                let! lightCode = dfltField "$" "lightCodeSyntax" defaultCodeSyntaxLight f decodeCodeSyntax
                let! darkCode = dfltField "$" "darkCodeSyntax" defaultCodeSyntaxDark f decodeCodeSyntax
                let! scale = reqField "$" "scale" f decodeScaleTokens
                let! bfs = dfltField "$" "buttonFontSize" "var(--fuaran-text-base, 14px)" f asNonEmptyStr
                let! frs = dfltField "$" "focusRingStyle" "solid" f asNonEmptyStr
                let! tpy = dfltField "$" "tabPaddingY" "8px" f asNonEmptyStr
                let! tpx = dfltField "$" "tabPaddingX" "24px" f asNonEmptyStr
                let! tih = dfltField "$" "tabIndicatorHeight" "2px" f asNonEmptyStr
                let! bp = dfltField "$" "breakpoints" Fuaran.UI.Defaults.breakpoints f decodeBreakpoints
                let! hovB = reqField "$" "legacyHoverBorders" f (decodeToneMap decodeHex)
                let! actB = reqField "$" "legacyActiveBorders" f (decodeToneMap decodeHex)
                let! seqR = reqField "$" "sequentialRampHex" f (fun p j -> decodeList p decodeHex j)
                let! divR = reqField "$" "divergingRampHex" f (fun p j -> decodeList p decodeHex j)
                let! rLbl = reqField "$" "rampLabelHex" f decodeHex

                let! boxR =
                    dfltField "$" "boxSurfaceRules" [] f (fun p j ->
                        decodeList p DesignLanguageSpec.decodeBoxSurfaceRule j)

                let! appR =
                    dfltField "$" "appearanceRules" [] f (fun p j ->
                        decodeList p DesignLanguageSpec.decodeAutoAppearanceRule j)

                let! dfltApp =
                    dfltField "$" "defaultAppearance" ConcreteAppearance.Plain f (fun p j ->
                        asStr p j
                        |> Result.bind (fun s ->
                            match ConcreteAppearance.tryParse s with
                            | Some a -> Ok a
                            | None ->
                                fail CodecErrorCode.UnknownToken p (sprintf "Unknown ConcreteAppearance '%s'." s)))

                let! ovs =
                    dfltField "$" "componentOverrides" [] f (fun p j ->
                        decodeList p ThemeSpecification.decodeComponentOverride j)

                let! mInvs, dInvs = dfltField "$" "invariants" ([], []) f DesignLanguageSpec.decodeCombinedInvariants

                let fallbackTypoGrammar: TypographyGrammarSpec =
                    { DisplayFontFamily = scale.FontDisplay
                      ReadingFontFamily = scale.FontSans
                      SansFontFamily = scale.FontSans
                      MonoFontFamily = scale.FontMono
                      BaseSizePx = 14.0
                      ScaleRatio = 1.20
                      LineHeightBias = 0.0
                      TrackingBiasEm = 0.0
                      FontScale = scale.FontScale
                      FontWeight = scale.FontWeight
                      LineHeight = scale.LineHeight }

                let fallbackTypo =
                    FontDesigner.derive fallbackTypoGrammar TypographyBrief.empty DensityProfile.Standard 1.0

                let fallbackGeomGrammar: GeometryGrammarSpec =
                    { SpacingCompact = scale.Spacing
                      SpacingStandard = scale.Spacing
                      SpacingSpacious = scale.Spacing
                      Radius = scale.Radius
                      BorderWidth = scale.BorderWidth
                      ButtonSizeCompact =
                        { PadY = scale.ButtonPadY
                          PadX = scale.ButtonPadX
                          FontSize = bfs }
                      ButtonSizeStandard =
                        { PadY = scale.ButtonPadY
                          PadX = scale.ButtonPadX
                          FontSize = bfs }
                      ButtonSizeSpacious =
                        { PadY = scale.ButtonPadY
                          PadX = scale.ButtonPadX
                          FontSize = bfs }
                      FocusRingWidth = scale.FocusRingWidth
                      FocusRingOffset = scale.FocusRingOffset
                      FocusRingStyle = frs
                      BaselineFocusRingColorHex = None
                      TabPaddingY = tpy
                      TabPaddingX = tpx
                      TabIndicatorHeight = tih
                      Breakpoints = bp
                      DefaultSeparation = SeparationStrategy.Borders
                      SecondarySeparationMix = None
                      ReadingMeasureRem = 56.0
                      GutterCompact = "1rem"
                      GutterStandard = "clamp(1rem, 3vw, 2rem)"
                      GutterSpacious = "clamp(1.25rem, 4vw, 2.5rem)"
                      ElevationShadowSm = "0 1px 2px rgba(0, 0, 0, 0.08)"
                      ElevationShadowMd = "0 4px 12px rgba(0, 0, 0, 0.12)" }

                let fallbackSpatial =
                    SpatialDesigner.derive
                        fallbackGeomGrammar
                        DensityProfile.Standard
                        SpatialBrief.empty
                        light.Region.Baselines.SurfaceBg
                        dark.Region.Baselines.SurfaceBg
                        boxR
                        appR

                let! resolvedTypo = dfltField "$" "typography" fallbackTypo f FontDesigner.resolvedOfJson
                let! resolvedSpatial = dfltField "$" "spatial" fallbackSpatial f SpatialDesigner.resolvedOfJson

                return
                    { Meta = meta
                      DesignLanguageId = dlId
                      DesignLanguageVersion = dlVer
                      ChromaticDistribution = dist
                      TonalDepth = depth
                      Light = light
                      Dark = dark
                      LightCodeSyntax = lightCode
                      DarkCodeSyntax = darkCode
                      Scale = scale
                      Typography = resolvedTypo
                      Spatial = resolvedSpatial
                      ButtonFontSize = bfs
                      FocusRingStyle = frs
                      TabPaddingY = tpy
                      TabPaddingX = tpx
                      TabIndicatorHeight = tih
                      Breakpoints = bp
                      LegacyHoverBorders = hovB
                      LegacyActiveBorders = actB
                      SequentialRampHex = seqR
                      DivergingRampHex = divR
                      RampLabelHex = rLbl
                      BoxSurfaceRules = boxR
                      AppearanceRules = appR
                      DefaultAppearance = dfltApp
                      ComponentOverrides = ovs
                      ManifestInvariants = mInvs
                      DesignerInvariants = dInvs }
        }

    /// Decode a `ResolvedTheme` (`*.resolved-theme.json`) under explicit `JsonLimits`.
    let decodeWithLimits (limits: JsonLimits) (json: string) : Result<ResolvedTheme, CodecError> =
        readBounded limits json |> Result.bind ofJson

    /// Decode a `ResolvedTheme` (`*.resolved-theme.json`) under `WIRE_FORMAT §21.1` syntactic limits.
    let decode (json: string) : Result<ResolvedTheme, CodecError> = decodeWithLimits defaultLimits json
