namespace Fuaran.UI.ColourDesigner

/// Configuration for categorical chart series validation and `k!` series-order optimisation.
type SeriesOptimiserOptions =
    { AllPairsFloor: float
      AdjacentNormalFloor: float
      AdjacentCvdFloor: float
      CvdModes: VisionMode list }

/// An unordered pair of 1-based categorical series slots whose perceptual distance falls
/// below `AllPairsFloor`.
type AllPairsViolation =
    { SlotA: int
      HexA: string
      SlotB: int
      HexB: string
      NormalDeltaE: float
      WorstVisionDeltaE: float }

/// Result of exhaustive `k!` (`k <= 8`, up to `8! = 40,320`) categorical series-order optimisation.
type SeriesOptimisationResult =
    { OrderedHex: string list
      OrderedIndices: int list
      PermutationsEvaluated: int
      MinAdjacentWorstVisionDeltaE: float
      MinAdjacentNormalDeltaE: float
      MinAdjacentCvdDeltaE: float
      MeanAdjacentNormalDeltaE: float
      MinAllPairsNormalDeltaE: float
      MinAllPairsWorstVisionDeltaE: float
      AllPairsFloorPassed: bool
      AllPairsViolations: AllPairsViolation list
      ChartPaletteFindings: Fuaran.UI.ChartPalette.PaletteFinding list }

/// Classification of an analytical colour ramp (promoted to `Fuaran.UI.ThemeManifest.RampKind`).
type RampKind = Fuaran.UI.ThemeManifest.RampKind

/// Specification for a monotone-lightness multi-hue quadratic OKLab Bezier sequential ramp.
type SequentialRampSpec =
    { Stops: int
      Start: Oklch
      Control: Oklch option
      End: Oklch
      LabelHex: string }

/// Specification for an odd-stop, neutral-midpoint, perceptually symmetric diverging ramp.
type DivergingRampSpec =
    { Stops: int
      LowPole: Oklch
      Midpoint: Oklch
      HighPole: Oklch
      MaxMidpointChroma: float
      LabelHex: string }

/// Verified `#rrggbb` ramp stops and perceptual diagnostics produced by
/// `AnalyticalPalettes.generateSequentialRamp` or `generateDivergingRamp`.
type GeneratedRamp =
    { Kind: RampKind
      StopsHex: string list
      LabelHex: string
      AdjacentNormalDeltaEs: float list
      AdjacentWorstCvdDeltaEs: float list
      MinLabelContrast: float
      IsLightnessMonotone: bool
      IsMidpointNeutral: bool
      MaxWingSymmetryDrift: float }

/// Categorical chart palette validator with exhaustive `8! = 40,320` series-order optimisation,
/// plus sequential monotone-lightness Bezier and diverging neutral-midpoint symmetric ramp generators.
module AnalyticalPalettes =

    /// Default all-pairs perceptual separation floor (`OKLab DeltaE * 100 >= 10.0`).
    [<Literal>]
    let DefaultAllPairsDeltaEFloor = 10.0

    /// Maximum categorical series slots (`8`, matching `Fuaran.UI.ChartPalette.MaxSlots`).
    [<Literal>]
    let MaxCategoricalSeries = 8

    /// Default maximum chroma (`0.02`) permitted on the centre stop of a diverging ramp.
    [<Literal>]
    let DefaultMaxMidpointChroma = 0.02

    [<Literal>]
    let private ArcSamples = 128

    [<Literal>]
    let private TieEpsilon = 1e-9

    /// Default categorical optimiser settings calibrated to `Fuaran.UI.ChartPalette`.
    let defaultSeriesOptimiserOptions: SeriesOptimiserOptions =
        { AllPairsFloor = DefaultAllPairsDeltaEFloor
          AdjacentNormalFloor = Fuaran.UI.ChartPalette.NormalVisionFloor
          AdjacentCvdFloor = Fuaran.UI.ChartPalette.CvdFloor
          CvdModes = Cvd.protanDeutanModes }

    // Iterative lexicographic next-permutation in place over `perm[0 .. k - 1]`.
    // Zero allocations, zero recursion, visits all k! permutations in canonical index order.
    let private nextPermutation (perm: int[]) (k: int) : bool =
        let mutable i = k - 2

        while i >= 0 && perm[i] >= perm[i + 1] do
            i <- i - 1

        if i < 0 then
            false
        else
            let pivot = perm[i]
            let mutable j = k - 1

            while perm[j] <= pivot do
                j <- j - 1

            perm[i] <- perm[j]
            perm[j] <- pivot

            let mutable left = i + 1
            let mutable right = k - 1

            while left < right do
                let tmp = perm[left]
                perm[left] <- perm[right]
                perm[right] <- tmp
                left <- left + 1
                right <- right - 1

            true

    /// Exhaustively search all `k!` (`1 <= k <= 8`, up to `8! = 40,320`) series permutations
    /// over precomputed `k x k` OKLab `DeltaE * 100` tables to maximise
    /// `min_adj DeltaE_worst-vision`, tie-breaking deterministically by `min_adj DeltaE_normal`,
    /// mean adjacent `DeltaE_normal`, and input order.
    let optimiseSeriesOrderWith
        (options: SeriesOptimiserOptions)
        (seriesHex: string list)
        : Result<SeriesOptimisationResult, string> =
        let hexArr = seriesHex |> List.toArray
        let k = hexArr.Length

        if k = 0 then
            Error "Categorical series palette is empty; supply between 1 and 8 #rrggbb colours."
        elif k > MaxCategoricalSeries then
            Error(
                sprintf
                    "Categorical series palette has %d colours; at most %d slots are supported."
                    k
                    MaxCategoricalSeries
            )
        else
            let srgbs = Array.zeroCreate<Srgb> k
            let canonicalHex = Array.zeroCreate<string> k
            let mutable parseError: string option = None
            let lastIdx = k - 1

            for i = 0 to lastIdx do
                if parseError.IsNone then
                    match Oklch.tryParseHex hexArr[i] with
                    | Some srgb ->
                        srgbs[i] <- srgb
                        canonicalHex[i] <- Oklch.toHex srgb
                    | None ->
                        parseError <-
                            Some(
                                sprintf
                                    "Series slot %d ('%s') is not a valid #rrggbb or #rrggbbaa hex colour."
                                    (i + 1)
                                    hexArr[i]
                            )

            match parseError with
            | Some err -> Error err
            | None ->
                if k = 1 then
                    let ordered = [ canonicalHex[0] ]

                    let findings =
                        ordered
                        |> List.map Fuaran.UI.Types.ColorVar.Hex
                        |> Fuaran.UI.ChartPalette.validateSeries

                    Ok
                        { OrderedHex = ordered
                          OrderedIndices = [ 0 ]
                          PermutationsEvaluated = 1
                          MinAdjacentWorstVisionDeltaE = 100.0
                          MinAdjacentNormalDeltaE = 100.0
                          MinAdjacentCvdDeltaE = 100.0
                          MeanAdjacentNormalDeltaE = 100.0
                          MinAllPairsNormalDeltaE = 100.0
                          MinAllPairsWorstVisionDeltaE = 100.0
                          AllPairsFloorPassed = true
                          AllPairsViolations = []
                          ChartPaletteFindings = findings }
                else
                    let cvdModes =
                        if options.CvdModes.IsEmpty then
                            Cvd.protanDeutanModes |> List.toArray
                        else
                            options.CvdModes |> List.toArray

                    let cvdCount = cvdModes.Length
                    let lastCvd = cvdCount - 1

                    // Precompute OKLab coordinates once for Normal and each CVD mode.
                    let normalLabs = Array.zeroCreate<Oklab> k
                    let cvdLabs = Array.zeroCreate<Oklab> (cvdCount * k)

                    for i = 0 to lastIdx do
                        normalLabs[i] <- Cvd.simulateOklab VisionMode.Normal srgbs[i]

                        for mi = 0 to lastCvd do
                            cvdLabs[mi * k + i] <- Cvd.simulateOklab cvdModes[mi] srgbs[i]

                    // Precompute flat k x k distance tables once before permutation search.
                    let normalDist = Array.zeroCreate<float> (k * k)
                    let worstCvdDist = Array.zeroCreate<float> (k * k)
                    let worstVisionDist = Array.zeroCreate<float> (k * k)
                    let mutable minAllPairsNormal = infinity
                    let mutable minAllPairsWorst = infinity
                    let violations = ResizeArray<AllPairsViolation>()
                    let lastOuter = k - 2

                    for i = 0 to lastOuter do
                        for j = i + 1 to lastIdx do
                            let dNorm = Cvd.deltaEOklab normalLabs[i] normalLabs[j]
                            let mutable dCvd = Cvd.deltaEOklab cvdLabs[i] cvdLabs[j]

                            for mi = 1 to lastCvd do
                                let row = mi * k
                                let d = Cvd.deltaEOklab cvdLabs[row + i] cvdLabs[row + j]

                                if d < dCvd then
                                    dCvd <- d

                            let dWorst = min dNorm dCvd
                            let ij = i * k + j
                            let ji = j * k + i
                            normalDist[ij] <- dNorm
                            normalDist[ji] <- dNorm
                            worstCvdDist[ij] <- dCvd
                            worstCvdDist[ji] <- dCvd
                            worstVisionDist[ij] <- dWorst
                            worstVisionDist[ji] <- dWorst

                            if dNorm < minAllPairsNormal then
                                minAllPairsNormal <- dNorm

                            if dWorst < minAllPairsWorst then
                                minAllPairsWorst <- dWorst

                            if dNorm < options.AllPairsFloor then
                                violations.Add
                                    { SlotA = i + 1
                                      HexA = canonicalHex[i]
                                      SlotB = j + 1
                                      HexB = canonicalHex[j]
                                      NormalDeltaE = dNorm
                                      WorstVisionDeltaE = dWorst }

                    let perm = Array.init k id
                    let bestPerm = Array.init k id
                    let mutable bestMinWorst = -1.0
                    let mutable bestMinNorm = -1.0
                    let mutable bestSumNorm = -1.0
                    let mutable permCount = 0
                    let mutable keepGoing = true
                    let lastEdge = k - 2

                    while keepGoing do
                        permCount <- permCount + 1
                        let mutable minWorst = infinity
                        let mutable minNorm = infinity
                        let mutable sumNorm = 0.0
                        let mutable edge = 0
                        let pruneFloor = bestMinWorst - TieEpsilon

                        while edge <= lastEdge && minWorst >= pruneFloor do
                            let idx = perm[edge] * k + perm[edge + 1]
                            let w = worstVisionDist[idx]
                            let n = normalDist[idx]

                            if w < minWorst then
                                minWorst <- w

                            if n < minNorm then
                                minNorm <- n

                            sumNorm <- sumNorm + n
                            edge <- edge + 1

                        if edge > lastEdge then
                            let isBetter =
                                if minWorst > bestMinWorst + TieEpsilon then
                                    true
                                elif abs (minWorst - bestMinWorst) <= TieEpsilon then
                                    if minNorm > bestMinNorm + TieEpsilon then
                                        true
                                    elif abs (minNorm - bestMinNorm) <= TieEpsilon then
                                        sumNorm > bestSumNorm + TieEpsilon
                                    else
                                        false
                                else
                                    false

                            if isBetter then
                                bestMinWorst <- minWorst
                                bestMinNorm <- minNorm
                                bestSumNorm <- sumNorm

                                for copyIdx = 0 to lastIdx do
                                    bestPerm[copyIdx] <- perm[copyIdx]

                        keepGoing <- nextPermutation perm k

                    let mutable bestMinCvd = infinity

                    for edge = 0 to lastEdge do
                        let cDist = worstCvdDist[bestPerm[edge] * k + bestPerm[edge + 1]]

                        if cDist < bestMinCvd then
                            bestMinCvd <- cDist

                    let orderedIndices =
                        [ for i = 0 to lastIdx do
                              yield bestPerm[i] ]

                    let orderedHex =
                        [ for i = 0 to lastIdx do
                              yield canonicalHex[bestPerm[i]] ]

                    let chartFindings =
                        orderedHex
                        |> List.map Fuaran.UI.Types.ColorVar.Hex
                        |> Fuaran.UI.ChartPalette.validateSeries

                    let lastViolation = violations.Count - 1

                    let violationList =
                        [ for i = 0 to lastViolation do
                              yield violations[i] ]

                    Ok
                        { OrderedHex = orderedHex
                          OrderedIndices = orderedIndices
                          PermutationsEvaluated = permCount
                          MinAdjacentWorstVisionDeltaE = bestMinWorst
                          MinAdjacentNormalDeltaE = bestMinNorm
                          MinAdjacentCvdDeltaE = bestMinCvd
                          MeanAdjacentNormalDeltaE = bestSumNorm / float (k - 1)
                          MinAllPairsNormalDeltaE = minAllPairsNormal
                          MinAllPairsWorstVisionDeltaE = minAllPairsWorst
                          AllPairsFloorPassed = violationList.IsEmpty
                          AllPairsViolations = violationList
                          ChartPaletteFindings = chartFindings }

    /// Exhaustively optimise categorical series order (`2 <= k <= 8`) under `defaultSeriesOptimiserOptions`.
    let optimiseSeriesOrder (seriesHex: string list) : Result<SeriesOptimisationResult, string> =
        optimiseSeriesOrderWith defaultSeriesOptimiserOptions seriesHex

    /// Test whether a sequence of `#rrggbb` ramp stops has strictly monotone OKLCH lightness
    /// (either strictly increasing or strictly decreasing across all stops).
    let isLightnessMonotone (stopsHex: string list) : bool =
        let parsed = stopsHex |> List.choose Oklch.tryFromHex |> List.toArray
        let n = parsed.Length

        if n <> stopsHex.Length || n < 2 then
            false
        else
            let mutable allIncreasing = true
            let mutable allDecreasing = true
            let lastPair = n - 2

            for i = 0 to lastPair do
                let diff = parsed[i + 1].L - parsed[i].L

                if diff <= 1e-4 then
                    allIncreasing <- false

                if diff >= -1e-4 then
                    allDecreasing <- false

            allIncreasing || allDecreasing

    /// Test whether an odd-length `#rrggbb` ramp has a near-achromatic neutral centre stop
    /// (`C <= maxChroma`).
    let isMidpointNeutral (maxChroma: float) (stopsHex: string list) : bool =
        let arr = stopsHex |> List.toArray
        let n = arr.Length

        if n < 3 || n % 2 = 0 then
            false
        else
            match Oklch.tryFromHex arr[n / 2] with
            | Some mid -> mid.C <= maxChroma + 1e-4
            | None -> false

    // Reparameterise an OKLab curve by cumulative worst-vision (normal + protan + deutan)
    // perceptual arc length so red-green confusion segments never starve adjacent steps under CVD.
    let private sampleArcLengthCurve (evalAt: float -> Oklab) (stopCount: int) : string list =
        let samples = Array.zeroCreate<Oklab> (ArcSamples + 1)
        let srgbSamples = Array.zeroCreate<Srgb> (ArcSamples + 1)
        let cumDist = Array.zeroCreate<float> (ArcSamples + 1)

        for i = 0 to ArcSamples do
            let t = float i / float ArcSamples
            let rawLab = evalAt t
            let mappedLch = rawLab |> Oklch.oklabToOklch |> Gamut.mapToSrgbGamut
            let mappedLab = Oklch.oklchToOklab mappedLch
            let mappedSrgb = Oklch.toUnclippedSrgb mappedLch |> Gamut.clampSrgb

            samples[i] <- mappedLab
            srgbSamples[i] <- mappedSrgb

            if i > 0 then
                let dNorm = Cvd.deltaEOklab samples[i - 1] mappedLab

                let _, dCvd =
                    Cvd.worstVisionDeltaE Cvd.protanDeutanModes srgbSamples[i - 1] mappedSrgb

                cumDist[i] <- cumDist[i - 1] + min dNorm dCvd

        let totalDist = cumDist[ArcSamples]
        let lastStop = stopCount - 1

        [ for s = 0 to lastStop do
              if s = 0 then
                  yield samples[0] |> Oklch.oklabToOklch |> Gamut.toHex
              elif s = lastStop then
                  yield samples[ArcSamples] |> Oklch.oklabToOklch |> Gamut.toHex
              else
                  let targetDist = totalDist * (float s / float lastStop)
                  let mutable idx = 0

                  while idx < ArcSamples - 1 && cumDist[idx + 1] < targetDist do
                      idx <- idx + 1

                  let segStart = cumDist[idx]
                  let segLen = cumDist[idx + 1] - segStart

                  let alpha =
                      if segLen <= 1e-12 then
                          0.0
                      else
                          (targetDist - segStart) / segLen

                  let a = samples[idx]
                  let b = samples[idx + 1]

                  let interp =
                      { L = a.L + alpha * (b.L - a.L)
                        A = a.A + alpha * (b.A - a.A)
                        B = a.B + alpha * (b.B - a.B) }

                  yield interp |> Oklch.oklabToOklch |> Gamut.toHex ]

    let private shortestMidHue (hueA: float) (hueB: float) : float =
        let a = Oklch.normalizeHue hueA
        let b = Oklch.normalizeHue hueB
        let mutable delta = b - a

        if delta > 180.0 then
            delta <- delta - 360.0
        elif delta < -180.0 then
            delta <- delta + 360.0

        Oklch.normalizeHue (a + 0.5 * delta)

    let private measureRampDiagnostics
        (kind: RampKind)
        (maxMidpointChroma: float)
        (stopsHex: string list)
        (labelSrgb: Srgb)
        (labelHex: string)
        : GeneratedRamp =
        let srgbs = stopsHex |> List.choose Oklch.tryParseHex |> List.toArray

        let n = srgbs.Length
        let lastPair = n - 2

        let normalSteps =
            [ for i = 0 to lastPair do
                  yield Cvd.deltaE VisionMode.Normal srgbs[i] srgbs[i + 1] ]

        let cvdSteps =
            [ for i = 0 to lastPair do
                  let _, d = Cvd.worstVisionDeltaE Cvd.protanDeutanModes srgbs[i] srgbs[i + 1]
                  yield d ]

        let mutable minContrast = infinity
        let lastIdx = n - 1

        for i = 0 to lastIdx do
            let c = Oklch.contrastRatio srgbs[i] labelSrgb

            if c < minContrast then
                minContrast <- c

        let symmetryDrift =
            match kind with
            | RampKind.Sequential -> 0.0
            | RampKind.Diverging ->
                let stepArr = normalSteps |> List.toArray
                let m = stepArr.Length / 2
                let lastWing = m - 1
                let mutable maxDrift = 0.0

                for w = 0 to lastWing do
                    let leftStep = stepArr[m - 1 - w]
                    let rightStep = stepArr[m + w]
                    let drift = abs (leftStep - rightStep)

                    if drift > maxDrift then
                        maxDrift <- drift

                maxDrift

        { Kind = kind
          StopsHex = stopsHex
          LabelHex = labelHex
          AdjacentNormalDeltaEs = normalSteps
          AdjacentWorstCvdDeltaEs = cvdSteps
          MinLabelContrast = minContrast
          IsLightnessMonotone = isLightnessMonotone stopsHex
          IsMidpointNeutral = isMidpointNeutral maxMidpointChroma stopsHex
          MaxWingSymmetryDrift = symmetryDrift }

    /// Build a certified light-surface sequential ramp specification (`2 <= stops <= 9`,
    /// dark value-label ink `#000000`, clearing `ChartPalette.validateRamp`).
    let defaultLightSequentialSpec (stops: int) (startHue: float) (endHue: float) : SequentialRampSpec =
        let midH = shortestMidHue startHue endHue
        let labelHex = "#000000"

        let endPole =
            match
                ContrastSolver.solve
                    { L = 0.50; C = 0.16; H = endHue }
                    { Min = 0.48; Max = 0.68 }
                    { Min = 0.08; Max = 0.18 }
                    [ { BackgroundHex = labelHex
                        MinRatio = 4.65 } ]
            with
            | Ok solved -> solved.Oklch
            | Error _ -> { L = 0.58; C = 0.145; H = endHue }

        let midL = 0.5 * (0.97 + endPole.L)

        { Stops = stops
          Start = Gamut.mapToSrgbGamut { L = 0.97; C = 0.115; H = startHue }
          Control = Some { L = midL; C = 0.155; H = midH }
          End = endPole
          LabelHex = labelHex }

    /// Build a certified dark-surface sequential ramp specification (`2 <= stops <= 9`,
    /// light value-label ink `#ffffff`, clearing `ChartPalette.validateRamp`).
    let defaultDarkSequentialSpec (stops: int) (startHue: float) (endHue: float) : SequentialRampSpec =
        let midH = shortestMidHue startHue endHue
        let labelHex = "#ffffff"

        let endPole =
            match
                ContrastSolver.solve
                    { L = 0.60; C = 0.15; H = endHue }
                    { Min = 0.42; Max = 0.60 }
                    { Min = 0.08; Max = 0.18 }
                    [ { BackgroundHex = labelHex
                        MinRatio = 4.65 } ]
            with
            | Ok solved -> solved.Oklch
            | Error _ -> { L = 0.54; C = 0.135; H = endHue }

        let midL = 0.5 * (0.12 + endPole.L)

        { Stops = stops
          Start = { L = 0.12; C = 0.040; H = startHue }
          Control = Some { L = midL; C = 0.125; H = midH }
          End = endPole
          LabelHex = labelHex }

    /// Generate a monotone-lightness multi-hue quadratic OKLab Bezier sequential ramp,
    /// arc-length-parameterised for uniform perceptual step size and verified against
    /// `Fuaran.UI.ChartPalette.validateRamp`.
    let generateSequentialRamp (spec: SequentialRampSpec) : Result<GeneratedRamp, string list> =
        if spec.Stops < 2 || spec.Stops > Fuaran.UI.ChartPalette.MaxRampStops then
            Error
                [ sprintf
                      "Sequential ramp stop count %d must lie between 2 and %d."
                      spec.Stops
                      Fuaran.UI.ChartPalette.MaxRampStops ]
        else
            match Oklch.tryParseHex spec.LabelHex with
            | None -> Error [ sprintf "Sequential ramp label '%s' is not a valid #rrggbb hex colour." spec.LabelHex ]
            | Some labelSrgb ->
                let canonicalLabel = Oklch.toHex labelSrgb
                let startMapped = Gamut.mapToSrgbGamut spec.Start
                let endMapped = Gamut.mapToSrgbGamut spec.End
                let lSpan = abs (endMapped.L - startMapped.L)

                if lSpan < 0.05 then
                    Error
                        [ sprintf
                              "Sequential ramp endpoints must differ in OKLCH lightness by at least 0.05 (got %.3f and %.3f)."
                              startMapped.L
                              endMapped.L ]
                else
                    let p0 = Oklch.oklchToOklab startMapped
                    let p2 = Oklch.oklchToOklab endMapped
                    let loL = min p0.L p2.L + 0.15 * lSpan
                    let hiL = max p0.L p2.L - 0.15 * lSpan

                    let ctrlMapped =
                        match spec.Control with
                        | Some ctrl ->
                            let clampedL = max loL (min hiL ctrl.L)
                            Gamut.mapToSrgbGamut { ctrl with L = clampedL }
                        | None ->
                            let midL = 0.5 * (p0.L + p2.L)
                            let midH = shortestMidHue startMapped.H endMapped.H
                            let midC = max startMapped.C endMapped.C
                            Gamut.mapToSrgbGamut { L = midL; C = midC; H = midH }

                    let p1 = Oklch.oklchToOklab ctrlMapped

                    let evalBezier (t: float) : Oklab =
                        let u = 1.0 - t
                        let w0 = u * u
                        let w1 = 2.0 * u * t
                        let w2 = t * t

                        { L = w0 * p0.L + w1 * p1.L + w2 * p2.L
                          A = w0 * p0.A + w1 * p1.A + w2 * p2.A
                          B = w0 * p0.B + w1 * p1.B + w2 * p2.B }

                    let stopsHex = sampleArcLengthCurve evalBezier spec.Stops

                    let chartFindings =
                        Fuaran.UI.ChartPalette.validateRamp "sequential" false stopsHex canonicalLabel

                    let errors =
                        [ if not (isLightnessMonotone stopsHex) then
                              yield "Generated sequential ramp stops are not strictly monotone in OKLCH lightness."
                          for f in chartFindings do
                              yield Fuaran.UI.ChartPalette.describe f ]

                    if errors.IsEmpty then
                        Ok(
                            measureRampDiagnostics
                                RampKind.Sequential
                                DefaultMaxMidpointChroma
                                stopsHex
                                labelSrgb
                                canonicalLabel
                        )
                    else
                        Error errors

    /// Build a certified light-surface diverging ramp specification (`stops` odd in `3..9`,
    /// warm-neutral midpoint, dark value-label ink `#111111`, clearing `ChartPalette.validateRamp`).
    let defaultLightDivergingSpec (stops: int) (lowHue: float) (highHue: float) : DivergingRampSpec =
        { Stops = stops
          LowPole = { L = 0.60; C = 0.135; H = lowHue }
          Midpoint = { L = 0.95; C = 0.006; H = 85.0 }
          HighPole = { L = 0.60; C = 0.135; H = highHue }
          MaxMidpointChroma = DefaultMaxMidpointChroma
          LabelHex = "#111111" }

    /// Build a certified dark-surface diverging ramp specification (`stops` odd in `3..9`,
    /// dark-neutral midpoint, light value-label ink `#ffffff`, clearing `ChartPalette.validateRamp`).
    let defaultDarkDivergingSpec (stops: int) (lowHue: float) (highHue: float) : DivergingRampSpec =
        { Stops = stops
          LowPole = { L = 0.54; C = 0.130; H = lowHue }
          Midpoint = { L = 0.18; C = 0.006; H = 85.0 }
          HighPole = { L = 0.54; C = 0.130; H = highHue }
          MaxMidpointChroma = DefaultMaxMidpointChroma
          LabelHex = "#ffffff" }

    /// Generate an odd-stop, neutral-midpoint, perceptually symmetric diverging ramp in OKLab,
    /// balancing wing excursions and verifying `Fuaran.UI.ChartPalette.validateRamp` (including
    /// `>= 4.5:1` label contrast on every stop).
    let generateDivergingRamp (spec: DivergingRampSpec) : Result<GeneratedRamp, string list> =
        if
            spec.Stops < 3
            || spec.Stops > Fuaran.UI.ChartPalette.MaxRampStops
            || spec.Stops % 2 = 0
        then
            Error
                [ sprintf
                      "Diverging ramp stop count %d must be an odd integer between 3 and %d."
                      spec.Stops
                      Fuaran.UI.ChartPalette.MaxRampStops ]
        else
            match Oklch.tryParseHex spec.LabelHex with
            | None -> Error [ sprintf "Diverging ramp label '%s' is not a valid #rrggbb hex colour." spec.LabelHex ]
            | Some labelSrgb ->
                let canonicalLabel = Oklch.toHex labelSrgb
                let midMapped = Gamut.mapToSrgbGamut spec.Midpoint

                if midMapped.C > spec.MaxMidpointChroma + 1e-4 then
                    Error
                        [ sprintf
                              "Diverging ramp midpoint chroma %.4f exceeds maximum neutral midpoint chroma %.4f."
                              midMapped.C
                              spec.MaxMidpointChroma ]
                else
                    let lowInitial = Gamut.mapToSrgbGamut spec.LowPole
                    let highInitial = Gamut.mapToSrgbGamut spec.HighPole
                    // Match wing chroma to the tighter sRGB gamut bound so left and right poles
                    // carry symmetric OKLab excursion from the neutral midpoint.
                    let sharedChroma = min lowInitial.C highInitial.C
                    let lowPole = Gamut.mapToSrgbGamut { lowInitial with C = sharedChroma }
                    let highPole = Gamut.mapToSrgbGamut { highInitial with C = sharedChroma }

                    let pLow = Oklch.oklchToOklab lowPole
                    let pMid = Oklch.oklchToOklab midMapped
                    let pHigh = Oklch.oklchToOklab highPole

                    let wingStops = (spec.Stops + 1) / 2

                    let leftWing =
                        sampleArcLengthCurve
                            (fun t ->
                                { L = pLow.L + t * (pMid.L - pLow.L)
                                  A = pLow.A + t * (pMid.A - pLow.A)
                                  B = pLow.B + t * (pMid.B - pLow.B) })
                            wingStops

                    let rightWing =
                        sampleArcLengthCurve
                            (fun t ->
                                { L = pMid.L + t * (pHigh.L - pMid.L)
                                  A = pMid.A + t * (pHigh.A - pMid.A)
                                  B = pMid.B + t * (pHigh.B - pMid.B) })
                            wingStops

                    let midHex = Gamut.toHex midMapped
                    let leftArr = leftWing |> List.toArray
                    let rightArr = rightWing |> List.toArray
                    let half = wingStops - 1
                    let lastLeft = half - 1

                    let stopsHex =
                        [ for i = 0 to lastLeft do
                              yield leftArr[i]
                          yield midHex
                          for i = 1 to half do
                              yield rightArr[i] ]

                    let chartFindings =
                        Fuaran.UI.ChartPalette.validateRamp "diverging" true stopsHex canonicalLabel

                    let errors =
                        [ if not (isMidpointNeutral spec.MaxMidpointChroma stopsHex) then
                              yield "Generated diverging ramp centre stop is not neutral within MaxMidpointChroma."
                          for f in chartFindings do
                              yield Fuaran.UI.ChartPalette.describe f ]

                    if errors.IsEmpty then
                        Ok(
                            measureRampDiagnostics
                                RampKind.Diverging
                                spec.MaxMidpointChroma
                                stopsHex
                                labelSrgb
                                canonicalLabel
                        )
                    else
                        Error errors
