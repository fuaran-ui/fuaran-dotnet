module Fuaran.Samples.Themes.HighContrast

// ============================================================================
//  Sample theme — high-contrast / WCAG-AAA accessibility variant.
//
//  Maximises foreground / background contrast for users with low vision or
//  in glare-heavy environments. Every tone uses pure black foreground on a
//  near-white background (or pure white on black for `Default`) so contrast
//  ratios reach the WCAG-AAA threshold of 7:1 for normal text. Borders are
//  thicker (3px) and emphasised; radii are smaller (3px) so component
//  edges read crisply.
//
//  Note: this is an illustrative starting point — final WCAG-AAA conformance
//  always requires per-component contrast verification in the actual UI
//  context. See `https://www.w3.org/TR/WCAG22/#contrast-enhanced`.
//
//  Consume via `Render.renderWithTheme
//  Fuaran.Samples.Themes.HighContrast.theme sources dispatch node`.
// ============================================================================

open Fuaran.UI
open Fuaran.UI.Types

let theme: Theme =
    let stop (bg: string) (fg: string) (border: string) (solidBg: string) (onSolid: string) : ToneStops =
        { Background = ColorVar.Hex bg
          Foreground = ColorVar.Hex fg
          Border = ColorVar.Hex border
          OutlineBorder = ColorVar.Hex border
          SolidBackground = ColorVar.Hex solidBg
          OnSolid = ColorVar.Hex onSolid }

    { Defaults.theme with
        Surfaces =
            { Defaults.surfaces with
                SurfaceBg = ColorVar.Hex "#000000"
                SurfaceInk = ColorVar.Hex "#ffffff"
                SurfaceSecondaryInk = ColorVar.Hex "#e6e6e6"
                SurfaceMutedInk = ColorVar.Hex "#e6e6e6"
                SurfaceRule = ColorVar.Hex "#ffffff"
                SurfaceControlBorder = ColorVar.Hex "#ffffff" }
        Tones =
            { Default = stop "#000000" "#ffffff" "#ffffff" "#ffffff" "#000000"
              Subdued = stop "#1a1a1a" "#e6e6e6" "#cccccc" "#cccccc" "#000000"
              Brand = stop "#ffffff" "#000080" "#000080" "#000080" "#ffffff"
              Success = stop "#ffffff" "#006600" "#006600" "#006600" "#ffffff"
              Warning = stop "#ffffff" "#7a3a00" "#7a3a00" "#7a3a00" "#ffffff"
              Critical = stop "#ffffff" "#990000" "#990000" "#990000" "#ffffff"
              Info = stop "#ffffff" "#003366" "#003366" "#003366" "#ffffff" }
        Radius =
            { Sm = "3px"
              Md = "3px"
              Lg = "3px"
              Full = "9999px" }
        BorderWidth = "3px" }
