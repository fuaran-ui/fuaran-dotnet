module Fuaran.UI.Tests.ToneClassEmission

// ============================================================================
//  Tone-class emission contract.
//
//  The renderer emits semantic-style classes (`fuaran-tone-{tone}`,
//  `fuaran-role-{role}`, `fuaran-voice-{voice}`) on the node wrapper from
//  `Node.Style` (`Theme.className`), replacing the retired per-spec `BadgeVariant`
//  and per-spec tone classes under D79.
//
//  These tests pin the contract so a future regression (e.g. renaming
//  `Theme.toneVar`'s output, or adding a new `ToneVariant` case without updating
//  fuaran-reference.css) gets caught at CI time rather than at a customer demo.
//
//  The renderer's .NET-side `RenderedElement` is opaque so we can't snapshot the
//  rendered DOM here — same constraint as the
//  AccessibilityTests.fs projection. Instead we pin:
//    1. `Theme.toneVar` produces the documented suffix for each
//       `ToneVariant` case.
//    2. `Theme.className` against a default `SemanticStyle` emits
//       `fuaran-tone-{toneVar}` on the outer wrapper for every tone.
//
//  HOST-STYLING-CHECKLIST.md §4.1 is the documented contract this file
//  asserts against; the tests fail (and the contract changes intentionally)
//  whenever §4.1 needs updating.
// ============================================================================

open Expecto
open Fuaran.UI.Types
open Fuaran.UI
open Fuaran.UI.Renderer

// ─── Documented contract (mirrors HOST-STYLING-CHECKLIST.md §4.1) ──────────

/// Every `ToneVariant` case paired with the suffix the renderer is
/// contracted to emit. Mirrors HOST-STYLING-CHECKLIST.md §4.1's row labels.
let private allTones: (ToneVariant * string) list =
    [ ToneVariant.Default, "default"
      ToneVariant.Subdued, "subdued"
      ToneVariant.Brand, "brand"
      ToneVariant.Success, "success"
      ToneVariant.Warning, "warning"
      ToneVariant.Critical, "critical"
      ToneVariant.Info, "info" ]

let private defaultStyle: SemanticStyle = Defaults.style

[<Tests>]
let tests =
    testList
        "tone-class emission contract"
        [ // ── (1) Theme.toneVar is the canonical tone → suffix mapping ──────
          testList
              "Theme.toneVar — documented suffix per ToneVariant case"
              [ for (tone, expectedSuffix) in allTones ->
                    test (sprintf "ToneVariant.%A → %s" tone expectedSuffix) {
                        Expect.equal (Theme.toneVar tone) expectedSuffix "Theme.toneVar contract drift"
                    } ]

          // ── (2) Outer-wrapper fuaran-tone-{tone} via Theme.className ──────
          // Every Fuaran node renders inside a `Theme.className`-computed
          // wrapper carrying `fuaran-tone-{tone}`. The outer class is what
          // tone-cascading consumer rules (e.g. `.fuaran-tone-brand .fuaran-metric`)
          // hook against; pin its shape per ToneVariant case.
          testList
              "Outer wrapper carries fuaran-tone-{tone} for every ToneVariant"
              [ for (tone, expectedSuffix) in allTones ->
                    test (sprintf "Theme.className with Tone=%A includes fuaran-tone-%s" tone expectedSuffix) {
                        let className = Theme.className { defaultStyle with Tone = tone }

                        let expectedFragment = sprintf "fuaran-tone-%s" expectedSuffix

                        Expect.isTrue
                            (className.Contains expectedFragment)
                            (sprintf "expected outer wrapper '%s' to contain '%s'" className expectedFragment)
                    } ]

          // ── (5) Phase 147 — StyleRole / FontVoice class emission ──────────
          // The role/voice fragments append to the node className only when
          // non-default; a default style emits neither, so a tree authored
          // before the fields existed renders byte-identically.
          testList
              "Phase 147 — role/voice fragments append only when non-default"
              [ test "default style emits no fuaran-role-/fuaran-voice- fragment (byte-identical)" {
                    let className = Theme.className defaultStyle

                    Expect.equal
                        className
                        "fuaran-node fuaran-tone-default fuaran-weight-standard fuaran-emphasis-normal"
                        "default SemanticStyle must yield the exact pre-147 class string"
                }

                for (role, suffix) in
                    [ StyleRole.Eyebrow, "eyebrow"
                      StyleRole.Data, "data"
                      StyleRole.Lede, "lede"
                      StyleRole.Caption, "caption" ] do
                    test (sprintf "StyleRole.%A → fuaran-role-%s" role suffix) {
                        let className = Theme.className { defaultStyle with Role = role }

                        Expect.isTrue
                            (className.Contains(sprintf "fuaran-role-%s" suffix))
                            (sprintf "expected '%s' to contain 'fuaran-role-%s'" className suffix)
                    }

                for (voice, suffix) in [ FontVoice.Display, "display"; FontVoice.Structural, "structural" ] do
                    test (sprintf "FontVoice.%A → fuaran-voice-%s" voice suffix) {
                        let className = Theme.className { defaultStyle with Voice = voice }

                        Expect.isTrue
                            (className.Contains(sprintf "fuaran-voice-%s" suffix))
                            (sprintf "expected '%s' to contain 'fuaran-voice-%s'" className suffix)
                    }

                test "StyleRole.None / FontVoice.Default suffixes resolve to no fragment" {
                    Expect.equal (Theme.styleRoleVar StyleRole.None) None "StyleRole.None → no fragment"
                    Expect.equal (Theme.fontVoiceVar FontVoice.Default) None "FontVoice.Default → no fragment"
                } ]

          // ── (6) Phase 3158 — Appearance / SurfaceRole class emission ────────
          testList
              "Phase 3158 — appearance/surface fragments append only when non-Auto"
              [ test "Appearance.Auto / SurfaceRole.Auto resolve to no fragment" {
                    Expect.equal (Theme.appearanceVar Appearance.Auto) None "Appearance.Auto → no fragment"
                    Expect.equal (Theme.surfaceRoleVar SurfaceRole.Auto) None "SurfaceRole.Auto → no fragment"
                }

                for (appearance, suffix) in
                    [ Appearance.Plain, "plain"
                      Appearance.Subtle, "subtle"
                      Appearance.Outline, "outline"
                      Appearance.Solid, "solid" ] do
                    test (sprintf "Appearance.%A → fuaran-appearance-%s" appearance suffix) {
                        let className =
                            Theme.className
                                { defaultStyle with
                                    Appearance = appearance }

                        Expect.isTrue
                            (className.Contains(sprintf "fuaran-appearance-%s" suffix))
                            (sprintf "expected '%s' to contain 'fuaran-appearance-%s'" className suffix)
                    }

                for (surface, suffix) in
                    [ SurfaceRole.Canvas, "canvas"
                      SurfaceRole.Region, "region"
                      SurfaceRole.Sunken, "sunken"
                      SurfaceRole.Chrome, "chrome"
                      SurfaceRole.Overlay, "overlay" ] do
                    test (sprintf "SurfaceRole.%A → fuaran-surface-%s" surface suffix) {
                        let className = Theme.className { defaultStyle with Surface = surface }

                        Expect.isTrue
                            (className.Contains(sprintf "fuaran-surface-%s" suffix))
                            (sprintf "expected '%s' to contain 'fuaran-surface-%s'" className suffix)
                    }

                test "appearance and surface emit before dir and do not alter default className" {
                    let styled =
                        Theme.className
                            { defaultStyle with
                                Appearance = Appearance.Plain
                                Surface = SurfaceRole.Chrome
                                Direction = TextDirection.Rtl }

                    Expect.equal
                        styled
                        "fuaran-node fuaran-tone-default fuaran-weight-standard fuaran-emphasis-normal fuaran-appearance-plain fuaran-surface-chrome fuaran-dir-rtl"
                        "composition order preserves fuaran-dir-* last"
                } ] ]
