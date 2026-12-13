# `Fuaran.UI.ColourDesigner`

Fable-portable perceptual colour-math, gamut-mapping, contrast-solving, colour-vision-deficiency (CVD) simulation, and analytical chart palette optimisation for Fuaran UI design languages and DTCG theme manifests.

Licensed under **Apache-2.0**. Ships F# sources under `fable/` so `.NET 10` servers, CLI tools, and Fable browser applications evaluate identical colour mathematics bit-for-bit.

## Modules

- **`Oklch`** (`Srgb`, `LinearRgb`, `Oklab`, `Oklch`) — Bjorn Ottosson reference sRGB ↔ Linear RGB ↔ OKLab ↔ OKLCH conversions, `#rrggbb` / `#rrggbbaa` hex parsing and canonical lowercase `#rrggbb` formatting, and WCAG 2.x relative luminance and contrast ratio (delegating to `Fuaran.UI.ChartPalette` so Layer-0 `Fuaran.UI`, `Fuaran.UI.ThemeManifest`, and `Fuaran.UI.ColourDesigner` share one formula).
- **`Gamut`** — Deterministic binary-search chroma-reduction gamut mapping in OKLCH (`\epsilon = 10^{-5}`), clamping lightness `L` to `[0, 1]` and reducing `C` at fixed `(L, H)` until inside the sRGB `[0, 1]^3` cube without the hue shifts caused by naive per-channel RGB clipping.
- **`ContrastSolver`** (`LightnessEnvelope`, `ChromaEnvelope`, `ContrastTarget`, `SolvedColour`, `UnsatisfiableConstraint`) — Deterministic solver finding the nearest in-gamut colour inside `(L_min..L_max, C_min..C_max)` whose quantized `#rrggbb` output satisfies WCAG contrast floors (`4.5:1`, `7.0:1`, `3.0:1`) against one or more background surfaces, or returning a typed `UnsatisfiableConstraint` diagnostic naming the conflicting targets and bounds.
- **`Cvd`** (`VisionMode`, `PairDistance`, `PerceptualSeparationResult`) — Machado, Oliveira & Fernandes (2009) severity-1.0 linear-RGB matrices for protanopia, deuteranopia, and tritanopia, pairwise OKLab `\Delta E \times 100` distance evaluation, and `Brand` vs `Critical` perceptual separation checks (flagging red/burgundy `345-35 deg` hue collisions below `\Delta E = 18.0` and WCAG 1.4.1 non-colour redundancy requirements).
- **`AnalyticalPalettes`** — Categorical series validator and exhaustive `k!` (`k <= 8`, up to `8! = 40,320`) series-order permutation optimiser over precomputed `k x k` normal and CVD `\Delta E \times 100` tables (maximising `\min_{\text{adj}} \Delta E_{\text{worst-vision}}` subject to all-pairs `\Delta E \ge 10.0` and `Fuaran.UI.ChartPalette.validateSeries`), plus monotone-lightness multi-hue OKLab Bezier sequential ramps and odd-stop neutral-midpoint perceptually symmetric diverging ramps certified by `Fuaran.UI.ChartPalette.validateRamp`.

## Dependencies

References only `FSharp.Core`, `Fuaran.Core.Wire`, `Fuaran.UI`, and `Fuaran.UI.ThemeManifest`. Layer-0 `Fuaran.UI` and `Fuaran.UI.Renderer` take zero dependency on `Fuaran.UI.ColourDesigner`.
