namespace Fuaran.UI.ColourDesigner

#nowarn "3261"

open System
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.ThemeManifest

/// Coarse neutral surface temperature bucket on a `DesignRecipe`.
[<RequireQualifiedAccess>]
type NeutralTemperature =
    | Cool
    | Neutral
    | Warm

/// Conversions and canonical slugs for `NeutralTemperature`.
module NeutralTemperature =

    /// All curated neutral temperature settings in canonical order.
    let all: NeutralTemperature list =
        [ NeutralTemperature.Cool; NeutralTemperature.Neutral; NeutralTemperature.Warm ]

    /// Canonical lowercase JSON/wire slug.
    let slug (t: NeutralTemperature) : string =
        match t with
        | NeutralTemperature.Cool -> "cool"
        | NeutralTemperature.Neutral -> "neutral"
        | NeutralTemperature.Warm -> "warm"

    /// Human-readable label.
    let displayName (t: NeutralTemperature) : string =
        match t with
        | NeutralTemperature.Cool -> "Cool"
        | NeutralTemperature.Neutral -> "Neutral"
        | NeutralTemperature.Warm -> "Warm"

    /// Parse a canonical or case-insensitive slug.
    let tryParse (s: string) : NeutralTemperature option =
        if isNull s then
            None
        else
            match s.Trim().ToLowerInvariant() with
            | "cool" -> Some NeutralTemperature.Cool
            | "neutral" -> Some NeutralTemperature.Neutral
            | "warm" -> Some NeutralTemperature.Warm
            | _ -> None

    /// Convert to the continuous `ChromaticBrief.PaperTemperature` value in `[-1.0, 1.0]`.
    let toPaperTemperature (t: NeutralTemperature) : float =
        match t with
        | NeutralTemperature.Cool -> -0.40
        | NeutralTemperature.Neutral -> 0.0
        | NeutralTemperature.Warm -> 0.40

    /// Classify a continuous `PaperTemperature` scalar into a coarse `NeutralTemperature` bucket.
    let fromPaperTemperature (temp: float) : NeutralTemperature =
        if temp <= -0.15 then NeutralTemperature.Cool
        elif temp >= 0.15 then NeutralTemperature.Warm
        else NeutralTemperature.Neutral

/// Chromatic settings on a versioned `DesignRecipe`.
type RecipeColour =
    { IdentityHue: float
      IdentityChroma: float
      AccentHue: float option
      AccentChroma: float option
      NeutralTemperature: NeutralTemperature
      TonalDepth: float
      ChromaticDistribution: ChromaticDistribution
      TextContrastFloor: float
      LockedAnchors: LockedColourAnchors option }

/// Typographic settings on a versioned `DesignRecipe`, constrained to the curated OFL font catalogue.
type RecipeTypography =
    { DisplayFamily: string
      ReadingFamily: string
      InterfaceFamily: string
      MonoFamily: string
      BaseSizePx: float
      ScaleRatio: float
      LineHeightBias: float
      TrackingBiasEm: float }

/// Spatial density and structural separation settings on a versioned `DesignRecipe`.
type RecipeSpatial =
    { Density: DensityProfile
      Separation: SeparationStrategy
      SecondarySeparationMix: SeparationStrategy option
      CornerRadiusPx: float
      BorderWeightPx: float
      ReadingMeasureRem: float }

/// Compact, Fable-portable, `WIRE_FORMAT §21.1`-bounded v1 authoring recipe lowering deterministically
/// into `ChromaticBrief`, `TypographyBrief`, `SpatialBrief`, `ThemeSpecification`, and `ResolvedTheme`.
type DesignRecipe =
    { SchemaVersion: int
      DesignLanguageId: string
      CompilerVersion: string
      PresetId: string option
      Mode: ThemeMode
      Colour: RecipeColour
      Typography: RecipeTypography
      Spatial: RecipeSpatial
      Overrides: Map<string, string> }

/// Structured refusal classifications returned when decoding, sharing, or compiling an untrusted `DesignRecipe`.
[<RequireQualifiedAccess>]
type RecipeRefusalCode =
    | UnsupportedSchemaVersion
    | PayloadTooLarge
    | DepthLimitExceeded
    | MalformedJson
    | MalformedStudioFragment
    | UnknownPreset
    | UnknownDesignLanguage
    | UnapprovedFontFamily
    | UnsafeStylesheetValue
    | InvalidNumericValue
    | ContrastFloorOutOfRange
    | UnsatisfiableOverride
    | MissingManifestRecipeExtension

/// Diagnostic refusal explaining why an untrusted `DesignRecipe`, `?studio=` URL, or DTCG manifest was rejected.
type RecipeRefusal =
    { Code: RecipeRefusalCode
      Path: string
      Message: string }

/// Helpers for formatting `RecipeRefusal` diagnostics.
module RecipeRefusal =

    /// Stable machine-readable slug for a `RecipeRefusalCode`.
    let codeSlug (code: RecipeRefusalCode) : string =
        match code with
        | RecipeRefusalCode.UnsupportedSchemaVersion -> "unsupported-schema-version"
        | RecipeRefusalCode.PayloadTooLarge -> "payload-too-large"
        | RecipeRefusalCode.DepthLimitExceeded -> "depth-limit-exceeded"
        | RecipeRefusalCode.MalformedJson -> "malformed-json"
        | RecipeRefusalCode.MalformedStudioFragment -> "malformed-studio-fragment"
        | RecipeRefusalCode.UnknownPreset -> "unknown-preset"
        | RecipeRefusalCode.UnknownDesignLanguage -> "unknown-design-language"
        | RecipeRefusalCode.UnapprovedFontFamily -> "unapproved-font-family"
        | RecipeRefusalCode.UnsafeStylesheetValue -> "unsafe-stylesheet-value"
        | RecipeRefusalCode.InvalidNumericValue -> "invalid-numeric-value"
        | RecipeRefusalCode.ContrastFloorOutOfRange -> "contrast-floor-out-of-range"
        | RecipeRefusalCode.UnsatisfiableOverride -> "unsatisfiable-override"
        | RecipeRefusalCode.MissingManifestRecipeExtension -> "missing-manifest-recipe-extension"

    /// Build a `RecipeRefusal`.
    let make (code: RecipeRefusalCode) (path: string) (message: string) : RecipeRefusal =
        { Code = code
          Path = path
          Message = message }

    /// Render a single-line human-readable refusal summary.
    let describe (refusal: RecipeRefusal) : string =
        sprintf "[%s at %s] %s" (codeSlug refusal.Code) refusal.Path refusal.Message

/// Bounded canonical JSON, `?studio=` compact base64url delta fragment, and DTCG `ThemeManifest`
/// `$extensions.fuaran.recipe` codecs and validation/compilation entry points for `DesignRecipe` v1.
module DesignRecipe =

    open JsonCodec

    /// Supported `DesignRecipe` schema version (`1`).
    [<Literal>]
    let SchemaVersion = 1

    /// Current compiler semver stamped on recipes for reproducibility diagnostics.
    [<Literal>]
    let CurrentCompilerVersion = "0.116.0"

    /// `WIRE_FORMAT §21.1` maximum UTF-8 byte length for a `DesignRecipe` JSON document or `?studio=` fragment (`16 KB`).
    [<Literal>]
    let MaxPayloadBytes = 16_384

    /// `WIRE_FORMAT §21.1` maximum JSON nesting depth permitted in untrusted recipes and deltas (`16`).
    [<Literal>]
    let MaxDepth = 16

    /// Maximum UTF-8 byte length accepted for a DTCG `ThemeManifest` JSON wrapper carrying `$extensions.fuaran.recipe` (`128 KB`).
    [<Literal>]
    let MaxManifestBytes = 131_072

    /// Maximum number of sparse token overrides permitted on one `DesignRecipe`.
    [<Literal>]
    let MaxOverrideCount = 64

    /// Query/fragment parameter name (`studio`) for shared `?studio=v1.<preset>.<delta>` URLs.
    [<Literal>]
    let StudioQueryParam = "studio"

    /// Bounded JSON reader limits for `DesignRecipe` and `?studio=` delta payloads (`16 KB`, depth `16`).
    let recipeLimits: JsonLimits =
        { MaxDepth = MaxDepth
          MaxStringLength = MaxPayloadBytes
          MaxArrayLength = 256
          MaxObjectMembers = 256
          MaxDocumentBytes = MaxPayloadBytes }

    /// Bounded JSON reader limits for imported DTCG `ThemeManifest` JSON documents (`128 KB`, depth `16`).
    let manifestLimits: JsonLimits =
        { MaxDepth = MaxDepth
          MaxStringLength = MaxPayloadBytes
          MaxArrayLength = 2048
          MaxObjectMembers = 512
          MaxDocumentBytes = MaxManifestBytes }

    let private failRefusal (code: RecipeRefusalCode) (path: string) (message: string) : Result<'T, RecipeRefusal> =
        Error(RecipeRefusal.make code path message)

    type private RecipeResultBuilder() =
        member _.Bind(m: Result<'T, RecipeRefusal>, f: 'T -> Result<'U, RecipeRefusal>) : Result<'U, RecipeRefusal> =
            Result.bind f m

        member _.Return(x: 'T) : Result<'T, RecipeRefusal> = Ok x

        member _.ReturnFrom(m: Result<'T, RecipeRefusal>) : Result<'T, RecipeRefusal> = m

    let private recipeResult = RecipeResultBuilder()

    let private clamp (lo: float) (hi: float) (v: float) : float = max lo (min hi v)

    let private wrapHue (h: float) : float =
        let m = h % 360.0
        let pos = if m < 0.0 then m + 360.0 else m
        if abs (pos - 360.0) < 1e-9 then 0.0 else pos

    let private isFiniteFloat (x: float) : bool =
        not (Double.IsNaN x || Double.IsInfinity x)

    let private requireFinite (path: string) (name: string) (x: float) : Result<float, RecipeRefusal> =
        if isFiniteFloat x then
            Ok x
        else
            failRefusal RecipeRefusalCode.InvalidNumericValue path (sprintf "Field '%s' must be a finite number." name)

    let private normalizeSpacesLower (s: string) : string =
        let chars = ResizeArray<char>(s.Length)

        for ch in s do
            if not (Char.IsWhiteSpace ch) then
                chars.Add(Char.ToLowerInvariant ch)

        String(chars.ToArray())

    let private hasHostileToken (s: string) : bool =
        if isNull s then
            true
        elif not (EmissionGrammar.isSafeStylesheetValue s) then
            true
        else
            let lower = s.ToLowerInvariant()
            let squashed = normalizeSpacesLower s

            squashed.Contains "url("
            || squashed.Contains "expression("
            || squashed.Contains "javascript:"
            || squashed.Contains "@import"
            || squashed.Contains "behavior:"
            || squashed.Contains "</style"
            || squashed.Contains "<script"
            || lower.Contains "*/"
            || lower.Contains "/*"

    let private validateSafeString
        (path: string)
        (allowEmpty: bool)
        (maxLen: int)
        (s: string)
        : Result<string, RecipeRefusal> =
        if isNull s then
            failRefusal RecipeRefusalCode.MalformedJson path "String value must not be null."
        elif not allowEmpty && s.Trim() = "" then
            failRefusal RecipeRefusalCode.MalformedJson path "Expected a non-empty string."
        elif s.Length > maxLen then
            failRefusal
                RecipeRefusalCode.PayloadTooLarge
                path
                (sprintf "String length %d exceeds cap %d." s.Length maxLen)
        elif hasHostileToken s then
            failRefusal
                RecipeRefusalCode.UnsafeStylesheetValue
                path
                "Value rejected by stylesheet/HTML injection safety policy."
        else
            Ok(s.Trim())

    let private isAsciiIdentChar (allowDot: bool) (c: char) : bool =
        (c >= 'a' && c <= 'z')
        || (c >= 'A' && c <= 'Z')
        || (c >= '0' && c <= '9')
        || c = '-'
        || c = '_'
        || (allowDot && c = '.')

    let private validateSlug (path: string) (label: string) (s: string) : Result<string, RecipeRefusal> =
        validateSafeString path false 96 s
        |> Result.bind (fun trimmed ->
            let mutable valid = true

            for ch in trimmed do
                if not (isAsciiIdentChar false ch) then
                    valid <- false

            if valid then
                Ok(trimmed.ToLowerInvariant())
            else
                failRefusal
                    RecipeRefusalCode.UnsafeStylesheetValue
                    path
                    (sprintf "%s '%s' may contain only ASCII letters, digits, '-' or '_'." label trimmed))

    let private validateApprovedFontFamily (path: string) (family: string) : Result<string, RecipeRefusal> =
        validateSafeString path false 256 family
        |> Result.bind (fun trimmed ->
            let lower = trimmed.ToLowerInvariant()

            let exactMatch =
                FontCatalogue.all
                |> List.tryFind (fun m ->
                    m.FamilyId = lower
                    || m.DisplayName.ToLowerInvariant() = lower
                    || m.CssStack.ToLowerInvariant() = lower)

            match exactMatch with
            | Some m -> Ok m.FamilyId
            | None ->
                failRefusal
                    RecipeRefusalCode.UnapprovedFontFamily
                    path
                    (sprintf
                        "Font family '%s' is not in the approved curated OFL FontCatalogue (%s)."
                        trimmed
                        (String.concat ", " FontCatalogue.allIds)))

    let private validateOverrideKey (path: string) (key: string) : Result<string, RecipeRefusal> =
        validateSafeString path false 128 key
        |> Result.bind (fun trimmed ->
            let mutable valid =
                not (trimmed.StartsWith "." || trimmed.EndsWith "." || trimmed.Contains "..")

            for ch in trimmed do
                if not (isAsciiIdentChar true ch) then
                    valid <- false

            if valid then
                Ok trimmed
            else
                failRefusal
                    RecipeRefusalCode.UnsafeStylesheetValue
                    path
                    (sprintf "Override token key '%s' is not a valid dot-separated token path." trimmed))

    let private validateOverrides
        (path: string)
        (overrides: Map<string, string>)
        : Result<Map<string, string>, RecipeRefusal> =
        if overrides.Count > MaxOverrideCount then
            failRefusal
                RecipeRefusalCode.PayloadTooLarge
                path
                (sprintf "Overrides count %d exceeds maximum %d." overrides.Count MaxOverrideCount)
        else
            let pairs = Map.toArray overrides
            let mutable acc = Map.empty
            let mutable err: RecipeRefusal option = None
            let last = pairs.Length - 1

            for i = 0 to last do
                if err.IsNone then
                    let k, v = pairs[i]
                    let kPath = sprintf "%s.%s" path (if isNull k then "" else k)

                    match validateOverrideKey kPath k, validateSafeString kPath false 512 v with
                    | Error e, _ -> err <- Some e
                    | _, Error e -> err <- Some e
                    | Ok cleanKey, Ok cleanVal -> acc <- Map.add cleanKey cleanVal acc

            match err with
            | Some e -> Error e
            | None -> Ok acc

    let private mapCodecError (err: CodecError) : RecipeRefusal =
        let msg = if isNull err.Message then "" else err.Message
        let lowerMsg = msg.ToLowerInvariant()

        let code =
            match err.Code with
            | CodecErrorCode.LimitExceeded ->
                if lowerMsg.Contains "depth" then
                    RecipeRefusalCode.DepthLimitExceeded
                else
                    RecipeRefusalCode.PayloadTooLarge
            | CodecErrorCode.OutOfRange -> RecipeRefusalCode.InvalidNumericValue
            | CodecErrorCode.UnknownToken
            | CodecErrorCode.MissingField
            | CodecErrorCode.WrongType
            | CodecErrorCode.MalformedJson
            | CodecErrorCode.CycleDetected -> RecipeRefusalCode.MalformedJson

        RecipeRefusal.make code err.Path err.Message

    /// Pure-F# Fable-portable UTF-8 and RFC 4648 §5 unpadded Base64Url helpers.
    module private Base64UrlCodec =

        [<Literal>]
        let private Alphabet =
            "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_"

        let private decodeValue (ch: char) : int =
            if ch >= 'A' && ch <= 'Z' then int ch - int 'A'
            elif ch >= 'a' && ch <= 'z' then 26 + int ch - int 'a'
            elif ch >= '0' && ch <= '9' then 52 + int ch - int '0'
            elif ch = '-' then 62
            elif ch = '_' then 63
            else -1

        let encodeBytes (bytes: byte[]) : string =
            let len = bytes.Length

            if len = 0 then
                ""
            else
                let fullGroups = len / 3
                let rem = len % 3
                let chars = ResizeArray<char>(fullGroups * 4 + (if rem = 0 then 0 else rem + 1))

                for i = 0 to fullGroups - 1 do
                    let idx = i * 3
                    let b0 = int bytes[idx]
                    let b1 = int bytes[idx + 1]
                    let b2 = int bytes[idx + 2]
                    let n = (b0 <<< 16) ||| (b1 <<< 8) ||| b2
                    chars.Add Alphabet[(n >>> 18) &&& 0x3F]
                    chars.Add Alphabet[(n >>> 12) &&& 0x3F]
                    chars.Add Alphabet[(n >>> 6) &&& 0x3F]
                    chars.Add Alphabet[n &&& 0x3F]

                let tailIdx = fullGroups * 3

                if rem = 1 then
                    let b0 = int bytes[tailIdx]
                    chars.Add Alphabet[(b0 >>> 2) &&& 0x3F]
                    chars.Add Alphabet[(b0 <<< 4) &&& 0x30]
                elif rem = 2 then
                    let b0 = int bytes[tailIdx]
                    let b1 = int bytes[tailIdx + 1]
                    chars.Add Alphabet[(b0 >>> 2) &&& 0x3F]
                    chars.Add Alphabet[((b0 <<< 4) &&& 0x30) ||| ((b1 >>> 4) &&& 0x0F)]
                    chars.Add Alphabet[(b1 <<< 2) &&& 0x3C]

                String(chars.ToArray())

        let tryDecodeBytes (encoded: string) : Result<byte[], string> =
            if isNull encoded then
                Error "Encoded base64url payload is null."
            else
                let mutable trimmed = encoded

                if trimmed.EndsWith "==" then
                    trimmed <- trimmed.Substring(0, trimmed.Length - 2)
                elif trimmed.EndsWith "=" then
                    trimmed <- trimmed.Substring(0, trimmed.Length - 1)

                let len = trimmed.Length

                if len = 0 then
                    Ok [||]
                elif len % 4 = 1 then
                    Error "Malformed base64url payload length."
                else
                    let mutable bad = false
                    let vals = Array.zeroCreate<int> len

                    for i = 0 to len - 1 do
                        let v = decodeValue trimmed[i]

                        if v < 0 then bad <- true else vals[i] <- v

                    if bad then
                        Error "Malformed character in base64url payload."
                    else
                        let fullQuads = len / 4
                        let rem = len % 4
                        let outLen = fullQuads * 3 + (if rem = 0 then 0 else rem - 1)
                        let out = Array.zeroCreate<byte> outLen
                        let mutable oi = 0

                        for i = 0 to fullQuads - 1 do
                            let vi = i * 4

                            let n =
                                (vals[vi] <<< 18)
                                ||| (vals[vi + 1] <<< 12)
                                ||| (vals[vi + 2] <<< 6)
                                ||| vals[vi + 3]

                            out[oi] <- byte ((n >>> 16) &&& 0xFF)
                            out[oi + 1] <- byte ((n >>> 8) &&& 0xFF)
                            out[oi + 2] <- byte (n &&& 0xFF)
                            oi <- oi + 3

                        let tailVi = fullQuads * 4

                        if rem = 2 then
                            out[oi] <- byte (((vals[tailVi] <<< 2) &&& 0xFC) ||| ((vals[tailVi + 1] >>> 4) &&& 0x03))
                        elif rem = 3 then
                            out[oi] <- byte (((vals[tailVi] <<< 2) &&& 0xFC) ||| ((vals[tailVi + 1] >>> 4) &&& 0x03))

                            out[oi + 1] <-
                                byte (((vals[tailVi + 1] <<< 4) &&& 0xF0) ||| ((vals[tailVi + 2] >>> 2) &&& 0x0F))

                        Ok out

        let encodeUtf8 (text: string) : string = text |> Hash.utf8Bytes |> encodeBytes

        let tryDecodeUtf8 (encoded: string) : Result<string, string> =
            tryDecodeBytes encoded
            |> Result.bind (fun bytes ->
                let chars = ResizeArray<char>(bytes.Length)
                let len = bytes.Length
                let mutable i = 0
                let mutable err: string option = None

                let isCont (b: int) = (b &&& 0xC0) = 0x80

                while i < len && err.IsNone do
                    let b0 = int bytes[i]

                    if b0 <= 0x7F then
                        chars.Add(char b0)
                        i <- i + 1
                    elif b0 >= 0xC2 && b0 <= 0xDF then
                        if i + 1 >= len then
                            err <- Some "Truncated 2-byte UTF-8 sequence."
                        else
                            let b1 = int bytes[i + 1]

                            if not (isCont b1) then
                                err <- Some "Invalid 2-byte UTF-8 continuation byte."
                            else
                                let cp = ((b0 &&& 0x1F) <<< 6) ||| (b1 &&& 0x3F)
                                chars.Add(char cp)
                                i <- i + 2
                    elif b0 >= 0xE0 && b0 <= 0xEF then
                        if i + 2 >= len then
                            err <- Some "Truncated 3-byte UTF-8 sequence."
                        else
                            let b1 = int bytes[i + 1]
                            let b2 = int bytes[i + 2]

                            if not (isCont b1 && isCont b2) then
                                err <- Some "Invalid 3-byte UTF-8 continuation byte."
                            else
                                let cp = ((b0 &&& 0x0F) <<< 12) ||| ((b1 &&& 0x3F) <<< 6) ||| (b2 &&& 0x3F)

                                if cp < 0x800 || (cp >= 0xD800 && cp <= 0xDFFF) then
                                    err <- Some "Overlong or surrogate UTF-8 code point."
                                else
                                    chars.Add(char cp)
                                    i <- i + 3
                    elif b0 >= 0xF0 && b0 <= 0xF4 then
                        if i + 3 >= len then
                            err <- Some "Truncated 4-byte UTF-8 sequence."
                        else
                            let b1 = int bytes[i + 1]
                            let b2 = int bytes[i + 2]
                            let b3 = int bytes[i + 3]

                            if not (isCont b1 && isCont b2 && isCont b3) then
                                err <- Some "Invalid 4-byte UTF-8 continuation byte."
                            else
                                let cp =
                                    ((b0 &&& 0x07) <<< 18)
                                    ||| ((b1 &&& 0x3F) <<< 12)
                                    ||| ((b2 &&& 0x3F) <<< 6)
                                    ||| (b3 &&& 0x3F)

                                if cp < 0x10000 || cp > 0x10FFFF then
                                    err <- Some "Out-of-range UTF-8 code point."
                                else
                                    let cp' = cp - 0x10000
                                    chars.Add(char (0xD800 + (cp' >>> 10)))
                                    chars.Add(char (0xDC00 + (cp' &&& 0x3FF)))
                                    i <- i + 4
                    else
                        err <- Some "Invalid UTF-8 lead byte."

                match err with
                | Some msg -> Error msg
                | None -> Ok(String(chars.ToArray())))

    let private optHexField (name: string) (v: string option) : (string * JVal) option =
        v |> Option.map (fun h -> name, JStr h)

    let private encodeToneAnchorJson (ta: LockedToneAnchor) : JVal =
        JObj(
            [ optHexField "borderHex" ta.BorderHex
              optHexField "fgHex" ta.FgHex
              optHexField "onSolidHex" ta.OnSolidHex
              optHexField "solidBgHex" ta.SolidBgHex
              optHexField "subtleBgHex" ta.SubtleBgHex ]
            |> List.choose id
        )

    let private encodeLockedAnchorsJson (la: LockedColourAnchors) : JVal =
        let tonePairs =
            ToneMap.allTones
            |> List.choose (fun t ->
                match Map.tryFind t la.ToneAnchors with
                | Some a when a <> ChromaticBrief.emptyLockedToneAnchor ->
                    Some(ToneMap.toneSlug t, encodeToneAnchorJson a)
                | _ -> None)

        JObj(
            [ optHexField "accentFgHex" la.AccentFgHex
              optHexField "accentGraphicalHex" la.AccentGraphicalHex
              optHexField "borderRuleHex" la.BorderRuleHex
              optHexField "paperHex" la.PaperHex
              optHexField "primaryInkHex" la.PrimaryInkHex
              optHexField "secondaryInkHex" la.SecondaryInkHex
              optHexField "secondarySurfaceHex" la.SecondarySurfaceHex
              optHexField "structuralChromeHex" la.StructuralChromeHex
              (if tonePairs.IsEmpty then
                   None
               else
                   Some("toneAnchors", JObj tonePairs)) ]
            |> List.choose id
        )

    let private asObjRef (path: string) (v: JVal) : Result<(string * JVal) list, RecipeRefusal> =
        asObj path v |> Result.mapError mapCodecError

    let private asNonEmptyStrRef (path: string) (v: JVal) : Result<string, RecipeRefusal> =
        asNonEmptyStr path v |> Result.mapError mapCodecError

    let private asFloatRef (path: string) (v: JVal) : Result<float, RecipeRefusal> =
        asFloatVal path v |> Result.mapError mapCodecError

    let private reqFieldRef
        (path: string)
        (name: string)
        (fields: (string * JVal) list)
        (decoder: string -> JVal -> Result<'T, CodecError>)
        : Result<'T, RecipeRefusal> =
        reqField path name fields decoder |> Result.mapError mapCodecError

    let private optFieldRef
        (path: string)
        (name: string)
        (fields: (string * JVal) list)
        (decoder: string -> JVal -> Result<'T, CodecError>)
        : Result<'T option, RecipeRefusal> =
        optField path name fields decoder |> Result.mapError mapCodecError

    let private decodeOptNormalizedHex
        (path: string)
        (name: string)
        (fields: (string * JVal) list)
        : Result<string option, RecipeRefusal> =
        let childPath = path + "." + name

        match tryField name fields with
        | None -> Ok None
        | Some v ->
            recipeResult {
                let! raw = asNonEmptyStrRef childPath v
                let! clean = validateSafeString childPath false 32 raw

                match ChromaticBrief.tryNormalizeHex clean with
                | Some norm -> return Some norm
                | None ->
                    return!
                        failRefusal
                            RecipeRefusalCode.UnsafeStylesheetValue
                            childPath
                            (sprintf "Locked anchor hex '%s' is not a valid #rrggbb colour." clean)
            }

    let private validateOptHex (path: string) (optHex: string option) : Result<string option, RecipeRefusal> =
        match optHex with
        | None -> Ok None
        | Some s ->
            recipeResult {
                let! clean = validateSafeString path false 32 s

                match ChromaticBrief.tryNormalizeHex clean with
                | Some h -> return Some h
                | None ->
                    return!
                        failRefusal
                            RecipeRefusalCode.UnsafeStylesheetValue
                            path
                            (sprintf "Invalid hex colour '%s'." clean)
            }

    let private validateLockedToneAnchor
        (path: string)
        (ta: LockedToneAnchor)
        : Result<LockedToneAnchor, RecipeRefusal> =
        recipeResult {
            let! subBg = validateOptHex (path + ".subtleBgHex") ta.SubtleBgHex
            let! fg = validateOptHex (path + ".fgHex") ta.FgHex
            let! border = validateOptHex (path + ".borderHex") ta.BorderHex
            let! solid = validateOptHex (path + ".solidBgHex") ta.SolidBgHex
            let! onSolid = validateOptHex (path + ".onSolidHex") ta.OnSolidHex

            return
                { SubtleBgHex = subBg
                  FgHex = fg
                  BorderHex = border
                  SolidBgHex = solid
                  OnSolidHex = onSolid }
        }

    let private validateToneAnchorMap
        (path: string)
        (anchors: Map<ToneVariant, LockedToneAnchor>)
        : Result<Map<ToneVariant, LockedToneAnchor>, RecipeRefusal> =
        let pairs = Map.toArray anchors
        let mutable acc = Map.empty
        let mutable err: RecipeRefusal option = None
        let last = pairs.Length - 1

        for i = 0 to last do
            if err.IsNone then
                let tone, anchor = pairs[i]
                let tPath = path + "." + ToneMap.toneSlug tone

                match validateLockedToneAnchor tPath anchor with
                | Ok validA -> acc <- Map.add tone validA acc
                | Error e -> err <- Some e

        match err with
        | Some e -> Error e
        | None -> Ok acc

    let private validateLockedAnchors
        (path: string)
        (la: LockedColourAnchors)
        : Result<LockedColourAnchors, RecipeRefusal> =
        recipeResult {
            let! paper = validateOptHex (path + ".paperHex") la.PaperHex
            let! pInk = validateOptHex (path + ".primaryInkHex") la.PrimaryInkHex
            let! sSurf = validateOptHex (path + ".secondarySurfaceHex") la.SecondarySurfaceHex
            let! sInk = validateOptHex (path + ".secondaryInkHex") la.SecondaryInkHex
            let! chrome = validateOptHex (path + ".structuralChromeHex") la.StructuralChromeHex
            let! rule = validateOptHex (path + ".borderRuleHex") la.BorderRuleHex
            let! accG = validateOptHex (path + ".accentGraphicalHex") la.AccentGraphicalHex
            let! accFg = validateOptHex (path + ".accentFgHex") la.AccentFgHex

            let! toneAnchors = validateToneAnchorMap (path + ".toneAnchors") la.ToneAnchors

            return
                { PaperHex = paper
                  PrimaryInkHex = pInk
                  SecondarySurfaceHex = sSurf
                  SecondaryInkHex = sInk
                  StructuralChromeHex = chrome
                  BorderRuleHex = rule
                  AccentGraphicalHex = accG
                  AccentFgHex = accFg
                  ToneAnchors = toneAnchors }
        }

    let private decodeLockedToneAnchorJson (path: string) (v: JVal) : Result<LockedToneAnchor, RecipeRefusal> =
        recipeResult {
            let! f = asObjRef path v
            let! subBg = decodeOptNormalizedHex path "subtleBgHex" f
            let! fg = decodeOptNormalizedHex path "fgHex" f
            let! border = decodeOptNormalizedHex path "borderHex" f
            let! solid = decodeOptNormalizedHex path "solidBgHex" f
            let! onSolid = decodeOptNormalizedHex path "onSolidHex" f

            return
                { SubtleBgHex = subBg
                  FgHex = fg
                  BorderHex = border
                  SolidBgHex = solid
                  OnSolidHex = onSolid }
        }

    let private decodeToneAnchorMap
        (path: string)
        (taVal: JVal)
        : Result<Map<ToneVariant, LockedToneAnchor>, RecipeRefusal> =
        match asObjRef path taVal with
        | Error e -> Error e
        | Ok tf ->
            let arr = tf |> List.toArray
            let mutable acc = Map.empty
            let mutable err: RecipeRefusal option = None
            let last = arr.Length - 1

            for i = 0 to last do
                if err.IsNone then
                    let k, child = arr[i]
                    let cPath = path + "." + k

                    match ToneMap.tryParseTone k with
                    | None ->
                        err <-
                            Some(
                                RecipeRefusal.make
                                    RecipeRefusalCode.MalformedJson
                                    cPath
                                    (sprintf "Unknown ToneVariant '%s'." k)
                            )
                    | Some tone ->
                        match decodeLockedToneAnchorJson cPath child with
                        | Ok anchor -> acc <- Map.add tone anchor acc
                        | Error e -> err <- Some e

            match err with
            | Some e -> Error e
            | None -> Ok acc

    let private decodeLockedAnchorsJson (path: string) (v: JVal) : Result<LockedColourAnchors, RecipeRefusal> =
        recipeResult {
            let! f = asObjRef path v
            let! paper = decodeOptNormalizedHex path "paperHex" f
            let! pInk = decodeOptNormalizedHex path "primaryInkHex" f
            let! sSurf = decodeOptNormalizedHex path "secondarySurfaceHex" f
            let! sInk = decodeOptNormalizedHex path "secondaryInkHex" f
            let! chrome = decodeOptNormalizedHex path "structuralChromeHex" f
            let! rule = decodeOptNormalizedHex path "borderRuleHex" f
            let! accG = decodeOptNormalizedHex path "accentGraphicalHex" f
            let! accFg = decodeOptNormalizedHex path "accentFgHex" f

            let! toneAnchors =
                match tryField "toneAnchors" f with
                | None -> Ok Map.empty
                | Some taVal -> decodeToneAnchorMap (path + ".toneAnchors") taVal

            return
                { PaperHex = paper
                  PrimaryInkHex = pInk
                  SecondarySurfaceHex = sSurf
                  SecondaryInkHex = sInk
                  StructuralChromeHex = chrome
                  BorderRuleHex = rule
                  AccentGraphicalHex = accG
                  AccentFgHex = accFg
                  ToneAnchors = toneAnchors }
        }

    /// Validate and clamp numeric inputs, verify `FontCatalogue` allowlist membership, validate hex anchors,
    /// and check every string slot against `EmissionGrammar.isSafeStylesheetValue` and HTML/CSS injection guards.
    let validate (recipe: DesignRecipe) : Result<DesignRecipe, RecipeRefusal> =
        recipeResult {
            let! () =
                if recipe.SchemaVersion <> SchemaVersion then
                    failRefusal
                        RecipeRefusalCode.UnsupportedSchemaVersion
                        "$.schemaVersion"
                        (sprintf
                            "Unsupported DesignRecipe schemaVersion %d (expected %d)."
                            recipe.SchemaVersion
                            SchemaVersion)
                else
                    Ok()

            let! cleanLangId = validateSlug "$.designLanguageId" "designLanguageId" recipe.DesignLanguageId
            let! cleanVer = validateSafeString "$.compilerVersion" false 64 recipe.CompilerVersion

            let! cleanPreset =
                match recipe.PresetId with
                | None -> Ok None
                | Some p -> validateSlug "$.presetId" "presetId" p |> Result.map Some

            let! idHue = requireFinite "$.colour.identityHue" "identityHue" recipe.Colour.IdentityHue
            let! idChroma = requireFinite "$.colour.identityChroma" "identityChroma" recipe.Colour.IdentityChroma

            let! accHueOpt =
                match recipe.Colour.AccentHue with
                | None -> Ok None
                | Some h -> requireFinite "$.colour.accentHue" "accentHue" h |> Result.map Some

            let! accChromaOpt =
                match recipe.Colour.AccentChroma with
                | None -> Ok None
                | Some c -> requireFinite "$.colour.accentChroma" "accentChroma" c |> Result.map Some

            let! tonalDepth = requireFinite "$.colour.tonalDepth" "tonalDepth" recipe.Colour.TonalDepth

            let! contrastFloor =
                requireFinite "$.colour.textContrastFloor" "textContrastFloor" recipe.Colour.TextContrastFloor

            let! () =
                if contrastFloor > 21.0 then
                    failRefusal
                        RecipeRefusalCode.ContrastFloorOutOfRange
                        "$.colour.textContrastFloor"
                        (sprintf "Requested textContrastFloor %.2f exceeds WCAG physical maximum 21.0." contrastFloor)
                else
                    Ok()

            let! cleanAnchors =
                match recipe.Colour.LockedAnchors with
                | None -> Ok None
                | Some la -> validateLockedAnchors "$.colour.lockedAnchors" la |> Result.map Some

            let! dispFam = validateApprovedFontFamily "$.typography.displayFamily" recipe.Typography.DisplayFamily
            let! readFam = validateApprovedFontFamily "$.typography.readingFamily" recipe.Typography.ReadingFamily
            let! uiFam = validateApprovedFontFamily "$.typography.interfaceFamily" recipe.Typography.InterfaceFamily
            let! monoFam = validateApprovedFontFamily "$.typography.monoFamily" recipe.Typography.MonoFamily
            let! basePx = requireFinite "$.typography.baseSizePx" "baseSizePx" recipe.Typography.BaseSizePx
            let! scaleRatio = requireFinite "$.typography.scaleRatio" "scaleRatio" recipe.Typography.ScaleRatio
            let! lhBias = requireFinite "$.typography.lineHeightBias" "lineHeightBias" recipe.Typography.LineHeightBias
            let! trBias = requireFinite "$.typography.trackingBiasEm" "trackingBiasEm" recipe.Typography.TrackingBiasEm
            let! radiusPx = requireFinite "$.spatial.cornerRadiusPx" "cornerRadiusPx" recipe.Spatial.CornerRadiusPx
            let! borderPx = requireFinite "$.spatial.borderWeightPx" "borderWeightPx" recipe.Spatial.BorderWeightPx

            let! measureRem =
                requireFinite "$.spatial.readingMeasureRem" "readingMeasureRem" recipe.Spatial.ReadingMeasureRem

            let! cleanOverrides = validateOverrides "$.overrides" recipe.Overrides

            return
                { SchemaVersion = SchemaVersion
                  DesignLanguageId = cleanLangId
                  CompilerVersion = cleanVer
                  PresetId = cleanPreset
                  Mode = recipe.Mode
                  Colour =
                    { IdentityHue = wrapHue idHue
                      IdentityChroma = clamp 0.0 0.25 idChroma
                      AccentHue = accHueOpt |> Option.map wrapHue
                      AccentChroma = accChromaOpt |> Option.map (clamp 0.0 0.25)
                      NeutralTemperature = recipe.Colour.NeutralTemperature
                      TonalDepth = clamp 0.0 1.0 tonalDepth
                      ChromaticDistribution = recipe.Colour.ChromaticDistribution
                      TextContrastFloor = max 4.5 contrastFloor
                      LockedAnchors = cleanAnchors }
                  Typography =
                    { DisplayFamily = dispFam
                      ReadingFamily = readFam
                      InterfaceFamily = uiFam
                      MonoFamily = monoFam
                      BaseSizePx = clamp 13.0 20.0 basePx
                      ScaleRatio = clamp 1.125 1.333 scaleRatio
                      LineHeightBias = clamp -0.10 0.15 lhBias
                      TrackingBiasEm = clamp -0.02 0.04 trBias }
                  Spatial =
                    { Density = recipe.Spatial.Density
                      Separation = recipe.Spatial.Separation
                      SecondarySeparationMix =
                        match recipe.Spatial.SecondarySeparationMix with
                        | Some s when s <> recipe.Spatial.Separation -> Some s
                        | _ -> None
                      CornerRadiusPx = clamp 0.0 16.0 radiusPx
                      BorderWeightPx = clamp 1.0 2.0 borderPx
                      ReadingMeasureRem = clamp 42.0 68.0 measureRem }
                  Overrides = cleanOverrides }
        }

    /// Build the canonical `JVal` AST for a `DesignRecipe`.
    let toJson (recipe: DesignRecipe) : JVal =
        let colourJson =
            JObj(
                [ recipe.Colour.AccentChroma |> Option.map (fun c -> "accentChroma", JFloat c)
                  recipe.Colour.AccentHue |> Option.map (fun h -> "accentHue", JFloat h)
                  Some(
                      "chromaticDistribution",
                      JStr(ChromaticDistribution.toString recipe.Colour.ChromaticDistribution)
                  )
                  Some("identityChroma", JFloat recipe.Colour.IdentityChroma)
                  Some("identityHue", JFloat recipe.Colour.IdentityHue)
                  recipe.Colour.LockedAnchors
                  |> Option.map (fun la -> "lockedAnchors", encodeLockedAnchorsJson la)
                  Some("neutralTemperature", JStr(NeutralTemperature.slug recipe.Colour.NeutralTemperature))
                  Some("textContrastFloor", JFloat recipe.Colour.TextContrastFloor)
                  Some("tonalDepth", JFloat recipe.Colour.TonalDepth) ]
                |> List.choose id
            )

        let typographyJson =
            JObj
                [ "baseSizePx", JFloat recipe.Typography.BaseSizePx
                  "displayFamily", JStr recipe.Typography.DisplayFamily
                  "interfaceFamily", JStr recipe.Typography.InterfaceFamily
                  "lineHeightBias", JFloat recipe.Typography.LineHeightBias
                  "monoFamily", JStr recipe.Typography.MonoFamily
                  "readingFamily", JStr recipe.Typography.ReadingFamily
                  "scaleRatio", JFloat recipe.Typography.ScaleRatio
                  "trackingBiasEm", JFloat recipe.Typography.TrackingBiasEm ]

        let spatialJson =
            JObj(
                [ Some("borderWeightPx", JFloat recipe.Spatial.BorderWeightPx)
                  Some("cornerRadiusPx", JFloat recipe.Spatial.CornerRadiusPx)
                  Some("density", JStr(DensityProfile.toString recipe.Spatial.Density))
                  Some("readingMeasureRem", JFloat recipe.Spatial.ReadingMeasureRem)
                  recipe.Spatial.SecondarySeparationMix
                  |> Option.map (fun s -> "secondarySeparationMix", JStr(SeparationStrategy.toString s))
                  Some("separation", JStr(SeparationStrategy.toString recipe.Spatial.Separation)) ]
                |> List.choose id
            )

        let overridesJson =
            JObj(
                recipe.Overrides
                |> Map.toList
                |> List.sortBy fst
                |> List.map (fun (k, v) -> k, JStr v)
            )

        JObj(
            [ Some("colour", colourJson)
              Some("compilerVersion", JStr recipe.CompilerVersion)
              Some("designLanguageId", JStr recipe.DesignLanguageId)
              Some("mode", JStr(ThemeMode.slug recipe.Mode))
              Some("overrides", overridesJson)
              recipe.PresetId |> Option.map (fun p -> "presetId", JStr p)
              Some("schemaVersion", JInt recipe.SchemaVersion)
              Some("spatial", spatialJson)
              Some("typography", typographyJson) ]
            |> List.choose id
        )

    /// Render a `DesignRecipe` as cross-host canonical JSON (validating first; refuses unsafe values without throwing).
    let tryEncode (recipe: DesignRecipe) : Result<string, RecipeRefusal> =
        validate recipe
        |> Result.bind (fun validated ->
            let json = validated |> toJson |> writeCanonical

            if Hash.utf8ByteCount json > MaxPayloadBytes then
                failRefusal
                    RecipeRefusalCode.PayloadTooLarge
                    "$"
                    (sprintf "Canonical DesignRecipe JSON exceeds %d UTF-8 bytes." MaxPayloadBytes)
            else
                Ok json)

    /// Render a validated `DesignRecipe` as canonical JSON.
    let encode (recipe: DesignRecipe) : string = recipe |> toJson |> writeCanonical

    let private parseEnumOrFail
        (path: string)
        (label: string)
        (parser: string -> 'T option)
        (v: JVal)
        : Result<'T, RecipeRefusal> =
        match asNonEmptyStr path v with
        | Error e -> Error(mapCodecError e)
        | Ok raw ->
            match parser raw with
            | Some x -> Ok x
            | None -> failRefusal RecipeRefusalCode.MalformedJson path (sprintf "Unknown %s '%s'." label raw)

    let private decodeOverridesMap (path: string) (v: JVal) : Result<Map<string, string>, RecipeRefusal> =
        match asObjRef path v with
        | Error e -> Error e
        | Ok ovFields ->
            let mutable acc = Map.empty
            let mutable err: RecipeRefusal option = None

            for k, kv in ovFields do
                if err.IsNone then
                    match asNonEmptyStrRef (path + "." + k) kv with
                    | Ok s -> acc <- Map.add k s acc
                    | Error e -> err <- Some e

            match err with
            | Some e -> Error e
            | None -> Ok acc

    /// Decode and validate a `DesignRecipe` from a parsed `JVal` AST.
    let decodeJson (path: string) (v: JVal) : Result<DesignRecipe, RecipeRefusal> =
        recipeResult {
            let! fields = asObjRef path v
            let! schemaVersion = reqFieldRef path "schemaVersion" fields asIntVal

            let! () =
                if schemaVersion <> SchemaVersion then
                    failRefusal
                        RecipeRefusalCode.UnsupportedSchemaVersion
                        (path + ".schemaVersion")
                        (sprintf "Unsupported DesignRecipe schemaVersion %d (expected %d)." schemaVersion SchemaVersion)
                else
                    Ok()

            let! langId = reqFieldRef path "designLanguageId" fields asNonEmptyStr
            let! compilerVer = reqFieldRef path "compilerVersion" fields asNonEmptyStr
            let! presetId = optFieldRef path "presetId" fields asNonEmptyStr
            let! modeRaw = reqFieldRef path "mode" fields asNonEmptyStr

            let! mode =
                match ThemeMode.tryParse modeRaw with
                | Some m -> Ok m
                | None ->
                    failRefusal
                        RecipeRefusalCode.MalformedJson
                        (path + ".mode")
                        (sprintf "Unknown ThemeMode '%s'." modeRaw)

            let cPath = path + ".colour"
            let! cf = reqFieldRef path "colour" fields asObj
            let! idHue = reqFieldRef cPath "identityHue" cf asFloatVal
            let! idChroma = reqFieldRef cPath "identityChroma" cf asFloatVal
            let! accHue = optFieldRef cPath "accentHue" cf asFloatVal
            let! accChroma = optFieldRef cPath "accentChroma" cf asFloatVal
            let! tempJ = reqFieldRef cPath "neutralTemperature" cf (fun _ j -> Ok j)

            let! neutTemp =
                parseEnumOrFail (cPath + ".neutralTemperature") "NeutralTemperature" NeutralTemperature.tryParse tempJ

            let! tonalDepth = reqFieldRef cPath "tonalDepth" cf asFloatVal
            let! distJ = reqFieldRef cPath "chromaticDistribution" cf (fun _ j -> Ok j)

            let! distro =
                parseEnumOrFail
                    (cPath + ".chromaticDistribution")
                    "ChromaticDistribution"
                    ChromaticDistribution.tryParse
                    distJ

            let! contrastFloor = reqFieldRef cPath "textContrastFloor" cf asFloatVal

            let! anchors =
                match tryField "lockedAnchors" cf with
                | None -> Ok None
                | Some laJ -> decodeLockedAnchorsJson (cPath + ".lockedAnchors") laJ |> Result.map Some

            let tPath = path + ".typography"
            let! tf = reqFieldRef path "typography" fields asObj
            let! disp = reqFieldRef tPath "displayFamily" tf asNonEmptyStr
            let! readF = reqFieldRef tPath "readingFamily" tf asNonEmptyStr
            let! uiF = reqFieldRef tPath "interfaceFamily" tf asNonEmptyStr
            let! mono = reqFieldRef tPath "monoFamily" tf asNonEmptyStr
            let! basePx = reqFieldRef tPath "baseSizePx" tf asFloatVal
            let! scaleRatio = reqFieldRef tPath "scaleRatio" tf asFloatVal
            let! lhBias = reqFieldRef tPath "lineHeightBias" tf asFloatVal
            let! trBias = reqFieldRef tPath "trackingBiasEm" tf asFloatVal

            let sPath = path + ".spatial"
            let! sf = reqFieldRef path "spatial" fields asObj
            let! densJ = reqFieldRef sPath "density" sf (fun _ j -> Ok j)
            let! density = parseEnumOrFail (sPath + ".density") "DensityProfile" DensityProfile.tryParse densJ
            let! sepJ = reqFieldRef sPath "separation" sf (fun _ j -> Ok j)
            let! sep = parseEnumOrFail (sPath + ".separation") "SeparationStrategy" SeparationStrategy.tryParse sepJ

            let! mix =
                match tryField "secondarySeparationMix" sf with
                | None -> Ok None
                | Some mj ->
                    parseEnumOrFail
                        (sPath + ".secondarySeparationMix")
                        "SeparationStrategy"
                        SeparationStrategy.tryParse
                        mj
                    |> Result.map Some

            let! radiusPx = reqFieldRef sPath "cornerRadiusPx" sf asFloatVal
            let! borderPx = reqFieldRef sPath "borderWeightPx" sf asFloatVal
            let! measureRem = reqFieldRef sPath "readingMeasureRem" sf asFloatVal

            let! ovMap =
                match tryField "overrides" fields with
                | None -> Ok Map.empty
                | Some ovVal -> decodeOverridesMap (path + ".overrides") ovVal

            return!
                validate
                    { SchemaVersion = schemaVersion
                      DesignLanguageId = langId
                      CompilerVersion = compilerVer
                      PresetId = presetId
                      Mode = mode
                      Colour =
                        { IdentityHue = idHue
                          IdentityChroma = idChroma
                          AccentHue = accHue
                          AccentChroma = accChroma
                          NeutralTemperature = neutTemp
                          TonalDepth = tonalDepth
                          ChromaticDistribution = distro
                          TextContrastFloor = contrastFloor
                          LockedAnchors = anchors }
                      Typography =
                        { DisplayFamily = disp
                          ReadingFamily = readF
                          InterfaceFamily = uiF
                          MonoFamily = mono
                          BaseSizePx = basePx
                          ScaleRatio = scaleRatio
                          LineHeightBias = lhBias
                          TrackingBiasEm = trBias }
                      Spatial =
                        { Density = density
                          Separation = sep
                          SecondarySeparationMix = mix
                          CornerRadiusPx = radiusPx
                          BorderWeightPx = borderPx
                          ReadingMeasureRem = measureRem }
                      Overrides = ovMap }
        }

    /// Decode and validate a `DesignRecipe` from canonical or untrusted JSON (`<= 16 KB`, depth `<= 16`).
    let decode (json: string) : Result<DesignRecipe, RecipeRefusal> =
        if isNull json then
            failRefusal RecipeRefusalCode.MalformedJson "$" "DesignRecipe JSON input is null."
        elif Hash.utf8ByteCount json > MaxPayloadBytes then
            failRefusal
                RecipeRefusalCode.PayloadTooLarge
                "$"
                (sprintf
                    "DesignRecipe JSON of %d UTF-8 bytes exceeds MaxPayloadBytes = %d."
                    (Hash.utf8ByteCount json)
                    MaxPayloadBytes)
        else
            match readBounded recipeLimits json with
            | Error ce -> Error(mapCodecError ce)
            | Ok root -> decodeJson "$" root

    let private sameFloat (a: float) (b: float) : bool = abs (a - b) <= 1e-9

    let private sameFloatOpt (a: float option) (b: float option) : bool =
        match a, b with
        | None, None -> true
        | Some x, Some y -> sameFloat x y
        | _ -> false

    let private buildDeltaJson (baseRecipe: DesignRecipe) (target: DesignRecipe) : JVal =
        let clearKeys = ResizeArray<string>()
        let cFields = ResizeArray<string * JVal>()

        if not (sameFloat target.Colour.IdentityHue baseRecipe.Colour.IdentityHue) then
            cFields.Add("identityHue", JFloat target.Colour.IdentityHue)

        if not (sameFloat target.Colour.IdentityChroma baseRecipe.Colour.IdentityChroma) then
            cFields.Add("identityChroma", JFloat target.Colour.IdentityChroma)

        if not (sameFloatOpt target.Colour.AccentHue baseRecipe.Colour.AccentHue) then
            match target.Colour.AccentHue with
            | Some h -> cFields.Add("accentHue", JFloat h)
            | None -> clearKeys.Add "colour.accentHue"

        if not (sameFloatOpt target.Colour.AccentChroma baseRecipe.Colour.AccentChroma) then
            match target.Colour.AccentChroma with
            | Some c -> cFields.Add("accentChroma", JFloat c)
            | None -> clearKeys.Add "colour.accentChroma"

        if target.Colour.NeutralTemperature <> baseRecipe.Colour.NeutralTemperature then
            cFields.Add("neutralTemperature", JStr(NeutralTemperature.slug target.Colour.NeutralTemperature))

        if not (sameFloat target.Colour.TonalDepth baseRecipe.Colour.TonalDepth) then
            cFields.Add("tonalDepth", JFloat target.Colour.TonalDepth)

        if target.Colour.ChromaticDistribution <> baseRecipe.Colour.ChromaticDistribution then
            cFields.Add(
                "chromaticDistribution",
                JStr(ChromaticDistribution.toString target.Colour.ChromaticDistribution)
            )

        if not (sameFloat target.Colour.TextContrastFloor baseRecipe.Colour.TextContrastFloor) then
            cFields.Add("textContrastFloor", JFloat target.Colour.TextContrastFloor)

        if target.Colour.LockedAnchors <> baseRecipe.Colour.LockedAnchors then
            match target.Colour.LockedAnchors with
            | Some la -> cFields.Add("lockedAnchors", encodeLockedAnchorsJson la)
            | None -> clearKeys.Add "colour.lockedAnchors"

        let tFields = ResizeArray<string * JVal>()

        if target.Typography.DisplayFamily <> baseRecipe.Typography.DisplayFamily then
            tFields.Add("displayFamily", JStr target.Typography.DisplayFamily)

        if target.Typography.ReadingFamily <> baseRecipe.Typography.ReadingFamily then
            tFields.Add("readingFamily", JStr target.Typography.ReadingFamily)

        if target.Typography.InterfaceFamily <> baseRecipe.Typography.InterfaceFamily then
            tFields.Add("interfaceFamily", JStr target.Typography.InterfaceFamily)

        if target.Typography.MonoFamily <> baseRecipe.Typography.MonoFamily then
            tFields.Add("monoFamily", JStr target.Typography.MonoFamily)

        if not (sameFloat target.Typography.BaseSizePx baseRecipe.Typography.BaseSizePx) then
            tFields.Add("baseSizePx", JFloat target.Typography.BaseSizePx)

        if not (sameFloat target.Typography.ScaleRatio baseRecipe.Typography.ScaleRatio) then
            tFields.Add("scaleRatio", JFloat target.Typography.ScaleRatio)

        if not (sameFloat target.Typography.LineHeightBias baseRecipe.Typography.LineHeightBias) then
            tFields.Add("lineHeightBias", JFloat target.Typography.LineHeightBias)

        if not (sameFloat target.Typography.TrackingBiasEm baseRecipe.Typography.TrackingBiasEm) then
            tFields.Add("trackingBiasEm", JFloat target.Typography.TrackingBiasEm)

        let sFields = ResizeArray<string * JVal>()

        if target.Spatial.Density <> baseRecipe.Spatial.Density then
            sFields.Add("density", JStr(DensityProfile.toString target.Spatial.Density))

        if target.Spatial.Separation <> baseRecipe.Spatial.Separation then
            sFields.Add("separation", JStr(SeparationStrategy.toString target.Spatial.Separation))

        if
            target.Spatial.SecondarySeparationMix
            <> baseRecipe.Spatial.SecondarySeparationMix
        then
            match target.Spatial.SecondarySeparationMix with
            | Some m -> sFields.Add("secondarySeparationMix", JStr(SeparationStrategy.toString m))
            | None -> clearKeys.Add "spatial.secondarySeparationMix"

        if not (sameFloat target.Spatial.CornerRadiusPx baseRecipe.Spatial.CornerRadiusPx) then
            sFields.Add("cornerRadiusPx", JFloat target.Spatial.CornerRadiusPx)

        if not (sameFloat target.Spatial.BorderWeightPx baseRecipe.Spatial.BorderWeightPx) then
            sFields.Add("borderWeightPx", JFloat target.Spatial.BorderWeightPx)

        if not (sameFloat target.Spatial.ReadingMeasureRem baseRecipe.Spatial.ReadingMeasureRem) then
            sFields.Add("readingMeasureRem", JFloat target.Spatial.ReadingMeasureRem)

        let topFields = ResizeArray<string * JVal>()

        if target.DesignLanguageId <> baseRecipe.DesignLanguageId then
            topFields.Add("designLanguageId", JStr target.DesignLanguageId)

        if target.CompilerVersion <> baseRecipe.CompilerVersion then
            topFields.Add("compilerVersion", JStr target.CompilerVersion)

        if target.PresetId <> baseRecipe.PresetId then
            match target.PresetId with
            | Some p -> topFields.Add("presetId", JStr p)
            | None -> clearKeys.Add "presetId"

        if target.Mode <> baseRecipe.Mode then
            topFields.Add("mode", JStr(ThemeMode.slug target.Mode))

        if cFields.Count > 0 then
            let listC = cFields |> List.ofSeq |> List.sortBy fst
            topFields.Add("colour", JObj listC)

        if tFields.Count > 0 then
            let listT = tFields |> List.ofSeq |> List.sortBy fst
            topFields.Add("typography", JObj listT)

        if sFields.Count > 0 then
            let listS = sFields |> List.ofSeq |> List.sortBy fst
            topFields.Add("spatial", JObj listS)

        if target.Overrides <> baseRecipe.Overrides then
            let ovPairs =
                target.Overrides
                |> Map.toList
                |> List.sortBy fst
                |> List.map (fun (k, v) -> k, JStr v)

            topFields.Add("overrides", JObj ovPairs)

        if clearKeys.Count > 0 then
            let clearArr = clearKeys |> List.ofSeq |> List.map JStr
            topFields.Add("clear", JArr clearArr)

        let finalFields = topFields |> List.ofSeq |> List.sortBy fst
        JObj finalFields

    /// Encode a `DesignRecipe` as a compact `v1.<preset>.<delta>` studio token relative to a named base preset.
    let encodeStudioTokenAgainst
        (basePresetId: string)
        (baseRecipe: DesignRecipe)
        (recipe: DesignRecipe)
        : Result<string, RecipeRefusal> =
        validateSlug "$.basePresetId" "basePresetId" basePresetId
        |> Result.bind (fun cleanBaseSlug ->
            validate recipe
            |> Result.bind (fun validated ->
                let deltaJson = buildDeltaJson baseRecipe validated |> writeCanonical

                if Hash.utf8ByteCount deltaJson > MaxPayloadBytes then
                    failRefusal
                        RecipeRefusalCode.PayloadTooLarge
                        "$"
                        (sprintf
                            "Studio delta JSON of %d UTF-8 bytes exceeds %d."
                            (Hash.utf8ByteCount deltaJson)
                            MaxPayloadBytes)
                else
                    let encoded = Base64UrlCodec.encodeUtf8 deltaJson
                    let token = sprintf "v1.%s.%s" cleanBaseSlug encoded

                    if Hash.utf8ByteCount token > MaxPayloadBytes then
                        failRefusal
                            RecipeRefusalCode.PayloadTooLarge
                            "$"
                            (sprintf "Encoded ?studio= token exceeds %d UTF-8 bytes." MaxPayloadBytes)
                    else
                        Ok token))

    /// Encode a `DesignRecipe` as a compact `v1.<preset>.<delta>` studio token using `tryFindPreset`.
    let encodeStudioTokenWith
        (fallbackPresetId: string)
        (tryFindPreset: string -> DesignRecipe option)
        (recipe: DesignRecipe)
        : Result<string, RecipeRefusal> =
        let baseSlug = recipe.PresetId |> Option.defaultValue fallbackPresetId

        match tryFindPreset baseSlug with
        | None ->
            failRefusal
                RecipeRefusalCode.UnknownPreset
                "$.presetId"
                (sprintf "Unknown base preset '%s' for ?studio= delta encoding." baseSlug)
        | Some baseRecipe -> encodeStudioTokenAgainst baseSlug baseRecipe recipe

    /// Encode a `DesignRecipe` as a shareable `?studio=v1.<preset>.<delta>` URL query fragment.
    let encodeStudioFragmentWith
        (fallbackPresetId: string)
        (tryFindPreset: string -> DesignRecipe option)
        (recipe: DesignRecipe)
        : Result<string, RecipeRefusal> =
        encodeStudioTokenWith fallbackPresetId tryFindPreset recipe
        |> Result.map (fun tok -> sprintf "?%s=%s" StudioQueryParam tok)

    /// Extract the raw `v1.<preset>.<delta>` token from a full URL hash/query (`#/route?studio=...`, `?studio=...`, `studio=...`, or bare token).
    let tryExtractStudioToken (rawFragmentOrToken: string) : Result<string, RecipeRefusal> =
        if isNull rawFragmentOrToken then
            failRefusal RecipeRefusalCode.MalformedStudioFragment "$" "Studio URL fragment is null."
        elif Hash.utf8ByteCount rawFragmentOrToken > MaxPayloadBytes then
            failRefusal
                RecipeRefusalCode.PayloadTooLarge
                "$"
                (sprintf "Studio URL fragment exceeds MaxPayloadBytes = %d." MaxPayloadBytes)
        else
            let trimmed = rawFragmentOrToken.Trim()

            if trimmed = "" then
                failRefusal RecipeRefusalCode.MalformedStudioFragment "$" "Studio URL fragment is empty."
            else
                let qIdx = trimmed.IndexOf '?'

                let queryPart = if qIdx >= 0 then trimmed.Substring(qIdx + 1) else trimmed

                let prefix = StudioQueryParam + "="

                if queryPart.StartsWith "v1." && qIdx < 0 && not (queryPart.Contains "=") then
                    Ok queryPart
                else
                    let parts = queryPart.Split('&')

                    let picked =
                        parts
                        |> Array.tryPick (fun p ->
                            let s = p.Trim()

                            if s.StartsWith prefix then
                                Some(s.Substring prefix.Length)
                            else
                                None)

                    match picked with
                    | Some tok when tok <> "" -> Ok tok
                    | _ ->
                        failRefusal
                            RecipeRefusalCode.MalformedStudioFragment
                            "$"
                            "URL fragment does not contain a non-empty `studio=v1.<preset>.<delta>` parameter."

    let private decodeDeltaColour
        (clearSet: Set<string>)
        (baseColour: RecipeColour)
        (cj: JVal)
        : Result<RecipeColour, RecipeRefusal> =
        recipeResult {
            let! cf = asObjRef "$.colour" cj
            let! ih = optFieldRef "$.colour" "identityHue" cf asFloatVal
            let! ic = optFieldRef "$.colour" "identityChroma" cf asFloatVal
            let! ah = optFieldRef "$.colour" "accentHue" cf asFloatVal
            let! ac = optFieldRef "$.colour" "accentChroma" cf asFloatVal
            let! td = optFieldRef "$.colour" "tonalDepth" cf asFloatVal
            let! tcf = optFieldRef "$.colour" "textContrastFloor" cf asFloatVal

            let! nt =
                match tryField "neutralTemperature" cf with
                | None -> Ok baseColour.NeutralTemperature
                | Some j ->
                    parseEnumOrFail "$.colour.neutralTemperature" "NeutralTemperature" NeutralTemperature.tryParse j

            let! cd =
                match tryField "chromaticDistribution" cf with
                | None -> Ok baseColour.ChromaticDistribution
                | Some j ->
                    parseEnumOrFail
                        "$.colour.chromaticDistribution"
                        "ChromaticDistribution"
                        ChromaticDistribution.tryParse
                        j

            let! la =
                match tryField "lockedAnchors" cf with
                | Some lj -> decodeLockedAnchorsJson "$.colour.lockedAnchors" lj |> Result.map Some
                | None when Set.contains "colour.lockedAnchors" clearSet -> Ok None
                | None -> Ok baseColour.LockedAnchors

            return
                { IdentityHue = ih |> Option.defaultValue baseColour.IdentityHue
                  IdentityChroma = ic |> Option.defaultValue baseColour.IdentityChroma
                  AccentHue =
                    match ah with
                    | Some h -> Some h
                    | None when Set.contains "colour.accentHue" clearSet -> None
                    | None -> baseColour.AccentHue
                  AccentChroma =
                    match ac with
                    | Some c -> Some c
                    | None when Set.contains "colour.accentChroma" clearSet -> None
                    | None -> baseColour.AccentChroma
                  NeutralTemperature = nt
                  TonalDepth = td |> Option.defaultValue baseColour.TonalDepth
                  ChromaticDistribution = cd
                  TextContrastFloor = tcf |> Option.defaultValue baseColour.TextContrastFloor
                  LockedAnchors = la }
        }

    let private decodeDeltaTypography
        (baseTypo: RecipeTypography)
        (tj: JVal)
        : Result<RecipeTypography, RecipeRefusal> =
        recipeResult {
            let! tf = asObjRef "$.typography" tj
            let! df = optFieldRef "$.typography" "displayFamily" tf asNonEmptyStr
            let! rf = optFieldRef "$.typography" "readingFamily" tf asNonEmptyStr
            let! uif = optFieldRef "$.typography" "interfaceFamily" tf asNonEmptyStr
            let! mf = optFieldRef "$.typography" "monoFamily" tf asNonEmptyStr
            let! bs = optFieldRef "$.typography" "baseSizePx" tf asFloatVal
            let! sr = optFieldRef "$.typography" "scaleRatio" tf asFloatVal
            let! lh = optFieldRef "$.typography" "lineHeightBias" tf asFloatVal
            let! tb = optFieldRef "$.typography" "trackingBiasEm" tf asFloatVal

            return
                { DisplayFamily = df |> Option.defaultValue baseTypo.DisplayFamily
                  ReadingFamily = rf |> Option.defaultValue baseTypo.ReadingFamily
                  InterfaceFamily = uif |> Option.defaultValue baseTypo.InterfaceFamily
                  MonoFamily = mf |> Option.defaultValue baseTypo.MonoFamily
                  BaseSizePx = bs |> Option.defaultValue baseTypo.BaseSizePx
                  ScaleRatio = sr |> Option.defaultValue baseTypo.ScaleRatio
                  LineHeightBias = lh |> Option.defaultValue baseTypo.LineHeightBias
                  TrackingBiasEm = tb |> Option.defaultValue baseTypo.TrackingBiasEm }
        }

    let private decodeDeltaSpatial
        (clearSet: Set<string>)
        (baseSpatial: RecipeSpatial)
        (sj: JVal)
        : Result<RecipeSpatial, RecipeRefusal> =
        recipeResult {
            let! sf = asObjRef "$.spatial" sj

            let! dens =
                match tryField "density" sf with
                | None -> Ok baseSpatial.Density
                | Some j -> parseEnumOrFail "$.spatial.density" "DensityProfile" DensityProfile.tryParse j

            let! sep =
                match tryField "separation" sf with
                | None -> Ok baseSpatial.Separation
                | Some j -> parseEnumOrFail "$.spatial.separation" "SeparationStrategy" SeparationStrategy.tryParse j

            let! mix =
                match tryField "secondarySeparationMix" sf with
                | Some j ->
                    parseEnumOrFail
                        "$.spatial.secondarySeparationMix"
                        "SeparationStrategy"
                        SeparationStrategy.tryParse
                        j
                    |> Result.map Some
                | None when Set.contains "spatial.secondarySeparationMix" clearSet -> Ok None
                | None -> Ok baseSpatial.SecondarySeparationMix

            let! cr = optFieldRef "$.spatial" "cornerRadiusPx" sf asFloatVal
            let! bw = optFieldRef "$.spatial" "borderWeightPx" sf asFloatVal
            let! rm = optFieldRef "$.spatial" "readingMeasureRem" sf asFloatVal

            return
                { Density = dens
                  Separation = sep
                  SecondarySeparationMix = mix
                  CornerRadiusPx = cr |> Option.defaultValue baseSpatial.CornerRadiusPx
                  BorderWeightPx = bw |> Option.defaultValue baseSpatial.BorderWeightPx
                  ReadingMeasureRem = rm |> Option.defaultValue baseSpatial.ReadingMeasureRem }
        }

    let private decodeClearSet (arrJ: JVal) : Result<Set<string>, RecipeRefusal> =
        match asArr "$.clear" arrJ |> Result.mapError mapCodecError with
        | Error e -> Error e
        | Ok items ->
            let mutable acc = Set.empty
            let mutable err: RecipeRefusal option = None

            for item in items do
                if err.IsNone then
                    match asNonEmptyStrRef "$.clear[]" item with
                    | Ok s -> acc <- Set.add s acc
                    | Error e -> err <- Some e

            match err with
            | Some e -> Error e
            | None -> Ok acc

    /// Decode a shareable `?studio=v1.<preset>.<delta>` fragment or `v1.<preset>.<delta>` token against `tryFindPreset`.
    let decodeStudioFragmentWith
        (tryFindPreset: string -> DesignRecipe option)
        (fragmentOrToken: string)
        : Result<DesignRecipe, RecipeRefusal> =
        recipeResult {
            let! tok = tryExtractStudioToken fragmentOrToken

            let! () =
                if Hash.utf8ByteCount tok > MaxPayloadBytes then
                    failRefusal
                        RecipeRefusalCode.PayloadTooLarge
                        "$"
                        (sprintf "Studio token exceeds MaxPayloadBytes = %d." MaxPayloadBytes)
                else
                    Ok()

            let firstDot = tok.IndexOf '.'

            let! () =
                if firstDot <= 0 then
                    failRefusal
                        RecipeRefusalCode.MalformedStudioFragment
                        "$"
                        "Expected `v1.<preset>.<delta>` format in ?studio= token."
                else
                    Ok()

            let verTag = tok.Substring(0, firstDot)
            let rest = tok.Substring(firstDot + 1)
            let secondDot = rest.IndexOf '.'

            let! () =
                if verTag <> "v1" then
                    failRefusal
                        RecipeRefusalCode.UnsupportedSchemaVersion
                        "$"
                        (sprintf "Unsupported ?studio= version prefix '%s' (expected 'v1')." verTag)
                elif secondDot <= 0 then
                    failRefusal
                        RecipeRefusalCode.MalformedStudioFragment
                        "$"
                        "Expected `v1.<preset>.<delta>` format with preset slug and base64url delta."
                else
                    Ok()

            let presetSlug = rest.Substring(0, secondDot)
            let deltaB64 = rest.Substring(secondDot + 1)
            let! cleanPresetSlug = validateSlug "$.presetId" "preset" presetSlug

            let! baseRecipe =
                match tryFindPreset cleanPresetSlug with
                | Some br -> Ok br
                | None ->
                    failRefusal
                        RecipeRefusalCode.UnknownPreset
                        "$.presetId"
                        (sprintf "Unknown base preset '%s' in ?studio= token." cleanPresetSlug)

            let! deltaJson =
                match Base64UrlCodec.tryDecodeUtf8 deltaB64 with
                | Ok txt -> Ok txt
                | Error msg ->
                    failRefusal
                        RecipeRefusalCode.MalformedStudioFragment
                        "$"
                        (sprintf "Invalid base64url UTF-8 delta in ?studio= token: %s" msg)

            let! () =
                if Hash.utf8ByteCount deltaJson > MaxPayloadBytes then
                    failRefusal
                        RecipeRefusalCode.PayloadTooLarge
                        "$"
                        (sprintf "Decoded ?studio= delta JSON exceeds %d bytes." MaxPayloadBytes)
                else
                    Ok()

            let! root = readBounded recipeLimits deltaJson |> Result.mapError mapCodecError
            let! fields = asObjRef "$" root

            let! clearSet =
                match tryField "clear" fields with
                | None -> Ok Set.empty
                | Some arrJ -> decodeClearSet arrJ

            let! dLangOpt = optFieldRef "$" "designLanguageId" fields asNonEmptyStr
            let! cVerOpt = optFieldRef "$" "compilerVersion" fields asNonEmptyStr
            let! pIdOpt = optFieldRef "$" "presetId" fields asNonEmptyStr

            let! nextMode =
                match tryField "mode" fields with
                | None -> Ok baseRecipe.Mode
                | Some mj -> parseEnumOrFail "$.mode" "ThemeMode" ThemeMode.tryParse mj

            let! nextColour =
                match tryField "colour" fields with
                | None -> Ok baseRecipe.Colour
                | Some cj -> decodeDeltaColour clearSet baseRecipe.Colour cj

            let! nextTypo =
                match tryField "typography" fields with
                | None -> Ok baseRecipe.Typography
                | Some tj -> decodeDeltaTypography baseRecipe.Typography tj

            let! nextSpatial =
                match tryField "spatial" fields with
                | None -> Ok baseRecipe.Spatial
                | Some sj -> decodeDeltaSpatial clearSet baseRecipe.Spatial sj

            let! nextOv =
                match tryField "overrides" fields with
                | None -> Ok baseRecipe.Overrides
                | Some ovJ -> decodeOverridesMap "$.overrides" ovJ

            let nextPresetId =
                match pIdOpt with
                | Some p -> Some p
                | None when Set.contains "presetId" clearSet -> None
                | None -> baseRecipe.PresetId

            return!
                validate
                    { SchemaVersion = SchemaVersion
                      DesignLanguageId = dLangOpt |> Option.defaultValue baseRecipe.DesignLanguageId
                      CompilerVersion = cVerOpt |> Option.defaultValue baseRecipe.CompilerVersion
                      PresetId = nextPresetId
                      Mode = nextMode
                      Colour = nextColour
                      Typography = nextTypo
                      Spatial = nextSpatial
                      Overrides = nextOv }
        }

    /// Embed a validated `DesignRecipe` inside a DTCG `ThemeManifest` JSON document at `$extensions.fuaran.recipe`.
    let embedInThemeManifestJson (recipe: DesignRecipe) (manifest: ThemeManifest) : Result<string, RecipeRefusal> =
        validate recipe
        |> Result.bind (fun validated ->
            let recipeVal = toJson validated

            match ThemeManifest.Encode.toJson manifest with
            | JObj topFields ->
                let withoutExt = topFields |> List.filter (fun (k, _) -> k <> "$extensions")

                let existingExt =
                    match tryField "$extensions" topFields with
                    | Some(JObj ef) -> ef |> List.filter (fun (k, _) -> k <> "fuaran")
                    | _ -> []

                let existingFuaran =
                    match tryField "$extensions" topFields with
                    | Some(JObj ef) ->
                        match tryField "fuaran" ef with
                        | Some(JObj ff) -> ff |> List.filter (fun (k, _) -> k <> "recipe")
                        | _ -> []
                    | _ -> []

                let fuaranExt = JObj(("recipe", recipeVal) :: existingFuaran |> List.sortBy fst)
                let allExt = JObj(("fuaran", fuaranExt) :: existingExt |> List.sortBy fst)
                let patched = JObj(("$extensions", allExt) :: withoutExt |> List.sortBy fst)
                Ok(writeCanonical patched)
            | _ -> failRefusal RecipeRefusalCode.MalformedJson "$" "ThemeManifest encoder did not yield a JSON object.")

    /// Extract `$extensions.fuaran.recipe` (when present) and decode the host `ThemeManifest` from JSON (`<= 128 KB`, depth `<= 16`).
    let tryExtractFromThemeManifestJson (json: string) : Result<DesignRecipe option * ThemeManifest, RecipeRefusal> =
        if isNull json then
            failRefusal RecipeRefusalCode.MalformedJson "$" "ThemeManifest JSON input is null."
        elif Hash.utf8ByteCount json > MaxManifestBytes then
            failRefusal
                RecipeRefusalCode.PayloadTooLarge
                "$"
                (sprintf
                    "ThemeManifest JSON of %d UTF-8 bytes exceeds MaxManifestBytes = %d."
                    (Hash.utf8ByteCount json)
                    MaxManifestBytes)
        else
            match readBounded manifestLimits json with
            | Error ce -> Error(mapCodecError ce)
            | Ok root ->
                match asObj "$" root with
                | Error ce -> Error(mapCodecError ce)
                | Ok topFields ->
                    let recipeRes =
                        match tryField "$extensions" topFields with
                        | Some(JObj ef) ->
                            match tryField "fuaran" ef with
                            | Some(JObj ff) ->
                                match tryField "recipe" ff with
                                | Some recipeVal ->
                                    let recipeBytes = recipeVal |> writeCanonical |> Hash.utf8ByteCount

                                    if recipeBytes > MaxPayloadBytes then
                                        failRefusal
                                            RecipeRefusalCode.PayloadTooLarge
                                            "$.$extensions.fuaran.recipe"
                                            (sprintf
                                                "Embedded recipe JSON of %d UTF-8 bytes exceeds MaxPayloadBytes = %d."
                                                recipeBytes
                                                MaxPayloadBytes)
                                    else
                                        decodeJson "$.$extensions.fuaran.recipe" recipeVal |> Result.map Some
                                | None -> Ok None
                            | Some _ ->
                                failRefusal
                                    RecipeRefusalCode.MalformedJson
                                    "$.$extensions.fuaran"
                                    "Expected JSON object at $extensions.fuaran."
                            | None -> Ok None
                        | Some _ ->
                            failRefusal
                                RecipeRefusalCode.MalformedJson
                                "$.$extensions"
                                "Expected JSON object at $extensions."
                        | None -> Ok None

                    recipeRes
                    |> Result.bind (fun recipeOpt ->
                        try
                            let manifest = ThemeManifest.Decode.ofJson root
                            Ok(recipeOpt, manifest)
                        with ex ->
                            failRefusal
                                RecipeRefusalCode.MalformedJson
                                "$"
                                (sprintf "Failed to decode ThemeManifest body: %s" ex.Message))

    /// Extract a mandatory `$extensions.fuaran.recipe` and `ThemeManifest` from DTCG JSON.
    let extractFromThemeManifestJson (json: string) : Result<DesignRecipe * ThemeManifest, RecipeRefusal> =
        tryExtractFromThemeManifestJson json
        |> Result.bind (fun (recipeOpt, manifest) ->
            match recipeOpt with
            | Some r -> Ok(r, manifest)
            | None ->
                failRefusal
                    RecipeRefusalCode.MissingManifestRecipeExtension
                    "$.$extensions.fuaran.recipe"
                    "ThemeManifest JSON does not contain a $extensions.fuaran.recipe payload.")

    /// Deterministically lower a validated `DesignRecipe` to a `ChromaticBrief` (carrying `TypographyBrief` & `SpatialBrief`).
    let toChromaticBrief (recipe: DesignRecipe) : ChromaticBrief =
        let paperTemp =
            NeutralTemperature.toPaperTemperature recipe.Colour.NeutralTemperature

        let anchors =
            recipe.Colour.LockedAnchors
            |> Option.defaultValue ChromaticBrief.emptyLockedAnchors

        let name =
            match recipe.PresetId with
            | Some p -> sprintf "%s (%s)" recipe.DesignLanguageId p
            | None -> sprintf "%s custom recipe" recipe.DesignLanguageId

        { ChromaticBrief.defaults recipe.DesignLanguageId with
            Name = name
            Version = recipe.CompilerVersion
            DesignLanguageId = recipe.DesignLanguageId
            IdentityHue = Some recipe.Colour.IdentityHue
            IdentityChroma = Some recipe.Colour.IdentityChroma
            AccentHue = recipe.Colour.AccentHue
            AccentChroma = recipe.Colour.AccentChroma
            PaperTemperature = paperTemp
            TonalDepth = recipe.Colour.TonalDepth
            ChromaticDistribution = recipe.Colour.ChromaticDistribution
            ContrastFloors =
                { ChromaticBrief.defaultContrastFloors with
                    TextContrastFloor = recipe.Colour.TextContrastFloor
                    PreferredTextContrast = max 7.0 recipe.Colour.TextContrastFloor }
            LockedAnchors = anchors
            Typography =
                { DisplayFontFamily = Some recipe.Typography.DisplayFamily
                  ReadingFontFamily = Some recipe.Typography.ReadingFamily
                  SansFontFamily = Some recipe.Typography.InterfaceFamily
                  MonoFontFamily = Some recipe.Typography.MonoFamily
                  BaseSizePx = Some recipe.Typography.BaseSizePx
                  ScaleRatio = Some recipe.Typography.ScaleRatio
                  LineHeightBias = recipe.Typography.LineHeightBias
                  TrackingBiasEm = recipe.Typography.TrackingBiasEm }
            Density = recipe.Spatial.Density
            Spatial =
                { Separation = Some recipe.Spatial.Separation
                  SecondarySeparationMix = recipe.Spatial.SecondarySeparationMix
                  CornerRadiusPx = Some recipe.Spatial.CornerRadiusPx
                  BorderWeightPx = Some recipe.Spatial.BorderWeightPx
                  ReadingMeasureRem = Some recipe.Spatial.ReadingMeasureRem } }

    /// Project a `ChromaticBrief` onto a bounded `DesignRecipe`.
    let fromChromaticBrief
        (mode: ThemeMode)
        (presetId: string option)
        (brief: ChromaticBrief)
        : Result<DesignRecipe, RecipeRefusal> =
        let pickFam fallback (opt: string option) =
            match opt with
            | None -> Ok fallback
            | Some s when s.Trim() = "" -> Ok fallback
            | Some s -> validateApprovedFontFamily "$.typography" s

        pickFam "ibm-plex-sans" brief.Typography.DisplayFontFamily
        |> Result.bind (fun disp ->
            pickFam "ibm-plex-sans" brief.Typography.ReadingFontFamily
            |> Result.bind (fun reading ->
                pickFam "ibm-plex-sans" brief.Typography.SansFontFamily
                |> Result.bind (fun ui ->
                    pickFam "ibm-plex-mono" brief.Typography.MonoFontFamily
                    |> Result.bind (fun mono ->
                        let hasLocks = brief.LockedAnchors <> ChromaticBrief.emptyLockedAnchors

                        validate
                            { SchemaVersion = SchemaVersion
                              DesignLanguageId =
                                if isNull brief.DesignLanguageId || brief.DesignLanguageId.Trim() = "" then
                                    "scientific-modernism"
                                else
                                    brief.DesignLanguageId
                              CompilerVersion =
                                if isNull brief.Version || brief.Version.Trim() = "" then
                                    CurrentCompilerVersion
                                else
                                    brief.Version
                              PresetId = presetId
                              Mode = mode
                              Colour =
                                { IdentityHue = brief.IdentityHue |> Option.defaultValue 216.0
                                  IdentityChroma = brief.IdentityChroma |> Option.defaultValue 0.0447
                                  AccentHue = brief.AccentHue
                                  AccentChroma = brief.AccentChroma
                                  NeutralTemperature =
                                    NeutralTemperature.fromPaperTemperature brief.PaperTemperature
                                  TonalDepth = brief.TonalDepth
                                  ChromaticDistribution = brief.ChromaticDistribution
                                  TextContrastFloor = brief.ContrastFloors.TextContrastFloor
                                  LockedAnchors = if hasLocks then Some brief.LockedAnchors else None }
                              Typography =
                                { DisplayFamily = disp
                                  ReadingFamily = reading
                                  InterfaceFamily = ui
                                  MonoFamily = mono
                                  BaseSizePx = brief.Typography.BaseSizePx |> Option.defaultValue 15.0
                                  ScaleRatio = brief.Typography.ScaleRatio |> Option.defaultValue 1.25
                                  LineHeightBias = brief.Typography.LineHeightBias
                                  TrackingBiasEm = brief.Typography.TrackingBiasEm }
                              Spatial =
                                { Density = brief.Density
                                  Separation =
                                    brief.Spatial.Separation |> Option.defaultValue SeparationStrategy.Rules
                                  SecondarySeparationMix = brief.Spatial.SecondarySeparationMix
                                  CornerRadiusPx = brief.Spatial.CornerRadiusPx |> Option.defaultValue 2.0
                                  BorderWeightPx = brief.Spatial.BorderWeightPx |> Option.defaultValue 1.0
                                  ReadingMeasureRem = brief.Spatial.ReadingMeasureRem |> Option.defaultValue 56.0 }
                              Overrides = Map.empty }))))

    let private mapCompileError (err: CompileError) : RecipeRefusal =
        match err with
        | CompileError.UnsafeStylesheetToken(slot, reason) ->
            RecipeRefusal.make RecipeRefusalCode.UnsafeStylesheetValue ("$.overrides." + slot) reason
        | CompileError.DesignLanguageMismatch(expected, got) ->
            RecipeRefusal.make
                RecipeRefusalCode.UnknownDesignLanguage
                "$.designLanguageId"
                (sprintf "Recipe targets design language '%s', expected '%s'." got expected)
        | CompileError.InvalidBrief reason -> RecipeRefusal.make RecipeRefusalCode.UnsatisfiableOverride "$" reason
        | CompileError.UnsatisfiableColour(slot, u) ->
            RecipeRefusal.make
                RecipeRefusalCode.UnsatisfiableOverride
                ("$.colour." + slot)
                (sprintf "Contrast constraint unsatisfiable at '%s': %s" slot u.Reason)
        | CompileError.AliasFailure ae ->
            RecipeRefusal.make
                RecipeRefusalCode.UnsatisfiableOverride
                "$.overrides"
                (sprintf "Token alias resolution failed: %A" ae)
        | CompileError.MalformedSpecification msg ->
            RecipeRefusal.make RecipeRefusalCode.UnsatisfiableOverride "$.overrides" msg

    /// Deterministically validate, lower, compile, and verify a `DesignRecipe` against a `DesignLanguageSpec`,
    /// refusing unsatisfiable contrast floors or token overrides with structured `RecipeRefusal` diagnostics.
    let compileWithSpec
        (grammar: DesignLanguageSpec)
        (recipe: DesignRecipe)
        : Result<ThemeSpecification * ResolvedTheme * CompileDiagnostic list, RecipeRefusal> =
        recipeResult {
            let! validated = validate recipe

            let! () =
                if validated.DesignLanguageId <> grammar.Id then
                    failRefusal
                        RecipeRefusalCode.UnknownDesignLanguage
                        "$.designLanguageId"
                        (sprintf "DesignRecipe targets '%s', expected '%s'." validated.DesignLanguageId grammar.Id)
                else
                    Ok()

            let brief = toChromaticBrief validated

            let! baseSpec, baseResolved, baseDiags =
                Compiler.compileBrief grammar brief |> Result.mapError mapCompileError

            if validated.Overrides.IsEmpty then
                return baseSpec, baseResolved, baseDiags
            else
                let tokenSet = baseSpec.Tokens |> List.map _.Name |> Set.ofList
                let pairs = validated.Overrides |> Map.toList |> List.sortBy fst

                let unknownOpt = pairs |> List.tryFind (fun (k, _) -> not (Set.contains k tokenSet))

                match unknownOpt with
                | Some(badKey, _) ->
                    return!
                        failRefusal
                            RecipeRefusalCode.UnsatisfiableOverride
                            ("$.overrides." + badKey)
                            (sprintf "Unknown token override path '%s' in '%s' specification." badKey grammar.Id)
                | None ->
                    let patchOps =
                        pairs |> List.map (fun (k, v) -> SpecPatchOp.SetToken(k, "", v, None))

                    let! patchedSpec, patchedResolved, _, patchDiags =
                        Compiler.patchSpecification grammar baseSpec patchOps
                        |> Result.mapError mapCompileError

                    let errors =
                        patchDiags |> List.filter (fun d -> d.Severity = DiagnosticSeverity.Error)

                    match errors with
                    | firstErr :: _ ->
                        return!
                            failRefusal
                                RecipeRefusalCode.UnsatisfiableOverride
                                ("$.overrides." + firstErr.Subject)
                                firstErr.Message
                    | [] ->
                        let minFloor = validated.Colour.TextContrastFloor

                        let contrastBreaches =
                            [ for mode in ThemeMode.all do
                                  let mmap =
                                      match mode with
                                      | ThemeMode.Light -> patchedResolved.Light
                                      | ThemeMode.Dark -> patchedResolved.Dark

                                  for surf, pal in SurfaceMap.toList mmap do
                                      let sLabel = sprintf "%s.%s" (ThemeMode.slug mode) (ConcreteSurface.cssSlug surf)

                                      match
                                          Oklch.tryContrastRatioHex pal.Baselines.PrimaryInk pal.Baselines.SurfaceBg
                                      with
                                      | Some r when r + 1e-3 < minFloor ->
                                          yield
                                              sLabel + ".surface.primary-ink",
                                              sprintf
                                                  "Overridden primary ink achieves %.2f:1 (below requested %.2f:1)."
                                                  r
                                                  minFloor
                                      | _ -> ()

                                      for tone, idle in ToneMap.toList pal.Tones do
                                          if tone = ToneVariant.Brand || tone = ToneVariant.Critical then
                                              match Oklch.tryContrastRatioHex idle.Fg pal.Baselines.SurfaceBg with
                                              | Some r when r + 1e-3 < minFloor ->
                                                  yield
                                                      sprintf "%s.tone.%s.fg" sLabel (ToneMap.toneSlug tone),
                                                      sprintf
                                                          "Overridden %s foreground achieves %.2f:1 (below requested %.2f:1)."
                                                          (ToneMap.toneSlug tone)
                                                          r
                                                          minFloor
                                              | _ -> () ]

                        match contrastBreaches with
                        | (pathSuffix, reason) :: _ ->
                            return!
                                failRefusal RecipeRefusalCode.UnsatisfiableOverride ("$.overrides." + pathSuffix) reason
                        | [] -> return patchedSpec, patchedResolved, patchDiags
        }

    /// Compile a `DesignRecipe` against `grammar` and emit the canonical light+dark CSS stylesheet.
    let emitBrandCssWith (grammar: DesignLanguageSpec) (recipe: DesignRecipe) : Result<string, RecipeRefusal> =
        compileWithSpec grammar recipe
        |> Result.bind (fun (_, resolved, _) ->
            match Compiler.tryEmitCss resolved with
            | Ok css -> Ok css
            | Error ce -> Error(mapCompileError ce))
