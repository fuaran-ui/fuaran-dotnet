namespace Fuaran.UI.ServerDriven

open Fuaran.ClientEffects
open Fuaran.UI.ServerDriven.Validation
#if !FABLE_COMPILER
open System.Threading
open Fuaran.UI.ServerDriven.Driver
#endif

// ============================================================================
//  IFuaranLiveChannel — the transport seam (Phase 152, Track D; Phase 3271).
//
//  The server-driven session (`RemoteSession` over `Fuaran.MVU.Remote.Session`)
//  pushes server→client `Frame`s through this seam and receives client→server
//  `LiveEvent`s from it. NO transport type leaks into the core — the session
//  only ever sees this interface (the "six portability rules" posture applied
//  to the live channel). SSE+POST and WebSocket each implement this one
//  interface; the diff → lower → patch → DOM loop is transport-blind.
//
//  The seam is **per-connection** (one channel = one live connection). A
//  multiplexing backend (the ASP.NET SSE+POST / WebSocket packages) owns the
//  connection registry (`Reconnect.fs`) above this seam.
//
//  `Frame.Seq` carries the outbound view frame number assigned by
//  `Fuaran.MVU.Remote.Session` (mapped once via `RemoteFrame.toWireFrame` in
//  `RemoteSession.fs`): the SSE backend sets the `id:` field to it so
//  `EventSource` replays `Last-Event-ID`, and the WebSocket backend reconnects
//  with `lastSeq`. Sequence numbering, the inbound fixed ring, and reconnect
//  resync belong solely to `Fuaran.MVU.Remote.Session` (Phase 3271).
// ============================================================================

/// A server→client push frame: the patches or client effects produced for one
/// outbound frame, tagged with the remote session's view frame sequence.
type Frame =
    { Seq: int
      Patches: DomPatch list
      Effects: ClientEffect list }

/// The transport seam. A backend implements `Push` (server→client) and surfaces
/// inbound `LiveEvent`s to the handler registered via `Receive`.
type IFuaranLiveChannel =
    /// Send a frame to the connected client.
    abstract Push: frame: Frame -> unit
    /// Register the handler the transport invokes for each inbound client event.
    abstract Receive: handler: (LiveEvent -> unit) -> unit
    /// Tear the connection down.
    abstract Close: unit -> unit

/// In-memory reference channel — the headlessly-testable implementation the
/// SSE+POST / WebSocket backends specialise. `Pushed` records every frame sent
/// to the client (assert against it); `Send` simulates an inbound client event.
type InMemoryChannel() =
    let pushed = ResizeArray<Frame>()
    let mutable handler: (LiveEvent -> unit) option = None
    let mutable closed = false

    /// Every frame pushed to the client, in order.
    member _.Pushed: Frame list = List.ofSeq pushed

    /// True once `Close` has been called.
    member _.Closed = closed

    /// Simulate an inbound client→server event (what a real transport's POST /
    /// WS-message receiver would deliver to the registered handler).
    member _.Send(ev: LiveEvent) =
        match handler with
        | Some h -> h ev
        | None -> ()

    interface IFuaranLiveChannel with
        member _.Push(frame) = pushed.Add frame
        member _.Receive(h) = handler <- Some h
        member _.Close() = closed <- true

#if !FABLE_COMPILER
// ─── Phase 3119 / Phase 3190 — a connection the host supplies ───────────────
//
// Both transports open a `RemoteSession` from a `LiveSession` by default
// (Phase 3271). A host that runs its own loop supplies a `LiveHostConnection`
// instead: the transport still makes every check it makes for a built-in
// session — the signed connection token, the tab binding, the inbound byte
// cap, the guarded parse, the re-attach within the reconnect grace — and hands
// what passes them to the host's two handlers. `RemoteSession.ToHostConnection`
// presents the built-in remote session as a `LiveHostConnection`, so each
// transport has one body.

/// What a host-supplied connection answers an inbound event with.
[<RequireQualifiedAccess>]
type LiveAdmission =
    /// The connection took the event: stepped it, or queued it for its own loop.
    | Accepted
    /// The connection would not take it (its queue is full). The transport tells
    /// the client: the event-stream transport answers the POST `429`, the
    /// WebSocket transport closes the socket with `1013` (try again later), and
    /// the connection stays registered for the client's reconnect.
    | Refused

/// What a transport hands the host when it opens a connection for a request
/// whose checks passed.
type LiveConnectionRequest =
    {
        /// The principal the request resolved to, which the connection token
        /// binds; the same value `ResolvePrincipal` answered.
        Principal: string
        /// The key the connection is registered under: the token-bound id,
        /// scoped by the tab when the request named one.
        Key: string
        /// The channel to push frames through. It outlives the stream that
        /// opened it: a reconnect re-attaches a new stream to it.
        Channel: IFuaranLiveChannel
        /// The last-applied `Frame.Seq` the client reported. `Some` means the
        /// client holds a document from a session this connection is not (its
        /// own was evicted, or another stream holds it), so the connection
        /// should re-baseline it with a full-document frame.
        LastSeq: int option
        /// Cancelled when the registry evicts the connection for good: after
        /// its reconnect grace ran out, or when it was replaced or removed.
        Lifetime: CancellationToken
    }

/// A connection the host supplies: the two handlers the transport calls once
/// an inbound request has passed every check.
type LiveHostConnection =
    {
        /// One inbound event, already token-verified, tab-routed, under the
        /// byte cap and parsed. Called on the request's thread; events of one
        /// connection may arrive concurrently.
        Handle: LiveEvent -> LiveAdmission
        /// A stream re-attached to this connection within the reconnect grace,
        /// carrying the client's last-applied sequence. The handler must call
        /// `attach` exactly once, under whatever serialises its own pushes, and
        /// then catch the client up on the channel: the frames it missed, or one
        /// full-document frame. `attach` points the channel at the new stream,
        /// so a frame pushed before it goes to the old one.
        Reattach: int -> (unit -> unit) -> unit
    }

/// The host's connection factory: answers the connection for one request. It
/// may await; a factory that never answers ends with its request.
type LiveHostConnectionFactory = LiveConnectionRequest -> Async<LiveHostConnection>

/// Phase 3190 — why a host declined to open a connection. The set is closed:
/// a transport maps each case to its HTTP status and writes nothing else to
/// the response, so the refusal reveals only its class.
[<RequireQualifiedAccess>]
type LiveOpenRefusal =
    /// The caller is not known (HTTP 401 Unauthorized).
    | Unauthenticated
    /// The caller is not allowed (HTTP 403 Forbidden).
    | Forbidden
    /// The thing asked for does not exist (HTTP 404 Not Found).
    | NotFound
    /// The host is busy or at capacity (HTTP 503 Service Unavailable).
    | Busy

[<RequireQualifiedAccess>]
module LiveOpenRefusal =
    /// The HTTP status code this refusal maps to on both live transports.
    let statusCode (refusal: LiveOpenRefusal) : int =
        match refusal with
        | LiveOpenRefusal.Unauthenticated -> 401
        | LiveOpenRefusal.Forbidden -> 403
        | LiveOpenRefusal.NotFound -> 404
        | LiveOpenRefusal.Busy -> 503

/// Phase 3190 — a host connection factory that may decline to open a
/// connection with one of the closed `LiveOpenRefusal` reasons instead of
/// throwing. Additive beside `LiveHostConnectionFactory`.
type LiveHostConnectionOpener = LiveConnectionRequest -> Async<Result<LiveHostConnection, LiveOpenRefusal>>

[<RequireQualifiedAccess>]
module LiveHostConnection =
    /// Start `factory` for `request` and await it without holding the caller
    /// past `aborted`: `None` when `aborted` fires first. A factory that throws
    /// faults the returned task.
    let start
        (aborted: CancellationToken)
        (factory: LiveHostConnectionFactory)
        (request: LiveConnectionRequest)
        : System.Threading.Tasks.Task<LiveHostConnection option> =
        startUnlessAborted aborted (fun () -> factory request)

    /// Phase 3190 — start a refusing `opener` for `request` and await it
    /// without holding the caller past `aborted`: `None` when `aborted` fires
    /// first. A factory that throws faults the returned task.
    let tryStart
        (aborted: CancellationToken)
        (opener: LiveHostConnectionOpener)
        (request: LiveConnectionRequest)
        : System.Threading.Tasks.Task<Result<LiveHostConnection, LiveOpenRefusal> option> =
        startUnlessAborted aborted (fun () -> opener request)
#endif
