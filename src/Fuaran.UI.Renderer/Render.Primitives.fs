module internal Fuaran.UI.Renderer.RenderPrimitives

#nowarn "67"

open System.Collections.Generic
open Fuaran.UI.Renderer.ReactBinding
open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Telemetry.Abstractions
open Fuaran.UI.Ops.ActionInvocation

/// Internal renderer context contract implemented by `Render.RenderContext<'Msg>`
/// (Phase 3043), decoupling the six extracted renderer modules from the entry
/// module while preserving zero-allocation identity and the public record surface.
[<Fable.Core.Mangle>]
type IRenderCtx<'Msg> =
    abstract Sources: BindingResolver.BindingSources
    abstract Runtime: Runtime.IFuaranRuntime
    abstract VisAdapter: VisAdapter.IVisualisationAdapter<'Msg>
    abstract Dispatch: ('Msg -> unit)
    abstract TelemetrySink: IFuaranTelemetrySink option
    abstract InErrorBoundary: bool
    abstract Fragments: Map<FragmentId, Node<'Msg>>
    abstract ExpandingFragments: Set<FragmentId>
    abstract SessionContext: Map<string, string>
    abstract ActionSink: IActionInvocationSink option
    abstract CurrentNodeId: string option
    abstract UploadSink: Fuaran.UI.Ops.UploadSink.IFuaranUploadSink option
    abstract Policy: RenderPolicy
    abstract SubtreeMemo: bool
    abstract ChartProvenance: Fuaran.UI.ChartContract.ChartProvenance option
    abstract ChartLayout: Fuaran.UI.ChartContract.ChartLayout option
    abstract WithInErrorBoundary: bool -> IRenderCtx<'Msg>
    abstract WithExpandingFragment: FragmentId -> IRenderCtx<'Msg>
    abstract WithSources: BindingResolver.BindingSources -> IRenderCtx<'Msg>
    abstract WithCurrentNodeId: string option -> IRenderCtx<'Msg>
    abstract ActiveThemeScope: Map<string, string>
    abstract WithThemeScope: Map<string, string> -> IRenderCtx<'Msg>
    abstract UnwrapBase: unit -> obj

/// Recursive child-node renderer callback passed into child-bearing kind arms.
type ChildRenderer<'Msg> = IRenderCtx<'Msg> -> Node<'Msg> -> RenderedElement

/// Internal chart-lowering memoisation bridge implemented by `Render.fs` over
/// `ChartLoweringMemo.stageVia` (Phase 3357, D114). Kept generic in `'Staged`
/// so `Render.Primitives.fs`, `Render.fs`, and `ChartHost.fs` never reference
/// `Fuaran.UI.Charts.StagedChart<'Msg>` statically.
[<Fable.Core.Mangle>]
type IChartStager =
    abstract StageVia<'Msg, 'Staged> :
        (Fuaran.UI.ChartContract.ChartLimits -> ChartSpec<'Msg> -> Row seq -> 'Staged) ->
        ChartSpec<'Msg> ->
        Row seq ->
        Fuaran.UI.ChartContract.ChartLimits ->
        ChartSpec<'Msg> ->
        Row seq ->
            'Staged

/// Internal first-party chart implementation contract implemented by
/// `Render.ChartBundle.fs` and bridged through `ChartHost.fs` (Phase 3357,
/// D114). Generic methods avoid `.NET` CLR generic invariance casts on
/// `ChartSpec<'Msg>` while keeping `Render.Primitives.fs` free of static
/// `Fuaran.UI.Charts` or `DrawingCanvas` imports.
[<Fable.Core.Mangle>]
type IChartImpl =
    abstract RenderSparkline<'Msg> : IRenderCtx<'Msg> -> SparklineSpec -> RenderedElement

    abstract RenderChart<'Msg> :
        ChildRenderer<'Msg> ->
        IChartStager ->
        IRenderCtx<'Msg> ->
        string ->
        StateBehaviour<'Msg> ->
        ChartSpec<'Msg> ->
        RenderedElement option ->
            RenderedElement

    abstract RowOfMarkId<'Msg> : ChartSpec<'Msg> -> Row list -> string -> Row option

// Phase 3357 (D114) — tracks whether the active unmemoised render encountered a
// pending first-party chart/sparkline dynamic import so `SubtreeMemo` never
// caches a pending shell.
let mutable private chartDemandHit = false

let beginChartDemandScope () : bool =
    let saved = chartDemandHit
    chartDemandHit <- false
    saved

let noteChartPendingDemand () : unit = chartDemandHit <- true

let endChartDemandScope (saved: bool) : bool =
    let hit = chartDemandHit
    chartDemandHit <- saved || hit
    hit

[<Literal>]
let promptIdKey = "promptId"

[<Literal>]
let userIdKey = "userId"

/// What a container kind's plan needs from this renderer (Phase 2278): a
/// child renders through `renderChild`, which carries the walk.
let planContext
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (nodeId: string)
    : ElementPlan.PlanContext<'Msg, RenderedElement> =
    { Sources = ctx.Sources
      Csp = ctx.Policy.Csp
      Collector = None
      Egress = ctx.Policy.Egress
      NodeId = nodeId
      Child = fun child -> ElementPlan.Plan.Host(renderChild ctx child) }

type LruPropCache<'V>(capacity: int) =
    let lru = Fuaran.UI.FragmentMemo.BoundedLru<'V>(capacity)

    member _.GetOrAdd(key: string, create: string -> 'V) : 'V =
        match lru.TryGet key with
        | Some existing -> existing
        | None ->
            let created = create key
            lru.Set(key, created)
            created

[<RequireQualifiedAccess>]
module Emit =
    // An inline-document frame's `srcdoc` is a raw-HTML sink: under a host's
    // `require-trusted-types-for 'script'` the browser refuses a plain string
    // there, and React stringifies every attribute value before `setAttribute`,
    // so a minted `TrustedHTML` passed as the `srcDoc` prop is refused as well
    // (measured in Chromium on React 19.2.6, production and development builds).
    // The one shape that survives is assigning the minted value to the
    // element's `srcdoc` property, which a ref does. The ref is one function per
    // document, kept like `innerHtml`'s props below, so an unchanged document
    // is not assigned again on a re-render, which would reload the frame. Its
    // cleanup removes the attribute, so a frame that stops carrying a document
    // is not left showing the old one.
    [<Fable.Core.Emit("$0.srcdoc = $1")>]
    let private assignSrcDoc (frame: obj) (document: string) : unit = Fable.Core.Util.jsNative

    [<Fable.Core.Emit("(() => $0.removeAttribute('srcdoc'))")>]
    let private clearSrcDoc (frame: obj) : obj = Fable.Core.Util.jsNative

    let private srcDocRef (document: string) : IReactProperty =
        prop.custom (
            "ref",
            fun (frame: obj) ->
                if isNull frame then
                    null
                else
                    assignSrcDoc frame (TrustedTypes.html document)
                    clearSrcDoc frame
        )

#if FABLE_COMPILER
    let private srcDocRefs = Dictionary<string, IReactProperty>()

    [<Literal>]
    let private SrcDocRefBound = 256
#endif

    let private srcDoc (document: string) : IReactProperty =
#if FABLE_COMPILER
        match srcDocRefs.TryGetValue document with
        | true, p -> p
        | _ ->
            if srcDocRefs.Count >= SrcDocRefBound then
                srcDocRefs.Clear()

            let p = srcDocRef document
            srcDocRefs[document] <- p
            p
#else
        // On .NET the element never reaches React, and a property is a tuple a
        // typed table cannot hold (as `innerHtml` below).
        srcDocRef document
#endif

    let private attr (name: string) (value: string) : IReactProperty =
        match name with
        | "class" -> prop.className value
        // React's spelling; the plan carries the document's (either case).
        | "tabindex"
        | "tabIndex" -> prop.tabIndex (int value)
        | "srcset" -> prop.custom ("srcSet", value)
        | "referrerpolicy" -> prop.custom ("referrerPolicy", value)
        | "srcdoc" -> srcDoc value
        // Phase 2290 — the form-control attributes, in React's spelling.
        | "for" -> prop.htmlFor value
        | "minlength" -> prop.minLength (int value)
        | "maxlength" -> prop.maxLength (int value)
        | "rows" -> prop.rows (int value)
        | _ -> prop.custom (name, value)

    /// A present boolean attribute as React's boolean property — never as an
    /// empty-string attribute, which React reads as FALSE and drops.
    let private flag (name: string) : IReactProperty =
        match name with
        | "disabled" -> prop.disabled true
        | "hidden" -> prop.hidden true
        | "open" -> prop.isOpen true
        | "controls" -> prop.controls true
        | "loop" -> prop.loop true
        | "autoplay" -> prop.autoPlay true
        | "muted" -> prop.muted true
        | "required" -> prop.required true
        | "multiple" -> prop.multiple true
        | _ -> prop.custom (name, true)

    /// Attribute pairs as properties.
    let attrs (pairs: (string * string) list) : IReactProperty list =
        pairs |> List.map (fun (k, v) -> attr k v)

    /// The handler properties an arm binds to a named attachment point
    /// (`ElementPlan.Attach`) and its key.
    type Attach = string -> string -> IReactProperty list

    let private property (attach: Attach) (p: ElementPlan.Prop) : IReactProperty list =
        match p with
        | ElementPlan.Prop.Attr(name, value) -> [ attr name value ]
        | ElementPlan.Prop.Style declarations ->
            [ prop.style (
                  declarations
                  |> List.map (fun (k, v) -> style.custom (ElementPlan.camelCaseProperty k, v))
              ) ]
        | ElementPlan.Prop.Flag name -> [ flag name ]
        | ElementPlan.Prop.Behaviour(point, key) -> attach point key
        // Phase 2290 — controlled values are React's own props; an option's
        // `Selected` is the server's spelling of what `value` already says.
        | ElementPlan.Prop.Value value -> [ prop.value value ]
        | ElementPlan.Prop.Values values -> [ prop.value (List.toArray values) ]
        | ElementPlan.Prop.Checked(on, _) -> [ prop.isChecked on ]
        | ElementPlan.Prop.Selected -> []

    let private unbound: Attach = fun _ _ -> []

    // Phase 2069 — one `dangerouslySetInnerHTML` prop per markup string. React
    // 19 assigns `innerHTML` whenever the prop OBJECT is new, without comparing
    // `__html`, so a fresh object per render reparsed every unchanged raw sink
    // (markdown, chart SVG, drawing) on every re-render: 400 `childList`
    // mutations per dispatch on a 200-row table of markdown cells. Keyed by the
    // markup itself, bounded by a clear at the bound (a surface's distinct
    // markup strings are few; a stream of unique ones is the case the bound is
    // for).
#if FABLE_COMPILER
    [<Literal>]
    let private InnerHtmlPropBound = 4096

    let private innerHtmlProps = LruPropCache<IReactProperty>(InnerHtmlPropBound)
#endif

    let private innerHtml (markup: string) : IReactProperty =
#if FABLE_COMPILER
        innerHtmlProps.GetOrAdd(markup, fun m -> prop.dangerouslySetInnerHTML (TrustedTypes.html m))
#else
        // On .NET the element never reaches React, and a property is a
        // tuple a typed table cannot hold; the identity the cache exists for is
        // a browser concern.
        prop.dangerouslySetInnerHTML (TrustedTypes.html markup)
#endif

    // Phase 2548 — the props object is written in one pass over the plan. Emission
    // was most of the per-node floor: a property list built through sequence
    // expressions, searched for `children`, filtered and converted per element.
    // A property is a `(name, value)` pair at runtime, so it is assigned as it
    // is produced; the children go straight to React's child arguments.
    [<Fable.Core.Emit("{}")>]
    let private newProps () : obj = Fable.Core.Util.jsNative

    [<Fable.Core.Emit("$0[$1] = $2")>]
    let private assign (target: obj) (name: string) (value: obj) : unit = Fable.Core.Util.jsNative

    let private put (target: obj) (property: IReactProperty) : unit =
        let name, value = unbox<string * obj> property
        assign target name value

    let private putProperty (target: obj) (attach: Attach) (p: ElementPlan.Prop) : unit =
        match p with
        | ElementPlan.Prop.Attr(name, value) -> put target (attr name value)
        | ElementPlan.Prop.Flag name -> put target (flag name)
        | _ ->
            for property in property attach p do
                put target property

    /// Emit a plan, binding its attachment points through `attach` (Phase 2278).
    let rec planWith (attach: Attach) (p: ElementPlan.Plan<RenderedElement>) : RenderedElement =
        match p with
        | ElementPlan.Plan.Host element -> element
        | ElementPlan.Plan.Nothing -> Html.none
        | ElementPlan.Plan.TextNode text -> Html.text text
        | ElementPlan.Plan.Element spec ->
            let props = newProps ()

            match spec.Key with
            | Some key -> assign props "key" (box key)
            | None -> ()

            for p in spec.Props do
                putProperty props attach p

            match spec.Content with
            | ElementPlan.Content.Empty -> ReactInterop.createElementWithProps (box spec.Tag, props)
            | ElementPlan.Content.Text text ->
                ReactInterop.createElementWithChildren (box spec.Tag, props, unbox<RenderedElement[]> [| text |])
            | ElementPlan.Content.Children children ->
                ReactInterop.createElementWithChildren (
                    box spec.Tag,
                    props,
                    children |> List.map (planWith attach) |> Array.ofList
                )
            | ElementPlan.Content.InnerHtml markup ->
                put props (innerHtml markup)
                ReactInterop.createElementWithProps (box spec.Tag, props)

    /// Emit a plan that declares no attachment point.
    let plan (p: ElementPlan.Plan<RenderedElement>) : RenderedElement = planWith unbound p

/// Phase 2548 — the plan emitter, exposed for the client render benchmark's stage
/// timers, which price emission apart from planning. Not a rendering entry point.
let emitPlan (p: ElementPlan.Plan<RenderedElement>) : RenderedElement = Emit.plan p

// ─── Reconciliation keys for repeated children ─────────────────────────────
//
//  React reconciles a list of siblings by POSITION unless each carries a key.
//  Position is the wrong identity for anything a reader can re-order: the
//  fifth `<tr>` after a sort is a different row, but React keeps the fifth
//  child's component instance and only rewrites the props it can see — so
//  everything the instance holds that the props do NOT carry stays where it
//  was. That is precisely the state this renderer keeps per instance: a
//  `Binding.Local` input buffer, a `SwitchStage` timer, a combobox's open
//  list, an uncommitted cell edit. The half-typed value follows the position
//  and lands on someone else's row.
//
//  So every repeated-children arm below states an identity. Where the tree
//  declares one it is used — a grid's `RowKey` / `RowKeyField`, a form field's
//  id, an option's value; where the arm is genuinely positional (a skeleton's
//  placeholder rows, a static table whose rows are literals in document order)
//  the index IS the identity and saying so is honest rather than a fallback.

/// The identity of one member of a repeated-children arm.
///
/// A declared key wins; anything else falls back to the position, marked so it
/// can never collide with a real key. Two spellings are refused as identities
/// even though they are `Some`: the empty string (the "no key contract" answer
/// a decoded grid gives) and the `"<closure>"` constant a decoded `RowKey`
/// projects — under the second, EVERY row would answer the same key, which is
/// worse than positional reconciliation because React would then treat four
/// different rows as one. `usableKey` in the grid arm applies the same rule to
/// selection, for the same reason.
let reconciliationKey (declared: string option) (index: int) : string =
    // Phase 2108 — defined once in `ElementPlan`, where the planned repeated
    // children (skeleton rows, list items) take their keys from.
    ElementPlan.reconciliationKey declared index

// ─── Detect Actions the renderer's runtime cannot execute ──────────────────
//
// When the caller supplies the `DiagnosticRuntime` (the .NET fallback /
// pre-wiring placeholder), the five non-Dispatch/Chain Action kinds will
// emit a warning rather than do anything useful. The renderer marks any
// button bound to such an Action with `fuaran-button-unwired` + a tooltip
// so the dev sees the gap visually rather than chasing a silent no-op.
//
// "Unwired" is determined purely by the Action's shape — if any branch
// reaches Call/Notify/Navigate/SetState/AiTool, mark it unwired. The
// runtime itself decides whether to no-op or actually execute; this is
// just a UX hint.

// Phase 1152 — `Action.Dispatch` is marked in-process-only by the IDL
// annotation, which renders as `[<Obsolete(…, false)>]`: FS0044 at every
// mention, and an error here under `TreatWarningsAsErrors`. Scoped off for this
// ONE declaration and reopened after it. `containsUnwiredAction` classifies
// every case for a dev-mode tooltip; it neither constructs a `Dispatch` nor
// serialises one, and its `Dispatch` arm answers `false` precisely because the
// renderer is the in-process host where the case is CORRECT.
#nowarn "44"

// ONE action, not counting the actions nested in it; `containsUnwiredAction`
// below adds those.
let private unwiredAt (action: Action<'Msg>) : bool =
    match action with
    | Action.Dispatch _ -> false
    // A chain reaches no substrate itself; its members are reached by the fold.
    | Action.Chain _ -> false
    | Action.Call _
    | Action.Notify _
    | Action.Navigate _
    | Action.SetState _
    | Action.AiTool _
    // Invoke (Phase 283) dispatches a host-registered capability — "unwired" until a host provides it.
    | Action.Invoke _ -> true
    // CommitLocal dispatches a DOM custom event consumed by the
    // Local-bound input's `useEffect` listener — no runtime substrate
    // required. Renderer-native, not "unwired".
    | Action.CommitLocal _ -> false
    // WriteToClipboard routes through `IFuaranRuntime.WriteToClipboard`.
    // The browser runtime wires `navigator.clipboard.writeText`; the diagnostic
    // runtime warns. Treat as "wired" — the unwired-button tooltip is meant
    // for slots that lack a substrate at all (HTTP, router, AI tools), not
    // for slots whose substrate's failure mode is intrinsic to the host
    // (e.g. the browser's clipboard-permission UX). Hosts that want a
    // visual hint when no clipboard substrate is wired should override
    // `IFuaranRuntime.Warn`.
    | Action.WriteToClipboard _ -> false
    // ReadFileBody routes through `IFuaranRuntime.ReadFileBody` (browser
    // host wires `FileReader`; diagnostic runtime warns). Like clipboard,
    // the substrate's failure mode is intrinsic to the host (no File blob /
    // FileReader error), not the "no substrate wired" shape the unwired-
    // button tooltip flags — treat as wired.
    | Action.ReadFileBody _ -> false
    // Phase 1124 — `window.print()` is the browser's own, always present, and
    // needs no substrate a host could fail to wire. Its failure mode (the reader
    // cancels the dialogue) is intrinsic to the host, which is the clipboard
    // arm's reasoning exactly — treat as wired, never as an unwired stub.
    | Action.Print -> false
    // Phase 1537 — `window.confirm()` and `.focus()` are the browser's own on
    // the same reasoning. A `Confirm` is "unwired" exactly when its own
    // CONTINUATIONS are: the dialogue always works, so what the reader would be
    // asking for is whatever the yes branch would do. `onCancel` counts too —
    // a cancel branch that reaches no substrate is as inert as a confirm one.
    | Action.Confirm _ -> false
    | Action.Focus _ -> false
    // Phase 2107 — control flow runs on the bounded loop only, and this
    // interpreter is not it: a gesture carrying either arm is refused whole
    // (`controlFlowRefusal` below), so the slot reaches no substrate here.
    | Action.Choose _
    | Action.Require _ -> true

#warnon "44"

/// Whether `action`, or any action nested in it, reaches no substrate. Phase
/// 2039 — the nesting (`Chain`'s members, a `Confirm`'s continuations) is the
/// generated `Action.fold`.
let containsUnwiredAction (action: Action<'Msg>) : bool =
    Fuaran.UI.Generated.Action.fold (fun found a -> found || unwiredAt a) false action

// ─── Action interpretation ─────────────────────────────────────────────────
//
// `Dispatch` + `Chain` are renderer-native. The other five route through
// `IFuaranRuntime`. `Call`'s `onResult: obj -> 'Msg` closure is pre-wrapped
// with `dispatch` so the runtime stays 'Msg-generic.

/// Consult a runtime's dispatch policy gate (Phase 119) before invoking a
/// host effect. On allow, run `effect`; on deny, emit a diagnostic (FGP 4 —
/// `Warn` routes under both the Fable and .NET pipelines) and skip the effect.
/// Default runtimes allow everything, so an ungated host behaves exactly as
/// before. Public so tests can pin the allow / deny behaviour without a
/// browser render (`runAction` is private + render is Fable-only).
let applyDispatchGateOutcome
    (runtime: Runtime.IFuaranRuntime)
    (descriptor: Runtime.ActionDescriptor)
    (effect: unit -> unit)
    : Result<unit, string> =
    if runtime.CanDispatch descriptor then
        effect ()
        Ok()
    else
        let reason =
            sprintf "dispatch denied by policy gate: %s" (Runtime.ActionDescriptor.describe descriptor)

        runtime.Warn("[Fuaran] " + reason)
        Error reason

let applyDispatchGate
    (runtime: Runtime.IFuaranRuntime)
    (descriptor: Runtime.ActionDescriptor)
    (effect: unit -> unit)
    : unit =
    applyDispatchGateOutcome runtime descriptor effect |> ignore

/// Perform a TREE-ORIGINATED write to the State channel, refusing any
/// host-reserved key (Phase 782). Every State write that originates in a
/// rendered tree — `Action.SetState`, a covered control's write-back
/// (`writeBackTo`), a declarative `Call … into State` target, and a `Switch`'s
/// timed advance / directed step (`switchAdvanceWriter`, Phase 2702) — routes
/// through here, so a reserved key is unaddressable from a tree by construction
/// rather than by whatever the host's `CanDispatch` policy happened to say.
///
/// Phase 1550 widened WHAT is reserved and changed nothing about HOW: the test
/// is `StateKeys.isReserved` — the `host.` prefix, plus whatever the host has
/// declared by exact name — and the refusal takes the same path, with the same
/// `Warn` record, that it always has. A declared list needs no second denial
/// channel, and adding one would give the same fact two places to be reported
/// from and one place to be missed.
///
/// A refusal is RECORDED through `Warn`, never silent: a tree that tried to write
/// a host slot is a signal worth surfacing, and a silently-dropped write is
/// indistinguishable from a store that did not re-render.
///
/// Public so the .NET tests can pin the decision without a browser render
/// (precedent: `applyDispatchGate`).
let treeStateWriteOutcome (runtime: Runtime.IFuaranRuntime) (key: string) (write: unit -> unit) : Result<unit, string> =
    if StateKeys.isReserved key then
        let why =
            if StateKeys.isHostReserved key then
                sprintf "is under the host-reserved '%s' namespace" StateKeys.HostReservedPrefix
            else
                "was declared host-reserved by name"

        let reason =
            sprintf "State write refused — key '%s' %s and is not addressable from a rendered tree." key why

        runtime.Warn("[Fuaran] " + reason)
        Error reason
    else
        write ()
        Ok()

let treeStateWrite (runtime: Runtime.IFuaranRuntime) (key: string) (write: unit -> unit) : unit =
    treeStateWriteOutcome runtime key write |> ignore

/// Build the writer a `Switch` stage hands to its timer and directed-step
/// gestures (Phase 1122, hardened Phase 2702).
///
/// Every write routes through `treeStateWriteOutcome` — for the root store and
/// for a mounted guest's scoped store — so a Switch selecting on a
/// host-reserved key writes nothing and records a refusal through `Warn`.
///
/// Public so .NET tests can pin both the root-store and guest-scope paths
/// without a browser render (precedent: `treeStateWriteOutcome`).
let switchAdvanceWriter
    (runtime: Runtime.IFuaranRuntime)
    (scope: string option)
    (binding: Binding<'T>)
    : (string -> Result<unit, string>) option =
    match binding with
    | Binding.State(key, _) ->
        Some(fun (v: string) ->
            treeStateWriteOutcome runtime key (fun () ->
                match scope with
                | Some scopeId -> (StateStore.forScope scopeId).Set(key, box v)
                | None -> StateStore.set key (box v)))
    | _ -> None

/// Perform a TREE-DECLARED navigation (Phase 782): sanitise the route, then
/// gate it, then hand the SANITISED route to the host router.
///
/// Sanitising here rather than only at href/src render time is the point.
/// `IFuaranRuntime.Navigate` is documented as the seam a host wires to its SPA
/// router; the shipped browser runtime happens to assign `window.location.hash`,
/// which cannot execute script, but a host that wires `location.href` or
/// `router.push` — exactly what the interface invites — inherits a
/// `javascript:`-URL sink and an open redirect from a decoded tree.
///
/// The route arrives here as the CANONICAL DECODED FIELD, which is what makes
/// this total: the wire accepts `route` / `href` / `url` / `to` as aliases and
/// they all decode to this one field, so there is no spelling that reaches the
/// router around the check. A refusal emits nothing at all rather than
/// navigating to `about:blank` — a redirect the author never asked for is not an
/// improvement on a refused one.
///
/// Public so the .NET tests can pin the decision without a browser render
/// (precedent: `applyDispatchGate`).
/// Phase 1026 — the policy parameter is what makes this AMBIENT rather than
/// available. The scheme floor alone answers "is this route safe to have"; it
/// has nothing to say about "is this destination one the composition declared",
/// and only the second question closes an open redirect to an attacker's host.
/// A refusal here emits nothing at all rather than navigating to
/// `about:blank` — unlike an `href`, where the anchor must stay structurally
/// valid, a navigation the author never asked for is not an improvement on a
/// refused one.
let treeNavigateOutcome
    (runtime: Runtime.IFuaranRuntime)
    (policy: Sanitize.EgressPolicy)
    (route: string)
    (navigate: string -> unit)
    : Result<unit, string> =
    match Sanitize.checkDestination policy Sanitize.EgressClass.Route route with
    | Sanitize.EgressVerdict.Allowed safeRoute ->
        applyDispatchGateOutcome runtime (Runtime.ActionDescriptor.Navigate safeRoute) (fun () -> navigate safeRoute)
    | refused ->
        // `describeEgressVerdict` carries the CLASS and — where there is one —
        // the HOST, never the path or query, which is exactly where an
        // exfiltrated payload would be sitting. The `Warn` may carry the raw
        // route because a diagnostic a developer reads in their own console is
        // a different surface from a log that outlives the session; the
        // RECORDED reason keeps the scrubbed path, because a Phase 889 record
        // is durable and a route's query string is user data.
        runtime.Warn(sprintf "[Fuaran] Action.Navigate refused — %s: %s" (Sanitize.describeEgressVerdict refused) route)

        Error(
            sprintf
                "Action.Navigate refused — %s: %s"
                (Sanitize.describeEgressVerdict refused)
                (ActionInvocation.routePath route)
        )

/// Phase 1536 — perform an already-resolved, already-gated navigation into the
/// browsing context `target` names.
///
/// ONE function, shared by the hydrated interpreter and the zero-JS resume
/// interpreter, because `noopener,noreferrer` is a SECURITY property of the
/// `Blank` case and a property applied by two functions is a property that
/// eventually differs between them. Without `noopener` the opened document holds
/// a live `window.opener` handle back into the host page; without `noreferrer`
/// the destination is told where the reader came from.
///
/// `Blank` deliberately does NOT route through `IFuaranRuntime.Navigate`. That
/// seam is wired to an SPA router or `location.hash`, neither of which can open
/// a second browsing context at all — handing it a `Blank` would silently
/// navigate in place. Reaching `window.open` directly is the `Print` /
/// `CommitLocal` precedent: the browser's own API, where there is nothing for a
/// host to configure.
///
/// Public so both interpreters can share it, on the same reasoning that made
/// `applyDispatchGate` public. It performs; it never judges — the caller has
/// already run the egress check and the dispatch gate on `safeRoute`.
let performNavigation (runtime: Runtime.IFuaranRuntime) (target: NavigateTarget) (safeRoute: string) : unit =
    match target with
    | NavigateTarget.Self -> runtime.Navigate safeRoute
    | NavigateTarget.Blank ->
        Browser.Dom.window.``open`` (safeRoute, "_blank", "noopener,noreferrer")
        |> ignore

let treeNavigate
    (runtime: Runtime.IFuaranRuntime)
    (policy: Sanitize.EgressPolicy)
    (route: string)
    (navigate: string -> unit)
    : unit =
    treeNavigateOutcome runtime policy route navigate |> ignore

/// Perform a TREE-DECLARED API call (Phase 1523): resolve the endpoint against
/// the ambient destination policy under `EgressClass.Call`, then gate it, then
/// hand the SANITISED endpoint to the host runtime.
///
/// The `Call` class did not exist before this, so `Action.Call` was the one
/// outbound effect the Phase 1026 destination policy could not speak about: a
/// rendered tree plus one click reached `fetch()` at any origin, gated only by
/// whatever `CanDispatch` the host had wired — and with `into: State k` the
/// response was written straight into the store the rest of the tree renders
/// from. That is an exfiltration channel and an injection channel in one
/// gesture, which is precisely why the class is scoped separately from `Media`
/// rather than folded into it.
///
/// The ORDER is destination-then-gate, matching `treeNavigateOutcome` exactly:
/// a host's `CanDispatch` is a policy about intent, the destination check is a
/// policy about reach, and asking the host to adjudicate an endpoint the
/// composition never declared would put the wrong question to the wrong layer.
///
/// A refusal performs NO call at all — the same posture as `Navigate` and for
/// the same reason: a request to a substitute destination is not an improvement
/// on a refused one. The declarative `into` target therefore stays unwritten,
/// so readers keep their `OnLoading` surface rather than showing a wrong value.
/// The RECORDED reason carries the scrubbed description, never the endpoint's
/// query string, because a Phase 889 record is durable and a query string is
/// where an exfiltrated payload sits.
let treeCallOutcome
    (runtime: Runtime.IFuaranRuntime)
    (policy: Sanitize.EgressPolicy)
    (endpoint: string)
    (call: string -> unit)
    : Result<unit, string> =
    match Sanitize.checkDestination policy Sanitize.EgressClass.Call endpoint with
    | Sanitize.EgressVerdict.Allowed safeEndpoint ->
        applyDispatchGateOutcome runtime (Runtime.ActionDescriptor.Call safeEndpoint) (fun () -> call safeEndpoint)
    | refused ->
        runtime.Warn(sprintf "[Fuaran] Action.Call refused — %s: %s" (Sanitize.describeEgressVerdict refused) endpoint)

        Error(
            sprintf
                "Action.Call refused — %s: %s"
                (Sanitize.describeEgressVerdict refused)
                (ActionInvocation.routePath endpoint)
        )

/// Phase 2576 — an EFFECT-route `Action.Invoke`: gate on its own descriptor, then
/// dispatch through the same invoker the VALUE route (`BindingSource.Invoke`,
/// `BindingResolver.fs`) already uses — `BindingSources.CapabilityInvoker`, which
/// a host builds with `Capabilities.makeInvoker` so the registry's own admission
/// (the id resolves, the args validate, the policy decides) runs before any body.
///
/// Until 2576 this arm consulted the gate under the borrowed `AiTool` descriptor
/// and then only WARNED that no host dispatch was wired, so the vocabulary's
/// "covered by `Action.Invoke`" was covered on paper: a tree that asked was asking
/// a host that could not answer.
///
/// What comes back is DISCARDED. An effect returns nothing into tree-readable
/// state — `docs/security/ESCAPE-HATCHES.md`'s standing limit, which keeps
/// "export the rendering" from becoming "read the rendering". A `Deferred.Error`
/// (the registry's policy refusing or parking it, an unknown id, a failed body)
/// is a REFUSAL — noted, warned, `Denied` at the emission point — never
/// swallowed. `Pending` is what a host with no registry wired answers to every
/// invoke (the `BindingSources.empty` default) and also what a genuinely async
/// body answers until it settles, so it dispatches WITH a diagnostic naming the
/// state rather than in silence. A throwing invoker propagates, as every effect
/// does: `runRecorded` records it as `Failed` and re-raises.
let treeInvokeOutcome
    (runtime: Runtime.IFuaranRuntime)
    (invoker: string -> (string * string) list -> Fuaran.UI.Types.Deferred<obj>)
    (capabilityId: string)
    (args: (string * string) list)
    : Result<unit, string> =
    let refusal: string option ref = ref None

    let gated =
        applyDispatchGateOutcome runtime (Runtime.ActionDescriptor.Invoke capabilityId) (fun () ->
            match invoker capabilityId args with
            | Fuaran.UI.Types.Deferred.Ready _ -> ()
            | Fuaran.UI.Types.Deferred.Pending ->
                runtime.Warn(
                    sprintf
                        "[Fuaran] Action.Invoke(%s) is pending — the host's capability invoker settled no value; a host with no capability registry wired answers Pending to every invoke"
                        capabilityId
                )
            | Fuaran.UI.Types.Deferred.Error message -> refusal.Value <- Some message)

    match gated, refusal.Value with
    | Error reason, _ -> Error reason
    | Ok(), None -> Ok()
    | Ok(), Some message ->
        let reason =
            sprintf "Action.Invoke(%s) refused by the host's capability invoker: %s" capabilityId message

        runtime.Warn("[Fuaran] " + reason)
        Error reason

/// The recursive action interpreter. NOT the emission point — see
/// `runRecorded` below and the `Chain` note there.
///
/// `denied` accumulates every gate refusal observed anywhere in the (possibly
/// chained) interpretation, so the single OUTER emission point can classify the
/// gesture without consulting any gate a second time. Refusals are collected
/// rather than short-circuited because `Chain` genuinely runs its remaining
/// arms after one is refused, and a record that reported only the first would
/// mis-describe the gesture.
// Phase 1152 — `Action.Dispatch` is marked in-process-only by the IDL
// annotation, which renders as `[<Obsolete(…, false)>]`: FS0044 at every
// mention, and an error here under `TreatWarningsAsErrors`. Scoped off for this
// ONE declaration and reopened after it. This is the interpreter's `Dispatch`
// arm — the IN-PROCESS host itself, executing the case on the one path where it
// is not merely correct but the point. A warning here would be the compiler
// telling the intended consumer not to consume.
#nowarn "44"

let rec private runActionCore (ctx: IRenderCtx<'Msg>) (denied: string list ref) (action: Action<'Msg>) : unit =
    let note (r: Result<unit, string>) : unit =
        match r with
        | Ok() -> ()
        | Error reason -> denied.Value <- reason :: denied.Value

    let gate (descriptor: Runtime.ActionDescriptor) (effect: unit -> unit) : unit =
        note (applyDispatchGateOutcome ctx.Runtime descriptor effect)

    let stateWrite (key: string) (write: unit -> unit) : unit =
        note (treeStateWriteOutcome ctx.Runtime key write)

    match action with
    | Action.Dispatch msg -> ctx.Dispatch msg
    | Action.Chain actions ->
        for a in actions do
            runActionCore ctx denied a
    | Action.Call(ep, onResult, into) ->
        // Phase 428: a `Some` closure wins (exactly the pre-428 behaviour); the
        // declarative `into` target writes the response to its store slot and
        // the reactive subscriptions re-render readers. Both `None` is a
        // fire-and-forget command call (FUARAN073 warns at validate time). A
        // failed / undecodable call never reaches the callback — the host's
        // `Call` implementation surfaces it (the default BrowserRuntime warns)
        // and the target slot stays unwritten, so readers keep their
        // `OnLoading` surface rather than showing a silent wrong value.
        // Phase 1523 — destination-then-gate, exactly as `Action.Navigate` has
        // run since 782/1026. `endpoint` above re-wraps the bare string for the
        // seam; the SANITISED string is what reaches the runtime, so a call
        // never leaves through a spelling the policy did not see.
        note (
            treeCallOutcome ctx.Runtime ctx.Policy.Egress ep (fun safeEp ->
                let endpoint = ApiEndpoint safeEp

                match onResult, into with
                | Some f, _ -> ctx.Runtime.Call(endpoint, (fun raw -> ctx.Dispatch(f raw)))
                | None, Some target ->
                    ctx.Runtime.Call(
                        endpoint,
                        fun raw ->
                            match target with
                            | CallResultTarget.State key ->
                                // Scope-aware routing mirrors `Action.SetState` (Phase 266);
                                // host-reserved keys are refused (Phase 782) — the response
                                // target is as tree-declared as an `Action.SetState` key is.
                                stateWrite key (fun () ->
                                    match ctx.Policy.Scope with
                                    | Some scopeId -> (StateStore.forScope scopeId).Set(key, raw)
                                    | None -> StateStore.set key raw)
                            | CallResultTarget.Query name -> QueryStore.set name raw
                    )
                | None, None -> ctx.Runtime.Call(endpoint, ignore))
        )
    | Action.Notify(channel, payload) ->
        // Phase 782 — `Notify` publishes onto a host-addressable channel, so it
        // is gated like every other outbound effect. Before 782 it reached the
        // runtime with no gate consultation at all.
        gate (Runtime.ActionDescriptor.Notify channel) (fun () -> ctx.Runtime.Notify(channel, payload))
    // Phase 782 — sanitise-then-gate on the ACTION path, not only where an
    // href/src is rendered. See `treeNavigate`.
    //
    // Phase 1536 — RESOLVE, THEN GATE, and the order is the whole point. The
    // route is a `TextSource`, so it may be computed from what the reader is
    // looking at; the egress check and the dispatch gate then judge the
    // RESOLVED string. Gating the template would consult the policy about
    // `/orders/{id}`, a URL nobody navigates to, while the string the host
    // actually receives went unexamined — which is not a weaker check, it is a
    // check of the wrong subject.
    //
    // A route that does not resolve WARNS and navigates nowhere (FGP 3). It
    // must not degrade to the empty string the way a bound LABEL does: `""` is
    // a real navigation (this document, query and fragment stripped), so the
    // rendering degradation would become a navigation the author never asked
    // for. `tryResolveTextSource` is the resolution that reports rather than
    // degrades.
    | Action.Navigate(route, target) ->
        // The EMPTY resolution is refused beside the absent one, and on the
        // same reasoning rather than as a tidy-up: a `State` binding carrying a
        // declared default of `""` RESOLVES, to a string that is not a
        // destination. Both are "there is nothing to navigate to".
        match
            BindingResolver.tryResolveTextSource ctx.Sources route
            |> Option.filter (System.String.IsNullOrWhiteSpace >> not)
        with
        | None ->
            ctx.Runtime.Warn
                "[Fuaran] Action.Navigate route did not resolve to a destination — no navigation performed. A bound route whose source is absent or empty, or an i18n key with no translation, is not a destination."

            note (Error "Action.Navigate refused — route did not resolve to a destination")
        | Some resolved ->
            note (treeNavigateOutcome ctx.Runtime ctx.Policy.Egress resolved (performNavigation ctx.Runtime target))
    | Action.SetState(key, value, valueFrom) ->
        // Phase 782 — gated, and host-reserved keys refused. Scope-aware routing
        // (Phase 266): a guest rendered under `Some scopeId` writes to its own
        // isolated `StateStore.forScope` instance so its state never touches the
        // host's default store (mirrors BrowserRuntime.SetState — the `JVal`
        // payload lowers to a plain JS value via the bridge). The default
        // (`None`) delegates to the host runtime.
        // Phase 818 — `valueFrom` (value XOR valueFrom, decode-enforced)
        // evaluates AT DISPATCH TIME, inside the same gate + host-reserved
        // guard the literal path runs under. An unresolved / unliftable source
        // performs NO write and warns — a derived write must never silently
        // write a wrong value.
        gate (Runtime.ActionDescriptor.SetState key) (fun () ->
            stateWrite key (fun () ->
                let payload: JVal option =
                    match valueFrom, value with
                    | Some b, _ ->
                        (match BindingResolver.resolveJVal ctx.Sources b with
                         | BindingResolver.Resolved jv -> Some jv
                         | BindingResolver.NotResolved ->
                             ctx.Runtime.Warn(
                                 sprintf
                                     "[Fuaran] Action.SetState(%s) valueFrom did not resolve — no write performed."
                                     key
                             )

                             None
                         | BindingResolver.Errored m ->
                             ctx.Runtime.Warn(sprintf "[Fuaran] Action.SetState(%s) valueFrom errored: %s" key m)
                             None
                         | BindingResolver.I18nUnresolved k ->
                             ctx.Runtime.Warn(
                                 sprintf
                                     "[Fuaran] Action.SetState(%s) valueFrom is an unresolved i18n key '%s' — no write performed."
                                     key
                                     k
                             )

                             None)
                    | None, v -> v

                match payload with
                | None -> ()
                | Some jv ->
                    (match ctx.Policy.Scope with
                     | Some scopeId ->
                         let raw = Runtime.JsonBridge.jvalToJs jv
                         (StateStore.forScope scopeId).Set(key, raw)
                     | None -> ctx.Runtime.SetState(key, jv))))
    | Action.AiTool(toolName, args) ->
        gate (Runtime.ActionDescriptor.AiTool toolName) (fun () -> ctx.Runtime.InvokeAiTool(toolName, args))
    | Action.CommitLocal nodeId ->
        // Dispatch a DOM CustomEvent on window keyed on the
        // node id; the corresponding LocalBinding's useEffect listener
        // (mounted in LocalBindings.fs) drains its buffer through the
        // typed `OnCommit`. The event name is namespaced under
        // `fuaran-commit-local-` so cross-app collisions stay
        // structurally unlikely.
        //
        // Phase 782 — gated. No `IFuaranRuntime` member backs it, which is why it
        // was missed, but dispatching a window event IS a host-observable effect:
        // anything listening on `fuaran-commit-local-*` is reachable from a
        // decoded tree that names the right node id.
        gate (Runtime.ActionDescriptor.CommitLocal nodeId) (fun () ->
            let eventName = sprintf "fuaran-commit-local-%s" nodeId
            let evt = Browser.Dom.window.document.createEvent "CustomEvent"
            evt.initEvent (eventName, false, true)
            Browser.Dom.window.dispatchEvent (evt) |> ignore)
    | Action.WriteToClipboard text ->
        // Phase 782 — gated. The clipboard is a cross-application channel: a
        // decoded tree writing it can plant content a user later pastes
        // somewhere with authority.
        //
        // Phase 1126 — the payload is a `TextSource`, resolved HERE, at
        // dispatch time, through the same `BindingResolver.resolveTextSource` the surrounding tree
        // renders its labels through. Resolving at dispatch rather than at
        // decode is the whole point of the widening: what lands on the
        // clipboard is what the reader was looking at when they asked for it,
        // not what the document said when it arrived. The substrate seam
        // (`IFuaranRuntime.WriteToClipboard`) still takes a `string` — it
        // performs a write, it does not evaluate a tree.
        gate Runtime.ActionDescriptor.WriteToClipboard (fun () ->
            ctx.Runtime.WriteToClipboard(BindingResolver.resolveTextSource ctx.Sources text))
    | Action.Print ->
        // Phase 1124 — the reader's own print dialogue. Renderer-native, with no
        // `IFuaranRuntime` member behind it: `window.print()` is the browser's
        // own and takes no arguments, so a seam member would be a port for a
        // capability every browser host already has — the `CommitLocal`
        // precedent, which reaches `Browser.Dom.window` directly for the same
        // reason.
        //
        // GATED all the same, and for the reason `CommitLocal`'s comment gives:
        // "no `IFuaranRuntime` member backs it" is not "unreachable". A decoded
        // tree from an untrusted emitter raising an unbidden print dialogue is a
        // host-observable effect — modal, focus-stealing, and on some platforms
        // a physical act — so a default-deny host refuses it through the same
        // `CanDispatch` seam it refuses `Call` / `Navigate` / `AiTool`.
        //
        // Nothing is read back. `window.print()` returns unit, blocks until the
        // reader dismisses the dialogue, and reports neither whether they printed
        // nor what they chose; the tree therefore learns nothing about the reader,
        // which is what keeps this the least-disclosing effect in the gated set.
        gate Runtime.ActionDescriptor.Print (fun () -> Browser.Dom.window.print ())
    | Action.Confirm(prompt, onConfirm, onCancel) ->
        // Phase 1537 — ONE dispatch path, gated twice, and the ordering is the
        // whole of the security argument.
        //
        // The FIRST gate is this one: `ActionDescriptor.Confirm` asks whether
        // this tree may raise a dialogue at all. `window.confirm()` is modal,
        // steals focus and blocks the page, so a host rendering untrusted trees
        // must be able to refuse it — the `Print` reasoning exactly, and for the
        // same reason it is renderer-native with no `IFuaranRuntime` member
        // behind it.
        //
        // The SECOND gate is not written here, and that is the point. On
        // acceptance the continuation re-enters `runActionCore` — this same
        // function, from the top — so a `Navigate` inside it meets
        // `treeNavigateOutcome`'s egress check and its own descriptor, a
        // `SetState` meets the host-reserved-key guard, a `Call` meets
        // `treeCallOutcome`. There is no branch here that performs an effect
        // directly, so there is no way for a confirm to carry an action past a
        // gate that would have refused it standing alone.
        //
        // A refusal of the confirm itself performs NEITHER branch. The reader
        // was never asked, so neither answer happened; running `onCancel` would
        // report a refusal the reader did not make.
        //
        // The prompt resolves at DISPATCH time through the same `BindingResolver.resolveTextSource` the
        // surrounding tree renders its labels through (the `WriteToClipboard`
        // precedent), so a question may name what the reader is looking at.
        gate (Runtime.ActionDescriptor.Confirm(BindingResolver.resolveTextSource ctx.Sources prompt)) (fun () ->
            if Browser.Dom.window.confirm (BindingResolver.resolveTextSource ctx.Sources prompt) then
                runActionCore ctx denied onConfirm
            else
                onCancel |> Option.iter (runActionCore ctx denied))
    // Phase 2107 — never reached through `runActionAs`, which refuses a
    // gesture carrying a control arm before any member runs. Stated anyway,
    // fail-closed: a guard this interpreter does not evaluate must not read as
    // one that held.
    | Action.Choose _
    | Action.Require _ -> note (Error "control flow (Choose / Require) runs on the bounded loop only")
    | Action.Focus nodeId ->
        // Phase 1537 — move focus to the addressed node. Renderer-native for
        // the `Print` / `CommitLocal` reason: `.focus()` is the browser's own
        // and takes nothing a host could configure.
        //
        // GATED all the same. Focus theft is host-observable — it moves the
        // reader's caret and, on most engines, scrolls the element into view —
        // so a default-deny host refuses it through the same `CanDispatch` seam
        // it refuses `Call` / `Navigate` / `AiTool`.
        //
        // A node id that addresses nothing WARNS and moves nothing. It is not
        // an error: a document may address a node that a `Switch` branch or a
        // `Visible` predicate has legitimately removed from the flow, and
        // throwing there would take the whole gesture down. It is not silent
        // either — an author whose focus target never resolves has a defect,
        // and the warning is where they find it.
        gate (Runtime.ActionDescriptor.Focus nodeId) (fun () ->
            let selector =
                "[data-fuaran-node-id=\""
                + nodeId.Replace("\\", "\\\\").Replace("\"", "\\\"")
                + "\"]"

            let el = Browser.Dom.document.querySelector selector

            if isNull el then
                ctx.Runtime.Warn(
                    sprintf
                        "[Fuaran] Action.Focus('%s') addressed no rendered node — focus unchanged. The node may be absent from the tree, or removed from the flow by a Switch branch."
                        nodeId
                )
            else
                (el :?> Browser.Types.HTMLElement).focus ())
    | Action.ReadFileBody(fileRef, fileHandle, encoding, onRead) ->
        // Default-deny by shape (FGP 3): consult the policy gate before the
        // host reads the file. On allow, the runtime reads the blob (async at
        // the host level) and we dispatch `onRead body` from the callback —
        // mirroring how `Call`'s `onResult` is pre-wrapped with `dispatch`.
        // The generated case splits the id and the host-only handle; the
        // `IFuaranRuntime` seam keeps its `FileRef` record, so rebuild it at
        // the boundary. An absent `onRead` still reads (host effects fire) but
        // dispatches nothing.
        gate (Runtime.ActionDescriptor.ReadFileBody fileRef) (fun () ->
            let file: FileRef = { Id = fileRef; Handle = fileHandle }

            let dispatchRead =
                match onRead with
                | Some f -> fun (body: string) -> ctx.Dispatch(f body)
                | None -> ignore

            ctx.Runtime.ReadFileBody(file, encoding, dispatchRead))
    | Action.Invoke(capabilityId, args) ->
        // Phase 283 declared the effect; Phase 2576 dispatches it. The args go
        // to the invoker as the `(addr, value)` pairs the wire carries — the
        // VALUE route's own reading, and the registry validates them against the
        // capability's signature before the body runs. See `treeInvokeOutcome`.
        note (
            treeInvokeOutcome
                ctx.Runtime
                ctx.Sources.CapabilityInvoker
                capabilityId
                (args |> List.map (fun (a: InvokeArg) -> a.Addr, a.Value))
        )

#warnon "44"

/// **The single client-side emission point** (Phase 889). One record per user
/// gesture or agent operation, at the outer entry, with the outcome the
/// interpretation actually produced.
///
/// Why the outer entry and not inside the interpreter: `runActionCore` recurses
/// through `Action.Chain`, so emitting inside it would yield N records for one
/// gesture with no way to tell a chain from N clicks. A chain is ONE
/// invocation, and the default redaction mode renders it as the bare `Chain`
/// with no constituents — a deliberate decision, not something inherited from
/// the log-safe helper.
///
/// The Phase 330 interaction id is read from `ctx.SessionContext` PER DISPATCH,
/// never captured: the host's context is rebuilt per render because the id
/// changes every turn, and a cached id stamps the first interaction's id onto
/// every later one — a correlation worse than none, because it looks right.
///
/// A throwing effect is recorded as `Failed` and then RE-RAISED. Recording must
/// not change what the renderer propagates to React.
let private runRecorded (site: ActionInvocation.Site) (ctx: IRenderCtx<'Msg>) (action: Action<'Msg>) : ActionOutcome =
    let denied = ref []

    let outcome =
        try
            runActionCore ctx denied action

            match List.rev denied.Value with
            | [] -> ActionOutcome.Dispatched
            | reasons -> ActionOutcome.Denied(String.concat "; " reasons)
        with ex ->
            ActionInvocation.emit ctx.ActionSink site (ActionOutcome.Failed ex.Message) action
            reraise ()

    ActionInvocation.emit ctx.ActionSink site outcome action
    outcome

/// Phase 2107 — why this interpreter refuses `action` WHOLE, if it does.
/// `Choose` and `Require` are the bounded program core's arms, and the shard
/// that admitted them rules that control flow comes from that one evaluator,
/// never a second one written here. So a gesture reaching either arm anywhere
/// (the generated fold walks `Chain` members and `Confirm` continuations) runs
/// NOTHING: refusing only the arm would run the members after a guard, which
/// is the guard failing open.
let private controlFlowRefusal (action: Action<'Msg>) : string option =
    let reaches =
        Fuaran.UI.Generated.Action.fold
            (fun found a ->
                found
                || (match a with
                    | Action.Choose _
                    | Action.Require _ -> true
                    | _ -> false))
            false
            action

    if reaches then
        Some
            "[Fuaran] this gesture carries Action.Choose / Action.Require, which run on the bounded program loop only — refused whole, nothing ran."
    else
        None

let private runActionAs (provenance: AffordanceProvenance) (ctx: IRenderCtx<'Msg>) (action: Action<'Msg>) : unit =
    match controlFlowRefusal action, ctx.ActionSink with
    | Some reason, sink ->
        ctx.Runtime.Warn reason

        match sink with
        | None -> ()
        | Some _ ->
            let site =
                ActionInvocation.clientSite provenance ctx.CurrentNodeId (Map.tryFind promptIdKey ctx.SessionContext)

            ActionInvocation.emit ctx.ActionSink site (ActionOutcome.Denied reason) action
    | None, sink ->
        match sink with
        | None ->
            // Recording off — the shipped default. No ref cell, no site, no record.
            runActionCore ctx (ref []) action
        | Some _ ->
            let site =
                ActionInvocation.clientSite provenance ctx.CurrentNodeId (Map.tryFind promptIdKey ctx.SessionContext)

            runRecorded site ctx action |> ignore

/// Interpret a TREE-DECLARED action — the shape every authored handler takes.
let runAction (ctx: IRenderCtx<'Msg>) (action: Action<'Msg>) : unit =
    runActionAs AffordanceProvenance.TreeDeclared ctx action

/// Interpret a RENDERER-SYNTHESISED action — Phase 860's O2-A / Phase 866's
/// general rule, where the wire names a capability and the renderer draws the
/// affordance and dispatches an existing `Action` through this same gate.
///
/// Separate from `runAction` for exactly one reason and it is not cosmetic: the
/// resulting records genuinely answer "what did the user do" (they clicked a
/// sort header) but they are NOT actions any author or model emitted. A corpus
/// that cannot tell them apart attributes renderer behaviour to the emitter.
let runSynthesisedAction (ctx: IRenderCtx<'Msg>) (action: Action<'Msg>) : unit =
    runActionAs AffordanceProvenance.RendererSynthesised ctx action

/// Phase 2559 — interpret an AGENT-INITIATED action: one an agent reached
/// through the affordance `affordanceId` on the node at `nodePath`. It runs the
/// interpreter a user's gesture runs, so every case meets the same gates, and
/// the record says `AgentOperation`, naming the affordance.
///
/// Whether the agent may operate this affordance at all is the caller's
/// question, asked first (`ActionDescriptor.Operate`). This answers what the
/// node's own action did.
///
/// The outcome is RETURNED because there is no React above an operation to
/// propagate to: a throwing effect is `Failed` here, as it is in the record.
let interpretOperation
    (ctx: IRenderCtx<'Msg>)
    (affordanceId: string)
    (nodePath: string)
    (action: Action<'Msg>)
    : ActionOutcome =
    let site =
        ActionInvocation.operationSite affordanceId nodePath (Map.tryFind promptIdKey ctx.SessionContext)

    try
        runRecorded site ctx action
    with ex ->
        ActionOutcome.Failed ex.Message
