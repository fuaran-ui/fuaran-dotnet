namespace Fuaran.UI.ServerDriven

#if !FABLE_COMPILER
open System
open System.Threading
open Fuaran.ClientEffects
open Fuaran.MVU
open Fuaran.MVU.Remote
open Fuaran.UI.Types
open Fuaran.UI.Ops.Types
open Fuaran.UI.Ops.Introspect
open Fuaran.UI.Ops.ActionInvocation
open Fuaran.UI.OpStream.Abstractions
open Fuaran.UI.OpStream.Replay
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.ServerDriven.Driver

// ============================================================================
//  RemoteSession — a server-driven session is a Fuaran.MVU.Remote session
//  (Phase 3271, D116).
//
//  Every live session the server-driven tier opens runs as a `Fuaran.MVU`
//  component over `Fuaran.MVU.Remote.Session`. This package holds NO
//  per-connection sequence counter, NO inbound queue of its own, and NO
//  reconnect replay buffer or window arithmetic:
//
//    • Sequence numbers (`Session.Frame`, `Session.Sequence`), inbound call
//      monotonicity (`Refusal.OutOfSequence`), principal stamping
//      (`Session.Principal`, `Refusal.Anonymous`), the bounded inbound fixed
//      ring (`Fuaran.MVU.Kernel.FixedRing`, `Refusal.QueueFull`), and resync
//      (`Request.Resync`, replaying view patches or a full-document baseline
//      and never a client effect) belong solely to `Fuaran.MVU.Remote`.
//    • Event resolution (`Driver.resolveEvent`, plus the tier's opt-in form
//      buffer/validation and navigation routing), `Node<'Msg>` tree diffing
//      (`TreeOpDiff.diff`), patch lowering (`Lowering.lowerScript`), tree
//      durability (`SessionStore`), interaction telemetry, and the one mapping
//      from `Fuaran.MVU.Remote.Frame<RemoteFrameBody>` to wire `Frame`
//      (`RemoteFrame.toWireFrame`) live here.
// ============================================================================

/// Outbound frame payload carried inside `Fuaran.MVU.Remote.Frame<RemoteFrameBody>`.
[<RequireQualifiedAccess>]
type RemoteFrameBody =
    /// Lowered DOM patches for a view baseline or incremental view diff.
    | ViewPatches of DomPatch list
    /// One client effect delivered once and never replayed on resync.
    | ClientEffect of ClientEffect

/// Single canonical mapping from `Fuaran.MVU.Remote.Frame<RemoteFrameBody>` to
/// the server-driven wire `Frame` (Phase 3271, D116 (a)).
[<RequireQualifiedAccess>]
module RemoteFrame =
    /// Clamp a 64-bit `Fuaran.MVU.Remote` view frame number onto the wire `Frame.Seq` (`int`).
    let toWireSeq (number: int64) : int =
        if number <= 0L then 0
        elif number >= int64 Int32.MaxValue then Int32.MaxValue
        else int number

    /// Map one `Fuaran.MVU.Remote.Frame<RemoteFrameBody>` onto an optional wire
    /// `Frame` and the updated `lastViewFrameNumber`:
    ///   • `Frame.Baseline(n, ViewPatches patches)` advances `lastViewFrameNumber`
    ///     to `n` and emits `{ Seq = toWireSeq n; Patches = patches; Effects = [] }`.
    ///   • `Frame.Patch(n, ViewPatches patches)` suppresses empty patch lists
    ///     (leaving `lastViewFrameNumber` unchanged) and otherwise advances
    ///     `lastViewFrameNumber` to `n` and emits the patch frame.
    ///   • `Frame.Effect(_, ClientEffect effect)` leaves `lastViewFrameNumber`
    ///     unchanged and emits `{ Seq = toWireSeq lastViewFrameNumber; Patches = []; Effects = [ effect ] }`.
    ///   • `Frame.Refused` and mismatched body pairs emit `None`.
    let toWireFrame
        (lastViewFrameNumber: int64)
        (frame: Fuaran.MVU.Remote.Frame<RemoteFrameBody>)
        : int64 * Frame option =
        match frame with
        | Fuaran.MVU.Remote.Frame.Baseline(number, RemoteFrameBody.ViewPatches patches) ->
            number,
            Some
                { Seq = toWireSeq number
                  Patches = patches
                  Effects = [] }
        | Fuaran.MVU.Remote.Frame.Patch(number, RemoteFrameBody.ViewPatches patches) ->
            if patches.IsEmpty then
                lastViewFrameNumber, None
            else
                number,
                Some
                    { Seq = toWireSeq number
                      Patches = patches
                      Effects = [] }
        | Fuaran.MVU.Remote.Frame.Effect(_, RemoteFrameBody.ClientEffect effect) ->
            lastViewFrameNumber,
            Some
                { Seq = toWireSeq lastViewFrameNumber
                  Patches = []
                  Effects = [ effect ] }
        | Fuaran.MVU.Remote.Frame.Refused _
        | Fuaran.MVU.Remote.Frame.Baseline(_, RemoteFrameBody.ClientEffect _)
        | Fuaran.MVU.Remote.Frame.Patch(_, RemoteFrameBody.ClientEffect _)
        | Fuaran.MVU.Remote.Frame.Effect(_, RemoteFrameBody.ViewPatches _) -> lastViewFrameNumber, None

[<RequireQualifiedAccess>]
type internal SessionTurn<'Msg> =
    | FoldMessages of msgs: 'Msg list
    | FoldFormSubmit of msgs: 'Msg list * clearPatches: DomPatch list
    | InvalidFormSubmit of errorPatches: DomPatch list
    | SwapTree of tree: Node<'Msg>
    | RestoreTree of tree: Node<'Msg>

type internal SessionState<'Model, 'Msg> =
    { Model: 'Model
      Tree: Node<'Msg>
      Revision: uint64 }

module private RemoteSessionHelpers =

    let defaultChannel: Channel =
        Channel.named "fuaran.live"
        |> Channel.admitAnonymous (Principal.Foreign "anonymous")

    let resolvesTrueEmpty (b: Binding<bool> option) : bool =
        b
        |> Option.bind (Fuaran.UI.Renderer.BindingResolver.tryResolve Fuaran.UI.Renderer.BindingResolver.empty)
        |> Option.defaultValue false

    let rec tryFindFormAndField (fieldId: string) (node: Node<'Msg>) : (FormSpec<'Msg> * FormField<'Msg>) option =
        let inChildren () =
            getChildren node.Kind
            |> Option.defaultValue []
            |> List.tryPick (tryFindFormAndField fieldId)

        match node.Kind with
        | NodeKind.Form form ->
            match form.Fields |> List.tryFind (fun f -> f.Id = fieldId) with
            | Some field -> Some(form, field)
            | None -> inChildren ()
        | _ -> inChildren ()

    let normaliseRoute (route: string) : string option =
        if String.IsNullOrWhiteSpace route then None else Some route

    let popstateRouteOf (ev: LiveEvent) : string option =
        match Map.tryFind "route" ev.Payload with
        | Some(LiveValue.Str s) -> normaliseRoute s
        | _ -> None

    let describeStepRefusal (refusal: Fuaran.MVU.Refusal<unit>) : string =
        match refusal with
        | Fuaran.MVU.Refusal.Denied reason -> "denied: " + reason
        | Fuaran.MVU.Refusal.UpdateThrew ex -> "update threw: " + ex.Message
        | Fuaran.MVU.Refusal.ChainTooLong limit -> $"chain longer than {limit}"
        | Fuaran.MVU.Refusal.Unregistered kind -> "unregistered kind: " + kind
        | Fuaran.MVU.Refusal.PerformerThrew(_, ex) -> "performer threw: " + ex.Message
        | Fuaran.MVU.Refusal.Stale -> "stale"
        | Fuaran.MVU.Refusal.Rejected -> "rejected"
        | Fuaran.MVU.Refusal.Cancelled -> "cancelled"

/// One server-driven session hosted as a `Fuaran.MVU` component over
/// `Fuaran.MVU.Remote.Session` (Phase 3271).
[<Sealed>]
type RemoteSession<'Model, 'Msg>
    private
    (
        connId: string,
        initial: LiveSession<'Model, 'Msg>,
        liveChannel: IFuaranLiveChannel,
        remoteChannel: Channel,
        connectionPrincipal: Principal option,
        suppressInitialBaseline: bool,
        queueCapacity: int,
        historyCapacity: int,
        pendingEffectsCapacity: int,
        threads: Threads,
        clock: unit -> int64,
        seed: uint64,
        initialFuel: Fuel,
        initialSchedule: (unit -> unit) -> unit,
        onNotice: Notice<RemoteFrameBody> -> unit
    ) as this =

    let gate = obj ()
    let services = initial.Services
    let mutable formValidator: FormValidation.FormValidator<'Msg> option = None
    let mutable router: Navigation.RouteResolver<'Msg> option = None
    let mutable telemetrySink: IInteractionTelemetrySink option = None

    // Durability state (Phase 155 / Phase 3271 D116 (c)).
    let mutable durStore: IFuaranSessionStore<'Msg> option = None
    let mutable durSessionId = connId
    let mutable durHead = HashChain.genesisPreviousHash
    let mutable durOpSeq = 0
    let mutable durSinceCheckpoint = 0
    let mutable durCheckpointEvery = 0
    let mutable durUserId = "server-driven"
    let mutable durClock: unit -> DateTimeOffset = fun () -> DateTimeOffset.UtcNow
    // Set when `ResumeFrom` restores a rendered tree without a restored `'Model`:
    // inbound events are refused so a fresh model never folds over a restored tree.
    let mutable modelUnrestored = false

    // Awaited-effect runner (Phase 2170).
    let mutable effectRunner: (EffectOutbox<'Msg> * MailboxProcessor<Async<'Msg option>>) option =
        None

    // Drain configuration (customisable before `Start()`).
    let mutable drainFuel = initialFuel
    let mutable drainSchedule = initialSchedule

    // Per-drain / per-call coordination under `gate`.
    let pendingClientEffects = ResizeArray<ClientEffect>()
    let pendingPrefixPatches = ResizeArray<DomPatch>()
    let mutable pendingSyntheticOnly = false
    let mutable pendingFullReplace = false
    let mutable suppressBootWireSend = suppressInitialBaseline
    let mutable lastViewFrameNumber = 0L
    let mutable activeCallSeq: int64 option = None
    let mutable activeRemoteRefusal: Fuaran.MVU.Remote.Refusal option = None
    let mutable activeStepRefusal: Fuaran.MVU.Refusal<unit> option = None
    let mutable lastRefusal: (int64 * Fuaran.MVU.Remote.Refusal) option = None
    let mutable turnOpCount = 0
    let mutable turnPatches: DomPatch list = []

    let mutable sessionOpt: Session<LiveEvent, SessionTurn<'Msg>, Node<'Msg>, RemoteFrameBody> option =
        None

    let mutable runtimeOpt: Runtime<unit, SessionState<'Model, 'Msg>, SessionTurn<'Msg>, unit, unit, Node<'Msg>> option =
        None

    let discardPendingOutbox () =
        match effectRunner with
        | Some(outbox, _) -> outbox.Discard()
        | None -> ()

    let recordAppliedOps (ops: TreeOp<'Msg> list) =
        services.OnApply ops
        turnOpCount <- turnOpCount + List.length ops

        match durStore with
        | Some store when not (List.isEmpty ops) ->
            let head, sequence =
                SessionJournal.append store durSessionId durUserId (durClock ()) durHead durOpSeq ops
                |> Async.RunSynchronously

            durHead <- head
            durOpSeq <- sequence
            durSinceCheckpoint <- durSinceCheckpoint + List.length ops
        | _ -> ()

    let maybeCheckpoint (currentTree: Node<'Msg>) =
        match durStore with
        | Some store when durCheckpointEvery > 0 && durSinceCheckpoint >= durCheckpointEvery ->
            let cp =
                SessionJournal.makeCheckpoint durSessionId durOpSeq durHead (durClock ()) currentTree

            store.Checkpoint(durSessionId, cp) |> Async.RunSynchronously
            durSinceCheckpoint <- 0
        | _ -> ()

    let recordRejectedInteraction (ev: LiveEvent) (reason: RejectReason) =
        match telemetrySink with
        | Some sink ->
            sink.RecordInteraction
                { NodeId = ev.NodeId
                  Event = ev.Event
                  OpCount = 0
                  PatchCount = 0
                  PatchBytes = 0
                  EffectCount = 0
                  Rejected = true }
        | None -> ()

        services.OnReject reason

    let resolveRoute
        (routeResolver: Navigation.RouteResolver<'Msg>)
        (view: Node<'Msg>)
        (ev: LiveEvent)
        (pushState: bool)
        (route: string)
        : Result<SessionTurn<'Msg> list, string> =
        match
            Fuaran.UI.Renderer.Sanitize.checkDestination
                services.EgressPolicy
                Fuaran.UI.Renderer.Sanitize.EgressClass.Route
                route
        with
        | Fuaran.UI.Renderer.Sanitize.EgressVerdict.Allowed safeRoute ->
            let navAction: Action<'Msg> =
                Action.Navigate(TextSource.Literal safeRoute, Fuaran.UI.Types.NavigateTarget.Self)

            if services.CanDispatch navAction then
                match Navigation.resolveNav services.RenderFragment routeResolver view pushState safeRoute with
                | Navigation.InPlace(newTree, _ops, _patches, effects) ->
                    pendingClientEffects.AddRange effects
                    Ok [ SessionTurn.SwapTree newTree ]
                | Navigation.FullReload r ->
                    pendingClientEffects.Add(ClientEffect.Navigate(r, Fuaran.ClientEffects.NavigateTarget.Self))
                    Ok []
            else
                let reason = RejectReason.DispatchDenied(ev.NodeId, describeAction navAction)
                Driver.recordRejection services ev reason
                recordRejectedInteraction ev reason
                Error(RejectReason.describe reason)
        | _ -> Ok []

    let resolveFormOrStandard (view: Node<'Msg>) (ev: LiveEvent) : Result<SessionTurn<'Msg> list, string> =
        match findNode (NodeId ev.NodeId) view with
        | Some node ->
            match node.Kind with
            | NodeKind.Form form when ev.Event = "submit" ->
                match validate services.CanDispatch view ev with
                | Error reason ->
                    Driver.recordRejection services ev reason
                    recordRejectedInteraction ev reason
                    Error(RejectReason.describe reason)
                | Ok gated ->
                    let errors =
                        match formValidator with
                        | Some host ->
                            let submission: FormValidation.FormSubmission<'Msg> =
                                { FormNodeId = ev.NodeId
                                  Form = form
                                  Values = ev.Payload }

                            FormValidation.enforceDeclared submission @ host submission
                        | None -> []

                    match errors with
                    | _ :: _ -> Ok [ SessionTurn.InvalidFormSubmit(FormValidation.lower form errors) ]
                    | [] ->
                        let permittedFields, refusedFields =
                            FormBuffer.commitActions form ev.Payload |> List.partition services.CanDispatch

                        for refused in refusedFields do
                            Driver.recordInvocation
                                services
                                ev
                                (ActionOutcome.Denied("dispatch denied by host policy: " + describeAction refused))
                                refused

                        let fields = FormBuffer.submitFields form ev.Payload

                        let submitAction =
                            gated.Action
                            |> Option.map (Fuaran.UI.Renderer.SubmitPayload.attachToAction fields)

                        let pairs =
                            [ for a in permittedFields -> a, None ]
                            @ [ for a in Option.toList submitAction ->
                                    a, Some(Fuaran.UI.Renderer.SubmitPayload.callBody fields) ]

                        let resolution = Driver.resolveActions services view ev.NodeId pairs

                        for a in permittedFields do
                            Driver.recordInvocation services ev ActionOutcome.Dispatched a

                        for a in Option.toList submitAction do
                            Driver.recordInvocation services ev ActionOutcome.Dispatched a

                        pendingClientEffects.AddRange resolution.Effects

                        let clear =
                            match formValidator with
                            | Some _ -> FormValidation.lower form []
                            | None -> []

                        if resolution.Messages.IsEmpty && clear.IsEmpty then
                            Ok []
                        else
                            Ok [ SessionTurn.FoldFormSubmit(resolution.Messages, clear) ]
            | _ ->
                // Check structural G1 without invoking `CanDispatch` so ordinary
                // events consult `CanDispatch` once in `Driver.resolveEvent`.
                match validate (fun _ -> true) view ev with
                | Ok { Action = Some(Action.CommitLocal fieldId) } ->
                    match validate services.CanDispatch view ev with
                    | Error _ ->
                        match Driver.resolveEvent services view ev with
                        | Error reason ->
                            recordRejectedInteraction ev reason
                            Error(RejectReason.describe reason)
                        | Ok resolution ->
                            pendingClientEffects.AddRange resolution.Effects

                            if resolution.Messages.IsEmpty then
                                Ok []
                            else
                                Ok [ SessionTurn.FoldMessages resolution.Messages ]
                    | Ok _ ->
                        match RemoteSessionHelpers.tryFindFormAndField fieldId view with
                        | Some(form, field) when
                            not (
                                RemoteSessionHelpers.resolvesTrueEmpty form.Disabled
                                || RemoteSessionHelpers.resolvesTrueEmpty field.Disabled
                            )
                            ->
                            match
                                Map.tryFind fieldId ev.Payload
                                |> Option.bind (FormBuffer.fieldFlushAction field)
                            with
                            | Some action when services.CanDispatch action ->
                                let resolution = Driver.resolveActions services view ev.NodeId [ action, None ]
                                Driver.recordInvocation services ev ActionOutcome.Dispatched action
                                pendingClientEffects.AddRange resolution.Effects

                                if resolution.Messages.IsEmpty then
                                    Ok []
                                else
                                    Ok [ SessionTurn.FoldMessages resolution.Messages ]
                            | Some action ->
                                Driver.recordInvocation
                                    services
                                    ev
                                    (ActionOutcome.Denied("dispatch denied by host policy: " + describeAction action))
                                    action

                                Ok []
                            | None -> Ok []
                        | _ -> Ok []
                | _ ->
                    match Driver.resolveEvent services view ev with
                    | Error reason ->
                        recordRejectedInteraction ev reason
                        Error(RejectReason.describe reason)
                    | Ok resolution ->
                        pendingClientEffects.AddRange resolution.Effects

                        if resolution.Messages.IsEmpty then
                            Ok []
                        else
                            Ok [ SessionTurn.FoldMessages resolution.Messages ]
        | None ->
            match Driver.resolveEvent services view ev with
            | Error reason ->
                recordRejectedInteraction ev reason
                Error(RejectReason.describe reason)
            | Ok resolution ->
                pendingClientEffects.AddRange resolution.Effects

                if resolution.Messages.IsEmpty then
                    Ok []
                else
                    Ok [ SessionTurn.FoldMessages resolution.Messages ]

    let resolveInbound (view: Node<'Msg>) (ev: LiveEvent) : Result<SessionTurn<'Msg> list, string> =
        if modelUnrestored then
            liveChannel.Close()
            Error "session restored without a model; inbound events are refused so the client starts afresh"
        else
            match router with
            | None -> resolveFormOrStandard view ev
            | Some routeResolver ->
                if ev.Event = "popstate" then
                    match RemoteSessionHelpers.popstateRouteOf ev with
                    | Some route -> resolveRoute routeResolver view ev false route
                    | None -> resolveFormOrStandard view ev
                else
                    match validate (fun _ -> true) view ev with
                    | Ok { Action = Some(Action.Navigate(routeSrc, Fuaran.UI.Types.NavigateTarget.Self)) } ->
                        match RemoteSessionHelpers.normaliseRoute (services.ResolveText routeSrc) with
                        | Some resolved -> resolveRoute routeResolver view ev true resolved
                        | None -> resolveFormOrStandard view ev
                    | _ -> resolveFormOrStandard view ev

    let baselineBody (view: Node<'Msg>) : RemoteFrameBody =
        RemoteFrameBody.ViewPatches [ DomPatch.ReplaceFragment(view.Id, services.RenderFragment view) ]

    let patchBody (previous: Node<'Msg>) (next: Node<'Msg>) : RemoteFrameBody =
        let prefix = List.ofSeq pendingPrefixPatches
        let syntheticOnly = pendingSyntheticOnly
        let fullReplace = pendingFullReplace
        pendingPrefixPatches.Clear()
        pendingSyntheticOnly <- false
        pendingFullReplace <- false

        let patches =
            if fullReplace then
                [ DomPatch.ReplaceFragment(next.Id, services.RenderFragment next) ]
            elif syntheticOnly then
                prefix
            else
                let ops = TreeOpDiff.diff previous next
                recordAppliedOps ops
                let lowered = Lowering.lowerScript services.RenderFragment previous ops
                prefix @ lowered

        turnPatches <- turnPatches @ patches
        RemoteFrameBody.ViewPatches patches

    let handleRemoteSend (frame: Fuaran.MVU.Remote.Frame<RemoteFrameBody>) =
        match frame with
        | Fuaran.MVU.Remote.Frame.Baseline(number, _) when suppressBootWireSend -> lastViewFrameNumber <- number
        | Fuaran.MVU.Remote.Frame.Refused(seq, refusal) ->
            lastRefusal <- Some(seq, refusal)

            if activeCallSeq = Some seq then
                activeRemoteRefusal <- Some refusal
        | _ ->
            let nextLast, wireOpt = RemoteFrame.toWireFrame lastViewFrameNumber frame
            lastViewFrameNumber <- nextLast

            match wireOpt with
            | Some wireFrame -> liveChannel.Push wireFrame
            | None -> ()

    let handleRemoteNotify (notice: Notice<RemoteFrameBody>) =
        match notice with
        | Notice.Refused(seq, refusal) ->
            lastRefusal <- Some(seq, refusal)

            if activeCallSeq = Some seq then
                activeRemoteRefusal <- Some refusal
        | _ -> ()

        onNotice notice

    let remote: Remote<LiveEvent, SessionTurn<'Msg>, Node<'Msg>, RemoteFrameBody> =
        { Resolve = resolveInbound
          Baseline = baselineBody
          Patch = patchBody
          Send = handleRemoteSend
          Notify = handleRemoteNotify
          Capacity = max 1 queueCapacity
          History = max 0 historyCapacity
          Pending = max 1 pendingEffectsCapacity
          Threads = threads }

    let comp: Component<unit, SessionState<'Model, 'Msg>, SessionTurn<'Msg>, unit, unit, Node<'Msg>> =
        Component.plain
            (fun () ->
                { Model = initial.Model
                  Tree = initial.Tree
                  Revision = 0UL },
                [])
            (fun turn state ->
                match turn with
                | SessionTurn.FoldMessages msgs
                | SessionTurn.FoldFormSubmit(msgs, _) ->
                    let nextModel = msgs |> List.fold (fun m msg -> initial.Update msg m) state.Model
                    let nextTree = initial.View nextModel

                    { Model = nextModel
                      Tree = nextTree
                      Revision = state.Revision + 1UL },
                    []
                | SessionTurn.InvalidFormSubmit _ ->
                    { state with
                        Revision = state.Revision + 1UL },
                    []
                | SessionTurn.SwapTree newTree
                | SessionTurn.RestoreTree newTree ->
                    { state with
                        Tree = newTree
                        Revision = state.Revision + 1UL },
                    [])
            (fun _ -> Map.empty)
            (fun state -> state.Tree)

    let interpreter: Interpreter<SessionTurn<'Msg>, unit, unit> =
        Interpreter.create [] (fun () -> failwith "no runtime effects registered") (fun _ _ -> failwith "no resources")

    let runPendingEffects () =
        match effectRunner with
        | Some(outbox, runner) ->
            for effect in outbox.Take() do
                runner.Post effect
        | None -> ()

    let requireSession () =
        match sessionOpt with
        | Some s -> s
        | None -> invalidOp "RemoteSession was not opened"

    let requireRuntime () =
        match runtimeOpt with
        | Some rt -> rt
        | None -> invalidOp "RemoteSession runtime was not started"

    do
        liveChannel.Receive(fun ev ->
            if ev.ConnId = connId then
                this.Handle ev |> ignore)

    member private _.TryBindSession() : Result<unit, Fuaran.MVU.Remote.Refusal> =
        match Session.Open(remoteChannel, connectionPrincipal, remote) with
        | Error refusal -> Error refusal
        | Ok opened ->
            sessionOpt <- Some opened
            Ok()

    /// Start the `Fuaran.MVU.Runtime` bound to this `Fuaran.MVU.Remote.Session`.
    /// Idempotent so transports can run `ConfigureConnection` after `Session.Open`
    /// and before starting the runtime.
    member _.Start() =
        lock gate (fun () ->
            if runtimeOpt.IsNone then
                let s = requireSession ()

                let host: Host<SessionState<'Model, 'Msg>, SessionTurn<'Msg>, unit, unit, Node<'Msg>> =
                    { Host.create clock seed ignore with
                        Fuel = drainFuel
                        Schedule = fun k -> drainSchedule k
                        Report =
                            fun report ->
                                match report with
                                | Report.StepRefused(_, refusal) ->
                                    activeStepRefusal <- Some refusal
                                    discardPendingOutbox ()
                                | _ -> ()
                        Record =
                            fun record ->
                                match record.Outcome, record.Of with
                                | StepOutcome.Committed, StepOf.Step env ->
                                    match env.Msg with
                                    | SessionTurn.FoldMessages _
                                    | SessionTurn.SwapTree _ -> ()
                                    | SessionTurn.FoldFormSubmit(_, clear) -> pendingPrefixPatches.AddRange clear
                                    | SessionTurn.InvalidFormSubmit errors ->
                                        if pendingPrefixPatches.Count = 0 && not pendingFullReplace then
                                            pendingSyntheticOnly <- true

                                        pendingPrefixPatches.AddRange errors
                                    | SessionTurn.RestoreTree _ ->
                                        pendingFullReplace <- true
                                        pendingSyntheticOnly <- false
                                        pendingPrefixPatches.Clear()
                                | _ -> () }

                let rt = s.Run(comp, interpreter, host, ())
                suppressBootWireSend <- false
                runtimeOpt <- Some rt)

    /// Open a `RemoteSession` on `remoteChannel` with `principal` (`None` for
    /// an anonymous connection). Returns `Error Refusal.Anonymous` when
    /// `principal` is `None` and `remoteChannel` admits no anonymous connection.
    static member Open
        (
            connId: string,
            initial: LiveSession<'Model, 'Msg>,
            channel: IFuaranLiveChannel,
            ?remoteChannel: Channel,
            ?principal: Principal option,
            ?suppressInitialBaseline: bool,
            ?queueCapacity: int,
            ?historyCapacity: int,
            ?pendingEffectsCapacity: int,
            ?threads: Threads,
            ?clock: unit -> int64,
            ?seed: uint64,
            ?fuel: Fuel,
            ?schedule: (unit -> unit) -> unit,
            ?onNotice: Notice<RemoteFrameBody> -> unit,
            ?startImmediately: bool
        ) : Result<RemoteSession<'Model, 'Msg>, Fuaran.MVU.Remote.Refusal> =
        let ch = defaultArg remoteChannel RemoteSessionHelpers.defaultChannel
        let connPrincipal = defaultArg principal None
        let suppressBoot = defaultArg suppressInitialBaseline true
        let qCap = defaultArg queueCapacity LiveLimits.defaultInboundQueueCapacity
        let hCap = defaultArg historyCapacity LiveLimits.defaultReplayHistoryCapacity
        let pCap = defaultArg pendingEffectsCapacity 64
        let thr = defaultArg threads Threads.Checked

        let clk =
            defaultArg clock (fun () -> DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())

        let sd = defaultArg seed 1UL
        let fl = defaultArg fuel Fuel.defaults
        let sched = defaultArg schedule (fun k -> k ())
        let noticeHook = defaultArg onNotice ignore
        let autoStart = defaultArg startImmediately true

        let instance =
            RemoteSession(
                connId,
                initial,
                channel,
                ch,
                connPrincipal,
                suppressBoot,
                qCap,
                hCap,
                pCap,
                thr,
                clk,
                sd,
                fl,
                sched,
                noticeHook
            )

        match instance.TryBindSession() with
        | Error refusal -> Error refusal
        | Ok() ->
            if autoStart then
                instance.Start()

            Ok instance

    /// Open a `RemoteSession` on the default anonymous-admitting channel.
    new
        (
            connId: string,
            initial: LiveSession<'Model, 'Msg>,
            channel: IFuaranLiveChannel,
            ?historyCapacity: int,
            ?queueCapacity: int
        ) as self =
        RemoteSession(
            connId,
            initial,
            channel,
            RemoteSessionHelpers.defaultChannel,
            None,
            true,
            defaultArg queueCapacity LiveLimits.defaultInboundQueueCapacity,
            defaultArg historyCapacity LiveLimits.defaultReplayHistoryCapacity,
            64,
            Threads.Checked,
            (fun () -> DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
            1UL,
            Fuel.defaults,
            (fun k -> k ()),
            ignore
        )

        then
            match self.TryBindSession() with
            | Ok() -> self.Start()
            | Error r -> invalidOp $"Unexpected refusal on default channel: {r}"

    /// The current application model held by the `Fuaran.MVU.Runtime`.
    member _.Model: 'Model =
        lock gate (fun () ->
            match runtimeOpt with
            | Some rt -> rt.Model.Model
            | None -> initial.Model)

    /// The current rendered `Node<'Msg>` view held by the `Fuaran.MVU.Runtime`.
    member _.Tree: Node<'Msg> =
        lock gate (fun () ->
            match runtimeOpt with
            | Some rt -> rt.Model.Tree
            | None -> initial.Tree)

    /// The server-stamped principal assigned by `Fuaran.MVU.Remote.Session`.
    member _.Principal: Principal = (requireSession ()).Principal

    /// The `Fuaran.MVU.Remote.Channel` this session was opened on.
    member _.Channel: Channel = (requireSession ()).Channel

    /// The number of the last view frame emitted by `Fuaran.MVU.Remote.Session`.
    member _.Frame: int64 = lock gate (fun () -> (requireSession ()).Frame)

    /// The sequence number of the last inbound call accepted by `Fuaran.MVU.Remote.Session`.
    member _.CallSequence: int64 = lock gate (fun () -> (requireSession ()).Sequence)

    /// The number of envelopes currently waiting in the runtime's `Fuaran.MVU.Kernel.FixedRing`.
    member _.Queued: int = lock gate (fun () -> (requireSession ()).Queued)

    /// The capacity of the runtime's `Fuaran.MVU.Kernel.FixedRing`.
    member _.Capacity: int = (requireSession ()).Capacity

    /// Client effects awaiting acknowledgement in `Fuaran.MVU.Remote.Session`, oldest first.
    member _.PendingEffects: (int64 * RemoteFrameBody) list =
        lock gate (fun () -> (requireSession ()).Pending)

    /// True once `Close` has been called on the underlying `Fuaran.MVU.Remote.Session`.
    member _.IsClosed: bool = lock gate (fun () -> (requireSession ()).IsClosed)

    /// Most recent protocol refusal emitted by `Fuaran.MVU.Remote.Session`, if any.
    member _.LastRefusal: (int64 * Fuaran.MVU.Remote.Refusal) option =
        lock gate (fun () -> lastRefusal)

    /// Most recent step refusals recorded by `Fuaran.MVU.Runtime`.
    member _.StepRefusals: Fuaran.MVU.Refusal<unit> list =
        lock gate (fun () ->
            match runtimeOpt with
            | Some rt -> rt.Refusals
            | None -> [])

    /// Configure drain fuel and continuation scheduling prior to `Start()` (or
    /// update the continuation scheduler on a running session).
    member _.ConfigureDrain(drainLimit: int, schedule: (unit -> unit) -> unit) =
        lock gate (fun () ->
            drainFuel <-
                { drainFuel with
                    Drain = max 1 drainLimit }

            drainSchedule <- schedule)

    /// Dispatch a server-authored `'Msg` directly into the `Fuaran.MVU.Runtime`'s
    /// bounded `FixedRing` under the session's stamped principal.
    member _.DispatchMessage(msg: 'Msg) : Result<int64, NotAccepted> =
        this.Start()

        lock gate (fun () ->
            let s = requireSession ()
            let rt = requireRuntime ()
            let prevStepRefusal = activeStepRefusal
            activeStepRefusal <- None

            try
                let accepted = rt.Dispatch(SessionTurn.FoldMessages [ msg ], s.Principal)

                match accepted, activeStepRefusal with
                | Ok _, None ->
                    maybeCheckpoint rt.Model.Tree
                    runPendingEffects ()
                | Ok _, Some(Fuaran.MVU.Refusal.UpdateThrew ex) -> raise ex
                | _ -> ()

                accepted
            finally
                activeStepRefusal <- prevStepRefusal)

    /// Deliver one `Fuaran.MVU.Remote.Call<LiveEvent>` (`Event`, `Acknowledge`,
    /// or `Resync`) directly to the underlying `Fuaran.MVU.Remote.Session`.
    member this.Receive(call: Call<LiveEvent>) : Result<unit, Fuaran.MVU.Remote.Refusal> =
        this.Start()

        lock gate (fun () ->
            let s = requireSession ()
            let rt = requireRuntime ()
            let prevCallSeq = activeCallSeq
            let prevRemoteRefusal = activeRemoteRefusal
            let prevStepRefusal = activeStepRefusal
            let prevEffects = pendingClientEffects.ToArray()
            let prevOpCount = turnOpCount
            let prevPatches = turnPatches

            activeCallSeq <- Some call.Sequence
            activeRemoteRefusal <- None
            activeStepRefusal <- None
            pendingClientEffects.Clear()
            turnOpCount <- 0
            turnPatches <- []

            let mutable callRemoteRefusal = None
            let mutable callStepRefusal = None
            let mutable callEffects = Array.empty
            let mutable callOpCount = 0
            let mutable callPatches: DomPatch list = []

            try
                s.Receive call
            finally
                callRemoteRefusal <- activeRemoteRefusal
                callStepRefusal <- activeStepRefusal
                callEffects <- pendingClientEffects.ToArray()
                callOpCount <- turnOpCount
                callPatches <- turnPatches

                activeCallSeq <- prevCallSeq
                activeRemoteRefusal <- prevRemoteRefusal
                activeStepRefusal <- prevStepRefusal
                pendingClientEffects.Clear()
                pendingClientEffects.AddRange prevEffects
                turnOpCount <- prevOpCount
                turnPatches <- prevPatches

            match callRemoteRefusal, callStepRefusal with
            | Some refusal, _ -> Error refusal
            | None, Some stepRefusal ->
                let refusal =
                    Fuaran.MVU.Remote.Refusal.Rejected(RemoteSessionHelpers.describeStepRefusal stepRefusal)

                lastRefusal <- Some(call.Sequence, refusal)
                Error refusal
            | None, None ->
                for i = 0 to callEffects.Length - 1 do
                    s.Effect(RemoteFrameBody.ClientEffect callEffects.[i]) |> ignore

                match call.Request with
                | Request.Event ev ->
                    match telemetrySink with
                    | Some sink ->
                        sink.RecordInteraction
                            { NodeId = ev.NodeId
                              Event = ev.Event
                              OpCount = callOpCount
                              PatchCount = List.length callPatches
                              PatchBytes = DomPatch.encodeList callPatches |> String.length
                              EffectCount = callEffects.Length
                              Rejected = false }
                    | None -> ()

                    maybeCheckpoint rt.Model.Tree
                    runPendingEffects ()
                | Request.Acknowledge _
                | Request.Resync -> ()

                Ok())

    /// Route one browser-shim `LiveEvent` through `Fuaran.MVU.Remote.Session`
    /// using the remote session's next monotonic call sequence (`CallSequence + 1L`).
    /// Answers `LiveAdmission.Refused` when the kernel's `FixedRing` is full
    /// (`Refusal.QueueFull`), so SSE answers `429` and WebSocket closes `1013`.
    member this.Handle(ev: LiveEvent) : LiveAdmission =
        this.Start()

        lock gate (fun () ->
            let s = requireSession ()

            let call: Call<LiveEvent> =
                { Sequence = s.Sequence + 1L
                  Applied = int64 (max 0 ev.LastSeq)
                  Request = Request.Event ev }

            match this.Receive call with
            | Error(Fuaran.MVU.Remote.Refusal.QueueFull _) -> LiveAdmission.Refused
            | Ok()
            | Error _ -> LiveAdmission.Accepted)

    /// Re-attach a reconnecting transport stream carrying `lastSeq` under the
    /// session's lock: runs `attach` first (pointing the relay at the new stream)
    /// and then delegates resync (`Request.Resync`) to `Fuaran.MVU.Remote.Session`
    /// (replaying missed view patches when retained, or pushing one full-document
    /// baseline frame, and never replaying a client effect).
    member this.Reattach(lastSeq: int, attach: unit -> unit) : unit =
        this.Start()

        lock gate (fun () ->
            attach ()
            let s = requireSession ()

            let call: Call<LiveEvent> =
                { Sequence = s.Sequence + 1L
                  Applied = int64 lastSeq
                  Request = Request.Resync }

            this.Receive call |> ignore)

    /// Close the underlying `Fuaran.MVU.Remote.Session` (terminating its runtime
    /// and retiring any unacknowledged client effects) and close the live channel.
    member _.Close() : unit =
        lock gate (fun () ->
            match sessionOpt with
            | Some s when not s.IsClosed -> s.Close()
            | _ -> ()

            liveChannel.Close())

    /// Present this `RemoteSession` as a `LiveHostConnection` for the live transports.
    member this.ToHostConnection() : LiveHostConnection =
        { Handle = this.Handle
          Reattach = fun lastSeq attach -> this.Reattach(lastSeq, attach) }

    /// Turn on Phase 156 runtime form validation.
    member _.EnableFormValidation(validator: FormValidation.FormValidator<'Msg>) =
        lock gate (fun () -> formValidator <- Some validator)

    /// Turn on Phase 157 in-place navigation routing.
    member _.EnableRouting(resolver: Navigation.RouteResolver<'Msg>) =
        lock gate (fun () -> router <- Some resolver)

    /// Turn on Phase 158 QW7 per-interaction telemetry.
    member _.EnableTelemetry(sink: IInteractionTelemetrySink) =
        lock gate (fun () -> telemetrySink <- Some sink)

    /// Turn on Phase 155 tree-level durability over `store`.
    member _.EnableDurability
        (
            store: IFuaranSessionStore<'Msg>,
            ?sessionId: string,
            ?checkpointEvery: int,
            ?userId: string,
            ?clock: unit -> DateTimeOffset
        ) =
        lock gate (fun () ->
            durStore <- Some store
            durSessionId <- defaultArg sessionId connId
            durCheckpointEvery <- defaultArg checkpointEvery 0
            durUserId <- defaultArg userId "server-driven"
            durClock <- defaultArg clock (fun () -> DateTimeOffset.UtcNow))

    /// The op-sequence the durable journal has reached.
    member _.DurableSequence: int = lock gate (fun () -> durOpSeq)

    /// Materialise and persist a checkpoint of the current rendered tree now.
    member this.CheckpointNow() =
        this.Start()

        lock gate (fun () ->
            match durStore with
            | Some store ->
                let rt = requireRuntime ()

                let cp =
                    SessionJournal.makeCheckpoint durSessionId durOpSeq durHead (durClock ()) rt.Model.Tree

                store.Checkpoint(durSessionId, cp) |> Async.RunSynchronously
                durSinceCheckpoint <- 0
            | None -> ())

    /// Restore a reconstructed rendered tree (`SessionReplay.reconstruct`) and
    /// push one full-document baseline frame to the client. Because `SessionStore`
    /// restores only the rendered tree and not `'Model` (Phase 3271, D116 (c)),
    /// subsequent inbound events are refused so a fresh model never folds over
    /// the restored tree; the client starts afresh.
    member this.ResumeFrom(tree: Node<'Msg>, sequence: int, headHash: string) =
        this.Start()

        lock gate (fun () ->
            let s = requireSession ()
            let rt = requireRuntime ()
            durHead <- headHash
            durOpSeq <- sequence
            durSinceCheckpoint <- 0
            modelUnrestored <- true
            rt.Dispatch(SessionTurn.RestoreTree tree, s.Principal) |> ignore)

    /// Turn on Phase 2170 sequential off-thread awaited-effect execution for a
    /// session built by `Driver.initWithEffects`.
    member this.EnableEffects(outbox: EffectOutbox<'Msg>, onFault: exn -> unit, ?cancellationToken: CancellationToken) =
        let runner =
            MailboxProcessor<Async<'Msg option>>
                .Start(
                    (fun inbox ->
                        let rec loop () =
                            async {
                                let! effect = inbox.Receive()

                                try
                                    match! effect with
                                    | Some msg ->
                                        match this.DispatchMessage msg with
                                        | Ok _ -> ()
                                        | Error notAccepted ->
                                            onFault (
                                                InvalidOperationException(
                                                    $"Effect reply was not accepted by runtime: {notAccepted}"
                                                )
                                            )
                                    | None -> ()
                                with ex ->
                                    onFault ex

                                return! loop ()
                            }

                        loop ()),
                    defaultArg cancellationToken CancellationToken.None
                )

        lock gate (fun () ->
            effectRunner <- Some(outbox, runner)
            runPendingEffects ())

[<RequireQualifiedAccess>]
module RemoteSession =
    /// The built-in channel used by `mapFuaranLive*` and `mapFuaranLiveWebSocket*`
    /// by default: named `"fuaran.live"` and admitting anonymous connections as
    /// `Principal.Foreign "anonymous"`. A host that requires an authenticated
    /// principal configures `Channel.named "..."` (`Anonymous = None`).
    let defaultChannel: Channel = RemoteSessionHelpers.defaultChannel

    /// Map a transport-resolved principal string (`""` when unauthenticated) onto
    /// `Fuaran.MVU.Principal option` (`None` when empty, `Some (Principal.User p)`
    /// when non-empty).
    let principalOf (resolvedPrincipal: string) : Principal option =
        if String.IsNullOrEmpty resolvedPrincipal then
            None
        else
            Some(Principal.User resolvedPrincipal)

    /// Map a `Fuaran.MVU.Remote.Refusal` returned by `Session.Open` onto the
    /// transport's `LiveOpenRefusal` HTTP refusal class.
    let toOpenRefusal (refusal: Fuaran.MVU.Remote.Refusal) : LiveOpenRefusal =
        match refusal with
        | Fuaran.MVU.Remote.Refusal.Anonymous -> LiveOpenRefusal.Unauthenticated
        | Fuaran.MVU.Remote.Refusal.QueueFull _ -> LiveOpenRefusal.Busy
        | Fuaran.MVU.Remote.Refusal.OutOfSequence _
        | Fuaran.MVU.Remote.Refusal.Rejected _
        | Fuaran.MVU.Remote.Refusal.NoView
        | Fuaran.MVU.Remote.Refusal.NotAccepted _
        | Fuaran.MVU.Remote.Refusal.Closed -> LiveOpenRefusal.Forbidden

    /// Present `session` as a `LiveHostConnection`.
    let toHostConnection (session: RemoteSession<'Model, 'Msg>) : LiveHostConnection = session.ToHostConnection()
#endif
