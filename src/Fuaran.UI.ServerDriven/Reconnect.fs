namespace Fuaran.UI.ServerDriven

// ============================================================================
//  Reconnect — the connection registry both live transports share (Phase 2819).
//
//  Phase 1928 made a connection outlive the stream that opened it: when a stream
//  ends, the connection is DETACHED, not removed, and held for a reconnect
//  grace, so the reconnect that follows re-attaches to the session the client
//  had (`LiveConnection.Reattach`: replay, or one re-baseline). That machinery
//  was written for the SSE backend alone. Phase 2819 gives the WebSocket backend
//  the same reconnect, and moves the machinery down here so the two transports
//  run ONE registry rather than two copies of it:
//
//   - `LiveConnectionRegistry<'Conn>` — the thread-safe `key → connection` map,
//     with which stream (if any) holds each connection, the reconnect grace and
//     eviction. A stream that ends detaches only its OWN attachment, so it never
//     tears down a reconnect that replaced it. Generic in what a transport stores.
//   - `RelayChannel<'Queue>` — the channel a re-attachable connection is built
//     over: every frame goes to the queue of the stream currently attached, and a
//     re-attach swaps in a fresh queue and closes the old one, which ends any
//     stream still draining it.
//   - `LiveReconnect` — the vocabulary a reconnect is stated in: the tab id
//     (validated one way for both transports) and the key a connection is
//     registered under.
//
//  Server-only (timers, locks, a mutable map), so the file sits under
//  `#if !FABLE_COMPILER` — the core's idiom for code that must not reach the
//  client shim's transpile.
// ============================================================================

#if !FABLE_COMPILER

open System
open System.Collections.Generic
open System.Threading.Tasks

/// The reconnect vocabulary both live transports share (Phase 2819).
[<RequireQualifiedAccess>]
module LiveReconnect =
    /// The query parameter naming the tab a stream or socket belongs to
    /// (Phase 1928). A browser can set no header on an `EventSource` or a
    /// `WebSocket`, so the opening request carries it on the query.
    [<Literal>]
    let TabQueryParameter = "tab"

    /// How long a connection whose stream ended is held for a reconnect to
    /// re-attach to it: 30 seconds — comfortably past `EventSource`'s ~3 s
    /// reconnect delay and a brief network loss, short enough that an abandoned
    /// connection's memory is returned promptly.
    let DefaultGrace = TimeSpan.FromSeconds 30.0

    /// A raw tab id, checked: `Ok None` when the request named none, `Ok(Some t)`
    /// for 1–64 characters of `[A-Za-z0-9_-]`, `Error ()` for anything else (a
    /// repeated parameter included), which an endpoint refuses `400`.
    let parseTab (raw: string option) : Result<string option, unit> =
        let wellFormed (t: string) =
            t.Length >= 1
            && t.Length <= 64
            && t |> Seq.forall (fun c -> Char.IsAsciiLetterOrDigit c || c = '-' || c = '_')

        match raw with
        | None -> Ok None
        | Some t when wellFormed t -> Ok(Some t)
        | Some _ -> Error()

    /// The registry key of a connection: the cookie-bound id, scoped by the tab
    /// when the request names one. A minted id is 32 hex digits, so no tabless
    /// key can equal a tabbed one.
    let connectionKey (boundId: string) (tab: string option) : string =
        match tab with
        | None -> boundId
        | Some t -> boundId + "." + t

/// The channel a re-attachable connection is built over (Phase 1928, generic
/// since Phase 2819). Every frame is relayed to the queue of the stream currently
/// attached; a re-attach closes that queue and starts a fresh one (from `fresh`)
/// for the new stream, which ends any stream still draining the old one.
type RelayChannel<'Queue when 'Queue :> IFuaranLiveChannel>(fresh: unit -> 'Queue) =
    let sync = obj ()
    let mutable current = fresh ()

    /// Close the current queue and start a fresh one for a new stream; the
    /// fresh queue.
    let swap () =
        lock sync (fun () ->
            current.Close()
            current <- fresh ()
            current)

    /// The queue the attached stream drains.
    member _.Current = lock sync (fun () -> current)

    /// Re-attach `conn` — the connection built over THIS relay — to a new
    /// stream: under the connection's gate, swap in a fresh queue, then catch
    /// the client up from `lastSeq` (`LiveConnection.Reattach`: replay, or one
    /// re-baseline). Returns the fresh queue, for the new stream to drain. The
    /// queue is taken inside the gate, as it is swapped: a later re-attach swaps
    /// again and ends this stream, never shares it.
    member this.Reattach(conn: LiveConnection<'Model, 'Msg>, lastSeq: int) : 'Queue =
        this.Reattach(LiveHostConnection.ofLiveConnection conn, lastSeq)

    /// Phase 3119 — re-attach a host-supplied connection built over THIS relay:
    /// its `Reattach` handler is handed the swap as `attach`, to run under the
    /// host's own serialisation before it catches the client up. Returns the
    /// fresh queue. A handler that never calls `attach` is refused, since the
    /// new stream would otherwise drain a queue nothing pushes to.
    member _.Reattach(conn: LiveHostConnection, lastSeq: int) : 'Queue =
        let taken = ref None
        conn.Reattach lastSeq (fun () -> taken.Value <- Some(swap ()))

        match taken.Value with
        | Some queue -> queue
        | None -> invalidOp "the connection's Reattach handler did not call attach"

    interface IFuaranLiveChannel with
        member _.Push(frame) =
            lock sync (fun () -> current.Push frame)

        member _.Receive(h) = lock sync (fun () -> current.Receive h)
        member _.Close() = lock sync (fun () -> current.Close())

/// One registered connection and the stream (if any) holding it.
type internal RegistryEntry<'Conn>(conn: 'Conn, onEvict: unit -> unit) =
    member _.Conn = conn
    member _.OnEvict = onEvict
    /// The attached stream's identity; `None` while detached.
    member val Stream: obj option = None with get, set
    /// Bumped on every attach / detach, so a grace timer armed for an earlier
    /// detachment cannot evict a connection that has been re-attached since.
    member val Generation = 0L with get, set

/// The thread-safe `key → connection` map both live transports register their
/// connections in (Phase 152; stream attachment and reconnect grace, Phase 1928;
/// shared by both transports, Phase 2819 — see the file header). `'Conn` is what
/// a transport needs back from a connection; the registry never looks inside it.
///
/// This is the **single-instance** boundary made concrete: the map lives in this
/// process's memory. A multi-node host needs sticky sessions or a shared session
/// store — see `docs/SERVER_DRIVEN.md`.
[<Sealed>]
type LiveConnectionRegistry<'Conn>() =
    let sync = obj ()
    let entries = Dictionary<string, RegistryEntry<'Conn>>()
    let mutable grace = LiveReconnect.DefaultGrace

    /// Register `entry` under `key`; a different connection it replaces is evicted.
    let put (key: string) (entry: RegistryEntry<'Conn>) =
        let replaced =
            lock sync (fun () ->
                let previous =
                    match entries.TryGetValue key with
                    | true, e when not (obj.ReferenceEquals(e.Conn, entry.Conn)) -> Some e
                    | _ -> None

                entries[key] <- entry
                previous)

        replaced |> Option.iter (fun e -> e.OnEvict())

    /// Evict `key` if it is still detached from the detachment `generation`.
    let evictIfDetached (key: string) (generation: int64) =
        let evicted =
            lock sync (fun () ->
                match entries.TryGetValue key with
                | true, e when e.Stream.IsNone && e.Generation = generation ->
                    entries.Remove key |> ignore
                    Some e
                | _ -> None)

        evicted |> Option.iter (fun e -> e.OnEvict())

    /// Register (or replace) a connection no stream holds; it stays until
    /// removed. A connection it replaces is evicted. `onEvict` runs once, when
    /// this connection is removed for good.
    member _.Add(key: string, conn: 'Conn, onEvict: unit -> unit) = put key (RegistryEntry(conn, onEvict))

    /// Register a fresh connection with `stream` attached to it. A connection it
    /// replaces is evicted. `onEvict` runs once, when this connection is removed
    /// for good.
    member _.AddAttached(key: string, conn: 'Conn, stream: obj, onEvict: unit -> unit) =
        let entry = RegistryEntry(conn, onEvict)
        entry.Stream <- Some stream
        put key entry

    /// Register a fresh connection with `stream` attached to it only when no
    /// stream holds a connection under `key` (a detached one it replaces is
    /// evicted); whether it was registered. For a key another stream's
    /// connection may hold (a tabless one), where replacing it would end that
    /// stream.
    member _.TryAddAttached(key: string, conn: 'Conn, stream: obj, onEvict: unit -> unit) : bool =
        let outcome =
            lock sync (fun () ->
                match entries.TryGetValue key with
                | true, e when e.Stream.IsSome -> None
                | found, previous ->
                    let entry = RegistryEntry(conn, onEvict)
                    entry.Stream <- Some stream
                    entries[key] <- entry
                    Some(if found then Some previous else None))

        match outcome with
        | Some replaced ->
            replaced |> Option.iter (fun e -> e.OnEvict())
            true
        | None -> false

    /// The connection registered under `key`, attached or inside its grace.
    member _.TryGet(key: string) : 'Conn option =
        lock sync (fun () ->
            match entries.TryGetValue key with
            | true, e -> Some e.Conn
            | _ -> None)

    /// Deregister a connection now, ending its lifetime (its `onEvict`).
    member _.Remove(key: string) =
        let removed =
            lock sync (fun () ->
                match entries.TryGetValue key with
                | true, e ->
                    entries.Remove key |> ignore
                    Some e
                | _ -> None)

        removed |> Option.iter (fun e -> e.OnEvict())

    /// Number of registered connections — attached, or detached and inside
    /// their reconnect grace.
    member _.Count = lock sync (fun () -> entries.Count)

    /// How long a connection whose stream ended is held for a reconnect to
    /// re-attach to it (default `LiveReconnect.DefaultGrace`). `TimeSpan.Zero`
    /// evicts a connection the moment its stream ends. Applies to detachments
    /// from the time it is set.
    member _.ReconnectGrace
        with get () = grace
        and set (value: TimeSpan) =
            if value < TimeSpan.Zero then
                raise (ArgumentOutOfRangeException("value", "ReconnectGrace cannot be negative"))

            grace <- value

    /// Attach `stream` to the connection registered under `key`, when
    /// `canReattach` admits it. A connection another stream still holds is taken
    /// over only when `allowTakeover` (the request named its own tab, so it cannot
    /// be another tab's stream); otherwise `None`, and the caller opens a fresh
    /// connection.
    member _.TryReattach(key: string, stream: obj, allowTakeover: bool, canReattach: 'Conn -> bool) : 'Conn option =
        lock sync (fun () ->
            match entries.TryGetValue key with
            | true, e when (e.Stream.IsNone || allowTakeover) && canReattach e.Conn ->
                e.Stream <- Some stream
                e.Generation <- e.Generation + 1L
                Some e.Conn
            | _ -> None)

    /// `stream` ended. If it still holds `key`, the connection is detached and
    /// evicted after `ReconnectGrace` unless a reconnect re-attaches first. A
    /// stream that no longer holds it (taken over, replaced, removed) detaches
    /// nothing.
    member _.Detach(key: string, stream: obj) =
        let detached =
            lock sync (fun () ->
                match entries.TryGetValue key with
                | true, e when e.Stream |> Option.exists (fun s -> obj.ReferenceEquals(s, stream)) ->
                    e.Stream <- None
                    e.Generation <- e.Generation + 1L
                    Some(e.Generation, grace)
                | _ -> None)

        match detached with
        | Some(generation, wait) when wait <= TimeSpan.Zero -> evictIfDetached key generation
        | Some(generation, wait) ->
            Task.Delay(wait).ContinueWith(fun (_: Task) -> evictIfDetached key generation)
            |> ignore
        | None -> ()

#endif
