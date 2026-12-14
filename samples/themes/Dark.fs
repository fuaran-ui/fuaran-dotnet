module Fuaran.Samples.Themes.Dark

// ============================================================================
//  Sample theme — dark mode.
//
//  Dark-mode variant of `Fuaran.UI.Defaults.theme`. Inverts the surface
//  + foreground tones; keeps brand / success / warning / critical / info
//  hues in the same OKLCH neighbourhood but at lower lightness so
//  borders stay visible against dark backgrounds. Dimensions (spacing,
//  font scale, radius, button size, border width) are unchanged — the
//  density story is the same in either mode.
//
//  Consume via `Render.renderWithTheme Fuaran.Samples.Themes.Dark.theme
//  sources dispatch node` to mount this bundle at the renderer root.
// ============================================================================

open Fuaran.UI
open Fuaran.UI.Types

let theme: Theme =
    let stop (bg: string) (fg: string) (border: string) (solidBg: string) : ToneStops =
        { Background = ColorVar.Hex bg
          Foreground = ColorVar.Hex fg
          Border = ColorVar.Hex border
          OutlineBorder = ColorVar.Hex border
          SolidBackground = ColorVar.Hex solidBg
          OnSolid = ColorVar.Hex "#ffffff" }

    { Defaults.theme with
        Surfaces =
            { Defaults.surfaces with
                SurfaceBg = ColorVar.Hex "#0f172a"
                SurfaceInk = ColorVar.Hex "#f1f5f9"
                SurfaceSecondaryInk = ColorVar.Hex "#94a3b8"
                SurfaceMutedInk = ColorVar.Hex "#94a3b8"
                SurfaceRule = ColorVar.Hex "#334155"
                SurfaceControlBorder = ColorVar.Hex "#475569"
                SelectionBg = ColorVar.Hex "#1e3a8a"
                SelectionFg = ColorVar.Hex "#93c5fd"
                SelectionIndicator = ColorVar.Hex "#3b82f6" }
        Tones =
            { Default = stop "#0f172a" "#f1f5f9" "#334155" "#334155"
              Subdued = stop "#1e293b" "#94a3b8" "#475569" "#475569"
              Brand = stop "#1e3a8a" "#93c5fd" "#3b82f6" "#1d4ed8"
              Success = stop "#064e3b" "#6ee7b7" "#10b981" "#047857"
              Warning = stop "#78350f" "#fcd34d" "#f59e0b" "#b45309"
              Critical = stop "#7f1d1d" "#fca5a5" "#ef4444" "#b91c1c"
              Info = stop "#1e3a8a" "#93c5fd" "#3b82f6" "#1e40af" } }
