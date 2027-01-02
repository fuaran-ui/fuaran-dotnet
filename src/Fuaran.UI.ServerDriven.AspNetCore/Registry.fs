namespace Fuaran.UI.ServerDriven.AspNetCore

open System
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.Validation

// ============================================================================
//  Connection registry (Phase 152, Track D — SSE+POST backend).
//
//  The multiplexing layer above the per-connection `IFuaranLiveChannel` seam:
//  a thread-safe `connId → connection` map so the POST endpoint can route an
//  inbound event to the right live session, and the GET-stream handler can
//  deregister on disconnect. `ILiveConnection` erases the connection's
//  `'Model` / `'Msg` so connections of different app shapes share one registry.
//
//  This is the **single-instance** boundary made concrete: the map lives in this
//  process's memory. A multi-node host needs sticky sessions (route a connId's
//  events to the owning node) or a shared store (rehydrate the session on any
//  node) — see `docs/SERVER_DRIVEN.md`.
//
//  ── Stream attachment (Phase 1928) ──────────────────────────────────────────
//  A connection outlives the SSE stream that opened it. When a stream ends —
//  the client dropped, a write failed, or the bounded queue closed it on
//  purpose (Phase 212) — the connection is DETACHED, not removed, and held for
//  `ReconnectGrace`, so the `EventSource` reconnect that follows (carrying
//  `Last-Event-ID`) re-attaches to the session the client had and replays what
//  it missed. A connection still detached when the grace runs out is evicted:
//  removed, its channel closed and its lifetime ended. The registry records
//  which stream holds each connection, so a stream that ends detaches only its
//  OWN attachment and never tears down a reconnect that replaced it.
//
//  Since Phase 2819 that machinery — the registry, the relay a re-attaching
//  stream swaps, the tab key — lives in the core (`Fuaran.UI.ServerDriven`,
//  `Reconnect.fs`), and the WebSocket backend registers its connections in the
//  same registry type. What stays here is the SSE backend's own surface over it.
// ============================================================================

/// The type-erased connection handle the registry stores.
type ILiveConnection =
    /// Route an inbound event into the connection's driver.
    abstract Handle: LiveEvent -> unit
    /// Replay frames newer than the client's last-applied sequence (reconnect).
    abstract Resync: int -> unit
    /// The connection's channel (for the stream handler to drain + close).
    abstract Channel: SseChannel

/// Phase 1928 — what the stream handler needs to re-attach a new stream to a
/// registered connection, and (Phase 3119) what the event handler needs to
/// tell the client its event was refused. Internal: hosts see `ILiveConnection`
/// unchanged.
type internal IReattachable =
    /// Point the connection at a fresh frame queue and catch the client up from
    /// its last-applied sequence (replay, or re-baseline — never a partial
    /// replay). Returns that queue, for the new stream to drain.
    abstract Reattach: lastSeq: int -> SseChannel
    /// Hand one inbound event to the connection; whether it took it.
    abstract Admit: LiveEvent -> LiveAdmission

[<AutoOpen>]
module LiveConnectionHandle =
    /// Erase a typed `RemoteSession` + its `SseChannel` to an `ILiveConnection`.
    let toHandle (session: RemoteSession<'Model, 'Msg>) (channel: SseChannel) : ILiveConnection =
        { new ILiveConnection with
            member _.Handle ev = session.Handle ev |> ignore
            member _.Resync lastSeq = session.Reattach(lastSeq, ignore)
            member _.Channel = channel }

    /// Phase 1928 — erase a connection built over a `RelayChannel` to a handle a
    /// reconnecting stream can re-attach to. Since Phase 3119 / Phase 3271 the
    /// connection is `LiveHostConnection` (including `RemoteSession.ToHostConnection`),
    /// and `resync` is what `ILiveConnection.Resync` does for it.
    let internal toReattachableHandle
        (conn: LiveHostConnection)
        (resync: int -> unit)
        (relay: RelayChannel<SseChannel>)
        : ILiveConnection =
        { new ILiveConnection with
            member _.Handle ev = conn.Handle ev |> ignore
            member _.Resync lastSeq = resync lastSeq
            member _.Channel = relay.Current
          interface IReattachable with
              member _.Reattach lastSeq = relay.Reattach(conn, lastSeq)
              member _.Admit ev = conn.Handle ev }

/// Thread-safe `connId → ILiveConnection` map, with the Phase 1928 stream
/// attachment and reconnect grace (see the file header). Since Phase 2819 the
/// machinery is the core's `LiveConnectionRegistry`, which the WebSocket backend
/// registers its connections in too; this type keeps the SSE backend's surface.
type ConnectionRegistry() =
    let inner = LiveConnectionRegistry<ILiveConnection>()

    /// Default `ReconnectGrace`: 30 seconds (`LiveReconnect.DefaultGrace`).
    static member DefaultReconnectGrace = LiveReconnect.DefaultGrace

    /// Register (or replace) a connection. A connection it replaces is evicted.
    member _.Add(connId: string, conn: ILiveConnection) = inner.Add(connId, conn, ignore)

    member _.TryGet(connId: string) : ILiveConnection option = inner.TryGet connId

    /// Deregister a connection now, ending its stream (if one is attached) and
    /// its lifetime.
    member _.Remove(connId: string) = inner.Remove connId

    /// Number of registered connections — attached, or detached and inside
    /// their reconnect grace.
    member _.Count = inner.Count

    /// Phase 1928 — how long a connection whose stream ended is held for a
    /// reconnect to re-attach to it (default `DefaultReconnectGrace`).
    /// `TimeSpan.Zero` evicts a connection the moment its stream ends. Applies
    /// to detachments from the time it is set.
    member _.ReconnectGrace
        with get () = inner.ReconnectGrace
        and set (value: TimeSpan) = inner.ReconnectGrace <- value

    /// Register a fresh connection with `stream` attached to it. `onEvict` runs
    /// once, when the connection is removed for good.
    member internal _.AddAttached(connId: string, conn: ILiveConnection, stream: obj, onEvict: unit -> unit) =
        inner.AddAttached(connId, conn, stream, onEvict)

    /// Attach `stream` to the re-attachable connection registered under
    /// `connId`. A connection another stream still holds is taken over only when
    /// `allowTakeover` (the request named its own tab, so it cannot be another
    /// tab's stream); otherwise `None` and the caller opens a fresh connection.
    member internal _.TryReattach(connId: string, stream: obj, allowTakeover: bool) : IReattachable option =
        inner.TryReattach(connId, stream, allowTakeover, (fun c -> c :? IReattachable))
        |> Option.map (fun c -> c :?> IReattachable)

    /// `stream` ended. If it still holds `connId`, the connection is detached
    /// and evicted after `ReconnectGrace` unless a reconnect re-attaches first.
    /// A stream that no longer holds it (taken over, replaced, removed) detaches
    /// nothing.
    member internal _.Detach(connId: string, stream: obj) = inner.Detach(connId, stream)
