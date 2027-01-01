namespace Fuaran.UI.Program.Server

// ============================================================================
//  The server placement's pre-Phase-1896 names, at the UI witness.
//
//  Part of the `Fuaran.UI.Program.Server` adapter package (Phase 1896 wrote
//  it, Phase 1897 made it a package). As in the client-side
//  aliases: open this namespace AFTER `Fuaran.Program.Server`, because a module
//  here and a core module of the same name are searched latest-opened first.
// ============================================================================

open Fuaran.Core
open Fuaran.ClientEffects
open Fuaran.Compute
open Fuaran.UI.Types
open Fuaran.UI.Ops.Types
open Fuaran.UI.Renderer.BindingResolver
open Fuaran.UI.ServerDriven
open Fuaran.UI.OpStream.Abstractions
open Fuaran.Program.Bounded
open Fuaran.Program.Server
open Fuaran.UI.Program

type ServerStore = Fuaran.Program.Server.ServerStore<Node<obj>, BindingSources>

type HandlerStage = Fuaran.Program.Server.HandlerStage<Action<obj>, TreeOp<obj>>

type Handler = Fuaran.Program.Server.Handler<Action<obj>, TreeOp<obj>>

type HandlerOutcome = Fuaran.Program.Server.HandlerOutcome<Node<obj>, BindingSources, TreeOp<obj>, ClientEffect>

type HandlerTally = Fuaran.Program.Server.HandlerTally<Node<obj>, TreeOp<obj>>

type HandlerReport = Fuaran.Program.Server.HandlerReport<TreeOp<obj>>

type ServerServices =
    Fuaran.Program.Server.ServerServices<
        Node<obj>,
        Action<obj>,
        Binding<JVal>,
        BindingSources,
        TreeOp<obj>,
        ClientEffect
     >

type ServerSession =
    Fuaran.Program.Server.ServerSession<Node<obj>, Action<obj>, Binding<JVal>, BindingSources, TreeOp<obj>, ClientEffect>

type ServerReject = Fuaran.Program.Server.ServerReject<Validation.RejectReason>

type ServerStepOutput =
    Fuaran.Program.Server.ServerStepOutput<Node<obj>, TreeOp<obj>, ClientEffect, Validation.RejectReason>

type DurableOutcome = Fuaran.Program.Server.DurableOutcome<Node<obj>, BindingSources, TreeOp<obj>, ClientEffect>

type ControlledOutcome = Fuaran.Program.Server.ControlledOutcome<Node<obj>, BindingSources, TreeOp<obj>, ClientEffect>

type ControlledStep =
    Fuaran.Program.Server.ControlledStep<
        Node<obj>,
        Action<obj>,
        Binding<JVal>,
        BindingSources,
        TreeOp<obj>,
        ClientEffect,
        Validation.RejectReason
     >

module Handler =

    let run
        (registry: ServerEffectRegistry)
        (resolve: string -> Result<Table, EvalError>)
        (nodeId: string)
        (handler: Handler)
        (store: ServerStore)
        : HandlerOutcome =
        Fuaran.Program.Server.Handler.run UiWitness.witness registry resolve nodeId handler store

module HandlerWire =

    let encodeEffect (effect: ServerEffect<TreeOp<obj>>) : Result<JVal, WireRefusal> =
        Fuaran.Program.Server.HandlerWire.encodeEffect UiWitness.witness effect

    let decodeEffect (value: JVal) : Result<ServerEffect<TreeOp<obj>>, WireRefusal> =
        Fuaran.Program.Server.HandlerWire.decodeEffect UiWitness.witness value

    let encodeStage (stage: HandlerStage) : Result<JVal, WireRefusal> =
        Fuaran.Program.Server.HandlerWire.encodeStage UiWitness.witness stage

    let decodeStage (value: JVal) : Result<HandlerStage, WireRefusal> =
        Fuaran.Program.Server.HandlerWire.decodeStage UiWitness.witness value

    let encodeHandlerJson (handler: Handler) : Result<JVal, WireRefusal> =
        Fuaran.Program.Server.HandlerWire.encodeHandlerJson UiWitness.witness handler

    let encodeHandler (handler: Handler) : Result<string, WireRefusal> =
        Fuaran.Program.Server.HandlerWire.encodeHandler UiWitness.witness handler

    let decodeHandlerJson (value: JVal) : Result<Handler, WireRefusal> =
        Fuaran.Program.Server.HandlerWire.decodeHandlerJson UiWitness.witness value

    let decodeHandler (json: string) : Result<Handler, WireRefusal> =
        Fuaran.Program.Server.HandlerWire.decodeHandler UiWitness.witness json

    let replayReasons (query: QueryPosture) (handler: Handler) : ReplayReason list =
        Fuaran.Program.Server.HandlerWire.replayReasons query UiWitness.witness handler

    let replaySafety (query: QueryPosture) (handler: Handler) : ReplaySafety =
        Fuaran.Program.Server.HandlerWire.replaySafety query UiWitness.witness handler

    let encodeReportJson (report: HandlerReport) : Result<JVal, WireRefusal> =
        Fuaran.Program.Server.HandlerWire.encodeReportJson UiWitness.witness report

    let encodeReport (report: HandlerReport) : Result<string, WireRefusal> =
        Fuaran.Program.Server.HandlerWire.encodeReport UiWitness.witness report

    let decodeReportJson (value: JVal) : Result<HandlerReport, WireRefusal> =
        Fuaran.Program.Server.HandlerWire.decodeReportJson UiWitness.witness value

    let decodeReport (json: string) : Result<HandlerReport, WireRefusal> =
        Fuaran.Program.Server.HandlerWire.decodeReport UiWitness.witness json

module ServerServices =

    let create: ServerServices =
        Fuaran.Program.Server.ServerServices.create UiWitness.witness

    let createPermissive: ServerServices =
        Fuaran.Program.Server.ServerServices.createPermissive UiWitness.witness

module ServerDemanded =

    let ofHandler (handler: Handler) : DemandedProjection =
        Fuaran.Program.Server.ServerDemanded.ofHandler UiWitness.demandWitness handler

    let ofHandlers (handlers: Handler seq) : DemandedProjection =
        Fuaran.Program.Server.ServerDemanded.ofHandlers UiWitness.demandWitness handlers

    let reachable (handlers: Map<string, Handler>) (root: Node<obj>) : Handler list =
        Fuaran.Program.Server.ServerDemanded.reachable (UiWitness.demandWitnessIn root) handlers root

    let ofTreeAndHandlers (handlers: Map<string, Handler>) (root: Node<obj>) : DemandedProjection =
        Fuaran.Program.Server.ServerDemanded.ofTreeAndHandlers (UiWitness.demandWitnessIn root) handlers root

    let ofTreeHandlersAndRegistry
        (registry: ServerEffectRegistry)
        (handlers: Map<string, Handler>)
        (root: Node<obj>)
        : DemandedProjection =
        Fuaran.Program.Server.ServerDemanded.ofTreeHandlersAndRegistry
            (UiWitness.demandWitnessIn root)
            registry
            handlers
            root

    // `binding` and `check` are the core's own (Program 0.19.0, Phase 2905):
    // `None` and `BindingCheck.Neither` keep an unbound pair byte for byte.
    let sign
        (sink: IAttestationSink)
        (binding: EnvelopeBinding option)
        (handlers: Map<string, Handler>)
        (root: Node<obj>)
        : Result<SignedEnvelope, SignRefusal> =
        Fuaran.Program.Server.ServerDemanded.sign (UiWitness.demandWitnessIn root) sink binding handlers root

    let verify
        (crypto: IClaimSignatureVerifier)
        (key: KeyDirectoryEntry option)
        (check: BindingCheck)
        (handlers: Map<string, Handler>)
        (root: Node<obj>)
        (signed: SignedEnvelope)
        : Async<Result<VerifiedEnvelope, VerifyRefusal>> =
        Fuaran.Program.Server.ServerDemanded.verify
            (UiWitness.demandWitnessIn root)
            (UiWitness.claimVerifier crypto)
            key
            check
            handlers
            root
            signed

    let signWithRegistry
        (sink: IAttestationSink)
        (binding: EnvelopeBinding option)
        (registry: ServerEffectRegistry)
        (handlers: Map<string, Handler>)
        (root: Node<obj>)
        : Result<SignedEnvelope, SignRefusal> =
        Fuaran.Program.Server.ServerDemanded.signWithRegistry
            (UiWitness.demandWitnessIn root)
            sink
            binding
            registry
            handlers
            root

    let verifyWithRegistry
        (crypto: IClaimSignatureVerifier)
        (key: KeyDirectoryEntry option)
        (check: BindingCheck)
        (registry: ServerEffectRegistry)
        (handlers: Map<string, Handler>)
        (root: Node<obj>)
        (signed: SignedEnvelope)
        : Async<Result<VerifiedEnvelope, VerifyRefusal>> =
        Fuaran.Program.Server.ServerDemanded.verifyWithRegistry
            (UiWitness.demandWitnessIn root)
            (UiWitness.claimVerifier crypto)
            key
            check
            registry
            handlers
            root
            signed

module Replay =

    let admit (query: QueryPosture) (mode: ReplayMode) (policy: ReplayPolicy) (handler: Handler) : ReplayDecision =
        Fuaran.Program.Server.Replay.admit query UiWitness.witness mode policy handler

    let admitAll
        (query: QueryPosture)
        (mode: ReplayMode)
        (policy: ReplayPolicy)
        (handlers: Handler seq)
        : (string * ReplayDecision) list =
        Fuaran.Program.Server.Replay.admitAll query UiWitness.witness mode policy handlers

    let postureOf (query: QueryPosture) (handler: Handler) : ReplayPosture =
        Fuaran.Program.Server.Replay.postureOf query UiWitness.witness handler

    let withPostures
        (query: QueryPosture)
        (handlers: Handler seq)
        (projection: DemandedProjection)
        : DemandedProjection =
        Fuaran.Program.Server.Replay.withPostures query UiWitness.witness handlers projection

    /// The demanded projection of a tree (`ServerDemanded.ofTreeAndHandlers`,
    /// the DEMAND view) with each handler that demand reaches given its replay
    /// posture, read through the FOLD view as `postureOf` reads it (D27). The
    /// core's one call takes a single witness for both halves, so it is
    /// composed here from the core's own steps, over one reachability.
    let ofTreeAndHandlers
        (query: QueryPosture)
        (handlers: Map<string, Handler>)
        (root: Node<obj>)
        : DemandedProjection =
        ServerDemanded.ofTreeAndHandlers handlers root
        |> withPostures query (ServerDemanded.reachable handlers root)

module Harvest =

    /// The document for a program: `Replay.ofTreeAndHandlers` with each
    /// reached handler's undo posture joined on, published. The demand reads
    /// the demand view and both postures the fold view (D27).
    let ofProgram (query: QueryPosture) (handlers: Map<string, Handler>) (root: Node<obj>) : HarvestedDemand =
        Replay.ofTreeAndHandlers query handlers root
        |> Undo.withPostures query UiWitness.witness (ServerDemanded.reachable handlers root)
        |> Fuaran.Program.Server.Harvest.publish

    /// The document for a registration alone: `ServerDemanded.ofHandlers` (the
    /// tree-free demand view, which still sees a confirm's continuations) with
    /// both postures joined on through the fold view (D27).
    let ofRegistration (query: QueryPosture) (handlers: Handler seq) : HarvestedDemand =
        ServerDemanded.ofHandlers handlers
        |> Replay.withPostures query handlers
        |> Undo.withPostures query UiWitness.witness handlers
        |> Fuaran.Program.Server.Harvest.publish
