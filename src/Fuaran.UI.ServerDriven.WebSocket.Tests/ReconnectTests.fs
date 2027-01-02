module Fuaran.UI.ServerDriven.WebSocket.Tests.ReconnectTests

// ─── Phase 2819: a WebSocket reconnect re-attaches to its session ──────────
//
// Driven through the WebSocket backend's own token and upgrade
// `RequestDelegate`s against `DefaultHttpContext`s whose upgrade hands the
// handler a `WebSocket` — the server end of an in-memory socket pair, the test
// holding the client end — so what is under test is the shipped endpoint glue
// and its two loops, not a re-statement of them. The pair passes whole messages
// through in-process queues: no socket, file or process is touched, so the
// suite stays in the pure lane. Every wait is a bounded,
// awaited signal that holds no thread (`AsyncFactoryTests.within`, the Phase
// 2497 rule); the one exception is the registry's own eviction timer, which has
// no signal to await and is re-read on an awaited timer instead.

#nowarn "44" // `Action.Dispatch` is in-process-only (Phase 1152); this suite is in-process.

open System
open System.Collections.Concurrent
open System.Net.WebSockets
open System.Text
open System.Text.Json
open System.Threading
open System.Threading.Channels
open System.Threading.Tasks
open Expecto
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Http.Features
open Microsoft.AspNetCore.Routing
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.Driver
open Fuaran.UI.ServerDriven.WebSocket.Endpoints
open Fuaran.UI.ServerDriven.WebSocket.Tests.AsyncFactoryTests

type Msg = | Click

let private view (count: int) : Node<Msg> =
    Fuaran.dashboard
        "root"
        { Defaults.dashboard<Msg> with
            Children =
                [ Fuaran.button
                      "go"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Dispatch Click) }
                  Fuaran.markdown "status" (string count) ] }

let private render (n: Node<Msg>) = $"<f id='{n.Id}'/>"

/// One end of an in-memory WebSocket pair: each `SendAsync` is delivered to the
/// peer's inbox as one fragment, and `ReceiveAsync` reads its own inbox in order
/// (a fragment longer than the caller's buffer is handed over in parts). A
/// `CloseOutputAsync` or `Abort` ends the peer's inbox, which the peer reads as
/// a close; `CloseOutputAsync` also hands the peer its status, which the peer
/// reports as its `CloseStatus` (Phase 3119). Cancelling a pending receive
/// throws, as a real socket's does. Shared with `HostConnectionTests.fs`.
type MemorySocket() =
    inherit WebSocket()
    let inbox = Channel.CreateUnbounded<byte[] * WebSocketMessageType * bool>()
    let mutable peer: MemorySocket option = None
    let mutable state = WebSocketState.Open
    let mutable closeStatus = Nullable<WebSocketCloseStatus>()
    // The unread rest of a fragment the caller's buffer could not hold.
    let mutable rest: (byte[] * int * WebSocketMessageType * bool) option = None

    member _.Deliver(fragment: byte[] * WebSocketMessageType * bool) =
        inbox.Writer.TryWrite fragment |> ignore

    member _.EndInbox() = inbox.Writer.TryComplete() |> ignore

    member this.ClosedBy(status: WebSocketCloseStatus) =
        closeStatus <- Nullable status
        this.EndInbox()

    member _.Connect(other: MemorySocket) = peer <- Some other

    override _.CloseStatus = closeStatus
    override _.CloseStatusDescription = null
    override _.State = state
    override _.SubProtocol = null

    override _.Abort() =
        state <- WebSocketState.Aborted
        peer |> Option.iter (fun p -> p.EndInbox())

    override _.CloseOutputAsync(status: WebSocketCloseStatus, _: string, _: CancellationToken) =
        state <- WebSocketState.CloseSent
        peer |> Option.iter (fun p -> p.ClosedBy status)
        Task.CompletedTask

    override this.CloseAsync(status: WebSocketCloseStatus, description: string, ct: CancellationToken) =
        this.CloseOutputAsync(status, description, ct)

    override _.Dispose() = ()

    override _.SendAsync
        (buffer: ArraySegment<byte>, kind: WebSocketMessageType, endOfMessage: bool, ct: CancellationToken)
        =
        ct.ThrowIfCancellationRequested()
        peer |> Option.iter (fun p -> p.Deliver(buffer.ToArray(), kind, endOfMessage))
        Task.CompletedTask

    override _.ReceiveAsync(buffer: ArraySegment<byte>, ct: CancellationToken) : Task<WebSocketReceiveResult> =
        task {
            let! fragment =
                match rest with
                | Some pending ->
                    rest <- None
                    Task.FromResult(Some pending)
                | None ->
                    task {
                        let! more = inbox.Reader.WaitToReadAsync(ct).AsTask()

                        match more, inbox.Reader.TryRead() with
                        | true, (true, (bytes, kind, eom)) -> return Some(bytes, 0, kind, eom)
                        | _ -> return None
                    }

            match fragment with
            | None -> return WebSocketReceiveResult(0, WebSocketMessageType.Close, true)
            | Some(bytes, offset, kind, eom) ->
                let count = min (bytes.Length - offset) buffer.Count
                Array.blit bytes offset (nonNull buffer.Array) buffer.Offset count

                if offset + count < bytes.Length then
                    rest <- Some(bytes, offset + count, kind, eom)
                    return WebSocketReceiveResult(count, kind, false)
                else
                    return WebSocketReceiveResult(count, kind, eom)
        }

/// A connected server / client `WebSocket` pair.
let socketPair () : WebSocket * WebSocket =
    let server = new MemorySocket()
    let client = new MemorySocket()
    server.Connect client
    client.Connect server
    server, client

/// A WebSocket request whose upgrade hands the handler `server`; `Accepted`
/// completes at the accept, and `LastAcceptContext` records the
/// `WebSocketAcceptContext` passed by the endpoint (e.g. `KeepAliveInterval` /
/// `KeepAliveTimeout` for Phase 3361 pings).
type SocketUpgrade(server: WebSocket) =
    let accepted = signal ()
    let mutable lastAcceptContext: WebSocketAcceptContext option = None

    member _.Accepted: Task = accepted.Task
    member _.WasAccepted = accepted.Task.IsCompleted
    member _.LastAcceptContext = lastAcceptContext

    interface IHttpWebSocketFeature with
        member _.IsWebSocketRequest = true

        member _.AcceptAsync(context: WebSocketAcceptContext) : Task<WebSocket> =
            lastAcceptContext <- Some context
            accepted.TrySetResult() |> ignore
            Task.FromResult server

/// The mapped endpoints, the registry they return, how many sessions the
/// factory minted, and every model the update produced, in order.
type Live =
    { App: WebApplication
      Token: RequestDelegate
      Socket: RequestDelegate
      Registry: LiveConnectionRegistry<WsConnection>
      Config: LiveWsConfig<int, Msg>
      SessionsMade: int ref
      Models: ConcurrentQueue<int> }

/// The `RequestDelegate` `app` mapped at `path`.
let delegateAt (app: WebApplication) (path: string) =
    (app :> IEndpointRouteBuilder).DataSources
    |> Seq.collect (fun source -> source.Endpoints)
    |> Seq.pick (fun e ->
        match e with
        | :? RouteEndpoint as r when r.RoutePattern.RawText = path -> Option.ofObj r.RequestDelegate
        | _ -> None)

/// Await `cond` on an awaited timer, holding no thread, for a state with no
/// signal of its own (a registry evicting on its own timer); false at the bound.
let eventually (cond: unit -> bool) : Task<bool> =
    task {
        let deadline = DateTime.UtcNow + bound
        let mutable ok = cond ()

        while not ok && DateTime.UtcNow < deadline do
            do! Task.Delay 10
            ok <- cond ()

        return ok
    }

/// The header the test principal resolver reads: the "authenticated" user.
let userHeader = "X-Test-User"

let private live () : Live =
    let made = ref 0
    let models = ConcurrentQueue<int>()

    let update (_: Msg) (count: int) =
        models.Enqueue(count + 1)
        count + 1

    let config =
        { defaultWsConfig (fun () ->
              Interlocked.Increment made |> ignore
              init (DriverServices.createPermissive render) update view 0) with
            ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader] }

    let app = WebApplication.CreateBuilder().Build()
    let registry = mapFuaranLiveWebSocket app config

    { App = app
      Token = delegateAt app config.TokenPath
      Socket = delegateAt app config.Path
      Registry = registry
      Config = config
      SessionsMade = made
      Models = models }

let query (tab: string option) (lastSeq: int option) =
    [ tab |> Option.map (fun t -> $"{TabQueryParameter}={t}")
      lastSeq |> Option.map (fun n -> $"{LastSeqQueryParameter}={n}") ]
    |> List.choose id
    |> function
        | [] -> QueryString.Empty
        | parts -> QueryString("?" + String.Join("&", parts))

/// A request as `user`, carrying `cookie` (the correlation token a browser sends
/// back) and naming `tab` / `lastSeq` on the query.
let requestAs (l: Live) (user: string) (cookie: string option) (tab: string option) (lastSeq: int option) =
    let ctx = DefaultHttpContext()
    ctx.RequestServices <- l.App.Services
    ctx.Request.Scheme <- "https"
    ctx.Request.Host <- HostString "app.example.com"
    ctx.Request.Headers["Origin"] <- "https://app.example.com"
    ctx.Request.Headers[userHeader] <- user
    ctx.Request.QueryString <- query tab lastSeq

    cookie
    |> Option.iter (fun c -> ctx.Request.Headers["Cookie"] <- $"{l.Config.CookieName}={Uri.EscapeDataString c}")

    ctx

/// `GET TokenPath` as `user`; the correlation token it set.
let mint (l: Live) (user: string) (cookie: string option) (tab: string option) : Task<string> =
    task {
        let ctx = requestAs l user cookie tab None
        let! answered = within (l.Token.Invoke ctx)
        Expect.isTrue answered "the token request answers"
        Expect.equal ctx.Response.StatusCode 204 "the token is minted"
        let set = string ctx.Response.Headers["Set-Cookie"]
        let prefix = l.Config.CookieName + "="
        return Uri.UnescapeDataString(set.Substring(prefix.Length).Split(';').[0])
    }

/// One open (or refused) upgrade: the client end of its socket, the running
/// request, and the source that aborts it as a dropped client would.
type Socket =
    { Client: WebSocket
      Ctx: HttpContext
      Upgrade: SocketUpgrade
      Abort: CancellationTokenSource
      Run: Task }

/// `GET Path` as `user` with `token`, naming `tab` / `lastSeq`. The handler
/// returns at its first real await, so the request runs on as a task.
let connect (l: Live) (user: string) (token: string) (tab: string option) (lastSeq: int option) =
    let server, client = socketPair ()
    let ctx = requestAs l user (Some token) tab lastSeq
    let upgrade = SocketUpgrade server
    ctx.Features.Set<IHttpWebSocketFeature> upgrade
    let abort = new CancellationTokenSource()
    ctx.RequestAborted <- abort.Token

    { Client = client
      Ctx = ctx
      Upgrade = upgrade
      Abort = abort
      Run = l.Socket.Invoke ctx }

/// `connect`, awaiting the accept.
let opened (l: Live) user token tab lastSeq : Task<Socket> =
    task {
        let s = connect l user token tab lastSeq
        let! accepted = within s.Upgrade.Accepted
        Expect.isTrue accepted "the upgrade is accepted"
        return s
    }

/// Send one click, as a client's WS adapter does.
let click (s: Socket) : Task =
    s.Client.SendAsync(
        ArraySegment<byte>(Encoding.UTF8.GetBytes """{"nodeId":"go","event":"click"}"""),
        WebSocketMessageType.Text,
        true,
        CancellationToken.None
    )

/// The next frame the socket delivers: its `seq` and its JSON text.
let next (s: Socket) : Task<int * string> =
    task {
        let read =
            task {
                let message = ResizeArray<byte>()
                let buffer = Array.zeroCreate<byte> 8192
                let mutable finished = false

                while not finished do
                    let! result = s.Client.ReceiveAsync(ArraySegment<byte>(buffer), CancellationToken.None)
                    message.AddRange(ArraySegment<byte>(buffer, 0, result.Count))
                    finished <- result.EndOfMessage

                let text = Encoding.UTF8.GetString(message.ToArray())
                use json = JsonDocument.Parse text
                return json.RootElement.GetProperty("seq").GetInt32(), text
            }

        let! arrived = within read
        Expect.isTrue arrived "a frame arrives"
        return read.Result
    }

/// Abort the socket's request, as a client that dropped does, and await its end.
let drop (s: Socket) : Task =
    task {
        s.Abort.Cancel()
        let! ended = within s.Run
        Expect.isTrue ended "the dropped socket's request ends"
    }

let private lastModel (l: Live) = l.Models.ToArray() |> Array.last

[<Tests>]
let tests =
    testSequenced
    <| testList
        "Phase 2819 — a WebSocket reconnect re-attaches to its session"
        [ testTask "a reconnect inside the buffer replays the missed frames into the session the client had" {
              let l = live ()
              let! token = mint l "alice" None None
              let! first = opened l "alice" token None None
              do! click first
              let! seq1, _ = next first
              Expect.equal seq1 2 "the first click's frame (boot baseline is 1)"
              do! click first
              let! seq2, _ = next first
              Expect.equal seq2 3 "the second click's frame"

              // The client applied frame 2 and lost the socket with frame 3 in flight.
              do! drop first
              Expect.equal l.Registry.Count 1 "its connection is held for the reconnect, not removed"

              let! second = opened l "alice" token None (Some 2)
              let! replayed, _ = next second
              Expect.equal replayed 3 "frame 3, which the client never applied, is replayed"
              Expect.equal l.SessionsMade.Value 1 "no session was minted for the reconnect"

              do! click second
              let! seq3, _ = next second
              Expect.equal seq3 4 "the reconnected socket streams on, with nothing replayed twice"
              Expect.equal (lastModel l) 3 "the model is the one the client had, every click in it"
              do! drop second
          }

          testTask "a reconnect from behind the evicted buffer is re-baselined on its session, not reset" {
              let l = live ()
              let! token = mint l "alice" None None
              let! first = opened l "alice" token None None
              // More frames than the replay history keeps, each read as it comes.
              let steps = LiveLimits.defaultReplayHistoryCapacity + 8

              for _ in 1..steps do
                  do! click first
                  let! _ = next first
                  ()

              do! drop first

              let! second = opened l "alice" token None (Some 1)
              let! rebaselined, text = next second
              Expect.equal rebaselined (steps + 1) "one re-baseline frame, under the next Seq"
              Expect.stringContains text "ReplaceFragment" "it replaces the whole document"
              Expect.stringContains text "\"nodeId\":\"root\"" "from the root"

              do! click second
              let! after, _ = next second
              Expect.equal after (steps + 2) "and nothing else was queued: no partial replay"
              Expect.equal l.SessionsMade.Value 1 "the session was kept, not reset"
              Expect.equal (lastModel l) (steps + 1) "and the document is its CURRENT model"
              do! drop second
          }

          testTask "a cookie re-presented under another principal is refused and re-attaches nothing" {
              let l = live ()
              let! token = mint l "alice" None None
              let! first = opened l "alice" token None None
              do! click first
              let! _ = next first
              do! drop first

              let stolen = connect l "mallory" token None (Some 1)
              let! answered = within stolen.Run
              Expect.isTrue answered "the upgrade answers"
              Expect.equal stolen.Ctx.Response.StatusCode 401 "a cross-principal cookie is refused"
              Expect.isFalse stolen.Upgrade.WasAccepted "and no socket is accepted"
              Expect.equal l.SessionsMade.Value 1 "no session was opened for it"
              Expect.equal l.Registry.Count 1 "alice's connection is still held"

              let! back = opened l "alice" token None (Some 2)
              do! click back
              let! seq2, _ = next back
              Expect.equal seq2 3 "alice re-attaches to her own session"
              Expect.equal (lastModel l) 2 "with her model intact"
              do! drop back
          }

          testTask "two tabs never take each other's streams" {
              let l = live ()
              let! tokenA = mint l "alice" None (Some "tab-a")
              // Tab B shares the browser's cookie, as every tab of one origin does.
              let! tokenB = mint l "alice" (Some tokenA) (Some "tab-b")
              Expect.equal tokenB tokenA "a tabbed token request keeps the id its cookie carries"

              let! a = opened l "alice" tokenA (Some "tab-a") None
              let! b = opened l "alice" tokenB (Some "tab-b") None
              Expect.equal l.Registry.Count 2 "two connections, one per tab"

              do! click a
              let! a1, _ = next a
              do! click a
              let! a2, _ = next a
              do! click b
              let! b1, _ = next b
              Expect.equal [ a1; a2; b1 ] [ 2; 3; 2 ] "each tab has its own sequence"
              Expect.equal (List.ofSeq l.Models) [ 1; 2; 1 ] "and its own session"

              do! click a
              let! a3, _ = next a
              Expect.equal a3 4 "tab A's next frame is its own: none of tab B's reached it"

              // Tab B's socket drops and comes back naming its tab.
              do! drop b
              let! b' = opened l "alice" tokenB (Some "tab-b") (Some 2)
              do! click b'
              let! b2, _ = next b'
              Expect.equal b2 3 "tab B re-attaches to tab B's session"
              Expect.equal (lastModel l) 2 "whose model it moves"
              Expect.isFalse a.Run.IsCompleted "tab A's socket is still open"

              let refused = connect l "alice" tokenA (Some "not a tab!") None
              let! answered = within refused.Run
              Expect.isTrue answered "the upgrade answers"
              Expect.equal refused.Ctx.Response.StatusCode 400 "a malformed tab id is refused"
              do! drop a
              do! drop b'
          }

          testTask "a tabless reconnect takes over only a detached connection" {
              let l = live ()
              let! token = mint l "alice" None None
              let! holder = opened l "alice" token None None
              do! click holder
              let! _ = next holder

              // Another socket presents the same cookie and a last-applied sequence
              // while the first still holds the connection.
              let! other = opened l "alice" token None (Some 2)
              let! first, text = next other
              Expect.equal first 1 "it gets a session of its own"
              Expect.stringContains text "ReplaceFragment" "re-baselined, since its DOM is not this session's"
              Expect.equal l.SessionsMade.Value 2 "a second session"
              Expect.equal l.Registry.Count 1 "the holder's connection is not replaced"

              do! click holder
              let! held, _ = next holder
              Expect.equal held 3 "the holder streams on, undisturbed"
              Expect.isFalse holder.Run.IsCompleted "and its socket is open"
              do! drop other
              do! drop holder
          }

          testTask "a connection is evicted after the grace, and a later reconnect is re-baselined" {
              let l = live ()
              l.Registry.ReconnectGrace <- TimeSpan.FromMilliseconds 200.0
              let! token = mint l "alice" None None
              let! first = opened l "alice" token None None
              do! click first
              let! _ = next first
              do! drop first
              Expect.equal l.Registry.Count 1 "held for the grace"

              // The eviction runs on the registry's own timer: no signal to await.
              let! evicted = eventually (fun () -> l.Registry.Count = 0)
              Expect.isTrue evicted "and then evicted: nothing leaks"

              let! late = opened l "alice" token None (Some 2)
              let! seq1, text = next late
              Expect.equal seq1 1 "a fresh session answers the late reconnect"
              Expect.stringContains text "ReplaceFragment" "re-baselined onto it"
              Expect.equal l.SessionsMade.Value 2 "the evicted session was not revived"

              // With no grace, a socket's end evicts its connection at once.
              l.Registry.ReconnectGrace <- TimeSpan.Zero
              do! drop late
              Expect.equal l.Registry.Count 0 "the late connection is gone the moment its socket ends"
          } ]
