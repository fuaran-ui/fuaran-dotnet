namespace Fuaran.UI.ColourDesigner

/// Permitted OKLCH lightness interval `[Min, Max]` (each in `[0.0, 1.0]`, `Min <= Max`).
type LightnessEnvelope = { Min: float; Max: float }

/// Permitted OKLCH chroma interval `[Min, Max]` (`0.0 <= Min <= Max`).
type ChromaEnvelope = { Min: float; Max: float }

/// One WCAG 2.x contrast requirement against an opaque `#rrggbb` / `#rrggbbaa` surface.
type ContrastTarget =
    { BackgroundHex: string
      MinRatio: float }

/// Diagnostic outcome for a single `ContrastTarget` on the best achievable candidate
/// inside an unsatisfiable lightness/chroma envelope.
type TargetContrastDiagnostic =
    { BackgroundHex: string
      RequiredRatio: float
      BestAchievedRatio: float }

/// Typed refusal returned by `ContrastSolver` when no in-gamut `#rrggbb` colour inside
/// `(LightnessEnvelope, ChromaEnvelope)` clears every `ContrastTarget`.
type UnsatisfiableConstraint =
    { Preferred: Oklch
      LightnessEnvelope: LightnessEnvelope
      ChromaEnvelope: ChromaEnvelope
      Targets: TargetContrastDiagnostic list
      BestCandidateHex: string
      BestWorstRatio: float
      Reason: string }

/// A gamut-mapped, 8-bit-quantized `#rrggbb` solution clearing every `ContrastTarget`.
type SolvedColour =
    { Oklch: Oklch
      Srgb: Srgb
      Hex: string
      AchievedRatios: (string * float) list }

/// Deterministic lightness/chroma envelope solver finding the nearest in-gamut OKLCH colour
/// whose quantized `#rrggbb` output satisfies every `ContrastTarget`.
module ContrastSolver =

    [<Literal>]
    let private LightnessScanSteps = 64

    [<Literal>]
    let private ChromaScanSteps = 12

    [<Literal>]
    let private BisectionSteps = 20

    [<Literal>]
    let private ChromaFloorTolerance = 1e-4

    type private EvaluatedCandidate =
        { MappedOklch: Oklch
          QuantizedOklch: Oklch
          QuantizedSrgb: Srgb
          Hex: string
          Ratios: float[]
          ClearsChromaMin: bool
          ClearsAllTargets: bool
          WorstMargin: float
          WorstRatio: float
          DistanceSq: float }

    let private evaluateCandidate
        (prefL: float)
        (prefC: float)
        (cMin: float)
        (parsedTargets: (string * Srgb * float)[])
        (l: float)
        (c: float)
        (h: float)
        : EvaluatedCandidate =
        let mapped = Gamut.mapToSrgbGamut { L = l; C = c; H = h }
        let rawSrgb = Oklch.toUnclippedSrgb mapped |> Gamut.clampSrgb
        let hex = Oklch.toHex rawSrgb

        let quantSrgb =
            match Oklch.tryParseHex hex with
            | Some s -> s
            | None -> rawSrgb

        let quantOklch = Oklch.fromSrgb quantSrgb
        let targetCount = parsedTargets.Length
        let ratios = Array.zeroCreate<float> targetCount
        let mutable allClear = true
        let mutable worstMargin = infinity
        let mutable worstRatio = infinity
        let lastTarget = targetCount - 1

        for i = 0 to lastTarget do
            let _, bgSrgb, req = parsedTargets[i]
            let r = Oklch.contrastRatio quantSrgb bgSrgb
            ratios[i] <- r
            let margin = r - req

            if margin < 0.0 then
                allClear <- false

            if margin < worstMargin then
                worstMargin <- margin

            if r < worstRatio then
                worstRatio <- r

        if targetCount = 0 then
            worstMargin <- 0.0
            worstRatio <- 21.0

        let clearsChroma = mapped.C + ChromaFloorTolerance >= cMin
        let dl = mapped.L - prefL
        let dc = mapped.C - prefC
        let distSq = dl * dl + dc * dc

        { MappedOklch = mapped
          QuantizedOklch = quantOklch
          QuantizedSrgb = quantSrgb
          Hex = hex
          Ratios = ratios
          ClearsChromaMin = clearsChroma
          ClearsAllTargets = clearsChroma && allClear
          WorstMargin = worstMargin
          WorstRatio = worstRatio
          DistanceSq = distSq }

    let private isBetterValid (candidate: EvaluatedCandidate) (currentBest: EvaluatedCandidate option) : bool =
        match currentBest with
        | None -> true
        | Some best ->
            if candidate.DistanceSq < best.DistanceSq - 1e-9 then
                true
            elif abs (candidate.DistanceSq - best.DistanceSq) <= 1e-9 then
                if candidate.WorstMargin > best.WorstMargin + 1e-9 then
                    true
                elif abs (candidate.WorstMargin - best.WorstMargin) <= 1e-9 then
                    candidate.MappedOklch.L < best.MappedOklch.L
                else
                    false
            else
                false

    let private isBetterFallback (candidate: EvaluatedCandidate) (currentBest: EvaluatedCandidate option) : bool =
        match currentBest with
        | None -> true
        | Some best ->
            if candidate.ClearsChromaMin && not best.ClearsChromaMin then
                true
            elif not candidate.ClearsChromaMin && best.ClearsChromaMin then
                false
            elif candidate.WorstMargin > best.WorstMargin + 1e-9 then
                true
            elif abs (candidate.WorstMargin - best.WorstMargin) <= 1e-9 then
                candidate.DistanceSq < best.DistanceSq
            else
                false

    let private toSolved (parsedTargets: (string * Srgb * float)[]) (cand: EvaluatedCandidate) : SolvedColour =
        let lastTarget = parsedTargets.Length - 1

        let achieved =
            [ for i = 0 to lastTarget do
                  let bgHex, _, _ = parsedTargets[i]
                  bgHex, cand.Ratios[i] ]

        { Oklch = cand.QuantizedOklch
          Srgb = cand.QuantizedSrgb
          Hex = cand.Hex
          AchievedRatios = achieved }

    let private formatUnsatisfiableReason
        (lightness: LightnessEnvelope)
        (chroma: ChromaEnvelope)
        (diagnostics: TargetContrastDiagnostic list)
        (clearsChromaMin: bool)
        : string =
        let failing =
            diagnostics
            |> List.filter (fun d -> d.BestAchievedRatio < d.RequiredRatio)
            |> List.map (fun d ->
                sprintf "%s requires %.2f:1 (best %.2f:1)" d.BackgroundHex d.RequiredRatio d.BestAchievedRatio)

        let envSummary =
            sprintf "L in [%.3f, %.3f], C in [%.3f, %.3f]" lightness.Min lightness.Max chroma.Min chroma.Max

        if not clearsChromaMin then
            sprintf "No in-gamut sRGB colour satisfies minimum chroma %.3f within envelope (%s)." chroma.Min envSummary
        elif failing.IsEmpty then
            sprintf "No quantized #rrggbb colour satisfies all contrast targets within envelope (%s)." envSummary
        else
            let joined = String.concat "; " failing
            sprintf "Unsatisfiable contrast constraint within envelope (%s): %s." envSummary joined

    /// Find the nearest in-gamut OKLCH colour to `preferred` inside `(lightness, chroma)` whose
    /// quantized `#rrggbb` representation clears every `ContrastTarget` (testing both lighter and
    /// darker branches across single or multiple background surfaces).
    let solve
        (preferred: Oklch)
        (lightness: LightnessEnvelope)
        (chroma: ChromaEnvelope)
        (targets: ContrastTarget list)
        : Result<SolvedColour, UnsatisfiableConstraint> =
        let h = Oklch.normalizeHue preferred.H

        if
            lightness.Min > lightness.Max
            || lightness.Max < 0.0
            || lightness.Min > 1.0
            || chroma.Min > chroma.Max
            || chroma.Max < 0.0
        then
            Error
                { Preferred = preferred
                  LightnessEnvelope = lightness
                  ChromaEnvelope = chroma
                  Targets =
                    targets
                    |> List.map (fun t ->
                        { BackgroundHex = t.BackgroundHex
                          RequiredRatio = t.MinRatio
                          BestAchievedRatio = 0.0 })
                  BestCandidateHex = Gamut.toHex preferred
                  BestWorstRatio = 0.0
                  Reason =
                    sprintf
                        "Invalid envelope bounds: L [%.3f, %.3f], C [%.3f, %.3f]."
                        lightness.Min
                        lightness.Max
                        chroma.Min
                        chroma.Max }
        else
            let lMin = max 0.0 lightness.Min
            let lMax = min 1.0 lightness.Max
            let cMin = max 0.0 chroma.Min
            let cMax = max 0.0 chroma.Max

            let parsedList =
                targets
                |> List.map (fun t ->
                    match Oklch.tryParseHex t.BackgroundHex with
                    | Some srgb when t.MinRatio >= 1.0 -> Ok(t.BackgroundHex, srgb, t.MinRatio)
                    | Some _ ->
                        Error(
                            sprintf
                                "Invalid minimum contrast ratio %.2f for '%s' (must be >= 1.0)."
                                t.MinRatio
                                t.BackgroundHex
                        )
                    | None ->
                        Error(
                            sprintf "Background '%s' is not a valid #rrggbb or #rrggbbaa hex colour." t.BackgroundHex
                        ))

            let badTarget =
                parsedList
                |> List.tryPick (fun r ->
                    match r with
                    | Error msg -> Some msg
                    | Ok _ -> None)

            match badTarget with
            | Some msg ->
                Error
                    { Preferred = preferred
                      LightnessEnvelope = lightness
                      ChromaEnvelope = chroma
                      Targets =
                        targets
                        |> List.map (fun t ->
                            { BackgroundHex = t.BackgroundHex
                              RequiredRatio = t.MinRatio
                              BestAchievedRatio = 0.0 })
                      BestCandidateHex = Gamut.toHex preferred
                      BestWorstRatio = 0.0
                      Reason = msg }
            | None ->
                let parsedTargets =
                    parsedList
                    |> List.choose (fun r ->
                        match r with
                        | Ok triple -> Some triple
                        | Error _ -> None)
                    |> List.toArray

                let prefL = max lMin (min lMax preferred.L)
                let prefC = max cMin (min cMax preferred.C)

                let initial = evaluateCandidate prefL prefC cMin parsedTargets prefL prefC h

                if initial.ClearsAllTargets then
                    Ok(toSolved parsedTargets initial)
                else
                    let mutable bestValid: EvaluatedCandidate option = None
                    let mutable bestFallback: EvaluatedCandidate option = Some initial

                    let record (cand: EvaluatedCandidate) =
                        if cand.ClearsAllTargets then
                            if isBetterValid cand bestValid then
                                bestValid <- Some cand

                        if isBetterFallback cand bestFallback then
                            bestFallback <- Some cand

                    // Build deterministic chroma candidates: preferred chroma first, then envelope endpoints + uniform grid.
                    let chromaCandidates =
                        if abs (cMax - cMin) <= 1e-9 then
                            [| cMin |]
                        else
                            [| yield prefC
                               yield cMin
                               yield cMax
                               for ci = 1 to ChromaScanSteps - 1 do
                                   yield cMin + (cMax - cMin) * (float ci / float ChromaScanSteps) |]

                    // Build deterministic sorted lightness grid including lMin, prefL, lMax.
                    let lightnessSamples =
                        if abs (lMax - lMin) <= 1e-9 then
                            [| lMin |]
                        else
                            let raw =
                                [| yield lMin
                                   yield prefL
                                   yield lMax
                                   for li = 1 to LightnessScanSteps - 1 do
                                       yield lMin + (lMax - lMin) * (float li / float LightnessScanSteps) |]

                            Array.sort raw

                    let lastChroma = chromaCandidates.Length - 1
                    let sampleCount = lightnessSamples.Length
                    let lastSample = sampleCount - 1

                    for ci = 0 to lastChroma do
                        let c = chromaCandidates[ci]
                        let evals = Array.zeroCreate<EvaluatedCandidate> sampleCount

                        for li = 0 to lastSample do
                            let ev = evaluateCandidate prefL prefC cMin parsedTargets lightnessSamples[li] c h
                            evals[li] <- ev
                            record ev

                        // Refine every valid <-> invalid bracket transition toward prefL via bisection.
                        let lastPair = sampleCount - 2

                        for li = 0 to lastPair do
                            let a = evals[li]
                            let b = evals[li + 1]

                            if a.ClearsAllTargets <> b.ClearsAllTargets then
                                let mutable validL =
                                    if a.ClearsAllTargets then
                                        lightnessSamples[li]
                                    else
                                        lightnessSamples[li + 1]

                                let mutable invalidL =
                                    if a.ClearsAllTargets then
                                        lightnessSamples[li + 1]
                                    else
                                        lightnessSamples[li]

                                for _ = 1 to BisectionSteps do
                                    let midL = 0.5 * (validL + invalidL)
                                    let midEval = evaluateCandidate prefL prefC cMin parsedTargets midL c h
                                    record midEval

                                    if midEval.ClearsAllTargets then
                                        validL <- midL
                                    else
                                        invalidL <- midL

                    match bestValid with
                    | Some solved -> Ok(toSolved parsedTargets solved)
                    | None ->
                        let fallback =
                            match bestFallback with
                            | Some fb -> fb
                            | None -> initial

                        let lastTarget = parsedTargets.Length - 1

                        let diagnostics =
                            [ for i = 0 to lastTarget do
                                  let bgHex, _, req = parsedTargets[i]

                                  { BackgroundHex = bgHex
                                    RequiredRatio = req
                                    BestAchievedRatio = fallback.Ratios[i] } ]

                        Error
                            { Preferred = preferred
                              LightnessEnvelope = lightness
                              ChromaEnvelope = chroma
                              Targets = diagnostics
                              BestCandidateHex = fallback.Hex
                              BestWorstRatio = fallback.WorstRatio
                              Reason = formatUnsatisfiableReason lightness chroma diagnostics fallback.ClearsChromaMin }

    /// Solve for the nearest in-gamut colour clearing every `ContrastTarget` and return its
    /// canonical lowercase `#rrggbb` string.
    let solveHex
        (preferred: Oklch)
        (lightness: LightnessEnvelope)
        (chroma: ChromaEnvelope)
        (targets: ContrastTarget list)
        : Result<string, UnsatisfiableConstraint> =
        solve preferred lightness chroma targets |> Result.map _.Hex

    /// Parse `preferredHex` (`#rrggbb` / `#rrggbbaa`) into `Oklch` and run `solve`.
    let solveFromHex
        (preferredHex: string)
        (lightness: LightnessEnvelope)
        (chroma: ChromaEnvelope)
        (targets: ContrastTarget list)
        : Result<SolvedColour, UnsatisfiableConstraint> =
        match Oklch.tryFromHex preferredHex with
        | Some pref -> solve pref lightness chroma targets
        | None ->
            let dummy = { L = 0.5; C = 0.0; H = 0.0 }

            Error
                { Preferred = dummy
                  LightnessEnvelope = lightness
                  ChromaEnvelope = chroma
                  Targets =
                    targets
                    |> List.map (fun t ->
                        { BackgroundHex = t.BackgroundHex
                          RequiredRatio = t.MinRatio
                          BestAchievedRatio = 0.0 })
                  BestCandidateHex = "#000000"
                  BestWorstRatio = 0.0
                  Reason = sprintf "Preferred colour '%s' is not a valid #rrggbb or #rrggbbaa hex colour." preferredHex }
