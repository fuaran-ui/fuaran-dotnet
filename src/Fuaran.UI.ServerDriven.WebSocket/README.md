# Fuaran.UI.ServerDriven.WebSocket

**Backend 2** for `Fuaran.UI.ServerDriven` — one **bidirectional WebSocket**
channel over ASP.NET. The lower-latency transport for *measured* high-frequency
interaction (per-keystroke, drag, pointer-move, live cursors).

This is a **first-class second backend**, not a placeholder. Its value is twofold:
the latency win above, and — structurally — it differs from the SSE+POST backend
*only* in its channel + endpoint glue (`WsChannel` mirrors `SseChannel`; the
driver / diff / lowering core is untouched). That structural identity is the
architectural-integrity check that `IFuaranLiveChannel` is genuinely
transport-neutral and not accidentally SSE-shaped.

That identity is now asserted rather than asserted-about. The two backends share
one connection-token implementation and one inbound budget, both in the
transport-agnostic core, and a transport-parity test pins their configs against
each other — because for a while this README's neighbouring config comment
claimed a security parity the code did not have, and a claim no test reads is
just a sentence. Neither package references the other; what they share, they
share through the core.

## Wiring

```fsharp
open Fuaran.UI.ServerDriven.Driver
open Fuaran.UI.ServerDriven.WebSocket.Endpoints

app.UseWebSockets() |> ignore   // required

let makeSession () =
    Driver.init (DriverServices.create renderFragment) update view initialModel

let registry = mapFuaranLiveWebSocket app (defaultWsConfig makeSession)
```

`mapFuaranLiveWebSocket` returns the connection registry, as `mapFuaranLive` does
for the SSE backend: its `Count` and `ReconnectGrace` are yours to read and set.

## Connecting: mint, then upgrade

`mapFuaranLiveWebSocket` maps **two** endpoints. `GET /live/ws-token` resolves the
request principal, mints a connection token bound to it, and sets it as a
hardened correlation cookie (`HttpOnly` + `Secure` + `SameSite=Strict`).
`GET /live/ws` then upgrades **only** if that cookie verifies against the
principal on the upgrade request; anything else is a `401` and no socket is
accepted. So a client fetches the token first, with credentials, and then
connects:

```js
await fetch("/live/ws-token", { credentials: "same-origin" })
const ws = new WebSocket(`wss://${location.host}/live/ws`)
```

The order matters and the split is not ceremony. A WebSocket upgrade is a single
request that both opens and authorises the session, so there is no second
request to gate the way the SSE backend gates its `POST` — the token has to
exist before the handshake or there is nothing to check. Two endpoints give the
two transports the same shape: one mints the principal-bound token, the other
refuses anything not carrying it.

`SameSite=Strict` is doing specific work here, and it is paired with the shared
origin check (`Fuaran.UI.ServerDriven.OriginCheck`, Phase 3356). A browser
applies no same-origin policy to a WebSocket handshake, and a `SameSite=Strict`
cookie still travels between sibling subdomains (`*.example.com`). Both
`GET /live/ws-token` and `GET /live/ws` (pre-accept) call `OriginCheck.check` —
the same function the SSE backend calls on `POST /live/event`:

- **Default (`AllowedOrigins = []`, `AllowNonBrowserCallers = false`):** only
  the request's own `scheme://host[:port]` is allowed. Requests with a
  different origin, sibling subdomain, `"Origin: null"`, duplicate `Origin`
  headers, or a non-`same-origin` `Sec-Fetch-Site` are refused **403**. A
  request proving no origin (neither `Origin` nor `Sec-Fetch-Site:
  same-origin`) is also refused **403** by default.
- **Explicit allowlist (`AllowedOrigins`):** set `AllowedOrigins` on
  `LiveWsConfig` to list the canonical HTTP(S) origins permitted to connect.
  Wildcards (`"*"`) and `"null"` are rejected so the allowlist fails closed.
- **Non-browser clients (`AllowNonBrowserCallers = true`):** hosts serving
  headless/native clients that send neither `Origin` nor `Sec-Fetch-Site` opt
  in explicitly on `LiveWsConfig` (requests that *do* present `Origin` or
  `Sec-Fetch-Site` are still checked).
- **Rejection hook (`OnOriginRejected`):** every origin refusal is logged via
  `ILoggerFactory` (or stderr fallback) using the log-safe
  `OriginRefusal.describe` and passed to `config.OnOriginRejected` with its
  typed `OriginRefusal` reason (`MissingOrigin`, `MalformedOrigin`,
  `OriginNotAllowed`, `CrossSiteFetchMetadata`).

**The host must still layer authentication in front of these paths.** The
principal resolver reflects whatever identity that authentication established;
with none wired, every visitor resolves to the empty principal and the token
closes forgeability but not authorisation.

Inbound messages are capped (1 MB by default, `MaxMessageBytes`), because the
fragment accumulator only flushes at `EndOfMessage` and an endless fragment
stream would otherwise grow server memory without bound. Exceeding the budget
closes the socket with `MessageTooBig` (1009). The budget itself lives in
`Fuaran.UI.ServerDriven.LiveLimits`, shared with the SSE backend.

## Connection limits and heartbeat (`LiveLimits`, Phase 3361)

`LiveWsConfig.Limits` takes the shared `Fuaran.UI.ServerDriven.LiveLimits`
record (`LiveLimits.defaults`), replacing the earlier WebSocket-only limit
fields and matching `LiveAppConfig.Limits` identically:

- **Connection caps (per instance):** `MaxConnections` (**4,096**),
  `MaxConnectionsPerAddress` (**64**), and `MaxConnectionsPerPrincipal` (**16**).
  Exceeding any cap refuses `GET /live/ws` pre-accept with **`429 Too Many
  Requests`**. When `ResolvePrincipal` returns `""`,
  `MaxConnectionsPerPrincipal` is not enforced. Cluster-wide limits across
  multiple instances belong at the load balancer.
- **Idle timeout:** `IdleTimeout` (**2 minutes**; `TimeSpan.Zero` disables)
  closes a socket with `NormalClosure` when no inbound or outbound application
  frames occur within the window. Heartbeats do not reset `IdleTimeout`.
- **Heartbeat:** `HeartbeatInterval` (**30 seconds**; `TimeSpan.Zero` disables)
  configures `WebSocketAcceptContext.KeepAliveInterval` and
  `KeepAliveTimeout` (`3 × HeartbeatInterval`), causing .NET `ManagedWebSocket`
  to send RFC 6455 Ping frames and abort unresponsive peers.
- **Outbound queue cap:** `OutboundQueueCapacity` (**256** frames, matching
  `WsDefaults.FrameQueueCapacity`) closes a stalled socket on overflow so the
  client reconnect-replays via `?lastSeq=`.
- **Session fixed ring and resync history (Phase 3271):** `InboundQueueCapacity`
  (**64** envelopes, sizing each `RemoteSession`'s `Fuaran.MVU.Kernel.FixedRing`;
  a full ring closes the socket with **1013** while keeping the connection
  registered for reconnect) and `ReplayHistoryCapacity` (**512** view frames
  retained in `Fuaran.MVU.Remote.Session` for reconnect resync).
- **Channel and principal admission (`LiveWsConfig.Channel`, Phase 3271):**
  each built-in connection opens a `RemoteSession` on `config.Channel`
  (`RemoteSession.defaultChannel` by default; setting
  `Fuaran.MVU.Remote.Channel.named "..."` with `Anonymous = None` refuses
  unauthenticated upgrades pre-accept with **401**) and invokes
  `config.ConfigureConnection` with the resolved principal and `RemoteSession`.

`GET /live/ws` upgrades to a WebSocket; the same socket carries outbound frames
(`FrameWire.encodeJson` — raw JSON, no SSE `id:`/`event:` framing, each carrying
its `seq`) and inbound events (parsed → `RemoteSession.Handle` → G1 →
`Fuaran.MVU.Runtime` → frames back). The client's WebSocket adapter replaces
only the `connect`/`send` half of a client; the patch/effect/delegation core is
identical.

## Reconnecting

A connection outlives the socket that opened it, exactly as an SSE connection
outlives its stream. When a socket ends — the client dropped, or the bounded
frame queue closed it — its connection is held for `ReconnectGrace` (30 s by
default; `TimeSpan.Zero` evicts at once), then evicted. To come back to it, the
client opens the socket again naming the last frame it applied, and does **not**
fetch a fresh tabless token first (that would mint a new connection id):

```js
const ws = new WebSocket(`wss://${location.host}/live/ws?lastSeq=${lastSeq}`)
```

An upgrade carrying `lastSeq` whose cookie re-verifies against the request's
principal and names a registered connection re-attaches to it — the session the
client had. It is replayed the frames after `lastSeq` when the replay buffer
still holds every one of them, and otherwise re-baselined with one full-document
frame of that session; never a partial replay. A reconnect that cannot re-attach
(the connection was evicted, or the cookie does not verify) opens a fresh
session, re-baselined because the client reported a sequence. A cookie presented
under another principal is refused `401` and re-attaches nothing.

**Several tabs.** Every tab of one browser shares the cookie. A client names its
tab with `?tab=<id>` (1–64 characters of `[A-Za-z0-9_-]`; anything else is `400`)
on the token request and on every upgrade: a tabbed token request keeps the id
its cookie already carries, so the tabs share one principal-bound id and each
gets its own connection, and a tabbed reconnect re-attaches to its own tab's
connection even if the server has not yet noticed the old socket drop. Without a
tab, a reconnect re-attaches only to a connection no socket holds, so two sockets
sharing a cookie never take each other's streams.

The query carries the resume point because the decision to open a session at all
is made before the socket is accepted, and a browser `WebSocket` can set no
header. The rules are the SSE backend's, run by the same registry type in
`Fuaran.UI.ServerDriven` (`LiveConnectionRegistry`).

## A connection the host supplies (Phase 3119, extended Phase 3190)

A host that runs its own loop maps the same two endpoints with
`mapFuaranLiveWebSocketHosted` (taking a `LiveHostConnectionFactory`) or
`mapFuaranLiveWebSocketHostedWithRefusal` (taking a `LiveHostConnectionOpener`,
which may decline to open with `LiveOpenRefusal`), over the same `LiveWsConfig`.
The factory is handed the resolved principal, the connection's key, its outbound
channel, the client's `lastSeq` and a lifetime token, and returns a `Handle` and
a `Reattach`. Every check above runs before the host's code — origin validation,
connection limits, the token before the upgrade is accepted, the message cap,
the guarded parse, the tab — and `mapFuaranLiveWebSocket` /
`mapFuaranLiveWebSocketAsync` / `mapFuaranLiveWebSocketHosted` share one body
with `mapFuaranLiveWebSocketHostedWithRefusal`.

- **Open refusal (Phase 3190).** Returning `Error refusal` from
  `LiveHostConnectionOpener` refuses the upgrade pre-accept with **401**
  (`Unauthenticated`), **403** (`Forbidden`), **404** (`NotFound`) or **503**
  (`Busy`), sets no cookie, writes an empty body, registers nothing, and
  releases the limiter slot. An unhandled throw from either factory is logged at
  `Error` via `ILoggerFactory` (stderr fallback) and refuses the upgrade
  pre-accept with **500** and nothing registered.
- **Per-event refusal.** A `Handle` answering `Refused` closes the socket with
  **1013** (try again later) and keeps the connection for its grace, so the
  client's ordinary reconnect with `lastSeq` re-attaches; that re-attach calls
  the host's `Reattach` with the client's sequence.
- **Host-initiated close (Phase 3190).** Calling `request.Channel.Close()`
  removes the connection from the registry immediately (not after
  `ReconnectGrace`) and closes the socket with **`4410`**
  (`Endpoints.GoneCloseStatusCode`, distinct from `1013`). When the client
  reconnects with its cookie and `?lastSeq=`, the transport opens a fresh
  connection through the host factory so a full page arrives.

The SSE backend's README shows a refusing opener in full; see
`docs/DECISIONS.md` D76 and D115.

## SSE+POST vs WebSocket

Default to **SSE+POST** (`Fuaran.UI.ServerDriven.AspNetCore`): it traverses infra
natively, gets per-event HTTP governance for free, and reconnects on its own via
`EventSource` and `Last-Event-ID`. Reach for **WebSocket** when a *measured*
interaction pattern needs the lower per-message latency. The `IFuaranLiveChannel`
seam makes that a swap, not a rewrite, and the two give one answer to what
survives a reconnect; the WebSocket client owns its backoff and sends `lastSeq`
itself, which `EventSource` does for SSE. See `fuaran-dotnet/docs/SERVER_DRIVEN.md`.

**No platform-SDK dependency.** Apache-2.0 licensed — see the repo [LICENSE](../../LICENSE).
