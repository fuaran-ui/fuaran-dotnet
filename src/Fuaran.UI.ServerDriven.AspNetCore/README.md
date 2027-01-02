# Fuaran.UI.ServerDriven.AspNetCore

**Backend 1 (the v1 default)** for `Fuaran.UI.ServerDriven` — **SSE-push +
POST-receive** over ASP.NET. The thin transport glue around the tested
server-driven core: an SSE `IFuaranLiveChannel`, the POST inbound parser, the
connection registry, and the endpoint wiring.

## Wiring

```fsharp
open Fuaran.UI.ServerDriven.Driver
open Fuaran.UI.ServerDriven.AspNetCore.Endpoints

// In your ASP.NET app, after building `app`:
let makeSession () =
    Driver.init
        (DriverServices.create renderFragment)   // renderFragment = Renderer.Server.Render.render sources
        update
        view
        initialModel

mapFuaranLive app (defaultConfig makeSession) |> ignore
```

This maps:

- `GET /live/stream` — opens the SSE stream. Admits the request's principal on
  `config.Channel` (`Fuaran.MVU.Remote.Channel`; `RemoteSession.defaultChannel`
  by default, or HTTP **401** pre-stream when `config.Channel.Anonymous` is
  `None` and `ResolvePrincipal` returns `""`), assigns a `connId`, sets the
  correlation cookie, opens a `RemoteSession` (over `Fuaran.MVU.Remote.Session`
  and `Fuaran.MVU.Runtime`, Phase 3271) + `SseChannel`, registers it, and drains
  the channel's frame queue to the long-lived response (`FrameWire.encodeSse` +
  flush) until the client disconnects. A reconnect carrying `Last-Event-ID`
  re-attaches to the session the client had and resyncs missed view frames (or a
  baseline, never a client effect) via `RemoteSession.Reattach`; an optional
  `?tab=` keeps each tab on its own stream. See `docs/SERVER_DRIVEN.md`,
  "Reconnection + replay".
- `POST /live/event` — checks origin (**403** on cross-origin), verifies the
  signed `connId` token against the request principal (`ConnToken.verify`;
  **401** on a forged / unbound cookie), guard-parses the body
  (`Inbound.tryParseLiveEvent`; **400** on a malformed body), and routes it to
  the registered `RemoteSession` (**429** when the kernel's `FixedRing` is full;
  **410** when the session was closed; otherwise G1 trust boundary →
  `Driver.resolveEvent` → `Fuaran.MVU.Runtime` → frames pushed back down the GET
  stream).

## Connection limits and heartbeat (`LiveLimits`, Phase 3361)

`LiveAppConfig.Limits` takes the shared `Fuaran.UI.ServerDriven.LiveLimits`
record (`LiveLimits.defaults`), enforced identically to the WebSocket backend:

- **Connection caps (per instance):** `MaxConnections` (**4,096**),
  `MaxConnectionsPerAddress` (**64**), and `MaxConnectionsPerPrincipal` (**16**).
  Exceeding any cap refuses `GET /live/stream` with **`429 Too Many Requests`**.
  When `ResolvePrincipal` returns `""`, `MaxConnectionsPerPrincipal` is not
  enforced. Cluster-wide limits across multiple instances belong at the load
  balancer.
- **Idle timeout:** `IdleTimeout` (**2 minutes**; `TimeSpan.Zero` disables)
  closes a stream with no inbound `POST` events and no outbound application
  frames. Heartbeats do not reset `IdleTimeout`.
- **Heartbeat:** `HeartbeatInterval` (**30 seconds**; `TimeSpan.Zero` disables)
  emits an SSE comment frame (`: heartbeat\n\n`, no `id:` line so
  `Last-Event-ID` is untouched) to keep intermediate proxies open while the
  stream is quiet.
- **Outbound queue cap:** `OutboundQueueCapacity` (**256** frames, matching
  `SseDefaults.FrameQueueCapacity`) closes a stalled stream on overflow so
  `EventSource` reconnect-replays cleanly.
- **Session fixed ring and resync history (Phase 3271):** `InboundQueueCapacity`
  (**64** envelopes, sizing each `RemoteSession`'s `Fuaran.MVU.Kernel.FixedRing`;
  a full ring answers `POST /live/event` with **429** while keeping the
  connection registered) and `ReplayHistoryCapacity` (**512** view frames
  retained in `Fuaran.MVU.Remote.Session` for reconnect resync).

> **Auth floor (Phase 211).** The host **must layer authentication in front of
> `/live/*`**. The `connId` is bound, not bearer: the cookie carries a signed,
> principal-bound token (`ConnToken`), so a forged / cross-principal cookie is
> rejected 401 rather than routed. `ResolvePrincipal` (default
> `ctx.User.Identity.Name`) feeds both the binding and the durability attribution
> (`ConfigureConnection` receives the resolved principal — thread it into
> `conn.EnableDurability(store, userId = principal)`). See `docs/SERVER_DRIVEN.md`.

Serve the generic shim (`Fuaran.UI.ServerDriven`'s `content/fuaran-live-patch.js`)
as a static asset and point it at the two endpoints:

```html
<script src="/fuaran-live-patch.js"
        data-fuaran-live-stream="/live/stream"
        data-fuaran-live-send="/live/event"></script>
```

## A connection the host supplies (Phase 3119, extended Phase 3190)

A host that runs its own loop, rather than a `LiveSession`, maps the same two
endpoints with `mapFuaranLiveHosted`, which takes the same `LiveAppConfig` and a
`LiveHostConnectionFactory` in place of the session factory — or with
`mapFuaranLiveHostedWithRefusal`, which takes a `LiveHostConnectionOpener`
(`LiveConnectionRequest -> Async<Result<LiveHostConnection, LiveOpenRefusal>>`)
when the host may decline to open a connection:

```fsharp
open Fuaran.UI.ServerDriven

let connect: LiveHostConnectionOpener =
    fun request ->   // Principal, Key, Channel, LastSeq, Lifetime
        async {
            match myLoop.TryOpen(request.Principal, request.Key, request.Channel, request.LastSeq) with
            | Error refusal -> return Error refusal // Unauthenticated | Forbidden | NotFound | Busy
            | Ok loop ->
                return
                    Ok
                        { Handle =
                            fun ev ->
                                if loop.TryEnqueue ev then LiveAdmission.Accepted
                                else LiveAdmission.Refused
                          Reattach = fun lastSeq attach -> loop.Reattach(lastSeq, attach) }
        }

mapFuaranLiveHostedWithRefusal app (defaultAsyncConfig ()) connect |> ignore
```

Every check above still runs before the host's code: the origin check (**403**),
the connection limits (**429**), the token verified against the principal
(**401**), the body cap (**413**) and the guarded parse (**400**) are applied,
and an event reaches only the connection its token and tab name. `mapFuaranLive`,
`mapFuaranLiveAsync` and `mapFuaranLiveHosted` share the same endpoint body.

- **Open refusal (Phase 3190).** Returning `Error refusal` from
  `LiveHostConnectionOpener` answers **401** (`Unauthenticated`), **403**
  (`Forbidden`), **404** (`NotFound`) or **503** (`Busy`) before stream headers
  or a cookie are written, with an empty body, nothing registered, and the
  limiter slot released. An unhandled throw from either factory is logged at
  `Error` via `ILoggerFactory` (stderr fallback) and answered **500** with no
  cookie, empty body and nothing registered.
- **Per-event refusal.** A `Handle` answering `Refused` (its queue is full) is
  told to the client as **429 Too Many Requests**; the stream stays open and the
  connection registered.
- **Host-initiated close (Phase 3190).** Calling `request.Channel.Close()`
  removes the connection from the registry immediately (not after
  `ReconnectGrace`) and ends the stream. A subsequent event whose token verifies
  for an unregistered connection answers **410 Gone** (a forged, missing or
  cross-principal token stays **401**). When the client reconnects with its
  cookie and `Last-Event-ID`, the transport opens a fresh connection through the
  host factory so a full page arrives.
- **Re-attach.** A reconnect inside the grace calls `Reattach` with the
  client's `Last-Event-ID`. The host calls `attach` exactly once, under its own
  serialisation, then pushes on `request.Channel` what the client missed.
- **A factory that never answers** ends with its request; the config's session
  factory is not used by these entries.

What the host's handler then does with an event is its own: none of the
driver's guarantees apply to a hosted connection. See `docs/DECISIONS.md` D76
and D115.

## Why SSE+POST is the default

Both backends are freshly written against the same `IFuaranLiveChannel` seam, so
the default is **not** maturity. SSE+POST wins on four durable axes: infra
traversal (no `Upgrade`/101 handshake to be blocked by enterprise proxies),
per-event HTTP governance for free (every client event is an ordinary request
through the whole auth/rate-limit/audit pipeline), browser-native reconnect that
maps 1:1 onto the journal via `Last-Event-ID`, and a smaller debuggable surface.
The WebSocket backend (`Fuaran.UI.ServerDriven.WebSocket`) is the drop-in for
*measured* high-frequency interaction. See `fuaran-dotnet/docs/SERVER_DRIVEN.md`.

## Testability

The shared `Inbound.tryParseLiveEvent` (JSON → `LiveEvent option`), `ConnToken`
(the connId authz binding), and `ConnectionRegistry` are pure / deterministic and
unit-tested headlessly. The SSE streaming handler + the POST endpoint are thin
ASP.NET glue, browser-verified via `samples/server-driven`.

**No platform-SDK dependency** — the SSE framing is self-contained (`FrameWire`), not
referenced. Apache-2.0 licensed — see the repo [LICENSE](../../LICENSE).
