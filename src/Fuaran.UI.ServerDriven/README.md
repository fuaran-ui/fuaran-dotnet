# Fuaran.UI.ServerDriven

The transport-agnostic core for **server-driven interactivity** over a Fuaran tree — the third client tier (alongside the Fable client renderer and the Phase 143 `hydrateRoot` hydration), HTMX / Phoenix-LiveView / Blazor-Server-shaped: keep the Elmish `update` loop on the **server**, ship one tiny generic JS shim to the browser, and patch the DOM in place.

The loop: browser event on a `[data-fuaran-node-id]` element → server runs `update` → re-renders the tree → **diffs old→new into a `TreeOp` list** (`Fuaran.UI.OpStream.Replay.TreeOpDiff`) → **lowers each op to a `DomPatch`** (rendering HTML fragments via `Fuaran.UI.Renderer.Server` for structure-adding ops) → sends the patch → the shim applies it (targeted, no full re-render, no flash).

## What's here

- **`DomPatch`** — the lowered, closure-free, browser-applyable patch vocabulary (8 primitives: `SetAttr` / `RemoveAttr` / `SetText` / `ReplaceFragment` / `InsertFragment` / `RemoveNode` / `ReorderChildren` / `MoveNode`). The shim's entire instruction set. Tagged-object camelCase JSON.
- **`ClientEffect`** (from `Fuaran.ClientEffects`) — the parallel channel for client-only effects the server decides but the shim performs (`WriteToClipboard` / `Navigate` / `PushState` / `Focus` / `Download` / `ReadFileBody` / `Print` / `Confirm`), because they are inherently browser-side and have no DOM-mutation form. `Fuaran.UI.ServerDriven` declares no `ClientEffect` type, discriminator or codec of its own (`docs/DECISIONS.md` D112): consumers open `Fuaran.ClientEffects` directly, and `ClientEffectLowering.navigateTarget` maps `Fuaran.UI.Types.NavigateTarget` onto `Fuaran.ClientEffects.NavigateTarget`.
- **`Lowering`** — `TreeOp → DomPatch` (`Lowering.lower : renderFragment -> newTree -> TreeOp list -> DomPatch list`). Structural ops lower directly (`RemoveNode` / `ReorderChildren` / `MoveNode` / `InsertChild`→`InsertFragment`); content ops re-render the changed node (looked up in the post-apply tree) into a targeted `ReplaceFragment`; `Batch` flattens. **The HTML renderer is injected** (`renderFragment : Node<'Msg> -> string`) rather than a hard `Renderer.Server` dependency — keeps the core Fable-clean + dependency-light and dodges the `Node<obj>` cast; the host wires `Render.render`.
- **`content/fuaran-live-patch.js`** — the **generic browser shim** (shipped as package content under `content/`). App-agnostic, framework-free vanilla JS (~a few KB): event delegation on `[data-fuaran-node-id]`, a transport adapter (`connect`/`send` — the client mirror of `IFuaranLiveChannel`, default SSE-push + POST-receive), the `DomPatch` applier (addresses by node id; `MoveNode` / `ReorderChildren` relocate the *live* element, identity-preserving), and the `ClientEffect` performer. Auto-starts from `<script src="fuaran-live-patch.js" data-fuaran-live-stream="/live/stream" data-fuaran-live-send="/live/event">`, or call `FuaranLive.start(config, adapterFactory?)` explicitly (a WebSocket adapter is a drop-in — only the adapter object changes; the patch/effect/delegation core is transport-identical). `start()` is **restartable** — hosts that swap the live tree per page state call it repeatedly: each call closes the previous stream and re-points the once-wired document-level delegation at the new transport (no leaked `EventSource`, no duplicate sends). Click payloads bridge layout interactivity server-side: a tab-header click carries `payload.index` (from the server renderer's `data-tab-index`), a disclosure summary click carries `payload.open` (from the `<details>` state). Browser-verified via `samples/server-driven` (tabs + disclosure + repeated `start()`); no headless unit tests. It also publishes two read-only members for an inspecting DevTools relay peer — `treeSource` (the string `"upstream"`: this page holds no tree) and `isConnected()` (whether the stream is up right now, never a promise that a dispatched request will be answered). Both are FACTS such a peer previously had to infer, from this global merely existing and from the reconnecting-banner styling attribute; publishing them turns an inference into a contract. Nothing tree-shaped is exposed, deliberately: a tree reconstructed from the patches this shim has applied would carry the shim's idea of the tree rather than the host's, and no client could tell that it had received one.

- **`RemoteSession` and `RemoteFrame`** (Phase 3271, `docs/DECISIONS.md` D116) — every server-driven session the tier opens runs as a pure `Fuaran.MVU.Component` (`'view = Node<'Msg>`) over `Fuaran.MVU.Remote.Session` (`RemoteSession.fs`, under `#if !FABLE_COMPILER`). Inbound events resolve with `Driver.resolveEvent` (preserving opt-in `EnableFormValidation`, `EnableRouting`, `EnableTelemetry`, `EnableDurability`, and `EnableEffects`), sequence numbering (`Session.Frame`, `Session.Sequence`), principal stamping (`Session.Principal`, `Refusal.Anonymous`), the bounded inbound `Fuaran.MVU.Kernel.FixedRing` (`Refusal.QueueFull` -> `LiveAdmission.Refused`), and reconnect resync (`Request.Resync`, replaying view patches or a baseline and never a client effect) belong solely to `Fuaran.MVU.Remote.Session`, and `RemoteFrame.toWireFrame` (`RemoteFrameBody`) maps remote frames onto wire `Frame`s once.

### Resolving an event without stepping a session (Phase 3118)

`Driver.step` is the whole loop: validate, resolve, `update`, re-view, diff, lower. A host that runs
its own update loop needs only the first half, and `Driver.resolveEvent` is that half. It takes the
session's services, the tree the server last sent and the inbound `LiveEvent`, and returns either
the rejection (the `RejectReason` `step` gives) or an `EventResolution`: the messages to fold
through the host's `update`, in order, and the client effects the action carries.

```fsharp
match Driver.resolveEvent services lastSentTree ev with
| Ok resolution ->
    let model' = resolution.Messages |> List.fold (fun m msg -> update msg m) model
    // ...the host renders model', and performs or forwards resolution.Effects
| Error reason -> ... // a structured refusal; the host's state is unchanged
```

It is `step`'s own body, not a copy: the same G1 validation, the same `CanDispatch` decision, the
same recording of an invocation or a rejection through `ActionRecording`. It takes no model and no
update function, and it calls neither the view nor the diff. Folding its messages in order gives the
model `step` gives.

**What it resolves alone:** any event addressed to a node in the tree — a click, a change, a toggle,
a key, a chain of actions, the client effects an action lowers to (a navigation, a clipboard write,
a print, a confirm question), the answer to a confirm question (its continuation is read from the
tree and put to `CanDispatch` on its own), and a declarative filter chip's parameter write when
`ReResolution` is wired (the re-resolution's message comes last).

**What it does not cover — the layered paths a host takes on itself if it wants them:**

| Path | Over `step` as | Why the resolver does not do it |
|---|---|---|
| A buffered form flush | `FormBuffer.step` | A submit resolves to the form's buffered field commits plus `OnSubmit` carrying the harvested values: actions read from the payload, not from the event's node, each gated on its own. |
| Declared form validation | `FormValidation.stepWithValidation` | Failed validation answers with field-error patches, which are a view-side output, not messages. |
| An in-place route change | `Navigation.stepWithRouting` | A `Self` navigation swaps the session's tree for the route's, which is no message at all. `resolveEvent` returns the `Navigate` effect instead. |
| An awaited effect's message | `RemoteSession` | The message arrives later, from the host's own effect, not from an inbound event. |

A host closure that throws while the event resolves is recorded as `Failed` and re-raised. A throw in
the host's own `update`, after `resolveEvent` returns, is the host's to record.

### Live `Transform` sources — the per-session store (opt-in)

A `TransformSource.Live` binding runs a pipeline over a state-bound table and is read again on every
write. `LiveTransformStore` evaluates it incrementally — prime once, then advance the primed state
against what the edit changed — and the renderer consults one through `BindingSources.LiveTransforms`.
Somebody has to construct it and hold it for the life of a session; `LiveTransform.initSession` is
that composition:

```fsharp
let session, store =
    LiveTransform.initSession
        (LiveTransformOptions.identifiedBy "id")   // the host's options
        (fun () -> mySources)                      // read once per render
        Render.render                              // the host renderer, as a function of its sources
        DriverServices.createPermissive            // how the host builds its services
        update view initialModel
```

| Option | What it declares | Default |
|---|---|---|
| `Capacity` | How many live-`Transform` **sites** one session keeps primed at a time. At the bound the least recently used site is evicted, which is correctness-neutral — the next evaluation of an evicted site re-primes and answers the same table, having paid for it. | `64` (`LiveTransformDefaults.Capacity`) |
| `IdentityColumn` | The column whose value identifies a row — the key an edit stream addresses rows by. Nothing in a rendered tree declares one, so the host declares it here, once, for every site the session serves. | `""` — *none declared*. Correct on every site and restricting on none: a store with no row identity evaluates through the seam's reference path and answers exactly what a full evaluation answers, losing only the saving. |

`LiveTransformOptions.defaults` is both of the above; `LiveTransformOptions.identifiedBy "<column>"` is
the one-line opt-in for a host that knows its key column.

**The store is the session's.** `initSession` mints one per call, reachable only from that session's own
render closure and the handle it returns — there is no registry and no shared default, so two sessions
cannot see each other's primed results. Drop the session and the store goes with it. It holds no
unmanaged resource, so it is not `IDisposable`; an explicit session end that wants the primed tables
released early calls `store.Clear()`, which is correctness-neutral. Not opting in at all is today's path
exactly: every render evaluates the pipeline in full.


### Board snapshots — a hash that reproduces what a board showed (Phase 1885)

`BoardSnapshot` names everything a board's rendered data is a function of, so the same data renders
again anywhere: the **tree** (referenced: `sha256:` over its canonical wire text), each **live source**
(referenced: the op stream, its length and its head hash — a stream that has grown since still
reproduces the value it held), the **bound parameters** the tree reads (embedded as canonical values),
and the pinned **`Now`** and **locale** (embedded). The identifier is `sha256:` over the record's
canonical text.

```fsharp
// at the moment the board renders: which channels are live, and the head each was read at
let live = Map.ofList [ BoardChannel.State "orders", LiveSourceReplay.headOf "orders" ordersStream ]

match BoardSnapshot.capture tree sources live with
| Ok snapshot -> BoardSnapshot.hash snapshot, BoardSnapshot.encode snapshot   // id + record text
| Error refusals -> ...                                                         // why it cannot be

// anywhere later, on any host: the same data
BoardSnapshot.decode text
|> Result.mapError List.singleton
|> Result.bind (fun s -> BoardSnapshot.reproduce hostSources tree s (LiveSourceReplay.ofCore streams))
```

What cannot be reproduced is **refused, never approximated**: a live source the host keeps no op stream
of (`Unstreamed`), a `Computed` closure or `Custom` renderer the wire form does not carry
(`OpaqueReader`), a store value with no exact wire form (`NoWireForm`), a different tree
(`TreeMismatch`), and a stream whose prefix does not end at the recorded head (`SourceUnreproducible`).
A host capability's result is not in the record, so the reproduced sources answer every `Invoke` with a
typed error rather than a value. The reproducing host still supplies its own configuration — renderer,
i18n catalog, evaluation store.

`BoardSnapshot.publication` renders the record as an inert
`<script type="application/vnd.fuaran.board-snapshot+json">` element carrying its hash, which a host
places beside the board so an inspector can copy a verified repro without asking the host anything.

## Roadmap (Phase 152)

- ✅ Track A — the `TreeOp`-emitting diff (`Fuaran.UI.OpStream.Replay.TreeOpDiff`).
- **Track B (in progress)** — ✅ the `DomPatch` / `ClientEffect` wire vocabularies (this package), ✅ the `TreeOp → DomPatch` lowering (renderer injected), ✅ the generic JS shim, ✅ the granular `SetText` / `SetAttr` lowering of a mapped prop (Phase 2526; everything else re-renders the node via `ReplaceFragment` — see `docs/SERVER_DRIVEN.md`, "What a content write lowers to").
- **Track C (in progress)** — ✅ the **G1 inbound trust boundary** (`Validation.fs` — the non-negotiable default-deny gate: node-exists / event-legitimate-for-kind / payload-in-bounds / dispatch-policy-gated, mirroring the client `runAction` gate server-side), ✅ the **per-connection driver** (`Driver.fs` — `LiveSession` + `step`: validate → interpret → `update` → re-view → diff → lower → `DomPatch`/`ClientEffect`, with the server-closure win + the server-executable/client-only split). **Remaining:** the explicit per-field `Binding.Local` / `CommitLocal` form-buffer protocol (the floor — client-buffered, server-sees-the-flush — already holds).
- **Track D ✅** — the `IFuaranLiveChannel` transport seam + `Frame` + `InMemoryChannel` (`Channel.fs`), `RemoteSession` + `RemoteFrame` over `Fuaran.MVU.Remote.Session` (`RemoteSession.fs`, Phase 3271), the host-supplied connection contract (`LiveConnectionRequest`, `LiveHostConnection`, `LiveAdmission`, `LiveHostConnectionFactory`, plus Phase 3190's additive `LiveOpenRefusal`, `LiveHostConnectionOpener`, and `LiveHostConnection.tryStart`), transport-agnostic reconnect resync (`RemoteSession.Reattach` via `Fuaran.MVU.Remote.Request.Resync`), the SSE frame wire encoding (`FrameWire.fs`), and **both backends**: `Fuaran.UI.ServerDriven.AspNetCore` (SSE+POST, the v1 default — verified end-to-end via the sample) and `Fuaran.UI.ServerDriven.WebSocket` (the lower-latency drop-in; its structural identity to the SSE backend proves the seam is transport-neutral).
- **Track E ✅** — `fuaran-dotnet/docs/SERVER_DRIVEN.md` (architecture + transport analysis + the per-arm tables) and `samples/server-driven` (an SSR counter made live via the shim + the SSE backend, no client bundle).

**No platform-SDK dependency** appears anywhere here — the SSE framing is implemented here, not depended on.

Apache-2.0 licensed — see the repo [LICENSE](../../LICENSE).
