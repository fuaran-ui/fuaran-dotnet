namespace Fuaran.UI.Program.Server

// ============================================================================
//  The server placement's UI EVENT STEP — the part of the session that is the
//  UI tier's transport rather than the algebra (K8, the Fuaran.Program repository's docs/generic-tier.md §4
//  part (c)).
//
//  An inbound `LiveEvent` meets the UI tier's G1 gate (`Validation.validate`);
//  what it admits is an already-chosen action, which the generic core's
//  `ServerSession.dispatchWith` runs through the G2 budget, the shared fold,
//  the handler commit, re-resolution and the diff. So this file holds the gate
//  and nothing after it, and a WireTree is reified here before the core ever
//  sees a tree. The gate is one body over the dispatch (`stepWithDispatch`),
//  which is what lets the checked steps (Phase 3116) hand the core's checked
//  dispatch the same gate.
//
//  Part of the `Fuaran.UI.Program.Server` adapter package (Phase 1896 wrote
//  it, Phase 1897 made it a package).
// ============================================================================

open Fuaran.UI.Types
open Fuaran.UI.Ops.Types
open Fuaran.UI.OpStream.Replay
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.Renderer.BindingResolver
open Fuaran.Program.Bounded
open Fuaran.Program.Server
open Fuaran.UI.Program

[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module ServerSession =

    /// Build a session from a decoded `WireTree` + its initial store.
    let init (services: ServerServices) (store: BindingSources) (wire: WireTree) : ServerSession =
        Fuaran.Program.Server.ServerSession.init services store (WireTree.reify wire)

    /// The static query-schema report for a decoded tree.
    let querySchemaReport (services: ServerServices) (wire: WireTree) : QuerySchemaReport =
        Fuaran.Program.Server.ServerSession.querySchemaReport services (WireTree.reify wire)

    /// Build a session only when the host covers everything the tree and its
    /// reachable handlers can ask for.
    let initStrict
        (coverage: HostCoverage)
        (services: ServerServices)
        (store: BindingSources)
        (wire: WireTree)
        : Result<ServerSession, ServerStrictFinding list> =
        // Phase 2106 — the coverage check reads the DEMANDED view, in which a
        // confirm demands both of its continuations and a commit the key it
        // writes (Phase 2198); the session it builds keeps the services it was
        // given, whose view is the one a fold reads.
        let tree = WireTree.reify wire

        Fuaran.Program.Server.ServerSession.initStrict
            coverage
            { services with
                Witness = UiWitness.demandWitnessIn tree }
            store
            tree
        |> Result.map (fun session -> { session with Services = services })

    /// Step the session with one untrusted inbound event, with `dispatch`
    /// running the action the gate admits (`session -> nodeId -> action`), as
    /// `ServerSession.dispatchWith arm` runs it for `stepWith`.
    ///
    /// The ONE body of the UI event step: the validation gate, the confirm
    /// round trip and the commit flush are here and nowhere else, so a step
    /// over a checked dispatch meets exactly the gate an unchecked one does
    /// (Phase 3116). On a G1 rejection, a gated confirm continuation or flushed
    /// write, or a refusal the dispatch returns, the session is returned
    /// UNCHANGED with `Rejected = Some _`.
    let stepWithDispatch
        (dispatch: ServerSession -> string -> Action<obj> -> ServerSession * ServerStepOutput)
        (session: ServerSession)
        (ev: LiveEvent)
        : ServerSession * ServerStepOutput =
        match Validation.validateWith session.Store session.Services.CanDispatch session.Resolved ev with
        | Error reason ->
            session,
            Fuaran.Program.Server.ServerSession.rejected session (Fuaran.Program.Server.ServerReject.Gate reason)
        | Ok { Action = None } ->
            // Phase 2106 — not an answer, so it withdraws any pending question;
            // an answer on a node with no action addresses nothing.
            match BoundedDriver.ConfirmRoundTrip.inert ev session.Store with
            | Error reason ->
                session,
                Fuaran.Program.Server.ServerSession.rejected session (Fuaran.Program.Server.ServerReject.Gate reason)
            | Ok store ->
                let quiet = { session with Store = store }
                quiet, Fuaran.Program.Server.ServerSession.inert quiet
        | Ok { Action = Some resolvedAction } ->
            // Phase 2106 — the confirm round trip, as every bounded placement
            // runs it (`BoundedDriver.ConfirmRoundTrip`). The core's session
            // threads the store, so the pending questions ride there: out before
            // the core folds and re-resolves, back in after — and a refusal, at
            // the trust boundary or by the core's budget, leaves the session
            // exactly as it arrived, pending questions included.
            let pending, store = BoundedDriver.ConfirmRoundTrip.take session.Store

            // Phase 2198 — then the commits the event folds are flushed, each
            // write gated on its own (`BoundedDriver.CommitFlush`).
            let prepared =
                BoundedDriver.ConfirmRoundTrip.prepare session.Services.CanDispatch pending ev resolvedAction
                |> Result.bind (fun (action, standing) ->
                    BoundedDriver.CommitFlush.prepare session.Services.CanDispatch session.BaseTree ev action
                    |> Result.map (fun flushed -> flushed, standing))

            match prepared with
            | Error reason ->
                session,
                Fuaran.Program.Server.ServerSession.rejected session (Fuaran.Program.Server.ServerReject.Gate reason)
            | Ok(action, standing) ->
                let next, out = dispatch { session with Store = store } ev.NodeId action

                match out.Rejected with
                | Some _ -> session, out
                | None ->
                    { next with
                        Store =
                            BoundedDriver.ConfirmRoundTrip.put
                                (standing @ BoundedDriver.ConfirmRoundTrip.asked out.ClientEffects)
                                next.Store },
                    out

    /// Step the session with one untrusted inbound event, with `arm` deciding
    /// what a call action MEANS here: `stepWithDispatch` at
    /// `ServerSession.dispatchWith arm`.
    ///
    /// On a G1 rejection or a G2 budget breach the session is returned UNCHANGED
    /// with `Rejected = Some _` — default-deny by shape, no hang, no partial
    /// state, exactly as at the other placements.
    let stepWith
        (arm: HandlerArm<HandlerTally>)
        (session: ServerSession)
        (ev: LiveEvent)
        : ServerSession * ServerStepOutput =
        stepWithDispatch (Fuaran.Program.Server.ServerSession.dispatchWith arm) session ev

    /// `stepWith` at the plain handler arm.
    let step (session: ServerSession) (ev: LiveEvent) : ServerSession * ServerStepOutput =
        stepWith (Fuaran.Program.Server.ServerSession.directArm session.Services) session ev

    /// What a checked step leaves of the pending questions (Phase 3116). An
    /// EVENT breach — the `(None, _)` unit Program reports for the store the
    /// event's fold left — rolls the event back, so it neither answers nor
    /// withdraws a question: the questions pending when the event ARRIVED are
    /// put back, as a refusal leaves them. The bindings are Program's LAST
    /// CHECKED STATE, which is the arrival store when no handler committed
    /// during the event; a breach in a handler alone is that handler's
    /// rollback, and the event's questions move as they do for a halted one.
    let internal keepingQuestions
        (arrived: ServerSession)
        (breaches: (string option * InvariantBreach list) list)
        (next: ServerSession)
        : ServerSession =
        if breaches |> List.exists (fst >> Option.isNone) then
            let pending, _ = BoundedDriver.ConfirmRoundTrip.take arrived.Store
            let _, rest = BoundedDriver.ConfirmRoundTrip.take next.Store

            { next with
                Store = BoundedDriver.ConfirmRoundTrip.put pending rest }
        else
            next

    /// **`step`, with the program's declared invariants checked** as
    /// `ServerSession.dispatchChecked` checks them (Phase 3116): each handler
    /// the event reaches at its own phase boundary, and the store the event's
    /// fold leaves before the commit. A breach rolls back to the last checked
    /// state with no client effect; the pending questions are as the event
    /// found them (`keepingQuestions`). Beside the step, every breach by unit,
    /// as Program returns them. With nothing declared it is `step`.
    let stepChecked
        (invariants: Invariant<Binding<Fuaran.Core.JVal>, TreeOp<obj>> list)
        (session: ServerSession)
        (ev: LiveEvent)
        : ServerSession * ServerStepOutput * (string option * InvariantBreach list) list =
        let recorded = ResizeArray<string option * InvariantBreach list>()

        let dispatch (s: ServerSession) (nodeId: string) (action: Action<obj>) =
            let next, out, breaches =
                Fuaran.Program.Server.ServerSession.dispatchChecked invariants s nodeId action

            recorded.AddRange breaches
            next, out

        let next, out = stepWithDispatch dispatch session ev
        let breaches = List.ofSeq recorded
        keepingQuestions session breaches next, out, breaches

module Durable =

    let run
        (services: DurableServices)
        (invocation: string)
        (registry: ServerEffectRegistry)
        (resolve: string -> Result<Fuaran.Core.Table, Fuaran.Compute.EvalError>)
        (nodeId: string)
        (handler: Handler)
        (store: ServerStore)
        : DurableOutcome =
        Fuaran.Program.Server.Durable.run UiWitness.witness services invocation registry resolve nodeId handler store

    /// `run`, with the program's declared invariants checked at the handler's
    /// durable boundary (`Durable.runChecked`, Phase 3116): a breach performs
    /// nothing, journals no perform record and rolls the run back, and the
    /// breaches are returned beside the outcome. With nothing declared it is
    /// `run`.
    let runChecked
        (invariants: Invariant<Binding<Fuaran.Core.JVal>, TreeOp<obj>> list)
        (services: DurableServices)
        (invocation: string)
        (registry: ServerEffectRegistry)
        (resolve: string -> Result<Fuaran.Core.Table, Fuaran.Compute.EvalError>)
        (nodeId: string)
        (handler: Handler)
        (store: ServerStore)
        : DurableOutcome * InvariantBreach list =
        Fuaran.Program.Server.Durable.runChecked
            UiWitness.witness
            invariants
            services
            invocation
            registry
            OpPerformance.InMemory
            resolve
            nodeId
            handler
            store

    /// Step a server session with the durable interpreter behind its call
    /// actions, through the UI tier's event step.
    let step
        (services: DurableServices)
        (invocation: string)
        (session: ServerSession)
        (ev: LiveEvent)
        : ServerSession * ServerStepOutput =
        Fuaran.Program.Server.Durable.stepVia (fun arm s -> ServerSession.stepWith arm s ev) services invocation session

    /// `step`, with the program's declared invariants checked as
    /// `Durable.stepViaChecked` checks them (Phase 3116): the UI event step is
    /// handed the dispatch, which is what lets Program check the store the
    /// event's fold leaves. A handler that would breach at its durable boundary
    /// performs nothing and journals no perform record; an event breach rolls
    /// back to the last checked state with no client effect, the pending
    /// questions as the event found them. Beside the step, every breach by
    /// unit. With nothing declared it is `step`.
    let stepChecked
        (invariants: Invariant<Binding<Fuaran.Core.JVal>, TreeOp<obj>> list)
        (services: DurableServices)
        (invocation: string)
        (session: ServerSession)
        (ev: LiveEvent)
        : ServerSession * ServerStepOutput * (string option * InvariantBreach list) list =
        let next, out, breaches =
            Fuaran.Program.Server.Durable.stepViaChecked
                (fun dispatch s -> ServerSession.stepWithDispatch dispatch s ev)
                invariants
                services
                invocation
                session

        ServerSession.keepingQuestions session breaches next, out, breaches

module DurableControls =

    let run
        (services: DurableServices)
        (controls: ControlServices)
        (invocation: string)
        (registry: ServerEffectRegistry)
        (resolve: string -> Result<Fuaran.Core.Table, Fuaran.Compute.EvalError>)
        (nodeId: string)
        (handler: Handler)
        (store: ServerStore)
        : ControlledOutcome =
        Fuaran.Program.Server.DurableControls.run
            UiWitness.witness
            services
            controls
            invocation
            registry
            resolve
            nodeId
            handler
            store

    /// `run`, with the program's declared invariants checked at the handler's
    /// durable boundary under the controls (`DurableControls.runWithChecked`,
    /// Phase 3116), the two refusals meeting in Program's order. With nothing
    /// declared it is `run`.
    let runChecked
        (invariants: Invariant<Binding<Fuaran.Core.JVal>, TreeOp<obj>> list)
        (services: DurableServices)
        (controls: ControlServices)
        (invocation: string)
        (registry: ServerEffectRegistry)
        (resolve: string -> Result<Fuaran.Core.Table, Fuaran.Compute.EvalError>)
        (nodeId: string)
        (handler: Handler)
        (store: ServerStore)
        : ControlledOutcome * InvariantBreach list =
        Fuaran.Program.Server.DurableControls.runWithChecked
            UiWitness.witness
            invariants
            services
            controls
            invocation
            registry
            OpPerformance.InMemory
            resolve
            nodeId
            handler
            store

    /// Step a server session with the controls in force, through the UI tier's
    /// event step. A suspended session refuses the dispatch through its own G1
    /// gate and leaves the session value untouched.
    let step
        (services: DurableServices)
        (controls: ControlServices)
        (invocation: string)
        (session: ServerSession)
        (ev: LiveEvent)
        : ControlledStep =
        Fuaran.Program.Server.DurableControls.stepVia
            (fun arm s -> ServerSession.stepWith arm s ev)
            services
            controls
            invocation
            session

    /// `step`, with the program's declared invariants checked as
    /// `DurableControls.stepViaChecked` checks them (Phase 3116). A suspended
    /// session refuses at its own G1 gate before anything is checked, so no
    /// breach is returned; under a session that is not suspended each handler
    /// meets a control refusal and a breach in Program's order. An event breach
    /// leaves the pending questions as the event found them. With nothing
    /// declared it is `step`.
    let stepChecked
        (invariants: Invariant<Binding<Fuaran.Core.JVal>, TreeOp<obj>> list)
        (services: DurableServices)
        (controls: ControlServices)
        (invocation: string)
        (session: ServerSession)
        (ev: LiveEvent)
        : ControlledStep * (string option * InvariantBreach list) list =
        let stepped, breaches =
            Fuaran.Program.Server.DurableControls.stepViaChecked
                (fun dispatch s -> ServerSession.stepWithDispatch dispatch s ev)
                invariants
                services
                controls
                invocation
                session

        { stepped with
            Session = ServerSession.keepingQuestions session breaches stepped.Session },
        breaches
