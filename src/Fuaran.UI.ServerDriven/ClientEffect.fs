namespace Fuaran.UI.ServerDriven

// ============================================================================
//  ClientEffect lowering helpers (Phase 3270, carrying fuaran-core#718.t6).
//
//  The `ClientEffect` union, its discriminator (`ClientEffect.kind`), and its
//  wire codec (`ClientEffect.encode` / `encodeList` / `decode`) moved outright
//  to `Fuaran.ClientEffects` with no alias here (D112; `Fuaran.ClientEffects`
//  D1–D3). Every user opens `Fuaran.ClientEffects` directly.
//
//  Per `Fuaran.ClientEffects` D3, the tree language keeps its IDL-generated
//  `Fuaran.UI.Types.NavigateTarget` on `Action.Navigate`, while
//  `Fuaran.ClientEffects.ClientEffect.Navigate` carries
//  `Fuaran.ClientEffects.NavigateTarget`. This module holds the one total
//  match that lowers the tree action's target onto the effect's target, shared
//  by `Driver` and `Fuaran.UI.Program.UiWitness`.
// ============================================================================

module ClientEffectLowering =

    /// Lower a tree action's `NavigateTarget` to the client-effect vocabulary's
    /// `NavigateTarget` via a total match (`Fuaran.ClientEffects` D3).
    let navigateTarget (target: Fuaran.UI.Types.NavigateTarget) : Fuaran.ClientEffects.NavigateTarget =
        match target with
        | Fuaran.UI.Types.NavigateTarget.Self -> Fuaran.ClientEffects.NavigateTarget.Self
        | Fuaran.UI.Types.NavigateTarget.Blank -> Fuaran.ClientEffects.NavigateTarget.Blank
