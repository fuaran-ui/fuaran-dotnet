module Fuaran.UI.ServerDriven.Driver

open Fuaran.Core
open Fuaran.ClientEffects
open Fuaran.UI.Types
open Fuaran.UI.Ops.Types
open Fuaran.UI.Ops.ActionInvocation
open Fuaran.UI.OpStream.Replay
open Fuaran.UI.ServerDriven.Validation

// ============================================================================
//  The per-connection driver (Phase 152, Track C).
//
//  Holds one connection's `(Model, update, view)` + the current rendered tree
//  and runs the *server-side* Elmish loop: an inbound `LiveEvent` is validated
//  (G1, `Validation.validate`), its resolved `Action` interpreted, `update` run,
//  the tree re-rendered, diffed (`TreeOpDiff.diff`), and lowered
//  (`Lowering.lowerScript`) to the `DomPatch` list the shim applies — plus the
//  `ClientEffect` list for the inherently-browser arms.
//
//  ── The server-closure win ────────────────────────────────────────────────
//  Because the closures stay on the server, this loop natively executes the
//  *full* `Action` / `Binding` space — `Action.Dispatch` feeds `update`
//  directly, and the computational arms (`Call` / `SetState` / `Notify` /
//  `AiTool` / `CommitLocal`) run server-side via the injected
//  `InterpretHostEffect` (which may return a follow-up `'Msg` to fold, e.g.
//  `Call`'s `onResult`). No Fable compile of the closure, no bounded-action TS
//  interpreter — the driver just *invokes the closure*.
//
//  ── The server-executable / client-only split ─────────────────────────────
//  The *inherently browser* arms have no server form: `Navigate`,
//  `WriteToClipboard`, `ReadFileBody` lower to a `ClientEffect` (Track B) the
//  shim performs. `ReadFileBody`'s body round-trips back as a `file-read`
//  `LiveEvent` (the continuation is re-resolved on that inbound event — its
//  wiring is the host's, since the blob is browser-held).
//
//  ── Injection posture (the six portability rules) ─────────────────────────
//  Every host-coupled seam is injected via `DriverServices`, so this core takes
//  NO renderer / transport / op-stream-sink dependency: `RenderFragment` (HTML
//  is host-owned, wired to `Render.render`), `CanDispatch` (the G1 gate (d),
//  mapping to the renderer `ActionDescriptor`), `InterpretHostEffect` (the
//  computational arms), and `OnApply` (FGP 5 — applied ops to the journal /
//  telemetry sink; the host wires the `OpRecord` hash-chain).
//
//  A rejected event (G1 failure) mutates NO state — it returns the unchanged
//  session + `Rejected = Some reason` (the transport turns that into a
//  structured error frame + an audit event; default-deny by shape).
// ============================================================================

/// The host-coupled seams the driver delegates to. Injected so the core stays
/// renderer- / transport- / sink-free.
type DriverServices<'Msg> =
    {
        /// G1 check (d): the dispatch policy gate (host maps `Action` →
        /// renderer `ActionDescriptor` → `IFuaranRuntime.CanDispatch`).
        CanDispatch: Action<'Msg> -> bool
        /// Render a node's HTML fragment (host wires `Render.render`).
        RenderFragment: Node<'Msg> -> string
        /// Run a computational host-coupled arm (`Call` / `SetState` / `Notify`
        /// / `AiTool` / `CommitLocal`); may return a follow-up `'Msg` to fold.
        InterpretHostEffect: Action<'Msg> -> 'Msg option
        /// Phase 820 — submit-payload semantics. An `Action.Call` reached from
        /// a Form's `OnSubmit` (directly or `Chain`-nested) carries the form's
        /// harvested field values as its invocation body,
        /// `{"fields": {<id>: <value>, …}}` (`SubmitPayload.callBody`).
        /// `Action.Call` has no payload slot on the wire — the shape is
        /// unchanged, `into` unchanged — so the body rides THIS seam: when
        /// wired (`Some`), the driver routes an `OnSubmit` `Call` here with the
        /// body instead of `InterpretHostEffect`; when `None` (the `create`
        /// default), the `OnSubmit` `Call` falls back to `InterpretHostEffect`
        /// exactly as before Phase 820. (A `Notify` needs no seam: its payload
        /// slot exists on the action, so the form-flush path merges the fields
        /// into it before the action reaches `InterpretHostEffect`.)
        InterpretSubmitCall: (Action<'Msg> -> JVal -> 'Msg option) option
        /// FGP 5 — the ops applied this step, for the journal / telemetry sink.
        OnApply: TreeOp<'Msg> list -> unit
        /// Phase 212 — the ALWAYS-ON G1 reject sink. `LiveConnection.Handle`
        /// emits every rejected step through it, independent of the
        /// interaction-telemetry opt-in, so a forged-node / dispatch-denied
        /// event leaves an audit trail by default. The host wires it to its
        /// logger (via `RejectReason.describe` for the log-safe text); the
        /// AspNetCore backend composes a default logging sink onto it at
        /// stream-open. Defaults to no-op in `create` (the transport-free core
        /// has nowhere to log).
        OnReject: RejectReason -> unit
        /// Phase 889 — the USER-ACTION record seam. `None` (the `create`
        /// default) records nothing, so an unconfigured host keeps no
        /// user-action log at all.
        ///
        /// Separate from `OnApply`, and the difference is the whole phase:
        /// `OnApply` carries the `TreeOp`s the re-render PRODUCED — what the
        /// authoring channel did — while this carries the gesture that caused
        /// them. Phase 866 settled that a user action is never a `TreeOp`, so
        /// the two cannot share a record or a sink.
        ActionRecording: ActionRecordingServices option
        /// Phase 1026 — the destination policy the driver checks every
        /// tree-declared route against, the driver-path twin of
        /// `RenderContext.Policy.Egress`. Defaults to
        /// `Sanitize.denyNonLocalEgress` in `create`; `createPermissive` opens
        /// it alongside the dispatch gate, on the reasoning its own doc gives —
        /// a constructor named for opting out of one default should not leave a
        /// host quietly holding another.
        ///
        /// This seam matters more than the renderer's, not less: the driver
        /// ships a `ClientEffect.Navigate` that the client shim hands straight
        /// to whatever router the host wired, so an undeclared destination here
        /// is a navigation that HAPPENS rather than a link someone might click.
        EgressPolicy: Fuaran.UI.Renderer.Sanitize.EgressPolicy
        /// Phase 1126 — resolve a `TextSource` to the string it stands for, at
        /// the moment an action is dispatched. `Action.WriteToClipboard`'s
        /// payload is a `TextSource` since that release, and the client shim
        /// that performs the write holds no binding resolver — so a bound
        /// payload has to become text on THIS side of the wire or not at all.
        ///
        /// A seam and not a computation, for the reason `RenderFragment` is one:
        /// this tier deliberately holds no `BindingSources`, and the host that
        /// wires `RenderFragment` is holding exactly the context that answers
        /// this question. Wiring both from the same render context is what makes
        /// the copied text agree with the text on screen.
        ///
        /// The `create` default resolves against EMPTY sources — the identical
        /// dispatch a renderer performs for an unconfigured host, so a literal
        /// payload (every payload written before 1126) resolves to itself, a
        /// bound one to the empty string, and a missing translation to the loud
        /// `[i18n:<key>]` sentinel. Not a refusal: a driver resolving text
        /// differently from the renderer beside it would be the surprise.
        ResolveText: TextSource -> string
        /// Phase 2523 - re-resolve query-bound sources when an admitted action
        /// changes a request parameter. `None` (the `create` default) re-asks
        /// nothing, which is the behaviour before the phase.
        ReResolution: SourceReResolution<'Msg> option
        /// Phase 2558 - async twin of `ReResolution`: re-resolve query-bound
        /// sources asynchronously through `SourceResolverAsync` under the
        /// language tier's newest-wins rule when stepped via `stepAsync` or
        /// `resolveEventAsync`. `None` (the `create` default) re-asks nothing.
        ReResolutionAsync: SourceReResolutionAsync<'Msg> option
    }

/// Phase 2523 - the seam through which the driver re-reads the sources that
/// depend on a changed request parameter. The driver holds no `BindingSources`
/// (its host does), so the host supplies the current record, its resolver, and
/// the message that folds the outcomes into its model.
and SourceReResolution<'Msg> =
    {
        /// The host's current sources. Its `ParameterDependents` says which
        /// sources a parameter touches.
        Sources: unit -> Fuaran.UI.BindingSources
        /// The host's resolver for one source.
        Resolve: Fuaran.UI.SourceResolver
        /// Fold the outcomes into the host model (`BindingSources.applyOutcomes`
        /// over the record `Sources` returns). Run before the view, so the
        /// re-render reads the fresh values or the named refusals.
        Accept: Fuaran.UI.SourceOutcome list -> 'Msg option
    }

/// Phase 2558 - the async twin of `SourceReResolution`: the host supplies an
/// async resolver (`SourceResolverAsync`), and the driver orders concurrent
/// askings under `Fuaran.UI.BindingSources`'s newest-wins rule so a stale
/// answer is discarded and never folded into the host model.
and SourceReResolutionAsync<'Msg> =
    {
        /// The host's current sources. Its `ParameterDependents` says which
        /// sources a parameter touches.
        Sources: unit -> Fuaran.UI.BindingSources
        /// The host's async resolver for one source.
        Resolve: Fuaran.UI.SourceResolverAsync
        /// Fold the admitted outcomes into the host model
        /// (`BindingSources.applyOutcomes`). Only outcomes that pass the
        /// newest-wins rule reach `Accept`.
        Accept: Fuaran.UI.SourceOutcome list -> 'Msg option
    }

/// The Phase 889 user-action recording seam, as one optional field on
/// `DriverServices` rather than two.
and ActionRecordingServices =
    {
        /// Where records land. Carries its own `CaptureMode`, so opting into
        /// payload values is a second host act, separate from wiring a sink.
        Sink: IActionInvocationSink
        /// The host's opaque correlation context (Phase 330), read PER STEP and
        /// never captured.
        ///
        /// A THUNK, not a value, and that is load-bearing: `DriverServices` is
        /// built once per connection while the interaction id changes every turn,
        /// so a captured map would stamp the first interaction's id onto every
        /// later step — a correlation worse than none, because it looks right.
        /// This is the same defect 330 fixed on the client host's options bag.
        ///
        /// **Deliberately NOT a field on `LiveEvent`.** That is the untrusted
        /// inbound wire type, so an id arriving there would be client-CHOSEN
        /// data, not host provenance. `ConnId` is likewise not a substitute: it
        /// identifies a connection, not an interaction.
        CorrelationContext: unit -> Map<string, string>
    }

module DriverServices =
    /// Default services — **DENY all dispatch** (Phase 782), no host-effects, no
    /// op sink, no reject sink (the AspNetCore backend layers its default
    /// logging sink). `renderFragment` MUST be supplied (HTML production is
    /// host-owned).
    ///
    /// The gate default was `true` until Phase 782, which meant an unconfigured
    /// server-driven host validated every inbound `LiveEvent` against a policy
    /// that permitted everything. `createPermissive` is the named opt-in back to
    /// that; a real host supplies `{ create render with CanDispatch = … }`.
    let create (renderFragment: Node<'Msg> -> string) : DriverServices<'Msg> =
        { CanDispatch = fun _ -> false
          RenderFragment = renderFragment
          InterpretHostEffect = fun _ -> None
          InterpretSubmitCall = None
          OnApply = ignore
          OnReject = ignore
          ActionRecording = None
          EgressPolicy = Fuaran.UI.Renderer.Sanitize.denyNonLocalEgress
          ResolveText = Fuaran.UI.Renderer.BindingResolver.resolveTextSource Fuaran.UI.Renderer.BindingResolver.empty
          ReResolution = None
          ReResolutionAsync = None }

    /// **The named opt-in back to the pre-0.14.0 allow-everything gate**
    /// (Phase 782), and — since Phase 1026 — to unrestricted egress with it.
    /// Identical to `create` except that `CanDispatch` permits every action and
    /// `EgressPolicy` permits every destination.
    ///
    /// Opening both is deliberate. A host reaching for a constructor whose name
    /// says "permissive" is declaring that it trusts the trees it drives;
    /// leaving the destination policy closed underneath that would produce a
    /// host that believes it has opted out and has not, and the failure would
    /// surface as a route mysteriously not firing rather than as a policy
    /// decision anyone made. A host that wants one and not the other says so:
    /// `{ createPermissive render with EgressPolicy = Sanitize.denyNonLocalEgress }`.
    let createPermissive (renderFragment: Node<'Msg> -> string) : DriverServices<'Msg> =
        { create renderFragment with
            CanDispatch = fun _ -> true
            EgressPolicy = Fuaran.UI.Renderer.Sanitize.permissiveEgress }

/// One connection's live state: the server-held model + the Elmish loop + the
/// current rendered tree (the diff baseline) + the injected services.
type LiveSession<'Model, 'Msg> =
    { Model: 'Model
      Tree: Node<'Msg>
      Update: 'Msg -> 'Model -> 'Model
      View: 'Model -> Node<'Msg>
      Services: DriverServices<'Msg> }

/// The outcome of stepping a session with one inbound event. `Rejected` is
/// `Some` exactly when G1 rejected the event (and then `Patches`/`Effects` are
/// empty and the session is unchanged).
type StepOutput =
    { Patches: DomPatch list
      Effects: ClientEffect list
      Rejected: RejectReason option }

/// Phase 3118 — what an admitted event resolves to: the messages to fold through
/// `update`, in order, and the client effects its action carries. `resolveEvent`
/// returns it; `step` folds it.
type EventResolution<'Msg> =
    { Messages: 'Msg list
      Effects: ClientEffect list }

/// Build a session from the Elmish triple + services. The initial tree is
/// `view model`.
let init
    (services: DriverServices<'Msg>)
    (update: 'Msg -> 'Model -> 'Model)
    (view: 'Model -> Node<'Msg>)
    (model: 'Model)
    : LiveSession<'Model, 'Msg> =
    { Model = model
      Tree = view model
      Update = update
      View = view
      Services = services }

#if !FABLE_COMPILER
// ─── Phase 2170 — an update that returns awaited effects ────────────────────
//
// `Update` stays `'Msg -> 'Model -> 'Model`: the synchronous form is the session
// record's contract and every existing host constructs it. An update that needs
// asynchronous work (an async store read or write) is written in the
// effect-returning shape below and adapted onto that contract by
// `initWithEffects`: the model change is applied synchronously as before, and
// the effects are collected into an `EffectOutbox` the connection drains AFTER
// the step and awaits OFF the session loop (`LiveConnection.EnableEffects`).
//
// .NET-only, deliberately: the awaiting relies on thread-pool concurrency and a
// monitor serialising the connection, neither of which means anything on a
// single-threaded JavaScript host, and this driver is server-side by design (the
// Fable-compiled surface of this package is its wire vocabulary).

/// An update that may return effects to await. Each effect runs after the step
/// that returned it, in list order and after every effect returned by an earlier
/// step; a `Some msg` result is folded back through the session as a step of its
/// own, whose patches are pushed like any other frame.
type EffectfulUpdate<'Model, 'Msg> = 'Msg -> 'Model -> 'Model * Async<'Msg option> list

/// The effects an effectful session's update has returned and the connection
/// has not yet taken. Filled by the update `initWithEffects` builds; drained by
/// `LiveConnection` once its effect runner is enabled.
[<Sealed>]
type EffectOutbox<'Msg>() =
    let pending = ResizeArray<Async<'Msg option>>()
    let gate = obj ()

    member internal _.Add(effects: Async<'Msg option> list) =
        if not (List.isEmpty effects) then
            lock gate (fun () -> pending.AddRange effects)

    /// Take every pending effect, oldest first, leaving the outbox empty.
    member internal _.Take() : Async<'Msg option> list =
        lock gate (fun () ->
            let taken = List.ofSeq pending
            pending.Clear()
            taken)

    /// Drop every pending effect: the step that returned them did not happen
    /// (its update threw), so its effects must not run either.
    member internal _.Discard() = lock gate pending.Clear

    /// How many effects are waiting to be taken.
    member _.Pending: int = lock gate (fun () -> pending.Count)

/// `init` for an effect-returning update: the session's synchronous `Update`
/// applies the model change and posts the returned effects to the outbox, which
/// is handed back beside the session for `LiveConnection.EnableEffects`.
let initWithEffects
    (services: DriverServices<'Msg>)
    (update: EffectfulUpdate<'Model, 'Msg>)
    (view: 'Model -> Node<'Msg>)
    (model: 'Model)
    : LiveSession<'Model, 'Msg> * EffectOutbox<'Msg> =
    let outbox = EffectOutbox<'Msg>()

    let syncUpdate msg m =
        let next, effects = update msg m
        outbox.Add effects
        next

    init services syncUpdate view model, outbox

/// Start `work` and await it without holding the caller past `aborted`: `None`
/// when `aborted` fires before it answers. Awaiting blocks no thread, and work
/// that never answers holds only the caller waiting for it, and only until
/// `aborted`. Work that throws faults the returned task. The one body behind
/// `AsyncSessionFactory.start` and, since Phase 3119, the host-supplied
/// connection factory (`LiveHostConnection.start`).
let internal startUnlessAborted
    (aborted: System.Threading.CancellationToken)
    (work: unit -> Async<'T>)
    : System.Threading.Tasks.Task<'T option> =
    task {
        let made = Async.StartAsTask(work (), cancellationToken = aborted)

        let! winner =
            System.Threading.Tasks.Task.WhenAny(
                made :> System.Threading.Tasks.Task,
                System.Threading.Tasks.Task.Delay(System.Threading.Timeout.Infinite, aborted)
            )

        if obj.ReferenceEquals(winner, made) then
            let! answer = made
            return Some answer
        else
            return None
    }

/// Phase 2170 — a session factory that awaits: the async overload of the
/// transports' synchronous `MakeSession`. It answers the session, and the
/// `EffectOutbox` when the session was built by `initWithEffects` (`None` for a
/// session whose update returns no effects), so the transport that opens the
/// connection can run its effects bound to the connection's lifetime.
type AsyncSessionFactory<'Model, 'Msg> = unit -> Async<LiveSession<'Model, 'Msg> * EffectOutbox<'Msg> option>

module AsyncSessionFactory =
    /// Start the factory and await it without holding the caller past `aborted`:
    /// `None` when `aborted` fires before the factory answers. Awaiting blocks no
    /// thread, and a factory that never answers holds only the connection that
    /// is waiting for it, and only until that connection's lifetime ends. A
    /// factory that throws faults the returned task.
    let start
        (aborted: System.Threading.CancellationToken)
        (factory: AsyncSessionFactory<'Model, 'Msg>)
        : System.Threading.Tasks.Task<(LiveSession<'Model, 'Msg> * EffectOutbox<'Msg> option) option> =
        startUnlessAborted aborted factory
#endif

// Phase 1152 — `Action.Dispatch` is marked in-process-only by the IDL
// annotation, which renders as `[<Obsolete(…, false)>]`: FS0044 at every
// mention, and an error here under `TreatWarningsAsErrors`. Scoped off for the
// one declaration below and reopened after it. `interpret` is the SERVER-SIDE
// in-process host: the tree it interprets was built in this process and never
// serialised, so `| Action.Dispatch m -> [ m ], []` is the case working exactly
// as declared. What crosses the wire from here is a patch, not the action.
#nowarn "44"

/// Interpret a resolved `Action` into the messages to fold through `update` and
/// the client effects to ship. `nodeId` is the originating event's node (for the
/// node-addressed client effects, `Focus` / `ReadFileBody`). `submitBody` is
/// the Phase 820 submit-payload envelope (`Some` only on a form-submit's
/// `OnSubmit` action — see `applyResolvedActionsWithSubmitBody`), threaded
/// through `Chain` so a nested `Call` still receives it.
let rec private interpret
    (nodeId: string)
    (services: DriverServices<'Msg>)
    (submitBody: JVal option)
    (confirmPath: string)
    (action: Action<'Msg>)
    : 'Msg list * ClientEffect list =
    match action with
    | Action.Dispatch m -> [ m ], []
    // Inherently-browser arms → ClientEffect (no server form).
    // Phase 782 — the route is sanitised BEFORE it is shipped to the shim. The
    // shim performs the navigation with whatever router the host wired, so an
    // unsafe scheme emitted here is a `javascript:`-URL sink on the client. A
    // refused route emits NO effect rather than a neutered one: `about:blank` is
    // a navigation the author did not ask for.
    // Phase 1026 — and the DESTINATION is checked here too, not only the
    // scheme. The floor alone left an unconfigured driver shipping a navigation
    // to any well-formed host a decoded tree named, which is an open redirect
    // the host performs on the tree's say-so.
    // Phase 1536 — the route is a `TextSource`, RESOLVED HERE (through the
    // host's `ResolveText` seam, the same one the clipboard arm below uses)
    // BEFORE it is egress-checked and before it is lowered. The order is the
    // point: checking `/orders/{id}` would consult the policy about a URL
    // nobody navigates to while the string the shim actually receives went
    // unexamined.
    //
    // An UNRESOLVED route lowers to no effect at all. `ResolveText` answers with
    // a string, so "did it resolve" is read from the answer: the empty string is
    // what an absent bound source renders to, and it is not a destination —
    // `location.href = ""` reloads the current document with its query and
    // fragment stripped, a navigation the author never asked for. The refusal
    // is silent here rather than warned because this tier has no `Warn`; the
    // reject sink sees nothing because nothing was rejected — nothing was ever
    // shipped.
    | Action.Navigate(route, target) ->
        let resolved = services.ResolveText route

        if System.String.IsNullOrWhiteSpace resolved then
            [], []
        else
            match
                Fuaran.UI.Renderer.Sanitize.checkDestination
                    services.EgressPolicy
                    Fuaran.UI.Renderer.Sanitize.EgressClass.Route
                    resolved
            with
            | Fuaran.UI.Renderer.Sanitize.EgressVerdict.Allowed safe ->
                [], [ ClientEffect.Navigate(safe, ClientEffectLowering.navigateTarget target) ]
            | _ -> [], []
    // Phase 1126 — the payload is a `TextSource`, and it is RESOLVED HERE,
    // before it is lowered. `ClientEffect.WriteToClipboard` still carries a
    // plain string, deliberately: the shim performs a write, it does not
    // evaluate a tree, and shipping it a declared binding would ask it to hold
    // a resolver, a state store and an i18n catalogue it has no business
    // holding. This is the same division `Navigate` already draws — the server
    // decides what crosses, the shim performs it.
    | Action.WriteToClipboard text -> [], [ ClientEffect.WriteToClipboard(services.ResolveText text) ]
    // Phase 1124 — the paged medium is the CLIENT's, wherever the tree is
    // computed: a server has no printer, no page and no reader to dismiss a
    // dialogue. So this lowers rather than executing, exactly as the clipboard
    // arm above does, and the shim calls `window.print()` on the reader's own
    // machine. No effect is ever suppressed here: unlike `Navigate`, there is no
    // destination to sanitise — there is no payload at all — so the only
    // question is the host policy gate, which has already been asked by
    // `Validation.validate` before this function is reached.
    | Action.Print -> [], [ ClientEffect.Print ]
    // Phase 1537 — the reader is on the client, so the question lowers exactly
    // as the print dialogue above does. What is DIFFERENT, and is the whole
    // design of this arm, is that the CONTINUATIONS DO NOT GO WITH IT. The shim
    // is told what to ask and nothing about what a yes will do; it answers, the
    // answer comes back as the originating event re-delivered, and the server —
    // which holds the tree, the gate and the egress policy — decides what that
    // answer means. Shipping the branches would move the decision to the least
    // trusted party in the system, and a hostile shim could then perform the
    // confirmed action by simply reading its own instruction.
    //
    // The token is the confirm's STRUCTURAL PATH inside the resolved action, so
    // the ask and the answer agree by construction rather than by a server-side
    // pending map with a lifetime, an eviction policy and a memory bound. That
    // is the `PushState` / `popstate` shape: the tree is the state.
    //
    // An UNRESOLVED prompt lowers to no effect at all, on the `Navigate` arm's
    // reasoning above: the empty string is what an absent bound source renders
    // to, and a dialogue with no question is one the reader cannot answer
    // meaningfully — a blank confirm is a yes/no with no subject, which is
    // worse than no dialogue.
    | Action.Confirm(prompt, _, _) ->
        let resolved = services.ResolveText prompt

        if System.String.IsNullOrWhiteSpace resolved then
            [], []
        else
            [], [ ClientEffect.Confirm(resolved, ConfirmPath.token nodeId confirmPath) ]
    // Phase 1537 — the `Action` counterpart of an effect this channel has
    // carried since Phase 152. It addresses a node in the document the shim is
    // already displaying, so there is nothing to resolve and nothing to check:
    // a node id is not a destination.
    | Action.Focus targetNodeId -> [], [ ClientEffect.Focus targetNodeId ]
    | Action.ReadFileBody(_, _, encoding, _) ->
        let enc =
            match encoding with
            | FileReadEncoding.Text -> "Text"
            | FileReadEncoding.Base64 -> "Base64"
            | FileReadEncoding.DataUrl -> "DataUrl"

        [], [ ClientEffect.ReadFileBody(nodeId, enc) ]
    | Action.Chain actions ->
        // Concatenate the interpretations in order. Phase 1537 — each member
        // carries its own POSITION in the confirm path, so a chain raising two
        // dialogues mints two distinguishable tokens.
        actions
        |> List.mapi (fun i a -> i, a)
        |> List.fold
            (fun (ms, es) (i, a) ->
                let m2, e2 =
                    interpret nodeId services submitBody (ConfirmPath.child confirmPath i) a

                ms @ m2, es @ e2)
            ([], [])
    // Phase 820 — a `Call` executing with a submit body (a form-submit's
    // `OnSubmit`, at any Chain depth) routes through the `InterpretSubmitCall`
    // seam when the host wired it, so the harvested field values reach the
    // host's invocation. An unwired host (`None`) falls back to
    // `InterpretHostEffect` — the pre-820 behaviour, no body.
    | Action.Call _ ->
        let msg =
            match submitBody, services.InterpretSubmitCall with
            | Some body, Some submitCall -> submitCall action body
            | _ -> services.InterpretHostEffect action

        (msg |> Option.toList), []
    // Computational host-coupled arms → the injected host interpreter (which
    // may yield a follow-up 'Msg to fold).
    | Action.Notify _
    | Action.SetState _
    | Action.AiTool _
    | Action.CommitLocal _
    // Invoke (Phase 283) — a host-coupled capability dispatch; routes through the injected host
    // interpreter, like AiTool / Call.
    | Action.Invoke _ -> (services.InterpretHostEffect action |> Option.toList), []
    // Phase 2107 — control flow is the bounded program loop's
    // (`Fuaran.UI.Program`), never a second evaluator here. Never reached:
    // `applyResolvedActionsWithSubmitBody` refuses a gesture carrying either
    // arm whole, so a guard cannot fail open by its members running anyway.
    | Action.Choose _
    | Action.Require _ -> [], []

#warnon "44"

/// Phase 2107 — whether `action` reaches a control arm anywhere (the generated
/// fold walks `Chain` members and `Confirm` continuations). Such a gesture is
/// refused whole by this driver: it produces no message and no effect.
let private reachesControlFlow (action: Action<'Msg>) : bool =
    Fuaran.UI.Generated.Action.fold
        (fun found a ->
            found
            || (match a with
                | Action.Choose _
                | Action.Require _ -> true
                | _ -> false))
        false
        action

/// Phase 2523 - the request parameters an action writes: a `SetState` names its
/// key, and a `Chain` carries its members'. `Value` is the literal the action
/// holds, `None` when it derives the value at dispatch (`valueFrom`).
let rec private parameterChangesOf (action: Action<'Msg>) : Fuaran.UI.ParameterChange list =
    match action with
    | Action.SetState(key, value, _) -> [ { Name = key; Value = value } ]
    | Action.Chain actions -> List.collect parameterChangesOf actions
    | _ -> []

/// Phase 2523 - the typed check for a re-resolved source: `QueryBinding.check`
/// over the tree, kept to the defects of the nodes that read the source. Run
/// against the tree the session holds, since the check reads shape and not values.
let private typedCheck (tree: Node<'Msg>) : string -> Schema -> string list =
    let uses = (Fuaran.UI.BindingWalk.collect tree).Uses

    fun source schema ->
        let readers =
            uses
            |> List.choose (fun u ->
                match u.Use with
                | Fuaran.UI.BindingWalk.BindingUse.Query(name, _) when name = source -> Some u.Reader
                | _ -> None)
            |> Set.ofList

        Fuaran.UI.QueryBinding.check schema tree
        |> List.filter (fun d -> readers.Contains d.Location.NodeId)
        |> List.map (fun d -> d.Message)

/// Phase 2558 — per-session newest-wins tracker for async re-resolution in the
/// server driver. Delegates directly to `Fuaran.UI.BindingSources.beginAsking`
/// and `Fuaran.UI.BindingSources.admitOutcomes` so the server driver and the
/// client runtime enforce the exact same newest-wins rule.
[<Sealed>]
type ReResolutionTracker() =
#if !FABLE_COMPILER
    let gate = obj ()
#endif
    let mutable state = Fuaran.UI.BindingSources.emptyReResolutionState

    /// Record a new asking for `changes` over `targets` and return its
    /// sequence-numbered `SequencedParameterChange`.
    member _.Begin(targets: string list, changes: Fuaran.UI.ParameterChange list) : Fuaran.UI.SequencedParameterChange =
#if !FABLE_COMPILER
        lock gate (fun () ->
            let sequenced, next = Fuaran.UI.BindingSources.beginAsking targets changes state
            state <- next
            sequenced)
#else
        let sequenced, next = Fuaran.UI.BindingSources.beginAsking targets changes state
        state <- next
        sequenced
#endif

    /// Keep only the outcomes whose `sequence` is still the newest recorded for
    /// their source. Stale answers are discarded.
    member _.Admit(sequence: int, outcomes: Fuaran.UI.SourceOutcome list) : Fuaran.UI.SourceOutcome list =
#if !FABLE_COMPILER
        lock gate (fun () -> Fuaran.UI.BindingSources.admitOutcomes state sequence outcomes)
#else
        Fuaran.UI.BindingSources.admitOutcomes state sequence outcomes
#endif

/// Phase 2558 — ask again asynchronously for exactly the sources `changes`
/// touch, ordered by `tracker` under `BindingSources`'s newest-wins rule.
/// `tracker.Begin` runs synchronously BEFORE the returned `Async` begins so
/// concurrent askings always receive strictly ordered sequence numbers in
/// arrival order. Outcomes superseded while in flight are discarded and never
/// reach `Accept`. `CanDispatch` is not consulted here.
let private reResolutionMessagesAsync
    (tracker: ReResolutionTracker)
    (services: DriverServices<'Msg>)
    (tree: Node<'Msg>)
    (changes: Fuaran.UI.ParameterChange list)
    : Async<'Msg list> =
    match services.ReResolutionAsync with
    | Some rr when not (List.isEmpty changes) ->
        let currentSources = rr.Sources()
        let targets = Fuaran.UI.BindingSources.dependentsOf currentSources changes

        if List.isEmpty targets then
            async { return [] }
        else
            let sequenced = tracker.Begin(targets, changes)

            async {
                let! outcomes =
                    Fuaran.UI.BindingSources.reResolveAsync
                        rr.Resolve
                        (typedCheck tree)
                        currentSources
                        sequenced.Changes

                let admitted = tracker.Admit(sequenced.Sequence, outcomes)

                if List.isEmpty admitted then
                    return []
                else
                    return rr.Accept admitted |> Option.toList
            }
    | _ -> async { return [] }

/// Phase 2523 - ask again for exactly the sources `changes` touch and return the
/// message that folds their outcomes into the host model. Nothing happens for a
/// host that wired no `ReResolution`, or a change no source depends on.
/// The messages come AFTER the step's own messages in the resolution, so they fold
/// after them and before the view. Reading the sources here rather than after that
/// fold changes nothing: `update` is a pure function of the model, and neither the
/// host's sources nor the typed check over the session's tree read the model.
let private reResolutionMessages
    (services: DriverServices<'Msg>)
    (tree: Node<'Msg>)
    (changes: Fuaran.UI.ParameterChange list)
    : 'Msg list =
    match services.ReResolution with
    | Some rr when not (List.isEmpty changes) ->
        let outcomes =
            Fuaran.UI.BindingSources.reResolve rr.Resolve (typedCheck tree) (rr.Sources()) changes

        if List.isEmpty outcomes then
            []
        else
            rr.Accept outcomes |> Option.toList
    | _ -> []

/// Phase 3118 — interpret already-resolved, already-gated `Action`s into one
/// resolution, each paired with the Phase 820 submit body to thread to any
/// `Action.Call` inside it. A gesture reaching a control arm is refused whole
/// (Phase 2107). The request parameters the actions write (Phase 2523) add the
/// re-resolution message after the actions' own. `tree` is the tree the event
/// arrived against.
let private resolveActions
    (services: DriverServices<'Msg>)
    (tree: Node<'Msg>)
    (nodeId: string)
    (actions: (Action<'Msg> * JVal option) list)
    : EventResolution<'Msg> =
    let msgs, effects =
        actions
        |> List.fold
            (fun (ms, es) (a, submitBody) ->
                let m2, e2 =
                    if reachesControlFlow a then
                        [], []
                    else
                        interpret nodeId services submitBody ConfirmPath.root a

                ms @ m2, es @ e2)
            ([], [])

    let changes = actions |> List.collect (fst >> parameterChangesOf)

    { Messages = msgs @ reResolutionMessages services tree changes
      Effects = effects }

/// Fold already-produced messages through `update`, re-render, diff old->new,
/// emit the ops (FGP 5) and lower to patches, carrying `effects` through to the
/// step output. The tail every apply path shares: `step`,
/// `applyResolvedActionsWithSubmitBody` below and (Phase 2170) a message an
/// awaited effect fed back to the connection.
let internal applyMessages
    (session: LiveSession<'Model, 'Msg>)
    (msgs: 'Msg list)
    (effects: ClientEffect list)
    : LiveSession<'Model, 'Msg> * StepOutput =
    let newModel = msgs |> List.fold (fun m msg -> session.Update msg m) session.Model

    let newTree = session.View newModel
    let ops = TreeOpDiff.diff session.Tree newTree
    session.Services.OnApply ops
    let patches = Lowering.lowerScript session.Services.RenderFragment session.Tree ops

    { session with
        Model = newModel
        Tree = newTree },
    { Patches = patches
      Effects = effects
      Rejected = None }

/// Apply a list of already-resolved, already-gated `Action`s to the session in
/// one step, each paired with the Phase 820 submit body to thread to any
/// `Action.Call` inside it (`None` ⇒ the pre-820 behaviour): interpret each
/// (`nodeId` is the originating event's node, for the node-addressed client
/// effects), fold the produced messages through `update`, re-render, diff
/// old→new, emit the ops (FGP 5), and lower to patches. The shared core of
/// `applyResolvedActions` and the form-flush path (`FormBuffer` — N buffered
/// field-commit actions, body-less, plus the form's `OnSubmit` carrying the
/// harvested submit body, applied atomically so one submit is one diff/patch).
/// Its interpretation is `step`'s (`resolveActions`).
let applyResolvedActionsWithSubmitBody
    (session: LiveSession<'Model, 'Msg>)
    (nodeId: string)
    (actions: (Action<'Msg> * JVal option) list)
    : LiveSession<'Model, 'Msg> * StepOutput =
    let resolution = resolveActions session.Services session.Tree nodeId actions
    applyMessages session resolution.Messages resolution.Effects

/// `applyResolvedActionsWithSubmitBody` with no submit body on any action —
/// the ordinary (non-form-submit) shape, byte-identical to the pre-820 fold.
let applyResolvedActions
    (session: LiveSession<'Model, 'Msg>)
    (nodeId: string)
    (actions: Action<'Msg> list)
    : LiveSession<'Model, 'Msg> * StepOutput =
    applyResolvedActionsWithSubmitBody session nodeId [ for a in actions -> a, None ]

// ─── Phase 889 — the server-driven user-action emission point ───────────────
//
// `interpret` is the analogue of the client's `runAction` and is the WRONG site
// for two independent reasons: it is reached only for PERMITTED actions, so a
// denial — which this phase requires to be as recordable as a success — never
// arrives there at all; and it recurses through `Action.Chain`, so a record
// minted inside it would yield N records for one gesture. Emission belongs one
// level up, at an entry that sees both the deny branch and the dispatch branch
// and treats a chain as one invocation.

/// The site for one inbound event: node + DOM event name + the host's
/// interaction id, read from the correlation context PER STEP.
let private siteFor (services: DriverServices<'Msg>) (ev: LiveEvent) : ActionInvocation.Site option =
    services.ActionRecording
    |> Option.map (fun rec_ ->
        ActionInvocation.serverSite
            ev.NodeId
            ev.Event
            (Map.tryFind ActionInvocation.interactionIdKey (rec_.CorrelationContext())))

/// Record one gesture whose `Action` is in hand.
let recordInvocation
    (services: DriverServices<'Msg>)
    (ev: LiveEvent)
    (outcome: ActionOutcome)
    (action: Action<'Msg>)
    : unit =
    match services.ActionRecording, siteFor services ev with
    | Some rec_, Some site -> ActionInvocation.emit (Some rec_.Sink) site outcome action
    | _ -> ()

/// Record one gesture whose `Action` is NOT in hand — a G1 rejection carries
/// only the log-safe description the gate produced.
///
/// Only `DispatchDenied` becomes a record: it is the sole reject class where an
/// action was resolved and then refused. A forged node id or an illegitimate
/// event never resolved to an action at all, so an `ActionInvocation` for it
/// would have nothing to name — those stay on the always-on Phase 212
/// `OnReject` audit sink, which is where a boundary breach belongs.
let recordRejection (services: DriverServices<'Msg>) (ev: LiveEvent) (reason: RejectReason) : unit =
    match services.ActionRecording, siteFor services ev, reason with
    | Some rec_, Some site, RejectReason.DispatchDenied(_, description) ->
        ActionInvocation.emitDescribed
            (Some rec_.Sink)
            site
            (ActionOutcome.Denied("dispatch denied by host policy: " + description))
            description
    | _ -> ()

/// Phase 2523 - the request parameter a declarative filter chip's change event
/// writes. Such a chip has no server-side action (its write is the client store
/// path), so the event itself names the parameter: `payload.name`, and
/// `payload.value` where the chip carries one (an empty value clears it).
let private filterChangeOf (tree: Node<'Msg>) (ev: LiveEvent) : Fuaran.UI.ParameterChange list =
    let rec find (n: Node<'Msg>) =
        if n.Id = ev.NodeId then
            Some n
        else
            Fuaran.UI.NodeChildren.children Fuaran.UI.NodeChildren.Reach.kindHeld n
            |> List.tryPick find

    match find tree, Map.tryFind "name" ev.Payload with
    | Some { Kind = NodeKind.Filters _ }, Some(LiveValue.Str name) when ev.Event = "change" ->
        let value =
            match Map.tryFind "value" ev.Payload with
            | Some(LiveValue.Str v) when v <> "" -> Some(JStr v)
            | _ -> None

        [ { Name = name; Value = value } ]
    | _ -> []

/// Phase 2558 — the shared G1 + confirm-answer gating decision used by both
/// `resolveWith` (sync) and `resolveWithAsync` (async) so `CanDispatch`
/// behaviour and census are byte-identical across both paths.
type private GatedEvent<'Msg> =
    | NoAction of Fuaran.UI.ParameterChange list
    | AdmittedAction of Action<'Msg>

let private currentSources (services: DriverServices<'Msg>) : Fuaran.UI.BindingSources =
    match services.ReResolution, services.ReResolutionAsync with
    | Some rr, _ -> rr.Sources()
    | None, Some rra -> rra.Sources()
    | None, None -> Fuaran.UI.Renderer.BindingResolver.empty

let private gateEvent
    (services: DriverServices<'Msg>)
    (tree: Node<'Msg>)
    (ev: LiveEvent)
    : Result<GatedEvent<'Msg>, RejectReason> =
    match validateWith (currentSources services) services.CanDispatch tree ev with
    | Error reason -> Error reason
    | Ok { Action = None } -> Ok(NoAction(filterChangeOf tree ev))
    | Ok { Action = Some action } ->
        // Phase 1537 — a confirm ANSWER is the originating event re-delivered
        // with two extra payload members, so it has already passed the whole G1
        // boundary above (node exists, event legitimate, payload in bounds, and
        // the resolved action — the one CONTAINING the confirm — gated). That
        // first gate answers "may this tree raise a dialogue at all", which is
        // the same question it answered on the ask.
        //
        // What follows is the SECOND gate, and it is the reason a confirm
        // cannot smuggle an action a host refuses: the continuation is put to
        // `CanDispatch` on its own, so a runtime that allows `Confirm` and
        // denies `Navigate` accepts the dialogue and still refuses the
        // navigation behind it.
        //
        // A token addressing no confirm in this node's CURRENT action is
        // refused rather than ignored. It means the tree moved under the reader
        // or the token was forged, and in both cases running nothing silently
        // would leave a gesture that reports success and did nothing.
        let confirmAnswer =
            match Map.tryFind ConfirmAnswer.TokenKey ev.Payload, Map.tryFind ConfirmAnswer.AcceptedKey ev.Payload with
            | Some(LiveValue.Str token), Some(LiveValue.Bool accepted) -> Some(token, accepted)
            | _ -> None

        match confirmAnswer with
        | None -> Ok(AdmittedAction action)
        | Some(token, accepted) ->
            match ConfirmAnswer.resolve ev.NodeId token accepted action with
            | ConfirmResolution.Unaddressed ->
                Error(
                    RejectReason.PayloadOutOfBounds(
                        ev.NodeId,
                        "confirm answer addresses no Confirm in this node's action"
                    )
                )
            | ConfirmResolution.Nothing -> Ok(AdmittedAction(Action.Chain []))
            | ConfirmResolution.Branch branch ->
                if services.CanDispatch branch then
                    Ok(AdmittedAction branch)
                else
                    Error(RejectReason.DispatchDenied(ev.NodeId, Validation.describeAction branch))

/// Phase 3118 — the ONE body that turns an untrusted inbound event into messages,
/// shared by `resolveEvent` and `step`. It validates (G1), puts a confirm
/// answer's continuation to the gate on its own, interprets the admitted action
/// and records the invocation or the rejection. `k` is the caller's work over the
/// resolution, run BEFORE the invocation is recorded, so the record carries the
/// outcome of that work too: a throwing host closure — in the interpretation or
/// in `k` — is recorded as `Failed` and re-raised. `Ok None` is a legitimate event
/// that resolved to nothing (no action, no request parameter written): `k` is not
/// run and nothing is recorded.
let private resolveWith
    (services: DriverServices<'Msg>)
    (tree: Node<'Msg>)
    (ev: LiveEvent)
    (k: EventResolution<'Msg> -> 'R)
    : Result<'R option, RejectReason> =
    let reject reason =
        recordRejection services ev reason
        Error reason

    match gateEvent services tree ev with
    | Error reason -> reject reason
    | Ok(NoAction []) -> Ok None
    | Ok(NoAction changes) ->
        // Phase 2523 - a declarative filter chip writes a request parameter, so
        // the sources depending on it are re-resolved. No action means no
        // dispatch gate question, so `CanDispatch` is asked exactly as before.
        Ok(
            Some(
                k
                    { Messages = reResolutionMessages services tree changes
                      Effects = [] }
            )
        )
    | Ok(AdmittedAction action) ->
        // Emit AFTER the caller's work, so the record carries the outcome that
        // actually happened rather than the one we expected. A throwing host
        // closure is recorded as `Failed` and RE-RAISED — recording must not
        // change what the transport sees.
        try
            let result = k (resolveActions services tree ev.NodeId [ action, None ])
            recordInvocation services ev ActionOutcome.Dispatched action
            Ok(Some result)
        with ex ->
            recordInvocation services ev (ActionOutcome.Failed ex.Message) action
            reraise ()

/// Phase 2558 — the async twin of `resolveWith`. Runs the exact same G1 and
/// `CanDispatch` gate synchronously (`gateEvent`), stamps any async
/// re-resolution sequence number synchronously via `tracker` before awaiting
/// `ReResolutionAsync`, and applies the newest-wins rule before invoking `k`.
let private resolveWithAsync
    (tracker: ReResolutionTracker)
    (services: DriverServices<'Msg>)
    (tree: Node<'Msg>)
    (ev: LiveEvent)
    (k: EventResolution<'Msg> -> 'R)
    : Async<Result<'R option, RejectReason>> =
    let reject reason =
        recordRejection services ev reason
        async { return Error reason }

    match gateEvent services tree ev with
    | Error reason -> reject reason
    | Ok(NoAction []) -> async { return Ok None }
    | Ok(NoAction changes) ->
        let syncMsgs = reResolutionMessages services tree changes
        let asyncWork = reResolutionMessagesAsync tracker services tree changes

        async {
            let! asyncMsgs = asyncWork

            return
                Ok(
                    Some(
                        k
                            { Messages = syncMsgs @ asyncMsgs
                              Effects = [] }
                    )
                )
        }
    | Ok(AdmittedAction action) ->
        let changes = parameterChangesOf action
        let asyncWork = reResolutionMessagesAsync tracker services tree changes

        async {
            try
                let syncRes = resolveActions services tree ev.NodeId [ action, None ]
                let! asyncMsgs = asyncWork

                let result =
                    k
                        { Messages = syncRes.Messages @ asyncMsgs
                          Effects = syncRes.Effects }

                recordInvocation services ev ActionOutcome.Dispatched action
                return Ok(Some result)
            with ex ->
                recordInvocation services ev (ActionOutcome.Failed ex.Message) action
                return raise ex
        }

/// Phase 3118 — resolve one untrusted inbound event against the tree the server
/// last sent, WITHOUT stepping a session: the rejection (with the `RejectReason`
/// `step` gives), or the messages in order with the client effects the action
/// carries. It runs `step`'s own body — the same G1 validation, the same
/// `CanDispatch` decision (a confirm answer's continuation gated on its own), and
/// the same recording of an invocation or a rejection — and stops before
/// `update`: it takes no model and no update function, and calls neither the view
/// nor the diff. For a host that runs its own update loop. Folding the messages
/// through `update` in order gives the model `step` gives.
///
/// It resolves an event alone. The layered paths stay over `step`: a buffered
/// form flush (`FormBuffer.step`), declared form validation
/// (`FormValidation.stepWithValidation`),
/// an in-place route change (`Navigation.stepWithRouting`), and an awaited
/// effect's message (`Channel`). A confirm answer IS resolved here, since its
/// continuation is read from the tree. A throwing host closure is recorded as
/// `Failed` and re-raised; a throw in the host's own update after this returns is
/// the host's to record.
let resolveEvent
    (services: DriverServices<'Msg>)
    (tree: Node<'Msg>)
    (ev: LiveEvent)
    : Result<EventResolution<'Msg>, RejectReason> =
    resolveWith services tree ev id
    |> Result.map (Option.defaultValue { Messages = []; Effects = [] })

/// Step the session with one untrusted inbound event: `resolveEvent`'s body, then
/// the resolution's messages through `update`, re-rendered, diffed and lowered —
/// returning the updated session + the patch / effect output. On G1 rejection the
/// session is returned unchanged with `Rejected = Some reason` and no patches.
let step (session: LiveSession<'Model, 'Msg>) (ev: LiveEvent) : LiveSession<'Model, 'Msg> * StepOutput =
    match resolveWith session.Services session.Tree ev (fun r -> applyMessages session r.Messages r.Effects) with
    | Error reason ->
        session,
        { Patches = []
          Effects = []
          Rejected = Some reason }
    | Ok None ->
        session,
        { Patches = []
          Effects = []
          Rejected = None }
    | Ok(Some stepped) -> stepped

/// Phase 2558 — async twin of `resolveEvent`: runs the exact same G1 and
/// `CanDispatch` gate, and when `services.ReResolutionAsync` is wired, awaits
/// `BindingSources.reResolveAsync` ordered by `tracker` under the newest-wins
/// rule. Stale answers are discarded and never reach `Accept`.
let resolveEventAsync
    (tracker: ReResolutionTracker)
    (services: DriverServices<'Msg>)
    (tree: Node<'Msg>)
    (ev: LiveEvent)
    : Async<Result<EventResolution<'Msg>, RejectReason>> =
    let work = resolveWithAsync tracker services tree ev id

    async {
        let! resolved = work
        return resolved |> Result.map (Option.defaultValue { Messages = []; Effects = [] })
    }

/// Phase 2558 — async twin of `step`: runs `resolveEventAsync`'s body, then
/// folds the admitted messages through `update`, re-rendered, diffed and
/// lowered. Concurrent calls sharing `tracker` obey `BindingSources`'s
/// newest-wins rule: a stale answer is discarded and never drawn.
let stepAsync
    (tracker: ReResolutionTracker)
    (session: LiveSession<'Model, 'Msg>)
    (ev: LiveEvent)
    : Async<LiveSession<'Model, 'Msg> * StepOutput> =
    let work =
        resolveWithAsync tracker session.Services session.Tree ev (fun r -> applyMessages session r.Messages r.Effects)

    async {
        let! resolved = work

        match resolved with
        | Error reason ->
            return
                session,
                { Patches = []
                  Effects = []
                  Rejected = Some reason }
        | Ok None ->
            return
                session,
                { Patches = []
                  Effects = []
                  Rejected = None }
        | Ok(Some stepped) -> return stepped
    }
