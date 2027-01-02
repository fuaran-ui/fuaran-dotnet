# Server-driven interactivity (`Fuaran.UI.ServerDriven`)

The **third client tier** for a Fuaran tree – an HTMX / Phoenix-LiveView /
Blazor-Server-shaped runtime. Keep the Elmish `update` loop on the **server**;
ship one tiny generic JS shim to the browser; patch the DOM in place. The other
two tiers are the Fable client renderer (`@fuaran-ui/renderer` / the F#
`Fuaran.UI.Renderer`) and the `hydrateRoot` hydration mount; this tier owns the
model server-side and ships ~nothing to the browser.

This document is the architecture + the transport-choice analysis + the two
per-arm decision tables. The package README (`src/Fuaran.UI.ServerDriven/`) is
the API surface; this is the "why + how it fits".

---

## The loop

```
 browser event on a [data-fuaran-node-id] element
   │  (the generic shim forwards (nodeId, event, payload) as a LiveEvent)
   ▼
 ① Validation.validate   — G1 inbound trust boundary (default-deny)
   ▼
 ② Driver.interpret      — resolve the typed Action; fold update → new Model
   ▼
 ③ view newModel         — re-render the tree (server-side)
   ▼
 ④ TreeOpDiff.diff       — old tree → new tree → minimal TreeOp list   (Track A)
   ▼
 ⑤ Lowering.lower        — TreeOp list → DomPatch list (+ ClientEffect list)  (Track B)
   ▼
 ⑥ IFuaranLiveChannel.Push  — Frame { Seq; Patches; Effects } down the wire  (Track D)
   ▼
 the shim applies the patches + performs the effects — targeted, no full
 re-render, no flash.
```

Every step is a separate, individually-tested module; the driver (`Driver.step`)
is the one function that threads them.

---

## What a content write lowers to

Step ⑤ has a floor and a granular arm (Phase 2526; the reading behind it is
[`SERVER-DRIVEN-FRAME-COST.md`](SERVER-DRIVEN-FRAME-COST.md)).

**The floor** re-renders the changed node and emits `ReplaceFragment(id, html)`. It is always correct, and it is
what a write gets unless the arm below claims it.

**The granular arm** needs no render. `Lowering.PropSlot.slotOf` maps leaf body props, and `Lowering` also lowers
container heading slots, wrapper style changes, and contiguous child removals directly from `ElementPlan`, the same
plan the server renderer emits, so the patches and the rendered fragment cannot disagree:

| Kind | Write | Lowers to |
|---|---|---|
| `Heading` | `Text` (`UpdateProp` or text-only `EditNode`) | `SetText` |
| `Text` | `Text` (`UpdateProp`, text-only `EditNode`, or `AppendText`) | `SetText` / `AppendText` |
| `Badge` | `Label` (`UpdateProp` or text-only `EditNode`) | `SetText` |
| `Button` | `Label`, with no icon and no declared affordance | `SetText` |
| `Icon` | `Icon` | `SetAttr data-icon` |
| `Icon` | `Size` | `SetAttr class` |
| `Icon` | `Label` | `SetAttr` / `RemoveAttr` of `role`, `aria-label`, `aria-hidden` |
| `Link` | `Label`, unprotected | `SetText` |
| `Link` | `Rel`, `Download`, unprotected | `SetAttr` / `RemoveAttr` |
| `Link` | `Target`, unprotected | `SetAttr` / `RemoveAttr` of `target` and the `rel` it decides |
| `Disclosure` | `Heading` (`UpdateProp`, literal) | `SetSlotText` (`slot = "heading"`) |
| `Box` (`Card`), `SummaryList` | `Heading` (`UpdateProp` in `lowerScript`, already headed -> literal) | `SetSlotText` (`slot = "heading"`) |
| Any node without island or bound tooltip | `UpdateStyle` / `PatchStyle` in `lowerScript` (when unmapped body style is unchanged) | `SetWrapperAttr` / `RemoveWrapperAttr` of `class`, `dir` (plus `SetAttr class` on mapped `Heading`/`Badge`/`Icon`/`Button` bodies) |
| `Box`, `SummaryList`, `Disclosure`, `ScrollArea` | `>= 2` consecutive contiguous `RemoveNode` ops in `lowerScript` (`Visible = None` children) | `RemoveRange` (`parentId`, `start`, `count`) |

A `SetText` or `SetSlotText` needs a literal text; a bound one keeps the floor, because its value needs the host's
sources. An `UpdateState` that leaves a stateless node stateless lowers to nothing in `lowerScript`. Any single-node
patch on a node followed immediately by a `ReplaceFragment` of that same node is superseded by the `ReplaceFragment`.

Everything else keeps the floor: a prop that moves the tag or the element structure (including `None <-> Some _`
container-heading transitions on `Box` and `SummaryList`), unmapped display kinds whose body reads a changed `Tone` or
`Emphasis` (`Metric`, `Callout`, `Progress`, `Toast`, `Fact`, `LabelValueRow`), `UpdateAccessibility` and
`UpdateTooltip`, state and binding edits, and a URL, which the host's render checks against its egress policy.

**Addressing wrapper, body, and heading slot.** A node's `data-fuaran-node-id` sits on its wrapper, and what the
node renders is the wrapper's first element child, with the tooltip hint after it. The shim writes the body element
for a node-addressed `SetText` / `AppendText` / `SetAttr` / `RemoveAttr`, writes a form field addressed by
`data-fuaran-field` directly, writes the wrapper itself for `SetWrapperAttr` / `RemoveWrapperAttr`, and writes the
leading `<header>` or `<summary>` inside a container's body for `SetSlotText` (`slot = "heading"`). `fuaran-live-patch.js`
maintains a per-root `Map<string, Element>` synced across mount, insert, replace, and remove so node lookups run in
`O(1)` without per-patch `querySelector` scans, reuses a single `<template>` element in `parseFragment`, and queues
re-entrant `applyPatches` calls triggered by synchronous focus/blur handlers in FIFO order.

The law: for generated trees and op scripts, applying the patches to the old tree's DOM yields the DOM the new
tree renders to (`LoweringTests.fs`), and it goes red when the map or the addressing is perturbed.

### Streamed text (`AppendText`, Phase 2537)

A growing streamed response (such as an assistant answer arriving token by token) does not need whole-node replacements
per delta. `TreeOp.AppendText(nodeId, delta)` appends `delta` to the literal text of a `Text` or `Markdown` node (and
refuses any other `NodeKind` or non-literal `TextSource` with `KindMismatch`).

- On a literal `Text` node (`ElementPlan.DisplayPlan.text`, rendered as a plain `<span>` with `Content.Text`),
  `Lowering` emits `DomPatch.AppendText(nodeId, delta)` — zero HTML render and constant O(|delta|) wire bytes. The shim
  appends `delta` directly onto `bodyOf(e)`'s trailing text node via `Text.appendData` (creating a text node when empty;
  empty `delta` is a no-op), leaving the wrapper and any tooltip sibling intact and satisfying Phase 2526's DOM-patch
  equivalence law.
- On a `Markdown` node (`Content.InnerHtml`), appending raw text to the body element would overwrite parsed block and
  inline HTML and violate DOM equivalence, so `Lowering` keeps the `ReplaceFragment` floor for `Markdown`.

**32,000-character streamed-answer reading (`2,000 × 16`-character deltas).** Measured against the 32,000-character
streamed-Markdown baseline (`5.57 ms` mean, `20.3 ms` worst per 16-character delta), via
`LoweringTests.fs` ("Phase 2537 - streamed 32,000-character answer reading", .NET Release median of 3 runs) and the
browser shim (`fuaran-live-patch.js` in headless Chromium):

| Path (2,000 × 16-char deltas → 32,000 chars) | Mean / delta | p95 / delta | Tail-100 @ 32k | Worst / delta | Frame @ 32k | Total wire bytes |
|---|---:|---:|---:|---:|---:|---:|
| Streamed-Markdown whole-node baseline | 5.57 ms | — | — | 20.3 ms | — | — |
| Server `.NET` whole-node `Markdown` (`EditNode` → `ReplaceFragment`) | 0.1244 ms | 0.2454 ms | 0.2513 ms | 3.90 ms | 32,329 B | 32,671,786 B |
| Server `.NET` `AppendText` (`Text` → `DomPatch.AppendText`) | **0.0041 ms** | **0.0051 ms** | **0.0036 ms** | **1.25 ms** (0.28–2.03 ms) | **133 B** | **263,786 B** |
| Browser shim `DomPatch.AppendText` (headless Chromium) | **0.0017 ms** | **< 0.10 ms** | **< 0.10 ms** | **0.60 ms** | — | — |

At 32,000 characters, `AppendText` on `Text` holds SSE frame size constant at 133 bytes (243× smaller than whole-node
`ReplaceFragment` at 32,329 bytes; 123.9× less total wire traffic across 2,000 deltas) and lowers combined per-delta
server + browser cost to ~0.0058 ms mean (~960× below the 5.57 ms baseline).

### The frame is a contract: the `server-driven/` corpus family

What a frame holds and what applying it does is stated outside this repo, in the specification's
[`server-driven/`](../../wire-format-fixtures/server-driven/) corpus family (WIRE_FORMAT.md §33, Phase 2528). It
is the reference for everything in this section:

- **`dom-patch-vectors.json`** – the lowering. Each case is a tree, an op script, the `DomPatch` list
  `lowerScript` produces for it under the family's reference renderer, and the DOM before and after the patches
  apply. One case per lowering branch, every `TreeOp` case among them; the `apply` cases add what the lowering
  does not emit under that renderer: field addresses, positions inside a child list, absent addresses, and the
  QW5 focus, caret and scroll survival cases.
- **`frame-vectors.json`** – the envelope. A frame's JSON body and its SSE form, byte for byte, for every
  `DomPatch` and `ClientEffect` kind; and the client event bodies the shim sends, with what `Inbound` reads from
  each.

Two suites certify on it, and neither holds a golden of its own. `DomPatchCorpusTests.fs` (the `DomPatchCorpus`
Build target) is the producer half: it lowers and encodes every case and compares, and `FUARAN_REGEN=1` emits the
family. `tests/content-js/browser-leg.mjs`, run by the content-js harness, is the applier half: it applies every
case through `fuaran-live-patch.js` in a real headless Chromium (Chrome or Edge, found at `FUARAN_BROWSER` or the
usual install paths; none found fails), feeds every frame through the shim's own SSE adapter, and performs every
gesture whose body the shim must send. Its `--self-test` removes one shim behaviour at a time and requires red.

---

## The three client tiers

| | **Fable client** | **Hydration** (`hydrateRoot`) | **Server-driven** (this) |
|---|---|---|---|
| Where the model lives | Browser | Browser (after mount) | **Server** |
| Initial paint | Client render | Server HTML, client attaches | Server HTML |
| Interactivity | Full client MVU | Full client MVU after hydrate | Server MVU, DOM-patched |
| JS shipped | The whole app (Fable→JS) | The whole app + SSR HTML | **One generic shim (~a few KB)** |
| Offline | Works | Works after hydrate | Needs the connection |
| Latency per interaction | Local | Local | One server round-trip |
| The "closure space" | Compiled to JS | Compiled to JS | **Invoked directly on the server** |

Reach for the server-driven tier when the closure space is rich / sensitive /
server-coupled (the model never leaves the server), when you want one shim
instead of a compiled bundle, and when a per-interaction round-trip is
acceptable (forms, tabs, buttons, navigation – all low-frequency).

---

## The server-closure win – "free here, hard there"

Because the closures stay on the server, this tier **invokes** them; the Fable
tier must **compile** every closure to JS, and a future TS-interpreter tier must
**interpret** a bounded action set. What that buys, per `Action` case:

| `Action` case | Server-driven | Fable client | (Hypothetical) TS interpreter |
|---|---|---|---|
| `Dispatch 'Msg` | Invoke → `update` | Compiled | Bounded-set interpret |
| `Call(endpoint, onResult)` | **Run server-side directly** | Compiled fetch + closure | Hard – interpret the continuation |
| `Notify` / `SetState` / `AiTool` | **Run server-side directly** | Compiled | Hard |
| `Binding.Computed f` | **Invoke `f` server-side** | Compiled | Hard – arbitrary closure |
| arbitrary `NodeKind.Custom` server logic | **Just runs** | Must compile the component | Out of reach |
| `CommitLocal` | Server-side flush | Client useState flush | Bounded interpret |

The computational arms run via the driver's injected `InterpretHostEffect` (the
host wires the real services); the core stays free of any host-service
dependency.

---

## The server-executable / client-only split (`ClientEffect`)

Not every `Action` arm has a server form. The *inherently browser* arms have no
DOM-mutation shape, so the driver lowers them to a `ClientEffect` the shim
performs. The result-bearing one (`ReadFileBody`) round-trips its result back as
a `file-read` `LiveEvent`.

| `Action` arm | Disposition |
|---|---|
| `Dispatch` | **Server-executed** → `update` |
| `Call`, `Notify`, `SetState`, `AiTool`, `CommitLocal` | **Server-executed** (host `InterpretHostEffect`; a form-submit's `Call` routes through `InterpretSubmitCall` with the submit body when wired – Phase 820, §"Submit payload") |
| `Navigate route` | **`ClientEffect.Navigate`** |
| `WriteToClipboard text` | **`ClientEffect.WriteToClipboard`** — Phase 1126: the payload is a `TextSource`, and the driver **resolves it before lowering**, through the `DriverServices.ResolveText` seam. The effect that crosses the wire carries a plain resolved string, deliberately: the shim performs a write, it does not evaluate a tree, so shipping it a declared binding would ask it to hold a resolver, a state store and an i18n catalogue. The same division `Navigate` draws — the server decides what crosses, the shim performs it. A host wires `ResolveText` from the render context it already builds `RenderFragment` from; the `create` default resolves against empty sources, so a literal payload (every payload written before 1126) resolves to itself. |
| `ReadFileBody(file, encoding, onRead)` | **`ClientEffect.ReadFileBody`** (body round-trips as a `file-read` `LiveEvent`; the blob is browser-held) |
| `Chain` | Folds – each inner arm dispatched by the same table |

This is why the wire needs a second instruction channel (`ClientEffect`)
alongside `DomPatch`: the server-driven runtime must never try to execute a
browser-only effect server-side.

---

## G1 – the inbound trust boundary (non-negotiable)

The browser sends *raw* `(nodeId, event, payload)`. The runtime trusts none of
it. `Validation.validate` (resolving against `BindingResolver.empty`) and
`Validation.validateWith` (resolving against a session's current
`BindingSources`) form the default-deny gate – the server-side mirror of the
client `runAction` dispatch gate. Six checks, in order, first-failure-wins
(Phase 3354):

1. **Existence** – `findNode` against the *current* server tree (rejects stale
   / forged ids with `RejectReason.UnknownNode`).
2. **Shown** – walks from the root along shown paths under the session's
   `BindingSources` (rejects with `RejectReason.NodeUnavailable` carrying the
   node id and log-safe reason detail). A node is unshown when its own or an
   ancestor's `Visible` resolves to `false`, or when it sits inside a closed
   `Disclosure`, a closed `Modal`, an inactive `Tabs` panel (resolved via
   `ActiveTag`/`TabTags` then `ActiveIndex`), an inactive `Stepper` step, an
   untaken `Switch` branch (`match` or `when` predicate, else `Default`), or a
   zero-paint `FragmentDecl` body. A closed `Disclosure`, `Tabs`, or `Stepper`
   node *itself* remains shown so a user can open or switch it; envelope
   alternatives (`Fallback`, `State.OnLoading`, `State.OnEmpty`) on a visible
   node remain reachable.
3. **Enabled** – resolves the node's `Disabled` binding against the session's
   `BindingSources` for every kind carrying one (`Button`, `Select`, `Form`,
   `FileUpload`, `Toggle`) and checks the targeted `TabHeader.Disabled` on
   `Tabs` (`payload.index` or `payload.value` via `TabTags`); rejects with
   `RejectReason.NodeUnavailable` when `true`.
4. **Event legitimate for the kind** – a `Button` accepts `click`, a `Select`
   `change`; non-interactive kinds accept nothing (`RejectReason.IllegitimateEvent`).
   The per-kind vocabulary (`Validation.legitimateEvents`):

   | Kind | Legitimate events | Resolution |
   |---|---|---|
   | `Button` | `click` | `OnClick` |
   | `Select` | `change` | `OnChange (payload.value)` |
   | `Form` | `submit`, `change`, `input` | `OnSubmit` on submit; field-level change/input are the form policy's (§ forms) |
   | `Filters` | `change`, `input`, `click` | name-addressed: `payload.name` picks the filter, its `onChange` gets `payload.value` (`""` → `None` for choice-shaped filters); segmented horizontal options arrive as clicks |
   | `FileUpload` | `change`, `file-read` | `ReadFileBody` continuation |
   | `Tabs` | `click`, `change` | what the client dispatches for tab `i` (`payload.index`, or `payload.value` looked up in `TabTags`): `OnSelect i`, then `OnSelectTag tags[i]` when both are declared – both as one `Chain` |
   | `Stepper` | `click`, `change` | `OnSelect (payload.index)` – the shim bridges `data-step-index` |
   | `Disclosure` | `click`, `change`, `toggle` | `OnToggle (payload.open)`; with no `open`, the tree's own open state toggled |
   | `Box` (with `KeyBindings`) | `keydown` | bound key action for `payload.key` |
   | everything else | – (default-deny) | – |
5. **Payload in bounds** – a `Select` value must be one of its statically-
   resolved options, a `Filters` chip must name a declared and enabled filter
   (Phase 3364), a `Box` `keydown` must name a declared key binding, and a
   `FileUpload` `file-read` must respect streaming `Destination` (`BodyReadRefused`)
   and declared `MaxFiles`/`MaxBytes` ceilings (`UploadCeilingExceeded`);
   dynamic bindings + per-field form bounds are enforced downstream at interpret
   time.
6. **Host dispatch policy gate** – the resolved `Action` passes the injected
   `canDispatch` (the host maps `Action` → its renderer `ActionDescriptor` →
   `IFuaranRuntime.CanDispatch`; rejects with `RejectReason.DispatchDenied`).

A rejected event mutates **no** state and pushes **no** frame; the reject is
emitted through the **always-on `DriverServices.OnReject` sink** (Phase 212 – 
see *Observability + resource bounds* below), independent of the telemetry
opt-in, so a denial leaves an audit trail by default. `RejectReason.NodeUnavailable`
gives hosts a distinct reason carrying the node id so rejection hooks can tell
a stale click on a disabled or hidden control from a forged `UnknownNode` or
`IllegitimateEvent`. Without G1 a
server-driven app is an authorization-bypass + injection surface – and the app
classes that most want this tier (business / regulated / multi-tenant) are
exactly the ones that breaks.

---

## Inbound trust floor – connId binding, guarded parse, attributed audit (Phase 211)

G1 gates *what an event may do* to the tree. Phase 211 hardens the layer beneath
it – *who the event is from, that its body is well-formed, and who the audit
trail attributes it to* – so the SSE+POST inbound path is not a trusted session
driver by default.

### The auth floor – the host layers auth in front of `/live/*`

**The host must place its own authentication in front of the `/live/stream` and
`/live/event` endpoints** (the standard ASP.NET auth pipeline – the SSE+POST
default exists partly *because* every event is an ordinary HTTP request that
flows through that pipeline for free; see "Why SSE+POST is the default"). The
server-driven package does not ship an identity system; it *binds to* whatever
principal the host's auth established, via `LiveAppConfig.ResolvePrincipal :
HttpContext -> string` (default: `ctx.User.Identity.Name`, `""` when
unauthenticated).

### connId is bound, not bearer

Before Phase 211 the routing `connId` was a bare `Guid.NewGuid()` in the
`fuaran-conn` cookie; the registry lookup was the entire gate, so a leaked or
guessed id was effectively a bearer token. Now the cookie carries a **signed,
principal-bound token** – `connId "." HMAC-SHA256(secret, connId "|" principal)`
(`ConnToken.sign` at stream-open, `ConnToken.verify` on every POST):

- A forged / guessed `connId` carries no valid signature → `verify` returns
  `None` → the POST handler answers **401**, never routing it.
- The principal is folded into the signed pre-image, so a cookie lifted from one
  user does not verify under another's principal – the binding is cryptographic,
  not a lookup.
- With no auth wired the principal is `""` for everyone, and the HMAC *still*
  closes the forgeability gap (the strict improvement over a bare GUID). Layering
  auth then additionally binds the connId to the real user, at no code change.

`LiveAppConfig.Secret` is the HMAC key; it defaults to a fresh per-process key
(`ConnToken.freshSecret ()`) – secure by default but not restart-stable /
multi-node. A host that needs tokens to survive a restart or verify across nodes
supplies its own stable secret (the same posture as the durable session store).

### Guarded parse – a malformed body is a clean 400, on both transports

The inbound JSON parse now lives **once** in `Fuaran.UI.ServerDriven.Inbound`
(the core), shared by both backends, so they cannot diverge:

- `Inbound.tryParseLiveEvent : connId:string -> json:string -> LiveEvent option`
  returns `None` for a non-JSON body. The SSE+POST handler maps `None` to a clean
  **400 Bad Request** (previously a non-JSON POST threw an *unhandled* 500); the
  WebSocket recv loop skips the message and keeps the socket alive. Both fail
  identically – default-deny by shape, not by discipline.
- A JSON number outside the `Int32` range for `lastSeq` degrades to `0` (via
  `TryGetInt32`) rather than throwing. A structurally-valid-but-junk body
  (missing / mistyped fields) is **not** a parse failure – it parses to a
  safe-empty `LiveEvent` the G1 boundary then rejects, exactly as before.

### Shared origin check – one rule across SSE POST and WebSocket (Phase 3356)

Both live transports enforce the **same** pure, ASP.NET-free origin check in
`Fuaran.UI.ServerDriven.OriginCheck` (`OriginCheck.check : OriginPolicy ->
OriginRequest -> Result<unit, OriginRefusal>`), over `Origin`,
`Sec-Fetch-Site`, the request's own `Scheme` + `Host`, and the host's
`OriginPolicy`:

- **Endpoints checked:** the SSE event POST (`POST EventPath`) and both
  WebSocket endpoints (`GET TokenPath` and `GET Path`, pre-accept).
- **Default (`AllowedOrigins = []`, `AllowNonBrowserCallers = false`):**
  only the request's own origin is allowed. A request carrying an `Origin`
  header must match the request's canonicalised `scheme://host[:port]` (and
  must not be contradicted by a non-`same-origin` `Sec-Fetch-Site`). A request
  with no `Origin` passes only when `Sec-Fetch-Site: same-origin` is present
  (for example a browser's same-origin `fetch("/live/ws-token")`). A request
  that proves no origin at all (neither `Origin` nor `Sec-Fetch-Site:
  same-origin`), `"Origin: null"`, duplicate headers, or a cross-origin /
  sibling-subdomain origin is refused **403 Forbidden** before cookies are
  checked, bodies are read, or sockets are accepted.
- **Explicit allowlist (`AllowedOrigins` non-empty):** only canonicalised
  HTTP(S) origins listed here are admitted (cross-site or same-site
  `Sec-Fetch-Site` is allowed for listed origins). Wildcards (`"*"`) and
  `"null"` fail canonicalisation and are ignored, so the allowlist fails
  closed.
- **Non-browser callers (`AllowNonBrowserCallers = true`):** a host that
  deliberately serves non-browser clients (CLIs, services, native apps)
  sending neither `Origin` nor `Sec-Fetch-Site` opts in explicitly on
  `LiveAppConfig` / `LiveWsConfig`. Even when enabled, any request that
  *does* carry an `Origin` or `Sec-Fetch-Site` header is still enforced.
- **Rejection hook (`OnOriginRejected : OriginRefusal -> unit`):** both
  `LiveAppConfig` and `LiveWsConfig` expose `OnOriginRejected` (default
  `ignore`), and both transports also log every refusal at warning level via
  `ILoggerFactory` (category `Fuaran.UI.ServerDriven`, falling back to stderr)
  using the log-safe `OriginRefusal.describe` (never interpolating raw client
  header values). The four typed reasons are `MissingOrigin`,
  `MalformedOrigin`, `OriginNotAllowed`, and `CrossSiteFetchMetadata`.

The transport-parity suite (`TransportParityTests.fs`) drives both transports
through the same matrix of origin cases and asserts identical admission, `403`
status, and `OnOriginRejected` reasons on every case.

### Attributed durability – the journal names the real user

`RemoteSession.EnableDurability(store, ?userId, …)` stamps every
journaled `OpRecord.UserId`; the gap was that the ASP.NET wiring had no principal
to pass, so the hash-chained audit trail recorded the placeholder
`"server-driven"` for everyone. `LiveAppConfig.ConfigureConnection` (and
`LiveWsConfig.ConfigureConnection`) receives the **resolved principal** as its
first argument, so the host threads it in:

```fsharp
let makeSession () = Driver.init (DriverServices.create renderFragment) update view initialModel

let config =
    { defaultConfig makeSession with
        // The host's ResolvePrincipal (or the default ctx.User.Identity.Name)
        // feeds the connId binding AND this durability attribution.
        ConfigureConnection =
            fun principal conn ->
                conn.EnableDurability(sessionStore, userId = principal) }

mapFuaranLive app config |> ignore
```

The audit journal is now per-user attributable (load-bearing for the regulated /
audited class), sharing the exact principal the connId binding verifies against.

> **Stability note.** `LiveAppConfig` gains `Secret` + `ResolvePrincipal`, and
> `ConfigureConnection` gains the `principal` parameter – additive to the tier's
> capability but a **semantically-tightening** change to the inbound contract: a
> malformed POST now returns 400 (was 500) and a POST without a valid signed
> cookie returns 401 (was routed on the bare id). A host relying on the prior
> unauthenticated-connId behaviour must layer auth in front of `/live/*`.

---

## Observability + resource bounds (Phase 212)

G1 gates *what an event may do*; G2 (`InteractionBudget`) bounds *compute per
interaction*. Phase 212 closes the two remaining blind spots around them: a
denial with telemetry off used to vanish silently, and the per-connection
queues could grow memory without limit. All additive; the G1/G2 gate semantics
and the wire format are unchanged.

### The always-on reject sink – `DriverServices.OnReject`

`DriverServices` carries an `OnReject : RejectReason -> unit` seam.
`RemoteSession` emits **every** rejected step through it – independent
of the `EnableTelemetry` opt-in – so a forged-node / dispatch-denied event is
recorded by default, not only when interaction telemetry happens to be on.
`DriverServices.create` defaults it to no-op (the transport-free core has
nowhere to log); **the AspNetCore backend composes a default logging sink onto
it at stream-open** – a G1 reject reaches the host's `ILogger` (category
`Fuaran.UI.ServerDriven`, warning level, via the log-safe
`RejectReason.describe` – never payload values), falling back to stderr when no
logger factory is registered. A host sink wired in `MakeSession` still fires;
the default composes, it does not replace.

### Bounded per-connection queues – documented caps

A slow-loris reader that keeps POSTing events used to give one connection
unbounded memory-growth vectors. All three are now capped:

| Queue | Cap (default) | On overflow |
|---|---|---|
| SSE frame queue (`SseChannel`) | `SseDefaults.FrameQueueCapacity` = **256 frames** | the channel **closes** – the drain loop ends the stream; `EventSource` auto-reconnects with `Last-Event-ID`, re-attaches to its connection and is replayed the missed frames (a clean reconnect-replay, not silent frame loss – Phase 1928) |
| WS frame queue (`WsChannel`) | `WsDefaults.FrameQueueCapacity` = **256 frames** | the channel **closes** – the send pump ends and the socket closes; the client's WS adapter reconnects with `?lastSeq=`, re-attaches to its connection and is replayed the missed frames (the same stalled-reader guard as `SseChannel`, and the same re-attach – Phase 2819) |
| Inbound fixed ring (`RemoteSession` / `Fuaran.MVU.Kernel.FixedRing`) | `LiveLimits.defaultInboundQueueCapacity` = **64 envelopes** | `Fuaran.MVU.Remote.Session` refuses with `Refusal.QueueFull` → `LiveAdmission.Refused` (HTTP **429** on SSE+POST, close **1013** on WebSocket, keeping the connection registered for reconnect) |
| Reconnect resync history (`RemoteSession` / `Fuaran.MVU.Remote.Session`) | `LiveLimits.defaultReplayHistoryCapacity` = **512 view frames** | the **oldest** view frame is evicted; a client re-attaching from behind the retained window is re-baselined with one full-document `Baseline` frame of its session, and client effects are never replayed (Phase 3271 – see [Reconnection + replay](#reconnection--replay)) |

All four caps are configurable through `LiveLimits` (`Limits.OutboundQueueCapacity`,
`Limits.InboundQueueCapacity`, `Limits.ReplayHistoryCapacity`) or per-channel/per-session
constructors (`SseChannel(capacity = …)`, `WsChannel(capacity = …)`,
`RemoteSession(…, historyCapacity = …, queueCapacity = …)`). **Semantically-tightening
note:** a queue this deep means the reader is stalled, not slow – a stalled SSE
connection is now *closed* (forcing a clean reconnect) where it previously grew
server memory unbounded. The G2 budget bounds compute per interaction; these
caps bound memory across queued frames – the two halves of "no arbitrary cost".

### Shared connection limits and heartbeat – `LiveLimits` (Phase 3361)

Both transports (`LiveAppConfig.Limits` on `Fuaran.UI.ServerDriven.AspNetCore`
and `LiveWsConfig.Limits` on `Fuaran.UI.ServerDriven.WebSocket`) take one shared
`Fuaran.UI.ServerDriven.LiveLimits` record (`LiveLimits.defaults`), and enforce
every member identically so switching transport never changes a host's
protection posture.

| Member | Default (`LiveLimits.defaults`) | Reason |
|---|---|---|
| `MaxConnections` | **4,096** | Prior WebSocket default; bounds total concurrent live streams/sockets on one instance |
| `MaxConnectionsPerAddress` | **64** | Prior WebSocket default (`MaxConnectionsPerIp`); accommodates shared NAT/office egress while capping per-address connection exhaustion |
| `MaxConnectionsPerPrincipal` | **16** | Covers multi-tab and multi-device sessions for one authenticated user while bounding session amplification from one credential |
| `IdleTimeout` | **2 minutes** | Prior WebSocket default; reclaims quiet connections with no inbound client event and no outbound application frame (`TimeSpan.Zero` or negative disables) |
| `HeartbeatInterval` | **30 seconds** | Strictly below common 60-second proxy / load-balancer idle timeouts and below the 2-minute `IdleTimeout` (`TimeSpan.Zero` or negative disables) |
| `OutboundQueueCapacity` | **256** | Matches `SseDefaults.FrameQueueCapacity` and `WsDefaults.FrameQueueCapacity`; closes a stalled reader's stream/socket on overflow so the client reconnect-replays |
| `InboundQueueCapacity` | **64** | Sizes each built-in `RemoteSession`'s `Fuaran.MVU.Kernel.FixedRing` (`Remote.Capacity`); full ring answers `429` on SSE+POST and closes `1013` on WebSocket |
| `ReplayHistoryCapacity` | **512** | Sizes each built-in `RemoteSession`'s `Fuaran.MVU.Remote.Session` view-frame resync ring (`Remote.History`) |

**Per-instance scope.** Every counter in `LiveLimits` counts active connections
inside **one process instance**. Cross-instance (cluster-wide) limits across
multiple replicas belong at the load balancer or ingress tier.

**Empty principal.** `MaxConnectionsPerPrincipal` requires an authenticated
principal. When the host's `ResolvePrincipal` returns `""` (no auth layered, or
an unauthenticated visitor), `MaxConnectionsPerPrincipal` is **not enforced** —
otherwise every anonymous visitor would share one principal bucket.
`MaxConnections` and `MaxConnectionsPerAddress` still apply.

**Uniform refusal status.** Any connection refused for breaching
`MaxConnections`, `MaxConnectionsPerAddress`, or `MaxConnectionsPerPrincipal` is
answered with HTTP **`429 Too Many Requests`** on both `GET /live/stream` (SSE)
and `GET /live/ws` (WebSocket, before `AcceptWebSocketAsync`), so clients can
distinguish a limit refusal from a server fault (`5xx`) or an authorisation
refusal (`401`/`403`).

**Heartbeat and idle timeout.** While a stream or socket is quiet, the server
emits a heartbeat every `HeartbeatInterval` without resetting `IdleTimeout` (so
heartbeats keep intermediate proxies alive without defeating server-side idle
reclamation):

- **SSE (`AspNetCore`):** writes the SSE comment frame `: heartbeat\n\n`
  (`LiveLimits.sseHeartbeatFrame`) with **no `id:` line**, so `Last-Event-ID`
  is untouched, proxies observe wire traffic and stay open, and no patch or
  effect is emitted. Both inbound `POST /live/event` traffic and outbound
  `Frame` writes reset `IdleTimeout`.
- **WebSocket (`WebSocket`):** passes `WebSocketAcceptContext.KeepAliveInterval
  = HeartbeatInterval` and `KeepAliveTimeout = 3 × HeartbeatInterval`
  (`LiveLimits.heartbeatMissMultiplier`) to `AcceptWebSocketAsync`. On .NET,
  setting both causes `ManagedWebSocket` to emit RFC 6455 **Ping** (`0x9`)
  control frames (rather than unsolicited Pongs) and abort peers that stop
  answering Pong; because Ping/Pong runs beneath `ReceiveAsync`, heartbeats
  never reset application-level `IdleTimeout`.
- **Browser shim (`content/fuaran-live-patch.js`):** ignores heartbeat and ping
  frames (`isHeartbeatFrame`, `event: heartbeat`) with zero DOM-patch,
  client-effect, pending-state, or `lastSeq` side-effects. Its stated
  missed-heartbeat multiple is **`3`** (`FuaranLive.HEARTBEAT_MISS_MULTIPLIER`,
  matching `LiveLimits.heartbeatMissMultiplier` — 90 s at the 30 s default):
  when `heartbeatIntervalMs` (or `<script data-fuaran-live-heartbeat-ms="...">`)
  is configured for a transport/adapter that surfaces heartbeats to JS, silence
  past `3 × heartbeatIntervalMs` marks the connection lost
  (`setConnectionState(false)` / `<html data-fuaran-disconnected>`), closes the
  stale stream, and triggers reconnect on `sseAdapter`. Because browser
  `EventSource` silently discards SSE comment lines (`: heartbeat\n\n`) without
  firing any JS event and browser `WebSocket` handles RFC 6455 Ping/Pong below
  `onmessage`, the client-side silence timer is not armed when
  `heartbeatIntervalMs` is omitted — preventing false-positive disconnects on
  healthy quiet streams receiving comment/control heartbeats.

### Bounded-action no-op diagnostics

The bounded interpreter's documented no-op arms (`Notify` / `AiTool` / `Invoke`
/ `Dispatch` / `Call`, and a `CommitLocal` no loop could resolve against the tree –
a loop flushes the ones it can, Phase 2198) each emit a readable
`BoundedDiagnostic.UnsupportedOnBoundedPath (nodeId, action)` through
`BoundedOutcome.Diagnostics`, threaded into `BoundedStepOutput.Diagnostics` – 
so a generated tree that *intended* a `Call` is an observable "this action is
inert on the generated-app path" the introspection tools can surface, not a
silent dead end for AI-emission debugging. Observability only: the no-op
behaviour and the no-arbitrary-code invariant are unchanged
(`BoundedDiagnostic.describe` gives the log-safe text – action constructor
names, never payload values).

---

## Transport – `IFuaranLiveChannel` + the two backends

The transport sits behind a per-connection seam (`IFuaranLiveChannel`:
`Push` / `Receive` / `Close`) so the core (driver + `DomPatch` + lowering +
shim) is transport-blind. The driver pushes `Frame { Seq; Patches; Effects }`
and receives `LiveEvent`s. This is what makes a WebSocket backend a *drop-in
swap* rather than a fork – both backends implement the one interface.

### Why SSE+POST is the default (and not just "it's proven")

Both backends are freshly written against the same seam, so the choice is **not**
maturity. SSE+POST is the default for four *durable* reasons:

1. **Infra traversal.** SSE is a long-lived HTTP response; POST is POST – both
   ride natively through proxies / CDNs / WAFs / L7 load balancers. WebSocket
   needs an `Upgrade`/101 handshake a meaningful fraction of enterprise proxies
   and older LBs block or mishandle.
2. **Per-message governance for free.** Every client→server event is an ordinary
   HTTP request, so it flows through the *whole* existing pipeline (auth
   fail-closed, rate-limit, audit, CSRF, correlation-id) **per event** – aligned
   with Fuaran's default-deny-by-shape posture. WS authenticates once at the
   handshake; you then rebuild per-frame authorization / rate-limit / audit
   inside the socket loop.
3. **Browser-native reconnect that maps 1:1 onto the journal.** `EventSource`
   auto-reconnects and replays `Last-Event-ID`; set the SSE event `id:` to the
   `Frame.Seq` and reconnect-replay against `RemoteSession.Reattach`
   (`Fuaran.MVU.Remote.Request.Resync`) is nearly
   free. WS has no built-in reconnect – the client hand-rolls its backoff and
   sends its last-applied `seq` itself; the server half (re-attach, replay or
   re-baseline) is the same as SSE's since Phase 2819.
4. **Smaller, debuggable surface** – plain HTTP (devtools-visible, curl-able, one
   access-log row per event); no ping/pong / close-frame / framing machinery.

**The honest counter (WS's intrinsic win):** latency + per-message overhead. WS
is one full-duplex channel with tiny frame overhead; SSE+POST pays a full HTTP
request per client→server event (and the SSE stream eats one of HTTP/1.1's
6-per-origin slots). For **high-frequency input** (per-keystroke, drag,
pointer-move, live cursors) WS is materially faster. → Default SSE+POST; reach
for WS when a *measured* interaction pattern needs the latency. The seam makes
that a swap, not a rewrite – not a one-way door.

> **Status:** shipped – the seam, the in-memory reference channel,
> `RemoteSession` + `RemoteFrame` over `Fuaran.MVU.Remote.Session` (Phase 3271,
> `docs/DECISIONS.md` D116), transport-agnostic reconnect resync (`Reattach` /
> `Request.Resync`), and
> **both backends**: `Fuaran.UI.ServerDriven.AspNetCore` (SSE+POST, verified
> end-to-end via `samples/server-driven`) and `Fuaran.UI.ServerDriven.WebSocket`.

---

## Reconnection + replay

Every built-in server-driven session is a `Fuaran.MVU.Remote.Session` over a
`Fuaran.MVU.Runtime` (`RemoteSession`, Phase 3271; `docs/DECISIONS.md` D116).
`Fuaran.UI.ServerDriven` holds no sequence counter, no inbound queue, and no
replay buffer of its own:

- **View frames and client effects.** `Fuaran.MVU.Remote.Session` numbers view
  frames sequentially from `1` (`Baseline(1)` at boot — suppressed on the wire
  for fresh SSR opens where `LastSeq = None` and pushed at `Seq = 1` when
  `LastSeq.IsSome` — followed by `Patch(2)`, `Patch(3)`, … for non-empty view
  diffs). Client effects travel separately through `Session.Effect` (`Patches =
  []`, `Effects = [ eff ]`, tagged with the last view `Seq`) and are neither
  numbered as view frames nor stored in the resync history, so a reconnect
  resync **never** re-executes a client effect (P16).
- **Bounded resync ring (`Request.Resync`).** `Fuaran.MVU.Remote.Session`
  retains the newest `Limits.ReplayHistoryCapacity` (`512` by default) view
  frames in a `Fuaran.MVU.Kernel.FixedRing`, and `RemoteSession.Reattach`
  delegates catch-up to `Request.Resync`. Implemented **once in
  `Fuaran.MVU.Remote`**, projected once via `RemoteFrame.toWireFrame` – both
  backends share it.

### What the SSE backend does on a reconnect (Phase 1928)

A connection **outlives the stream that opened it**. When an SSE stream ends –
the client dropped, a write to it failed, or the bounded queue closed it on
purpose (Phase 212) – the stream's queue is closed and the stream *detaches*
from its connection, in a `finally`, whatever ended it. The connection stays in
the `ConnectionRegistry` for `ReconnectGrace` (default
`ConnectionRegistry.DefaultReconnectGrace`, 30 s; settable on the registry
`mapFuaranLive` returns; `TimeSpan.Zero` evicts at once). A connection still
detached when the grace runs out is **evicted**: removed, its channel closed, and
its lifetime ended – which is also what stops its awaited-effect runner (Phase
2170), so effects keep running across a brief drop and stop with the connection.

`EventSource` reconnects on its own, resending the last `id:` it saw as
`Last-Event-ID`. A GET carrying it **re-attaches** when the correlation cookie
re-verifies against *this* request's principal (Phase 211) and the id it binds
(scoped by the tab, below) names a registered connection. No session is minted
for it; the client gets the session it had. `RemoteSession.Reattach` then runs
under the session's lock, so no step interleaves:

| The client's `Last-Event-ID` | What `Fuaran.MVU.Remote.Session` sends |
|---|---|
| inside the retained view-frame ring | the missed `Frame.Patch` view frames (`Seq > lastSeq`), in order, with zero client effects |
| behind the retained ring, ahead of `Session.Frame`, or negative | one full-document `Frame.Baseline` (`ReplaceFragment` of the root) from the session's **current** tree, at `Session.Frame`, with zero client effects |

Never a partial replay: a replay with a hole in it would patch a DOM the server
no longer describes. A re-baseline keeps the model – the client adopts the
server's tree, and the next patch diffs from what the client actually holds.

A reconnect that **cannot** re-attach – the connection was evicted, the cookie
no longer verifies, or (tabless only, below) another stream holds it – opens a
fresh session, as a first visit does. Because the client reported a
last-applied sequence, that fresh connection also re-baselines it (unless the
host already did, with `ResumeFrom` in `ConfigureConnection` – the durable
path below), so a client is never left patching a DOM from another session.

**Serialisation.** `Receive`, `Handle`, `Reattach`, `ResumeFrom`
and an effect's fed-back message all run under one per-session lock on
`RemoteSession` (`Threads.Checked` on `Fuaran.MVU.Remote.Session`). Two POSTs that overlap on one
connection – HTTP/2, or two quick fetches – are stepped one after the other:
each frame gets its own `Seq`, and neither step's transition is lost.

### Several tabs

The correlation cookie is per-origin, so every tab of one browser sends the same
one. A request may name **its own tab** with the optional `tab` query parameter
(the stream GET – `EventSource` cannot set a header) or the `X-Fuaran-Tab`
header (the event POST), 1–64 characters of `[A-Za-z0-9_-]` (anything else is
refused `400`). The cookie keeps binding the principal; the tab selects the
connection:

- **With a tab id**, the stream keeps the id the cookie already carries and the
  connection is keyed by that id *and* the tab, so each tab has its own stream
  and session, and a POST drives only the tab that sent it. A reconnect naming
  its tab re-attaches even if the server has not yet noticed the old stream drop.
  The shipped shim (`fuaran-live-patch.js`) mints one tab id per page load –
  never stored, so a duplicated tab cannot inherit it – and sends it on both.
- **Without one** (a client predating Phase 1928), every stream mints a fresh id
  and re-sets the cookie, so the most recently opened tab receives the POSTs of
  every tab – the behaviour before Phase 1928. A tabless reconnect re-attaches
  only to a connection no stream holds, so two tabless tabs never take each
  other's streams over.

### What the WebSocket backend does on a reconnect (Phase 2819)

The same, through the same registry type: the core's
`LiveConnectionRegistry` (with `RelayChannel` and the `LiveReconnect` tab
vocabulary, in `Fuaran.UI.ServerDriven`) holds the connections of both
transports, and `ConnectionRegistry` is the SSE backend's surface over it. So a
host can swap SSE for WebSocket and get one answer to what survives a reconnect.

- **A connection outlives its socket.** When a socket ends – the client dropped,
  or the bounded queue closed it – its queue is closed and the socket detaches
  in a `finally`. The connection is held for `ReconnectGrace` on the registry
  `mapFuaranLiveWebSocket` returns (default 30 s, `TimeSpan.Zero` evicts at
  once), then evicted, which also stops its awaited-effect runner.
- **The resume point travels on the query**: `?lastSeq=<n>`, the last
  `Frame.Seq` the client applied (each JSON frame carries its `seq`), and an
  optional `?tab=<id>` under the rule above. Not a first message: whether to open
  a session at all is decided before the socket is accepted (Phase 2170), and a
  browser `WebSocket` can set no header.
- **An upgrade carrying `lastSeq` re-attaches** when its cookie re-verifies
  against the request's principal and the id it binds (scoped by the tab) names
  a registered connection: `RemoteSession.Reattach` replays or re-baselines it,
  exactly as in the table above. One that cannot re-attach opens a fresh session,
  re-baselined. A cookie presented under another principal is refused `401`
  before any socket is accepted, and re-attaches nothing.
- **Tabs.** A token request (`GET /live/ws-token`) naming its tab keeps the id the
  cookie already carries, so the tabs of one browser share one principal-bound
  id and are told apart by their tab; a tabbed upgrade replaces a connection of
  its own tab. Without a tab, the token request mints a fresh id, and a socket
  re-attaches to — or replaces — only a connection no socket holds; when another
  socket holds it, the new socket's session lives and dies with that socket,
  unregistered. So two sockets sharing a cookie never take each other's streams.
- **A reconnecting client does not fetch a tabless token first**: that mints a
  new id, which names no connection.

The durable form promotes the `OpStream` journal (hash-chained `OpRecord`
sequence) from audit log to **load-bearing transport-recovery layer**: replay
`OpRecord`s since the client's `Sequence` from the last checkpoint instead of an
in-memory frame buffer. **Shipped in Phase 155** – see
[Session durability](#session-durability-phase-155--checkpoint--journal-replay)
below. The in-memory `Resync` stays the zero-config single-node default; the
durable store survives a restart and crosses nodes.

---

## A connection the host supplies (Phase 3119, extended Phase 3190)

A host that runs its own loop – it steps a runtime of its own and pushes frames
it lowered itself – needs the transport's admission without the built-in
`RemoteSession`. Each transport has hosted entries for this:
`mapFuaranLiveHosted` / `mapFuaranLiveHostedWithRefusal` (SSE+POST, over
`LiveAppConfig`) and `mapFuaranLiveWebSocketHosted` /
`mapFuaranLiveWebSocketHostedWithRefusal` (over `LiveWsConfig`). Each takes the
same configuration record and a `LiveHostConnectionFactory` (or
`LiveHostConnectionOpener`) in place of the session factory. The transport still
makes every check it makes for a session – the origin check, the principal-bound
connection token, the tab binding, the connection limits, the inbound byte cap,
the guarded parse, the re-attach within the reconnect grace – before any host
code runs.

- **The factory's input** is a `LiveConnectionRequest`: the resolved
  `Principal`, the `Key` the connection is registered under, the outbound
  `Channel` (which outlives the stream that opened it), the client's reported
  `LastSeq` (`Some` asks for a full-document re-baseline) and a `Lifetime`
  token cancelled when the registry evicts the connection. It may await; a
  factory that never answers ends with its request.
- **Refusal at open (Phase 3190).** With `mapFuaranLiveHostedWithRefusal` /
  `mapFuaranLiveWebSocketHostedWithRefusal`, the host's `LiveHostConnectionOpener`
  returns `Async<Result<LiveHostConnection, LiveOpenRefusal>>`. The closed
  four-case union `LiveOpenRefusal` maps via `LiveOpenRefusal.statusCode` to:
  `Unauthenticated` (**401**), `Forbidden` (**403**), `NotFound` (**404**) and
  `Busy` (**503**). On `Error refusal`, SSE answers the status before writing
  stream headers or setting a cookie, and WebSocket refuses the upgrade
  pre-accept with the same status; both write an empty body (revealing only the
  status class), register nothing and release the connection-limiter slot. An
  unhandled throw from either factory is caught, logged at `Error` via
  `ILoggerFactory` (stderr fallback), answered **500** with an empty body and no
  cookie, and leaves nothing registered.
- **It answers a `LiveHostConnection`** of two handlers. `Handle` receives each
  event that passed the checks and answers `LiveAdmission.Accepted` or
  `Refused`. `Reattach` is called by a reconnect inside the grace with the
  client's last-applied sequence; it calls the `attach` it is given exactly
  once, under its own serialisation, then catches the client up on the channel.
- **Per-event refusal is told to the client** in the transport's own terms, and
  the connection is kept: on SSE+POST the event's POST is answered **429**, and
  the stream stays open; on the WebSocket the socket is closed with **1013**
  (try again later), and the connection is held for its reconnect grace, so the
  client's ordinary reconnect with `?lastSeq=` re-attaches to it.
- **Ending a connection is immediate (Phase 3190).** When the host calls
  `request.Channel.Close()`, the connection leaves the registry immediately (not
  when `ReconnectGrace` expires) and its `Lifetime` token is cancelled. On
  SSE+POST, any subsequent event whose correlation token verifies against an
  unregistered connection is answered **410 Gone** (a missing, forged or
  cross-principal token still answers **401**). On WebSocket, the transport
  closes the socket with **`4410`** (`Endpoints.GoneCloseStatusCode`, RFC 6455
  private-use gone code, distinct from `1013`). When the client reconnects with
  its cookie and `Last-Event-ID` / `?lastSeq=`, `TryReattach` misses and the
  transport opens a fresh connection through the host factory so a full page
  arrives.

There is one body per transport: `mapFuaranLive`, `mapFuaranLiveAsync`,
`mapFuaranLiveHosted`, `mapFuaranLiveWebSocket`, `mapFuaranLiveWebSocketAsync`
and `mapFuaranLiveWebSocketHosted` share the same per-transport pipeline as the
refusing hosted entries (`RemoteSession.ToHostConnection` presents the built-in
remote session as a `LiveHostConnection`, answering `LiveAdmission.Refused` when
its `Fuaran.MVU.Kernel.FixedRing` is full; `LiveAppConfig.Channel` and
`LiveWsConfig.Channel` configure the `Fuaran.MVU.Remote.Channel`, refusing
unauthenticated requests with **401** pre-stream / pre-accept when `Anonymous`
is `None`). What a hosted connection
then does with an event is host code: none of the driver's guarantees (the
declared update, the effect gate, G1 validation) apply to it. The rulings are
`docs/DECISIONS.md` D76 and D115; `src/Fuaran.UI.ServerDriven.AspNetCore/README.md`
shows a factory in full, and `src/Fuaran.UI.ServerDriven.WebSocket/README.md`
covers the WebSocket entry.

---

## Per-connection lifecycle + the single-instance boundary

The session model lives in **server memory keyed by connection id** – one
`RemoteSession` per live connection, hosting one `Fuaran.MVU.Runtime`. This is a
**single-instance assumption**: a multi-node host needs sticky sessions (route a
connection's events to the node holding its session) or a shared session store
(rehydrate the model on any node). Don't silently assume single-node – flag it at
deployment. The reconnect-replay layer is what makes a *brief* drop transparent;
a *node failover* needs the shared-store form, **shipped in Phase 155** (next
section): a shared `IFuaranSessionStore` lifts this boundary.

---

## Session durability (Phase 155) – checkpoint + journal-replay

Phase 152 holds the session in **server memory**, so a restart / deploy /
scale-out loses every in-flight session. Phase 155 closes that with the
`IFuaranSessionStore` seam, reusing primitives already shipped in
`Fuaran.UI.OpStream`: the hash-chain-linked `Checkpoint<'Msg>` (a rendered-tree
snapshot) + the `OpRecord<'Msg>` journal + `CheckpointedReplay`. **Tree-level
durability**: every applied `TreeOp` is appended to a hash-chained journal, and
the rendered tree is periodically checkpointed; reconstruction = latest
checkpoint ≤ head + replay the journal tail through the apply engine.

### The seam (six-portability-rules posture)

```fsharp
type IFuaranSessionStore<'Msg> =
    abstract member Checkpoint : sessionId:string * checkpoint:Checkpoint<'Msg> -> Async<unit>
    abstract member LoadLatest : sessionId:string -> Async<Checkpoint<'Msg> option>
    abstract member AppendOp   : sessionId:string * record:OpRecord<'Msg> -> Async<unit>
    abstract member OpsSince   : sessionId:string * sequence:int -> Async<OpRecord<'Msg> list>
```

A pure storage port – stateless between calls, identity-by-value (`sessionId` ==
the persisted `StreamId`). Two factories:

- `SessionStore.inMemory ()` – zero-config, single-node, lost on restart (the
  current 152 behaviour preserved).
- `SessionStore.overSink sink` – adapts any shipped `IOpStreamCheckpointSink`
  (the **Sqlite** durable / shared backend, or a future Redis) without the core
  knowing which.

### Wiring a connection

`RemoteSession.EnableDurability(store, ?sessionId, ?checkpointEvery, ?userId,
?clock)` turns it on **non-breakingly** – a connection constructed the 152 way
behaves exactly as before until you call it. When on, every applied step is
journaled (the durable journal advances in lock-step with the host's own
`OnApply` sink, which still fires – FGP 5), and the tree is checkpointed every
`checkpointEvery` ops. `CheckpointNow()` flushes on graceful disconnect /
explicit session-end.

### Reconstruction + integrity

```fsharp
SessionReplay.reconstruct store sessionId genesisTree
  : Async<Result<Node<'Msg> * int * string, SessionReconstructError>>
```

Loads the latest checkpoint, **verifies its snapshot hash**, **verifies the
journal tail's hash chain** (contiguous sequence + `PreviousHash` links +
recomputed `Hash`) – both *before* the apply engine runs – then folds the tail.
A tampered snapshot or a forked / corrupt segment surfaces an explicit
`SessionReconstructError` (`SnapshotHashMismatch` / `JournalIntegrity` /
`ReplayFailed`), never a silent bad resume. The returned `(tree, sequence,
headHash)` feeds `RemoteSession.ResumeFrom`, which restores the rendered tree
and pushes a single full-document baseline `Frame` so the reconnecting client
adopts the exact current DOM.

> **Tree vs model (`docs/DECISIONS.md` D116 (c)).** `SessionStore` stays
> tree-level here: reconstruction restores the **rendered tree** (`Node<'Msg>`),
> not the hand-authored `'Model` (which carries no generic wire codec). Because
> a session restored via tree-only `RemoteSession.ResumeFrom` holds a fresh
> initial `'Model`, `RemoteSession` **refuses subsequent inbound events**
> (`Refusal.Rejected`, closing the live channel so SSE answers `410 Gone` and
> WebSocket closes `4410`) rather than folding an event into a fresh `'Model`
> over a restored tree; the client starts a fresh session when it interacts.

### Deployment shapes

| Shape | Store | Survives restart? | Multi-node? |
|---|---|---|---|
| Single-node, in-memory | `SessionStore.inMemory ()` | No | No |
| Single-node, durable | `SessionStore.overSink (sqlite)` | Yes | No |
| Multi-node, shared | `SessionStore.overSink (shared backend)` + sticky-or-shared routing | Yes | Yes |

With a shared store, a reconnect on a **different node** reconstructs from the
shared backend – the single-instance boundary above is lifted. `SessionRegistry`
provides the in-process lifecycle bookkeeping (`Touch` / `End` /
`GarbageCollect(idleFor, now)`) to GC abandoned sessions; the store retains each
session's journal per its own retention / compaction policy (load-bearing for the
regulated / audited class).

---

## Form / input / local-state policy

`Binding.Local` (per-field buffer) is a client concern in the Fable tier (a
per-NodeId `React.useState` slot). The server-driven tier adopts policy **(b)**:
the field is **client-buffered**, and **the field's live DOM value IS the
buffer** – there is no separate shim-side state slot to seed. The server sees a
field's value only on a **flush**.

### The dividing line – round-trip vs buffer

| Interaction | Round-trips per event? | Why |
|---|---|---|
| `Button` click, `Select` change, tab / step / disclosure | **Yes** – one event → one server step | discrete, low-frequency; the model reacts immediately |
| **`Binding.Local` form field** `input` / `change` | **No – buffered** | typing is high-frequency; a per-keystroke round-trip would add input latency. The DOM value is the buffer; the server sees it on flush only |
| `Filters` text/choice input | **Yes** (debounceable via QW3) | a filter *is* the query – the server must re-resolve to reflect it |
| live-search input (`data-fuaran-debounce`) | **Yes, debounced** | wants server feedback, but batched |

So a field round-trips when its change *is* the interaction the server must react
to (a filter, a live search); it stays buffered when its change is just *typing
toward a later commit* (a form field). The line is **"does the model need this
value before the flush?"** – for a `Binding.Local` field the answer is no by
construction (that's what `Local` means), so it never round-trips per keystroke.

### The flush protocol (the shipped contract)

1. **Marker.** The server renderer marks each form-field control
   `data-fuaran-field="<fieldId>"` (the same additive shim-bridge pattern as
   `data-tab-index` / `data-filter-name`). The generic shim **suppresses** that
   field's `change` / `input` (policy (b) – nothing goes to the server per
   keystroke); the live DOM value is the buffer.
2. **`onSubmit` flush.** On a form `submit` the shim harvests every
   `data-fuaran-field` value into the submit payload (keyed by field id).
   `FormBuffer.step` then, after G1 + any Phase 156 validation, turns each
   `Binding.Local` field's buffered value into its `OnCommit` action (parsed
   through the binding's own `Parse`), folds them – in field-declaration order – 
   together with the form's `OnSubmit`, and runs the whole flush as **one**
   `update` → re-render → diff. Only the changed nodes patch; the form keeps its
   DOM identity, focus, and scroll (no full re-render, no flash).
3. **`Action.CommitLocal` flush.** An explicit "Apply" button
   (`OnClick = Action.CommitLocal fieldId`, the `LocalFlushTrigger.OnCommitAction`
   analogue) renders with `data-fuaran-commit="<fieldId>"`; the shim harvests
   just that field, and `FormBuffer.step` commits its buffered value without a
   full submit.
4. **Scope.** Only `Binding.Local` value bindings flush here – that is the
   per-field buffer the policy is about. A non-`Local` field is **not** buffered
   by this protocol (it had no client buffer), so enabling the flush is purely
   additive: a form built from non-`Local` fields behaves exactly as the
   pre-policy 152 path (only `OnSubmit` fires).
5. **Submit payload (Phase 820).** A `Call` (or `Notify`) in the form's
   `OnSubmit` – directly or `Chain`-nested – receives the harvested field
   values as its payload, keyed by field id: the HTML prior ("submitting posts
   the fields"), made real on the harvest that already exists. Included is
   every value the step-2 harvest delivered that names a **declared** field of
   the form – `Local` and non-`Local` alike, since every rendered control
   carries the `data-fuaran-field` marker – coerced as the shim read it
   (checkbox → bool, number → number, everything else its string value; a
   `null` – e.g. an empty number input – is omitted, the wire has no null; a
   pair control contributes its marker-carrying first input). A `Notify` gains
   the object merged into its payload under a `"fields"` key (an authored
   `"fields"` key wins – the merge never clobbers); a `Call`, which has no
   payload slot on the wire (`into` unchanged), receives the body
   `{"fields": {<id>: <value>, …}}` through the driver's
   `DriverServices.InterpretSubmitCall` seam (`None` default falls back to
   `InterpretHostEffect` with no body – the pre-820 behaviour). No wire
   change; an `OnSubmit` with no `Call`/`Notify` folds byte-identical actions.
   The `Local`/`CommitLocal` ceremony remains the precision path for
   cross-field choreography.

The buffer-flush composes with the Phase 156 validation half above
(`RemoteSession.EnableFormValidation`): on a valid submit the buffers commit and
the stale `data-fuaran-field-error` attributes clear; on an invalid submit the
field-error patches surface and **no** buffer is committed (the mutation is
suppressed). Both address fields by the `data-fuaran-field` marker. The worked
example is [`samples/server-driven/`](../samples/server-driven/) (`Form.fs` – a
buffered name + ranged age that commit on submit, plus an "Apply name" button
that commits one field via `CommitLocal`).

---

## Runtime form validation (Phase 156)

Fuaran's `Fuaran.UI.Validator` is **build-time**. The forms / wizard /
configurator class – a server-driven sweet spot – also needs a **runtime**
per-field feedback loop: submit values, the server validates them, field-level
errors come back. `Fuaran.UI.ServerDriven.FormValidation` is that round-trip.

On a form `submit` the driver runs a validator over the submitted values
(`ev.Payload`, keyed by field id) **before any mutation**:

- **invalid** → the session is unchanged, the output carries only the field-error
  patches (the mutation is **suppressed**); the rest of the form keeps its values
  + focus (no full re-render).
- **valid** → the field-error attributes are cleared and the normal step runs.

```fsharp
type FieldError = { FieldId: string; Message: string }
type FormSubmission<'Msg> = { FormNodeId: string; Form: FormSpec<'Msg>; Values: Map<string, LiveValue> }
type FormValidator<'Msg> = FormSubmission<'Msg> -> FieldError list   // host business rules, server-side
```

### Two layers – declared enforcement is non-bypassable

`FormValidation.enforceDeclared` re-checks the build-time-declared constraints
(`Required`, `RangedNumber` Min/Max) **server-side at runtime** – the build-time
validator cannot catch a client bypassing HTML5 validation (e.g. posting a number
as a string to dodge the spinner bounds). It runs **first, always**, composing
with the 152 G1 inbound gate, so "client validation is not a trust boundary" is
closed. The host `FormValidator` adds business rules on top
(`FormValidation.combine`); `FormValidation.declaredOnly` is declared enforcement
with no extra rules.

### Lowering – closure-free, idempotent

`FormValidation.lower form errors` emits the **full** field-error state: an
erroring field gets `data-fuaran-field-error="<message>"`, every other field has
the attribute removed. So it self-corrects – a field that just became valid drops
its stale error without a separate clear pass. The host CSS keys off the
attribute to surface the message inline (the styling is a host / Phase 158
concern; the patch + message is the data layer Phase 156 ships).

### Per-field vs whole-form

`enforceDeclared` / a host validator operate on a `Map<fieldId, LiveValue>`: one
entry for a **validate-on-commit** (per field, as the user leaves it), every
field for a **validate-on-submit** (whole form). Both lower to the same
field-error patch shape, so the shim handles them identically. (The per-field
*buffer* protocol – seeding the shim's `Binding.Local` state, the debounce vs
commit boundary – remains the 152 form-policy follow-on; Phase 156 specifies the
*validation* half of the round-trip.)

### Wiring

`RemoteSession.EnableFormValidation(validator)` is non-breaking – off until
called, so a connection without it submits exactly as the 152 path. The pure
`FormValidation.stepWithValidation validator session ev` is the directly-testable
core both the connection and a custom host use.

---

## Navigation + routing (Phase 157)

The content-site + wizard app classes need navigation. The server-driven tier
supports two modes, selected by the **host route table** (`Navigation.RouteResolver
= route -> Node tree option`):

- **Full-SSR route** (SEO-correct, the default for content): the resolver returns
  `None` → a real URL → a fresh `Renderer.Server` render served as a normal HTTP
  navigation. `Display.Link`'s `<a href>` is the crawlable, no-JS form. Lowered as
  `ClientEffect.Navigate route` (the shim sets `location.href`).
- **In-place tree swap** (app-like, for wizard steps / dashboard views): the
  resolver returns `Some routeTree` → the server diffs `currentTree → routeTree`,
  patches, and emits `ClientEffect.PushState route` so the URL updates **without a
  reload**.

**The resolver IS the mode switch** – if the host can render the route in-session
it's an in-place route, otherwise it's a full SSR route. Routing stays host-owned:
the language tier ships the mechanism, never an app's route table.

### URL + history

An in-place nav emits `ClientEffect.PushState route`; the shim calls
`history.pushState`. The shim also listens for `popstate` and round-trips a
`popstate` `LiveEvent` carrying the popped route – the routing layer swaps the
tree to match and does **not** push state again (the browser already moved).
`popstate` is not node-addressed, so it has no per-node/event/bounds check,
but since Phase 3355 both `popstate` and a dispatched `Action.Navigate(_, Self)`
pass through one shared route-to-resolver function (`Navigation.stepRoute`):

1. **Normalisation (Phase 2071):** a blank route – empty or whitespace – or a
   `popstate` carrying no route at all is declined for routing and handed to
   the ordinary step, so it never reaches the route table or a full reload.
2. **Destination check (`Sanitize.checkDestination` under `EgressClass.Route`):**
   runs **before** `CanDispatch` and **before** the host's `RouteResolver`. An
   unsafe scheme (`javascript:`, protocol-relative, etc.) or an undeclared
   egress origin performs nothing, emits no effect, and calls neither
   `CanDispatch` nor the resolver.
3. **Dispatch policy gate (`DriverServices.CanDispatch`):** the validated route
   is put to `CanDispatch` as `Action.Navigate(TextSource.Literal safeRoute,
   NavigateTarget.Self)`. A policy refusal records `RejectReason.DispatchDenied`
   (with the query-scrubbed route description), invokes `Driver.recordRejection`
   (and `OnReject` via `RemoteSession`), leaves the session tree unchanged,
   emits no patches or effects, and never calls the resolver – identical to a
   refused `Action.Navigate`.
4. **Host route resolution (`resolveNav`):** only a route that passed both
   checks reaches `RouteResolver`.

### Deep-link + reload correctness

A direct hit on an in-place route URL is a normal HTTP request the host SSRs with
`Renderer.Server` for full first paint – then the session drives in-place from
there. `Navigation.firstPaintTree resolver route` is the seam the host renders
that first paint through (`None` → the host's 404), so there are no
"only-reachable-by-clicking-from-home" dead routes.

### Wiring

`RemoteSession.EnableRouting(resolver)` layers routing over the (optionally
form-validating) step – non-breaking, off until called. The pure
`Navigation.resolveNav` / `Navigation.stepWithRouting` are the directly-testable
core. (In-place swap re-baselines the session's `Tree`; on the hand-authored
`'Model` path the route should be the tree the resolver returns for that route – 
intra-page reactive state belongs *inside* a route's tree via the normal loop, or
use the bounded path.)

---

## UX + latency-masking quick wins (Phase 158)

A bundle of small, additive features – the difference between "technically
interactive" and "feels good", plus the main mitigation for the tier's one
intrinsic cost (the per-interaction round-trip). Mostly the generic shim + the
reference CSS; no new packages.

**Shim + reference CSS (QW1–QW5)** – opt-in via reserved attributes the
`fuaran-live-patch.js` shim toggles and the reference CSS styles (browser-verified):

- **QW1 – in-flight state.** The interacting node gets `data-fuaran-pending` until
  its patch frame lands; the CSS dims it + shows a progress cursor + suppresses
  re-clicks. Large perceived-responsiveness payoff for the round-trip cost.
- **QW2 – connection-state affordance.** `<html data-fuaran-disconnected>` while
  the live stream is down → a non-scary "Reconnecting…" banner (pairs with
  152 reconnect-replay + 155 durability). Pure shim + CSS.
- **QW3 – declarative debounce.** `data-fuaran-debounce="<ms>"` on an input → the
  shim batches its `input`/`change` before sending – forms-heavy apps batch
  high-frequency input with no per-app code.
- **QW4 – optimistic local echo.** `data-fuaran-optimistic` → the shim echoes
  `data-fuaran-optimistic-active` immediately on click (a bounded, safe active
  state); the server patch reconciles. Closes most of the perceived-latency gap.
- **QW5 – focus / caret / scroll preservation.** The shim captures + restores
  focus, text caret, and scroll around a `ReplaceFragment`, so a fragment swap
  doesn't drop the user's place – important for the forms / wizard class. A
  `MoveNode` or `ReorderChildren` moves the live element with the browser's
  state-preserving `moveBefore`; where a browser has none, it puts back the
  focused element, its caret and scroll, and the moved element's own scroll
  (Phase 2528: a plain DOM move blurs the focused field and resets scroll, which
  the browser leg showed the earlier shim did).

> Reference-CSS edits follow the workspace sync discipline: the QW1/QW2/QW4 rules
> are added to BOTH `Fuaran.UI.Renderer/content/fuaran-reference.css` and the
> `@fuaran-ui/renderer` byte-copy in the same change-set.

**F# (QW6–QW7)** – headlessly tested:

- **QW6 – `DomPatch` conformance corpus.** The `TreeOp → DomPatch` corpus is the
  specification's `server-driven/` family (Phase 2528; see "The frame is a
  contract" above); `DomPatchCorpusTests` reads it, and the `DomPatchCorpus`
  `Build.fs` target runs it as a standalone CI gate (the DomPatch analogue of
  Phase 142's `SsrParity`). Cheap guard against silent patch-lowering drift.
- **QW7 – per-interaction telemetry.** `RemoteSession.EnableTelemetry(sink)`
  records `{ node, event, op/patch/effect counts, patch bytes, rejected }` per
  interaction to an `IInteractionTelemetrySink` (a ServerDriven-local seam – the
  shipped `IFuaranTelemetrySink` records the apply-engine's vocabulary, not a
  per-interaction shape). It is the signal for *which* surfaces want WebSocket vs
  SSE. Round-trip latency is host-measured (the driver is deterministic – no
  wall-clock), so a host stamps it by wrapping the sink.

---

## The bounded tree driver – driving *generated* apps (no `'Msg`)

> **Moved in 0.25.0 — this path now ships in `Fuaran.Program.Bounded`, not
> `Fuaran.UI.ServerDriven`.** `BoundedActions`, `BoundedDriver` and `resolveTree`
> (now `Resolve.resolveTree`) live in the program domain's package, because the
> same interpreter drives *two* placements of this loop — the server session
> described below, and a browser client — and "one algebra, two placements" only
> holds if there is exactly one interpreter. Behaviour is unchanged; the section
> below describes it as it still works, at its new address. Add a
> `Fuaran.Program.Bounded` package reference and `open Fuaran.Program.Bounded`
> (plus `.BoundedDriver` for the loop). The transport core this section builds on
> — `Validation`, `Lowering`, `DomPatch`, `ClientEffect` — is untouched and stays
> in `Fuaran.UI.ServerDriven`. See `STABILITY.md`, "Recorded breaking change —
> 0.25.0".

The driver above (`Driver` / `RemoteSession`) runs a **hand-authored** Elmish
`(Model, update, view)` loop on the server. But an AI-generated app has **no
hand-authored `update` / `'Msg` / `view`** – it is an **AI-emitted, wire-decoded
`Node<obj>` tree**. `BoundedDriver` is the second driver mode for that case: the
"model" is the tree's **state store** (a
`BindingResolver.BindingSources` value), and the "update" is **applying the
bounded `Action` set against that store** – no app-specific F# code, no Fable
compile, no `'Msg` type. The bounded language *is* the update loop.

```
inbound LiveEvent
  → G1 validate (Validation.validate — reused verbatim)
  → BoundedActions.runBoundedAction  (SetState mutates the store; Navigate /
      WriteToClipboard / ReadFileBody → closure-free ClientEffects; Chain folds;
      Notify / AiTool / Dispatch / Call / CommitLocal are no-ops — each emitting
      a readable BoundedDiagnostic, Phase 212)
  → resolveTree  (re-resolve the FIXED tree's bindings against the new store)
  → TreeOpDiff.diff  →  Lowering.lower  →  DomPatches + ClientEffects
```

### Why re-resolve into the tree (the binding-blind-diff problem)

The Track-A diff compares `Node` trees via canonical JSON, and a
`Binding.State(key, default)` canonical-encodes **identically regardless of the
store value** (it encodes the key + default, not the resolved value). So diffing
the raw decoded tree before/after a `SetState` yields **no ops** – the state
change is invisible. `resolveTree` fixes this: it substitutes every resolvable
binding with `Binding.Static (resolved value)` (and every bound `TextSource` with
its resolved `Literal`) **before** the diff, so a state change shows up as a real
`Binding.Static old → new` drift the diff can see and patch. (The hand-authored
path sidesteps this by baking state into the tree in its `view`; the bounded path
has no `view`.) Coverage is the documented coarse floor (the state-reactive
Display / Input / Layout kinds generators actually use; containers recurse
generically so structure is never lost; uncovered kinds pass through and extend
in a follow-on).

### The safety boundary – bounded language ⇒ no arbitrary code server-side

**This is the invariant the whole "run generated apps server-side" direction
rests on, and it is stated *and tested*, not assumed.** AI-emitted trees are
**bounded**: the wire format cannot carry arbitrary closures. The JSON decoder
neutralises every closure slot to an inert sentinel – `Action.Call`'s `onResult`
decodes to `fun _ -> box "<closure>"`, `ReadFileBody`'s `onRead` likewise,
`Binding.Computed` to a placeholder. `BoundedActions.runBoundedAction` enforces
the other half: it **never invokes** any closure carried by an `Action` (its only
mutation is the `State` write; its only outward effects are the closure-free
`ClientEffect`s). So a server driving a *generated* tree has **no
arbitrary-code-execution surface** – proven end-to-end (author a side-effecting
`Call`, send it over the wire, drive it: the authored closure is erased at the
wire boundary and never runs).

### Resource bounds (G2) – bounded language ⇒ no arbitrary code; bounded cost ⇒ no arbitrary cost

The no-closures invariant prevents arbitrary *code*; it does not prevent
arbitrary *cost* – a generated tree can still drive an enormous `Chain` or be
pathologically large. `InteractionBudget` caps both **per interaction**:
`MaxActions` (the bounded-action cascade size – a `Chain` flattens) and
`MaxNodes` (the re-resolve + diff tree cost, the work/memory proxy). A breach
surfaces a structured `BudgetExceeded` (the session is unchanged – no hang, no
mutation; default-deny by shape). The budget is **step/size-based, not
wall-clock** (no `Stopwatch` / `Date.now`), so it is Fable-clean and
deterministic – the same tree + event sequence bounds identically and is
unit-testable headlessly. `InteractionBudget.unlimited` is the trusted
single-tenant default; `InteractionBudget.defaults` is the conservative
multi-tenant cap. **Bounded code + bounded cost = safe to run untrusted generated
apps on shared / multi-tenant infrastructure** (the property Phase 154's
Fable-free vibe-coding emission cites).

**`MaxNodes` is a COST, not a node count (Phase 790).** A `Chart` or a
`DataGrid` is a *single node* carrying its own data, so a bare node count priced
a chart of ten thousand points the same as an empty one — a bounded-looking tree
with unbounded render work behind it. The tree cost therefore weights a
data-bearing node by the payload it carries (a chart: one per point × series; a
grid: one per row × column; a map / sparkline: one per point), counting only
`Binding.Static` payloads, since a `Query` / `State` binding's size is a
property of the host's store rather than of the untrusted tree. For a tree with
no data-bearing node the cost is exactly the node count it always was. A new
data-bearing kind joins the cost function, and the existing budget then sees it
with no host-side change — which is what stops the one-node-unbounded-cost shape
recurring.

> **Status:** shipped – `BoundedActions.runBoundedAction`, `BoundedDriver`
> (`init` / `step` / `resolveTree`), `InteractionBudget`, and the safety-boundary
> + G2 property tests. The form / `Binding.Local` per-field buffer protocol on
> the bounded path inherits the floor in *Form / input / local-state policy*
> above (the flushed value arrives as the input event → `SetState`); the explicit
> buffer-seeding protocol lands with the form sample. The `BoundedConnection`
> channel glue (the bounded analogue of `RemoteSession`) **has shipped** – as it
> predicted, `step` was transport-shaped already, so it was glue and not new
> design. It lives with the driver it sequences rather than here: the bounded
> driver moved out of this repository, and the package holding it consumes this
> one, so a connection over a bounded session cannot live on this side of that
> dependency. This tier's contribution is the transport seam, consumed unchanged.

---

## See also

- `src/Fuaran.UI.ServerDriven/README.md` – the package API + Track status.
- `src/Fuaran.UI.ServerDriven/content/fuaran-live-patch.js` – the generic shim.
- `docs/SSR.md` – server-side rendering (the first paint this tier patches onto).
- `docs/devtools-relay-server-driven.md` – why the DevTools relay does not reach
  this tier yet: the page holds no tree, and relay `apply` is coherent only on
  the bounded driver. Its third blocker — that driver having no channel
  connection — is closed; the note's foot records where that landed and the
  publish ordering it leaves behind for the remaining two.
- `SANITIZATION.md` – the string→DOM injection-safety contract every rendered
  fragment (including the lowering's re-rendered nodes) routes through.
