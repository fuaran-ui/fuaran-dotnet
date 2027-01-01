module Fuaran.UI.ServerDriven.Navigation

open Fuaran.ClientEffects
open Fuaran.UI.Types
open Fuaran.UI.Ops.Types
open Fuaran.UI.OpStream.Replay
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.ServerDriven.Driver

// ============================================================================
//  Server-driven navigation + routing — full-SSR routes ‖ in-place tree swap
//  (Phase 157).
//
//  The content-site + wizard app classes need NAVIGATION, and the server-driven
//  tier had no model for it. `Action.Navigate` + the crawlable `Display.Link`
//  (`<a href>`, Phase 139) exist, but it was undefined whether navigating does a
//  FULL SSR page load (a real URL → a fresh server render — the SEO-correct path
//  for content routes) or an IN-PLACE server-driven tree swap (no reload — the
//  app-like path for wizard steps / dashboard views). This module defines both
//  modes, the selector between them, and the URL/history sync.
//
//  ── The selector: the route-to-tree seam IS the mode switch ─────────────────
//  `RouteResolver` is the host's route table: `route -> Node tree option`. If it
//  resolves the route to a tree, the route is server-driven-renderable in-session
//  → IN-PLACE swap (diff old→new tree, patch, `history.pushState`). If it returns
//  `None`, the route is not an in-place route → FULL RELOAD (`ClientEffect.Navigate`
//  — the browser loads the URL and the server SSRs it fresh). Routing stays
//  host-owned: the language tier ships the mechanism, never an app's route table.
//
//  ── URL + history ──────────────────────────────────────────────────────────
//  An in-place nav emits `ClientEffect.PushState route` so the address bar +
//  back/forward stay correct without a reload. The shim listens for `popstate`
//  and round-trips a `popstate` `LiveEvent` carrying the popped `route`; the
//  driver swaps the tree to match (and does NOT push state again — the browser
//  already moved). Real URLs work in both modes (shareable, bookmarkable).
//
//  ── Deep-link + reload correctness ─────────────────────────────────────────
//  A direct hit on an in-place route URL is a normal HTTP request the host SSRs
//  with `Renderer.Server` (full first paint) — then the session drives in-place
//  from there. `firstPaintTree` is the seam the host renders that first paint
//  through, so there are no "only reachable by clicking from home" dead routes.
//
//  Pure + Fable-clean: `resolveNav` is a function of `(resolver, currentTree,
//  route)` → outcome; `stepWithRouting` composes over the shipped `Driver.step`.
// ============================================================================

/// The host's route table: resolve a route to the tree that route renders, or
/// `None` when the route is not server-driven-renderable in-session (→ full SSR
/// navigation). Host-owned — the language tier never ships a route table.
type RouteResolver<'Msg> = string -> Node<'Msg> option

/// The outcome of resolving a navigation.
type NavOutcome<'Msg> =
    /// The route is an in-place route: swap to `NewTree`, applying `Ops` /
    /// `Patches`; `PushState` carries the route to sync the URL (omitted on a
    /// `popstate`, where the browser already moved).
    | InPlace of newTree: Node<'Msg> * ops: TreeOp<'Msg> list * patches: DomPatch list * effects: ClientEffect list
    /// The route is not in-place: a full SSR page load (the browser navigates).
    | FullReload of route: string

/// The ONE route normaliser both navigation paths read (Phase 2071): a blank
/// route — empty or whitespace — is no route, and is declined for routing.
/// Before 2071 the action path declined a blank route while the `popstate`
/// path passed one straight to the route table (and so to a full reload of
/// it), and a `popstate` with no route at all was read as `/`.
let private normaliseRoute (route: string) : string option =
    if System.String.IsNullOrWhiteSpace route then
        None
    else
        Some route

/// The route a `popstate` carries, normalised; `None` when it carries none.
/// The shim always sends `location.pathname + location.search`, which is never
/// blank, so a routeless `popstate` is malformed rather than a request for home.
let private routeOf (ev: LiveEvent) : string option =
    match Map.tryFind "route" ev.Payload with
    | Some(LiveValue.Str s) -> normaliseRoute s
    | _ -> None

/// Resolve a navigation to `route` against the host route table. `pushState`
/// distinguishes a user-initiated nav (push the new URL) from a `popstate`
/// (the URL already changed — don't push again). Pure: computes the in-place
/// swap's ops + patches, or signals a full reload.
let resolveNav
    (renderFragment: Node<'Msg> -> string)
    (resolver: RouteResolver<'Msg>)
    (currentTree: Node<'Msg>)
    (pushState: bool)
    (route: string)
    : NavOutcome<'Msg> =
    match resolver route with
    | Some routeTree ->
        let ops = TreeOpDiff.diff currentTree routeTree
        let patches = Lowering.lowerScript renderFragment currentTree ops
        let effects = if pushState then [ ClientEffect.PushState route ] else []
        InPlace(routeTree, ops, patches, effects)
    | None -> FullReload route

/// The first-paint tree for a deep-link / reload of `route` — the host renders
/// this through `Renderer.Server` for full SSR, then the session drives in-place
/// from it. `None` when the route is unknown (the host serves its 404).
let firstPaintTree (resolver: RouteResolver<'Msg>) (route: string) : Node<'Msg> option = resolver route

/// Validate a non-blank route against the destination policy
/// (`Sanitize.checkDestination` under `EgressClass.Route`) and the host's
/// dispatch policy (`CanDispatch`), then resolve it against `resolver`.
///
/// The ONE route-to-resolver function shared by both the `popstate` history
/// path and the dispatched `Action.Navigate(_, Self)` path (Phase 3355):
///   1. Destination check (`Sanitize.checkDestination`) runs BEFORE `CanDispatch`
///      and BEFORE `resolver`. An unsafe scheme or undeclared egress origin
///      performs nothing, emits no effect, and never calls `CanDispatch` or
///      `resolver` (matching `Driver.interpret` and `Render.treeNavigate`).
///   2. Dispatch policy gate (`session.Services.CanDispatch`) is consulted with
///      `Action.Navigate(TextSource.Literal safeRoute, NavigateTarget.Self)`. A
///      refusal records the rejection (`Driver.recordRejection`) and returns
///      `Rejected = Some (RejectReason.DispatchDenied(ev.NodeId, describeAction navAction))`
///      with no patches, no effects, unchanged session, and no `resolver` call —
///      the same refusal shape a refused `Action.Navigate` produces in
///      `Driver.step` (`LiveConnection` forwards `Rejected` to `OnReject`).
///   3. Host route resolution (`resolveNav`): swaps the tree in place (with
///      `PushState` when `pushState` is true) or emits a full-reload
///      `ClientEffect.Navigate`.
let private stepRoute
    (resolver: RouteResolver<'Msg>)
    (session: LiveSession<'Model, 'Msg>)
    (ev: LiveEvent)
    (pushState: bool)
    (route: string)
    : LiveSession<'Model, 'Msg> * StepOutput =
    match
        Fuaran.UI.Renderer.Sanitize.checkDestination
            session.Services.EgressPolicy
            Fuaran.UI.Renderer.Sanitize.EgressClass.Route
            route
    with
    | Fuaran.UI.Renderer.Sanitize.EgressVerdict.Allowed safeRoute ->
        let navAction: Action<'Msg> =
            Action.Navigate(TextSource.Literal safeRoute, Fuaran.UI.Types.NavigateTarget.Self)

        if session.Services.CanDispatch navAction then
            match resolveNav session.Services.RenderFragment resolver session.Tree pushState safeRoute with
            | InPlace(newTree, ops, patches, effects) ->
                session.Services.OnApply ops

                { session with Tree = newTree },
                { Patches = patches
                  Effects = effects
                  Rejected = None }
            | FullReload r ->
                session,
                { Patches = []
                  Effects = [ ClientEffect.Navigate(r, Fuaran.ClientEffects.NavigateTarget.Self) ]
                  Rejected = None }
        else
            let reason = RejectReason.DispatchDenied(ev.NodeId, describeAction navAction)
            recordRejection session.Services ev reason

            session,
            { Patches = []
              Effects = []
              Rejected = Some reason }
    | _ ->
        session,
        { Patches = []
          Effects = []
          Rejected = None }

/// Step a session with navigation routing layered over `fallback` (the plain or
/// form-validating step). Handles two routing events, both through `stepRoute`
/// (destination check, then `CanDispatch`, then `resolver`):
///   • a `popstate` event → validate route + consult `CanDispatch`, then swap
///     the tree to the popped route in place with no push-state (the browser
///     already moved);
///   • a legitimate `Action.Navigate` with a `Self` target → resolve route +
///     validate + consult `CanDispatch`, then in-place swap + `PushState` when
///     the resolver knows the route, else a full reload (`ClientEffect.Navigate`).
/// Every other event delegates to `fallback`.
///
/// (A non-routing event runs structural G1 validation once here to classify it
/// without consulting `CanDispatch`, then runs full G1 + `CanDispatch` once in
/// `fallback`.)
let stepWithRouting
    (resolver: RouteResolver<'Msg>)
    (fallback: LiveSession<'Model, 'Msg> -> LiveEvent -> LiveSession<'Model, 'Msg> * StepOutput)
    (session: LiveSession<'Model, 'Msg>)
    (ev: LiveEvent)
    : LiveSession<'Model, 'Msg> * StepOutput =
    if ev.Event = "popstate" then
        // A back/forward — not node-addressed, so it has no node/event/bounds
        // check, but its route still passes the shared destination check and
        // `CanDispatch` gate in `stepRoute` before reaching `resolver`
        // (Phase 3355). No push-state on the way back. A popstate with no
        // usable route is declined exactly as a blank `Navigate` is below: it
        // goes to `fallback`, whose gate refuses an event addressed to no node.
        match routeOf ev with
        | Some route -> stepRoute resolver session ev false route
        | None -> fallback session ev
    else
        // Check structural G1 (node exists, event legitimate, payload in bounds)
        // and resolve the node's action without consulting `CanDispatch` yet, so
        // an `Action.Navigate(_, Self)` passes through the ONE shared `stepRoute`
        // (destination check → `CanDispatch` → `resolver`).
        match validate (fun _ -> true) session.Tree ev with
        // Phase 1536 — in-place navigation is the `Self` case only, and only for
        // a route that RESOLVES. A `Blank` target is a different browsing
        // context, so swapping this session's tree for it would be wrong twice
        // over: the reader would see the current page change AND get a new one.
        // Both non-cases fall through to the ordinary dispatch path, which
        // lowers a `ClientEffect` (or, for an unresolved route, nothing) — so
        // neither is dropped here, only declined for the in-place shortcut.
        | Ok { Action = Some(Action.Navigate(route, Fuaran.UI.Types.NavigateTarget.Self)) } ->
            match normaliseRoute (session.Services.ResolveText route) with
            | Some resolved -> stepRoute resolver session ev true resolved
            | None -> fallback session ev
        | _ -> fallback session ev
