module Fuaran.UI.Renderer.RenderParity

open Fuaran.UI
open Fuaran.UI.Types

// ============================================================================
//  RenderParity — what BOTH renderers emit when a node cannot render (Phase 2041).
//
//  The client renderer (Feliz) and the server renderer (Feliz.ViewEngine) are
//  two hand-written per-kind matches whose output must agree, or a hydrating
//  client throws the server's markup away. The element SHAPES are re-emitted in
//  each renderer, because the two element builders are different libraries; the
//  NAMES, TEXT and IDS inside those elements are defined here, once, so the two
//  renderers cannot disagree about them:
//
//    * `nodeKindName` — the "Category.Kind" discriminator a render failure is
//      reported and correlated under.
//    * `renderFailureCorrelationId` / `renderFailureText` — the per-node guard's
//      fallback element (`data-fuaran-render-correlation` and its text).
//    * `boundaryDoubleFailureMessage` — what an `ErrorBoundary` reports when its
//      `Fallback` fails as well as its `Child`.
//    * `fragmentCycleText` — the placeholder for a `FragmentRef` that re-enters
//      a fragment it is already expanding.
//    * `depthExceededText` — the marker for a subtree nested past
//      `WireLimits.MaxDepth`.
//    * `customWrapperAttributes` — whether a registered `Custom` renderer's
//      body is wrapped, and the wrapper's class and data attributes (Phase 2885).
//    * `customPlaceholderAttributes` / `customStrictRefusalAttributes` and
//      their texts — what a `Custom` node emits when it renders no body: an
//      unregistered renderer, and a refused content hash (Phase 2897), whose
//      text names the verdict's reason (Phase 2916).
//
//  Every `Custom` plan builds its per-component class from the ids SANITISED
//  as `Theme.kindClass` sanitises them (Phase 2916), so the node wrapper's
//  kind class and its child's class name the same component; the
//  `data-fuaran-custom-*` attributes and the texts keep the raw ids.
//
//  FSharp.Core only and Fable-portable, like the rest of this project.
// ============================================================================

/// The "Category.Kind" projection of a node kind — the discriminator a render
/// failure is reported, aggregated and correlated under on both tiers.
let nodeKindName<'Msg> (kind: NodeKind<'Msg>) : string =
    // Phase 692 — the "Category.Kind" projection survives the flattening (the
    // .NET-side tests pin these strings), but the category is now DERIVED
    // (`Kind.category`) and the kind name comes from `Kind.name`, so a new kind
    // extends those rather than a third enumeration here.
    match kind with
    // Box renders under a role-dependent display name — the retired Card /
    // Dashboard / Separator / Grid / Stack vocabulary the catalog pins.
    | NodeKind.Box spec ->
        let inner =
            match spec.Role, spec.Layout with
            | BoxRole.Card, _ -> "Card"
            | (BoxRole.Dashboard, _)
            | (BoxRole.Group, BoxLayout.Auto) -> "Dashboard"
            | BoxRole.Separator, _ -> "Separator"
            | BoxRole.Group, BoxLayout.Grid _ -> "Grid"
            // `Masonry` postdates the retired vocabulary this projection
            // preserves, so it names itself rather than borrowing `Grid`'s
            // label — a diagnostic that said "Layout.Grid" for a masonry
            // failure would send a reader to the wrong renderer arm.
            | BoxRole.Group, BoxLayout.Masonry _ -> "Masonry"
            | BoxRole.Group, BoxLayout.Flex _ -> "Stack"

        "Layout." + inner
    | NodeKind.Custom spec -> sprintf "Custom.%s.%s" spec.ModuleId spec.ComponentId
    | NodeKind.ErrorBoundary _ -> "ErrorBoundary"
    | NodeKind.Switch _ -> "Switch"
    | NodeKind.FragmentDecl _ -> "FragmentDecl"
    | NodeKind.FragmentRef _ -> "FragmentRef"
    | NodeKind.Mount spec -> sprintf "Mount.%s" spec.ScopeId
    | k ->
        let category =
            match Kind.category k with
            | NodeCategory.Layout -> "Layout"
            | NodeCategory.Display -> "Display"
            | NodeCategory.Input -> "Input"
            | NodeCategory.Visualisation -> "Visualisation"
            | NodeCategory.Structural -> "Structural"

        category + "." + Kind.name k

/// The correlation id the per-node render guard stamps on its fallback element
/// (`data-fuaran-render-correlation`) and on the telemetry record it emits. A
/// content hash of node id and kind, so the same failure renders byte-identical
/// output on both tiers and on every render.
let renderFailureCorrelationId (nodeId: string) (kindName: string) : string =
    Ids.deterministicCorrelationId (nodeId + "|" + kindName)

/// The text of the per-node guard's fallback element.
let renderFailureText (nodeId: string) (kindName: string) (errorMessage: string) : string =
    sprintf "[fuaran: render failed for '%s' (%s) — %s]" nodeId kindName errorMessage

/// The message an `ErrorBoundary` reports when its `Fallback` throws as well as
/// its `Child`.
let boundaryDoubleFailureMessage (childError: string) (fallbackError: string) : string =
    sprintf "child failed (%s); fallback also failed (%s)" childError fallbackError

/// The text of the placeholder a `FragmentRef` renders when it re-enters a
/// fragment it is already expanding (a reference cycle).
let fragmentCycleText (fragmentName: string) : string =
    sprintf "[fuaran:fragment cycle '%s']" fragmentName

/// The text of the marker emitted in place of a subtree nested past
/// `WireLimits.MaxDepth`.
let depthExceededText: string =
    "[subtree omitted: nesting exceeds the wire limit MaxDepth = "
    + string WireLimits.MaxDepth
    + "]"

/// The attribute a `Custom` node's wrapper carries its declared exposed ids on,
/// space-separated.
[<Literal>]
let CustomExposedNodeIdsAttribute = "data-fuaran-exposed-node-ids"

/// The attribute that marks a `Custom` node's hash verdict: `advisory` on the
/// wrapper of a body rendered past a mismatch, `strict` on the refusal element
/// the server renders in place of a refused body.
[<Literal>]
let CustomHashMismatchAttribute = "data-fuaran-custom-hash-mismatch"

/// The wrapper both renderers put around a REGISTERED `Custom` renderer's body
/// (Phase 2885), as its attributes in emission order, or `None` for no wrapper.
///
/// A wrapper is emitted when the node declares exposed ids or the body renders
/// past an ADVISORY hash mismatch, and never otherwise, so a `Custom` node that
/// declares neither renders its body bare on both tiers. The wrapper is the one
/// place in the document where those two facts are attributes: a host's
/// stylesheet, an inspector or a test can select a component's wrapper by its
/// per-component class, read which interior ids it promised, and see that it
/// rendered on a hash that did not verify, which on the client was otherwise a
/// warning on the runtime's channel alone. Until this phase only the server
/// emitted it, so a page hydrating server markup met a `div` the client never
/// built.
///
/// The placeholder for an unregistered renderer and the refusal of a strict
/// mismatch are not bodies, and are not wrapped: their elements are
/// `customPlaceholderAttributes` and `customStrictRefusalAttributes` below.
let customWrapperAttributes
    (moduleId: string)
    (componentId: string)
    (exposedNodeIds: string list)
    (advisoryMismatch: bool)
    : (string * string) list option =
    let exposed =
        match exposedNodeIds with
        | [] -> []
        | ids -> [ CustomExposedNodeIdsAttribute, String.concat " " ids ]

    let advisory =
        if advisoryMismatch then
            [ CustomHashMismatchAttribute, "advisory" ]
        else
            []

    match exposed @ advisory with
    | [] -> None
    | attrs ->
        Some(
            ("class", Css.customWrapper (Theme.sanitiseClassFragment moduleId) (Theme.sanitiseClassFragment componentId))
            :: attrs
        )

/// The attributes a `Custom` node's placeholder names the unregistered renderer
/// by, so a host stylesheet, an inspector or a hydrating client can read which
/// component the page asked for.
[<Literal>]
let CustomModuleAttribute = "data-fuaran-custom-module"

[<Literal>]
let CustomComponentAttribute = "data-fuaran-custom-component"

/// The placeholder both renderers emit in place of a `Custom` node whose
/// renderer is not registered in the render's scope (Phase 2897), as its
/// attributes in emission order. Its text is `customPlaceholderText`.
///
/// An unregistered renderer is this placeholder whatever the node declares: the
/// hash verdict is reached only for a registered renderer, since there is no
/// body to refuse, so a declared hash and an `OnError` slot change nothing here.
///
/// The server alone can describe the component from a contract card
/// (Phase 1108). That degradation keeps these attributes, adds the card's
/// verdict on `data-fuaran-custom-card` and holds the card's label, summary,
/// props and defects as children in place of this text. The client holds no
/// card store, so it emits this identity-only form on every page.
let customPlaceholderAttributes (moduleId: string) (componentId: string) : (string * string) list =
    [ "class", Css.customPlaceholder (Theme.sanitiseClassFragment moduleId) (Theme.sanitiseClassFragment componentId)
      CustomModuleAttribute, moduleId
      CustomComponentAttribute, componentId ]

/// The text of the identity-only placeholder.
let customPlaceholderText (moduleId: string) (componentId: string) : string =
    sprintf "[fuaran:custom %s.%s]" moduleId componentId

/// The element both renderers emit in place of a REGISTERED `Custom` renderer's
/// body when its content hash is refused — a strict mismatch, or a hash an
/// enforcing floor cannot verify (Phase 2897), as its attributes in emission
/// order. Its text is `customStrictRefusalText`. The refused renderer is not
/// invoked.
///
/// The client keeps one seam the server does not have: when the node declares
/// an `OnError` slot, the client renders the slot's node here, handed the
/// refusal as its payload, and emits no refusal element. The server has no slot
/// to call and emits this element for every refusal, so a page whose node
/// declares a slot hydrates the slot over the server's refusal element.
let customStrictRefusalAttributes (moduleId: string) (componentId: string) : (string * string) list =
    [ "class", Css.customHashMismatch (Theme.sanitiseClassFragment moduleId) (Theme.sanitiseClassFragment componentId)
      CustomHashMismatchAttribute, "strict" ]

/// The text of the refusal element, naming the reason the verdict refused the
/// hash (Phase 2916): `MismatchStrict` is a mismatch, `Unverifiable` a hash the
/// enforcing floor cannot verify. It names no policy, since the shipped
/// `Enforced` floor refuses both as `StrictReplay` does.
///
/// Only those two verdicts reach the refusal element. Every other verdict
/// renders the registered body, and a mismatch is the reason this returns for
/// it, so the function stays total without a third text no element carries.
let customStrictRefusalText (moduleId: string) (componentId: string) (verdict: CustomHash.CustomHashOutcome) : string =
    let reason =
        match verdict with
        | CustomHash.CustomHashOutcome.Unverifiable -> "content hash unverifiable under the enforcing floor"
        | CustomHash.CustomHashOutcome.MismatchStrict
        | CustomHash.CustomHashOutcome.MismatchAdvisory
        | CustomHash.CustomHashOutcome.RegistryNoHash
        | CustomHash.CustomHashOutcome.NoTreeHash
        | CustomHash.CustomHashOutcome.Match -> "content-hash mismatch"

    sprintf "[fuaran:custom %s.%s — %s]" moduleId componentId reason
