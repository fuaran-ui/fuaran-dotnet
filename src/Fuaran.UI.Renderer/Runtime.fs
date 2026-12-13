module Fuaran.UI.Renderer.Runtime

#nowarn "3261"

// ============================================================================
//  Fuaran — Action runtime substrate (§4b Action<'Msg>, session 3b)
//
//  Session 3a wired `Action.Dispatch` + `Action.Chain` through to the caller's
//  Elmish `dispatch`. The other five `Action` kinds (Call / Notify / Navigate
//  / SetState / AiTool) need runtime infrastructure that lives outside the
//  typed-tree library — HTTP client, notification channel, router, state
//  store, AI-tool registry. Session 3b encapsulates those behind a single
//  `IFuaranRuntime` interface the caller supplies.
//
//  Why an interface vs a record of callbacks?  Interfaces give consumers a
//  clean unit of override (override one method, inherit the rest from a
//  base class); callback-records force the consumer to construct every
//  field even when defaulting four of five to no-ops.  Same pattern a host
//  platform uses for its query-bus / peer-client interfaces.
//
//  FGP 2 (standalone posture): the renderer must not pull in the
//  downstream orchestration tier's diagnostics surface (forbidden by §4l
//  down-shift portability — `Fuaran.UI.Renderer` must stay platform-agnostic).
//  The `Warn` member is the seam the platform adapter hooks to route
//  warnings through the orchestration tier's diagnostics per FGP 4 — but
//  the renderer itself stays decoupled.
//
//  `LayoutObserver` is an additional opt-in seam carrying an
//  `ILayoutObserver` instance when the host has wired one (e.g. via a
//  platform adapter's layout-observation wiring). Default `None`; the
//  renderer's recursive `render` honours it by emitting the
//  `data-fuaran-node-id` attribute that the observer's MutationObserver
//  self-discovers — no per-element ref callback is required at the
//  renderer layer.
// ============================================================================

open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.LayoutObserver
open Fuaran.UI.Renderer.ReactBinding

/// JS ↔ `JVal` structural bridges (Fable). Every seam where the renderer
/// meets a dynamic JS value — resumed action payloads, AG Grid row objects,
/// custom-renderer React props, the browser state store — crosses through
/// these two functions, so the structured payload contract holds right up to
/// the JS boundary.
module JsonBridge =
    open Fable.Core
    open Fable.Core.JsInterop

    let private isBlockedJsKey (k: string) : bool =
        isNull k || k = "__proto__" || k = "constructor" || k = "prototype"

    let private checkJsonDepth (fnName: string) (depth: int) : unit =
        if depth > Fuaran.UI.WireLimits.MaxJsonDepth then
            failwith (
                sprintf "JsonBridge.%s: nesting exceeds MaxJsonDepth (%d)" fnName Fuaran.UI.WireLimits.MaxJsonDepth
            )

#if FABLE_COMPILER
    [<Emit("new Set()")>]
    let private mkVisitedSet () : obj = jsNative

    [<Emit("$0.has($1)")>]
    let private visitedHas (visited: obj) (value: obj) : bool = jsNative

    [<Emit("$0.add($1)")>]
    let private visitedAdd (visited: obj) (value: obj) : obj = jsNative

    [<Emit("$0.delete($1)")>]
    let private visitedRemove (visited: obj) (value: obj) : bool = jsNative

    [<Emit("(Object.defineProperty($0, $1, { value: $2, writable: true, enumerable: true, configurable: true }), undefined)")>]
    let private defineOwnProp (target: obj) (key: string) (value: obj) : unit = jsNative
#else
    let private mkVisitedSet () : obj =
        box (System.Collections.Generic.HashSet<obj>(System.Collections.Generic.ReferenceEqualityComparer.Instance))

    let private visitedHas (visited: obj) (value: obj) : bool =
        (unbox<System.Collections.Generic.HashSet<obj>> visited).Contains value

    let private visitedAdd (visited: obj) (value: obj) : obj =
        (unbox<System.Collections.Generic.HashSet<obj>> visited).Add value |> ignore
        visited

    let private visitedRemove (visited: obj) (value: obj) : bool =
        (unbox<System.Collections.Generic.HashSet<obj>> visited).Remove value

    let private defineOwnProp (target: obj) (key: string) (value: obj) : unit = target?(key) <- value
#endif

    let rec private jsToJValAt (depth: int) (visited: obj) (o: obj) : JVal =
        if isNull o then
            JStr ""
        else
            match o with
            | :? string as s -> JStr s
            | :? bool as b -> JBool b
            | :? float as n ->
                if
                    not (System.Double.IsNaN n)
                    && not (System.Double.IsInfinity n)
                    && System.Math.Floor n = n
                    && n >= -2147483648.0
                    && n <= 2147483647.0
                then
                    JInt(int n)
                else
                    JFloat n
            | _ ->
                checkJsonDepth "jsToJVal" depth

                if visitedHas visited o then
                    failwith "JsonBridge.jsToJVal: cyclic JS object or array reference detected"

                visitedAdd visited o |> ignore

                try
                    if JS.Constructors.Array.isArray o then
                        JArr(unbox<obj[]> o |> Array.toList |> List.map (jsToJValAt (depth + 1) visited))
                    else
                        JObj(
                            JS.Constructors.Object.keys o
                            |> Seq.toList
                            |> List.choose (fun k ->
                                if isBlockedJsKey k then
                                    None
                                else
                                    let v: obj = o?(k)

                                    if isNull v then
                                        None
                                    else
                                        Some(k, jsToJValAt (depth + 1) visited v))
                        )
                finally
                    visitedRemove visited o |> ignore

    /// Structural JS value → `JVal`. The wire model has no null, so `null` /
    /// `undefined` fields are DROPPED inside objects (absence is the
    /// encoding) and map to `JStr ""` at the root (a display-safe degenerate
    /// value). Integral JS numbers bridge to `JInt` (mirroring the decoder's
    /// number policy); everything else stays `JFloat`. Enforces
    /// `WireLimits.MaxJsonDepth` and rejects cyclic object/array graphs while
    /// permitting non-cyclic shared references (DAGs).
    let jsToJVal (o: obj) : JVal = jsToJValAt 1 (mkVisitedSet ()) o

    let rec private jvalToJsAt (depth: int) (j: JVal) : obj =
        match j with
        | JStr s -> box s
        | JInt i -> box i
        | JBool b -> box b
        | JFloat f -> box f
        | JArr xs ->
            checkJsonDepth "jvalToJs" depth

            box (xs |> List.map (jvalToJsAt (depth + 1)) |> List.toArray)
        | JObj fields ->
            checkJsonDepth "jvalToJs" depth

            let target = obj ()

            for (k, v) in fields do
                if not (isBlockedJsKey k) then
                    defineOwnProp target k (jvalToJsAt (depth + 1) v)

            target

    /// `JVal` → plain JS value (numbers as JS numbers, arrays as JS arrays,
    /// objects as plain JS objects) — the shape React props, the state store,
    /// and host runtime callbacks consume. Prototype-pollution keys (`__proto__`,
    /// `constructor`, `prototype`) are filtered and own properties are defined via
    /// `Object.defineProperty`.
    let jvalToJs (j: JVal) : obj = jvalToJsAt 1 j

/// One registered custom renderer, as a DESCRIPTION rather than as the thing
/// itself (Phase 1743). The render function is a closure and is deliberately
/// absent: this record exists so a host can REPORT which guest renderers it
/// admits, and a report that handed back the renderer would be a second way to
/// reach it.
///
/// `HasContentHash` is the mediation half of the same fact. A registration
/// carrying a hash is one a tree's own declared hash can be checked against; one
/// without it is a renderer no declared hash can ever match, which is a
/// different posture and is why the flag rides beside the ids rather than being
/// inferred from them.
type CustomRendererRegistration =
    {
        /// The render scope the renderer is reachable from; `None` is the root
        /// scope a plain `render` runs under.
        Scope: string option
        ModuleId: string
        ComponentId: string
        HasContentHash: bool
    }

// ─── DOM-mount Custom renderers (Phase 2513) ───────────────────────────────
//
// The second form a `Custom` renderer can take. The React form above hands the
// renderer a `RenderedElement`, so a third-party widget written against the plain
// DOM had to be wrapped in a React component by the host before it could be
// registered. A DOM mount needs no wrapper: the renderer gives it an element and
// the node's props, and it hands back an update and a dispose.
//
// The contract names DOM and prop-bag types only, never a React or Feliz type,
// so it does not change if the client renderer stops emitting React elements.
// What adapts it to React is `DomMountHost` below, and that is the only part a
// different emitter replaces.
//
// Not to be confused with `NodeKind.Mount` (Phase 265), which composes a GUEST
// TREE under its own scope, nor with a hydration island (`Fuaran.asIsland`,
// Phase 163), which marks a subtree the server emits statically and the client
// hydrates. A DOM mount is a `Custom` node whose body is foreign DOM.

/// What a started DOM mount hands back (Phase 2513). The renderer calls
/// `Update` with the node's new props when they change, and `Dispose` once,
/// when the node leaves the tree. Both run synchronously after the renderer's
/// DOM commit.
type CustomDomHandle =
    {
        /// Deliver changed props. Not called for a re-render whose props are
        /// equal to the last ones delivered.
        Update: Map<string, JVal> -> unit
        /// Release everything the mount created. After it returns, the renderer
        /// may remove the element.
        Dispose: unit -> unit
    }

/// A `Custom` renderer written against the DOM rather than against React
/// (Phase 2513). Register it with `CustomRendererRegistry.RegisterDomMount`.
type CustomDomMount =
    {
        /// Start the widget. `element` is a `div` the renderer created for this
        /// node and emptied; the widget owns its children until `Dispose`
        /// returns. Called once per appearance of the node in the tree.
        Mount: Browser.Types.HTMLElement -> Map<string, JVal> -> CustomDomHandle
        /// Plain text shown in the element until the mount runs, and the whole
        /// of what a server render emits for the node. It is emitted as text and
        /// never parsed as markup.
        Fallback: Map<string, JVal> -> string
    }

/// Which of the two forms a `Custom` registration takes (Phase 2887). The form
/// is a different trust boundary, not a different spelling of one: a React-form
/// renderer returns an element the renderer places, while a DOM mount is handed
/// a live element in the document and can reach anything the page can. The
/// registry records it when the renderer is registered, because the table holds
/// a closure either way and nothing about a closure says which form built it.
[<RequireQualifiedAccess>]
type CustomRendererForm =
    /// Registered with `Register`, `RegisterInScope` or `RegisterContract`: the
    /// renderer returns a `RenderedElement`.
    | ReactElement
    /// Registered with `RegisterDomMount` or `RegisterDomMountInScope`: the
    /// renderer is a `CustomDomMount` given a live DOM element.
    | DomMount

/// The React side of a DOM mount: one function component per mounted node.
/// Internal, because the contract is `CustomDomMount`; this module is how the
/// current emitter honours it, and the `Custom` arm in `Render.fs` is its only
/// other caller.
module internal DomMountHost =
    open Fable.Core

    /// What a failed mount renders instead, built by whoever routed the failure.
    type Failure = { View: unit -> RenderedElement }

    /// How a DOM mount's failures reach the renderer. The `Custom` arm supplies
    /// it, because only the arm knows the node id, the telemetry sink and
    /// whether an `ErrorBoundary` encloses the node.
    type Route =
        {
            /// A mount or an update threw. Report it, and return what to show.
            Fail: string -> Failure
            /// A dispose threw. There is nothing left to show, so it is reported only.
            Warn: string -> unit
        }

    type private Props =
        {| key: string
           moduleId: string
           componentId: string
           mount: CustomDomMount
           props: Map<string, JVal>
           fallback: string
           route: Route option |}

    [<Import("cloneElement", "react")>]
    let private cloneElement (element: RenderedElement) (props: obj) : RenderedElement = Util.jsNative

    [<Emit("($0 != null && $0.type === $1)")>]
    let private isElementOf (element: RenderedElement) (componentFn: obj) : bool = Util.jsNative

    let private host (p: Props) : RenderedElement =
        let element = React.useElementRef ()
        let handle = React.useRef (None: CustomDomHandle option)
        let delivered = React.useRef p.props
        // The fallback the element was first emitted with. Kept, so a later
        // render never hands React a different text to write over the widget.
        let fallback = React.useRef p.fallback
        let failed, setFailed = React.useState (None: Failure option)

        let name = p.moduleId + "." + p.componentId

        let fail (stage: string) (ex: exn) : unit =
            let message = sprintf "the DOM mount %s threw in %s: %s" name stage ex.Message

            let failure =
                match p.route with
                | Some route -> route.Fail message
                | None ->
                    eprintfn "[Fuaran] %s" message
                    { View = fun () -> Html.div [ prop.text (sprintf "[fuaran:custom %s — %s]" name message) ] }

            setFailed (Some failure)

        let release () : unit =
            match handle.current with
            | None -> ()
            | Some h ->
                handle.current <- None

                try
                    h.Dispose()
                with ex ->
                    let message = sprintf "the DOM mount %s threw in dispose: %s" name ex.Message

                    match p.route with
                    | Some route -> route.Warn message
                    | None -> eprintfn "[Fuaran] %s" message

        // Mount once, after the element is in the document; dispose when the
        // node leaves the tree. A layout effect, so the widget is in place before
        // anything scheduled after the commit (the exposed-ids walk among them).
        React.useLayoutEffect (
            (fun () ->
                match element.current with
                | None -> ()
                | Some el ->
                    try
                        el.textContent <- ""
                        handle.current <- Some(p.mount.Mount el p.props)
                        delivered.current <- p.props
                    with ex ->
                        fail "mount" ex

                release),
            [||]
        )

        // Deliver changed props to a running mount.
        React.useLayoutEffect (fun () ->
            match handle.current with
            | Some h when delivered.current <> p.props ->
                delivered.current <- p.props

                try
                    h.Update p.props
                with ex ->
                    release ()
                    fail "update" ex
            | _ -> ())

        // Distinct keys, so a failure replaces the element outright rather than
        // asking React to reconcile children the widget created.
        match failed with
        | Some failure -> React.KeyedFragment("failed", [ failure.View() ])
        | None -> Html.div [ prop.key "mounted"; prop.ref element; prop.text fallback.current ]

    /// The element a DOM-mount registration renders: the host component, keyed
    /// on the renderer's ids so a different `Custom` at the same place mounts
    /// afresh rather than inheriting this one's widget. Browser-only, like every
    /// element this renderer builds.
    let element
        (moduleId: string)
        (componentId: string)
        (mount: CustomDomMount)
        : Map<string, JVal> -> RenderedElement =
        fun props ->
#if FABLE_COMPILER
            ReactInterop.createComponent
                (box host)
                (box
                    {| key = moduleId + "." + componentId
                       moduleId = moduleId
                       componentId = componentId
                       mount = mount
                       props = props
                       fallback = mount.Fallback props
                       route = (None: Route option) |})
#else
            raise (
                System.NotSupportedException(
                    sprintf "the DOM mount %s.%s builds its element only in the browser" moduleId componentId
                )
            )
#endif

    /// True when `element` is a DOM mount's host element.
    let isHost (element: RenderedElement) : bool =
#if FABLE_COMPILER
        isElementOf element (box host)
#else
        ignore element
        false
#endif

    /// The host element with its failure route attached.
    let withRoute (route: Route) (element: RenderedElement) : RenderedElement =
        cloneElement element (box {| route = Some route |})

/// Registry for consumer-side custom renderers. Holds a
/// dictionary keyed on `(moduleId, componentId)` whose values produce
/// `RenderedElement` from the typed-tree prop bag. The renderer's `Custom`
/// arm consults `IFuaranRuntime.TryRenderCustom` first; this class is the
/// canonical implementation hosts use to populate the runtime side.
///
/// Originally the `NodeKind.Custom` arm rendered only a labelled
/// placeholder; consumers had no API to register a real renderer. Now
/// any host (platform adapter, standalone browser-runtime consumer,
/// the test runner) can construct a registry, register renderers
/// keyed on `(moduleId, componentId)`, and pass it into the runtime
/// constructor (`MutableRuntime` for tests, `BrowserRuntime` for the
/// browser).
type CustomRendererRegistry() =
    // Phase 783 — the key gains a RENDER SCOPE. It was `(moduleId, componentId)`
    // process-wide, and lookup was a raw `TryGetValue` on ids taken straight off
    // the wire, so any decoded tree could invoke any renderer registered anywhere
    // in the process, with attacker-chosen props. That is a confused deputy: a
    // renderer registered for a privileged admin surface was reachable from a
    // tree rendered on a public one, and nothing in the language could express
    // "not from there".
    //
    // `None` is the ROOT scope — what a plain `render` / `renderWithSources` runs
    // under, and where the unscoped `Register` overloads land, so existing hosts
    // are unaffected. A host separates surfaces by rendering them under distinct
    // scopes (`renderWithSourcesInScope`) and registering each surface's
    // renderers with `RegisterInScope`; a mounted guest already renders under its
    // own scope, so a guest reaches only what was registered for it.
    let renderers =
        System.Collections.Generic.Dictionary<
            string option * string * string,
            (Map<string, JVal> -> RenderedElement) * ContentHash option * CustomRendererForm
         >()

    /// Register (or replace) a renderer keyed on the module + component id, in
    /// the ROOT render scope (`None`) — the scope a plain `render` runs under.
    /// Subsequent renders of `NodeKind.Custom(moduleId, componentId, props,
    /// ...)` invoke `renderFn props` and use the returned element.
    /// Optional `contentHash` carries the registered
    /// renderer's source hash so the renderer's pre-dispatch verification
    /// can compare it against any hash the tree declares. Callers that
    /// omit the hash argument continue working — hash verification is
    /// opt-in on both sides.
    member _.Register
        (
            moduleId: string,
            componentId: string,
            renderFn: Map<string, JVal> -> RenderedElement,
            ?contentHash: ContentHash
        ) : unit =
        renderers[(None, moduleId, componentId)] <- (renderFn, contentHash, CustomRendererForm.ReactElement)

    /// Register (or replace) a renderer reachable ONLY from trees rendered under
    /// `scope` (Phase 783). A tree rendered under a different scope — or under the
    /// root scope — cannot address it, and gets the unregistered placeholder.
    member _.RegisterInScope
        (
            scope: string,
            moduleId: string,
            componentId: string,
            renderFn: Map<string, JVal> -> RenderedElement,
            ?contentHash: ContentHash
        ) : unit =
        renderers[(Some scope, moduleId, componentId)] <- (renderFn, contentHash, CustomRendererForm.ReactElement)

    /// Register (or replace) a DOM mount (Phase 2513) for `(moduleId, componentId)`
    /// in the ROOT render scope. It lands in the same table as a React-form
    /// renderer and is reached by the same scoped lookup, so the `Custom` arm's
    /// hash check and exposed-ids walk apply to it unchanged. Registering either
    /// form for a key replaces the other.
    member _.RegisterDomMount
        (moduleId: string, componentId: string, mount: CustomDomMount, ?contentHash: ContentHash)
        : unit =
        renderers[(None, moduleId, componentId)] <-
            (DomMountHost.element moduleId componentId mount, contentHash, CustomRendererForm.DomMount)

    /// Register (or replace) a DOM mount reachable ONLY from trees rendered under
    /// `scope`, on `RegisterInScope`'s terms (Phase 783, Phase 2513).
    member _.RegisterDomMountInScope
        (scope: string, moduleId: string, componentId: string, mount: CustomDomMount, ?contentHash: ContentHash)
        : unit =
        renderers[(Some scope, moduleId, componentId)] <-
            (DomMountHost.element moduleId componentId mount, contentHash, CustomRendererForm.DomMount)

    /// Register a typed Custom **contract** (Phase 164) — one call wires the
    /// decode + render + the contract's derived content hash. A decode failure
    /// renders a labelled placeholder naming the failing key + emits a
    /// diagnostic (12.D, both pipelines via `eprintfn`), never a blank box. The
    /// four-way agreement (encode / client decode / server decode / hash)
    /// becomes structural — one contract value drives all of them.
    member this.RegisterContract(contract: Fuaran.UI.CustomContract<'Props>, render: 'Props -> RenderedElement) : unit =
        let wrapped (props: Map<string, JVal>) : RenderedElement =
            match contract.Decode props with
            | Ok p -> render p
            | Error e ->
                eprintfn
                    "[Fuaran] Custom decode failed for %s.%s — key '%s': %s"
                    contract.ModuleId
                    contract.ComponentId
                    e.Key
                    e.Message

                Html.div
                    [ prop.className (
                          sprintf
                              "fuaran-kind-custom-placeholder fuaran-custom-decode-error fuaran-custom-%s-%s"
                              contract.ModuleId
                              contract.ComponentId
                      )
                      prop.custom ("data-fuaran-custom-decode-error", e.Key)
                      prop.text (
                          sprintf
                              "[fuaran:custom %s.%s — decode error (key '%s'): %s]"
                              contract.ModuleId
                              contract.ComponentId
                              e.Key
                              e.Message
                      ) ]

        this.Register(contract.ModuleId, contract.ComponentId, wrapped, contract.Hash)

    /// Look up a ROOT-scope renderer; returns `Some element` when registered,
    /// `None` when the renderer is not registered (the renderer's Custom arm then
    /// falls back to the labelled placeholder).
    member this.TryRender(moduleId: string, componentId: string, props: Map<string, JVal>) : RenderedElement option =
        this.TryRenderInScope(None, moduleId, componentId, props)

    /// Scope-constrained lookup (Phase 783). `scope` is the render scope the
    /// current tree is running under (`RenderContext.Policy.Scope`); `None` is the root
    /// scope. There is deliberately NO fallback to another scope — falling back
    /// would make the scoping advisory, which is the same as not having it.
    member _.TryRenderInScope
        (scope: string option, moduleId: string, componentId: string, props: Map<string, JVal>)
        : RenderedElement option =
        match renderers.TryGetValue((scope, moduleId, componentId)) with
        | true, (fn, _, _) -> Some(fn props)
        | false, _ -> None

    /// Parallel accessor exposing the registered
    /// renderer's optional `ContentHash` alongside the render function.
    /// The renderer's Custom arm uses this to perform hash verification
    /// before dispatch; `TryRender` is kept stable so hosts
    /// implementing `IFuaranRuntime` directly don't need updating.
    member this.TryGet
        (moduleId: string, componentId: string)
        : ((Map<string, JVal> -> RenderedElement) * ContentHash option) option =
        this.TryGetInScope(None, moduleId, componentId)

    /// Scope-constrained twin of `TryGet` (Phase 783). No cross-scope fallback.
    member _.TryGetInScope
        (scope: string option, moduleId: string, componentId: string)
        : ((Map<string, JVal> -> RenderedElement) * ContentHash option) option =
        match renderers.TryGetValue((scope, moduleId, componentId)) with
        | true, (fn, contentHash, _) -> Some(fn, contentHash)
        | false, _ -> None

    /// True when at least one renderer is registered.
    member _.Count: int = renderers.Count

    /// **What is registered, not merely how much** (Phase 1743). `Count` answers
    /// a cardinality across every scope and names nothing, so a report built on
    /// it could say a door was open and not say what opened it — which is half a
    /// finding, and the half an assessor cannot act on.
    ///
    /// Deterministically ordered, because a dictionary's enumeration order is
    /// not: a report whose findings reorder between two runs over the same
    /// registry reads as a change when nothing changed. The render function
    /// itself is deliberately NOT carried — it is a closure, it is not
    /// describable, and nothing that reports on a door needs to be able to open
    /// it.
    member _.Registrations: CustomRendererRegistration list =
        [ for entry in renderers do
              let scope, moduleId, componentId = entry.Key
              let _, contentHash, _ = entry.Value

              { Scope = scope
                ModuleId = moduleId
                ComponentId = componentId
                HasContentHash = contentHash.IsSome } ]
        |> List.sortBy (fun r -> r.Scope, r.ModuleId, r.ComponentId)

    /// **Which form a registration takes** (Phase 2887): `Some` the form of the
    /// renderer registered for the registration's scope and ids, `None` when
    /// nothing is registered there. A member beside `Registrations` rather than a
    /// field on `CustomRendererRegistration`, because a record gaining a field is
    /// a breaking change to every host that constructs one. Registering either
    /// form for a key replaces the other, and the form follows the latest
    /// registration.
    member _.FormOf(registration: CustomRendererRegistration) : CustomRendererForm option =
        match renderers.TryGetValue((registration.Scope, registration.ModuleId, registration.ComponentId)) with
        | true, (_, _, form) -> Some form
        | false, _ -> None

/// Describes a host-effecting action presented to the dispatch policy gate
/// (`IFuaranRuntime.CanDispatch`, Phase 119) BEFORE the renderer invokes the
/// corresponding runtime effect. Closed + structural so a gate can switch on
/// it without a `'Msg`-aware codec.
///
/// Phase 782 closed the set: it now covers **every wire-survivable action that
/// reaches a host substrate**. Until then it covered only `Call` / `Navigate` /
/// `AiTool` / `ReadFileBody` / `ApplyTreeOp`, and `Notify` / `SetState` /
/// `WriteToClipboard` / `CommitLocal` called their substrates with no gate
/// consultation at all — so a host with a perfect deny-all policy still could
/// not refuse a decoded tree's `SetState`, which writes the process-global
/// `StateStore` (persisted, on the browser path, in a key namespace shared with
/// host-owned keys). "Route through their own substrates" was never a reason
/// they were unreachable; it was only a reason nobody had wired them up.
[<RequireQualifiedAccess>]
type ActionDescriptor =
    | Call of endpoint: string
    | Navigate of route: string
    | AiTool of toolName: string
    /// An EFFECT-route `Action.Invoke` of the host-registered capability
    /// `capabilityId` (Phase 2576). Until 2576 the arm borrowed `AiTool`, so a
    /// host could not permit a capability without permitting a tool of the same
    /// name, and the vocabulary's "permitting a chart rasterise permits nothing
    /// else" was not what the gate enforced. The id is author-declared (grade B
    /// in `docs/ACTION-LOG-PRIVACY.md`), so it is carried; the arguments are
    /// not — they can be the reader's own values, and the decision is "may this
    /// tree invoke THIS capability".
    | Invoke of capabilityId: string
    /// A `ReadFileBody` of the selected file identified by `fileId`
    /// (Phase 136). Reading a user-selected file's bytes is a host-effecting
    /// action, so it joins the gated set — a default-deny host (BYOK
    /// playground, etc.) can refuse file reads through the same seam it
    /// refuses `Call` / `Navigate` / `AiTool`.
    | ReadFileBody of fileId: string
    /// An in-page `apply(treeOpJson)` from the debug-introspection REPL
    /// (`window.__fuaran`, Phase 90). A live console mutation is a
    /// tree-mutating effect, so it joins the gated set — the same default-deny
    /// contract an AI-tool dispatch obeys (FGP 3). A host that denies mutation
    /// (BYOK playground, read-only embed) refuses in-page applies through the
    /// same `CanDispatch` seam it refuses `Call` / `Navigate` / `AiTool`. The
    /// `summary` is the raw op JSON (or a truncation) — the renderer does not
    /// decode the op (the apply engine lives outside the renderer's Fable
    /// graph), so the gate decides on the opaque payload, and the host's
    /// apply handler decodes only after the gate allows.
    | ApplyTreeOp of summary: string
    /// A `Notify` publication on a named channel (Phase 782). The channel name
    /// is host-addressable — a decoded tree naming a channel the host listens on
    /// is injecting into the host's own message plane, so it is gated like any
    /// other outbound effect.
    | Notify of channel: string
    /// A `SetState` write of `key` (Phase 782). The gate sees the key, so a host
    /// policy can be per-key rather than all-or-nothing. Note the key namespace
    /// is ALSO closed structurally — `StateStore.HostReservedPrefix` keys are
    /// unaddressable from a tree-originated write regardless of gate policy.
    | SetState of key: string
    /// A clipboard write (Phase 782). The text is deliberately NOT carried: a
    /// clipboard payload is user data, and a gate that logs its descriptor would
    /// then log it. The decision is "may this tree write the clipboard at all".
    | WriteToClipboard
    /// A `CommitLocal` flush for `nodeId` (Phase 782). It dispatches a DOM
    /// CustomEvent, which is a host-observable effect even though no
    /// `IFuaranRuntime` member backs it.
    | CommitLocal of nodeId: string
    /// A print-dialogue request (Phase 1124). Payload-free, like
    /// `WriteToClipboard` and for a stronger reason — the clipboard descriptor
    /// withholds its text deliberately, where this one has no text to withhold.
    /// The decision is the whole of it: "may this tree open the reader's print
    /// dialogue at all". It is in the gated set because an unbidden modal that
    /// steals focus, and on some platforms starts a physical act, is
    /// host-observable however little it discloses — the `CommitLocal`
    /// reasoning, which is likewise backed by no `IFuaranRuntime` member.
    | Print
    /// A confirm-before-action dialogue (Phase 1537). Carries the RESOLVED
    /// prompt, so a host policy can be per-question rather than all-or-nothing
    /// — the `SetState` key / `Export` node-id shape.
    ///
    /// Carrying the prompt is a deliberate exception to the `WriteToClipboard`
    /// withholding rule, and the two cases differ in what the text IS. A
    /// clipboard payload is the reader's own data by construction; a prompt is
    /// a question the AUTHOR wrote, and it is about to be shown to the reader
    /// on screen — so a gate that logs its descriptor logs something already
    /// on display. It is author-declared vocabulary, grade B in
    /// `docs/ACTION-LOG-PRIVACY.md`, and it is what makes a per-question policy
    /// expressible at all.
    ///
    /// A BOUND prompt resolves before it reaches here, so a question that names
    /// what the reader selected can carry the reader's selection into this
    /// string. A host that persists denials and renders untrusted trees should
    /// treat it as it treats a rendered label, which is what it is.
    ///
    /// Gating it is the first of TWO gates, never the only one: the
    /// continuation re-enters the ordinary dispatch entry, so the action a
    /// confirmed dialogue performs meets its own descriptor. A confirm is not a
    /// way to reach an effect a host refuses.
    | Confirm of prompt: string
    /// A focus move to `nodeId` (Phase 1537). In the gated set on the `Print`
    /// reasoning: moving the reader's caret — and, on most engines, scrolling
    /// the element into view — is host-observable even though no
    /// `IFuaranRuntime` member backs it, which is `CommitLocal`'s position
    /// exactly.
    ///
    /// The node id is author-declared, so it is carried in full and a policy
    /// can be per-node. Nothing is read back: focusing reports neither where
    /// focus was nor whether it moved, so the tree learns nothing about the
    /// reader.
    | Focus of nodeId: string
    /// A grid export (Phase 1125) — the reader has activated a grid's export
    /// control and a file is about to be written to their machine. Carries the
    /// grid's node id, so a host policy can be per-grid rather than
    /// all-or-nothing, exactly as `SetState` carries its key.
    ///
    /// Gated even though the act is reader-initiated and the content is data
    /// the reader is already looking at. Two things distinguish it from a
    /// harmless rendering. It PUTS A FILE ON THE READER'S DISK, which is the
    /// one effect in this set that outlives the page; and the file is named by
    /// the tree, so a decoded tree from an untrusted emitter chooses what
    /// appears in a download list. A host rendering untrusted trees refuses it
    /// through the same `CanDispatch` seam it refuses `Call` / `Navigate` /
    /// `AiTool`, and a host that allows everything — every default runtime —
    /// behaves exactly as it did before the affordance existed.
    ///
    /// Nothing is read back: the export writes a file and returns unit, so the
    /// tree learns nothing about the reader, not even whether they kept it.
    | Export of nodeId: string
    /// A large-binary upload (Phase 1117) — a reader has selected a file into
    /// an upload that declares a host-registered `destination`, and the file's
    /// BYTES are about to leave the client for that destination.
    ///
    /// This is the largest effect in the set and the one whose gating is least
    /// optional. `Export` writes a file the reader is already looking at onto
    /// their own disk; this SENDS the reader's own file somewhere else. Carries
    /// the destination id, so a host policy can be per-destination rather than
    /// all-or-nothing — exactly as `Export` carries its node and `SetState` its
    /// key.
    ///
    /// Two refusals stand behind an upload and they are a GATE and a
    /// RESOLUTION, not two gates. This descriptor is the gate: *may this tree
    /// cause an upload to `destination` at all* — policy about the tree, and
    /// denied by every shipped runtime. Whether `destination` is registered is
    /// a fact about the host, answered by `IFuaranUploadSink.Destinations`
    /// with no fallback of any kind. A host that allows this descriptor and
    /// wires no sink still uploads nothing.
    ///
    /// The destination is an author-declared NAME, never a URL, so it is safe
    /// in a diagnostic line — there is nothing here of the reader's.
    | Upload of destination: string
    /// An AGENT-INITIATED operation (Phase 2517) — an instruction resolved
    /// against the tree's derived operable surface (`Fuaran.UI.Operability`,
    /// WIRE_FORMAT §31) is about to dispatch the node's own action.
    /// `affordanceId` is the derived id (`<node>:<kind>`, `<mount>/<node>:<kind>`
    /// under a mount); `value` is the decoded slot value of a `set`, `None` for a
    /// clear, click or navigation.
    ///
    /// It is a descriptor of its own, not the descriptor of the action it
    /// resolves to, because the two are different questions. A reader's own
    /// click on a button is the reader acting; the same click reached from an
    /// instruction is an agent acting on the reader's page. A host that lets its
    /// readers do everything may still refuse agents everything, or allow them
    /// only the affordances a composition lists — which is what carrying the id
    /// makes expressible. Default-deny like every other case: no shipped runtime
    /// allows it.
    ///
    /// It is the first of TWO gates, never the only one: the action the
    /// affordance resolves to is dispatched through the ordinary entry and meets
    /// its own descriptor (`Call`, `Navigate`, `SetState`, …), exactly as a
    /// confirmed dialogue's continuation does. `Operate` is not a way to reach an
    /// effect a host refuses.
    ///
    /// The value is what the instruction supplied, so it can be the reader's own
    /// words (a free-text slot): `describe` withholds it, on the clipboard's
    /// reasoning, and a policy that wants it reads the case.
    | Operate of affordanceId: string * value: string option

[<RequireQualifiedAccess>]
module ActionDescriptor =
    /// Human-readable label for a denied-dispatch diagnostic.
    let describe (descriptor: ActionDescriptor) : string =
        match descriptor with
        | ActionDescriptor.Call endpoint -> sprintf "Call(%s)" endpoint
        // PATH only. This label reaches a `Warn` line AND — through the
        // devtools apply gate — `DenyTelemetry.Reason`, which a host may
        // persist. A route's query string is user data, so the same scrubber
        // the durable action record uses applies here rather than a second
        // spelling of the same intent.
        | ActionDescriptor.Navigate route ->
            sprintf "Navigate(%s)" (Fuaran.UI.Ops.ActionInvocation.ActionInvocation.routePath route)
        | ActionDescriptor.AiTool toolName -> sprintf "AiTool(%s)" toolName
        | ActionDescriptor.Invoke capabilityId -> sprintf "Invoke(%s)" capabilityId
        | ActionDescriptor.ReadFileBody fileId -> sprintf "ReadFileBody(%s)" fileId
        | ActionDescriptor.ApplyTreeOp summary -> sprintf "ApplyTreeOp(%s)" summary
        | ActionDescriptor.Notify channel -> sprintf "Notify(%s)" channel
        | ActionDescriptor.SetState key -> sprintf "SetState(%s)" key
        | ActionDescriptor.WriteToClipboard -> "WriteToClipboard"
        | ActionDescriptor.CommitLocal nodeId -> sprintf "CommitLocal(%s)" nodeId
        | ActionDescriptor.Print -> "Print"
        // The prompt is author-declared text the reader is about to be shown,
        // so it is carried in full — see the case's own doc block for why this
        // differs from the clipboard's withholding.
        | ActionDescriptor.Confirm prompt -> sprintf "Confirm(%s)" prompt
        | ActionDescriptor.Focus nodeId -> sprintf "Focus(%s)" nodeId
        | ActionDescriptor.Export nodeId -> sprintf "Export(%s)" nodeId
        // The destination is an author-declared name (grade B), so it is
        // carried in full; nothing the reader chose — not the file's name, not
        // its size — reaches this line.
        | ActionDescriptor.Upload destination -> sprintf "Upload(%s)" destination
        // The affordance id is derived from author-declared names (grade B); the
        // slot value can be the instruction's own words, so it is withheld.
        | ActionDescriptor.Operate(affordanceId, _) -> sprintf "Operate(%s)" affordanceId

/// The five Action substrates the renderer dispatches to. Consumers
/// implement once at the app shell; the renderer treats it as a black box.
/// `Call`'s callback is `obj -> unit` (not `obj -> 'Msg`) because the
/// renderer pre-wraps the typed `Action.Call(_, onResult: obj -> 'Msg)`
/// closure as `fun raw -> dispatch (onResult raw)` before handing it
/// over — the runtime stays generic over 'Msg.
type IFuaranRuntime =
    /// HTTP / Fable.Remoting call to `endpoint`. Implementation fetches,
    /// decodes, then invokes `onResult` with the decoded payload (as obj —
    /// the captured renderer closure unboxes back to typed `'a` per
    /// `Defect (2)` resolution).
    abstract Call: endpoint: ApiEndpoint * onResult: (obj -> unit) -> unit

    /// Publish to a named notification channel. Consumer apps wire this
    /// to `INotificationChannel.Publish`; standalone hosts route to
    /// `window.postMessage` or similar.
    abstract Notify: channel: string * payload: JVal -> unit

    /// Route navigation. Browser hosts wire to `window.location.hash` or
    /// the consumer's SPA router.
    abstract Navigate: route: string -> unit

    /// Write a Binding.State cell. Consumers wire this to whatever store
    /// the resolver's `BindingSources.State` reads from.
    abstract SetState: key: string * value: JVal -> unit

    /// Invoke a registered AI tool by name. Consumer apps wire this to
    /// the downstream orchestration tier's tool registry; standalone hosts log.
    abstract InvokeAiTool: toolName: string * args: JVal -> unit

    /// Write a literal string to the clipboard. The default browser
    /// impl calls `navigator.clipboard.writeText`; the diagnostic runtime
    /// emits a warning. Hosts that need to override (electron `clipboard` IPC,
    /// server-side log capture, test mocks) implement this member without
    /// touching call sites.
    abstract WriteToClipboard: text: string -> unit

    /// Read the body of a user-selected file (Phase 136). `file` is the
    /// opaque `FileRef` the renderer assigned when the `<input type=file>`
    /// change event fired (its `Handle` carries the boxed browser `File` on
    /// browser hosts); `encoding` picks the byte→string projection; `onRead`
    /// receives the read body. The default browser impl reads via
    /// `FileReader` and invokes `onRead` from the load callback (the read is
    /// async at the host level, but the typed dispatch surface stays
    /// callback-shaped — same posture as `Call`). The diagnostic runtime
    /// emits a warning and never calls back. Hosts that need to override
    /// (electron file IPC, server-side capture, test mocks) implement this
    /// member without touching call sites.
    ///
    /// Per established precedent, `IFuaranRuntime` gaining a new abstract
    /// member is a pre-1.0 minor add — direct implementers add the member
    /// alongside their existing members. See `STABILITY.md`.
    abstract ReadFileBody: file: FileRef * encoding: FileReadEncoding * onRead: (string -> unit) -> unit

    /// Diagnostic channel for renderer-emitted warnings (e.g. unwired-action
    /// fallbacks before a runtime is supplied, binding-resolution failures
    /// the caller's `OnError` slot did not catch). A platform adapter
    /// hooks this to the orchestration tier's diagnostics surface; standalone
    /// hosts route to `console.warn`.
    abstract Warn: message: string -> unit

    /// Opt-in layout observer. `None` by default; hosts wire
    /// one via a platform adapter's layout-observation wiring (or the
    /// equivalent direct install for standalone hosts). When present, the
    /// renderer's emitted `data-fuaran-node-id` attribute lets the observer
    /// (via its own MutationObserver) self-discover addressable elements
    /// and bind ResizeObserver to each — no per-element ref callback is
    /// required at the renderer layer.
    abstract LayoutObserver: ILayoutObserver option

    /// Optional render hook for `NodeKind.Custom`. The renderer
    /// calls this first before falling back to a labelled placeholder. The
    /// diagnostic runtime returns `None`; hosts that need custom renderers
    /// (consumer apps, the catalog demo, the test suite) consult their
    /// own registry. Implementations are responsible for whatever
    /// safety / sandboxing they want — the renderer trusts the returned
    /// `RenderedElement` verbatim.
    abstract TryRenderCustom:
        moduleId: string * componentId: string * props: Map<string, JVal> -> RenderedElement option

    /// Parallel accessor exposing the registered
    /// renderer fn AND its optional `ContentHash` so the renderer can
    /// perform hash verification BEFORE dispatch. Returns `None` when no
    /// renderer is registered for `(moduleId, componentId)`; returns
    /// `Some (fn, None)` for renderers registered without a hash
    /// (no-hash shape); returns `Some (fn, Some hash)` for hash-aware
    /// registrations.
    ///
    /// Hosts that don't participate in bounded-escape verification can
    /// return `None` here and continue to serve renderers via
    /// `TryRenderCustom`; the renderer falls through transparently.
    /// Per established precedent, IFuaranRuntime gaining a new
    /// abstract member is a pre-1.0 minor add — direct implementers
    /// add the member alongside their `TryRenderCustom`.
    abstract TryGetCustomRenderer:
        moduleId: string * componentId: string -> ((Map<string, JVal> -> RenderedElement) * ContentHash option) option

    /// **Scope-constrained custom-renderer lookup (Phase 783) — the members the
    /// renderer's `Custom` arm actually calls.**
    ///
    /// `scope` is the render scope the current tree is running under
    /// (`RenderContext.Policy.Scope`): `None` for a plain `render`, `Some scopeId`
    /// inside a mounted guest or under `renderWithSourcesInScope`. An
    /// implementation MUST NOT fall back to another scope — a fallback makes the
    /// scoping advisory, which is indistinguishable from not having it.
    ///
    /// **Why these exist rather than a parameter change.** The registry was one
    /// process-wide dictionary keyed on `(moduleId, componentId)` taken straight
    /// off the wire, so any decoded tree could invoke any renderer registered
    /// anywhere in the process: a renderer registered for a privileged admin
    /// surface was reachable from a tree rendered on a public one. Adding members
    /// rather than retyping the existing ones follows this interface's own
    /// pre-1.0 minor-add precedent — but note the FAIL-CLOSED consequence, which
    /// is deliberate: a host that implements `IFuaranRuntime` by hand and returns
    /// `None` here loses custom rendering until it implements them. Unregistered
    /// must mean unreachable, and "unimplemented" is a kind of unregistered.
    abstract TryRenderCustomInScope:
        scope: string option * moduleId: string * componentId: string * props: Map<string, JVal> ->
            RenderedElement option

    /// Scope-constrained twin of `TryGetCustomRenderer` (Phase 783). Same
    /// no-fallback contract as `TryRenderCustomInScope`.
    abstract TryGetCustomRendererInScope:
        scope: string option * moduleId: string * componentId: string ->
            ((Map<string, JVal> -> RenderedElement) * ContentHash option) option

    /// Deny-by-default seam at the renderer dispatch boundary (Phase 119,
    /// inverted by Phase 782). `runAction` consults this BEFORE invoking the
    /// host effect for EVERY wire-survivable action. Return `false` to deny —
    /// the renderer emits a diagnostic via `Warn` and skips the host effect.
    ///
    /// **The shipped runtimes DENY by default** (Phase 782). Before that they
    /// all returned `true`, which made the gate an opt-in seam a host had to
    /// remember to override — the inverse of the posture the language claims,
    /// and a claim is not worth much when the shipped default contradicts it.
    /// A host that genuinely wants the permissive posture asks for it BY NAME:
    /// `Runtime.permissive` / `PermissiveRuntime` / `MutableRuntime.Permissive()`
    /// / `BrowserRuntime.createPermissive()` / `DriverServices.createPermissive`.
    /// One grep for `permissive` finds every place the old behaviour is back.
    ///
    /// Per established precedent, `IFuaranRuntime` gaining a new abstract
    /// member is a pre-1.0 minor add — direct implementers add the member
    /// alongside their existing members. A direct implementer that returns
    /// `true` unconditionally has, since Phase 782, written a permissive host;
    /// that is allowed, and it is now visible in its own source rather than
    /// inherited silently. See `STABILITY.md`.
    abstract CanDispatch: action: ActionDescriptor -> bool

    /// Guest-loader seam for `NodeKind.Mount` (Phase 266, §4o). The renderer's
    /// `Mount` arm calls this with the mount's guest scope id; a host that wants
    /// live guest composition returns the guest's `Node<obj>` tree (the
    /// orchestration tier plugs its `IFuaranGuestLoader` here). The diagnostic /
    /// standalone runtimes return `None`, so the `Mount` arm falls back to the
    /// declared empty state (the Phase 265 placeholder) — a `Mount` in a tree
    /// rendered by an unwired host is inert, never a throw. When `Some guest`,
    /// the renderer renders it under the guest scope (`StateStore.forScope`) with
    /// dispatch bridged through the mount's `OnBubble` channel.
    ///
    /// Per established precedent, `IFuaranRuntime` gaining a new abstract member
    /// is a pre-1.0 minor add — direct implementers add `member _.TryLoadGuest _
    /// = None` alongside their existing members. See `STABILITY.md`.
    abstract TryLoadGuest: scopeId: string -> Node<obj> option


/// Default runtime — every method logs an `eprintfn` and otherwise no-ops.
/// Suitable for the test runner (.NET-side, no browser substrate) and for
/// the bootstrap pre-runtime-wiring phase of any consumer. Same diagnostic
/// shape session 3a's `runAction` emitted, just promoted into the runtime
/// seam.
type DiagnosticRuntime() =
    interface IFuaranRuntime with
        member _.Call(ApiEndpoint endpoint, _) =
            eprintfn
                "[Fuaran] Action.Call(%s) reached the runtime with no HTTP substrate wired (consumer must supply an IFuaranRuntime)."
                endpoint

        member _.Notify(channel, _) =
            eprintfn "[Fuaran] Action.Notify(%s) reached the runtime with no notification substrate wired." channel

        member _.Navigate(route) =
            // Path only: this is the DEFAULT runtime an unconfigured host gets,
            // so its stderr is the likeliest place a query string is captured
            // by something that outlives the session.
            eprintfn
                "[Fuaran] Action.Navigate(%s) reached the runtime with no router substrate wired."
                (Fuaran.UI.Ops.ActionInvocation.ActionInvocation.routePath route)

        member _.SetState(key, _) =
            eprintfn "[Fuaran] Action.SetState(%s) reached the runtime with no state-store substrate wired." key

        member _.InvokeAiTool(toolName, _) =
            eprintfn "[Fuaran] Action.AiTool(%s) reached the runtime with no AI-tool registry wired." toolName

        member _.WriteToClipboard(_) =
            eprintfn
                "[Fuaran] Action.WriteToClipboard reached the runtime with no clipboard substrate wired (browser hosts use BrowserRuntime; non-browser hosts override this member)."

        member _.ReadFileBody(file, _, _) =
            eprintfn
                "[Fuaran] Action.ReadFileBody(%s) reached the runtime with no file-read substrate wired (browser hosts use BrowserRuntime; non-browser hosts override this member). onRead will not fire."
                file.Id

        member _.Warn(message) = eprintfn "[Fuaran] %s" message

        member _.LayoutObserver = None

        member _.TryRenderCustom(_, _, _) = None

        // The diagnostic runtime has no registry, so it never
        // has a hash to expose. Hosts that want bounded-escape participation
        // use `MutableRuntime` / `BrowserRuntime` (both override this).
        member _.TryGetCustomRenderer(_, _) = None

        // No registry, so no scope has anything registered either.
        member _.TryRenderCustomInScope(_, _, _, _) = None
        member _.TryGetCustomRendererInScope(_, _, _) = None

        // DENY-by-default (Phase 782). The previous "the renderer is not the
        // trust boundary — the host gate is" rationale was self-defeating: this
        // IS the runtime an unconfigured host gets, so "the host gate" was, for
        // an unconfigured host, exactly this line returning `true`. A security
        // default has to fail closed; the opt-out is `Runtime.permissive`.
        member _.CanDispatch(_) = false

        // No guest loader in the diagnostic runtime — a Mount renders its
        // declared empty state (Phase 266). Hosts that compose guests plug an
        // orchestration-tier IFuaranGuestLoader through their own runtime.
        member _.TryLoadGuest(_) = None

/// Shared instance of the diagnostic runtime — the renderer falls back to
/// this when the caller does not supply one.
let diagnostic: IFuaranRuntime = DiagnosticRuntime() :> IFuaranRuntime

/// **The named opt-in back to the pre-0.14.0 allow-everything dispatch posture**
/// (Phase 782). Identical to [[DiagnosticRuntime]] in every respect except that
/// `CanDispatch` allows every descriptor.
///
/// This type exists so that re-enabling the permissive posture is a deliberate,
/// greppable act. A host that upgrades and finds its actions refused has exactly
/// two honest choices: implement a real allow-list, or name this type. What it
/// cannot do any more is inherit permissiveness without saying so — which is
/// what every host did before Phase 782, mostly without knowing.
///
/// Prefer a real policy. This is the migration ramp, not the destination.
type PermissiveRuntime() =
    interface IFuaranRuntime with
        member _.Call(endpoint, onResult) = diagnostic.Call(endpoint, onResult)
        member _.Notify(channel, payload) = diagnostic.Notify(channel, payload)
        member _.Navigate(route) = diagnostic.Navigate(route)
        member _.SetState(key, value) = diagnostic.SetState(key, value)
        member _.InvokeAiTool(toolName, args) = diagnostic.InvokeAiTool(toolName, args)
        member _.WriteToClipboard(text) = diagnostic.WriteToClipboard(text)

        member _.ReadFileBody(file, encoding, onRead) =
            diagnostic.ReadFileBody(file, encoding, onRead)

        member _.Warn(message) = diagnostic.Warn(message)
        member _.LayoutObserver = diagnostic.LayoutObserver
        member _.TryRenderCustom(_, _, _) = None
        member _.TryGetCustomRenderer(_, _) = None
        member _.TryRenderCustomInScope(_, _, _, _) = None
        member _.TryGetCustomRendererInScope(_, _, _) = None
        member _.CanDispatch(_) = true
        member _.TryLoadGuest(_) = None

/// Shared instance of the permissive runtime — the one-line migration for a
/// host that relied on the pre-0.14.0 allow-everything default.
let permissive: IFuaranRuntime = PermissiveRuntime() :> IFuaranRuntime

/// The runtime a `NodeKind.Mount` guest receives when the host has installed NO
/// `GuestSeam` (Phase 783). Refuses every capability and records each refusal
/// through the host's own `Warn` channel, so an unwired mount is observable
/// rather than mysteriously inert.
///
/// **Why this type exists.** Until Phase 783 the `Mount` arm's no-seam branch
/// handed the guest `ctx.Runtime` — the HOST's runtime — unwrapped. A guest is by
/// definition foreign content, and `MountSpec.Capabilities` is documented as "a
/// request, not a grant", so the default grant was the complete opposite of the
/// declared posture: a host that had installed nothing gave a mounted guest
/// everything the host itself could do. Unregistered must mean unprivileged.
///
/// A host that wants a mounted guest to reach anything installs a `GuestSeam`
/// and returns a runtime of its choosing from `WrapRuntime` — which is exactly
/// the deliberate, visible act the seam was built for.
type UnprivilegedGuestRuntime(host: IFuaranRuntime, scopeId: string) =
    let refuse (what: string) =
        host.Warn(
            sprintf
                "[Fuaran] mount guest '%s' attempted %s with no GuestSeam installed — refused. Install a GuestSeam (Render.installGuestSeam) to grant a mounted guest any capability."
                scopeId
                what
        )

    interface IFuaranRuntime with
        member _.Call(ApiEndpoint endpoint, _) = refuse (sprintf "Call(%s)" endpoint)
        member _.Notify(channel, _) = refuse (sprintf "Notify(%s)" channel)

        member _.Navigate(route) =
            refuse (sprintf "Navigate(%s)" (Fuaran.UI.Ops.ActionInvocation.ActionInvocation.routePath route))

        member _.SetState(key, _) = refuse (sprintf "SetState(%s)" key)
        member _.InvokeAiTool(toolName, _) = refuse (sprintf "AiTool(%s)" toolName)
        member _.WriteToClipboard(_) = refuse "WriteToClipboard"

        member _.ReadFileBody(file, _, _) =
            refuse (sprintf "ReadFileBody(%s)" file.Id)

        // Diagnostics still reach the host — refusing to say anything would make
        // an unwired mount silently inert, which is how this defect survived.
        member _.Warn(message) = host.Warn message

        // Observing the host's layout is itself a capability.
        member _.LayoutObserver = None

        // No custom renderers, in any scope: reaching one is exactly the
        // confused-deputy shape the scoping closes.
        member _.TryRenderCustom(_, _, _) = None
        member _.TryGetCustomRenderer(_, _) = None
        member _.TryRenderCustomInScope(_, _, _, _) = None
        member _.TryGetCustomRendererInScope(_, _, _) = None

        member _.CanDispatch(_) = false

        // No nested guest loading — a guest cannot mount its own guests to climb
        // back out through a differently-wired branch.
        member _.TryLoadGuest(_) = None

/// Diagnostic-shaped runtime that ALSO holds a
/// `CustomRendererRegistry` so callers can register `NodeKind.Custom`
/// renderers without standing up the full `BrowserRuntime`. Intended
/// surface: the test suite (.NET-side, no `Browser.*` types) and any
/// .NET-side host that wants Custom dispatch without the browser
/// substrate. Browser hosts use [[BrowserRuntime]] directly — same
/// registration surface, browser-shaped action substrates.
///
/// All non-Custom members delegate to [[diagnostic]] verbatim so the
/// substrate-warning shape is unchanged.
type MutableRuntime(allowAll: bool) =
    let registry = CustomRendererRegistry()

    /// Default construction is DENY-by-default (Phase 782), matching every
    /// other shipped runtime.
    new() = MutableRuntime(false)

    /// The named permissive opt-in (Phase 782) — a `MutableRuntime` whose
    /// `CanDispatch` allows every descriptor. Same rationale as
    /// [[PermissiveRuntime]]: the old behaviour stays available, but only to a
    /// caller who asks for it by name.
    static member Permissive() = MutableRuntime(true)

    /// Register a renderer for `NodeKind.Custom(moduleId, componentId, props,
    /// ...)`. The renderer's Custom arm calls the registered function with
    /// the node's prop bag and uses the returned element verbatim.
    /// the optional `contentHash` argument is the registered renderer's
    /// source hash; the renderer's pre-dispatch verification compares it
    /// against any hash the tree declares.
    member _.RegisterCustomRenderer
        (
            moduleId: string,
            componentId: string,
            renderFn: Map<string, JVal> -> RenderedElement,
            ?contentHash: ContentHash
        ) : unit =
        match contentHash with
        | Some h -> registry.Register(moduleId, componentId, renderFn, h)
        | None -> registry.Register(moduleId, componentId, renderFn)

    /// Direct registry access — exposed so tests can assert registration
    /// state without going through `TryRenderCustom`.
    member _.Registry: CustomRendererRegistry = registry

    interface IFuaranRuntime with
        member _.Call(endpoint, onResult) = diagnostic.Call(endpoint, onResult)
        member _.Notify(channel, payload) = diagnostic.Notify(channel, payload)
        member _.Navigate(route) = diagnostic.Navigate(route)
        member _.SetState(key, value) = diagnostic.SetState(key, value)
        member _.InvokeAiTool(toolName, args) = diagnostic.InvokeAiTool(toolName, args)
        member _.WriteToClipboard(text) = diagnostic.WriteToClipboard(text)

        member _.ReadFileBody(file, encoding, onRead) =
            diagnostic.ReadFileBody(file, encoding, onRead)

        member _.Warn(message) = diagnostic.Warn(message)
        member _.LayoutObserver = diagnostic.LayoutObserver

        member _.TryRenderCustom(moduleId, componentId, props) =
            registry.TryRender(moduleId, componentId, props)

        member _.TryGetCustomRenderer(moduleId, componentId) = registry.TryGet(moduleId, componentId)

        member _.TryRenderCustomInScope(scope, moduleId, componentId, props) =
            registry.TryRenderInScope(scope, moduleId, componentId, props)

        member _.TryGetCustomRendererInScope(scope, moduleId, componentId) =
            registry.TryGetInScope(scope, moduleId, componentId)

        member _.CanDispatch(action) =
            if allowAll then
                permissive.CanDispatch(action)
            else
                diagnostic.CanDispatch(action)

        member _.TryLoadGuest(scopeId) = diagnostic.TryLoadGuest(scopeId)
