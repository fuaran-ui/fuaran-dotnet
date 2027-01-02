# Fuaran UI — language decisions (newest first)

Decisions about the **language contract** — the wire model, its vocabulary, and the rules a
conformant host must obey. Narrower than the roadmap (which records *work*) and wider than
`VOCABULARY.md` (which governs only whether a `NodeKind` may be admitted).

A decision earns a place here when it constrains every host and would otherwise have to be
re-derived from the code. Each entry states what was decided, what was rejected, and the
consequence.

---

## 2027-01-02 — D119: `SplitPanelSpec` gains optional `weightStateKey`, `collapsedStateKey`, `minWeight`, and `maxWeight` for interactive WAI-ARIA `role="separator"` resizing and collapsible panes

**Decided (Phase 3342).** `SplitPanelSpec` gains four optional wire-survivable fields at the `VOCABULARY.md` §2.1 spec-field tier — `weightStateKey: string option`, `collapsedStateKey: string option`, `minWeight: float option`, and `maxWeight: float option` — all omitted on the wire when `None`, leaving the 45-kind top-level `NodeKind` choice set unchanged and every pre-existing static `SplitPanel` document 100% byte-identical on the wire and in rendered HTML:

- **Wire shape and two-layer refusal (`FUARAN228`):** `weightStateKey` and `collapsedStateKey`, when present, must be non-blank strings that do not begin with the host-reserved `host.` prefix (`StateKeyPolicy.isHostReserved`). `minWeight` and `maxWeight`, when present, must be finite numbers satisfying `0.05 <= effectiveMin <= effectiveMax <= 0.95` (with `effectiveMin` defaulting to `0.05` and `effectiveMax` defaulting to `0.95`). Wire decoders across all five hosts refuse invalid keys or bounds with `WRONG_TYPE` at the offending field path (`$.kind.weightStateKey`, `$.kind.collapsedStateKey`, `$.kind.minWeight`, `$.kind.maxWeight`); `PreEmitValidate` mirrors the check under `FUARAN228` (`SplitPanelFieldInvalid`), and `UpdateProp` enforces the identical invariants when patching any of the four properties.
- **Static byte-identity and interactive state resolution:** When neither `weightStateKey` nor `collapsedStateKey` is set, `SplitPanel` renders its unchanged static two-pane container (`fuaran-layout-split-panel` holding `fuaran-split-pane-left` and `fuaran-split-pane-right` at `clamp(0.0, 1.0, weight)`). When either `weightStateKey` or `collapsedStateKey` is declared, the container carries `fuaran-split-interactive` (plus `fuaran-split-collapsed` and `data-collapsed="true"` when collapsed), resolves effective weight from `State[weightStateKey]` (falling back to `spec.Weight`, clamped to `[effectiveMin, effectiveMax]`), resolves effective collapsed state from `State[collapsedStateKey]` (defaulting to `false`), sets pane flex weights through `Csp.Declarations.splitPane` (`0.0` / `1.0` when collapsed, `resolvedWeight` / `1.0 - resolvedWeight` when open — emitting zero raw inline `style` attributes under `CspMode.Strict`), and emits a focusable WAI-ARIA `<div class="fuaran-split-divider" role="separator" aria-orientation="vertical" aria-valuemin="<pctMin>" aria-valuemax="<pctMax>" aria-valuenow="<pctNow>" aria-label="Resize panes" tabindex="0">` between the panes using deterministic half-up integer percentages `floor(x * 100 + 0.5)` (`0` when collapsed), followed by a `<button class="fuaran-split-collapse-toggle" type="button">` sibling when `collapsedStateKey` is set.
- **Client interaction and state-write gating:** Client renderers (`.NET`/Fable via extracted `SplitPanelControl.fs` keeping `Render.Layout.fs` strictly under 1,200 lines, and TypeScript in `Layout.tsx`) support pointer-capture horizontal dragging on the separator (`onPointerDown` / `onPointerMove` / `onPointerUp`, clamped to `[effectiveMin, effectiveMax]`), keyboard resizing (`ArrowLeft` / `ArrowDown` `-0.05`, `ArrowRight` / `ArrowUp` `+0.05`, `Home` `effectiveMin`, `End` `effectiveMax`), and collapse toggling (`Enter` / `Space` on the separator or clicking `.fuaran-split-collapse-toggle`). Every state write dispatches `Action.SetState` through the host's default-deny `CanDispatch` gate and refuses `host.`-prefixed keys. `BindingWalk.StateKeyFacts` records both reads and writes on `weightStateKey` and `collapsedStateKey`.
- **Cross-host parity:** Implemented in lockstep across `wire-format-fixtures`, `fuaran-dotnet` (riding the open `0.127.0` breaking draft slot; `Defaults.splitPanel`, `Fuaran.splitPanel`, C# `SplitPanelOptions`, and VB `<SplitPanel>` remain source-compatible), `fuaran-ts`, `fuaran-py`, `fuaran-go`, and `fuaran-rs`.

---

## 2027-01-02 — D118: `ButtonSpec` gains optional bounded `menu: ButtonMenuItem list` and optional `onClick` for split primary-plus-chevron buttons and compact secondary action menus

**Decided (Phase 3341).** `ButtonSpec` is extended at the `VOCABULARY.md` §2.1 spec-field tier with an optional omit-when-empty bounded action list `menu` (`ButtonMenuItem`: `action`, `disabled`, `icon`, `label`, `tone`) while relaxing `onClick` to optional whenever `menu` is non-empty, adding zero top-level `NodeKind` discriminators and keeping every existing single-action `Button` document 100% byte-identical on the wire and in rendered HTML:

1. **`ButtonMenuItem` shape, `ButtonSpec` modes, `WIRE_FORMAT` §21.1 list bound (`MaxButtonMenuItems = 32`), and two-layer rejection (`FUARAN227`).**
   - `ButtonMenuItem<'Msg>` carries five fields in canonical Ordinal wire key order: required `action: Action<'Msg>`, omit-at-`false` `disabled: bool`, optional non-whitespace `icon: string option`, required non-whitespace `label: TextSource`, and omit-at-`ToneVariant.Default` `tone: ToneVariant`.
   - `ButtonSpec<'Msg>` carries optional `onClick: Action<'Msg> option` and omit-at-`[]` `menu: ButtonMenuItem<'Msg> list`:
     - **Single-action button** (`onClick = Some action`, `menu = []`): identical on the wire (`menu` omitted) and in DOM markup to pre-3341 `Button`.
     - **Split button** (`onClick = Some primaryAction`, `menu` non-empty): renders an inline `role="group"` container pairing the primary `<button>` with a dedicated chevron menu trigger (`aria-label="More actions for <label>"`, or `"More actions"` when `<label>` resolves blank).
     - **Pure action-menu button** (`onClick = None`, `menu` non-empty): renders a single trigger control (`<label>` plus chevron) whose activation opens the secondary action menu without dispatching a primary action.
   - `WIRE_FORMAT.md` §21.1 / §21.13 sets **`max button menu items` = `32`** (`WireLimits.MaxButtonMenuItems = 32`). Every conformant wire decoder refuses a `menu` array exceeding `32` items with `LIMIT_EXCEEDED` at `$.kind.menu` (and `LimitExceeded` on `UpdateProp`).
   - A `Button` supplying neither `onClick` nor a non-empty `menu` is refused across all five wire decoders (`MISSING_FIELD` at `$.kind` when both `onClick` and `menu` are absent; `WRONG_TYPE` at `$.kind.menu` when `onClick` is absent and `"menu": []` is supplied), in Draft 2020-12 `schema.json` (`anyOf` + `maxItems: 32`), in `UpdatePropReach` (refusing an `UpdateProp` on `Button.OnClick` or `Button.Menu` that would leave both empty), and at pre-emit validation via **`FUARAN227`** (`ButtonMenuInvalid`). Statically empty/whitespace literal item `label` (`WRONG_TYPE` at `$.kind.menu[i].label`) and empty/whitespace item `icon` (`WRONG_TYPE` at `$.kind.menu[i].icon`) are likewise refused at both decode/schema and pre-emit validation (`FUARAN227`).

2. **Default-deny `CanDispatch` routing, disabled item enforcement, and tree walks.**
   - Every `ButtonMenuItem.action` and `ButtonMenuItem.label` participates in `Action.map` / `Node.map`, `BindingWalk`, `AffordanceInertness`, `DeadOnDecode`, `Operability`, `AiTools`, `Fuaran.UI.Program` (`UiWitness` and Rust `bounded`), `AdaptiveCard` / `Resume`, and `Fuaran.UI.ServerDriven`.
   - Every menu item activation routes exclusively through the host's default-deny `CanDispatch` gate. When either the enclosing `ButtonSpec.disabled` binding resolves `true` OR an individual `ButtonMenuItem.disabled` is `true`, that item emits native `disabled` and `aria-disabled="true"`, suppresses client execution, and is refused with `NodeUnavailable` in `ServerDriven` (`Validation.disabledDetail`).

3. **WAI-ARIA client menu interaction and deterministic `<details>` SSR disclosure floor.**
   - On `.NET`/Fable (`ButtonMenuControl.fs`) and TypeScript (`@fuaran-ui/renderer`), the menu trigger `<button>` carries `aria-haspopup="menu"`, `aria-expanded`, and `aria-controls`, opening `<div class="fuaran-button-menu-list" role="menu">` (mounted with `hidden` while closed) containing `<button type="button" role="menuitem" data-menu-index="<i>">` items with roving `tabindex` (`ArrowDown`, `ArrowUp`, `Home`, `End` skipping disabled items where enabled items exist), `Enter`/`Space` activation, `Escape` close returning focus to the trigger button, and outside-pointer dismiss.
   - Across all five SSR renderers (`.NET`, TypeScript, Python, Go, Rust), non-empty `menu` renders a deterministic zero-JS `<details class="fuaran-button-menu">` disclosure with `<summary>` trigger and the identical `fuaran-*` class vocabulary and zero inline `style` attributes (`CspMode.Strict`-clean).

**Rejected.** Minting separate `NodeKind.SplitButton` or `NodeKind.MenuButton` top-level kinds was rejected under `VOCABULARY.md` §2.1 because both are secondary-action refinements of `Button` and would permanently tax kind disambiguation against `Button`, `Select`, and `Disclosure`. Requiring authors to hand-wire four-node `Button` + boolean `State` key + `Modal(Popover)` trees for compact overflow or split actions was rejected because it inflates tree size, leaks transient popup open/close state into durable application state, and forfeits built-in WAI-ARIA `menu`/`menuitem` keyboard roving and zero-JS `<details>` SSR disclosure.

**Consequence.** Wire and authoring extension across `wire-format-fixtures`, `fuaran-dotnet` (riding the open `0.127.0` breaking draft slot because `ButtonSpec.OnClick` widens from `Action<'Msg>` to `Action<'Msg> option`, while `Defaults.button`, `Fuaran.button`, C# `Fuaran.Button`, and VB `<Button>` remain source-compatible), `fuaran-ts`, `fuaran-py`, `fuaran-go`, and `fuaran-rs`; pre-existing single-action `Button` fixtures and rendered HTML remain 100% byte-identical.

---

## 2027-01-02 — D117: `DataGridSpec` gains optional `parentKeyField` and `expandedStateKey` for WAI-ARIA `role="treegrid"` multi-column hierarchies with deterministic cycle breaking and a static-expanded SSR floor

**Decided (Phase 3340).** `DataGridSpec` gains two optional wire-survivable string fields at the `VOCABULARY.md` §2.1 spec-field tier — `parentKeyField` and `expandedStateKey` — both omitted on the wire when `None`, leaving the 45-kind top-level `NodeKind` choice set unchanged and every flat `DataGrid` document 100% byte-identical on the wire and in rendered HTML:

1. **Wire-decode, JSON Schema, and pre-emit validation invariants (`FUARAN226`).**
   - `parentKeyField`, when present, MUST be a non-empty, non-whitespace column name, requires `rowKeyField` to be present on the same `DataGridSpec`, and MUST NOT equal `rowKeyField` (`WRONG_TYPE` at `$.kind.parentKeyField` across all five wire decoders, Draft 2020-12 `pattern` + `dependentRequired` in `schema.json`, and `FUARAN226` `TreeGridFieldInvalid` at pre-emit validation). `BindingReadSet` and `FUARAN114` ground `parentKeyField` alongside `rowKeyField`.
   - `expandedStateKey`, when present, MUST be a non-empty, non-whitespace State key and MUST NOT start with the host-reserved `host.` prefix (`WRONG_TYPE` at `$.kind.expandedStateKey` across all five wire decoders, `FUARAN226` and `FUARAN149` at pre-emit validation). `BindingWalk` attributes `expandedStateKey` as both a State read and a State write on `DataGrid`, and `gridOwnStateKeys` admits `Query.dependsOn` re-run edges on it without raising `FUARAN075`.
   - Top-level `UpdateProp` (§3.4) reaches `ParentKeyField` and `ExpandedStateKey` on `DataGrid` under the same invariants.

2. **Deterministic hierarchy derivation, cycle detection, and expanded-set resolution (parity-locked across `.NET`, TypeScript, Python, Go, and Rust).**
   - Over the grid's sorted rows (`sortStateKey` over `defaultSort`, else input order), each row `i` projects `k_i = row[rowKeyField]` and `p_i = row[parentKeyField]` via `RowProjection.string_`. Non-empty keys map to their first occurrence index in the sorted list.
   - Row `i`'s raw parent is the index matching `p_i` when `p_i` is non-empty and matches a row in the resolved set. Following raw parent links from `i` up to `N` steps detects whether `i` lies on a parent cycle (`i ->+ i`, including self-loops `i -> i` and multi-row cycles): every row on a cycle has its parent link broken (`effectiveParent = None`) and promotes deterministically to a top-level root (`level = 1`), while non-cycle descendants of a promoted cycle node remain attached beneath it at `level + 1`. Sibling order within every parent preserves the sorted/input order, and pre-order DFS visits every row in finite `O(N)` steps with zero dropped rows.
   - When `expandedStateKey` is present AND exists in `sources.State`, string elements of the held JSON array form the open key set (non-array values or non-string items yield no open keys, matching `TreeModel.expandedOfJVal`), and descendants of any parent row whose key is outside that set are omitted from the visible flattened row list before pagination and windowing. When `expandedStateKey` is `None` OR not yet present in `sources.State` (including unseeded SSR), ALL parent rows default to expanded (`isExpanded = true`), establishing the deterministic static-expanded SSR floor.

3. **WAI-ARIA `role="treegrid"` markup, strict-CSP logical indentation, and client interaction.**
   - When `parentKeyField` is `Some`, `<table class="fuaran-grid...">` carries `role="treegrid"`, each rendered body `<tr class="fuaran-grid-row...">` carries `role="row"` and `aria-level="<1-based depth>"`, and parent rows (`hasChildren = true`) carry `aria-expanded="true"` or `aria-expanded="false"` (leaf rows omit `aria-expanded` per WAI-ARIA 1.2 `treegrid`).
   - The first data cell (`colIndex = 0`) carries `class="fuaran-grid-cell fuaran-grid-cell-tree-lead"`, indented in `fuaran-mechanics.css` via logical `padding-inline-start` rules on `.fuaran-grid[role="treegrid"] tr[aria-level="..."] > .fuaran-grid-cell-tree-lead` with zero inline `style` attributes (`CspMode.Strict`-clean).
   - When `expandedStateKey` is `Some`, parent rows carry `tabindex="0"` and prepend `<button class="fuaran-grid-tree-toggle" type="button" aria-label="Collapse row">▾</button>` (or `"Expand row"` with `▸` when collapsed) inside the lead cell, while leaf rows prepend `<span class="fuaran-grid-tree-spacer" aria-hidden="true"></span>`; when `expandedStateKey` is `None`, no toggle button is emitted (avoiding a dead affordance). On `.NET`/Fable and TypeScript clients, clicking the toggle button (with `stopPropagation`) or pressing `ArrowRight` on a collapsed parent / `ArrowLeft` on an expanded parent writes the updated open parent-key string array to `expandedStateKey` via `Action.SetState` (starting from all parent keys when the slot was not yet in `State`). External `AgGridAdapter` declines delegation (`None`) when `parentKeyField` is `Some` so AG Grid Community never flattens a treegrid.

**Rejected.** Minting a separate `NodeKind.TreeDataGrid` was rejected under `VOCABULARY.md` §2.1 because hierarchical roll-up tables share `DataGrid`'s entire column, formatting, sorting, paging, windowing, and selection contract and differ only by parent linkage and branch expansion; adding a 46th top-level kind would permanently tax disambiguation against `DataGrid` and `Tree`. Emitting inline `style="padding-inline-start:..."` attributes per cell was rejected because `CspMode.Strict` forbids raw inline `style` attributes and cross-host SSR parity requires identical class/attribute output without per-host style nonces.

**Consequence.** Additive wire and authoring extension across `wire-format-fixtures`, `fuaran-dotnet` (riding the open `0.127.0` draft slot), `fuaran-ts`, `fuaran-py`, `fuaran-go`, and `fuaran-rs`; flat `DataGrid` fixtures and outputs are 100% byte-unchanged.

---

## 2027-01-01 — D116: every built-in server-driven session runs as a `Fuaran.MVU` component over `Fuaran.MVU.Remote.Session`, `LiveConnection` is deleted, `RemoteFrame.toWireFrame` owns the wire-frame projection once, `Driver.init` / `Driver.step` stay for remaining pure callers, and tree-only `SessionStore` restores refuse inbound events

**Decided (Phase 3271).** `Fuaran.UI.ServerDriven` previously maintained a second server session loop (`LiveConnection` in `Channel.fs`) beside `Fuaran.MVU.Remote.Session`, with its own monitor lock, integer sequence counter, 512-frame `ResizeArray<Frame>` replay buffer, window arithmetic (`Reattach` / `Resync`), and unguarded tree-only `ResumeFrom`. `Fuaran.MVU` / `Fuaran.MVU.Remote` are raised from `0.4.0` to `0.6.0` (on `Fuaran.Core` `0.49.2` and `Fuaran.ClientEffects` `0.2.0`), `LiveConnection`, `LiveConnectionDefaults`, `ResyncOutcome`, `LiveHostConnection.ofLiveConnection`, and `RelayChannel.Reattach(LiveConnection<...>)` are deleted, and `RemoteSession<'Model, 'Msg>` (`src/Fuaran.UI.ServerDriven/RemoteSession.fs`, under `#if !FABLE_COMPILER`) hosts every built-in server-driven session as a `Fuaran.MVU` component over `Fuaran.MVU.Remote.Session`:

1. **(a) One canonical remote-frame projection (`RemoteFrameBody` and `RemoteFrame.toWireFrame` in `Fuaran.UI.ServerDriven`).**
   - `RemoteFrameBody` (`ViewPatches of DomPatch list | ClientEffect of ClientEffect`), `RemoteFrame.toWireSeq`, and `RemoteFrame.toWireFrame` live once in `Fuaran.UI.ServerDriven` (`RemoteSession.fs`).
   - `Frame.Baseline(n, ViewPatches patches)` advances `lastViewFrameNumber` to `n` and emits `{ Seq = toWireSeq n; Patches = patches; Effects = [] }`; `Frame.Patch(n, ViewPatches patches)` suppresses empty patch lists (leaving `lastViewFrameNumber` unchanged) and otherwise advances `lastViewFrameNumber` to `n` and emits `{ Seq = toWireSeq n; Patches = patches; Effects = [] }`; `Frame.Effect(_, ClientEffect effect)` leaves `lastViewFrameNumber` unchanged and emits `{ Seq = toWireSeq lastViewFrameNumber; Patches = []; Effects = [ effect ] }`; `Frame.Refused` emits `None` on the wire stream.
   - `Fuaran.UI.Orchestration`'s duplicate frame body and mapper in `SessionActor` are to be deleted when `Fuaran.UI.Orchestration` takes this release: a move, never a copy.

2. **Component loop, principal admission, fixed ring, and resync (`RemoteSession.fs`, `LiveLimits.fs`, `AspNetCore/Endpoints.fs`, `WebSocket/Endpoints.fs`).**
   - `RemoteSession<'Model, 'Msg>` wraps the application's `(Model, Update, View)` as a pure `Fuaran.MVU.Component` whose `'view` is `Node<'Msg>`. Inbound events resolve against `Session`'s last-sent `Node<'Msg>` via `Driver.resolveEvent` (preserving opt-in `FormBuffer` / `FormValidation`, `Navigation` route resolution, `InteractionTelemetry`, `OnReject`, `OnApply`, `SessionStore`, and sequential off-thread `EffectOutbox` execution that discards uncommitted effects if `update` throws) and fold their resolved messages atomically in one component step.
   - `Fuaran.UI.ServerDriven` holds zero sequence counter, zero inbound queue, and zero replay buffer or window math of its own: view frame numbers (`Session.Frame`), call sequence monotonicity (`Session.Sequence`, `Refusal.OutOfSequence`), the bounded inbound `Fuaran.MVU.Kernel.FixedRing` (`LiveLimits.InboundQueueCapacity`, default `64`, `Refusal.QueueFull`), and reconnect catch-up (`Request.Resync` over `LiveLimits.ReplayHistoryCapacity`, default `512`) belong solely to `Fuaran.MVU.Remote.Session`.
   - `LiveAppConfig<'Model, 'Msg>` and `LiveWsConfig<'Model, 'Msg>` both carry `Channel: Fuaran.MVU.Remote.Channel` (default `RemoteSession.defaultChannel`, named `"fuaran.live"` and admitting anonymous visitors as `Principal.Foreign "anonymous"`) and `ConfigureConnection: string -> RemoteSession<'Model, 'Msg> -> unit`. `mapFuaranLive`, `mapFuaranLiveAsync`, `mapFuaranLiveWebSocket`, and `mapFuaranLiveWebSocketAsync` map a non-empty resolved principal `p` to `Some(Principal.User p)` and `""` to `None`. When a host configures `Channel.named "..."` (`Anonymous = None`), `None` is refused via `Session.Open` → `Refusal.Anonymous` → `LiveOpenRefusal.Unauthenticated` → HTTP **`401`** pre-stream / pre-accept without invoking `MakeSession`, setting a stream cookie, or registering a connection.
   - When the kernel's `FixedRing` is full (`Refusal.QueueFull`), `RemoteSession.Handle` answers `LiveAdmission.Refused`, which SSE answers **`429 Too Many Requests`** and WebSocket answers with close **`1013`** (`TryAgainLater`), keeping the connection registered for reconnect. The hosted entries (`mapFuaranLiveHosted*`, `mapFuaranLiveWebSocketHosted*`) keep their Phase 3119 / Phase 3190 meaning unchanged.

3. **(b) `Driver.step` and `Driver.init` remain in this phase; remaining callers and retirement conditions.**
   - `Driver.step` and `Driver.init` (alongside `Driver.initWithEffects` and `Driver.stepAsync`) keep their meaning in `Driver.fs` as pure step and initialiser functions.
   - Verified remaining callers:
     - Outside `fuaran-dotnet`: `Fuaran.UI.Orchestration`'s stored-page host (`StoredPage.fs` and its parity suite `StoredViewTests.fs`). (`Fuaran.UI.Program`'s `BoundedConnection` and `BoundedDriver`, `samples/catalog`, and the orchestrator demo call `BoundedDriver.init` and `BoundedDriver.step`, not `Driver.init` or `Driver.step`.)
     - Inside `fuaran-dotnet`: `MakeSession` / `AsyncSessionFactory` factories constructing `LiveSession<'Model, 'Msg>` values for `RemoteSession` (`samples/server-driven/Program.fs` and transport test suites), `LiveTransform.initSession` / `initSessionWith`, and pure step wrappers and suites (`FormBuffer.step`, `FormValidation.stepWithValidation`, `Navigation.stepWithRouting`, `DriverTests`).
   - Retirement path: `Driver.step` and `Driver.stepAsync` can retire once `Fuaran.UI.Orchestration`'s stored-page host migrates onto `RemoteSession` / `Driver.resolveEvent` (or the program bridge of Phase 3272) in its consumer raise and the pure form/navigation wrappers narrow to event resolution; `Driver.init` / `Driver.initWithEffects` can retire if transport session factories construct `Fuaran.MVU.Component` directly in place of `LiveSession<'Model, 'Msg>`.

4. **(c) Durability (`SessionStore.fs`) stays tree-level here, and restored sessions without a restored model refuse inbound events.**
   - `SessionStore.fs` (`IFuaranSessionStore<'Msg>`, `SessionJournal`, `SessionReplay.reconstruct`) stays tree-level (`Fuaran.UI.OpStream` `Checkpoint<'Msg>` snapshots + hash-chained `OpRecord<'Msg>` `TreeOp` journal) rather than moving to `Fuaran.MVU.Session`'s runtime step log here: hand-authored `'Model` and `'Msg` types carry no generic wire codec in `Fuaran.UI.ServerDriven` (which `Fuaran.MVU.Session` step-log persistence requires), and existing SQLite `IOpStreamCheckpointSink` stores verify and replay `TreeOp` chains for audit and read-only DOM recovery without `'Model` serialisation.
   - Previously, `LiveConnection.ResumeFrom` put back the reconstructed `Node<'Msg>` tree alone while leaving the connection's `'Model` at its fresh initial value, so the first inbound event after a restart folded into the fresh `'Model` and corrupted the session. `RemoteSession.ResumeFrom(tree, sequence, headHash)` now pushes the single full-document baseline frame of `tree` and marks the session's model unrestored: every subsequent inbound event is refused (`Refusal.Rejected`) without folding into the fresh `'Model` and closes the channel (`liveChannel.Close()`, surfacing `410 Gone` on SSE and close `4410` on WebSocket per `D115`) so the client starts afresh.

5. **(d) Browser wire contract (`FrameWire`) and recorded-exchange fixtures.**
   - `content/fuaran-live-patch.js` and `FrameWire` (`encodeJson`, `encodeSse`, `{ "seq": N, "patches": [...], "effects": [...] }`) are untouched. Replaying a recorded multi-step exchange through the pre-3271 `FormBuffer.step` / `Driver.step` loop and through `RemoteSession` (`RemoteSessionTests.fs`) yields identical `DomPatch` sequences, identical `ClientEffect` sequences, identical `OnReject` audit records, and identical final `'Model` and `Node<'Msg>` values, with two documented framing consequences of `Fuaran.MVU.Remote.Session`:
     - **Post-boot view `Patch` frames start at `Seq = 2` (`Baseline = 1`).** `Fuaran.MVU.Remote.Session` numbers view frames from `1`: boot emits `Frame.Baseline(1L, ...)` (suppressed on the wire for fresh SSR opens where `LastSeq = None`, since the browser already painted the SSR HTML, and pushed as `{"seq":1,"patches":[{"kind":"ReplaceFragment","nodeId":"root","html":"..."}],"effects":[]}` when `LastSeq.IsSome` on a fresh open). The first post-boot view patch is therefore `Seq = 2`:
       - Pre-3271 first patch frame: `id: 1\nevent: patch\ndata: {"seq":1,"patches":[{"kind":"ReplaceFragment","nodeId":"count","html":"<f id='count'/>"}],"effects":[]}\n\n`
       - `RemoteSession` first post-boot patch frame: `id: 2\nevent: patch\ndata: {"seq":2,"patches":[{"kind":"ReplaceFragment","nodeId":"count","html":"<f id='count'/>"}],"effects":[]}\n\n`
       The browser shim tracks `frame.seq` opaquely as its latest cursor (`lastSeq` / `Last-Event-ID`), requiring no shim change.
     - **`ClientEffect` frames travel separately from view `Patch` frames.** View diffs travel as numbered `Frame.Patch(n, ViewPatches patches)` retained in `Session`'s resync ring, whereas client effects travel through `Session.Effect(ClientEffect effect)` as `Frame.Effect(id, ClientEffect effect)` (neither numbered as a view frame nor retained in the resync ring) and project onto wire frames tagged with `lastViewFrameNumber`:
       - Pre-3271 combined frame: `{"seq":1,"patches":[{"kind":"ReplaceFragment","nodeId":"count","html":"..."}],"effects":[{"kind":"WriteToClipboard","text":"copied:1"}]}`
       - `RemoteSession` separated frames:
         - View patch frame (retained for resync): `{"seq":2,"patches":[{"kind":"ReplaceFragment","nodeId":"count","html":"..."}],"effects":[]}`
         - Client effect frame (delivered once, excluded from resync): `{"seq":2,"patches":[],"effects":[{"kind":"WriteToClipboard","text":"copied:1"}]}`
       The browser shim processes each frame's `patches` and `effects` in arrival order, producing identical live browser behaviour while ensuring `Request.Resync` replays only view patches (or a baseline) and never re-executes a client effect.

**Rejected.** Keeping `LiveConnection` as an adapter around `RemoteSession` was rejected because `LiveConnection`'s public contract (`Resync: int -> int`, `Reattach: int * (unit -> unit) -> ResyncOutcome`, `Rebaseline: unit -> unit`, `Sequence: int`) exposed the tier-owned counter and replay-window outcome that `Fuaran.MVU.Remote.Session` replaces. Bundling `ClientEffect`s inside `RemoteFrameBody.ViewPatches` was rejected because `Fuaran.MVU.Remote.Session` retains view frames in its resync history ring and would then replay client effects on reconnect, violating P16. Allowing events after a tree-only `SessionStore` restore without a restored `'Model` was rejected because folding into a fresh `'Model` overwrites the restored state on the first interaction.

**Consequence.** Breaking public-surface change in `Fuaran.UI.ServerDriven`, `Fuaran.UI.ServerDriven.AspNetCore`, and `Fuaran.UI.ServerDriven.WebSocket` (riding the untagged `0.127.0` breaking draft slot; `Fuaran.UI.Program` public surface is unchanged). Every server-driven session now shares one runtime, one bounded `FixedRing` queue, one monotonic sequence and resync implementation, and one wire-frame mapper (`RemoteFrame.toWireFrame`).

---

## 2027-01-01 — D115: host-supplied live connections gain additive open refusal (`LiveOpenRefusal`), immediate teardown on `request.Channel.Close()`, SSE `410 Gone`, and WebSocket close code `4410`, leaving `LiveAdmission` a two-case union

**Decided (Phase 3190).** After Phase 3119 (`D76`), a host running behind `mapFuaranLiveHosted` or `mapFuaranLiveWebSocketHosted` had two places where the transport gave it no honest signal: (1) a factory that wished to decline opening a connection (unknown caller, forbidden caller, missing target, host at capacity) could only throw and surface a `500`, and (2) when the host ended a live connection via `request.Channel.Close()`, the connection stayed registered for `ReconnectGrace` and subsequent SSE event POSTs with a valid token were answered `204` and silently dropped, while WebSocket sockets closed without a gone code distinguishing host teardown from `1013` (try again later).

1. **Additive open-refusal surface (`Fuaran.UI.ServerDriven/Channel.fs`, `AspNetCore/Endpoints.fs`, `WebSocket/Endpoints.fs`).**
   - Added closed four-case union `[<RequireQualifiedAccess>] type LiveOpenRefusal = Unauthenticated | Forbidden | NotFound | Busy` with `LiveOpenRefusal.statusCode` mapping cleanly to `401`, `403`, `404`, and `503`, plus `type LiveHostConnectionOpener = LiveConnectionRequest -> Async<Result<LiveHostConnection, LiveOpenRefusal>>` and `LiveHostConnection.tryStart`.
   - Added `mapFuaranLiveHostedWithRefusal` and `mapFuaranLiveWebSocketHostedWithRefusal` beside `mapFuaranLiveHosted` and `mapFuaranLiveWebSocketHosted`, sharing the single per-transport body (`mapWith`). On `Error refusal`, SSE answers the status before writing stream headers or setting a cookie and WebSocket refuses the upgrade pre-accept with the same status; both write an empty body (revealing only the status class), register nothing, and release the `LiveConnectionLimiter` slot.
   - Unhandled non-cancellation throws from either hosted factory are caught before headers or upgrade accept, logged at `Error` via `ILoggerFactory` (stderr fallback), answered `500` with an empty body and no cookie, and leave nothing registered.

2. **Immediate host teardown and gone signalling.**
   - `openFresh` on both transports keeps `RelayChannel` internal and hands `request.Channel` a thin wrapper whose `Close()` atomically marks the connection host-closed, removes only that registered connection handle from the registry immediately (not after `ReconnectGrace`), and runs eviction (cancelling `request.Lifetime` and closing the relay). Transport disconnect, idle timeout, outbound-queue overflow, and reconnect takeover never invoke `request.Channel.Close()`, so they preserve `ReconnectGrace`.
   - On SSE+POST (`POST EventPath`), an event whose correlation token verifies against the principal but whose connection is not in the registry is answered **`410 Gone`** (missing, forged, and cross-principal tokens still answer **`401`**).
   - On WebSocket (`pump`), a queue completion with the host-closed flag set sends RFC 6455 private-use close status **`4410`** (`Endpoints.GoneCloseStatusCode`, in the `4000–4999` application range, distinct from `1013` Try Again Later, which keeps the connection registered for reconnect).
   - When a client reconnects after a host close carrying its cookie and `Last-Event-ID` or `?lastSeq=`, `TryReattach` misses and `openFresh` invokes the host factory for a fresh connection so a full page (`DomPatch.ReplaceFragment`) arrives.

**Rejected.** Adding a third case (such as `Gone`) to `LiveAdmission` was rejected for two reasons: (1) adding a case to a public closed union is a breaking change for every exhaustive match over `LiveAdmission`, violating this phase's strictly additive public-surface requirement; and (2) it conflates three distinct lifecycle moments — per-event back-pressure on a live session (`LiveAdmission`), open-time refusal before a connection exists (`LiveOpenRefusal`), and asynchronous host-initiated teardown when no inbound event is in flight (`request.Channel.Close()`). Using WebSocket close code `1013` for host close was rejected because `1013` already denotes transient per-event `LiveAdmission.Refused` where the connection stays registered for `ReconnectGrace`, whereas `4410` tells a client its prior connection is gone and a reconnect will open a fresh one.

**Consequence.** Strictly additive across `Fuaran.UI.ServerDriven`, `Fuaran.UI.ServerDriven.AspNetCore`, and `Fuaran.UI.ServerDriven.WebSocket` (verified by `surface-guard.ps1` with zero breaking changes); existing `mapFuaranLiveHosted` and `mapFuaranLiveWebSocketHosted` callers that neither refuse at open nor call `request.Channel.Close()` observe byte-for-byte unchanged wire behaviour.

---

## 2027-01-01 — D114: `Fuaran.UI.Charts` splits pure chart configuration and pending theme tokens into `ChartContract.fs`, and `Fuaran.UI.Renderer` dynamically imports the first-party chart lowering, canvas painter, and exploration overlay behind `ChartHost.fs`

**Decided (Phase 3357).** After Phase 3358 (`D109`, lazy `ag-grid-*` / `ag-charts-*`) and Phase 3359 (`D110`, lazy compute evaluator), every Fable browser entry chunk still statically imported `Charts.js`, `ChartExploration.js`, `ChartGeometry.js`, `DrawingCanvas.js`, and `ChartExplorationControl.js` — pulling `~353 KB` minified (`~117 KB` gzip-9, `886 KB` of F# source plus chart-only helpers) into chart-free apps such as `samples/mvu-children` because `Render.fs`, `Render.Memo.fs`, and `Render.DataViz.fs` referenced `ChartProvenance`, `ChartLayout`, `ChartLimits`, `installChartStyleFromTheme`, `ChartScene.ofDrawing`, `rowOfMarkId`, and first-party `Chart`/`Sparkline` rendering at top level.

1. **Pure contract split (`src/Fuaran.UI.Charts/ChartContract.fs`, compiled before `Charts.fs`).**
   - `Fuaran.UI.ChartContract` owns the pure configuration, provenance, and limits types (`ChartLayout`, `ChartLimits`, `ChartProvenance`), their companion helpers (`ChartLayout.ofWidth`, `ChartLayout.name`, `ChartLayout.compactBreakpoint`, `ChartLimits.defaults`, `ChartLimits.unlimited`, `installChartProvenance`, `currentChartProvenance`, `clearChartProvenance`, `provenanceInForce`), and the validated pending theme chart-tokens slot (`installChartStyleFromTheme`, `currentPendingThemeTokens`, `clearPendingThemeTokens`, `registerThemeStyleListener`).
   - `Fuaran.UI.Charts` re-exports every type, companion module, provenance function, and `installChartStyleFromTheme` so existing `.NET` and Fable callers and `RenderContext` retain exact source and binary compatibility without importing `Charts.js` under Fable (type abbreviations erase to `ChartContract.js`).
   - Theme styles installed via `Render.renderWithTheme` or `ChartContract.installChartStyleFromTheme` before `Charts.fs` loads are validated immediately by `Fuaran.UI.ChartPalette.validate`, stored in `ChartContract`'s pending slot, applied automatically when `Charts.fs` initialises, and kept synchronised with subsequent theme installs; direct `Charts.installChartStyle`, `tryInstallChartStyle`, and `clearChartStyle` clear the pending slot so explicit style overrides stay authoritative.

2. **Lazy chart bundle and host seam (`src/Fuaran.UI.Renderer/Render.ChartBundle.fs`, `ChartHost.fs`, `Render.Primitives.fs`, `Render.Memo.fs`, `Render.DataViz.fs`, `Render.fs`).**
   - First-party `Chart` and `Sparkline` lowering, `ChartScene` (moved out of `Render.Memo.fs` / `Render.fs`), `renderMeasuredChart`, `DrawingCanvas`, `ChartExplorationControl`, and `rowOfMarkId` live in `Fuaran.UI.Renderer.ChartBundle` (`Render.ChartBundle.fs`, keeping the `Render*.fs` naming scanned by provenance and parity checks and keeping every `Render*.fs` module under `1,200` lines).
   - `Render.Primitives.fs` declares an internal generic-method interface `IChartImpl` (plus generic `IChartStager` over `Render.ChartLoweringMemo.stageVia<'Msg, 'Staged>`), avoiding `.NET` CLR generic-invariance casts on `ChartSpec<'Msg>`. `Render.Memo.fs` routes `chartPointClick` through a mutable `IChartImpl` hook wired by `ChartHost`, eliminating `Charts.js` and `DrawingCanvas.js` from `Render.Memo.js`.
   - `Render.DataViz.fs` checks `ctx.VisAdapter.RenderChart` before delegating to `ChartHost` so charts accepted by an external visualisation adapter (without export controls) never trigger the first-party chart chunk.
   - Under `#if FABLE_COMPILER`, `ChartHost` dynamically imports `ChartBundle.bundle` via a memoised `importValueDynamic ChartBundle.bundle` on first demand (and exposes `ChartHost.preload : unit -> JS.Promise<unit>`, `ChartHost.register`, `ChartHost.ofBundle`, `ChartHost.clear`, `ChartHost.isReady`). While pending, `Chart` renders `.fuaran-chart fuaran-chart-loading` (`role="status"`, `aria-busy="true"`) and `Sparkline` renders `.fuaran-sparkline` (`role="status"`, `aria-busy="true"`) — reusing the stylesheet classes introduced by Phase 3358 (`D109`) with zero `fuaran-reference.css` changes and zero `RenderFailureTelemetry`. Pending renders signal `RenderPrimitives.noteChartPendingDemand ()` so `SubtreeMemo` never caches a pending shell, and transient import rejections clear the memoised slot and emit `Diagnostics.warn` so retries succeed.
   - Under `#if !FABLE_COMPILER`, `ChartHost` registers `ChartHost.referenceRenderer` synchronously at module init (ensured by `Render.fs`'s static initialiser), keeping `.NET` tests, `Render.chartPointClick`, and SSR parity 100% synchronous.

3. **Measured impact (`docs/CLIENT-RENDER-COST.md`).**
   - On `samples/mvu-children` (Fable 5.0.0 + Vite 6.4.3, `esbuild`, `gzip -9`), `Main.js` drops from **1,812,540 B min / 519,763 B gzip-9** to **1,466,913 B min / 408,549 B gzip-9** (**-345,627 B min / -19.1%**, **-111,214 B gzip-9 / -21.4%**), moving the full chart/canvas/exploration closure into a lazy async chunk `Render.ChartBundle-*.js` (**352,944 B min / 116,702 B gzip-9**) with `0` static chart/canvas imports in `Main.js`, `ChartHost.js`, or any entry `Render*.js` module.

**Rejected.** Splitting `Fuaran.UI.Charts` into a second NuGet package (`Fuaran.UI.Charts.Abstractions`) was rejected because Fable emits one ES module per `.fs` file: `ChartContract.fs` compiled before `Charts.fs` achieves zero static `Charts.js` imports with zero new package or dependency-graph churn. Boxing `ChartSpec<'Msg>` to `ChartSpec<obj>` across the host seam was rejected because `.NET` generics are invariant and fail at runtime with `InvalidCastException` for non-`obj` message types; generic methods on internal `IChartImpl` / `IChartStager` preserve full `.NET` type safety. Adding new pending-shell CSS classes to `fuaran-reference.css` was rejected because `.fuaran-chart-loading` (`D109`) and `.fuaran-sparkline` already exist across all conformant hosts.

---

## 2027-01-01 — D113: a request's answer carries `(Complete, Marks, Notes)` beside its rows, a stored page reads `notes` and `complete` through chartless projections and withholds incomplete totals, and a bound `Chart` draws its request's `Marks` with zero node wire-form change

**Decided (Phase 3369).** After Phase 3368 (`D111`), a stored page calculates figures and dated labels from a request's rows, yet three disclosure gaps remain on `HEAD`: (1) `ResolvedSource` carries only `(Value, Schema)`, so `sum` and `pipeline` (`output: "number"`) over an answer with a withheld or missing figure skip the missing cell and state the partial sum as a complete total; (2) `ChartSpec.Annotations` is fixed when the page is written, so a stored chart cannot draw dynamic marks (such as a day not drawn) returned with a request's answer; and (3) `ListSpec.Items` is authored text and no projection reads a request's disclosure notes or completeness flag. Every node wire form (`NodeKind`, `ChartSpec`, `ListSpec`, `CalloutSpec`, `DataGridSpec`) stays unchanged so `WIRE_FORMAT.md` §11 five-host tree IDL codecs do not move, and the page-document contract (`WIRE_FORMAT.md` §32.2, §32.7, §32.8, §32.10) closes all three gaps:

1. **Answer disclosure account on `ResolvedSource`, `SourceOutcome`, and `BindingSources` (`Fuaran.UI/BindingSources.fs`).**
   - `SourceAccount` carries `{ Complete: bool; Marks: ChartAnnotation list; Notes: string list }` with identity default `SourceAccount.complete = { Complete = true; Marks = []; Notes = [] }`.
   - `ResolvedSource` gains `Complete: bool`, `Marks: ChartAnnotation list`, and `Notes: string list` beside `Value: obj` and `Schema: Schema option` (with helper constructors `ResolvedSource.ofValue`, `ResolvedSource.ofTypedValue`, and `ResolvedSource.account`).
   - `SourceOutcome` widens to `Result<string * obj * SourceAccount, SourceRefusal>`, and `BindingSources` gains `SourceAccounts: Map<string, SourceAccount>` (default `Map.empty` in `BindingSources.empty`, where an absent key reads `SourceAccount.complete`).
   - `BindingSources.reResolve`, `reResolveAsync`, `applyOutcomes`, `applySequencedOutcomes`, `PageDocument.project` (accepting `BindingSources`), `PageDocument.reResolve`, `PageDocument.reResolveAsync`, and live client `QueryStore` / `LocalBindings.attachParameterReResolution` propagate and replace `(Value, Complete, Marks, Notes)` atomically on every fresh answer and clear any prior `SourceAccount` entry when an answer returns to `SourceAccount.complete` or fails with `SourceRefusal`, so no mark, note, or incomplete flag ever outlives the answer it came with. `SubtreeMemoCore.sameBindingSources` compares `SourceAccounts` by reference so account updates invalidate client subtree memoisation.

2. **Incomplete totals withheld in `sum` and `pipeline` (`output: "number"`).**
   - When `source`'s `SourceAccount.Complete` is `false`, both `sum` and `pipeline` (`output: "number"`) still validate their chart/column operands, admitted step vocabulary, deterministic budget, and present numeric cells (so malformed rows or steps still refuse), and then answer empty (`Cell.Null` — overwriting any prior number in `QueryResults`, resolving on `Binding.Query` as `NotResolved`, and serialising in `page-document-vectors.json` `project` vectors as `{key}` with `value` omitted). Neither can state a partial sum or partial aggregate change as a complete figure, and both can be told apart structurally from an answer over `Complete = true`.
   - `pipeline` `"table"` and `"text"` projections continue to evaluate over the disclosed rows (for per-subject change rows, legends, and dated headings), while any whole node or section that must appear only over a complete answer binds `Node.Visible` to a `complete` projection.

3. **Chartless `notes` and `complete` projections and `FUARAN225` (`WIRE_FORMAT.md` §32.2, §32.10).**
   - `kind: "notes"` (closed payload `{kind, output, source}`, `PageProjection.Node = None`) projects `source`'s `Notes` verbatim with no prose added by the page:
     - `output: "table"` answers `Row list` with one row `{"note": <string>}` per note in order (`[]` when `Notes` is empty), readable by `DataGrid`.
     - `output: "text"` answers `Notes` joined by `"\n"` in order when non-empty, or `Cell.Null` (`NotResolved` → `""` in `TextSource.Bound` slots such as `Callout.Body`, `Text.Content`, and `Markdown.Content`; `{key}` without `value` in `project` vectors) when `Notes` is empty.
     - `output: "boolean"` answers `not (List.isEmpty Notes)` (`bool`), letting a notes `Callout`, `Box`, or `DataGrid` bind `Node.Visible` so no empty container or `"No data"` table renders when `Notes` is empty.
   - `kind: "complete"` (closed payload `{kind, negate?, source}`, `PageProjection.Node = None`, `negate` omitted when `false` and refused when explicitly `false`, matching `difference.relative`) answers `account.Complete` (`negate` absent) or `not account.Complete` (`negate: true`) as a `bool` for `Node.Visible: Binding<bool> option`, resolving synchronously on frame 1 without invoking `IComputeEvaluator`.
   - Validator rule **`FUARAN225`** (`ProjectionAccountSourceInvalid`) joins `PreEmitValidate.projectionDefects`, refusing a `notes` or `complete` projection whose `source` is not a non-projection request in `requests`. Neither kind runs `Transform` steps, so `DemandedPage.Verbs` and `DemandedPage.Reads` are unchanged.

4. **Dynamic chart marks on client and server (`BindingResolver.withSourceMarks`).**
   - When a `Chart`'s `source` is `Binding.Query(name, _, _)` and `BindingSources.accountOf name sources` carries non-empty `Marks`, `BindingResolver.withSourceMarks` returns `{ spec with Annotations = Some((spec.Annotations |> Option.defaultValue []) @ marks) }`; when `Marks` is `[]`, it returns `spec` reference-identically.
   - Both `RenderDataViz.renderChart` (`Fuaran.UI.Renderer/Render.DataViz.fs`) and `NodeKind.Chart` (`Fuaran.UI.Renderer.Server/Render.fs`) apply `BindingResolver.withSourceMarks` before staging, lowering, adapter projection, and export, producing byte-identical SVG/HTML markup to a compiled `Chart` carrying those `ChartSpec.Annotations` and 100% unchanged output when `Marks` is empty.

**Rejected.** Changing `ChartSpec.Annotations` or `ListSpec.Items` to `Binding<...>` on the tree wire was rejected because it would break canonical wire compatibility for existing `Chart` and `List` nodes and trigger a five-host §11 IDL codegen and conformance wave when existing `Chart`, `Callout`, `Text`, `Markdown`, `DataGrid`, and `Node.Visible` slots already express every display shape cleanly. Using `Binding.Expr` to negate `complete` on `Node.Visible` instead of `negate: true` / `notes` `output: "boolean"` was rejected because under `D110` browser `Binding.Expr` awaits the lazy `QueryEvaluator` dynamic import (yielding `NotResolved` → visible on frame 1 and pulling the DataFrame evaluator chunk onto pages with zero pipeline verbs).

**Consequence.** Breaking in the open `0.127.0` draft slot (`ResolvedSource` gains `Complete`, `Marks`, `Notes`; `BindingSources` gains `SourceAccounts`; `SourceOutcome` carries `SourceAccount`; `ProjectionKind` gains `Notes` and `Complete`; `PageDocument.project` takes `BindingSources`; `PageDocument.reResolveAsync` joins `reResolve`; `FUARAN225` joins the validator vocabulary). Stored pages and answers using none of `(Complete = false, Marks, Notes)` encode and render byte-for-byte identically, every pre-existing `page-document` vector stands unchanged, and non-reference hosts mark the §32.10 extensions `pending (Phase 3015)` in `WIRE_FORMAT.md` §32.8.

---

## 2027-01-01 — D112: `Fuaran.UI.ServerDriven` deletes its `ClientEffect` declaration and takes the shared vocabulary from `Fuaran.ClientEffects` 0.2.0

**Decided (Phase 3270).** The client-effect union, its discriminator, and both halves of its wire codec now come from the released `Fuaran.ClientEffects` package pinned at `0.2.0` (`<FuaranClientEffectsVersion>0.2.0</FuaranClientEffectsVersion>` in `Directory.Packages.props`, restored from `nuget.org`), and every duplicate declaration in `fuaran-dotnet` is deleted:

1. **Deleted declarations (no alias kept).**
   - `Fuaran.UI.ServerDriven.ClientEffect` (the `type ClientEffect` union and `module ClientEffect` with `kind`, `encode`, and `encodeList` in `src/Fuaran.UI.ServerDriven/ClientEffect.fs`) is deleted outright with no forwarding alias, following `Fuaran.ClientEffects` D2. Consumers open `Fuaran.ClientEffects` directly.
   - The duplicate `decodeClientEffect` implementation in `src/Fuaran.UI.Program/UiWitness.fs` is replaced by a thin refusal-class adapter over `Fuaran.ClientEffects.ClientEffect.decode`, following `Fuaran.ClientEffects` D1.
2. **Navigation target lowering (`Fuaran.ClientEffects` D3).**
   - `Fuaran.UI` keeps its IDL-generated `Fuaran.UI.Types.NavigateTarget` on `Action.Navigate` and takes no dependency on `Fuaran.ClientEffects`.
   - `src/Fuaran.UI.ServerDriven/ClientEffect.fs` holds only `ClientEffectLowering.navigateTarget : Fuaran.UI.Types.NavigateTarget -> Fuaran.ClientEffects.NavigateTarget`, a single total match shared by `Fuaran.UI.ServerDriven.Driver` and `Fuaran.UI.Program.UiWitness`. Adding a new case to `Fuaran.UI.Types.NavigateTarget` fails to compile at that match until the shared vocabulary decides how to carry it.
3. **Wire bytes and package boundaries.**
   - All eight client-effect arms (`WriteToClipboard`, `Navigate`, `PushState`, `Focus`, `Download`, `ReadFileBody`, `Print`, `Confirm`), including `Focus`/`ReadFileBody` node addresses (`Fuaran.ClientEffects` D4) and `Confirm`'s token (`Fuaran.ClientEffects` D5), encode and decode to byte-identical JSON and SSE frame payloads.
   - `Fuaran.UI.ServerDriven` and `Fuaran.UI.Program` both reference `Fuaran.ClientEffects` directly and pack Fable sources with `PackagePath="fable/"` (`Fuaran.ClientEffects` D7). The domain-generic `Fuaran.Program.*` packages gain no reference to `Fuaran.ClientEffects` and none to `Fuaran.UI.*`.

**Rejected.** Keeping a temporary type abbreviation `type ClientEffect = Fuaran.ClientEffects.ClientEffect` and forwarding module in `Fuaran.UI.ServerDriven` was rejected for the reasons recorded in `Fuaran.ClientEffects` D2: a type abbreviation does not bring union cases into scope for unqualified matches, the 0.x release is breaking regardless, and a forwarding shim becomes removal debt. Moving `NavigateTarget` out of the IDL into `Fuaran.UI` depending on `Fuaran.ClientEffects` was rejected per `Fuaran.ClientEffects` D3 because the IDL generates multi-host tree codecs without .NET package imports.

**Consequence.** Breaking in the open `0.127.0` draft slot for `Fuaran.UI.ServerDriven`, `Fuaran.UI.Program`, and `Fuaran.UI.Program.Server`. Downstream consumers add `open Fuaran.ClientEffects` and disambiguate `Fuaran.ClientEffects.NavigateTarget` where both `Fuaran.UI.Types` and `Fuaran.ClientEffects` are open; wire bytes and corpus vectors are unchanged.

---

## 2027-01-01 — D111: a stored page calculates any figure its card derives from a request's rows through one bounded `pipeline` projection over fixed `(x, series, position, value)` columns, read through no chart

**Decided (Phase 3368).** Phase 3014 (`D68`) gave a stored page three single-purpose projections (`sum`, `distinct`, and `difference`), each grounded in a `Chart` (`node`). Translating whole compared-breakdown and multi-day trend cards into signed stored pages exposed four gaps that closed set cannot state: (1) a headline's relative change between two column totals (`difference` answers per-row maps, a projection cannot read another projection, and `Binding.Expr` on a `Metric` is refused by `FUARAN166`); (2) a change table whose two figure columns are named by the data's dates (`difference` keys cells by those dates while a stored `DataGrid`'s column `field` and `label` are static strings, going empty on the next day's delivery); (3) a trend card's headline (all sites on the last day drawn against the same weekday seven days earlier) and per-site last-day legend from a single trend request without adding a second request and dummy second chart to satisfy `FUARAN181`; and (4) data-derived dated text labels (`"All sites, 2024-09-09"`, `"against 2024-09-02"`, `"On 2024-09-09"`). The page wire (`WIRE_FORMAT.md` §32.2, §32.3, §32.4, §32.7, §32.8, §32.10) gains one general projection kind:

1. **Kind name and closed wire payload (`kind: "pipeline"`, read through no chart).**
   - Inside `requests.<key>` (`kind: "projection"`, no `dependsOn`), the closed payload has exactly four members: `kind` (`"pipeline"`), `source` (non-empty request key), `steps` (a non-empty canonical `Transform` step array decoded by `DataFrameCodec`), and `output` (`"table"`, `"number"`, or `"text"`). Any undeclared member (including `node`) is `UndeclaredMember`; an empty `steps` array is `OutOfRange` at `steps`; an unknown `output` token is `UnknownTag` at `output`.
   - Unlike `sum`, `distinct`, and `difference` (which stand byte-for-byte unchanged and keep `node`), `pipeline` is **read through no chart** (`PageProjection.Node` becomes `string option`, `None` for `pipeline`): a figure or KPI card with no chart, or a trend card deriving both its headline and its legend from one request, needs no dummy chart. Under §32.3, a request key named as the `source` of a projection that a `Binding.Query` in `tree` reads counts as named by the page (while an unreferenced request or an unreferenced projection and its source remain `UnnamedRequest`).

2. **Fixed four-column input table `(x, series, position, value)` independent of data-named series.**
   - Before `steps` run, `source`'s resolved rows and optional stated column order (`(rows, columns)` from `rowsOf`, e.g. `BindingResolver.resultRows`) are offered as a `Fuaran.Core.Table` with fixed schema `[Field("x", StringType); Field("series", StringType); Field("position", IntType); Field("value", FloatType)]`:
     - When `columns` states two or more columns (`first :: rest`), `first` is the category or time axis and `rest` are the series at `position = 0, 1, …` in that stated order unless `rows` holds numeric cells in `first` and zero non-numeric cells there (a multi-metric KPI row with no category/time column), in which case `x` is `Null` and all of `first :: rest` are series at `position = 0, 1, …`; when `columns` states a single column `[only]`, it is series `0` (`x = Null`) if its non-empty cells are numeric, or the axis `x` (emitting one row per source row with `series = Null`, `position = Null`, `value = Null`) if non-numeric.
     - When `columns` is empty (an unstated `Row` sequence), pure non-numeric columns (holding at least one non-empty non-numeric cell and zero numeric cells) are separated from series columns: one non-numeric column becomes `xCol` with the remaining columns ordered Ordinal at `position = 0, 1, …`; zero non-numeric columns leave `x = Null` with all columns ordered Ordinal; two or more non-numeric columns refuse the projection at evaluation naming the ambiguity.
     - For each source row and each series `(pos, seriesName)`, one input row is emitted: `x` holds the source row's axis cell as canonical text (`Null` when absent), `series` holds `Str seriesName`, `position` holds `Int pos`, and `value` holds `Float v` for a numeric/decimal cell or `Null` when the cell is empty/absent. Any non-empty non-numeric cell in a series column refuses the projection naming the column and row index (matching `sum` and `difference`). An empty source (`rows = []`) yields a 0-row table carrying the same four-column schema so every step type-checks cleanly.

3. **Output modes (`table`, `number`, `text`), empty results, and re-resolution safety.**
   - `"table"` converts the evaluated `Table` to `Row list` (omitting `Null` cells from each row `Map`, matching `difference` and F# strict nullness); an empty result table produces `[]` (0 rows).
   - `"number"` requires either 0 rows or 1 row × 1 column: a single `Int`, `Float`, or in-range `Decimal` cell produces a boxed `float` (read by `Metric.Value`, `Metric.Trend`, `MetricComparison.Value`, and `Binding.Format`); 0 rows or a 1×1 `Cell.Null` produces `Cell.Null` (`{key}` with `value` omitted in corpus vectors, preserving Core D1 structural absence), which `BindingSources.applyOutcomes` stores under the key (overwriting any prior value so no stale figure ever stands) and `BindingResolver` resolves on `Binding.Query` as `NotResolved` (rendering `Metric`'s em-dash or omitting an optional trend line without false error telemetry); any other row/column shape or non-numeric cell type refuses the projection.
   - `"text"` requires either 0 rows or 1 row × 1 column: a single `Str`, `Date`, or `Timestamp` cell produces a boxed `string` (read by `TextSource.Bound` across `Text`, `Heading`, `Markdown`, `Metric.Label`, `Metric.Subtext`, `MetricComparison.Label`, and `SummaryList.Heading`; numbers format explicitly via `cast` to `"string"` in the pipeline so cross-host float rendering never drifts); 0 rows or a 1×1 `Cell.Null` produces `Cell.Null` (`NotResolved` → `""` in text slots); any other shape or non-text cell type refuses the projection.

4. **Admitted `Transform` steps, `DemandedPage.verbs` reach, validator codes, and deterministic run bounds.**
   - Only single-source relational `Transform` verbs are admitted: `define`, `derive`, `distinct`, `filter`, `groupBy`, `limit`, `pivot`, `project`, `sort`, `unpivot`, and `window`. Multi-table or inline-data verbs (`join`, `union`, `intersect`, `except`, `predict` — which either read an external `Ref` outside `source` or embed inline rows in the stored page) and statistical/resampling/downsampling kernels (`fit`, `kmeans`, `bootstrap`, `lttb`, `envelopeBin`) are refused.
   - `DemandedPage.ofDocument` includes every `pipeline` projection's step `$type`s in `DemandedPage.Verbs` (adding nothing to `Reads`), so `DemandedPage.check` and the signed preimage cover them while pages without `pipeline` projections stay byte-for-byte identical.
   - Three validator codes join `PreEmitValidate.projectionDefects` (run by `PageDocument.ruleDefects`, `SignedPage.sign`, `SignedPage.verify`, and `PageDocument.foldLayers`): **`FUARAN220`** (`ProjectionPipelineSourceInvalid`: `source` is not a non-projection request in the sidecar), **`FUARAN221`** (`ProjectionPipelineVerbDisallowed`: a step's `$type` is outside the admitted set), and **`FUARAN222`** (`ProjectionPipelineBoundExceeded`: `steps.Length > 64`).
   - Execution reuses `BindingResolver.TransformBudget.defaults` (`MaxSteps = 64`, `MaxRows = 50,000` unpivoted input rows, `MaxRowSteps = 500,000` computed in `int64`) before invoking the caller-supplied `Fuaran.UI.Derivation.PipelineEvaluator` (`PageDocument.project` and `PageDocument.reResolve`), with `Fuaran.UI.Renderer.Core.BindingResolver.pagePipelineEvaluator` / `pagePipelineEvaluatorFor` routing through `IComputeEvaluator` (`D110`) so `Fuaran.UI` and `Fuaran.UI.Renderer.Core` retain zero static evaluator imports.

**Rejected.** Adding separate single-purpose projection kinds (`changeOfTotals`, `datedDifference`, `latestSeriesTotal`, `latestSeriesLegend`, `datedLabel`) was rejected because each new analytics card layout would require another wire union case, validator rule set, and five-host codec round, whereas `Transform` steps are already canonical page wire vocabulary (§32.2) evaluated across the tier. Requiring `node` on `pipeline` projections was rejected because KPI/summary cards carry no chart and trend cards derive non-chart figures directly from a request's rows without dummy charts. Allowing `Pipeline` projections over other projections was left out of scope (single-hop over non-projection requests keeps dependency ordering two-pass and cycle-free).

**Consequence.** Breaking in the open `0.127.0` draft slot (`ProjectionKind` gains `Pipeline`, `PageProjection.Node` becomes `string option`, and `PageDocument.project` / `PageDocument.reResolve` accept `Fuaran.UI.Derivation.PipelineEvaluator`). Existing pages and all Phase 2522 / 3014 vectors stand byte-for-byte unchanged; non-reference hosts mark `pipeline` projections `pending (Phase 3015)` in `WIRE_FORMAT.md` §32.8.

---

## 2026-12-31 — D110: `Fuaran.UI.Renderer.Core` routes compute evaluation through `IComputeEvaluator` and `Fuaran.UI.Renderer.ComputeHost` dynamically imports `Fuaran.UI.Query` on demand

**Decided (Phase 3359).** `Fuaran.UI.Renderer.Core` no longer carries a project reference to `Fuaran.UI.Query` or emits static Fable imports of `Fuaran.Compute.DataFrame` evaluator functions (`evalPipeline`, `evalPrepared`, `prepare`, `toTable`, `noResolve`, `errorString`) or `ColumnOps.apply`. Instead, pipeline and expression evaluation crosses an injectable seam (`BindingResolver.IComputeEvaluator`) paired with a browser dynamic-import host (`Fuaran.UI.Renderer.ComputeHost`):

1. **Injectable evaluator seam in `Fuaran.UI.Renderer.Core` (`BindingResolver.fs`, `PreparedSources.fs`, `GridModel.fs`, `GridExport.fs`, `GridEdit.fs`).**
   - `BindingResolver.IComputeEvaluator` exposes `Prepare`, `ToTable`, `EvalPrepared`, and `EvalPipeline`, with `BindingResolver.pipelineEvaluatorOf` adapting it to `Fuaran.UI.Derivation.PipelineEvaluator`.
   - Resolution order is per-`BindingSources` override (`BindingResolver.withComputeEvaluator`, stored in a weak table keyed on `BindingSources` identity and propagated across internal clones in `StateSeeds`, `Render.withLiveState`, `RenderContext.inScope`, and `evalExprCellAt`) first, then process-default (`BindingResolver.registerComputeEvaluator` / `clearComputeEvaluator` / `currentComputeEvaluator`). `Fuaran.UI.BindingSources` keeps its record field set unchanged (additive).
   - `PreparedSources.prepareWith` accepts the evaluator's `Prepare` function and evaluator identity; `GridExport.chartRecipeJson` / `gridRecipeJson` call `Recipe.forChartWith` / `Recipe.forGridWith` via the active evaluator; `GridModel` replaces its `DataFrame.evalPipeline` call with a pure FSharp.Core D32.1 Unicode 16 `lower` run-table lowercaser and `System.String.CompareOrdinal` so Law 26 text sorting stays 100% synchronous with zero evaluator dependency; `GridEdit.ofCellEdit` validates `SetCell` directly against `Table`/`Cell.typeOf`/`ColumnType.widens` rather than calling `ColumnOps.apply` (whose `ApplyTransform` arm imports `DataFrame.evalPipeline`).
2. **Synchronous out-of-the-box `.NET` and SSR posture.**
   - Under `#if !FABLE_COMPILER`, `BindingResolver` pre-registers `defaultComputeEvaluator` synchronously, `Fuaran.UI.Renderer.Server` (`Fuaran.UI.Renderer.Server.fsproj`, `Markup.fs`) references `Fuaran.UI.Query` and wires `QueryEvaluator`, and `ComputeHost` wires `QueryEvaluator.bundle` on `.NET`. Every `.NET` and SSR caller remains 100% synchronous with zero boilerplate.
3. **Browser on-demand dynamic `import()` and zero false telemetry (`Fuaran.UI.Renderer/ComputeHost.fs`, `Render.fs`).**
   - `Fuaran.UI.Renderer` references `Fuaran.UI.Query` (both shipping `fable/` sources, keeping `FablePackCheck` closed) and `ComputeHost.fs` dynamically imports `QueryEvaluator.bundle` via `Fable.Core.JsInterop.importValueDynamic` under `#if FABLE_COMPILER`, emitting zero top-level static `import` of `QueryEvaluator.js` or `DataFrame.fs.js`.
   - When a Fable render encounters `Binding.Transform` or `Binding.Expr` with no evaluator installed, `BindingResolver` reports `NotResolved` (preventing throws, `ErrorBoundary` trips, and false `RenderFailureTelemetry`) and `Render.fs` wraps that node in a pending React boundary (`ComputeHost.renderPending`) that triggers the memoised dynamic `import()` once, installs the resolved evaluator, and re-renders all waiting mounted subtrees cleanly to the exact synchronous reference DOM. Transient rejections clear the memoised pending slot and warn via `Diagnostics.warn` so retries succeed (mirroring `D109`).
   - Non-compute trees never invoke the dynamic loader. Hosts wanting instant first-frame client pipeline evaluation call `ComputeHost.preload ()` ahead of mount or `ComputeHost.register` / `BindingResolver.withComputeEvaluator`.
4. **Measured upstream `fuaran-core-compute` blockers (0.58.0) pinned by falsifier probes.**
   - Every renderer-layer static evaluator import is now 0 across `BindingResolver.js`, `PreparedSources.js`, `GridModel.js`, `GridExport.js`, `GridEdit.js`, and `ComputeHost.js`, and Vite emits a separate async `QueryEvaluator-*.js` chunk.
   - Controlled Vite/Rollup probes on `samples/mvu-children` (`docs/COMPUTE-BUNDLE-READING.md` Stage 3) proved that two upstream `Fuaran.Compute.*` 0.58.0 structures still cause Rollup to retain the 204 KiB evaluator in `Main.js` until resolved upstream: (a) `Fuaran.Compute.ColumnOps`'s unannotated top-level `ColumnOps_streamWitness = new StreamWitness$3(ColumnOps_apply, ...)` value, which prevents Rollup from tree-shaking `ColumnOps_apply -> DataFrame.evalPipeline` whenever `ColumnOp` codec types are imported; and (b) `Fuaran.Compute.DataFrame`'s single-file `DataFrame.fs.js` combining static codec/schema helpers (`aggFnTag`, `derivedColumnType`, `rowTokenString`) with `evalPipeline*`/`evalPrepared`, which prevents Rollup from placing the dynamically imported evaluator exports in `QueryEvaluator-*.js`. Eliminating both upstream blockers in a controlled probe immediately shrinks `samples/mvu-children` `Main.js` by **286,032 B minified (-16.3%) / 86,606 B gzip-9 (-17.0%)**.

**Rejected.** Adding an `IComputeEvaluator option` field directly to `Fuaran.UI.BindingSources` was rejected because it would break every `BindingSources` record literal and widen `Fuaran.UI`'s core contract unnecessarily; a weak-table registry in `BindingResolver` keeps the change strictly additive. Returning `Errored` while a browser dynamic import is pending was rejected because it would fire spurious `OnError` fallbacks and `RenderFailureTelemetry` on every first-frame render of a wire-decoded compute tree.

**Consequence.** `Fuaran.UI.Renderer.Core` drops its `Fuaran.UI.Query` reference and emits zero static compute-evaluator imports; `.NET` and SSR stay synchronous with zero caller changes; browser hosts decode and render arbitrary `Binding.Transform` and `Binding.Expr` trees out of the box via lazy dynamic `import()`; and the upstream `fuaran-core-compute` package split (`DataFrame.fs` + lazy/pure `ColumnOps.streamWitness`) now directly unlocks the full ~286 KiB minified (~87 KiB gzip-9) entry-chunk drop with zero further renderer changes.

---

## 2026-12-31 — D109: `AgGridAdapter` and `AgChartAdapter` dynamically import their AG npm packages independently on first accepted mount

**Decided (Phase 3358).** `AgGridAdapter.fs` and `AgChartAdapter.fs` in `Fuaran.UI.Renderer` no longer emit top-level static `import` statements against `ag-grid-community`, `ag-grid-react`, `ag-charts-community`, or `ag-charts-react`. Instead, each adapter owns an independent, memoised dynamic `import()` loader triggered only when an accepted visualisation of its own kind first mounts (or when the host explicitly calls a preload warmup helper).

1. **Two independent lazy loaders.**
   - `AgGridAdapter` loads `Promise.all([import('ag-grid-community'), import('ag-grid-react')])` inside a React wrapper component on the first accepted `RenderGrid` mount, registers `AllCommunityModule` once on resolution, renders a deterministic `.fuaran-grid-loading` container shell (`role="status"`, `aria-busy="true"`) while pending, and fires `OnGridReady` / `OnVisReady` once `AgGridReact` mounts.
   - `AgChartAdapter` independently loads `Promise.all([import('ag-charts-community'), import('ag-charts-react')])` inside a React wrapper component on the first accepted `RenderChart` mount, invokes `AgChartsCommunityModule.setup()` once on resolution when `ChartBackendCapability.Community` is declared (leaving registration to the host under `Enterprise`), renders a deterministic `.fuaran-chart-loading` container shell (`role="status"`, `aria-busy="true"`) while pending, and fires `OnChartReady` / `OnVisReady` once `AgCharts` mounts.
   - A transient import rejection clears the memoised pending slot and reports via `Diagnostics.warn` so a subsequent mount or preload attempt can retry.
2. **Synchronous planning and fallback precede every dynamic import.**
   - State-slot short-circuits (`OnLoading`, `OnError`, `OnEmpty`), `AgGridPlan.plan` validation and refusal warnings, and `AgChartPlan.project` capability/channel projection all run synchronously before the lazy wrapper is returned.
   - A declined `ChartSpec` (`AgChartPlan.project = Error _`) still returns `None` synchronously so `Render.fs` falls back to the first-party SVG lowering without fetching `ag-charts-*`; `StaticRows` grids and `DataGrid` state slots likewise short-circuit synchronously without fetching `ag-grid-*`.
3. **Additive preload warmup helpers.**
   - `AgGridAdapter.preload : unit -> JS.Promise<unit>`, `AgChartAdapter.preload : unit -> JS.Promise<unit>`, and forwarding `AgAdapter.preloadGrid` / `AgAdapter.preloadChart` let hosts prefetch either chunk ahead of first mount while keeping `AgAdapter.adapter`, `AgAdapter.adapterWith`, `AgGridAdapter.renderGridWithReady`, and `AgChartAdapter.renderChartWithReady` unchanged.

**Rejected.** Keeping top-level static imports and expecting hosts to hand-split `AgAdapter` behind a dynamic wrapper was rejected because wiring `AgAdapter.adapter` would still bundle `ag-grid-*` and `ag-charts-*` together (~2.3 MB minified) and couple grid-only views to `ag-charts-*` (and vice versa). Returning a loading placeholder before running `AgChartPlan.project` was rejected because unsupported charts would trigger unnecessary third-party chunk fetches instead of falling back synchronously to the first-party lowering.

**Consequence.** Wiring `AgAdapter.adapter` keeps `ag-grid-*` and `ag-charts-*` out of a host's initial boot chunk, grid-only views never download `ag-charts-*`, chart-only views never download `ag-grid-*`, and Fable samples that do not wire `AgAdapter` (`samples/mvu-children`, `samples/apply-demo`) drop all four unused AG npm dependencies cleanly.

---

## 2026-12-31 — D108: `FilterSpec` chips and `FormField` controls carry an optional reactive `disabled: Binding<bool>`

**Decided (Phase 3364, implementing the 2026-12-31 Option 3A ruling in `docs/design/link-button-text-emphasis-disabled-chip.md`).** Both `FilterSpec` and `FormField` gain an optional `disabled: Binding<bool>` wire member, omitted on the wire when `None` (matching `ButtonSpec`, `SelectSpec`, `ToggleSpec`, `FileUploadSpec`, `FormSpec`, and `TabHeader`). Pre-existing `Filters` and `Form` documents encode and render 100% byte-identically.

1. **Effective disabled semantics (narrowing-only).**
   - For a `FilterSpec` chip: `isChipDisabled = resolveBool item.Disabled = Some true`.
   - For a `FormField`: `isFieldDisabled = resolveBool field.Disabled = Some true`, and `effectiveDisabled = (resolveBool form.Disabled = Some true) || isFieldDisabled`. A field inside a disabled `Form` cannot re-enable itself.
   - Whole-form `FormSpec.disabled` keeps its existing `<fieldset class="fuaran-form-fieldset" disabled>` wrapping without adding per-field `disabled` attributes or `.fuaran-field-disabled` when `field.Disabled = None`, preserving 100% byte-identity on existing `form-disabled` fixtures.
2. **Byte-identical five-host rendering and CSS (`.NET`, TypeScript, Python, Go, Rust).**
   - When `isChipDisabled` is `true`, the outer filter chip `<label>` appends class `fuaran-filter-disabled` and the underlying control(s) emit native HTML boolean `disabled` (`<input ... disabled>`, `<select ... disabled>`, `<textarea ... disabled>`, `<button ... disabled>` on horizontal `SegmentedChoice`, `<input type="radio" ... disabled>` on vertical `SegmentedChoice` and writable `Rating`, both `min`/`max` `<input ... disabled>` on `Range`/`DateTimeRange`, knot `<input ... disabled>` on `Curve`), plus `aria-disabled="true"` on composite wrappers (`role="radiogroup"`, `fuaran-segmented-vertical`, `fuaran-combobox`, `fuaran-tokens`, `fuaran-curve`, `fuaran-rating`).
   - When `isFieldDisabled` is `true`, the outer `.fuaran-form-field` container appends class `fuaran-field-disabled` and its underlying control(s) emit native `disabled` plus `aria-disabled="true"` on composite wrappers identically across all five hosts.
3. **Write-gate, submit harvest, validation, and `BindingWalk`.**
   - `BindingWalk` traverses `FilterSpec.Disabled` and `FormField.Disabled` across all walks so reactive subscriptions, dead-binding checks, state seeding (`.NET` and TypeScript `withStateSeeds`), and parameter pruning observe reactive disabled bindings.
   - Client renderers (`.NET` and TypeScript) suppress change/store write-back and `CommitLocal` when `effectiveDisabled` is `true`, omit disabled fields from form submit payloads, and skip client `FieldRule` checks on disabled fields at submit.
   - `Fuaran.UI.ServerDriven` refuses inbound `Filters` mutations targeting a disabled chip (`PayloadOutOfBounds`), suppresses `resolveAction`, omits disabled fields from `FormBuffer` flush/submit and `CommitLocal`, and skips server-side `FormValidation` on disabled fields (matching HTML5 disabled-control submission semantics).

**Rejected.** Adding `disabled` to `FilterSpec` only (Option 3B) was rejected because `FilterSpec` and `FormField` share `FormFieldKind` and leaving `FormField` whole-form-only would keep an avoidable asymmetry across identical controls. Declining the slot in favour of `Switch` hiding or standalone `Box` controls (Option 3C) was rejected because hiding causes toolbar layout jump and breaks assistive-technology visibility of unavailable filters, while breaking out of `Filters` loses `Binding.Filter` auto-binding and `.fuaran-filters` chip chrome.

**Consequence.** Every conformant host (`.NET`, TypeScript, Python, Go, Rust) decodes, encodes, and server-renders disabled `FilterSpec` chips and `FormField` controls byte-identically; `.NET` (`Field.withDisabled`, `Filter.withDisabled`, C# `WithDisabled`, VB `WithDisabled`) exposes additive builders; `.fuaran-filter-disabled` and `.fuaran-field-disabled` are declared in `Css.fs` and `fuaran-mechanics.css` / `fuaran-reference-skin.css` and synced to all five host CSS copies. No wire-profile step (§15.4 optional-field exemption).

---

## 2026-12-31 — D107: `DataGrid` action cells (`CellKindErased.Button` and `ButtonGroupItem`) vary per row via four optional declarative row-field members (`whenField`, `whenEquals`, `disabledField`, `labelField`)

**Decided (Phase 3363, implementing the 2026-12-31 Option A ruling in `docs/design/datagrid-row-varying-action-cells.md`).** Both `CellKindErased.Button` and `ButtonGroupItem` gain four optional wire-survivable string fields — `whenField`, `whenEquals`, `disabledField`, and `labelField` — each omitted on the wire when `None`. Pre-existing `Button` and `ButtonGroup` documents encode and render 100% byte-identically.

1. **Decode, JSON Schema, and pre-emit validation invariants (`FUARAN219`).**
   - `whenField`, `disabledField`, and `labelField` MUST be non-empty and non-whitespace when present; empty or whitespace-only values are refused (`WRONG_TYPE` at decode, Draft 2020-12 `pattern: "\S"` in `schema.json`, and `FUARAN219` at pre-emit validation).
   - `whenEquals` MUST NOT be present when `whenField` is absent (`WRONG_TYPE` at decode, Draft 2020-12 `if`/`then` in `schema.json`, and `FUARAN219` at pre-emit validation). `whenEquals = ""` paired with `whenField = Some f` IS valid and matches an empty string cell value (`CellValue.Text ""`), never a missing or null cell.
2. **Shared per-row evaluation (`GridModel.evalRowButton`, parity-locked across all five hosts).** Evaluated against each row through the existing `RowProjection.value` / `RowProjection.string_` projection (no second coercion rule):
   - **Visibility:** If `whenField = None`, visible. If `whenField = Some f` and `whenEquals = None`, visible iff `RowProjection.value row f = CellValue.Bool true` (strict boolean — missing, null, `false`, numbers, and `"true"` strings are not `true`). If `whenField = Some f` and `whenEquals = Some expected`, visible iff `RowProjection.value row f <> CellValue.Empty` and `RowProjection.string_ row f = expected` (ordinal).
   - **Disabled:** Disabled iff `disabledField = Some f` and `RowProjection.value row f = CellValue.Bool true`.
   - **Label:** If `labelField = Some f` and `RowProjection.value row f = CellValue.Text s` with `s <> ""`, emit `s` (HTML-escaped); otherwise resolve the fallback `label: TextSource`.
3. **Byte-identical DOM, reconciliation, and accessibility across all five hosts.**
   - A hidden `CellKindErased.Button` renders an empty `<td class="fuaran-grid-cell"></td>` so column count and alignment remain invariant.
   - In `CellKindErased.ButtonGroup`, hidden items are omitted from `<span class="fuaran-grid-cell-button-group">…</span>`; visible items keep their declared 0-based `buttonIndex` as reconciliation key so toggling row state never cross-mounts focus or handlers between distinct actions. When zero items are visible for a row, `<span class="fuaran-grid-cell-button-group"></span>` renders empty.
   - A disabled button emits native HTML boolean `disabled` (`<button class="fuaran-grid-cell-button" disabled>`) and client renderers suppress `onClick` dispatch when disabled.

**Rejected.** Hybrid closure accessors (`visibleFn`, `disabledFn`, `labelFn`, Option B) were rejected because closures erase to `"<closure>"` on the wire and silently render every button enabled in SSR, op-stream replay, and non-.NET/TS hosts. Per-cell embedded `ColExpr` AST evaluation (Option C) was rejected because `Binding.Transform` (`PipelineStep.Derive`) already computes multi-column and parameter-dependent flags once per column batch into ordinary row fields without coupling every host's cell renderer to an expression evaluator.

**Consequence.** Every conformant host (`.NET`, TypeScript, Python, Go, Rust) decodes, encodes, and server-renders row-varying `Button` and `ButtonGroup` cells byte-identically; `.NET` (`RowButton`, `Column.rowButton`, `Column.rowButtons`, C# `RowButton`/`Column.RowButton`/`Column.RowButtons`, VB `<RowButton>`), TypeScript (`RowButton`, `ButtonGroupItem`, `column.rowButton`/`column.rowButtons`), and Python (`ButtonGroupItem`/`ColumnKind` predicate fields) expose the additive authoring surface. No wire-profile step (§15.4 optional-field exemption) and zero CSS movement.

---

## 2026-12-31 — D106: six statistical and comparison chart kinds (`Fan`, `NestedFunnel`, `Dumbbell`, `Waterfall`, `Slope`, `CorrespondenceMap`) join `ChartKind`, each reading only its declared optional members

**Decided (Phase 2656).** `ChartKind` grows from 13 to 19 cases by admitting `Fan`, `NestedFunnel`, `Dumbbell`, `Waterfall`, `Slope`, and `CorrespondenceMap`. `ChartSpec` gains eight optional members — `series2`, `stages`, `funnelBase` (`FunnelBase = Reach | Conversion`), `steps` (`WaterfallStep = { key; kind }` over `WaterfallStepKind = Start | Delta | Subtotal | Total`), `moverThreshold`, `rowField`, `columnField`, and `inertia` — each omitted on the wire when absent (`None`), so every pre-2656 `Chart` document round-trips and lowers 100% byte-identically. Existing channels from Phases 2654, 2843, and 3127 (`sortBy`, `interval`, `orientation`, `pathField`, `centreLabel`, `yScale`) are reused where they naturally apply, and `FUARAN172` refuses every kind-specific member on any `ChartKind` that does not read it. The normative goldens live in `wire-format-fixtures/chart-lowering/promoted/`.

### Summary of columns and members read per kind

| Kind | `xField` | `yFields` | Kind-specific & reused optional members | Phase 790 cost cap (`ChartLimits`) |
|---|---|---|---|---|
| `Fan` | category name | `[primarySeries]` (clockwise right half) | `series2` (required; anticlockwise mirrored left half), `centreLabel` (optional hub label), `sortBy` | `MaxFanWedges = 64` (`2 × categories`) |
| `NestedFunnel` | stage name | `[primarySeries]` | `stages` (optional ordered stage ladder), `funnelBase` (`Reach` default \| `Conversion`), `series2` (optional reference-entity dashed outline) | `MaxFunnelStages = 16` |
| `Dumbbell` | category name | `[primarySeries]` | `series2` (required; paired comparison series), `sortBy`, `interval`, `orientation` (`Vertical` \| `Horizontal`), `yScale` | `MaxPairedEntities = 200` |
| `Waterfall` | step name | `[stepValue]` | `steps` (optional `{ key; kind }` list over `Start \| Delta \| Subtotal \| Total`; unlisted rows default to `Delta`) | `MaxWaterfallSteps = 64` |
| `Slope` | entity name | `[period1]` (left spine) | `series2` (required; `period2` right spine), `moverThreshold` (optional `>= 0`), `sortBy`, `interval`, `yScale` | `MaxPairedEntities = 200` |
| `CorrespondenceMap` | Dimension 1 coordinate | `[dim2Coordinate]` | `rowField` (required), `columnField` (required), `inertia` (optional `[dim1Share; dim2Share]`), `pathField` (optional closed fidelity ring) | `MaxCorrespondencePoints = 500` |

### Per-kind charter walk

1. **`Fan` — mirrored two-series radial share comparison.**
   - *Demand evidence:* Multi-wave and demographic tracker reach analysis, where two cohorts (e.g. youth vs adult reach, or wave-over-wave pick-any touchpoint reach) are compared across shared items whose percentages need not sum to 100%.
   - *Channel composition tried and why insufficient:* Two `Pie` or `Donut` charts side by side normalise each series to 100% (destroying pick-any reach magnitudes) and assign unequal angular spans so categories fail to align across cohorts; a grouped or mirrored `Bar` chart loses radial cohort balance around a shared hub label.
   - *Semantics and layout:* `xField` names each category (unique per non-withheld row), `yFields = [s1]` names the clockwise right-hand series (`[-\pi/2, +\pi/2]`), `series2` names the anticlockwise mirrored left-hand series (`[-\pi/2, -3\pi/2]`), and optional `centreLabel` writes hub text inside the central disc of radius `r_0 = 0.36 R` (`R = style.PieRadius`), reusing `Pie`'s cubic-Bezier `arcCubics` geometry. Each half-circle is divided into `n` equal angular bands separated by `WedgeGapDegrees`, and a wedge of value `v >= 0` extends to outer radius `r = \sqrt{r_0^2 + (v / v_{\max})(R^2 - r_0^2)}` so its annular area is strictly proportional to `v`. Negative values are refused (`FUARAN218` / `MarkShape`); more than `MaxFanWedges = 64` total wedges (> 32 categories) is refused (`TooManyFanWedges`).
   - *What an author may not express:* Three or more mirrored series, custom per-slice angles, or negative share values.

2. **`NestedFunnel` — strictly nested stage ladder with `Reach | Conversion` base mode and optional reference outline.**
   - *Demand evidence:* Conversion and audience-reach ladders (e.g. `Shown -> Aware -> Engaged -> Purchased`) where each stage is a strict subset of the preceding stage and analysts switch between cumulative universe reach and step-to-step conditional conversion, optionally benchmarked against a reference entity.
   - *Channel composition tried and why insufficient:* Horizontal `Bar` charts neither enforce monotonic subset containment (`s_0 \ge s_1 \ge \dots \ge s_{k-1} \ge 0`) nor distinguish cumulative reach (`s_i / s_0`) from step conversion (`s_i / s_{i-1}`), and adding a second series produces side-by-side bars rather than a reference containment outline.
   - *Semantics and layout:* `xField` names each stage, `yFields = [primary]` holds stage magnitudes, optional `stages` orders and selects the stage ladder (requiring at least 2 distinct non-empty stage names), optional `funnelBase` selects `Reach` (default when omitted) or `Conversion`, and optional `series2` names a reference entity's stage magnitudes. Every non-withheld series must satisfy `0 \le s_{i+1} \le s_i` (with `s_0 > 0` whenever any stage is positive); violations or fewer than 2 stages are refused (`FUARAN218` / `MarkShape`). Under `Reach`, stage `i` is drawn as a bottom-tangent nested disc of radius `r_i = R \sqrt{s_i / s_0}` centred at `(c_x, c_y + R - r_i)` so disc area equals cumulative share of stage 0; under `Conversion`, stage `i` is drawn as a concentric annular ring of outer sweep `2\pi (s_i / s_{i-1})` clockwise from `-\pi/2` (stage 0 full ring `2\pi`) via `Pie`'s `arcCubics`. When `series2` is declared, the reference entity's discs or rings overlay in dashed stroke (`strokeDash = [4, 3]`, `fill = none`). More than `MaxFunnelStages = 16` stages is refused (`TooManyFunnelStages`).
   - *What an author may not express:* Non-monotonic rebounding stages, branching multi-source/multi-target graphs (use `Sankey`), or negative stage magnitudes.

3. **`Dumbbell` — paired-series category gap comparison.**
   - *Demand evidence:* Two-cohort, two-entity, or pre/post category comparisons where the signed gap `v_2 - v_1` per category is the primary analytical quantity, ranked by gap or level with optional confidence intervals.
   - *Channel composition tried and why insufficient:* `RangeBar` requires unsigned ordered spans (`start <= end`), erasing which series is higher and refusing negative deltas; grouped `Bar` anchors all bars at zero, obscuring narrow differences at high baselines.
   - *Semantics and layout:* `xField` names each category (duplicate non-withheld categories are refused), `yFields = [s1]` names the primary series, and required `series2` names the comparison series. Built on `laneFrame` (supporting both vertical and `Orientation.Horizontal`, `sortBy`, `yScale`, and `interval`), each category draws a connector line between `v_1` and `v_2`, optional `interval` (`low`, `high`) whiskers, a filled circle (`r = 4.5`, `Palette[0]`) at `v_1`, and a ringed filled circle (`r = 4.5`, `Palette[1]`) at `v_2`. When `dataLabels = Ends` (and by default where room permits along the connector without collision), the signed gap (`+Δ` / `-Δ` formatted with `valueFormat`) is written at the connector midpoint, counting non-fitting labels in `suppressedDataLabels`. More than `MaxPairedEntities = 200` categories is refused (`TooManyPairedEntities`).
   - *What an author may not express:* More than two compared series per dumbbell, temporal `yScale` ends (use `RangeBar`), or duplicate rows for one category.

4. **`Waterfall` — additive step decomposition reconciling to declared subtotals and totals.**
   - *Demand evidence:* Financial, retail, and statistical regression/adjustment decompositions where an initial value or raw difference is broken into additive positive and negative factor steps summing exactly to an adjusted subtotal or total.
   - *Channel composition tried and why insufficient:* Stacked `Bar` cannot float signed single-series increments from a running total while grounding start/subtotal/total bars at zero; `RangeBar` forces authors to pre-compute cumulative coordinates externally without verifying additive reconciliation.
   - *Semantics and layout:* `xField` names each step (unique per row), `yFields = [value]` holds each step's signed value, and optional `steps` maps step keys (`key`) to `WaterfallStepKind` (`Start | Delta | Subtotal | Total`; unlisted steps default to `Delta`, and duplicate or empty keys in `steps` or a `Start` after the first step are refused by `FUARAN218`). `Start` grounds a bar from `0` to `v_0` (`Palette[0]`) and sets `running = v_0`; `Delta` floats a bar from `running` to `running + v_i` (`Palette[3]` when `v_i >= 0`, `Palette[5]` when `v_i < 0`) and advances `running` with a dashed connector bridge to the next step; `Subtotal` and `Total` ground a bar from `0` to `v_i` (`Palette[0]`) and check `|running - v_i| \le 10^{-6} \max(1, |running|, |v_i|)` whenever no contributing step is withheld, refusing non-reconciling sums by name (`FUARAN218` / `MarkShape`). More than `MaxWaterfallSteps = 64` steps is refused (`TooManyWaterfallSteps`).
   - *What an author may not express:* Unreconciled totals (unless a contributing step is withheld under D38), logarithmic value axes, or multi-series waterfalls.

5. **`Slope` — two-period entity slope comparison with highlighted movers.**
   - *Demand evidence:* Period-over-period or season-over-season rank and magnitude comparisons across many entities, foregrounding significant movers against stable background entities.
   - *Channel composition tried and why insufficient:* Multi-series `Line` models each entity as a column in `yFields` (hitting `MaxSeries = 32`, forfeiting per-entity row projection for `sortBy`, `interval`, `withheldField`, and `factField`, and colouring every entity uniformly so movers drown in clutter).
   - *Semantics and layout:* `xField` names each entity (unique per non-withheld row), `yFields = [period1]` names the left vertical period spine, and required `series2` names the right vertical period spine on a shared value scale (`yScale`: `FitData` when omitted, or `IncludeZero` / `Log10` / `SymLog`). Optional `moverThreshold` (`t >= 0`, finite; negative or non-finite values refused by `FUARAN218`) classifies an entity as a mover when `|v_2 - v_1| \ge t` (and `|v_2 - v_1| > 0` when `t = 0`); when omitted, entities with `2 |v_2 - v_1| \ge \max_j |v_{2,j} - v_{1,j}| > 0` are movers. Non-movers paint beneath in muted neutral ink (`AxisInk`, opacity `0.32`, width `1.25`); movers paint above in `Palette[0]` (`v_2 > v_1`) or `Palette[1]` (`v_2 < v_1`) at width `2.25` with endpoint circles (`r = 3.5`), optional `interval` whiskers on the second period, and collision-gated endpoint labels. More than `MaxPairedEntities = 200` entities is refused (`TooManyPairedEntities`).
   - *What an author may not express:* Three or more periods (use `Line`), or custom per-entity colours.

6. **`CorrespondenceMap` — shared-axis contingency and perceptual biplot with axis inertia and fidelity ring.**
   - *Demand evidence:* Contingency-table correspondence analysis and brand-attribute perceptual maps plotting row entities and column entities together in a shared 2-D projection plane with explained-inertia shares on the axes and an origin-centred projection-fidelity ring.
   - *Channel composition tried and why insufficient:* `Scatter` carries no row-vs-column entity role distinction (separate glyphs, colours, and label channels from tidy table rows), validates no axis-inertia share pair `(I_1, I_2)`, and renders `pathField` as an open series trajectory rather than a closed reference fidelity ring beneath a two-role biplot.
   - *Semantics and layout:* `xField` (Dimension 1) and `yFields = [dim2]` (Dimension 2) hold finite 2-D coordinates on linear axes whose extents always include `(0, 0)` (marked with dashed origin crosshairs). Required `rowField` and `columnField` name the string columns carrying row-entity and column-entity labels (a row carrying non-empty text in both `rowField` and `columnField` is refused by `FUARAN218`). Optional `inertia` holds `[dim1Share; dim2Share]` (`0 < s_k \le 1` and `s_1 + s_2 \le 1 + 10^{-6}`, otherwise refused by `FUARAN218`), appended as percentages to the Dimension 1 and Dimension 2 axis titles (e.g. `"Dim 1 (54.2%)"`). Optional `pathField` (reused from Phase 2654) orders ring vertices in ascending numeric `pathField` order into a closed dashed polygon (`strokeDash = [4, 3]`, `fill = none`) beneath the points. Row entities draw as filled circles (`r = 4.5`, `Palette[0]`) and column entities as filled diamonds (`r = 5.0`, `Palette[1]`), with collision-gated labels. More than `MaxCorrespondencePoints = 500` combined row and column points is refused (`TooManyCorrespondencePoints`).
   - *What an author may not express:* Invalid inertia shares (`<= 0`, `> 1`, or sum `> 1`), three-dimensional projections, or arbitrary per-point styling.

**Rejected.** Promoting any of the six as a top-level `NodeKind` was rejected under `VOCABULARY.md` §2 (`ChartKind` is the scoped variant home for chart projections). Overloading `yFields` positionally for paired series, waterfall step kinds, or biplot role columns was rejected because named optional members (`series2`, `stages`, `funnelBase`, `steps`, `moverThreshold`, `rowField`, `columnField`, `inertia`) self-document their semantics and allow `FUARAN172` to refuse dead declarations on every other `ChartKind`.

**Consequence.** Every conformant codec host (`.NET`, TypeScript, Python, Go, Rust) admits all six `ChartKind` tokens and eight optional `ChartSpec` members (`enum-tokens.json`, `idl.json`, `schema.json`) and enforces `FUARAN218` shape and row invariants; `.NET` and TypeScript lower all six byte-identically over `chart-lowering/promoted/`, while Python, Go, and Rust render their declared `WIRE_FORMAT` §11.0 floor; `AgChartPlan` declines all six with typed `FallbackReason` cases so the first-party lowering always draws them (D89).

---

## 2026-12-31 — D105: `StaticRows.rowAction` (`RowAction = { action; label }`) carries wire-serialisable per-row actions on static tables

**Decided (Phase 2549).** `StaticRows` gains an optional `rowAction: RowAction<'Msg> list option` field (omitted on the wire when `None`), where `RowAction<'Msg>` is a non-discriminated record `{ Action: Action<'Msg>; Label: TextSource }` (Ordinal wire field order: `action`, `label`). Because `RowAction` carries `Action<'Msg>`, `StaticRows` becomes `StaticRows<'Msg>` in the generated F# layer (`StaticRows<TMsg>` in TypeScript), mirroring `KeyBinding<'Msg>`.

1. **Length alignment and decode refusals.** When `rowAction` is present on `staticRows`, its array length MUST equal `rows.length` (one `RowAction` per row). A length mismatch or non-array value is `WRONG_TYPE` at `$…staticRows.rowAction`; a `RowAction` missing `label` or `action` is `MISSING_FIELD` at `$…staticRows.rowAction[i].{label|action}`.
2. **Byte-identical HTML projection across all five hosts (`ElementPlan.VisPlan.staticGrid`).**
   - When `rowAction` is absent (`None`), every static table encodes and renders 100% byte-for-byte identically to pre-2549 (`nodes/table-1.json`).
   - When `rowAction` is present (`Some actions`), `<thead><tr>` appends one trailing `<th class="fuaran-table-header"></th>`, and each `<tbody><tr>` appends one trailing `<td class="fuaran-table-cell"><button class="fuaran-grid-cell-button" type="button">…</button></td>` holding the resolved `label` text (plus `data-fuaran-commit="<nodeId>"` when `action` is `Action.CommitLocal`). Reuses the existing `.fuaran-grid-cell-button` CSS class across all hosts (zero CSS or vocabulary-fingerprint change).
   - Client renderers (`Fuaran.UI.Renderer` via `Attach.StaticRowAction` and `@fuaran-ui/renderer`) wire the button's `onClick` through the runtime's dispatch gate (`CanDispatch`) and call `stopPropagation()` so clicking the trailing action button never fires `GridRowSelect` on a selectable static table.
3. **Tree walks and analysis.** `BindingWalk`, `DeadOnDecode`, `StructuralQuery.actionsOf`, and `UiWitness` walk `StaticRows.RowAction` labels (`TextSource`) and actions (`Action<'Msg>`) on the same wire-survivable footing as `Button.OnClick`, `Callout.OnDismiss`, and `Box.KeyBindings`.
4. **Measured 200-row impact (`table-200-static` vs `table-200` / `table-200-text`, `docs/CLIENT-RENDER-COST.md`).** On AMD Ryzen 9 9950X (Edge 159 headless 30 samples / .NET 10 SSR 200 samples): tree nodes 802 -> **3**, DOM elements 2,006 / 1,606 -> **1,014**, browser full render 11.23 / 9.01 ms -> **7.15 ms**, browser React render 2.30 / 2.05 ms -> **1.08 ms**, browser structural change 6.42 / 4.53 ms -> **3.40 ms**, and .NET SSR 1,542.0 / 757.1 µs -> **134.1 µs** (HTML 194,202 / 180,602 B -> **43,429 B**, allocation 4.90 / 2.72 MB -> **834,832 B**).

**Rejected.** Reusing `DataGrid.onRowClick` or `CellKind.Button` for static tables was rejected because both are host-only closures that erase to `"<closure>"` on the wire and cannot survive wire serialisation. Modelling per-row actions as a list of `RowAction option` (sparse `null` entries) was rejected because D1 forbids JSON `null` in canonical wire output and every row in an actionable table carries an explicit label and action.

**Consequence.** Every conformant host (`.NET`, TypeScript, Go, Python, Rust) decodes, validates, encodes, and server-renders `staticRows.rowAction` byte-identically; F# exposes `TableSpec<'Msg>.RowAction`, C# exposes `RowAction` / `TableOptions.RowAction`, TypeScript exposes `RowAction<TMsg>` / `TableOptions.rowAction`, and Python exposes `RowAction` / `ui.table(..., row_action=...)`. No wire-profile step (§15.4 optional-field exemption).

---

## 2026-12-31 — D104: `Callout.onDismiss` dispatches through the gate, and standalone boolean toggles live on `Input` `NodeKind.Toggle` (`ToggleAppearance = Switch | Checkbox`), not `Meta` `NodeKind.Switch`

**Decided (Phase 2538).** Two authoring gaps from real tree-authored surfaces are closed additively across the IDL, wire corpus, and all five conformant hosts:

1. **`CalloutSpec.OnDismiss: Action<'Msg> option` (§2.1 field addition).** `Callout` previously carried `Dismissable: bool` with no action slot, leaving its rendered dismiss button permanently inert on both tiers. Appending optional `onDismiss: Action<'Msg> option` (omitted when `None`) lets a dismissable callout dispatch its action through the runtime's dispatch gate (`CanDispatch`) when the reader activates the dismiss control, mirroring `Modal.onDismiss`. When `OnDismiss = None`, the rendered `<button class="fuaran-callout-dismiss" aria-label="Dismiss">×</button>` stays byte-identical and inert; when `Dismissable = false`, no dismiss button is rendered.
2. **Standalone boolean input control: `NodeKind.Toggle` (`Category = "Input"`, `ToggleSpec<'Msg>`), NOT `NodeKind.Switch`.** The initial phase framing assumed the standalone toggle lived on `SwitchSpec` (`NodeKind.Switch`). Inspection of `Vocabulary.fs` refuted that premise: `NodeKind.Switch` (`SwitchSpec<'Msg>`, `Category = "Meta"`) is the declarative conditional view-branching container (`cases`, `default`, `on`, `stateKey`, `autoAdvanceMs`), not an input control, and `inputKinds` had no standalone boolean toggle outside `Form` / `Filters`. `NodeKind.Switch` is left completely untouched.
   - `NodeKind.Toggle` carries required `label: TextSource`, required `value: Binding<bool>`, optional `onChange: (bool -> Action<'Msg>) option`, optional `disabled: Binding<bool> option`, omit-at-default `appearance: ToggleAppearance` (`Switch` default, omitted on the wire; `Checkbox` emitted on the wire), and optional `affordance: Affordance option`.
   - **Positional tag sharing (§11.4 / D40):** Like `Text` (`NodeKind.Text` vs `FormFieldKind.Text`), the tag `"Toggle"` is resolved by position: at node position it decodes as `NodeKind.Toggle` (requiring `label` and `value`); inside `Form.fields[]` or `Filters.items[]` it decodes as `FormFieldKind.Toggle`.
   - **Accessibility & rendering:** `ElementPlan.InputPlan.toggle` renders `<label class="fuaran-toggle fuaran-toggle-{switch|checkbox}"><input class="fuaran-toggle-input" type="checkbox" ... /><span class="fuaran-toggle-label">...</span></label>`. At `ToggleAppearance.Switch`, `<input>` carries `role="switch"` and resolved `aria-checked="true"|"false"`. At `ToggleAppearance.Checkbox`, `<input>` omits `role="switch"` so assistive technology exposes its native `checkbox` role outside any `Form`. On activation, if `disabled` resolves `true` nothing happens; otherwise if `onChange` is present it dispatches `onChange next` through the gate, and if absent it writes `next` back to `State` / `Filter` when `value` targets one.
   - **§16 lenient accept:** An explicit `"appearance": "Switch"` on decode is accepted leniently and normalises away on re-encode.
   - **Confusion deltas recorded in `docs/VOCABULARY.md`:** (a) `NodeKind.Toggle` (standalone boolean input) vs `NodeKind.Switch` (conditional view-branching container); (b) `NodeKind.Toggle` (standalone outside a `Form` / `Filters`) vs `FormFieldKind.Toggle` / `FormFieldKind.Checkbox` (fields inside `Form.fields[]` / `Filters.items[]`).

**Rejected.** Overloading `NodeKind.Switch` (`SwitchSpec`) with boolean toggle fields would conflate a `Meta` conditional branch container with an `Input` boolean control. Minting separate `SwitchInput` and `Checkbox` node kinds would split one boolean-state control across two discriminators when the only semantic distinction is `ToggleAppearance = Switch | Checkbox`.

**Consequence.** Every conformant host implements `Callout.onDismiss` and `NodeKind.Toggle` (with `ToggleAppearance`), F# exposes `Fuaran.toggle` and `Fuaran.checkbox`, C# exposes `Fuaran.Toggle` / `Fuaran.Checkbox` / `CalloutOptions.OnDismiss`, and the `fuaran-reference.css` vocabulary fingerprint advances with the five `fuaran-toggle*` classes and `fuaran-kind-toggle`.

---

## 2026-12-31 — D103: a published figure's recipe is a canonical `FuaranRecipeV1` document over columnar tables, and a host-resolved source defaults to disclosing its result rows only

**Decided (Phase 2778).** Phase 2768 lets a reader download the rows a `Chart` or `DataGrid` shows as RFC 4180 CSV, and
Phase 2749 (`WIRE_FORMAT` §35) traces a pipeline binding step by step in process. For a computed figure (`Binding.Transform`
or `Binding.Expr`), the CSV carries the answer and not the working. A **recipe** packages the working as one canonical
cross-host JSON file (`Fuaran.UI.Recipe`) that leaves the page under `RenderPolicy.ReaderExport` and can be checked offline
by re-evaluating the pipeline with the reference evaluator (`fuaran verify`).

1. **The canonical JSON form (`"$type": "FuaranRecipeV1"`, zero `null` values).** A recipe is serialized through
   `Fuaran.Core.Canonical.write Rendering.CrossHost` (Ordinal member ordering, canonical IEEE-754 number formatting, compact
   UTF-8 text, and structural absence per D1 — optional members are omitted rather than set to `null`):
   - `"$type"` — `"FuaranRecipeV1"`.
   - `"source"` *(present when source-row disclosure is permitted; omitted otherwise)* — the resolved primary input table in
     canonical columnar wire form (`ColumnCodec.encodeJson (Embedded inputTable)`), preserving exact column types (`int`,
     `float`, `decimal`, `string`, `bool`), validity bitmaps, empty-table schemas, and field unit/label metadata without
     JSON `null`s. For `Binding.Expr`, `"source"` is `Derivation.exprFrame`.
   - `"sources"` *(present only when source-row disclosure is permitted and the pipeline names one or more secondary
     `DataSource.Ref` tables in `join`, `union`, `intersect`, `except`, or `predict` steps; omitted when empty or withheld)*
     — an object mapping each referenced source name to `ColumnCodec.encodeJson (Embedded refTable)`.
   - `"pipeline"` — JSON array of the written pipeline steps in canonical wire form (`DataFrameCodec.encodeTransform` per
     step; for `Binding.Expr`, `Derivation.exprPipeline`).
   - `"parameters"` — an object recording the parameter environment in force:
     - `"env"` *(omitted when empty)* — bound scalar parameters, each value encoded as its canonical literal expression
       `DataFrameCodec.encodeExpr (Lit cell)` (matching `WIRE_FORMAT` §35 `derivation-trace-laws`, with zero `null`s even for
       `Cell.Null`).
     - `"lists"` *(omitted when empty)* — bound list parameters, each an array of canonical literal expressions.
     - `"unbound"` *(omitted when empty)* — Ordinal-sorted array of unbound parameter names whose `filter` steps
       `Derivation.effectivePipeline` prunes.
     When no parameters are active, `"parameters"` is `{}`.
   - `"result"` — the resulting table in canonical columnar wire form (`ColumnCodec.encodeJson (Embedded resultTable)`). For
     a `Chart` declaring `withheldField`, withheld rows keep only `withheldField :: ChartMarks.positionsOf spec` valid and
     clear every other column's cell in that row to invalid with its type's zero/empty placeholder, obeying D99.
   - `"stamp"` — the provenance stamp object:
     - `"specHash"` — `"sha256:<64 lowercase hex>"` over the canonical CrossHost wire JSON of the figure's `NodeKind`
       (`NodeKind.Chart` after D99 `withheldSpecRemoved`, matching `Charts.specHashOf`, or `NodeKind.DataGrid`) or, for a
       standalone binding outside a figure, the canonical wire `Binding`.
     - `"sourceFingerprint"` *(present if and only if `"source"` is present; omitted when source rows are withheld)* —
       `"sha256:<64 lowercase hex>"` over `"fuaran-recipe-source:v1\n"` concatenated with the canonical CrossHost JSON of
       `"source"` (or `{"primary": <source>, "refs": <sources>}` when `"sources"` is non-empty).
     - `"pipelineHash"` — `"sha256:<64 lowercase hex>"` over `"fuaran-recipe-pipeline:v1\n"` concatenated with the
       canonical CrossHost JSON of `{"parameters": <parameters>, "pipeline": <pipeline>}`.
     - `"evaluatorVersion"` — `"pipeline-eval@1"`, the cross-host semantic version of the pipeline evaluation contract.
     - `"loweringVersion"` — `"chart-lowering@1"` for a `Chart` (`Charts.loweringVersion`), `"grid-lowering@1"` for a
       `DataGrid`, or `"binding@1"` for a standalone binding.

2. **The disclosure rule for host-resolved sources (`Recipe.SourceDisclosure` and `RenderPolicy.RecipeSources`).**
   - **Inline and embedded sources** (`TransformSource.Data(Embedded _)`, `Binding.Expr`'s unit frame,
     `TransformSource.Live(Binding.Static _, _)`, and `TransformSource.Live` reading an inline `State`, `Filter`, or
     `Selection` default snapshot when the host store holds no override for that key) are already carried by the document
     and disclose their source rows whenever export is offered (`exportable = true` and `RenderPolicy.ReaderExport = Allow`).
   - **Host-resolved sources** (`TransformSource.Data(Ref name)`, `TransformSource.Live(Binding.Query(name, _, _), _)`,
     `TransformSource.Live` reading a host-populated `State`, `Filter`, or `Selection` slot, any un-named host closure or
     capability binding, and any secondary `DataSource.Ref name` inside a pipeline step) may hold rows or columns beyond
     what the aggregated figure discloses. By default (`SourceDisclosure.ResultOnly`, the default on `RenderPolicy.defaults`),
     a figure reading any host-resolved source emits a **result-only recipe**: `"pipeline"`, `"parameters"`, `"result"`, and
     `"stamp"` (without `"source"`, `"sources"`, or `"sourceFingerprint"`). Source rows are included only when every
     host-resolved source the pipeline reads is explicitly permitted by the host (`SourceDisclosure.AllowSources names` or
     `SourceDisclosure.AllowAll`).
   - **Interaction with D99 (`ChartSpec.withheldField`).** A chart declaring `withheldField` over an inline or embedded
     pipeline table offers no recipe at all (matching D99 clause 4, since `specHash` over an embedded source would vary with
     withheld cells). Over a host-resolved source, if any output row is withheld, raw source rows are never disclosed even
     when the host lists the source in `RecipeSources`, because re-evaluating raw source rows would reconstruct the withheld
     aggregate.

3. **Verification and typed failure attribution (`Recipe.verify` and `fuaran verify`).** Verification decodes the canonical
   recipe, checks `"stamp"` (versions, digest syntax, `"source"` / `"sourceFingerprint"` coherence, and any caller-supplied
   expected `"specHash"`), checks `"pipelineHash"` against `("pipeline", "parameters")`, refuses a result-only recipe lacking
   `"source"` (or lacking a required `"sources"` entry) as `UndisclosedSource`, checks `"sourceFingerprint"` against
   `("source", "sources")`, re-evaluates `Derivation.effectivePipeline` through `DataFrame.evalPipelineWithInEnv`, and
   compares the canonical columnar encoding of the recomputed table byte-for-byte against `"result"`. Alterations therefore
   fail deterministically by name: `stamp`, `pipeline`, `source`, or `result` (alongside `invalidFormat` and
   `undisclosedSource`).

4. **Renderer controls and no-script budget.** When `GridExport.offered policy spec.Exportable` holds on a `Chart` or bound
   `DataGrid` whose `Source` carries a `Binding.Transform` pipeline, the client renderer draws an `"Export recipe"` button
   (`.fuaran-grid-export`, delivering `<stem>.recipe.json` gated by `ActionDescriptor.Export`) beside `"Export CSV"`, and
   the server renderer emits an inline `data:application/json;charset=utf-8,` anchor (`download="<stem>.recipe.json"`) when
   the recipe's UTF-8 byte length is at most `GridExport.inlineByteLimit` (262,144 B), omitting the recipe link above that
   bound. `RenderPolicy.ReaderExport = Refuse` suppresses both controls and all inline data.

**Rejected.** (a) Encoding `"source"` and `"result"` as row-object arrays (`RowCodec.encodeRows`) instead of canonical
columnar `Table` payloads (`ColumnCodec`): row objects erase `int`-versus-`float` and `decimal`-versus-`string` distinctions,
drop field units and labels, and lose the schema of zero-row or all-null tables, breaking exact re-evaluation across the
transform law corpus. (b) Stamping the .NET assembly or NuGet version as `"evaluatorVersion"`: a host-specific package
version prevents the TypeScript host (Phase 2806) from emitting byte-identical recipes for the same figure. (c) Disclosing
host-resolved source rows by default whenever `exportable = true`: an author marking an aggregated chart exportable consents
to readers taking the plotted totals, not the underlying record-level query table unless the host declares that source
disclosable.

**Consequence.** Every conformant host has one closed, `null`-free canonical recipe format over codecs it already certifies
(`ColumnCodec` and `DataFrameCodec`), pinned by golden files in `Fuaran.UI.Tests` for Phase 2806 (`fuaran-ts`) to match
byte-for-byte, and verifiable offline via `Fuaran.UI.Recipe.verify` and `fuaran verify`.

## 2026-12-30 — D102: a subset of the language is a canonical profile document in `Fuaran.UI.Profiles`, and the draft `publishing` profile forbids inline data and fits a single tool schema

**Decided (Phase 2771).** The full wire-format schema (`wire-format-fixtures/schema.json`) now stands at 300,084 bytes
(60,366 `o200k_base` tokens) across 45 node kinds and `TreeOp`, too large to pass as an assistant tool's argument
schema. Narrow subsets are carried as pure data documents in a separate Fable-portable package, `Fuaran.UI.Profiles`,
over profile-agnostic vocabulary introspection and subset-schema emission in `Fuaran.UI.Ops.SchemaGen`.

1. **The profile document shape (`LanguageProfile`, version `1`).** A profile is a canonical cross-host JSON document
   (`"$type": "LanguageProfile"`, `"version": 1`) carrying `"name"`, `"summary"`, `"draft"` (`bool`), optional `"notes"`,
   and six allow-list axes over the wire language:
   - `"nodeFields"` — admitted optional node-envelope wire traits (from `accessibility`, `fallback`, `state`, `style`,
     `tooltip`, `visible`; `"id"` and `"kind"` are structural on every `Node`).
   - `"kinds"` — non-empty map from admitted wire `NodeKind` `$type` tags to the admitted wire fields of each kind.
     Every unconditionally wire-required field of an admitted kind (and at least one arm of any disjunctive required
     group, such as `Switch`'s `on | stateKey`) must be included or `Profile.load` refuses the profile.
   - `"bindings"` — non-empty list of admitted `Binding` `$type` tags (also governing `TextSource.I18n`).
   - `"dataSources"` — admitted `DataSource` forms (`"ref"`, `"embedded"`).
   - `"pipelineVerbs"` — admitted `Transform` step `$type` tags.
   - `"exprForms"` — admitted `ColExpr` `$type` tags.

   `Profile.load` checks every named construct against `SchemaGen.languageVocabulary` and refuses unknown kinds, fields,
   bindings, data sources, verbs or expression forms at load time by name. `Profile.decodeNode` decodes wire JSON under
   a `LoadedProfile`, refusing any construct outside the profile (and any undeclared extra member) with the profile's
   name, the offending construct and its `$`-rooted JSONPath. `Profile.generateToolSchema` emits a closed
   (`additionalProperties: false`), `Node`-rooted Draft 2020-12 JSON Schema pruned to reachable `$defs` (collapsing
   `Binding_*` instantiations when their narrowed bodies coincide, and hoisting `WireNumber`), and
   `Profile.generateDescription` renders a concise Markdown tool description. `Fuaran.UI.Profiles` holds zero node kind,
   field, binding, data-source, verb or expression names in its code, and `SchemaGen` holds zero profile knowledge.

2. **The `publishing` profile (contents marked draft).** Shipped inside `Fuaran.UI.Profiles` under `profiles/` for
   presenting a self-contained figure, statistical table or annotated summary over named dataset handles:
   - **Node traits (4 of 6):** `accessibility`, `style`, `tooltip`, `visible`. Left out: `state` (interactive loading /
     empty / error lifecycle and closure) and `fallback` (cross-version widget fallback, unneeded inside a closed 8-kind
     grammar). Host-only non-wire fields (`extraAttributes`, `keptMembers`, `motion`) never cross the wire.
   - **Node kinds (8 of 45) and their fields:**
     - `Box`: `breakBefore`, `children`, `heading`, `keepTogether`, `layout`, `role`. Left out: `keyBindings`
       (interactive keyboard `Action` dispatch) and `themeScope` (inline CSS custom-property overrides, owned by the
       publication shell).
     - `Heading`: `level`, `text` (all wire fields).
     - `Markdown`: `citations`, `text` (all wire fields).
     - `Callout`: `body`, `heading`, `icon`. Left out: `dismissable` (client dismissal toggle on a static note).
     - `Metric`: `comparisons`, `format`, `icon`, `label`, `subtext`, `trend`, `trendFormat`, `trendPolarity`, `value`
       (all wire fields).
     - `Fact`: `help`, `icon`, `label`, `reference`, `value` (all wire fields).
     - `Chart` (37 of 43 wire fields): `annotations`, `binEndField`, `centreLabel`, `curve`, `dataLabels`, `exportable`,
       `facetField`, `factField`, `groupField`, `innerRadius`, `interval`, `kind`, `legendPosition`, `markers`,
       `normalized`, `orientation`, `outlierField`, `pathField`, `scale`, `series`, `sizeField`, `sortBy`, `source`,
       `stacked`, `subtitle`, `title`, `valueFormat`, `withheldField`, `xField`, `xScale`, `xTitle`, `y2Format`,
       `y2Scale`, `y2Title`, `yFields`, `yScale`, `yTitle`. Left out (6): `brushStateKey`, `handles`, `onPointClick`,
       `showNavigator`, `viewportStateKey` (interactive client state and closures), and `regions` (inline map polygon
       outlines outside tabular/chart figure publishing).
     - `DataGrid` (7 of 21 wire fields): `columns`, `defaultSort`, `exportable`, `keepRowsTogether`, `repeatHeader`,
       `rowKeyField`, `source`. Left out (14): `staticRows` (forbids assistant-typed literal table cells so every table
       derives from a resolved dataset handle), `editable`, `editStateKey`, `editOpKey`, `onRowClick`, `pageSize` and
       `pageStateKey` (interactive pagination pair), `reorderable`, `rowKey` (closure), `rowTotal` and `windowStateKey`
       (virtual scroll window pair), `sortStateKey`, `transferInKey` and `transferOutKey`.
   - **37 node kinds left out, by reason:**
     - Interactive inputs and actions (5 — `Button`, `FileUpload`, `Filters`, `Form`, `Select`): a published figure is a
       static reading rather than a control form.
     - Application navigation, overlays and chrome (9 — `Disclosure`, `Modal`, `ScrollArea`, `Skeleton`, `SplitPanel`,
       `Stepper`, `Switch`, `Tabs`, `Toast`): view-switching and transient chrome belong to interactive applications.
     - Host and composition escape hatches (5 — `Custom`, `ErrorBoundary`, `FragmentDecl`, `FragmentRef`, `Mount`): open
       extension seams and template definitions outside a closed single-turn tool emission.
     - External media, links and embeds (4 — `Embed`, `Image`, `Link`, `Media`): external URL egress and untrusted media
       assets outside a self-contained dataset figure.
     - Low-level or redundant display and visualisation kinds (14 — `Badge`, `CodeBlock`, `Divider`, `Drawing` which
       `Chart` lowers to internally, `Icon`, `LabelValueRow` covered by `Fact` and `Metric`, `List` covered by
       `Markdown`, `Map`, `Math`, `Progress`, `Sparkline`, `SummaryList`, `Text` covered by `Markdown` and `Heading`,
       `Tree`).
   - **Bindings (3 of 13) and data sources (1 of 2):** `Expr`, `Query`, `Transform`, with `dataSources` limited to
     `"ref"`. Left out: `Static` and `"embedded"` (so the assistant never types raw numbers or inline table rows into a
     bound slot; every number is read from a named handle or computed by a relational pipeline or parameterised
     expression), `State`, `Filter`, `Selection`, `Local` (client interactive state), `Computed` and `Invoke` (host
     closures and capability RPC), `Now` (wall-clock non-determinism), `I18n` (application string catalogues), and
     `Format` (`Metric`, `Chart` and `DataGrid` carry their own typed format fields).
   - **Pipeline verbs (14 of 21):** `derive`, `distinct`, `except`, `filter`, `groupBy`, `intersect`, `join`, `limit`,
     `pivot`, `project`, `sort`, `union`, `unpivot`, `window`. Left out (7): `define` (user-defined pipeline functions),
     `fit`, `predict`, `kmeans`, `bootstrap` (statistical modelling and resampling), and `lttb`, `envelopeBin`
     (viewport series downsampling). Until Phase 2764 names the relational compute profile on the wire, `publishing`
     lists these 14 relational verbs explicitly and marks them for replacement by that profile name.
   - **Expression forms (14 of 18):** `apply`, `binary`, `case`, `cast`, `coalesce`, `col` (in pipeline steps only;
     forbidden in `Binding.Expr` by the wire contract and `ScalarColExpr`), `convert`, `in`, `isNull`, `lit`, `not`,
     `param`, `quotient`, `rounded`. Left out (4): `now` (wall-clock non-determinism), `arg` and `invoke` (`define`
     function bodies and calls), and `interpolate` (piecewise curve interpolation).

3. **Stated budget and measured size (UTF-8 bytes and exact `Microsoft.ML.Tokenizers` `o200k_base` tokens).**
   The budget for `publishing` as a single tool definition is **at most 40,000 B (10,000 `o200k_base` tokens)** for the
   JSON Schema and **at most 4,000 B (1,000 `o200k_base` tokens)** for the tool description (44,000 B / 11,000 tokens
   combined). Measured at `0.127.0`:

   | Artefact | UTF-8 bytes | `o200k_base` tokens | Budget | Share of full `schema.json` |
   |---|---:|---:|---:|---:|
   | Full `wire-format-fixtures/schema.json` (45 kinds + `TreeOp`) | 300,084 B | 60,366 | — | 100.0% |
   | `publishing.profile.json` | 2,021 B | 457 | — | 0.7% B / 0.8% tok |
   | `publishing.schema.json` | **32,778 B** | **8,616** | <= 40,000 B / <= 10,000 tok | **10.9% B / 14.3% tok** (−89.1% B / −85.7% tok) |
   | `publishing.description.md` | **2,596 B** | **677** | <= 4,000 B / <= 1,000 tok | — |
   | `publishing` tool total (schema + description) | **35,374 B** | **9,293** | <= 44,000 B / <= 11,000 tok | — |

**Rejected.** (a) Putting profile definitions or profile-specific switches inside `Fuaran.UI.Ops`: `Fuaran.UI.Ops` owns
the full wire codec and schema mirror, whereas different hosts register different subset documents without moving the
core codec package. (b) Leaving `ColExpr` and `DataSource` as unconstrained `{ "type": "object" }` inside generated
profile tool schemas, or omitting `additionalProperties: false`: excluded fields, inline embedded tables, and excluded
expression forms would then pass JSON Schema validation and fail only after emission. (c) Making a cross-host wire
conformance claim for `publishing` before the Phase 2772 emission evaluation reports: the mechanism is public surface,
while `publishing`'s contents remain draft until evaluated.

**Consequence.** Any deployment can author a `LanguageProfile` JSON document, validate it at load against the language's
type model, enforce it at decode with profile-attributed refusals, and generate its Draft 2020-12 tool schema and
description at run time through `Fuaran.UI.Profiles`. `publishing.profile.json`, `publishing.schema.json` and
`publishing.description.md` ship as `profiles/` package content and are drift- and budget-checked in
`Fuaran.UI.Profiles.Tests`.

## 2026-12-23 — D101: every leg of the Fable stage runs in one bounded pool, and what the legs share is written before it starts

**Decided (Phase 3258).** `tests/fable-laws/fable-check.ps1` queues each leg as a job and runs the jobs several at a time,
under the one degree D98 chooses. Before this the portability compiles overlapped and eight legs then ran one after another.
The legs, what each must show, and every `--noCache` are unchanged.

1. **The jobs.** Each portability entry is one. So are: the .NET run of the laws; their Fable compile and Node run; the render
   suite's compile and Node run; the Core gate; the program parity compile and Node run; the apply parity leg; the packed
   consumer; its cache-repair self-test; and the watch leg. A step that needs another's output is in the same job.
2. **What more than one leg reads is written first, one step at a time**: the render suite's `npm ci` when its lock file moved,
   the .NET build of the laws, the build of the packages the packed consumer packs, then a restore of each project a job
   compiles. Inside the pool a compile runs `--noRestore`, the laws run `--no-build` and the packs are `--no-build`.
3. **Every directory a job writes is its own**, and each job names them. Two jobs that would write one directory, or one inside
   the other, stop the stage before the pool starts.
4. **With more than one job at a time the other legs start before the portability entries.** The entries are the short jobs, so
   they fill the slots the long ones leave.
5. **`FUARAN_FABLE_PARALLELISM=1` runs the jobs in the order they had**: the entries, then the other legs as
   point 1 lists them.
6. **One line is printed as each step finishes, and each leg's output is then printed whole, in the order it always had.** A leg
   that leaves no result fails by name.
7. **The memory allowed for one job is 1,928 MB**, up from 1,503, because the law harness's compile is now in the pool.
   The other legs need between 1,182 and 1,910 MB.

**What each leg writes that another may read.** Measured by comparing every file in the tree before and after each leg.

| Leg | Written in a shared place, before this decision | Now |
|---|---|---|
| any Fable compile | the restore output of its closure (`src/*/obj/project.assets.json` and its neighbours) | restored before the pool |
| any Fable compile | `ILLink.Substitutions.xml` and `<project>.assets.cache` in `src/*/obj/Release` | both turned off for the pool |
| the laws on .NET | the restore output, `src/*/obj/Release` and `src/*/bin/Release` of 20 projects | built before the pool |
| the packed consumer | the same for 15 projects | built before the pool; each pack writes one `.nuspec` nothing else reads |
| the watch leg | the restore output, and `src/*/obj/Debug` of 9 projects | restored before the pool; the only compile in Debug |
| the Core gate, the self-test | nothing: no reference into `src/`, and folders of their own | unchanged |

No leg had to run alone.

**Measured** on 16 logical cores and 32,281 MB, 2026-12-23, the full lane at degree 4, nothing skipped, one session.

| | Wall clock | Sum of the legs | The machine |
|---|---|---|---|
| Before | 1,071.8 s | 2,012.0 s | other builds for the first third, then near idle |
| Before, a second run | 1,621.4 s | 3,157.9 s | a full gate of another repository beside it throughout |
| After | 717.1 s | 2,501.8 s | other builds beside it throughout |

A step's own time rises when others run beside it, so the sums are not comparable between rows; the wall clock is. With
`FUARAN_FABLE_PARALLELISM=1`, a run of the legs without the entries finished them in the order of point 5.

**Rejected.** A private copy of the source tree for each leg that builds: it would build the same projects again in each.
Running the legs that build after the pool: the packed consumer alone is 160 to 190 s. A pool that starts each leg as its
own copy of this script: the skip by address and the records would then be decided in several processes.

**Consequence.** A leg added to the stage is queued with `Add-Job`. If it builds or restores anything under `src/`, that step
is its `-Prepare` or its `-Restore`, never a step of the job.

## 2026-12-23 — D100: the gate's test suites run several at a time, through one runner that both entry points call

**Decided (Phase 3259).** `scripts/run-suites.ps1` runs a list of suites. `run.ps1` and `Build.fs`'s `Test` target choose
the list, as they did before (the lane, the manifest, the corpus check), and neither starts a suite itself. The suites, the
tests and the verdict are those of the sequential run.

1. **At most six suites run at once, and no more than half the logical cores.** `FUARAN_SUITE_PARALLELISM` names another
   number, and one that cannot be read gives the default. The stage cannot end before its longest suite does, and at six it
   nearly reaches that: 107 to 109 s in three runs whose longest suite took 101 to 104 s, against 271 s and 369 s one
   after another, on a 16-core machine doing other work. Four took 121 s and eight took 101 s.
2. **The longest starts first**, by `seconds` in `test-suites.json`. A wrong value costs time and nothing else.
3. **Each suite has a temp folder of its own.** The command-line tool's suite writes fixed file names under the temp folder.
4. **Output is printed whole, in roster order**, with a line as each suite finishes, so a log still says which suite printed
   what.
5. **Every suite in the list runs, and every red one is named.** The exit code and the `verify FAILED at` line are those of
   the first red suite in roster order, so two runs of one red tree name the same suite. A suite that does not start, or
   exits 0 having printed nothing, is red.
6. **`FUARAN_SUITE_PARALLELISM=1` is the run as it was:** roster order, live output, stopping at the first red suite. A run
   that also builds (`run.ps1 -SkipBuild`, where each suite is built as it is run) is always this one: suites share the
   projects they reference, and one may not write an output folder that another is running from.
7. **A suite that must run alone says why**, in `alone`. One does. `Fuaran.UI.Program.Bench` asserts only that its query
   commits, so company could not turn it red, but it prints a time that would read as slower code.
   `Fuaran.UI.Renderer.Web.Tests` ran alone at first: it drives a real browser and deleted the profile folder when the
   browser exited, and beside other suites, once in five runs, a helper process of the browser still held a file there.
   The test now waits for the browser's whole process tree before the delete, and the suite runs beside the others.
8. **A runner that is stopped stops its suites.** On Windows this holds when the runner is killed, through a job object. On
   other systems it holds for an interrupt; after a kill the suites run to their own end.

**This degree and the Fable stage's do not add up.** The Fable stage starts when the test stage has ended, in both entry
points, so at no time do both apply. Each has its own number because their work differs: a Fable compile is bounded by the
memory it takes, and a suite by the cores it shares.

**What was left alone.** Suites that assert a time run beside the others. Each bound is far above the reading (5 s for a
chart's lowering, 2 s for a refusal) or compares two readings taken together, and none failed at four, six or eight at a time.

**The gate does not run `scripts/run-suites.tests.ps1`.** Like `fable-check.tests.ps1`, it proves something about the runner
and nothing about the repository, and it takes about forty seconds. Run it when the runner changes.

---

## 2026-12-23 — D99: a withheld value reaches no emitted file, the provenance document included

**Decided.** A chart's SVG can carry the chart it was drawn from (`ChartProvenance.SpecOnly`, `SpecAndData`). The
drawing never stated a withheld value (D38), and that document did: it encoded the rows as they were given, so the number
behind a `withheld` placeholder was in the same file. D38 says the flag column is read "whatever its own value cells
hold", so a host was never told to blank them, and the chart's downloaded file already kept them out. The document now
does too.

1. **A withheld row keeps where it was drawn, and nothing else**: its x cell, the names its mark goes by, the bin's end,
   the panel and the path order where the kind reads them, and the flag. What stays is named (`ChartMarks.positionsOf`,
   which the downloaded file reads as well) and the rest goes, so a column the chart does not plot goes with it: it may
   be the same value in another currency.
2. **Rows the spec states are redacted as the feed is**, whether they are its source or the default of a `State`,
   `Filter` or `Selection` source. `SpecOnly` carried those.
3. **Both hashes are over what the file carries.** A fingerprint that moved with a withheld value would let a reader try
   guesses at it, with no row in the file at all.
4. **Where it cannot be told, there is no document.** A `Transform` over a table the document states, or with a step that
   reads one, makes the flag column itself, so nothing says which cells of that table it covers. The chart is drawn, and
   the file does not describe itself. A table that is only named is no such case.
5. **A released row is carried whole**, columns the chart does not plot included: recovering the data is what
   `SpecAndData` is for. A host that must not send a column takes it out of the rows first.

**Rejected.** Leaving it to the host: every host would have to know the rule, and one that forgot would send the number
in a file whose picture says it was withheld. Writing the word `withheld` in the value cells, as the downloaded file
does: that file is read by people, and here a text cell in a column of numbers would change which series a chart reads
from its rows.

**Consequence.** A chart that declares no `withheldField` has the document it had, byte for byte, and no picture moves.
The stamp of a chart that does declare one moves where a row is withheld, so a file written before this no longer
re-derives; such a file holds the values and should be written again. A chart that reads its series from its rows
(`yFields` empty) reads them from the released rows when it is recovered. No wire member and no corpus fixture is
involved, and no other host writes the document.

---

## 2026-12-23 — D98: the Fable stage chooses how many compiles run at once from the machine's free memory and cores, and says which bound chose

**Decided (Phase 3257).** `tests/fable-laws/fable-check.ps1` runs as many compiles at once as the smallest of four
numbers allows: the compiles queued, a cap of 4, the logical cores, and the free memory divided by what one compile
needs. It is never below 1. The stage prints the number, the bound that set it and the readings it was made from.

1. **What one compile needs is 1,503 MB, and it is a measurement**: the peak working set of the whole process tree of the
   largest entry, `Fuaran.UI.MVU`, compiled alone on 2026-12-23. The other entries measured were 264 MB, 1,187 MB and
   1,292 MB. The law harness is not an entry and needs 1,928 MB, so a job of that size run in the same pool raises the
   figure.
2. **The cap stays 4.** Its evidence is Phase 2253's: 12 at once finished far later than 4. No higher cap was tried in
   this phase, so nothing here supports another number.
3. **Memory is read once, after the serial restore**, by the reading a failed leg's account already made. It is Windows
   only. Where it cannot be read the bound is dropped and the rule is what it was before: compiles, cap, cores. That is
   the case on the Linux CI runner, whose degree therefore does not change.
4. **`FUARAN_FABLE_PARALLELISM` still overrides the cap, the cores and the memory**, and 1 is still the sequential lane.
   Campaign briefs and approval scripts no longer set it. They set 2, for a machine they could not see, and the stage
   then ran at 2 on a machine with room for 4.
5. **The stage's budget is 1550s**, 1.5 times a full lane of 1033.7s measured on 2026-12-23 at the chosen degree of 4, on
   16 logical cores and 32,281 MB with no other gate running. It covers 23 entries and the legs after them. The 480s it
   replaces was measured over 12 entries, and every recent full run broke it.

**Rejected.** A second environment variable that supplies the free memory for a test: the tests call the function with a
reading, so no ordinary run can be told a false one. A reserve held back from free memory: the figure is the peak of the
largest entry, and the compilers of four entries at once, sampled every five seconds over four runs, held at most
3,846 MB together where the rule allows for 6,012, so the headroom is already in it. Reading `/proc/meminfo` on Linux:
the runner is dedicated to the job, and the degree it has is the one it has always run at.

**Consequence.** On a machine short of memory the stage gets slower instead of losing a leg to the out-of-memory killer,
and the line that names the degree says that memory is why.

## 2026-12-23 — D97: a chart with three real axes is a package over the 3D drawing, turned through state, with no wire form

**Decided (Phase 3131).** `Fuaran.UI.Charts3D` draws data that has three real axes and nothing else: a response surface,
a cloud of points, and one flat slice of a grid of distances. It lowers through `Fuaran.UI.Drawing3D` (D69) to an ordinary
`Drawing`. There is no member of `ChartKind`, no wire member, no corpus fixture and nothing for another host to port: what
a document carries is the drawing.

**There is no 3D bar, pie or ribbon, and there will not be.** Depth there is decoration, and it makes a length or an angle
harder to read. The package's own description says so.

**What is drawn.**

1. **The value's axis points up.** Data `(x, y, value)` stands at world `(x, value, y)`, each axis scaled to its own side of
   the box. A slice is flat along the two axes it is not taken across, inside the box of all three.
2. **A colour that says a value is never shaded.** A surface is painted by the 2D charts' ramps and bins, with the same key,
   and its form is told by its cells' edges. A surface in one colour (`WithShading`) says no value by colour, and is shaded.
3. **Nothing is made up.** A missing reading is a hole, and so is a withheld one; the summary and the line under the plot
   count each apart, and a withheld number is nowhere in the document. A cell with one corner gone is not drawn, and a
   reading with no whole cell beside it is a dot.
4. **What is behind is painted first, exactly.** The 3D drawing sorts by mean depth, which puts a steep cell on the wrong side
   of its neighbour. A sheet over a grid has a right order from any eye, column by column and row by row from the furthest,
   and that is used. Points sort by depth.
5. **The walls stand behind the data** and are chosen for each view; ticks and words stand outside the box, upright, on the
   edges that bound the silhouette. An axis seen end on, whose ticks would fall on one place, says nothing for that view.
6. **Past a limit it is refused with its number**: 2,500 cells or 2,500 points. They hold the picture under the million
   characters a string render sends, and one step of a turn inside 50 ms. `Scene3D.cut` is new in the 3D drawing: what
   lowering a scene would leave out, which it had left out without a word.

**How it is turned.** A drawing is a value, so nothing redraws it when a state key moves. The view that shows it does:

```fsharp
let read key =
    match BindingResolver.resolveScalarFloat (sources ()) (Binding.State(key, None)) with
    | BindingResolver.Resolved v -> Some v
    | _ -> None

let view () =
    StateStore.useStateKeys (Set.ofList chart.StateKeys) |> ignore
    Render.renderStateReactive (sources ()) dispatch (chart.NodeFrom("yield", read))
```

- **The data follows the pointer**: a drag to the right brings the near side to the right, and one down tips the top toward
  the reader. An arrow key turns it as a drag that way does; Home and a double click put it back.
- **It stops 1.3 radians above and below the floor**, short of straight down, where a turn about the upright axis is a spin
  and one axis has no direction.
- **With no key there is one still picture**, no tab stop and nothing written. A page with no script has the same.
- **It is an `<svg>` at every size** (D89, clause 1: an authored drawing is not painted on a canvas). Measured in a browser on
  the largest grid and the largest cloud: 48 ms and 46 ms a step at the median, of which working out the picture is under
  3 ms. More than half of a step had been the markup check on the way in, which compared at every letter; it now compares
  only where a needle's first letter is.

**Rejected.** *A `ChartKind` for a surface*: three hosts would port a camera, a sort and a projection to draw what a drawing
already says. *Every cell to the 3D drawing's own sort*: see 4. *A canvas for this package alone*: it would reverse D89 for one
caller. *A colour for a missing cell*: a colour on the ramp's page is read as a value.

---

## 2026-12-23 — D96: a region map colours outlines its author gives, in coordinates already projected, and carries no geography of its own

**Decided (Phase 3131).** `ChartKind` gains `Choropleth` and `ChartSpec` one member, `regions`, omitted when empty: a
list of `{ key, outline, label?, labelAt? }`. Everything else is read from members the language had.
`chart-lowering/marks/map*` pins what every host draws, and the constants below are part of that contract.

1. **`xField` holds a region's key and `yFields` one value.** A region is one mark: its value's colour, its tooltip, its
   place in the reading order, and its row's fact. This is a chart kind and not the node kind `Map`, which is a list of
   markers about a centre at a zoom, for a tile map no host draws. The two share a word and no member.
2. **An outline is numbers, not a path language.** Each ring is `x, y, x, y`, at least three points, joined back to its
   first whether or not the author repeats it. **A point is inside where an odd number of the rings hold it**, so a ring
   within a ring is a hole, one within that an island, and one apart another part of the region. How a ring is wound says
   nothing. No two rings of a region cross.
3. **The language projects nothing.** Coordinates are in any one unit all the regions share, with **y running down**, as
   a drawing's does. An author with longitudes and latitudes projects them first. A projection is a claim about what may
   be distorted, and there is no default for that.
4. **The whole is fitted by one factor**, across and down alike, and centred. No shape is ever stretched.
5. **A value's colour is a heatmap's**: the same declared `scale` (Phase 2655), the same bins, the same column of colours beside
   the plot, by the same functions. An undeclared scale runs over the values drawn: a withheld value and a row that
   matches no region move neither end.
6. **Four looks that do not rest on colour.** A value has its bin's fill in a whole border, the lowest bin included. A
   region with no row, or whose row holds no value, has no fill and a broken border. A withheld one is hatched at 45
   degrees. The key names those of the last two that are in use. A hatched region keeps its true shape, since its shape
   says nothing of its value.
7. **A row that names no region** is drawn nowhere and counted: in the summary, below the plot, and in the diagnostics as
   `rows-unmatched`. It stays in the table.
8. **A name is written where `labelAt` says, and nowhere else**, and only where its words fit inside the region's box and
   clear of an earlier name; `dataLabels` adds the value on a second line where both fit. What is left out is counted in
   `suppressedDataLabels`. The ink reads at 4.5:1 or better on every step of both ramps.

**What is refused**, before emission (FUARAN218) and in the drawing, in the same words: no region; a region with no key
or no ring; two regions with one key; a ring of an odd count or under three points; a coordinate that is no finite
number; an outline with no area; more than 2,000 regions, 30,000 points between them or 500 rings in one; and two rows
for one region. A heatmap lets the first row win. A map refuses, as a box plot does (D95): a region has one fill, and
the choice between two values is the author's. The bounds keep the largest map inside what a drawing may be as text, so
that a reader without a script has it too. What a map does not read is refused by the code that refuses it elsewhere:
axes, windows, selections, facets, handles, annotations, stacking, series, intervals, a sort of its rows, a stated
legend.

**How it is drawn.**

- Coloured regions first, in the document's order, and those without a colour after, so that no neighbour's border hides
  the look that says why. Points shared by neighbours are rounded to the same place, so there is no gap between them.
- A border is a thirtieth of the shorter side of its region's box, never under 0.25 nor over 0.75, in the ink a ramp is
  written with. It is what tells two neighbours of one bin apart, in light and in dark.
- A surface fills a path by the way it winds, so the lowering turns each ring by how many others hold it. A point that
  falls on the one before it, once rounded, is left out.
- The lines of a hatch stand 6 apart along either axis, at the same places on the whole canvas, and part round a name.

**How it is read.** As the four kinds of D95: one tab stop, arrows walk the regions in the document's order, and a
pointer reads the region it is inside, or the nearest within 8 units. The hole of a region is not the region. A click
publishes the region's row.

**A path counts by its points.** A canvas was chosen by how many elements a drawing has (D89), and a coastline is one
element with thousands of points. Each path now counts one for every five of its points, and at least one, so a line of
over 25,000 points crosses too.

**The admission questions (`VOCABULARY.md`).** No tree composes it: a drawing can hold the outlines, but not the bins,
the key, the four looks, the table or the reader. It is a variant of a kind that exists, by the rule that a new chart
type is one. One member was minted, read by this kind alone.

**Rejected.** An SVG path string for an outline: a second language inside the first, with curves and relative commands a
validator would have to run. A registry of named geographies ("the counties of England"): the language would own borders
that are disputed, redrawn and licensed. A projection member: see 3. Drawing `NodeKind.Map`: its markers want a tile
service. A cartogram or a map of symbols: neither is asked for by a fill per region, and both are other layouts.

**Consequence.** Every codec host owes the kind and the member. A host that lowers charts owes the picture to the byte,
and one with a client the reader. The AG Charts adapter hands it on to nothing (D89). A host built before this refuses
the kind by name, as `WIRE_FORMAT.md` §11 says.

---

## 2026-12-23 — D95: a box plot, a range bar, a treemap and a flow diagram are drawn from columns that name what they hold, and a bar on a time axis stands inside its plot

**Decided (Phase 3130).** `ChartKind` gains `BoxPlot`, `RangeBar`, `Treemap` and `Sankey`. `ChartSpec` gains two
members, `outlierField` and `groupField`, and `ChartYScale` two scales, `Temporal` and `Instant`. Everything else is
read from members the language had. `chart-lowering/marks/` pins what every host draws, and the constants below are
part of that contract.

**What each reads**

| Kind | `xField` | `yFields`, by position | Its own member |
|---|---|---|---|
| `BoxPlot` | the group | lowest, first quartile, median, third quartile, highest | `outlierField`: one outlier a row |
| `RangeBar` | the lane | start, end | `yScale` `Temporal` or `Instant` for dates |
| `Treemap` | the tile | its value | `groupField`: one level of grouping |
| `Sankey` | the source | target, value | none |

1. **The language computes no quartile.** There are nine definitions of one in use. The rows state five numbers and a
   chart draws them. A group's box is on one row, and further rows of its name may hold outliers alone.
2. **A box is not a bar.** Its axis may be fitted or logarithmic. Without either it includes zero. Its outliers are
   points, never joined. Upright and horizontal, it is one picture turned.
3. **Rows of one `xField` share a lane** in a range bar, in the order they come, the later over the earlier. A span's
   axis is fitted to the spans: it has no zero to start from. Ends that are equal are a milestone, drawn as a diamond.
4. **A value axis holds dates only where the document says so**, as an x axis does (D91). The two new scales are a range
   bar's alone, and every other kind refuses them. A `valueFormat` is refused with them: dates have their own form.
5. **A treemap has one level of grouping and no tree.** Each group stands in a box of its own size, under its name where
   the box has room for one.
6. **Rows of one source and target are one flow**, their values summed. Order of rows is order of first appearance: the
   nodes' colours, and what decides between equals.
7. **A node whose flows in and out differ is drawn at the greater**, and the summary says so. It is not refused: an
   energy balance has losses.
8. **Zero and no value.** A tile or a flow of zero, and a row with no value, draws nothing, and the summary counts it. A
   box missing one of its five numbers and a span missing an end are counted the same way.

**What is refused**, in the drawing for any rows and before it (FUARAN218) for the rows a validator can see, in the same
words: too few or too many columns; two boxes for one group; five numbers out of order; a span that ends before it
starts, or whose end is no date on a time axis; a negative tile or flow; and **flows that run in a circle**. A circle is
named node by node. It is the one that starts at the first name by code unit and takes the first at each step, so it is
the same circle in any order of rows. More than 1,000 flows or 200 nodes are refused with the number; tiles, boxes and
spans are bounded by the row limit every chart has. A member a kind does not read is refused by the code that refuses it
elsewhere, handles, windows, selections, annotations, facets and a stated legend among them. Facets are refused for all
four: a panel would need a scale of its own.

**A withheld row has no place that tells its value**

- **Box.** The whole group is withheld: what is left of it would say something of what is not. Its slot is hatched.
- **Range bar.** Its lane is hatched from end to end, under the lane's other spans, so neither end is told.
- **Treemap.** It has no tile, since any size would be a value. A line below the plot, the summary and the count say so.
- **Sankey.** The whole flow has no ribbon, and the same three say so. A node it touches is not called unbalanced.
- **No total includes it**, and the total is then called the total shown. A host does not close the last gap: where a
  node's flow out equals its flow in, one withheld flow can be worked out from the others. Withholding a second is the
  publisher's duty (D38).

**How they are laid out.** Only sums, products and quotients, each in the order it is written, and stable sorts, so that
a host's number is every host's number. Coordinates are rounded once, as they are drawn.

- **Lanes** share the plot equally. A box takes the band a bar would. Fill opacity 0.35 for a box, 0.8 for a span; an
  outlier's radius is 3; a milestone is 12 across with an outline of ink. A span is at least 2 wide. A date axis keeps
  2.5% of its length free at each end, and its step is refined until it has two ticks. Names down the side that are
  closer than a line of text are written every second, third or so on, enough to stand clear; every lane is still
  drawn, and its card and the table still name it.
- **Tiles** are a squarified treemap. The largest first, equals in the rows' order. Strips are laid along the shorter
  side of what is left, along the left edge where the sides are equal, and a strip takes the next tile while its worst
  aspect is no worse for it. A strip's worst is `max(s²·a₁/S², S²/(s²·aₙ))` for a side `s`, a sum `S`, and its largest
  and smallest areas. The last strip and the last tile take what is left. Neighbours are drawn 2 apart, and a tile is
  never drawn under 1.
- **Flows.** A node stands one column after the furthest that flows into it, and one that nothing leaves stands in the
  last. One scale serves the drawing: the largest at which every column fits. A node is 14 wide. Nodes stand 12 apart,
  or less where a column's gaps would take over 40% of its height. Six passes go left to right and back. Each brings a
  node level with the mean of its neighbours' middles, weighted by value, sorts the column by middles, and moves apart
  what overlaps, down and then up. Ribbons leave and enter in the order of the middles of what they join. A ribbon's two
  control points stand half way across, at its two ends' heights. Its opacity is 0.35, and it is never thinner than 1.
- **Colour.** One for a chart of boxes or spans; a tile takes its group's and a ribbon its source's. A tile's words are
  black or white, whichever contrasts more with the fill, at 4.5:1 or better on every colour of the palette.
- **What does not fit is dropped, and counted.** A tile's name and value and a node's name are drawn whole or not at all;
  a treemap group's name is cut to its strip. `suppressedDataLabels` counts those left out.

**How they are read.** There is no axis to step along, so the picture is one tab stop: either pair of arrows walks the
marks in reading order, Home and End go to the ends, Enter does what a click does, and Escape puts the card away. A
pointer reads the smallest mark under it, or the nearest within 8 units. A ribbon is read along its curve. Every mark's
tooltip and card say the same lines. A fact is on the mark that shows its value, where one row is that mark. The table
has the document's own columns, and a withheld row keeps its names there.

**A bar on a time axis.** A bar is centred on its moment and half of the first and the last lay outside the plot, over
the value axis's labels. The axis now keeps half a slot free at each end: `min(1/4, 1/(2n))` of its length, for `n` bar
rows, on every `Temporal` and `Instant` axis a bar is drawn on. The ticks still mark the days they name. Widening the
domain was rejected, since a window's ends (D92) would then name days the data does not have.

**A refused chart keeps its table.** Every refusal for what the rows HOLD (a logarithm of zero, an instant that is none,
bins out of order, a negative share, a circle) offers the rows it has as the table and the file, withheld values still
withheld. Only a chart refused for the number of its rows or series has none: that limit is what keeps it from being
read.

**Rejected.** A record per box in a new member: five columns are how such data is stored. Computing quartiles: which of
nine? A `Gantt` kind: it is a range bar over dates, and dependencies between tasks are not in the rows. A tree of any
depth: no reader compares areas at four levels. A Sankey that turns a circle back on itself: the ribbon crosses all it
passes. An inferred time axis: D91 says why.

**Consequence.** Every codec host owes the kinds and members. A host that lowers charts owes the four layouts to the
byte, and one with a client the reader above. The AG Charts adapter hands none of the four on (D89). A host built before
this meets an enum token it does not know, which it refuses by name as `WIRE_FORMAT.md` §11 says.

---

## 2026-12-23 — D94: a reader drags a value on a chart, and what the drag writes is the value, never a pixel

**Decided (Phase 3129).** A drawing's handle (D70, Phase 3077) writes a place in its `viewBox`, so a threshold on a
chart could be moved only by a host that turned pixels into values itself. `ChartSpec` gains `handles`, omitted when
empty. Each holds ONE number or date under ONE state key, in the data's own terms, so a slider, a filter and a table on
that key hold the same value. A chart without the member lowers to the bytes it always did.
`chart-lowering/handles/` pins what every host draws.

1. **A handle says what it moves, and draws it.** Four moves: `ReferenceLine` (a value of the left axis),
   `ReferenceLineX` (a value of a numeric x axis), `EventMarker` (a day or an instant of a time axis) and `Point` (one
   plotted value: a bar's cap, a line's or a forecast's knot, a scatter's dot). The first three draw their own line, as
   an annotation of that name is drawn, with the handle's label. A line across the chart may be left at the top of its
   axis, which is often `max`, so its label goes below it where there is no room above; an author's own `ReferenceLine`
   keeps its label above or not at all. `min` and `max` are required.
2. **State holds a scalar of the axis's kind.** A number; `YYYY-MM-DD` on a `Temporal` axis; on an `Instant` axis
   `YYYY-MM-DDTHH:MM`, in UTC, with seconds only where they are not zero and with `Z` where the handle's own `at` states
   a zone. These are the texts a `Date` and a `DateTime` control write (D93), so they share a key.
3. **What state holds is drawn, wherever it came from.** A `Point`'s held value stands in for the row's before anything
   is computed: the mark, its tooltip and label, the readout, the summary, the table and the exported file agree. So do
   a server's drawing and its table, over seeded state. Of several rows with one x, the `Point` is the first in the
   data's own order, which is the row a click gives, and not the first the chart draws.
4. **No value is the resting place.** An unset key, a null, a text that names no value and a value of another kind all
   leave the handle where the author put it. A `Point` rests at its row's value.
5. **A value outside the ends is drawn at the nearer one**, and state keeps what it held until the handle is moved. A
   row whose own value is outside them rests drawn at that value, with its handle at the nearer end.
6. **The axis does not move under a drag.** It reaches the data at rest and both ends of every handle on it, from the
   first drawing on. Rows stay in the order their resting values put them in.
7. **A moved value has no interval and no fact.** Both were stated of the value the row had.
8. **One function turns a value into a place, and one turns a place into a value**, for each of the scales: linear,
   log10, symlog, day and instant. The lowering puts the scale on the drawing's handle (`xScale`, `yScale`: a kind, two
   places and the two values there), and everything that moves a handle reads that. A `DrawingHandle` may state one
   itself; its `x`, `y`, bounds and `step` are then in the scale's values.
9. **A step is counted from `min`.** Values are `min`, `min` plus one step and so on, up to the last that is not past
   `max`, written without the noise of floating point. `step` is in the axis's units: whole days on a `Temporal` axis,
   seconds on an `Instant` one. With none, a value is rounded to a power of ten, a whole day or a clock step that is not
   coarser than one unit of the drawing.
10. **Arrows move by the step.** Right and Up go to a greater value, with Shift ten steps and with Ctrl a tenth, which
    is never less than one step where there is a grid. With no `step` a press moves a hundredth of the scale's length, so
    on a logarithm each press looks the same. Home goes to the resting place. Escape during a drag puts back what state
    held before it.
11. **State is written at every move**, as a drawing's handle does, so what shares the key follows the pointer. D92's
    rule that a gesture writes when it ends is the window's: a window is a stretch being drawn, and this is a value.
12. **A handle is a slider to assistive technology**: its label names it, its ends and its value are in the data's terms,
    and its value in words is the axis's own. Drawings and charts share one control, over markup and over a canvas.
13. **A handle comes before what it lies on.** A press on one never starts a zoom, a selection or the crosshair;
    everywhere else on the plot they are as they were.
14. **What is not drawn has no handle.** Outside a zoomed window, on a muted series, on an x no row has, and on a row
    that is withheld or has no value, there is no handle and no tab stop. A value held for a window's other side or a
    muted series still counts, and nothing in the page says a withheld row was named.
15. **Refused** (FUARAN217): a `Point` on a stacked or normalized series, a series the chart does not have, a kind with
    no such axis, a facet grid, two handles on one key or on one value, a key empty, under `host.` or already
    the chart's window or selection, ends not in order, a step that is not above zero, and a logarithm's end at or below
    zero. The lowering draws the chart without a refused handle. FUARAN216 refuses a drawing's scale no value can be read
    back from.
16. **Static output says nothing of handles.** The marks are drawn. There is no slider, no tab stop and no state key.

**Rejected.** Naming an annotation by its position: inserting one would move another's handle. Pixels in state: another
chart, and the same chart at another width, would read another value. A record in state (`{value, series, x}`): no slider
and no filter reads it. A case each for a bar's cap and a line's knot: they are one plotted value, and a mixed chart has
both. Optional ends: the axis would follow the drag. A handle on a stack: moving one share moves all above it.

**Consequence.** Every codec host owes `handles`, `xScale` and `yScale`. A host that lowers charts owes the lines, the
axis and the scales. A host with a client that moves handles owes rulings 9 to 13. A host that draws static pages only
draws the chart at rest, or over the state it is given, and says which. An adapter with its own surface declines a chart
that declares any (D89).

---

## 2026-12-22 — D93: a parameter reads one member of its source's value, and a chart's window is the pair a range control keeps

**Decided (Phase 3255).** A `DateTimeRange` control keeps `{from, to}` under one key and a chart kept two scalars under
two keys made from its own (D92), so a control and a chart could not share one, and no filter could read either end of
the control's. `TransformParam` gains an optional `field`, and a chart's window and selection are the control's pair,
under the declared key itself. Rulings 8 and 9 of D92, and the first thing it rejected, are superseded.

1. **`field` names one member of the source's value.** `{"field":"from","from":{"$type":"State","key":"days"},
   "name":"since"}`. A list member is a list parameter. Omitted, a parameter is what it always was. `Transform` and
   `Expr` share the record, so they share the member. The corpus family `transform-params/` pins each sentence here.
2. **One name, not a path.** A dot is a letter of it. A pair is one level deep, and a path would need a grammar in five
   hosts for a shape nothing on the wire has.
3. **Unset is unset, and the wrong shape is loud.** No value, no such member, and a null in either place leave the
   parameter unbound, so its filter step is skipped. A value that is no object, and a member that is an object, are errors
   naming the parameter and the field. `Selection.field` errors where a row lacks its column, because a row's columns are
   declared; a pair with one end is an ordinary moment in a reader's day.
4. **The edge is the source's.** The dependency walk, the cycle check, the write gate and the wiring graph name the key,
   the filter or the node, never a member of it.
5. **A range control leaves out an end it has not got.** Filling one end used to write a `0` or an empty text for the
   other, and emptying one wrote the same, so a filter over the pair compared days with `""` and hid every row. The object
   now holds the ends a reader has given; an emptied control holds `{}`. Every reader of the pair gains by it, where a rule
   that `""` means unset would have to be known to each. A control's own closure hears what it heard.
6. **A chart's window is that pair, in one write.** `{from, to}` where the x axis holds days, times or categories, with
   `values`, the cells inside, on a category axis; `{min, max}` on a `Scatter` and a `Histogram`, with `yMin` and `yMax`
   where a selection bounds both axes. Flat, because `field` reaches one level. Clearing REMOVES the key. A chart reads
   its own axis's two ends and nothing else in the object; D92's ruling 10 says when they are no window.
7. **The ends are the data's own**, as D92 had it: the x column's cells, a histogram's first start and last end, never
   pixels or row numbers, both inside the window. Nothing reads the keys D92 made, and nothing falls back to them.
8. **Days agree at both ends, and times agree where they are written alike.** A `Date` control and a `Temporal` axis hold
   whole days, the last included. An `Instant` axis reads a time with no zone as UTC and a `DateTime` control writes one
   with none, so they share a key where the column writes its times that way. Where it writes `Z` or an offset they do
   not, and the guide says to keep a key for each: the control would show the chart's text as blank. Converting would put
   a reader's own zone into a value that says nothing of one.
9. **Each side shows what it can.** A control shows a value between its steps or past its bounds as it stands, shows blank
   for an end it cannot write, and never writes that end back. A chart that cannot place an end draws the whole axis.
   Neither throws, and neither rewrites the other's value unasked.
10. **The navigator joins rows in the chart's order.** It joined them along the axis, so over rows out of order it drew a
    line the chart above it did not.

**Rejected.** Scalars at derived keys (D92): a control cannot share them, and one gesture is five writes. A path in
`field`. A rule in each reader that an empty text is no date. A second value kind for a parameter, a range: every host's
algebra would have to learn it, and two steps say the same. Reading the derived keys for a while: nothing shipped wrote
them. A selection as a pair of pairs: `field` could not reach an end.

**Consequence.** `TransformParam` is a public record, so gaining a field is a breaking change of its constructor. Every
codec host owes `field` and the `transform-params/` family; every host with range controls owes ruling 5; a host with a
chart client owes rulings 6 to 10, certified by `chart-lowering/exploration/`.

---

## 2026-12-22 — D92: a reader steps through a chart, mutes its series, and zooms and selects along its x axis, and a zoom is state another chart can share

**Decided (Phase 3128).** A chart answered a hover with one mark's tooltip and nothing else. A browser host now gives
every chart with an x axis a rule at the nearest place that holds data, with each series' value there, and gives every
legend buttons. **D93 supersedes rulings 8 and 9 and the first rejection below: the window is one pair under the key
itself.** Two optional members let a reader zoom and select: `ChartSpec` gains `viewportStateKey`,
`brushStateKey` and `showNavigator`, omitted when absent. No drawing moves for any of it. Seventeen rulings follow;
`chart-lowering/exploration/` pins what every host reads, writes and draws.

1. **The lowering says where things are.** Beside a drawing it publishes a READOUT: the plot's box, a stop for each
   place along the x axis that holds a row, each series' value there and where it is drawn, the legend's entries, and
   the window. A client reads that. It never recovers a scale from drawn shapes, and never writes a second one.
2. **A stop is a place that has a row.** The rule goes to the nearest, so it never stands between two days and never
   names a value nobody measured. The card names the place, then each series in the legend's order with its colour. A
   value is written by the formatter its tooltip is written by, interval and size included. One that is missing says
   `no value`; a withheld one says `withheld`, and nothing about it is in the page.
3. **Bars, lines, areas, their mixes, histograms and scatters have a rule**, whatever they declare. A pie, a donut, a
   heatmap, a grid of panels and a horizontal bar have no one x axis across the plot: they keep each mark's own tooltip
   and the table.
4. **One tab stop a plot.** Left and Right step along the axis, Up and Down through the series, Home and End go to the
   ends, Enter is a click on the datum where the chart answers one, and Escape puts the rule away. A polite live region
   says each step in one sentence. `View as table` stays the whole of the data in words.
5. **A legend entry is a button.** A click mutes its series and a second click brings it back; Shift with the click, or
   with Enter or Space, shows that series alone, and again shows all. The last series shown cannot be muted. Where the
   names stand at the ends of the lines (`EndsWithSeries`) the buttons stand there; while one is muted its line has no
   end, so the names are in the legend. A pie's slices are parts of a whole and are not muted.
6. **A muted chart is lowered again, not hidden.** Its stacks, shares, totals and axis are those of the series shown,
   and the summary says how many those are. The muted series keeps its slot, its colour and its place in the legend,
   which draws it hollow, so no other series changes colour or moves aside. An axis all of whose series are muted keeps
   the scale it had. Muting is the reader's own, held in the page and never on the wire.
7. **No view gives a withheld value away.** A withheld row is read as no value for every series before anything is
   computed, so a stack, a share, a total or an axis cannot differ between any two sets of muted series by it. A test
   compares every one.
8. **A declared key is a prefix, and each end is a scalar.** (Superseded by D93.) A window's ends stood under a key
   each, made from the declared one. A `Transform` parameter is a scalar or a list; a pair under one key would be an
   error in it, and a filter whose parameter is unset is pruned. So `where day >= from and day <= to` cross-filters a
   sibling as the vocabulary stands, and shows everything once the selection is cleared. Clearing REMOVES the keys: a
   null is a value to compare with.
9. **A window is in the data's own terms**: numbers, instants as the x column writes them, or the first and last
   category; for a histogram the first bin's start and the last bin's end. Never pixels, which another chart does not
   share, and never row numbers, which the next refresh moves. Both ends are inside it, and a gesture's ends are always
   places that hold a row. On a category axis a list holds the names inside, for an `in` filter, since the order of an
   axis is not the order of its names. A selection on a scatter bounds both axes, with the least and greatest value
   selected. (D93 says where each of these is kept.)
10. **A window that names no place is no window.** An end that is absent, null, of another shape, reversed, or not on
    the axis, and a stretch that holds no row, draw the whole axis. One that reaches past the data is drawn as it
    stands, so two charts sharing a key line up over different spans.
11. **A zoom is lowered, never scaled.** The axis runs from one end of the window to the other with its own ticks, and
    text and strokes stay their size. Marks are cut at the plot's edges: a line runs on to its next point outside, and a
    bar's width is what of it is inside.
12. **The value axis stays where it was.** Two windows of one chart can then be compared by eye, a bar keeps its zero,
    and nothing moves up and down as a reader pans.
13. **A page scrolls over a chart.** The wheel zooms only with focus inside the chart or with Ctrl, Alt or Cmd held,
    which is the rule a manipulated drawing follows (D69). Otherwise the event is not cancelled and the page scrolls.
    Touch scrolls the page up and down; a tap or a sideways drag moves the rule, and a press held still, then dragged,
    draws a span.
14. **A drag along the plot selects where `brushStateKey` is declared, and zooms where it is not.** Where both are, the
    zoom is the wheel's, the `+`, `-` and `0` keys', the pinch's and the navigator's, and a drag with Alt. A drag with
    Shift pans. Shift with Left and Right grows a selection by a stop, Ctrl with them moves it, and Delete clears it. A
    press that does not move is still a click on the datum. While a chart is zoomed it shows `Reset zoom`, and while
    something is selected `Clear selection`.
15. **State is written when a gesture ends**, never for each movement of the pointer: a store's writes re-render the
    page. Charts naming one `viewportStateKey` share the window through state, and the rule through the page alone.
16. **The navigator is the whole axis, small, under the plot**, with the window on it between two sliders. It needs a
    key to move (FUARAN215). A window or a selection is refused on a chart with no x axis for it (FUARAN172,
    FUARAN207), and a key is refused empty, under `host.`, or doing both jobs (FUARAN215).
17. **A server draws the window and nothing else.** With a window in state before the first render, every host that
    lowers over one draws it, so a page does not jump when it wakes. The controls appear once the page is live: static
    output holds none, and is byte for byte what it was without the members. A host that draws static pages only draws
    the whole axis and says so.

**Rejected.** One payload `{from, to}` under the key itself: a filter cannot read it. Pixel positions turned back into
values: a second scale in every client, and ends at values no row holds. Fitting the value axis to the window: the
heights of two windows stop being comparable, and a bar's zero leaves the plot. Muting by hiding shapes: stacks keep the
gap and shares stop adding up. Writing the crosshair to state: a store write for each pixel. Muting on the wire: an
author who does not want a series leaves it out.

**Consequence.** A browser host that lowers charts owes the readout, the views and the steps, certified by
`chart-lowering/exploration/`. A static host owes the codec, and either the window or a sentence that it does not draw
one. A host with its own interactive surface declines it for a chart that declares any of the three members (D89).

---

## 2026-12-22 — D91: a value axis may be fitted or logarithmic, a time axis may hold the time of day, a line may curve and carry its name, and a chart may be a donut or a histogram

**Decided (Phase 3127).** A latency chart needs a logarithm, a share price an axis that does not start at zero, a
server's load the hour as well as the day, and a distribution bars as wide as its bins. None had a form on the wire.
`ChartSpec` gains `yScale`, `y2Scale`, `curve`, `markers`, `innerRadius`, `centreLabel` and `binEndField`; `ChartKind`
gains `Donut` and `Histogram`, `ChartXScale` gains `Instant` and `ChartLegendPosition` gains `EndsWithSeries`. Every
member is optional and no chart drawn before it moves for it. Thirteen rulings follow, and `chart-lowering/forms/` pins
them.

1. **A mark measured from zero keeps its zero.** `yScale` is `IncludeZero` (the axis every chart has, and what an absent
   member means), `FitData`, `Log10`, or `SymLog` with its `linearThreshold`; `y2Scale` is the right axis' own. A bar, an
   area and a histogram's bin are as long as their value, which is true only from zero, so any scale but `IncludeZero` is
   refused on an axis that carries one, naming the series (FUARAN212). A line and a scatter's points are read by their
   place, and take any. A stack and an axis of shares take none.
2. **A logarithm has no place for zero, and says so.** A value at or below zero on a `Log10` axis refuses the chart: on
   static rows before it is emitted (FUARAN212), and otherwise in place of the picture (`non-positive-on-log`), naming
   the first such value and counting the rest. It is never left out, which would read as missing, and never drawn at the
   foot of the plot, which would read as small. A reference line or a band there is refused too, and dropped if it is
   drawn. A withheld value is neither read nor counted.
3. **A logarithmic axis is ticked at its decades.** Values spanning less than a hundredfold are ticked at 1, 2 and 5 of
   each decade, wider ones at whole decades, or at every second or third where there are many. `SymLog` is linear within
   its threshold of zero and logarithmic beyond, continuous where the two meet, and ticks zero, the threshold and its
   decades. Each tick is written on its own to three figures: one step's precision fits no two of them.
4. **The logarithm is the contract's own.** Hosts' `log10` may differ in the last bit, and a value on a decade in one
   host and just short of it in another is a different picture. The decade is found by multiplying by ten, and the rest
   by a fixed series, in `+ - * /` alone, which IEEE 754 makes the same everywhere.
5. **A scale is said in words.** The title of a logarithmic axis ends in `(log scale)` or `(symmetric log scale)`, kept
   when the title is cut, and the summary says so of either axis, and says of a fitted one that it does not start at
   zero.
6. **Two axes share a zero only while both start from it.** D90's levelled zero holds for two linear axes from zero.
   Where either is scaled another way each keeps its own round ticks, the gridlines stay the left axis', and no line is
   drawn for a zero the two do not share.
7. **A tick is a whole number of steps.** The ticks of a linear axis were rounded to two places, so an axis of steps of
   0.002 drew every tick at one of two numbers. They are the step times a whole number now, as D90's levelled ones were.
   No pinned picture whose step is 0.01 or more moves.
8. **`Instant` is time to the millisecond, in UTC.** `Temporal` stays an axis of days and draws what it drew. `Instant`
   is declared, never inferred. A timestamp with an offset is converted, and one without is read as UTC, as is a bare
   date, which is its midnight. No host's date type, locale or time zone is asked. Ticks stand on whole clock steps, or
   on `Temporal`'s calendar from a day up. Times within a day are written in two rows, the time and, under the first of
   each day, the date, so no two midnights look alike; where they would run together every second or third tick is
   labelled, and none is cut or turned. The title says UTC. An event marker and a time band take an instant there. An x
   value that is no instant refuses the chart (`not-an-instant`).
9. **A curve never passes its points.** `curve` is the method a drawing's own curves have (`Linear`, `MonotoneCubic`,
   `Step`), for all of a chart's lines and area edges at once. The monotone cubic stays between the two values each piece
   joins. A missing or withheld value ends one curve and the next begins after it, and both edges of a stacked area, and
   of an interval's band, take the one method.
10. **A point with no neighbour is always marked.** A line through one point has no length, so a value between two gaps
    was held and not shown. It has a circle now on every line and area, whatever `markers` says; `markers` asks for one
    at every point. Four pinned pictures move for it.
11. **A name may stand at its line's end.** `EndsWithSeries` writes each series' name in its colour beside the last point
    it draws, a line apart from its neighbours, joined by a thin line where it had to move. With a right axis the names
    stand inside the plot, clear of that axis' numbers. It is for a chart of lines and areas alone (FUARAN172). Where the
    names do not all fit whole, all of them are in the legend instead, and `ChartLayoutDiagnostics` says so
    (`series-labels-unplaced`): a name is never cut there and never left out.
12. **A donut is a pie with a hole, and a histogram is given its bins.** A `Donut` is the pie's own slices, rules and
    words, closed along the hole. `innerRadius` is the hole's share of the radius, between 0 and 1 and neither
    (FUARAN214). `centreLabel` writes its words and the total in the hole; with a withheld slice the total would give that
    slice away, so the member is refused there, and `withheld` is drawn if it arrives. A `Histogram` reads each row as one
    bin, from `xField` up to `binEndField`, with one value column. It never bins raw rows: how a column is cut into bins
    is a choice about the data, and belongs in the query that makes them. Bins are in order, half open and do not
    overlap; the space between two of them stays empty. **Bins of unequal width are refused**: a bar's height would then
    say one thing and its area another. FUARAN213 names the first bin that is no bin, as the refused picture does.
13. **A refused chart says why, in the picture.** The words were in the drawing's description alone, so a reader who can
    see the chart saw an empty box. They are drawn now under its title, wrapped to the canvas in the text's own colour,
    for every refusal, a pie's among them, which until now had no words at all.

**Rejected.** An axis fitted to its data by default: a chart nobody asked to crop would exaggerate. Ranges typed into the
axes, which D90 rejected, for the same reason still. Clamping or dropping a zero under a logarithm. Base two, or a base
the author states: ticks no reader can place. Inferring `Instant` from the rows, which would redraw every date axis. A
time zone on the axis: hosts carry different zone tables. A curve for each series: no two lines on one chart want
different ones, and a stack must agree. Density for bins of unequal width: a second quantity on the axis, which the
author did not ask for and the table does not hold. Binning in the chart. Cutting a name at a line's end. A `Donut` as a
member of `Pie`: a host that did not know the member would draw a whole pie under a hole's total.

**Consequence.** Every host that lowers charts owes `chart-lowering/forms/`: each case is the chart, its picture, its
picture for a narrow column, its layout diagnostics and its data table. Eight pinned pictures move: four refusals gain
their words, and four charts a circle at a lone point. An AG Charts host is told of each form it does not draw by these
rules (D89).

---

## 2026-12-22 — D90: a chart may state its series one by one: the mark, the axis, the stack, the interval and the role of each

**Decided (Phase 3126).** `yFields` lists the columns a chart plots, all in one mark, on one axis, in one stack. A chart
of revenue bars with a margin line, of a plan beside an actual, or of a forecast that carries on from what happened, had
no form on the wire. `ChartSpec` gains `series`, a list of `ChartSeriesSpec` (`field`, `label`, `kind`, `axis`,
`stackGroup`, `interval`, `role`, `factField`), with `normalized`, `y2Title`, `y2Format` and `factField` beside it;
`DrawStyle` gains `strokeDash` and `factId`. Eleven rulings follow, and `chart-lowering/series/` pins them.

1. **`yFields` is the shorthand, and is unchanged.** A chart uses one list or the other (FUARAN208). `series` of plain
   fields draws the bytes `yFields` of the same fields draws. A field appears once: a mark's identity is its field and its
   category. `kind`, where a series omits it, is the chart's; `series` is read on a `Bar`, a `Line` and an `Area` alone
   (FUARAN172).
2. **Two axes share one zero and one set of gridlines.** `axis: Secondary` reads a series against the right edge, which
   has its own spine, ticks, unit and title. Each axis keeps its own round step, both take the larger count of steps above
   zero and the larger count below it, and the gridlines are the left axis'. At least one series stays on the left
   (FUARAN209). A reference line or a band addresses the left axis, as it always has: a chart has no way to say
   otherwise.
3. **What a colour says is also said in words.** A series on the right, a forecast and a comparison are named so in the
   legend, the tip, the summary and the data table: `Margin (right axis)`, `Users (forecast)`. A label the host has yet to
   translate is drawn in the legend where there is nothing to add to it; anywhere else its column names it. Where a
   legend entry is too long, its name is cut and those words are not. A `Top` or `Bottom` legend holding such words takes
   up to three rows before it falls back to the column, so a narrow chart with two axes keeps its plot.
4. **Paint order is the mark's, not the author's.** Areas, then bars, then lines, then intervals and annotations; within
   one kind, the stated order. The palette and the legend follow the stated order. On a chart of more than one mark, or of
   two axes, a data label that a line would strike through is left out, and so is a line's end label that would stand on a
   bar: each is still in the tip and the table.
5. **A stack is an axis and a group.** `stackGroup` names a stack of bars, or of areas; under the chart's own `stacked`,
   a bar or an area with no group is in one more. Each bar stack, and each bar outside one, is a slot of its category,
   and a stack is labelled with its own total. A line is never stacked.
6. **`normalized` draws shares of a total.** It reads the stacks of the left axis, which then runs from 0% to 100%. Every
   left-axis series is stacked, and none on the right is (FUARAN210); a line on the right axis is welcome beside them. A
   tip and a label give the share; the data table and the download keep the value. A stack of shares has no label at its
   end, which is always 100%, and an area's label stands in the middle of its band. An annotation outside 0 to 1 is
   refused, and is dropped if it is drawn.
7. **A share is drawn only where it is known.** A missing value adds nothing to its total, the rule every stack has. A
   withheld one makes the total unknown, so its category draws its placeholder and no share. A category whose total is
   zero draws nothing. A negative value has no share of anything: FUARAN210 on static rows, and a refusal in place of the
   picture (`negative-shares`) on rows that come later.
8. **A role is paint and a word, never a number.** `Forecast` dashes a line or an area's edge and thins a fill;
   `Comparison` thins every mark. A translucent bar has no outline: a mark that both fills and strokes under one opacity
   is the one a canvas cannot paint (D89). The dash and the two opacities are `ChartStyle`'s. On the wire a dash is a list
   of one to eight finite, positive lengths (FUARAN211), and any other list is a solid stroke.
9. **An interval belongs to a series.** Bars take error bars and lines and areas a band, on the series' own axis. A
   stacked series takes none (FUARAN208): its mark ends at a running sum and its interval would not. The chart's own
   `interval` stays, for the one series of a `yFields` chart.
10. **A mark can name the fact it was drawn from.** `factField` is the column that holds a row's identifier, a series'
    own before the chart's. Its text is `DrawStyle.factId`, written as `data-fuaran-fact` straight after
    `data-fuaran-mark` and escaped as that is. A bar, a scatter point, a pie slice and a heatmap cell have one; a line and
    an area are drawn from many rows and have none (FUARAN172), nor does a withheld row's placeholder. An identifier is
    not a plotted value, so the data table and the download leave it out. A canvas has no element to carry it: there, a
    click still finds the row.
11. **What the frame cannot hold is refused by name, and neutralised when it is drawn anyway.** A horizontal chart takes
    bars on the left axis alone (FUARAN207); any other mix is drawn upright. A facet grid takes a mix of marks and no
    right axis, since its panels share one value scale (FUARAN209); such a series is read against the left one.

**Rejected.** A `Combo` chart kind: the kind would name what the series already say, and a chart that gained a line would
change its kind. Parallel lists beside `yFields` (`kinds`, `axes`): their lengths can disagree. An independent zero for
the right axis: a series would appear to cross the other's zero where nothing happens. Gridlines for both axes: two sets
no reader can tell apart. Ranges typed into the axes: a cropped bar misstates its value. A `Target` role: a target is a
line, and reads as one. Shares computed by the author's query: the table would hold the shares and the values would be
lost. Refusing a mixed list whole on a horizontal chart: D39's rule is to draw the chart without the member.

**Consequence.** Every host that lowers charts owes `chart-lowering/series/`: each case's input is the chart as it is on
the wire with its rows, and beside it stand the drawing, D88's diagnostics (which now measure both axes' ticks and the
right margin) and the data table. A host that lowers some kinds lists the cases it does not lower, in a test that fails
when the list is stale. AG Charts declines all three members, by the rows added to D89's table.

## 2026-12-22 — D89: a chart of more than 5,000 marks is painted on one canvas in the browser, and an AG Charts host is handed only the charts AG draws in full

**Decided (Phase 3125).** A lowered chart is one SVG element a mark. Past a few thousand, building, laying out and
hovering over those elements costs a page more than the picture is worth, so the client renderers paint such a chart on
one `<canvas>` and answer the pointer from an index of their own. The drawing is the same `Drawing` subtree, so there is
no second lowering and nothing on the wire. Separately, the AG Charts adapter used to pass over whatever its library
could not draw; it now decides that first, as a value, and declines the chart by name. Ten rulings follow.

1. **Only a lowered chart, only in the client, strictly above the threshold.** `RenderPolicy.MarkSurface` is
   `CanvasAbove 5000` (`MarkSurfacePolicy.CanvasMarkThreshold`) by default, another number, or `SvgOnly`. A mark is an
   element the `<svg>` would create, chrome included; a group is not one. At the threshold and below, the markup is the
   markup it was, byte for byte. An authored `Drawing` is an `<svg>` at any size: a host may style or address its
   elements, and nothing lowered it. A server or string render never reads the member.
2. **The first render over a served page is the served `<svg>`.** The canvas takes over after the page has mounted.
3. **A canvas paints the drawing or does not try.** The scene is every leaf element in paint order with the attributes
   it draws with. A drawing with a translucent group, a translucent element that both fills and strokes, a path stroked
   by its group alone, or groups nested past the wire's depth limit is an `<svg>`; so is one whose elements a
   stylesheet has filtered, blended, clipped, masked, transformed or filled with a `url()`, and every chart on a page
   with no 2D context or no `ResizeObserver`. The whole chart falls back, never one element of it. No chart the
   lowering draws today is declined for its own shapes.
4. **Colours and fonts are the page's.** One hidden element for each distinct look is styled by the page and read back,
   so a token, `currentColor`, a host's own rule and a forced palette resolve as they do for the `<svg>`. They are read
   again when an ancestor's attributes, the head or a colour-scheme query changes, at most once a frame, and the
   surface is painted again only when one moved; also for a new size, a new pixel density and a font arriving.
5. **A canvas is the same thing to its reader.** It carries the `<svg>`'s role, name and `aria-details`, stands beside
   the same data table and is measured for the same two layouts. A click identifies the mark an `<svg>` click would and
   goes to the same decision (the host's handler, else the selection store). The text under the pointer is the mark's
   `<title>`, set as the canvas's own `title`: the browser's tooltip, as before, and never markup.
6. **The index is a uniform grid.** A cell is as wide and as tall as the mean element's box. The grid is then coarsened
   until it has at most 4 cells an element. An element is listed in each cell its box touches, up to 64; one that spans
   more (an axis, a gridline, a band) goes on a short list every query reads. So the index holds at most 64 entries an
   element, and a query on 11,000 scattered points tests a few dozen. A candidate is then tested exactly, fill and
   stroke, and the last painted one wins. The index is built on the first question, not on the first paint.
7. **A print is the canvas at four times the density**, within the 16,384-pixel side and 16-megapixel limits browsers
   hold a canvas to. Swapping in the `<svg>` was considered: a chart this size can be over the emitter's
   million-character ceiling, where the `<svg>` is a refusal. Print-only colour rules are not applied to it.
8. **A canvas makes a large chart cheap, not legible.** Ten thousand points hide each other on either surface. Reduce a
   long ordered series before it is drawn, in its own pipeline: `Lttb` keeps the rows that carry a line's shape,
   `EnvelopeBin` keeps each span's first, least, greatest and last row so no spike is lost. Use one past 10,000 rows,
   where the lowering refuses a series in any case. Neither is for a scatter, whose rows have no order to keep.
9. **AG Charts is asked for a chart only when it draws all of it.** The host states which package it has
   (`AgAdapterOptions.ChartCapability`, `Community` unless it says `Enterprise`; it is never detected).
   `AgChartPlan.project` answers with everything AG is told, or with every reason to decline, and a declined chart is
   the first-party lowering's:

   | What the chart declares | Community | Enterprise | Why |
   |---|---|---|---|
   | Line, Bar, Area, Pie, Scatter with none of the below | drawn | drawn | |
   | Heatmap | `enterprise-series` | drawn; `incomplete-heatmap` with no row or value field | an Enterprise series |
   | `interval` on a Bar or a Scatter | `enterprise-error-bars` | drawn | error bars are Enterprise's |
   | `interval` on another kind | `interval-band` | `interval-band` | AG has no shaded band |
   | `withheldField` | `withheld-field` | `withheld-field` | AG leaves a gap; a withheld value says so |
   | `pathField`, `facetField` | `path-field`, `facet-field` | the same | AG has neither |
   | `sizeField` | `size-field` | `size-field` | AG sizes by diameter between two bounds, not by area |
   | `xScale: Temporal`, `Instant` | `temporal-axis` | `temporal-axis` | AG reads `Date` values the rows do not hold |
   | `annotations` | `annotations` | `annotations` | a cross-line does not widen the axis to reach it |
   | `valueFormat`, `dataLabels: Ends` | `value-format`, `data-labels` | the same | formatted and placed by other rules |
   | `scale` | `declared-colour-scale` | the same | AG spreads its colours over the data's own extent |
   | `series` | `stated-series` | the same | drawn by this contract's own rules for axes, stacks and roles (D90) |
   | `normalized` | `normalized-stack` | the same | AG shares out a total holding a withheld value, or a negative one |
   | `factField` | `fact-field` | the same | AG paints a canvas, which has no element to carry it |
   | `yScale`, `y2Scale` other than `IncludeZero` | `value-scale` | the same | AG clamps or drops what a logarithm cannot place (D91) |
   | `curve`, `markers` | `curve-method`, `markers` | the same | AG bridges and marks by other rules |
   | `legendPosition: EndsWithSeries` | `ends-with-series` | the same | AG has no names at the lines' ends |
   | Donut, Histogram | `donut`, `histogram` | the same | AG bins raw rows itself, and totals a withheld slice |
   | `viewportStateKey`, `brushStateKey`, `showNavigator` | `viewport-state`, `brush-state`, `navigator` | the same | AG keeps its zoom to itself, in its own terms (D92) |
   | `handles` | `handles` | the same | AG has nothing a reader drags to a value (D94) |
   | a category on two rows of a Bar, Line or Area | `repeated-category` | the same | AG draws both at one place |
   | more derived series than a chart draws | `too-many-series` | the same | the lowering says so in its place |

10. **AG is handed values, not rows.** Each datum is plain cells, read by the lowering's own number reader, with the
    row beside them for a click to hand back. The adapter used to pass the rows themselves, whose columns AG cannot
    read, and a click listener under a name AG Charts 13 ignores.

**Rejected.** A canvas for every chart: a small chart loses its elements to a host's stylesheet, a test and a search,
for no gain. A WebGL surface: a dependency and a second text renderer, for a mark count the lowering already caps.
Reducing the rows silently inside the renderer: the reader would see fewer points than the document has, and the
document would not say so. Painting what a canvas can and drawing the rest in an `<svg>` above it: two surfaces to keep
in register, and paint order lost. Guessing AG's package from its exports: a host that loads both would change its
charts by import order.

**Consequence.** Every host that draws in a browser owes the same threshold, the same fallbacks and the same answers to
a click; the two client renderers here have them. A channel added to `ChartSpec` is a row of the table above before
an AG host may be handed it, and a test over the record's fields goes red until it is. The threshold is a count of
elements, not of rows: a stacked bar of three series passes it at a third of the categories.

## 2026-12-22 — D88: a chart's lowering reports what it had to give up to fit — `ChartLayoutDiagnostics`, one set of formulas and thresholds on every host

**Decided (Phase 3124).** A chart can be valid, lower without a fault and still not be readable: its labels turned on
end or cut short, its values left off, its legend run past the canvas, its plot squeezed between them, its marks piled
on each other. Nobody without a picture could tell. The lowering can, because it made each of those choices, so it
reports them: `Charts.tryLowerWithDiagnostics` gives the drawing and a `ChartLayoutDiagnostics` from one pass. The
`chart-lowering/diagnostics/` goldens pin the answer on every host that lowers charts. Seven rulings follow.

1. **The diagnostics observe.** They are read off the stage records the drawing is built from, by a closure the
   lowering hands back beside its drawing. No mark moves for them; `tryLower`, `tryLowerWithStyle` and `stage` keep
   their signatures and never call it; a test holds the drawing to the one lowered without them, byte for byte, over
   every chart the lowering suite holds.
2. **The metrics.** Counts are integers. The two ratios are rounded half up to four decimals (`floor(x * 10000 + 0.5) /
   10000`), and a band's two widths to the lowering's own two.

   | Metric | What it is |
   |---|---|
   | `xLabelRung`, `xLabelDegrees` | How the x labels are set: `horizontal` (0), `tilted` (the style's tilt, 30) or `vertical` (90); `none` when none is drawn (a pie, a chart with no rows). A horizontal bar's categories and a heatmap's columns never turn |
   | `xLabelStride` | The data's distinct x positions over the labels drawn, rounded up, never below 1: 1 on a category or numeric axis, more on a temporal axis whose calendar step spans several dates; 0 when no label is drawn |
   | `truncatedCategoryLabels` | Category labels drawn as something other than their text: the x labels of a band axis, a horizontal bar's categories, a heatmap's columns and rows |
   | `truncatedTickLabels` | The same for the value ticks and a temporal axis's date labels |
   | `truncatedLegendLabels` | The same for the legend's column. A pie names its categories nowhere else |
   | `suppressedDataLabels` | Data labels `dataLabels: "Ends"` declares, less those drawn. Declared are: a value per present bar, a total per stack with a present segment, the last value of each line or area whose last row is present, and a value per present heatmap cell |
   | `suppressedAnnotationLabels` | Labels on annotations that resolve to a place on the chart, less those drawn |
   | `legendPlacement`, `legendBandOverflowed` | Where the legend is drawn, and whether a declared top or bottom legend did not fit its band and fell back to the right-hand column |
   | `hiddenLegendEntries` | Column rows that end past the canvas: row `j` (from 0) where `plot top + rowPitch * j + swatchSize > height`. An author's `None` hides nothing |
   | `plotAreaFraction` | The plot rectangle's area over the canvas's. A facet grid's is its panels' plots added up |
   | `overplotRatio` | For a scatter: the canvas is divided into squares one point across (twice the style's point radius, 8 in the shipped style) from its origin, each mark is counted in the square its centre is in, and the ratio is `(marks - occupied squares) / marks`. Every series counts together; each facet panel is counted on its own canvas and the counts added. 0 on every other kind |

   A facet grid reports its worst panel's rung and stride, its panels' counts added up, and the whole chart's legend.
3. **A finding is a breached threshold.** It holds a stable code, the value measured and the threshold, and the list is
   always in this order. A chart with nothing to repair has none, which is what a repair loop stops on.

   | Code | Value | Breached when |
   |---|---|---|
   | `x-labels-vertical` | `xLabelDegrees` | above the style's tilt (30) |
   | `category-labels-truncated`, `tick-labels-truncated`, `legend-labels-truncated` | the count | above 0 |
   | `data-labels-suppressed`, `annotation-labels-suppressed` | the count | above 0 |
   | `legend-band-overflowed` | the width the entries pack to | above the width the band has |
   | `legend-entries-hidden` | the count | above 0 |
   | `plot-area-starved` | `plotAreaFraction` | below 0.2 |
   | `scatter-overplotted` | `overplotRatio` | above 0.25 |

4. **Why the thresholds are what they are.** Zero, wherever the document declared something the picture does not show in
   full: one missing value is already a chart that does not say what it was asked to. A tilt is not a finding, because
   a 30-degree label still reads; a label on end does not, for the reason the ladder tries it last. A temporal axis
   that labels every fifth day has chosen its calendar step, not failed, so the stride is reported and never found.
   **0.2 of the canvas** was measured: across the 119 charts of the lowering suite the plot runs from 0.24 to 0.60, so
   none of them is called starved, while the margins at their ceilings with a full legend column leave 0.17 and a
   nine-panel facet grid leaves 0.13, each panel's plot 30 units high. **A quarter of the marks** is where a cloud
   stops showing its count: points spread evenly at random over the shipped plot reach it at about 1,300, and a
   clustered table far sooner.
5. **The overplot ratio is a count, not a geometry.** Comparing every pair of marks is quadratic in a row count capped
   at 10,000. A square grid costs one step a mark, and two hosts cannot disagree about it. It is an approximation, on
   the low side: two marks that overlap across a square's edge are counted apart. A bubble larger than a point is
   counted at its centre alone.
6. **A refused chart has no layout.** It answers with its refusal: `too-many-series`, `too-many-points` or
   `too-many-facets`, with the magnitude observed and the limit.
7. **It is a lowering result, not wire and not validation.** No node carries it, no document member declares it, and its
   codes are not `FUARAN` codes: the tree is valid, and which of its charts read well depends on the style and canvas
   it is drawn under. The .NET types are sealed classes, not records, so a later mark can add a metric without
   breaking a consumer. The rung is a string for the same reason.

**What it does not measure.** A title, subtitle or axis title cut to its width, a chart whose rows are all missing and
a pie its values refuse are the validator's ground or the author's own text; a series with no legend because the author
asked for none is a choice.

**The roadmap's names, corrected by the code.** The phase was written against a ladder of 0, -35, -45, -90 and a thinned
stride. The shipped ladder is 0, 30 and 90 (Phase 879), and only a temporal axis thins; the metrics name
what is there. The legend's hidden entries were decided nowhere before this phase, as the overplot ratio was not.

**Rejected.** Reading the metrics back off the finished `Drawing`: a suppressed label leaves nothing to read, and a
truncated one is told from an authored ellipsis only by its source text. A closed union of findings: every new mark
would break every consumer. One score per chart: a caller repairs a cause, and a number names none.

**Consequence.** `Fuaran.UI.AiTools` references `Fuaran.UI.Charts` and answers `Tools.chartLegibility spec rows` with
the same diagnostics, with no renderer in its closure. A host that lowers charts owes the family (WIRE_FORMAT §3.6.46);
one that does not draw a case's kind names that case as not lowered, and its own suite fails when the list goes stale.

---

## 2026-12-20 — D87: a chart is lowered for the width it is read at — one compact layout, one 480-pixel threshold, both drawings from a server that cannot measure

**Decided (Phase 2777).** A chart lowered at the shipped 640 by 400 canvas and scaled into a 320-pixel phone column
renders its 13-unit tick labels at 6.5 pixels: unreadable, with no wire fault anywhere. The cure is a second set of
style values, not a scaled-down copy of the first, and the choice between them is the HOST's, made from the width it
reads at. The wire does not move (D8: a style is a lowering parameter). The normative values and markup are
WIRE_FORMAT §3.6.44. Six rulings follow.

1. **Two layouts, `Wide` and `Compact`, and `Wide` is the shipped style itself.** `ChartLayout.Wide` lowers under the
   installed style unchanged, so every top-level golden, in every host, is byte-identical: at the default width the
   wide drawing is the drawing of before, byte for byte. `ChartStyle.compactOf` derives the compact style from ANY
   style, keeping its palette, ink, opacities, ramps and mark geometry and replacing only layout: a 320 by 320
   canvas; margins 79 / 28 / 48 / 48; tick, subtitle, data-label and annotation text at 12; the title at 16 on two
   lines; three target ticks, each with its unit suffix (`CompactPerTick`); the legend above the plot; a pie radius of
   88. `ChartStyle.compact` is the default's, and the `chart-lowering/compact/` goldens pin it. The right margin is
   the default's 28, not a narrower one: a label centred on the last x tick needs half its width beyond the plot, and
   at 12 a temporal label ("04 Jan 26") ran off the canvas, where the svg clips it. A test measures every compact
   label's extent against the viewBox, over the goldens and over the server's compact drawings.
2. **One threshold, stated once.** `ChartLayout.compactBreakpoint` is 480 CSS pixels: a container narrower than it is
   compact, a wider one wide (`ChartLayout.ofWidth`). The client's measured choice and the reference stylesheet's
   container query (`@container fuaran-chart (width < 480px)`, in `fuaran-mechanics.css`) read the same number, and a
   test pins the stylesheet's spelling to the constant.
3. **The stated minimum: no chart text below 12 pixels from a 320-pixel column up.** The compact canvas is 320 units
   wide, so at a 320-pixel column one unit is one pixel and every compact size is at least 12. Above 480 the wide
   drawing shows, and its smallest designed size (12, the data labels) renders at 9 pixels or more there; 480 is
   where wide text becomes readable again, which is why it is the threshold rather than 320. The tests measure the
   minimum over the compact goldens and over the script-free server markup.
4. **The legend keeps the band-or-column rule, and a compact title wraps.** A compact chart's legend is asked for at
   the top; a row that does not fit falls back to the right-hand column, as every Top legend does (the operator ruled
   a multi-row band out on 2026-08-18, and a narrow column is no reason to reopen it). The title is the one text a
   narrow canvas cannot shorten without losing it, so `ChartStyle.TitleMaxLines` (1 in the shipped style, where
   nothing changes) lets a `Literal` title wrap at spaces into that many plot-wide lines, the last truncated by the
   ellipsis rule. A `Bound` or `I18n` title stays one line, since its text is unknown at lowering. The room for the
   further lines is reserved by the STYLE, never measured from the text — clause 3 of the text contract — and the
   data labels' band above the plot reads a present title as that many lines tall.
5. **A server draws both, wide first; a host that knows the width names one.** A server cannot measure the column,
   so by default it emits both drawings in a `fuaran-chart-layouts` container — `fuaran-chart-layout-wide` then
   `fuaran-chart-layout-compact` — and the reference stylesheet shows one by the container query. The wide drawing
   is the fallback: a browser without container queries, or a page without the sheet, shows wide. A host that does
   know the width (an e-mail, an embed) calls `renderWithChartLayout` and gets exactly that layout's drawing, the
   pre-phase markup when it names `Wide`. Both drawings carry `aria-details` naming the one data table, whose id
   still occurs once, so the `chartTable` accessibility rules hold. The doubled markup measured 1.63 to 1.87 times
   the single wide chart over the data-table suite's cases, and a test bounds it at twice. Past
   `VisPlan.ResponsiveChartCeiling` (32,768 characters of wide drawing) the wide drawing is emitted alone and the
   compact one is never lowered: a chart that large is not legible in a phone column in either layout, and doubling
   it would only cost.
6. **The client measures, and its first render is the server's.** The F# client draws both layouts on its first
   render (so a hydrated page matches the server's markup), then observes its container's width and re-lowers to the
   one layout that width chooses, again only when a resize crosses the threshold. A context that names a layout
   (`RenderContext.ChartLayout`) draws that one and measures nothing.

**The premise checked: no corpus golden pins server chart HTML.** `render-text.json` holds no chart entry;
`render-fidelity.json` names the Chart in prose only; the page-document vectors are wire JSON; the `chartTable`
rules of `a11y-contract.json` require the disclosure's id once and the drawing to name it, which two drawings
naming the one id satisfy. No `<svg` or `fuaran-drawing` HTML golden exists outside the lowering families. So no
golden forced a single-drawing default, and none moved.

**Rejected.** Scaling the wide drawing's text by the container (a CSS transform or `vw` units): the lowering's
measured fits are made at the canvas's own sizes, so text scaled after them overlaps or truncates where the fit said
it would not. A compact layout per chart kind: one set of values met every kind's goldens without overlap. A client
that draws only the measured layout from the first render: it would differ from the server's markup on hydration.

**Consequence.** `ChartStyle` gains `TitleMaxLines`, which is a new record field: breaking-class for a record, so it
rides the 0.124.0 minor. The other hosts adopt the layout with Phase 2805; the corpus records the adoption per host
(WIRE_FORMAT §11.0), and until then the hosts that read the top-level family enumerate past `compact/`.

---

## 2026-12-19 — D86: orientation and facets are the frame's members of the one `Chart` kind; a horizontal bar is the vertical bar's marks transposed, and a facet grid shares every scale

**Decided (Phase 2843).** D39 ruling 2 left the two LAYOUT members to a phase that owns the frame. This is that phase.
`ChartSpec.orientation` reuses the existing `Orientation` enum, omitted at its default `Vertical`; `ChartSpec.facetField`
names a column. Both are optional members of the one `Chart` kind, so every pre-2843 document and golden is
byte-unchanged. The normative rules are WIRE_FORMAT §3.6.43. Five rulings follow.

1. **Which kinds read which member.** `Horizontal` is read by `Bar` only: a ranked table of categories is the case
   that needs it, and a horizontal Line, Area or Scatter is a different reading of the axes, not a transposed frame.
   `facetField` is read by `Bar`, `Line`, `Area` and `Scatter`, every arm with a value axis and an x axis a grid can
   share. A `Pie` has no shared axis to keep, and a `Heatmap`'s grid is already its rows by its columns: a facet would
   be a third grid dimension. Both are refused by `FUARAN172` (D39's refusal, the channel named `a Horizontal
   orientation` or `facetField`) and NEUTRALISED by the lowering, as D39 ruling 3 neutralises a channel; two corpus
   vectors pin it.
2. **A horizontal bar is the vertical bar's marks, transposed — not a second marks stage.** The marks stage runs
   over a plot whose category axis runs down the canvas and whose value scale runs across it, and every shape is
   mirrored across the diagonal. The mirror swaps coordinates and computes none, so the grouped and stacked bars,
   the stack gaps, the 2654 error bars and their caps, and the 2809 gap rule and withheld placeholder are the
   vertical rules exactly, on every host, by construction. What does NOT transpose is the text: the category labels
   go down the left, sized by the vertical frame's value-label margin rule and never tilted, and the value tick
   labels go along the bottom. A `ReferenceLine` addresses the value axis, which now runs across: it is drawn by
   2654's x-line rule and keeps its own identity. `ReferenceLineX` is a Scatter's and stays refused (`FUARAN172`).
   An `EventMarker`, a `RangeBand` and a temporal axis have no place on a ranked category axis: `FUARAN207`
   (`ChartHorizontalUnsupported`) refuses each by name; the lowering drops the two annotations and draws a temporal
   Bar vertical. The data labels follow D82: beyond a positive end the room runs to whatever the frame draws right of
   the plot, as above a vertical cap it runs to the top band.
3. **A facet grid shares EVERY scale, and the cap refuses.** Each distinct facet value, in first-appearance order
   after any declared order, is one panel: the whole lowering on its cell's canvas, titled with the value, under
   the whole chart's value domain and, on a continuous x, its x domain and ticks. On a category axis every panel
   holds every category of the chart in the chart's order, and a panel missing one draws the gap a missing value
   draws (D38): an absent pair is a gap, never a shorter axis. One legend and one title serve the grid. The grid is
   the smallest square number of columns that holds the panels. The panel count is cost the row cap does not bound,
   so it has its own cap, `ChartLimits.MaxFacets` (12, a 4 × 3 grid, past which a panel on the default canvas is too
   small to read), and a chart past it is REFUSED with the Phase 790 refusal, never truncated: a dropped panel would
   be a silently missing subgroup.
4. **A facet whose rows are all withheld still draws.** Its panel draws its withheld placeholders (D38), because the
   panel's existence says the subgroup exists and only its values are withheld; dropping the panel would make the
   withheld subgroup indistinguishable from an absent one, which is the confusion D38 exists to prevent. The facet
   column is read as the text a category is read as, so any column type facets, and it is grounded by `FUARAN086`.
5. **Mark identity names the panel.** A faceted mark id is `<series>|<facet>|<category>` (an annotation's
   `annotation|<facet>|<case>|<n>`), and the x-key a row contributes is `<facet>|<key>`, so a click resolves the row
   of the panel it was drawn in, never the same category's row in another panel. The data table names each row's
   panel in a facet column after the x column.

**Kept, with the reason.** A reference line's label on a horizontal bar sits at the top of the plot beside the line,
2654's x-line rule, and so can sit over the first bar, as an x line's label can sit over a scatter point; moving it
would be a second label rule for one arm. The panels have no shared outer axis titles: each panel keeps its own,
which costs space on a small canvas and keeps each panel a complete chart.

**Rejected.** A `facetRows` / `facetColumns` pair (a trellis with two facet axes): no consumer asked for it, and one
column is the smallest correct change. Free scales per panel: the point of small multiples is that the panels are
comparable, and a free scale makes the eye compare tick labels instead of lengths. A second, horizontal marks stage:
two implementations of the same geometry in every host is the drift a transposition removes. Truncating to the cap.
Mapping facets onto AG Charts: AG draws one chart over the rows, so the AG path declares facets a gap and maps the
horizontal bar natively (`direction: "horizontal"`, on `Charts.horizontalApplies`, the lowering's own predicate).

## 2026-12-16 — D85: the reference look separates with Rules, and a document that names no separation keeps meaning Borders

**Ruled (2026-12-16, Phase 3205).** The shipped default separation moves from `Borders` to `Rules`: `FuaranReference`'s
`DefaultSeparation`, `Defaults.sectionAuto`, the `:root` `--fuaran-section-auto-*` / `--fuaran-aside-auto-rule-start`
values in `fuaran-reference-skin.css` (and so every host copy), and the TypeScript `defaultTheme.sectionAuto`. An
undeclared section draws a hairline above itself and no frame; an undeclared aside draws a hairline beside itself. No
reason for `Borders` was recorded; a page of framed boxes inside framed boxes was the visible cost.

**The decoder question.** `DesignLanguage`'s decoder reads an absent `defaultSeparation` as `Borders`
(`dfltField ... "defaultSeparation" SeparationStrategy.Borders`), and `Artefacts`' `fallbackGeomGrammar` does the same
for a resolved theme that carries no `spatial` member. Both are LEFT as they are. The encoder always writes the field,
so the default reads only a document written before the field existed, and every such document was authored, and
looked at, under `Borders`. Moving the decoder default would change what those documents mean without a word in
them; moving the shipped default changes only what a new design language starts from.

**Rejected.** (a) Moving the decoder default with the shipped one: it silently restyles every stored language that
predates the field, which is the opposite of what a default for an absent field is for. (b) Keeping `Borders` and
fixing only the selectors so an outlined section draws one frame: the undeclared section would still draw a box, which
is the frame this phase removes.

**Consequences.** A host that wants the old frame sets the six `--fuaran-section-auto-*` / `--fuaran-aside-auto-rule-start`
values `STABILITY.md` "0.121.0" lists, or chooses `Borders` in its design language. Mineral & Copper already
separated with `Rules` and is unchanged; the Carbon & Citron preset keeps `Borders` with a `Rules` mix on purpose.

---

## 2026-12-14 — D84: structured gate legs, public announcement decline, and the citable selected lane

**Ruled (2026-12-14, Phase 3191).** At the start of Phase 3191, `fuaran-build dispatch metrics` recorded `205` measured gate runs in `fuaran-dotnet` costing `5,394.6` machine minutes (`89.9` machine-hours), `94` re-gates, and `48` red runs — `47` attributed to `(unnamed)` (and `1` to `count`). Meanwhile `fuaran-build check` warned on `RM-LAND-ANNOUNCE-PUBLIC` because `fuaran-dotnet/gate-reads.json` did not opt out of public-origin landing announcements while `Fuaran-UI/roadmap` already routes announcements privately via `landing.announceChannel: "../../.."`, and `run.ps1` lacked `-Lane selected -Manifest <path>` backed by a citable selector.

1. **Decline public origin landing announcements in `gate-reads.json`.** Added `"landingAnnouncements": false` at the top level of `fuaran-dotnet/gate-reads.json` (and `"tools/select-tests.ps1"` under `"reads"`), with `GateReadsCensusTests.fs` asserting both `landingAnnouncements = false` and `tools/select-tests.ps1` coverage (extending the `run.ps1` invoked-script allowlist with `select-tests.ps1`). Public origin carries no session-named `refs/fuaran-landing/*` state; announcements flow only through `Fuaran-UI`'s private `landing.announceChannel`.
2. **Structured per-leg summaries and failure steps without double-counting (`run.ps1`).** Added `GATE-LEG <leg> passed=<N> failed=<M>` only for legs that do not already emit an `EXPECTO!` or `[tag] N passed, M failed.` tally (`format`, `build`, `Fuaran.UI.CSharp.Poc`, `Fuaran.UI.Program.Bench`, `fable-check`, `validate`, `validator-coverage`, `codes-check`, `content-js`, `DriftChecks`), while preserving `EXPECTO!` and `[tag]` lines unmodified for the `36` Expecto suites and `4` C#/VB console suites so `GateRecord.parseTailWith` sums zero double-counted tests. Added `== verify FAILED at: <leg>` on every red step (`tool-restore`, `format`, `build`, suite project path, or stage name) and `FUARAN_GATE_ARM=$Lane` before exit `0` so `dispatch metrics` names every failing leg and `Gates.Arm.ofOutput` confirms the lane executed. (Because `run.ps1` sits on the fold hard-deny floor, this update is delivered out-of-band via the `roadmap-engine#1403` operator-approved gate-script route; `LaneTests.fs` admits `[ValidateSet('pure', 'fast', 'full', ...)]` both before and after landing.)
3. **Suite- and stage-level `tools/select-tests.ps1` (`Gating.Selection.ofJson`, `declaredOnly: true`).** Omitted `[CmdletBinding()]` and parsed `$args` manually so `--out` never collides with PowerShell's `-OutVariable` common parameter. Supports `--base <sha> --head <sha>` and `--paths <file>` (`"base": ""`, `"head": "paths"`), `--declared <file>`, and `--out <manifest>`. Maps changed paths across the live repository using `test-suites.json` (`42` suites), `.fsproj`/`.csproj`/`.vbproj` `<ProjectReference>` reverse transitive closures, cross-project `<Compile|Content|EmbeddedResource|None Include>` links (e.g. `FableLaws.fsproj` linked `*Cases.fs`, shared CSS/JS content, test fixtures), Fable roots (`gate-reads.json` `builds`, `PackagePath="fable\"`, `FABLE_COMPILER`, `Scaffold.fs`), and documented doc/asset readers; keeps `validator-coverage`, `codes-check`, `content-js`, and `DriftChecks` always-on (`"always"`); and forces full on infrastructure/props/targets/solution/gate-file/IDL/`Types.fs`/`Generated.fs`/`Fuaran.fs` edits and structural edits to built project files (ignoring comments and `Compile`/`ProjectReference`/`InternalsVisibleTo` additions). In `-Lane selected`, `run.ps1` forwards `FUARAN_TEST_LANE=fast` to `fable-check.ps1` after assigning `$env:FUARAN_TEST_LANE = $Lane` so Phase 1619's content-addressed Fable compile cache remains active (`LaneTests` assertions preserved).
4. **Handoff policy (`gates.verify.repos[fuaran-dotnet]`).** Requires explicit `"fullLane"` (`-Lane full`, clearing `RM-GATE-FULL-LANE-IMPLIED`), `"selection"` with `declaredOnly: true`, `fullRequiredFor: ["version-release"]`, and `fullLaneOwed: "tier-close"`. Single-target `retry` is intentionally omitted until the engine supports per-project retry routing across `fuaran-dotnet`'s `42` test executables rather than a single assembly.

*Rejected for 3:* (a) Expecto test-list granularity inside each `.fsproj`: `4` C#/VB conformance/analyzer suites and `Fuaran.UI.CSharp.Poc`/`Program.Bench` do not take Expecto `--filter-test-list`, and per-suite process invocation already isolates modules (`1`–`40` of `42`); (b) keeping `Fuaran.UI.Tests` marked `"always"`: measured alone at `74.1s` (Release `--no-build`, `2,871` tests), which would dominate leaf commits in isolated packages (`ColourDesigner`, `Renderer.Server.Tests`); (c) `<ProjectReference>`-only traversal without cross-project `<Compile|Content>` links and doc rules: would miss `FableLaws.fsproj` (`*Cases.fs`), CSS changes affecting `ServerDriven.Tests`, and `decoder-parity`/`SANITIZATION.md`/`ERROR_CODES.md` readers.

**Historical replay across `30` first-parent commits (`44fd3074..aee5c34e`, verified against `Gating.Selection.ofJson` with zero missed red legs; overall mean suite reduction `45.9%`, unforced mean `81.0%`):**

| Commit | Mode | Suites | Reduction | Subject |
|---|---|---:|---:|---|
| `aee5c34e` | selected | 20/42 | 52.4% | Merge remote-tracking branch 'origin/main' into phase-3195 |
| `d31f881d` | selected | 1/42 | 97.6% | test(drawing3d): Phase 3195 - the label edge rule gives the same placements under Fable |
| `c3ecfdf8` | selected | 40/42 | 4.8% | feat(drawing3d): Phase 3195 - a 3D label that would cross the drawing's edge stays readable |
| `90060c15` | FORCED (`*.props`) | 42/42 | 0% | Merge remote-tracking branch 'origin/main' into phase-3194 |
| `5be7cad0` | selected | 10/42 | 76.2% | feat(charts): Phase 3194 - a chart with end labels writes the labels a reader looks for |
| `fe29c5c4` | selected | 1/42 | 97.6% | docs(samples): Fable does carry the entry project's symbols into referenced projects |
| `7f86c148` | FORCED (`gate-reads.json`) | 42/42 | 0% | ci(samples): build samples/mvu-children in CI; correct the record |
| `7bd48411` | selected | 0/42 | 100% | docs(stability): the 0.119.0 draft carries more than the sample |
| `2841480a` | selected | 0/42 | 100% | docs(stability): Phase 3177 - move the samples line into the 0.119.0 draft, starter on Fuaran.UI 0.118.0 |
| `7051554c` | FORCED (`*.props`) | 42/42 | 0% | Merge remote-tracking branch 'origin/main' into phase-3177 |
| `44066d98` | selected | 0/42 | 100% | docs(stability): Phase 3177 - record the starter and the two browser samples on the tree mount |
| `185a88c8` | FORCED (`*.props`) | 42/42 | 0% | Merge remote-tracking branch 'origin/main' into phase-3177 |
| `0c01f56e` | selected | 1/42 | 97.6% | feat(samples): Phase 3177 - the starter template and the two browser samples mount through Fuaran.UI.MVU |
| `4ef20f30` | selected | 1/42 | 97.6% | test(renderer-server): suppress negative FUARAN058 cycle fixtures and disambiguate fragment names in EmailProjectionTests |
| `db0ca904` | FORCED (`Build.fs`) | 42/42 | 0% | Merge phase-3162 into land-3179-3162-dotnet-r3 (dispatch land --batch, phase 3162) |
| `aecbe266` | FORCED (`proofs/**`) | 42/42 | 0% | Merge phase-3161 into land-3179-3162-dotnet-r3 (dispatch land --batch, phase 3161) |
| `b0b0ae08` | selected | 0/42 | 100% | feat(starter): Phase 3055 - the starter template moves to Fuaran.MVU 0.4.0 on Fuaran.UI 0.116.0 |
| `94b630f2` | FORCED (`*.props`) | 42/42 | 0% | feat(mvu): Phase 3175 - Fuaran.UI.MVU: a component's view is a tree |
| `d6dc0a66` | FORCED (`*.props`) | 42/42 | 0% | feat(deps): Phase 3054 - Fuaran.Core 0.47.1 and the browser samples on Fuaran.MVU 0.4.0 |
| `95cb68f5` | FORCED (`proofs/**`) | 42/42 | 0% | Merge phase-3160 into land-3158-3160 (dispatch land --batch, phase 3160) |
| `76b3e311` | FORCED (`proofs/**`) | 42/42 | 0% | Merge phase-3159 into land-3158-3160 (dispatch land --batch, phase 3159) |
| `490cff24` | FORCED (`*.props`) | 42/42 | 0% | Merge phase-3158 into land-3158-3160 (dispatch land --batch, phase 3158) |
| `5cae0ed1` | selected | 2/42 | 95.2% | Merge phase-3182 into land-3034-3182 (dispatch land --batch, phase 3182) |
| `dd36ac65` | FORCED (`*.fsproj (structural edit)`) | 42/42 | 0% | Merge phase-3034 into land-3034-3182 (dispatch land --batch, phase 3034) |
| `35e6f724` | FORCED (`docs/tools/**`) | 42/42 | 0% | Merge phase-3035 into land-3033-3035-r3 (dispatch land --batch, phase 3035) |
| `f61074b9` | selected | 40/42 | 4.8% | Merge phase-3033 into land-3033-3035-r3 (dispatch land --batch, phase 3033) |
| `3f5197d8` | selected | 2/42 | 95.2% | feat(colour-designer): Phase 3181 - add FontDesigner, SpatialDesigner, Accent, CodeSyntax, and 191-stem theme |
| `1c64d0f5` | selected | 1/42 | 97.6% | docs(stability): Phase 2385 - stage CssCoverageTests update and record removed CSS classes in STABILITY |
| `faa63bc2` | selected | 8/42 | 81% | feat(ui): Phase 2385 - reference stylesheet drops rules for uncommitted classes |
| `c0c16f6d` | selected | 9/42 | 78.6% | fuaran#2875: lay rows out legibly in reference stylesheet (baseline, table wrap, unified labels) |

*Consequence:* Selected-lane gating cuts suite execution across `17/30` unforced commits by `81.0%` (`45.9%` overall including forced full builds), while `fullLaneOwed: "tier-close"` guarantees a full-lane sweep at every tier boundary and `dispatch metrics` eliminates `(unnamed)` red legs across all stages and suites.

---

## 2026-12-14 — D83: the deterministic text metrics move into `Fuaran.UI`, and a 3D label stays inside its drawing

**Ruled (2026-12-14, Phase 3195).** `Fuaran.UI.Drawing3D` lowers a `Label3D` and an `Axes3D` caption to a
`Shape.Label` at its projected point plus the author's offset, and the drawing clips at its own edge, so a label near
the edge was cut and nobody was told. Measured through the .NET lowering at the opening views of three published
exhibits (viewBox `0 0 100 68`): `Ridge 4.10 m` start-anchored at x 92.216, 15.95 units wide at its 2.65 font, ending
at x 108.17; an `e₃` caption with its baseline at y -0.222, above the top edge; an `e₃` caption with its baseline at
y 2.332 under a 2.8 font, its line box reaching y -1.028. Keeping a label inside needs its width, and the projection
had no way to measure text.

1. **The measure is the chart lowering's table, moved, not copied.** The deterministic text metrics (Phase 879:
   five width classes in em, a left-to-right sum, `r2` once, a line height of `fontSize · factor`, deterministic
   truncation) move from `Fuaran.UI.Charts.TextMetrics` to `Fuaran.UI.TextMetrics` in the root package, unchanged
   in every rule and every value. `Fuaran.UI.Charts` and `Fuaran.UI.Drawing3D` both already reference `Fuaran.UI`,
   so each measures with the one table and neither package gains a reference. `Fuaran.UI.Drawing3D`'s closure stays
   `Fuaran.UI` and `FSharp.Core`; `Fuaran.UI`'s gains nothing (the module depends on `FSharp.Core` alone).
2. **The edge rule, one function for both primitives.** A label is measured only when the point it LABELS lies
   inside the view box and its text is `TextSource.Literal`. For a `Label3D` that is its projected position, before the offset; for an `Axes3D`
   caption it is the axis's projected tip, the caption at `1.12 · length` being where its text is authored to
   sit. Its font size is the style's, defaulting to 4.0 drawing units as the lowering already does. Its box is
   the measured width placed by its anchor (start, middle, end; no anchor is start, as in SVG) and one line of `fontSize · 1.2` above the
   baseline, the baseline being the bottom edge (the convention D82's fits measure by). Then, horizontally: a box
   crossing the left or right edge flips its anchor to the other side of the point (start and end exchange) and
   mirrors the horizontal offset; if the flipped box still crosses, or the anchor is middle, the label keeps its
   anchor and is pulled inside by the least distance, and a box wider than the drawing is aligned to the edge
   nearer its point. Vertically: a box crossing the top is pulled down so its top is the top edge, else one
   crossing the bottom is pulled up so its baseline is the bottom edge. A label clear of every edge, a label whose
   point is outside the drawing (it labels a point the view does not show) and a non-literal text (bound or
   translated, whose text the projection cannot know) lower to exactly the bytes they lowered to before.

*Rejected for 1:* a `Fuaran.UI.Charts` reference from `Fuaran.UI.Drawing3D`. It is a smaller diff, but it adds
`Fuaran.UI.Charts`, `Fuaran.UI.Renderer.Core` and `Fable.Core` to a package whose description and whose closure
test say it depends on `Fuaran.UI` and `FSharp.Core` alone, and it makes a 3D projection depend on the chart lowering
for one table. *Rejected for 1:* a measure the host supplies (a function on the scene or an argument to `project`).
It keeps the closure, but the rule would be off unless every host remembered to pass the chart's table, which is
the fault this phase exists to remove, and a function-valued scene field ends the scene's structural equality.
*Rejected for 1:* a second table, or a cruder bound inside the projection (every glyph at the widest class): a
second copy is what the shard forbids, and a bound wide enough to be safe flips a label that fits. *Rejected for 2:*
the caption's own point as the point it labels. The first `e₃` caption above is past the top edge while its axis
is drawn inside, so the view would show an axis and cut its name. *Rejected for 2:* an opt-out on the label's
style. No caller is known to want a label cut by the edge, and a label that must sit exactly where its author put
it can be placed clear of the edge; `Style3D` is unchanged.

**Consequence.** `Fuaran.UI` gains the public module `Fuaran.UI.TextMetrics`; `Fuaran.UI.Charts` loses
`Fuaran.UI.Charts.TextMetrics` (a caller writes `TextMetrics.width` with `Fuaran.UI` open, or
`Fuaran.UI.TextMetrics.width`), which is breaking for a direct caller and rides the open 0.119.0 slot, already
breaking-class. The chart lowering's bytes do not move: the code that measures is the same code. In
`Fuaran.UI.Drawing3D` the lowered position, and for a flipped label the `TextAnchor`, of a literal label at the
drawing's edge changes; no signature changes, no wire vocabulary is added, and no other host lowers a `Label3D`.
The rule is stateless, so at a fixed camera a label is always placed the same way; a camera that moves a label
across the edge moves it across the flip once. The Fable stage's law 23 lowers the edge, corner, outside and exhibit
scenes the .NET suite pins and holds both pipelines to the same placements.

---

## 2026-12-14 — D82: a data label's rooms — the band above the plot, one side for the end labels, one width for the grouped caps

**Ruled (2026-12-14, Phase 3194).** Phase 881's posture stands: under `dataLabels: "Ends"` a label fits the room the
picture already has or it is suppressed, and no label moves a margin. Three of the rooms it measured were wrong, and
each dropped exactly the label a reader looks for. Measured on the six-month, three-series rows of the published
chart atlas through the reference lowering before the change: a stacked bar drew 5 of 6 totals (the 389 total caps 7
px under the top of a 0 to 400 axis, with 0.27 px of room against the 14.4 a line needs); a line drew 2 of 3 ends
(192 on 0 to 200 had 3.6 px); a line and a stacked area on a temporal axis drew 0 of 3 (the last date IS the plot's
right edge, so the width budget was zero); a grouped bar drew 9 of 18 caps, every two-digit value and no three-digit
one. Three rules, every host, the same bytes:

1. **The top band.** The height above a positive bar cap and above a series-end label runs to the CEILING: the
   lowest bottom edge of what the frame draws above the plot — the title's baseline, the subtitle's, the top legend
   row's bottom (`max(swatch bottom, label baseline)`), the display-unit slot's baseline — capped at the plot's top
   edge, plus `DataLabelPadding`. A text's bottom edge is its baseline, the convention every fit in the lowering
   already measures a label by. With nothing drawn above the plot the ceiling is the canvas top plus the padding;
   where the band is full it is the plot's top edge, and the result is today's. The room below a negative cap is
   unchanged.
2. **The end label's side.** The end labels the vertical gates admit (separation, then the height to the ceiling)
   are measured, and the widest decides once per chart: where it fits right of the last point, every end label goes
   right, as before; where it does not, every end label is written to the LEFT, end-anchored `DataLabelEndOffsetX`
   before the point on the same baseline, its width budget running to the plot's left edge. One side per chart
   keeps the labels in one column, so the separation rule applies unchanged.
3. **One width decision for grouped caps.** A grouped bar's cap labels pass the width test together, on the widest
   label text of the chart against the slot pitch, or none is drawn. The height test stays per label. A stacked
   bar's totals keep their own pitch, the band.

**And a data label never overlaps an annotation label.** Every admitted annotation label carries its box (its drawn
x and baseline, its measured width — the whole width budget for a non-`Literal` arm, whose text is not known — and
one line above the baseline), and a data label whose box, grown by `DataLabelPadding`, meets one is suppressed. The
annotation labels are the authored words and are drawn last; the data label is the one that yields. Rule 1 is what
makes this reachable: an event marker's label sits just inside the plot's top, where a label admitted by the band
can now reach.

*Rejected for rule 1:* extending the value axis (a domain with headroom for the label). It rescales every labelled
chart — every bar, gridline and tick moves when labels are switched on — which breaks the posture that `Off` and
`Ends` share one geometry, and it buys room the picture already has above the plot. *Rejected for rule 2:* a side
per label, which splits the end labels into two columns that the separation rule cannot compare. *Rejected for rule
3:* the per-label test, which is what drew the small values and hid the large ones.

**Consequence.** `Fuaran.UI.Charts` changes behaviour with no signature change, in the open 0.119.0 slot. No
existing `chart-lowering` golden moves (none of the 24 `"Ends"` inputs has a peak near its maximum, a temporal axis,
a grouped label over its pitch, or an annotation); nine new vectors pin each rule on both sides of its boundary and
the annotation rule, and `fuaran-ts`, `fuaran-py` and `fuaran-rs` reproduce them. A top legend does not fill the band
(it ends 20 px above the plot), so under one a cap label is admitted unless its cap is within about 1.4 px of the
plot's top: `bar-labels-top-band-full` pins that side. `CHART-LOWERING-TEXT-CONTRACT.md` and `WIRE_FORMAT.md` §3.6.42
state the rules.

---

## 2026-12-14 — D81: Form and container interaction extensions — `TextFormat.Password`, bounded `Box.keyBindings`, `ScrollArea.followEnd`, and `FormFieldKind.Slider`

**Ruled (2026-12-14, Phase 3180).** Real interactive forms and workspace containers hit four capability bounds that previously pushed authors out of pure `Node` trees into raw DOM listeners or `Custom` controls: password secrets lacking redaction/masking hooks, keyboard shortcuts on focusable containers, streaming/log auto-scroll regions, and continuous bounded numeric sliders with units:

1. **`TextFormat.Password` (`G4`).** Extend closed `TextFormat` with `Password` (wire token `"password"`). All five renderers project `<input type="password" autocomplete="off" spellcheck="false">` (`FieldRules.textInputType`), while `AdaptiveCard` projects `"style": "password"` and omits plaintext initial `"value"` (server-driven validation logs/action envelopes already redact field payloads). Existing `Text` fields without `Format = Password` emit byte-identically.
2. **Bounded container key actions via `BoxSpec.keyBindings` (`G6`).** Add closed enum `BoxKey` (`ArrowUp | ArrowDown | ArrowLeft | ArrowRight | Enter | Escape | Home | End`), record `KeyBinding<'Msg>` (`{ Action: Action<'Msg>; Key: BoxKey }`), and omit-at-`[]` field `KeyBindings: KeyBinding<'Msg> list` on `BoxSpec`. Duplicate keys within a `Box` are refused at both wire decode (`WRONG_TYPE` at `$.kind.keyBindings[i].key`) and `PreEmitValidate` (`FUARAN204`). When non-empty, all five renderers emit `tabindex="0"` and `data-fuaran-key-bindings="<comma-joined keys>"` (empty `KeyBindings` emits zero new attributes), interactive client renderers route `keydown` through default-deny `CanDispatch` (suppressing non-`Escape` keys originating in `INPUT`/`TEXTAREA`/`SELECT`/`contentEditable`), and `ServerDriven.Validation` admits `"keydown"` strictly against declared keys.
3. **Declarative tail-follow scroll via `ScrollAreaSpec.followEnd` (`G7`).** Add omit-at-`false` boolean `FollowEnd: bool` on `ScrollAreaSpec` (rendered as `data-fuaran-follow-end="true"` on all hosts when `true`, omitted when `false`). Interactive browser renderers (Fable React + TS `Layout.tsx`) track scroll pinning (`scrollHeight - scrollTop - clientHeight <= 24`), snapping `scrollTop = scrollHeight` on mount/updates until the user scrolls up and re-arming when returning within the bottom threshold — without introducing any wrapper DOM element (`RichTier.Behavioural`).
4. **Single-thumb bounded continuous/stepped slider via `FormFieldKind.Slider` (`G8`).** Add `Slider` carrying required finite `min < max`, optional finite `step > 0` (`onChange`, `unit`, `value` optional), enforced at wire decode (`WRONG_TYPE`) and `PreEmitValidate` (`FUARAN205` Error; out-of-range static value literal `FUARAN206` Warning). Renderers emit `<input type="range" class="fuaran-field-slider">` with clamped value, `min`, `max`, optional `step`, `aria-valuemin`/`aria-valuemax`/`aria-valuenow`, plus `aria-valuetext="<val> <unit>"` and `data-fuaran-slider-unit="<unit>"` when `unit` is non-blank. Integrates with `Operability` (`Slot.Number`), `QueryBinding` (`Numeric`), `SubmitPayload`, and `ServerDriven.FormValidation` (`min <= n <= max`).

*Rejected:* (a) arbitrary keyboard event strings (`string -> Action`) on `Box`, which violates FGP 3 boundedness and re-opens untyped DOM event leakage; (b) mutable client scroll commands/refs in wire ops for `FollowEnd`, which conflates declarative scroll intent with ephemeral viewport measurements; (c) overloading `RangedNumber` with a display hint flag for sliders, which muddles ARIA `spinbutton` vs `slider` semantics and `unit` formatting across hosts.

**Consequence.** Breaking `0.116.0` widening in the already-open draft slot on `TextFormat`, `FormFieldKind`, `BoxSpec` (`KeyBindings`), and `ScrollAreaSpec` (`FollowEnd`) across IDL, `schema.json`, F* proofs, `defect-vocabulary.json` (`FUARAN204`–`FUARAN206`), CSS fingerprint (`fv1:a1bf6735327dd490`, `.fuaran-field-slider`), C#/VB veneers (`BoxKey`, `KeyBinding`, `ScrollAreaOptions.FollowEnd`, `FormField.Slider`, `Filter.Slider`), and all four sibling hosts. Pure defaults preserve byte-identical output for existing documents.

---

## 2026-12-13 — D80: Sandboxed inline-document `Embed.srcDoc` and container-scoped `Box.themeScope`

**Ruled (2026-12-13, Phase 3179).** Authoring isolated HTML/email preview frames and side-by-side themed subtrees previously forced hosts out of pure `Node` trees into raw `Html.iframe` escapes (risking weakened sandboxes) or full custom-element wrappers:

1. **Inline-document `Embed` via `EmbedSpec.src` XOR `EmbedSpec.srcDoc`.** Make `EmbedSpec.src` (`Binding<string> option`, optional) and `EmbedSpec.srcDoc` (`string option`, optional static inline HTML string) mutually exclusive at the wire and pre-emit boundaries (`Embed` carrying both refuses with `WRONG_TYPE` at `$.kind.srcDoc`; carrying neither refuses with `MISSING_FIELD` at `$.kind.src`; pre-emit twin `FUARAN200`). `Embed.srcDoc` is capped under `WIRE_FORMAT §21.1` `MaxStringLength` (`1 048 576` Unicode code points, `LIMIT_EXCEEDED`). Pre-emit validation additionally refuses any non-empty `Permissions` on inline documents (`FUARAN201`) and any `<script` block, inline `on*=` handler attribute, or tag-interior `javascript:`/`vbscript:` executable URL (`FUARAN202`). All five hosts render inline-document `Embed` unconditionally as `<iframe sandbox="" ... srcdoc="...">` — omitting `src` and `allow`, never granting `allow-scripts` or `allow-same-origin` — and apply defence-in-depth `sanitizeMarkdownHtml`/`sanitizeEmbedSrcDoc` stripping prior to emission. Existing `src`-bearing corpus vectors emit identically byte-for-byte.
2. **Container-scoped CSS custom properties via `BoxSpec.themeScope`.** Add optional `themeScope: Map<string, string> option` on `BoxSpec` (omitted on wire when `None`), mapped to `Record<string, string>` / `dict[str, str]` / `BTreeMap<String, String>` / `map[string]Value` across hosts. Every entry key MUST satisfy the closed custom-property name grammar `^--fuaran-[a-z0-9-]+$` (`EmissionGrammar.isFuaranCustomPropertyName`) and every value MUST be non-blank and satisfy `EmissionGrammar.isSafeStyleContentValue` (rejecting `;`, `{`, `}`, `\`, `<`, `>`, `/*`, C0/DEL, unbalanced brackets, and `url(` / `expression(` / `image-set(` / `src(` / `cross-fade(`) — refused at decode (`WRONG_TYPE` at `$.kind.themeScope.<key>`) and pre-emit (`FUARAN203`). Renderers emit valid overrides in sorted canonical key order on the `Box` container element itself (outer landmark element when `Heading` is present, combining with layout declarations into a single `style` or CSP collector slot under strict CSP) so descendants inherit without leaking to ancestors or siblings.

*Rejected:* (a) introducing a new `NodeKind` (`HtmlFrame` / `ThemeScopeBox`), which fragments the `Embed`/`Box` abstractions and violates Charter §1.2; (b) admitting `allow-scripts` or `allow-same-origin` on `srcdoc` frames, which allows script execution or same-origin sandbox removal; (c) allowing arbitrary CSS property names or unsanitized CSS strings in `themeScope`, which re-opens the exfiltration channel closed by `EmissionGrammar`.

**Consequence.** Breaking `0.116.0` signature change on `EmbedSpec` (`Src` becomes `Binding<string> option`, `SrcDoc: string option` added) and `BoxSpec` (`ThemeScope: Map<string, string> option` added) in `idl.json`, `schema.json`, `Generated.fs`, and all five host packages; pure F#/TS constructors (`Fuaran.embedHtml`, `Fuaran.withThemeScope`, TS `smartCtors.embedHtml` / `withThemeScope`, Python `embed_html` / `with_theme_scope`) keep existing positional `embed` / container builders backward-compatible while closing `G1`/`G2`/`G3`.

---

## 2026-12-13 — D79: Single-source `Node.Style` visual styling — retiring 11 per-spec fields and 3 variant enums with `WIRE_FORMAT §16` lenient lowering

**Ruled (2026-12-13, Phase 3160).** Having `ToneVariant`, `Emphasis`, `StyleWeight`, `StyleRole` (`Style.Role`), and `Appearance` (`Style.Appearance`, D77) both on `Node.Style` (`SemanticStyle`) AND duplicated across individual `NodeKind` spec records split visual styling across two wire paths and four vocabularies (`BadgeVariant`, `ButtonVariant`, `HeadingVariant`, and `ToneVariant`/`StyleRole`):

1. **Retire 11 per-spec visual fields and 3 closed enums onto `Node.Style`.** Remove `CalloutSpec.Tone`, `ToastSpec.Tone`, `ProgressSpec.Tone`, `FactSpec.{Tone, Emphasis}`, `IconSpec.Tone`, `MetricSpec.{Tone, Weight, Emphasis}`, `LabelValueRowSpec.Emphasis`, `ButtonSpec.Variant`, `BadgeSpec.Variant`, and `HeadingSpec.Variant`, together with the `BadgeVariant`, `ButtonVariant`, and `HeadingVariant` enums from the IDL (`idl.json`), `schema.json`, `Fuaran.UI.Generated`, and all four sibling hosts in §11 lockstep. Behavioural spec fields remain untouched (`TabsSpec.Orientation`, `SelectSpec.Multiple`, `ProgressSpec.Indeterminate`, `CalloutSpec.Dismissable`, `ModalSpec.Modality`, `ImageSpec.Variant`, `MediaSpec.Kind`, `ChartSpec.Kind`, `DateTime` `variant`, etc.).
2. **Preserve ergonomic constructors directly on `Node.Style`.** Core F#, C#, VB, TS, and Python authoring helpers retain ergonomic call sites by writing directly to `Node.Style`: `Fuaran.primaryButton` / `CSharp.Fuaran.PrimaryButton` (`Tone = Brand, Appearance = Solid`), `secondaryButton` (`Appearance = Outline`), `tertiaryButton` (`Tone = Brand, Appearance = Plain`), and `destructiveButton` (`Tone = Critical, Appearance = Solid`). `UpdateProp` rejects the retired spec field names strictly (`FieldNotFound`) across `Ops.Apply` and `wire-format-fixtures/apply/`, while `PatchStyle` (`StyleDelta`) updates `Node.Style` uniformly.
3. **`WIRE_FORMAT §16` lenient lowering of legacy per-spec fields and enums.** Under `lenient` decode mode across all five hosts (strict mode and `SchemaGen` refuse retired fields cleanly), absent or default `Node.Style` axes absorb legacy per-spec fields while any explicit non-default `Node.Style` axis always wins:
   - `Badge.variant`: `Neutral`/`Default` → `Style.Tone = Subdued`, `Brand` → `Brand`, `Success` → `Success`, `Warning` → `Warning`, `Critical`/`Danger` → `Critical`, `Info` → `Info` (unknown strings refused `UNKNOWN_DU_CASE` at `$.kind.variant`);
   - `Button.variant`: `Primary` → `Tone=Brand, Appearance=Solid`; `Secondary` → `Tone=Default, Appearance=Outline`; `Tertiary` → `Tone=Brand, Appearance=Plain`; `Destructive`/`Danger` → `Tone=Critical, Appearance=Solid` (per-axis precedence: explicit non-default `Style.Tone` and/or `Style.Appearance` kept independently; unknown strings refused `UNKNOWN_DU_CASE` at `$.kind.variant`);
   - `Heading.variant`: `Standard`/`Default` → `Style.Role = None`, `Eyebrow` → `Eyebrow`, `Caption` → `Caption`, `Lead` → `Lede` (unknown strings refused `UNKNOWN_DU_CASE` at `$.kind.variant`);
   - `Callout.tone`, `Toast.tone`, `Progress.tone`, `Icon.tone`, `Fact.tone`, `Metric.tone`: lowered via canonical/lenient `ToneVariant` parsing into `Style.Tone` when `Default`;
   - `Metric.weight`: lowered via canonical `StyleWeight` parsing into `Style.Weight` when `Standard`;
   - `Metric.emphasis`: lowered via canonical/lenient `Emphasis` parsing into `Style.Emphasis` when `Normal`;
   - `Fact.emphasis`, `LabelValueRow.emphasis`: boolean `true` or lenient `"Loud"`/`"Strong"`/`"Bold"` lowers to `Style.Emphasis = Loud`, `false`/`"Normal"` to `Normal`, `"Quiet"`/`"Subtle"`/`"Muted"` to `Quiet` when `Style.Emphasis = Normal` (other JSON types refused `WRONG_TYPE` at `$.kind.emphasis`).
4. **Five-host single-source `Node.Style` rendering.** All five renderers (`.NET` `ElementPlan`/`Css`/`Renderer.Server`, TypeScript client + SSR, Python, Go, Rust) resolve variant, tone, role, emphasis, and weight classes for `Badge`, `Button`, `Heading`, `Callout`, `Toast`, `Progress`, `Icon`, `Metric`, `Fact`, and `LabelValueRow` exclusively from `Node.Style` (e.g. `Badge`: `Default|Subdued` → `.fuaran-badge-neutral`, `Brand|Success|Warning|Critical|Info` → `.fuaran-badge-{tone}`; `Button`: `(Solid, Critical)` → `.fuaran-button-destructive`, `(Solid, _)` → `.fuaran-button-primary`, `(Plain, _)` → `.fuaran-button-tertiary`, `(Auto|Subtle|Outline, _)` → `.fuaran-button-secondary`; `Heading`: `StyleRole.{Eyebrow|Caption|Lede}` → `.fuaran-heading-{eyebrow|caption|lead}`; `Fact`/`LabelValueRow`: `Emphasis.Loud` → `.fuaran-{fact|label-value-row}-emphasis`).

*Rejected:* (a) introducing `HeadingSpec.Role` or keeping `BadgeVariant` separately from `ToneVariant`, which perpetuates the pre-D79 vocabulary fork between `BadgeVariant.Neutral` and `ToneVariant.Subdued` and splits AI emission between node `style` and kind specs; (b) coercing explicit non-default `Node.Style` properties behind legacy spec fields, which violates top-level style precedence; (c) allowing `UpdateProp` to mutate retired spec fields instead of `PatchStyle`.

**Consequence.** Breaking vocabulary cut in `0.116.0`: `idl.json`, `schema.json`, `Generated.fs`, `generated.ts`, `generated.py`, `idl_gen.go`, and `generated.rs` drop all 11 visual fields and 3 enums; corpus fixtures migrate to canonical `Node.style` with shared `lenient-3160-*` and `reject-3160-*` vectors; C#/VB/TS/Python constructors preserve ergonomic button helpers writing onto `Node.Style`; and all five hosts align under identical CSS and SSR parity output.

---

## 2026-12-13 — D78: Orthogonal landmark `BoxRole`, leaf `NodeKind.Divider`, single-`<main>` validation (`FUARAN199`), and `WIRE_FORMAT §16` legacy lowering

**Ruled (2026-12-13, Phase 3159).** `BoxSpec` and `ElementPlan.box` had a short-circuit defect in which `BoxRole.Card` and `BoxRole.Dashboard` ignored `BoxSpec.Layout` and `BoxRole.Separator` overloaded a child-bearing container as a leaf `<hr>`:

1. **Orthogonal landmark `BoxRole` (`Group | Section | Main | Navigation | Aside | Header | Footer`).** `BoxRole` replaces `{Dashboard, Card, Group, Separator}` with the seven HTML landmark roles `{Group (<div>, default, omitted on wire), Section (<section>), Main (<main>), Navigation (<nav>), Aside (<aside>), Header (<header>), Footer (<footer>)}`. Every `BoxRole` emits its corresponding semantic landmark element and `.fuaran-box-{group|section|main|navigation|aside|header|footer}` class, AND unconditionally honours every `BoxSpec.Layout` (`Auto | Flex | Grid | Masonry`). `Fuaran.card` remains as a builder constructing `Box(Role = Section)` with `SurfaceRole.Region` and `Appearance.Outline`; `Fuaran.dashboard` constructs `Box(Role = Section, Layout = Auto)` with `Accessibility.Role = Some AriaRole.Region` (never `AriaRole.Main`); and `Fuaran.section` constructs `Box(Role = Section, Layout = Auto)` leaving `Style` at `Auto`.
2. **Leaf `NodeKind.Divider of DividerSpec`.** Separators move out of `Box` into a dedicated leaf kind in the `Display` family (`{ Label: TextSource option; Orientation: Orientation }`, with `orientation` omitted on the wire at `Orientation.Horizontal`), constructed via `Fuaran.divider` and `Fuaran.dividerSpec` and rendered as `<hr class="fuaran-divider fuaran-divider-horizontal">` (or horizontal/vertical/labelled `role="separator"` elements with `.fuaran-divider*`). `"Divider"` leaves `AuthoringDialect.conveniences` now that it is an IDL kind.
3. **Single-`<main>` document constraint (`FUARAN199`).** All five `PreEmitValidate` implementations enforce that no host mount scope contains more than one statically non-hidden `BoxRole.Main`, and no statically non-hidden `BoxRole.Main` appears inside another statically non-hidden `BoxRole.Main` (Error `FUARAN199`, where static hiding follows ancestor/node `Visible = Static (Some false)` or `Accessibility.Hidden = Static (Some true)` and `Mount` isolates its guest scope).
4. **`WIRE_FORMAT §16` lenient lowering of legacy `BoxRole` strings.** Under `lenient` decode mode across all five hosts (strict mode refuses legacy strings cleanly as unknown `BoxRole` cases), a `"Box"` node carrying `"role": "Dashboard"` decodes to `Role = Section, Layout = Auto` (never `Main`); `"role": "Card"` decodes to `Role = Section` and supplies `Surface = Region, Appearance = Outline` when those style axes are unset (`None` or `Auto`); and childless `"role": "Separator"` (absent or empty `children`) lowers directly to `NodeKind.Divider` (`Label = heading`, `Orientation = Vertical` when `layout` is `Flex` `Vertical`, otherwise `Horizontal`), while non-empty `children` on `"Separator"` is refused with `WRONG_TYPE`.

*Rejected:* (a) encoding visual card chrome (`Region` + `Outline`) inside `BoxRole` instead of Stage 3's orthogonal `SurfaceRole` + `Appearance` axes (D77), which prevented cards from being sections, headers, navigation panels, or grids; (b) lowering legacy `"Dashboard"` to `BoxRole.Main` in lenient mode, which would trigger `FUARAN199` on legacy multi-panel documents; (c) retaining `BoxRole.Separator` as a special-case childless container validator rule instead of a structural `Display` leaf kind.

**Consequence.** Breaking vocabulary cut in `0.116.0`: `BoxRole` removes `Dashboard`, `Card`, `Separator` and adds `Section`, `Main`, `Navigation`, `Aside`, `Header`, `Footer`; `Box.role` becomes omit-at-default (`Group`); `NodeKind` gains `Divider of DividerSpec`; `Box` conveniences map onto landmark + surface/appearance compositions; and `Fuaran.UI` + all four sibling hosts regenerate IDL/wire layers, validators (`FUARAN199`), lenient decoders, CSS rules (`.fuaran-box-*`, `.fuaran-divider*`), and conformance fixtures in §11 lockstep.

---

## 2026-12-13 — D77: `Appearance` and `SurfaceRole` widen `SemanticStyle` and `TreeOp.PatchStyle` as orthogonal wire axes, answering inline link-style buttons without a variant case

**Ruled (2026-12-13, Phase 3158).** Every node's `SemanticStyle` gains two orthogonal wire axes — `appearance: Appearance` (`Auto | Plain | Subtle | Outline | Solid`, default `Auto`) and `surface: SurfaceRole` (`Auto | Canvas | Region | Sunken | Chrome | Overlay`, default `Auto`) — and `TreeOp.PatchStyle` (`StyleDelta`) gains both optional fields alongside them. Both fields follow `WIRE_FORMAT.md` §3.1 and §3.6 on identical terms to `role`, `voice`, and `direction`: absent on a `SemanticStyle` wire object decodes to `Auto` and is omitted by canonical encoders at `Auto`, so every document that leaves them at `Auto` keeps byte-for-byte wire identity; inside a `StyleDelta`, an absent member means leave untouched, while setting `"appearance":"Auto"` or `"surface":"Auto"` in `PatchStyle` explicitly resets the slot (normalised to absent `style` on `Node` when the whole record reaches `Defaults.style`). `Node.withAppearance` and `Node.withSurface` expose both slots in the core builder APIs.

**HTML class emission and inline link-style actions (`fuaran#2876` clause 1).** All five renderers append `.fuaran-appearance-{plain|subtle|outline|solid}` and `.fuaran-surface-{canvas|region|sunken|chrome|overlay}` onto the node wrapper class list ONLY when non-`Auto` (ordered before `.fuaran-dir-*`, keeping `dir` last), preserving byte-identical class strings for default-styled nodes. The reference stylesheet styles both axes using existing `--fuaran-*` theme tokens with fallback values (leaving the 150-variable `:root` bijection untouched until a later `:root` widening phase) and styles `Button` + `Appearance.Plain` + `StyleWeight.Compact` as an inline underlined action button while retaining `<button>` element semantics, click dispatch, `disabled`, and ARIA attributes (`fuaran#2876` clause 1).

*Rejected:* (a) encoding visual prominence or surface elevation via new `ToneVariant` cases (`Primary`, `Muted`, `Surface`), which conflates semantic intent (what a tone means) with paint treatment and container ground; (b) adding a dedicated `ButtonVariant.Link` case to `ButtonVariant`, which duplicates inline action intent onto one kind instead of making `Appearance.Plain` work uniformly across controls and awaits full per-spec duplicate retirement cleanly; (c) adding new `--fuaran-*` variables inside `:root` before the typed `Theme` bijection widens.

**Consequence.** Breaking record widening on the untagged `0.116.0` line: code constructing `SemanticStyle` or `StyleDelta` via full record literals or positional constructors gains two required fields (`Appearance` and `Surface`), and `TreeOpDiff`'s whole-record `UpdateStyle` threshold moves from all 6 fields to all 8 fields; `{ Defaults.style with ... }`, `{ StyleDelta.empty with ... }`, and `Node.with*` remain unaffected, and pre-existing documents render and round-trip byte-identically. Pinned across `idl.json`, `schema.json`, `wires/`/`ops/`/`reject/` corpus fixtures, `Fuaran.UI.Idl.Tests`, `CssCoverageTests`, and all five host conformance suites.

## 2026-12-12 — D76: the server-driven transports serve a connection the host supplies, and a refusal is told to the client

**Ruled (2026-12-12, Phase 3119).** Each server-driven transport has a hosted entry beside its session-taking ones:
`mapFuaranLiveHosted` (SSE+POST) over `LiveAppConfig`, and `mapFuaranLiveWebSocketHosted` over `LiveWsConfig`. Each
takes the same configuration record and a `LiveHostConnectionFactory`, which is handed a `LiveConnectionRequest` —
the resolved principal, the connection's key, its outbound channel, the sequence the client reported and the
connection's lifetime token — and answers, possibly asynchronously, with a `LiveHostConnection`: a `Handle` that
receives each inbound event and answers `LiveAdmission.Accepted` or `Refused`, and a `Reattach` that a reconnect
inside the grace calls with the client's last-applied sequence. A factory that never answers ends with its request,
through the same awaiter `AsyncSessionFactory.start` uses (`Driver.startUnlessAborted`, now its one body).

There is **one body per transport.** `mapFuaranLive`, `mapFuaranLiveAsync`, `mapFuaranLiveWebSocket` and
`mapFuaranLiveWebSocketAsync` are the hosted body with the built-in `LiveConnection` as the supplied handler
(`LiveHostConnection.ofLiveConnection`), so the tab parse, the principal-bound token check, the inbound byte cap, the
guarded parse and the re-attach rules are each written once per transport and run before any host code. The queue
swap a re-attach needs is reached through one route: `RelayChannel.Reattach` gains an overload over a
`LiveHostConnection`, and the `LiveConnection` overload is that overload. The host's `Reattach` must call the
`attach` it is given exactly once, under its own serialisation, before it catches the client up; one that never
calls it is refused with an exception rather than leaving the new stream unattached.

**How a host's refusal reaches the client.** A `Handle` answering `Refused` — the host's queue is full — is told to
the client in the transport's own terms, and the connection is kept:

- on **SSE+POST**, the event's POST is answered **429 Too Many Requests** instead of 204; the stream stays open and
  the connection registered. The shipped browser shim clears its pending state on any answer, so it needs no change;
- on the **WebSocket**, the server closes the socket with status **1013** (Try Again Later). The connection is held
  for its reconnect grace exactly as after any socket end, so the client's ordinary reconnect with `?lastSeq=`
  re-attaches to it and is caught up by the host's `Reattach`.

A built-in `LiveConnection` always answers `Accepted`, so the session-taking entries' behaviour is unchanged.

**A host-registered seam is created**, and recorded as one in the escape-hatch inventory: what a hosted connection
does with an event that passed every check is host code, and none of the driver's guarantees (the declared update,
the effect gate, G1 validation) are in force on it.

*Rejected:* a field on `LiveAppConfig` / `LiveWsConfig` for the host factory — a record gaining a field is a breaking
change, and the session factory the records already carry is the built-in case of the same seam, not a sibling of it;
a second copy of each transport's handler for the hosted case, which would duplicate every admission check this
ruling exists to keep in one place; a new wire frame or effect to carry a refusal, when each transport already has a
standard signal (an HTTP status, a close code) that a client can act on and the shim already tolerates; and a
`RelayChannel` copy or a public queue swap, either of which would give a host a second route to the swap that the
registry's re-attach serialises.

**Consequence.** Additive: `LiveAdmission`, `LiveConnectionRequest`, `LiveHostConnection`,
`LiveHostConnectionFactory`, the `LiveHostConnection` module, the `RelayChannel.Reattach` overload and the two hosted
map functions join the surface on the 0.115.0 slot; no configuration record gains a field and no wire byte moves.
`HostConnectionTests.fs` in each transport's test project drives the hosted entry through the shipped endpoints, and
`TransportParityTests.fs` holds the two hosted entries to the same posture.

## 2026-12-12 — D75: the server-driven tier's event resolver is public, and `Driver.step` is folded over it

**Ruled (2026-12-12, Phase 3118).** `Fuaran.UI.ServerDriven.Driver.resolveEvent services tree ev` is public. It
returns the event's rejection (`RejectReason`) or an `EventResolution` — the messages to fold through `update`, in
order, and the client effects the action carries — for a host that runs its own update loop. It takes no model and
no update function and calls neither the view nor the diff. It is not a second resolver: the private
`Driver.resolveWith` is the one body that turns an event into messages — G1 validation, a confirm answer's
continuation gated on its own, interpretation, and the record of the invocation or the rejection — and both
`resolveEvent` and `step` are that body. `step` passes its fold-view-diff as the work to run before the invocation
is recorded, so a throwing `update` is still recorded as `Failed` on that path; `resolveEvent` passes none, so a
throw in the host's own `update` after it returns is the host's to record. The interpretation of an already-gated
action list (`Driver.resolveActions`) is likewise one body, shared with the form-flush path's
`applyResolvedActionsWithSubmitBody`.

A declarative filter chip's parameter write, and an admitted action's `SetState`, append the source re-resolution's
message after the step's own. It used to be computed after those messages folded; it is now computed before, which
no caller can observe: `update` is pure in the model, and neither the host's sources nor the typed check over the
tree read it.

**No escape hatch is created or widened.** The function returns what the G1 gate already admitted, and only that: a
rejected event yields its reason and nothing to fold, every admitted action has been put to `CanDispatch`, and the
interpreter stays private. A host that folds the messages sees exactly what `step` would have folded.

**The layered paths stay over `step`, and none of them moves onto `resolveEvent`.** Each resolves something other
than one event's action: `FormBuffer.step` folds a submit's buffered field commits, read from the payload and each
gated on its own, beside `OnSubmit` with its harvested body (it already shares the interpretation through
`applyResolvedActionsWithSubmitBody`); `FormValidation.stepWithValidation` answers a failed submit with field-error
patches, a view-side output; `Navigation.stepWithRouting` swaps the session's tree for a route's, which is no
message; and `LiveConnection` feeds a message an awaited effect yielded, which arrives from no inbound event. The
package README names them as what a host using the resolver takes on.

*Rejected:* making `interpret` public — it is reached only for an already-gated action and records nothing, so a
host calling it would bypass the gate and the record; and a public copy of `step`'s first half beside `step`, which
would be the second resolver this ruling exists to prevent.

**Consequence.** Additive: `Driver.EventResolution` and `Driver.resolveEvent` join the surface on the 0.115.0 slot;
nothing changes for an existing caller of `step`. `EventResolverTests.fs` holds the function to `step`: the same
rejection, the same record, and, over a table of events, messages that folded by hand give the model `step` gives.

## 2026-12-11 — D74: this repository's emitter is the one writer of the demanded effect-projection corpus

**Ruled (2026-12-11), closing the question D72 item 2 left open.** `demanded-effect-projection.json` exists twice:
the canonical file in the program repository's `conformance/`, and this repository's copy under
`src/Fuaran.UI.Program.Server.Tests/conformance/`, declared in `copies.json` with a byte check. The file has one
writer, and it is the emitter here (`src/Fuaran.UI.Program.Server.Tests/emit-demanded-conformance.fsx`). Its
`generator` member names that emitter in both files, and the two are byte-identical whenever both sit at the same
document version. The program repository's copy carries the emitter's bytes again (its `DECISIONS.md` D102).

*Rejected:* the program repository as the writer. Two of the vectors are harvests of a UI program, which only the
server UI adapter can produce, so a file kept by hand there could only ever be checked against this emitter's
output.

**Consequence.** A document-version move lands in the program repository first. It edits its copy by hand to the
bytes this emitter will write and leaves `generator` unchanged; the raise here re-emits, and the byte check then
compares the two files whole. A difference at that point is a defect in whichever side departed from the encoder's
bytes, and is fixed there. No source, test, vector or package content moves in this repository.

## 2026-12-11 — D73: the UI event step takes the dispatch, and its checked forms keep the event's pending questions under an event breach

**Decided (Phase 3116).** `Fuaran.UI.Program.Server` reaches the three checked session entry points Program 0.19.0
and 0.20.0 offer (`ServerSession.dispatchChecked`, `Durable.stepViaChecked`, `DurableControls.stepViaChecked`).
Three rulings.

1. **One body, over the dispatch.** The UI event step (the validation gate, the confirm round trip of Phase 2106,
   the commit flush of Phase 2198) is `ServerSession.stepWithDispatch dispatch session event`, where `dispatch` is
   `session -> nodeId -> action -> session * output`. `stepWith arm` is that body at
   `Fuaran.Program.Server.ServerSession.dispatchWith arm`, and keeps its signature and its behaviour. Program's
   checked durable step hands its transport the dispatch rather than an arm, because the event's check reads the
   store the event's fold leaves, which no arm sees; a transport written over the dispatch serves both. *Rejected:*
   a second copy of the step for the checked forms. The gate and the round trip are exactly what must not differ
   between a checked and an unchecked step.
2. **The checked forms.** `ServerSession.stepChecked`, `Durable.stepChecked` and `DurableControls.stepChecked` take
   the invariants first, in Program's closed form (`Invariant<Binding<JVal>, TreeOp<obj>> list`), and return,
   beside the step, the breaches by unit as Program returns them: `(Some handler, breaches)` for a handler, by its
   registered name, and `(None, breaches)` for the event's own run. With nothing declared each answers exactly as
   its unchecked form. The adapter's handler-level runs were unchecked too, and each checked form is one call beside
   the unchecked one, so `Durable.runChecked` and `DurableControls.runChecked` are added on the phase's own
   condition, at the in-memory op performance `run` already uses.
3. **An event breach leaves the questions as the event found them.** Program rolls an event breach back to the LAST
   CHECKED STATE, never past a handler that committed, and reports the step uncommitted with no client effect. The
   UI step then puts back the questions that were pending when the event arrived: an event that was rolled back
   neither answers a question nor withdraws one, as a refusal leaves them. So when no handler committed during the
   event the session returns as it arrived, pending questions included, and a commit the event would have flushed
   is not written; when a handler committed first, its bindings stand (Program's rule) and the questions are the
   arrival's. A breach in a handler alone is that handler's own rollback, and the event's questions move as they do
   for a halted handler. *Rejected:* returning the arrival session whole on every event breach. It would discard
   the bindings of a handler that committed and performed, which Program's rollback deliberately keeps.

**No escape hatch is created or widened.** The checked steps add a refusal and nothing else: no seam, no registry
a tree selects from, no default that fails open. The invariants are host-supplied data in Program's closed form,
never read from a document a caller sends; an empty declaration is the unchecked step.

**Consequence.** Additive to `Fuaran.UI.Program.Server`, riding the 0.115.0 draft: the surface guard over the
package against Phase 3115's build reports six methods added and none removed or retyped. The author-facing
spelling of an invariant stays with Phase 2972; until it ships only a host supplies a declaration.

## 2026-12-11 — D72: the program adapters take `Fuaran.Program` 0.20.0, and their signed-envelope functions take the core's binding and check in the core's positions

**Decided (Phase 3115).** The UI tier pins `Fuaran.Program.*` 0.20.0 (from 0.17.0, one hop across 0.18.0 and
0.19.0), restored from nuget.org with no local-package fallback. Three rulings ride the raise.

1. **The adapters mirror the core's signatures.** Program 0.19.0 (its Phase 2905) gives every sign a binding and
   every verify a binding check. `Fuaran.UI.Program.SignedEnvelope.sign` / `verify` and
   `Fuaran.UI.Program.Server.ServerDemanded.sign` / `verify` / `signWithRegistry` / `verifyWithRegistry` take
   `binding: EnvelopeBinding option` after the sink and `check: BindingCheck` after the key, exactly where the core
   takes them. *Rejected:* keeping the old signatures and passing `None` and `BindingCheck.Neither` inside the
   adapter. It would keep a consumer's call site compiling, but it would make a bound pair unreachable through the
   adapters while the core offers it, and the adapters exist to be the core's own names applied to the UI witness
   (the `Aliases.fs` header): a second spelling of the same function with a different arity is the
   drift that rule prevents. `None` and `BindingCheck.Neither` keep an unbound pair byte for byte, so a consumer
   that wants yesterday's behaviour passes them.
2. **The demanded documents move to version 16 here, re-made rather than read across.** The K7 pinned envelope
   (`PreCutEnvelopeTests`) is signed afresh over the same tree by the 0.20.0 code with a key whose private half was
   never kept, as every earlier version move did; the closure-share family is re-copied from the program
   repository at `v0.20.0`; and the effect-projection corpus is re-emitted by this repository's emitter, its
   argument-policy vector gaining the `allowPrefix` clause so it still carries every clause kind the reader
   declares. The emitted vectors are byte-identical to the program repository's copy at `v0.20.0`. Its header is
   not: that repository's copy now names itself hand-maintained there, while `copies.json` here names this
   repository as the file's writer. Which repository writes it is a ruling between the two, not this phase's to
   take, so the record and the emitter here are left as they stand and the difference is reported. (Ruled the
   same day: D74.)
3. **The query-schema tests follow the evaluator package's walk.** Program 0.18.0 (fuaran#2878) replaced its own
   schema derivation with the evaluator package's (`SchemaWalk`, `SourceSchemas.knowledgeOf` / `outputOf`,
   `Transform.verbName`). Where the walk now answers differently the assertions move to its answer and keep their
   claim: a step is named by its wire tag (`project`, `except`, `union`), `UnionColumnMismatch` is
   `PeerColumnMismatch` carrying the step's verb, a `Derive` over a typed column is typed (a `Derive` over a
   parameter is still undecided, which is where the "data-dependent" claim now stands), and a ranking window reads
   its partition and order keys but never its `of` column. No assertion is removed.

**Consequence.** `Fuaran.UI.Program` and `Fuaran.UI.Program.Server` open the 0.115.0 slot, class breaking (the
surface guard reports six members retyped and none removed outright). No adapter gains a checked step: that is
Phase 3116's. `Fuaran.UI.ServerDriven` references no program package and does not move. The program proof leg pins
`proofs-program-0.20.0.tar`, and the committed extractions are rewritten from it byte for byte.

## 2026-12-10 — D71: the stylesheet-content rule lives in `Fuaran.UI.EmissionGrammar`, and the theme-manifest bridge reads it with the theme stylesheet

**Decided (Phase 3091).** `ThemeBridge.emitCss` writes three caller-supplied strings into a stylesheet a
host may mount in a `<style>` element: a token's value (literal mode), a token's name (reference mode,
inside `var(--…)`) and the scope selector. Each now meets a floor, and the floor is the tier's one rule
rather than a copy of it.

1. **Where the rule lives.** `isSafeStyleContentValue` (the shared CSS grammar plus a refused `<`, `>`
   and null; Phase 3029) moves from `Fuaran.UI.Renderer.Core`'s `Sanitize` into
   `Fuaran.UI.EmissionGrammar`, beside the grammar it extends. `Sanitize.isSafeStyleContentValue` stays
   as a re-export, so the strict-CSP collector (`Csp.isCollectableValue`) reads the same definition, and
   no caller's spelling changes. `Fuaran.UI.ThemeManifest` references `Fuaran.UI` and not the renderer,
   so this is the one home every stylesheet producer can reach while the package keeps its no-renderer
   dependency posture.
2. **The whole-stylesheet floor is one function.** `EmissionGrammar.isSafeStylesheetValue` is
   `isSafeStyleContentValue` plus a refused `/*`, which a producer that writes a whole sheet needs because
   an unclosed comment swallows the rest of it. `Theme.toCss` carried exactly that conjunction privately;
   it now calls this function, with identical verdicts, and the bridge calls it for a literal value and
   for the scope. The collector keeps reading `isSafeStyleContentValue` alone, because its verdicts, like
   `isSafeCssValue`'s and `isColourValue`'s, are pinned across hosts by the shared corpus.
3. **What the bridge does with a refusal.** A value or name that fails is omitted, so the variable keeps
   its reference default, and is named in the new `CoverageReport.Refused` with its host token and a
   `RefusalReason` (`UnsafeValue`, `InvalidName`), never the value. A name must be a custom-property name
   once normalised: not empty, and only ASCII letters and digits, `-`, `_`, or characters at or above
   U+0080. A blank or unsafe scope emits nothing: `tryEmitCss` returns `Error BridgeError.UnsafeScope`, and
   `emitCss` (whose signature is unchanged) raises `BridgeRefused` carrying the same error.

**Rejected.** (a) A second copy of the rule in `Fuaran.UI.ThemeManifest`: two rules drift, and the
acceptance is one rule in the tier. (b) A `Fuaran.UI.ThemeManifest` reference to
`Fuaran.UI.Renderer.Core`: the manifest is Fable-portable on `FSharp.Core` and `Fuaran.Core.Wire` with
`Fuaran.UI`, and a renderer dependency for one predicate inverts the layering. (c) Adding `/*` to
`isSafeStyleContentValue` or `isSafeCssValue` here: it would move the strict-CSP collector's and the
emission grammar's pinned cross-host verdicts in one host; Phase 3033 owns that change across all five.
(d) Changing `emitCss` to return a `Result`: it would break its callers for a refusal that safe input
never meets; `tryEmitCss` is the typed form beside it. (e) Admitting `>` in a scope as a child
combinator: the floor refuses it, a descendant, class or attribute selector scopes the same block, and
loosening later is additive where tightening is not.

**Consequence.** One stylesheet-content rule, read by `Theme.toCss`, the strict-CSP collector and the
bridge. A bridge from safe tokens emits the bytes it emitted before (pinned by SHA-256 in
`ThemeBridgeTests.fs`). `CoverageReport` gains a field, a breaking change for a full record literal,
recorded in `STABILITY.md` under 0.114.0. **When Phase 3033 lands** — `/*` refused by `isSafeCssValue`
on every host — the `/*` clause of `isSafeStylesheetValue` becomes redundant and the function reduces to
`isSafeStyleContentValue`; the bridge and `Theme.toCss` keep calling it unchanged.

---

## 2026-12-09 — D69: `DrawingSpec` manipulation (`manipulation` and `handles`) is renderer-owned 2D capability vocabulary dispatching only `Action.SetState`, with 3D lowering isolated in opt-in `Fuaran.UI.Drawing3D`

**Decided (Phase 3075 — drawing manipulation charter under Phase 866 O1-B; implementation in Phases 3076–3078).** Interactive manipulation on `NodeKind.Drawing` is admitted as two strictly optional, strictly additive §2.1 fields on `DrawingSpec` — never as raw pointer/event callbacks (O1-C), never as new `Action` cases (O1-A), and never carrying non-2D or domain-specific algebra vocabulary:

1. **Surface manipulation (`DrawingSpec.manipulation`, Phase 3076).** An optional `DrawingManipulation` record (`None` by default, strictly omitted on the wire when `None`) carrying optional `DrawingAxisBinding` channels for primary 2D drag (`x`, `y`), secondary 2D pan (`panX`, `panY`), and bounded strictly-positive scalar `zoom` (`effectiveMin > 0`, default `[0.25, 4.0]`), plus `reset: bool` (omitted when `false`). Each channel binds a non-empty `stateKey` outside `StateKeyPolicy.HostReservedPrefix` (`"host."`) with optional finite `initial`, `min`, `max`, non-zero `sensitivity` (negative values invert axis direction), and positive `step`. An empty `manipulation` record with zero declared channels is rejected at decode and validation.
2. **Draggable 2D control points (`DrawingSpec.handles`, Phase 3077).** An optional list `Handles: DrawingHandle list` (`[]` by default, strictly omitted on the wire when empty, capped at 64 handles). Each `DrawingHandle` declares a unique `id`, a required non-empty accessible `label: TextSource`, at least one of `xStateKey` / `yStateKey` outside `"host."`, optional initial `x` / `y` in `viewBox` coordinates, optional `xBounds` / `yBounds` reusing shipped `RangePair`, and optional positive `step` and `hitRadius`. Handles take strict hit precedence over surface `manipulation` (last-in-list wins on overlap) and map pointer coordinates via uniform `xMidYMid meet` `viewBox` inversion.
3. **Gesture safety, keyboard accessibility, and strict `Action.SetState` dispatch.** Interactive renderers own pointer capture, two-finger touch pan/pinch with jump-free re-anchoring, double-click and `0`/`Home` reset, and full keyboard control (`Arrow` keys, `Shift`/`Ctrl` modifiers, `+`/`-`, `0`/`Home`, unmodified `Tab` traversal across surface and `role="slider"` handles, without hijacking browser `Ctrl+Plus`/`Ctrl+Minus`/`Ctrl+0`). Wheel zoom is **normatively** focus- or modifier-gated (`activeElement` inside the drawing or `Ctrl`/`Meta`/`Alt` held) so unfocused page scrolling is never hijacked; there is no wire flag to disable scroll safety. Every write dispatches strictly through `Action.SetState` (grouped in `Action.Chain` when one gesture frame updates multiple keys) through the existing `runAction` dispatch gate.
4. **Inert static/SSR degradation across all five hosts.** Static/SSR renderers emit deterministic inline SVG via `DrawingSvg.render`, byte-identical to a drawing without `manipulation` or `handles` — zero dead event listeners, zero fake `tabindex="0"` / `role="slider"` chrome, and zero `data-*` state-key disclosure attributes. Optional `Title` / `Description` emit verbatim as `<title>` / `<desc>`.
5. **Four-layer package and vocabulary boundary.** `Fuaran.UI` remains strictly 2D and domain-neutral (depending on `FSharp.Core` only, with zero 3D or algebraic-geometry vocabulary). Lightweight 3D-to-`Drawing` SVG lowering lives strictly outside `Fuaran.UI` in a separate opt-in, Apache-2.0, Fable-source-packed package `Fuaran.UI.Drawing3D` (Phase 3078) that depends solely on `Fuaran.UI` and `FSharp.Core` (plus `Fable.Core` only if needed for Fable packing), exposes strictly domain-neutral 3D graphics types (`Vec3`, `Camera3D` with movable `Target`, pluggable `Orient : Vec3 -> Vec3`, `Distance`/`Zoom`, `Perspective`/`Orthographic`, and `Primitive3D`), and wires directly to `DrawingSpec.manipulation` without depending on any external compute/algebra library. Heavy solid-modelling kernels, WebGL/three.js viewports, and domain-specific mathematical adapters sit strictly above both `Fuaran.UI` and `Fuaran.UI.Drawing3D`.

**Rejected.** (a) Raw DOM/pointer event bindings on `DrawingSpec` or `Node` (Phase 866 O1-C): re-opens fake affordances and an arbitrary-listener trust boundary across five hosts. (b) Gesture-typed `Action` cases (`Action.Drag`, `Action.Zoom`, `Action.MoveHandle`): duplicates `Action.SetState`'s write path and leaves trigger ownership ambiguous. (c) Reusing delta-driven `DrawingAxisBinding` inside `DrawingHandle`: handles track absolute `viewBox` coordinates 1:1 with the pointer, where a `sensitivity` multiplier is semantically wrong. (d) A wire enum to disable wheel scroll-safety: scroll safety is a renderer invariant, not an author opt-out. (e) Placing 3D types inside `Fuaran.UI` or coupling `Fuaran.UI.Drawing3D` to any domain-specific geometric-algebra library: breaks `Fuaran.UI`'s 2D purity and prevents general reuse across CAD previews, scientific plotting, robotics, and physics visualisations.

**Consequence.** Phases 3076 and 3077 implement `manipulation` and `handles` across the canonical IDL, `wire-format-fixtures`, and all five conformant hosts (`fuaran-dotnet`, `fuaran-ts`, `fuaran-py`, `fuaran-go`, `fuaran-rs`), allocating new `FUARAN*` validator codes via `scripts/fuaran-codes.ps1 -Next` (`VOCABULARY.md` §5.1) and preserving byte-for-byte wire identity on all existing `Drawing` fixtures. Phase 3078 creates `Fuaran.UI.Drawing3D` pinned with an automated dependency and lexical guard confirming zero domain-algebra leakage. This charter phase touches zero `.fs`, `.cs`, `.vb`, `.json`, or corpus fixture files.

**Implementation note (Phase 3076 — shipped 2026-12-09).** `DrawingAxisBinding`, `DrawingManipulation`, and optional `DrawingSpec.Manipulation` (omitted when `None`) are implemented verbatim under this ruling across the canonical IDL, `Fuaran.UI`, `Fuaran.UI.Ops`, `Fuaran.UI.Renderer.Core` (`DrawingManipulationModel`), `Fuaran.UI.Renderer` (`DrawingManipulationControl` + `fuaran-reference.css`), `Fuaran.UI.Renderer.Server` (inert byte-identical SVG), `Fuaran.UI.CSharp` (`DrawingManipulationOptions` / `DrawingAxisBindingOptions`), and `wire-format-fixtures` (`nodes/drawing-manipulation*.json`, `reject/reject-3076-drawing-manipulation-*.json`, WIRE_FORMAT §3.6.40), with `PreEmitValidate` codes `FUARAN184`–`FUARAN189`. No divergence from D69; reserved number D70 is left unused.

**Implementation note (Phase 3077 — 2026-12-10).** `DrawingHandle` and optional `DrawingSpec.Handles` (omitted when `[]`, bounded at `MaxHandles = 64`) are implemented verbatim under this ruling across the canonical IDL, `Fuaran.UI`, `Fuaran.UI.Ops` (policy decode R3/R4/R6/R7/R8/R9/R10 + cross-slot `manipulation`/`handles` state-key collision check, JSON Schema, `UpdateProp` reach), `Fuaran.UI.Renderer.Core` (`DrawingHandlesModel`), `Fuaran.UI.Renderer` (`DrawingManipulationControl` aligned `<g class="fuaran-drawing-handles">` overlay with strict handle-over-surface hit precedence, touch drag, and `Tab`/arrow/`Shift`/`Ctrl`/`Home` keyboard nudging + `fuaran-reference.css`), `Fuaran.UI.Renderer.Server` (inert byte-identical SVG with zero fake `role="slider"` or state-key disclosure), `Fuaran.UI.CSharp` (`DrawingHandleOptions` / `DrawingHandleBoundsOptions` / `DrawingOptions.Handles`), and `wire-format-fixtures` (`nodes/drawing-handles*.json`, `nodes/drawing-manipulation-and-handles.json`, `reject/reject-3077-drawing-handles-*.json`, WIRE_FORMAT §3.6.41), with `PreEmitValidate` codes `FUARAN190`–`FUARAN198`. No divergence from D69; reserved number D72 is left unused.

**Implementation note (Phase 3078 — 2026-12-10).** The opt-in, Apache-2.0, Fable-source-packed package `Fuaran.UI.Drawing3D` (`src/Fuaran.UI.Drawing3D/{Fuaran.UI.Drawing3D.fsproj,Types.fs,Camera.fs,Project.fs}`, registered in `Fuaran.sln` and `Build.fs` `packableProjects`) is implemented verbatim under clause 5 of this ruling. It depends strictly on `Fuaran.UI` and `FSharp.Core` (zero `Fuaran.Compute.*` or renderer references), exposes strictly domain-neutral 3D graphics types (`Vec3`, `ProjectionMode`, `Style3D`, `Primitive3D` with all 11 primitives, `Scene3D`, movable `Camera3D` with camera-space `pan` and pluggable `Orient : Vec3 -> Vec3`, `DrawingManipulation` wiring helpers, and deterministic near-plane-clipped painter's-algorithm `Project.project` / `Project.toDrawing`), lowers dashed strokes via bounded `Shape.Curve` commands without altering `DrawStyle` on the wire, and is pinned in `src/Fuaran.UI.Tests/Drawing3DTests.fs` with unit/property laws, `PreEmitValidate` + `Fuaran.UI.Ops` canonical JSON round-trip verification, and an automated lexical/dependency guard enforcing zero domain-algebra leakage. No divergence from D69; reserved number D72 is left unused.

---

## 2026-12-09 — D68: a stored page states a value derived from its source's rows as a projection request, grounded in the chart that draws the rows

**Decided (Phase 3014).** A chart card states values of the rows it draws — a headline total, a legend, a change
table — and one consumer's translation of fourteen stored chart cards into page documents found no
way to state them: each card's numbers would have had to be recomputed by host code the page does not carry. That is
the vocabulary charter's demand evidence (`VOCABULARY.md` §1.1(a), an expression gap met in a real translation,
applied here by analogy since no `NodeKind` is admitted). The page wire gains a **projection**:

1. **A third declared request kind, `projection`** (WIRE_FORMAT §32.2, §32.10), whose closed payload names a `kind`
   (`sum`, `distinct`, `difference`), the `source` request whose rows it reads, the `node` — the `Chart` that draws
   those rows — and the columns it reads. A stored node reads it with a `Query` on its key, as it reads any source.
2. **Columns are grounded in the chart, not in the request.** A column is a `field` the chart names (`xField` or a
   `yFields` entry) or a `series` by position in the order the chart draws them. The request's `metrics` cannot ground
   them: a trend's series and a comparison's two columns are named by their data (subjects, dates), which no payload
   states before the rows resolve. The position reads the chart's own series rule, `ChartSeries.derivedIn` (moved from
   `Fuaran.UI.Charts` so the two cannot disagree on which series is first).
3. **Three validator rules** beside the page rules, wherever they run (sign, verify, the layers fold):
   FUARAN181 (the node is not a `Chart` bound to the source, or the source is itself a projection), FUARAN182 (a column
   the chart does not declare), FUARAN183 (a number read off the chart's `xField`). `PageDocument.ruleDefects` is the
   one entry point.
4. **The language tier computes it**, never a host: `PageDocument.project` over resolved rows, and
   `PageDocument.reResolve`, which asks the host again for the requests a parameter change reaches (Phase 2523) and then
   recomputes their projections. A refused source refuses its projections by key, so a slot never reads a stale value.
   A projection carries no `dependsOn`; it re-resolves with its source.
5. **FUARAN075 reads `dependsOn` as a page parameter inside a page.** The page-document mode no longer raises it for a
   name in a `Query`'s `dependsOn` — state keys and filter names alike (§32.1) — while the ordinary walk keeps the
   Phase 421 rule, where `dependsOn` is a filter edge, and a `Transform` parameter read from a filter keeps it
   everywhere. Found as a false positive on the card pages, pinned red first.

**Rejected.** A top-level `projections` member of the page document: a field on `PageDocument` and `DemandedPage` is a
breaking change for every consumer that constructs one (D67's reason), and it would have needed its own binding rule,
hash and signature coverage, all of which the sidecar already gives a request. Grounding columns in the request's
`metrics`: data-named series could not be named at all. A host-evaluated request kind: the computation would be each
host's to get right, and a host message on the wire is what this phase must not add. Holding the projection rules on
the page-aware apply (§32.9): its breach vocabulary `Apply.PageRule` is a closed union, and widening it is a breaking
change in another package for a rule the signing, verifying and fold paths already hold.

**Consequence.** A page without a projection is byte for byte what it was, and every Phase 2522 vector stands. Other
hosts mark the projection pending in §32.8 until they render a stored page (Phase 3015). An op that leaves a
projection's chart drawing other rows is admitted by the page-aware apply and refused when the page is signed, verified
or folded. Pinned by `PageDocumentTests` (each kind, each refusal, re-resolution and a refused source, the card's
values against a compiled card's over the same rows, rendered byte for byte) and the `page-document` family's
`rules`, `validate` and `project` vectors.

---

## 2026-12-08 — D67: each op-stream envelope codec has a kept path beside it, and the record types that hold a bare op stay as they are

**Decided (Phase 2888, building D46's op slot).** The stream entry, the DAG record and the teleport bundle each gain a
kept path that reads an op with `JsonDecode.decodeOpKept` and writes it with `CanonicalJson.encodeOpKept`, so an
envelope whose op carries a member of its own re-encodes to its producer's bytes on this host. Each path is a sibling
of the existing entry point over a twin that holds the op's slot beside the record it already had, as `KeptOp` holds
it beside a `TreeOp`:

1. **Stream entry.** `KeptStreamEntry` (`Entry`, `KeptMembers`); `StreamEntry.encodeKept`, `decodeKept`,
   `chainHashKept` and `coreWitnessKeptWith`, the Core witness over it, so Core's chain, JSONL and replay verbs verify
   the bytes the producer hashed.
2. **DAG record.** `KeptDagOpRecord` (`Record`, `KeptMembers`); `DagWire.encodeRecordKept` and `decodeRecordKept`, each
   taking the host's kept op codec as the plain pair takes its op codec.
3. **The reference codec.** `OpJsonCodec.decodeOpKept mapper`, the kept twin of `canonical`'s decode for a host's
   `'Msg`; its encoding twin is `CanonicalJson.encodeOpKept`, which is `'Msg`-invariant.
4. **Teleport.** `DecodedKeptTeleport` (`Decoded`, `KeptHistory`); `Teleport.decodeKeptWith` / `decodeKept` read the
   history window through the kept decoder after the digest is verified over the bytes received, and
   `Teleport.encodeKept history bundle` writes a window of kept ops in place of `bundle.History`.

Every existing function keeps its signature and its bytes: each pair shares one private body with its kept twin, and
an op whose slot is empty writes as it did. A member holding `null` is dropped, as §15.8 rules.

**What stays.** The types the plain codecs decode into hold a bare `TreeOp`: `OpRecord.Op` (so the linear sinks,
`Verify.chain`, `Replay` and `GuestExport`), the `StreamEntry` inside `DagOpRecord` (so the DAG sinks, their address
check and `DagReconcile`), `LayerOp.Tree` (so `PageLayers.head`), and the program state witness
`StateWitness<Node<obj>, TreeOp<obj>>` (so `ProgramWire.encodeOp` / `decodeOp`). Each drops an op's own member, and a
chain or head computed by a producer that kept it does not recompute there. Carrying the slot through them is a field
on a published record or a case payload or a witness type changed, a breaking change, and is not made here.
`DagReconcile` and `ChainMigration` read typed records only and decode nothing, so no kept member reaches them.

**Rejected.** A field on `StreamEntry`, `DagOpRecord`, `OpRecord` or `TeleportBundle`: a record gaining a field is a
breaking change for every consumer that constructs one, for a slot most callers never fill (D46's own reason for
`KeptOp`). A kept teleport bundle with `TeleportBundle`'s member names: an unannotated record expression of those
names would then infer the newer type. A kept twin of `IOpJsonCodec`: no sink can store what it would decode, so it
would be an interface with no consumer; the decode function is what the envelope paths take.

**Consequence.** A host that replicates ops and must reproduce a producer's chain decodes the stream with
`StreamEntry.coreWitnessKeptWith` (or `decodeKept`) and keeps the `KeptStreamEntry` it reads; a DAG or teleport
consumer does the same with its kept path. The bare-op carriers above are reported for a breaking cut, not changed.
Pinned by `KeptOpEnvelopeTests` (a stream entry, a chain read back and replayed, a DAG record and a teleport bundle,
each from a producer's bytes written by hand). No corpus vector moves: the `chain/` and `dag/` families hold no op
with a member of its own.

---





## 2026-12-05 — D62: a State default at an I18n argument still holding a null is no default, and `TabHeader.disabled` seeds as every Binding<bool> slot does

**Decided (Phase 2959; WIRE_FORMAT §5's *An unreadable `defaultValue` is a VALUE*, rule 4, and §24.4).** The rule: **A `State` default at an I18n argument, on the `Binding.I18n` and the `TextSource.I18n` form alike, is read as a `State` default is read anywhere else: a member that is or holds a `null` is not written, and a default that still holds a `null` (an array element) is no default: it seeds no `$state.<key>` and is not written.**
This host read every I18n argument through the `Binding<JVal>` parser, whose bridge turns a JSON `null` into an empty
string, so a default of `[null]` seeded and wrote `[""]` and `["a",null]` seeded and wrote `["a",""]`: values the
author never wrote, which the TypeScript, Go and Rust hosts never produced. The argument decoder now applies §5 rule 4
to a `State` argument's default before that parser sees it. Nothing else about how a `null` is read moves: the bridge
is shared, and a `Static` argument, a `Transform` parameter and every other position keep their decode. The Python host
kept the `null` on the `Binding.I18n` form and wrote it; it is fixed in the same change-set. The phase's other
premise, that this host and the TypeScript host do not seed a right-typed `TabHeader.disabled` default, was measured
false on all five hosts: each seeds `true` and `false` and nothing for any other default (this host has walked the
slot since Phase 2381). No host changes for it; the corpus now pins it. **Rejected:** mapping a `null` to "no value"
in the shared bridge (it reaches every `Binding<JVal>` and structural position, a wider change than the ruling asks
for); writing the default back as carried (rule 4 says a default still holding a `null` is not written).

**Consequence.** A stored tree whose I18n argument is a `State` with a `null`-holding default re-encodes to different
bytes on this host (the default is gone, or loses its `null`-holding members), and so to a different content hash,
and seeds nothing where it seeded `[""]`. Every other tree is byte-unchanged. No public type, member or signature
moves. Pinned by the `default-resolution/` family's `tab-header-disabled-*`, `binding-i18n-argument-*` and
`text-source-i18n-argument-*` vectors and the `kept-member/` family's `i18n-state-default-*` decode vectors.

---

## 2026-12-05 — D61: a binding in the lenient `Bound` wrapper keeps its carried default

**Decided (Phase 2958; WIRE_FORMAT §16 and §5's *An unreadable `defaultValue` is a VALUE*).** The rule: **A binding that arrives in the lenient `Bound` wrapper at a binding position is written as that binding, unwrapped, with every member it carries at the binding's own path: a `State`, `Filter` or `Selection` default its slot cannot read is written back as carried, exactly as the same binding written without the wrapper.**
§16 says a shorthand "re-encodes to the verbose canonical bytes", and the wrapper's verbose form is the binding it
wraps; §5 rule 1 says an unreadable default is never dropped. This host decoded the wrapper by decoding its binding in
place, but its kept-member walk, which records a default the slot cannot read at the binding's `defaultValue` path,
walked the wrapped binding one level down, at `<slot>.binding`, a path the typed encoding does not hold. So nothing was
recorded and the default was dropped; written without the wrapper, the same binding kept it. The TypeScript, Go, Rust
and Python hosts already wrote it carried, byte for byte, at a `Binding<string>`, `Binding<bool>`, `Binding<int>` and
`Binding<float>` slot and at a `Range` pair (measured before the change). The walk now enters the wrapped binding at
the wrapper's own path. **Rejected:** writing the wrapper back (it is decode-only, and the other four hosts unwrap it);
recording the default alone at the unwrapped path and leaving the binding's other members where they were (they are
members of the same written object, so they belong at the same path; an undeclared member inside the wrapped binding
is now kept on the unwrapped binding, as the Go, Rust and Python hosts keep it).

**Consequence.** A stored tree holding a binding in the `Bound` wrapper whose default its slot cannot read re-encodes
to different bytes on this host (the default is written), and so to a different content hash; an undeclared member
inside such a wrapped binding is now written too. A tree without the wrapper is byte-unchanged. No public type, member
or signature moves. Pinned by the `kept-member/` family's `bound-wrapper-unreadable-default-{string,bool,float}` decode
vectors.

---

## 2026-12-05 — D60: `Switch.on` reads and writes one way on every host

**Decided (Phase 2956; the decode half ruled 2026-12-03).** The rule: **`Switch.on` is a `Binding<string>` read one way on every host, and an op writes it as the node path does: a `Static` whose value is not a string (`null` and no value included) is refused, `WRONG_TYPE` at `$.kind.on.value` on decode and `KindMismatch` on apply; a `ReplaceBinding` or `UpdateProp` at `On` whose `State` carries a default writes `on` with that default (a default the string reading refuses is carried), never the compact `stateKey`; and a `Static` holding `null` is refused with `KindMismatch` at any slot whose rule refuses it, never written.** This host
already refused a non-string `Static` at `on` on decode, as `Link.href` does on all five hosts; the TypeScript, Go, Rust
and Python decoders read `on` through a looser `Static` reader that kept a number, a boolean or a structure, so one
document decoded on four hosts and was refused on the reference host. Those four now read `on` through the same
`Binding<string>` reader as `Link.href`, and their op paths, which re-decode the node to read a `ReplaceBinding`'s
`Static` value (D59), refuse it as `KindMismatch` too. On the op path this host wrote a `State` at `On` from the
op's typed binding, which drops a default the string reading refuses, so the compact `stateKey` was written where a
decode of the same node writes `on` with the default carried (D52); the carried default is now found under the compact
spelling's binding, and `on` is written as the node path writes it. A `Static` holding `null` unboxed to a null string
(a `NullReferenceException` at encode) or failed a value-type unbox, at every slot; it is now the cast refusal, so
the op's `KindMismatch`. **Rejected:** keeping the accepting hosts' reading (a selector is compared with a case's
`match` string, so a non-string selector can never match, and a document that means nothing should not decode on four
hosts and fail on one); reading `null` as "no selector" (an absent selector is spelled by omitting `on`, and
`Link.href` already refuses `null` on every host).

**Consequence.** A document holding a non-string `Static` at `Switch.on` that four hosts decoded is now refused on
all five, with the same code and path. A stored `ReplaceBinding` or `UpdateProp` at `On` whose `State` carries a
default the string reading refuses re-applies to different bytes on this host (`on` with the default, not `stateKey`).
No public type, member or signature moves. Pinned by `reject/reject-2956-switch-on-static-*.json` and the `kept-member/`
family's `replacebinding-at-switch-on-*` and `updateprop-at-switch-on-*` apply vectors.

---

## 2026-12-05 — D59: a ReplaceBinding's Static value is read by the slot's own decode rule, and a value it reads is written as the typed value

**Decided (Phase 2955).** The rule: **a `ReplaceBinding`'s `Static` value is read by the slot's own decode rule when the
op is applied, as its State default is; a value the rule reads is written as the typed value it reads, and a value it
cannot read is refused with `KindMismatch`.** The op decodes its binding untyped, so a decoded integer arrives as a
`float`, a non-finite sentinel as a `string`, and an array as an `obj list`. Applying the op used to `unbox` that
value to the slot's type, so this host refused a value its own node decoder reads at eleven slots: an integer at
`DataGrid.RowTotal`, `Stepper.ActiveStep` and `Tabs.ActiveIndex`; `"NaN"`, `"Infinity"` and `"-Infinity"` at
`Metric.Value`, `Metric.Trend`, `LabelValueRow.Value` and `Progress.Fraction`; and an array at `Select.Values`,
`Select.Source`, `Map.Source` and `Sparkline.Source`. The `Static` arm of the binding cast now reads through the same
reading a default takes (D50, `JsonDecode.Coerce.default*`): an in-process value of the slot's type is taken as it is,
any other is read by the slot's decoder, and only a value that reading refuses reaches the cast, whose failure stays
the op's `KindMismatch` (Phase 2943). So the applied tree holds exactly what decoding the node with that value would
hold: an integral `1.0` is the integer `1`, a bare `"a"` option row is `{"label":"a","value":"a"}`, a row cell holding
an array or object is the `"<opaque>"` the rows reader makes of it, and a value equal to the slot's declared default
is omitted on encode. **Rejected:** writing the value as carried into a typed slot (the tree would hold a value no
decode of it could produce, and its re-encoding would differ from a decode of the same bytes); a cast per slot type
(eleven special cases of one rule the decoder already states).

**Consequence.** An op this host refused now applies; no op it applied changes, and no public type, member or
signature moves (the change is inside the private `mapBinding`). The `apply/replace-binding-value-apply.json` family
pins one accepting vector per slot that changed, at values every codec host writes alike. Measured beside it on
2026-12-05: two hosts write a value as carried where every host's node decoder reads it otherwise (a row cell holding
an array or object, a bare option string), and one writes a `Static` equal to an omit-default slot's declared default;
those are unpinned until their hosts move.

---

## 2026-12-05 — D58: a derived chart draws its series in the column order its source states, read off the table the rows came from

**Decided (Phase 2976; WIRE_FORMAT §3.6.29).** A chart whose `yFields` is empty reads its series off its rows
(Phase 2568), and drew them Ordinal by column name, because a decoded row is a map and holds no other order. A trend
whose columns are subjects then disagreed with the same trend authored with its series named: the source writes its
subjects in first-appearance order, and the legend, the colour each series takes and the accessible summary all
follow the series order. First appearance by ROW cannot recover it, since every subject is present in the first row.
So the order has to be stated, and it has to travel with the DATA: the series are data-named, and a list on the
chart would name data the author did not write, which is what an empty `yFields` exists to avoid.

**The order is the column order of the table the rows were read off — its schema.** No member is added anywhere.
The ordered list already exists on the wire: canonical columnar data's `schema` is an array, decoded as an ordered
list by every host. What changes is that the rows a renderer reads off a table keep it:

- a `Transform` result (and so a resolved request a host draws in place as a `Transform` over the embedded table
  it returned, which is how a stored page reaches its chart);
- a `Query` result the host supplies as a table: canonical columnar data on a host that resolves raw values, and on
  this host rows carried as `BindingResolver.TableRows` (`TableRows.OfTable`), which the decoded wire accessor
  reads as any `Row seq`. A `Query` result's population was always the host's (§5), so this is the host stating
  the order, not the tree.

Against that list the derivation is: listed series first, in list order (a name listed twice counts at its first
place); a listed column that is not a series (`xField`, a column the 2568 rule disqualifies, a name no row holds) is
skipped, never an error; a series the list omits follows, Ordinal. No list, or an empty schema, is Ordinal, so
every existing document and golden is unchanged. A `Query` result supplied as row objects states no order.

**Rejected:** an authored order on the chart (it defeats §3.6.29: the author would be naming data); an optional
ordered-column member on a query-result envelope (there is no such envelope; population is a host concern, and
the table form already carries the order); a member of the page document (§32.6: a page carries no rows, so no
row order, and the demanded document is a read-set that does not depend on one); inferring the order from the rows
(first appearance by row ties on a wide trend, as above); and threading an explicit order argument through each
renderer's chart callback (a signature change at four public seams, where the rows already pass through them).

**Consequence.** `Charts.derivedSeriesFieldsIn columns xField rows` is the rule; `derivedSeriesFields` applies it
to the order its rows state (`BindingResolver.statedColumns`). Rows read off a table are `TableRows`, a `Row seq`
to every other reader. `resolveRowsWithFields` returns a `Query` table's schema beside its rows as it does a
`Transform`'s, so §3.6.27's bound-field metadata reads the same way for both. The lowering, the data table
(`tableModel`), the provenance-stamped render's capped copy (`truncateRows`) and the AG adapter all read the order.
The corpus pins it in `chart-lowering/derived-order/` (stated, absent, partial, non-series). A host that draws a
stored page by substituting each resolved request as a `Transform` over the table it returned needs no change of
its own for a stored trend to equal the compiled one, provided its resolver writes the table's columns in the
source's order; a host that feeds a `Query` with row objects must feed the table instead. Hosts that derive series but read no order (Python, Rust) are pending in §11.0.

## 2026-12-04 — D57: a member typed by the host's message type is reached on every tree, and a typed tree refuses only a message the wire cannot carry

**Decided (Phase 2968; WIRE_FORMAT §3.4).** D56 left group 4 waiting on a ruling of its own: six reached members whose
type this host makes generic in `'Msg`. Measured before the change: this host refused an `UpdateProp` at all six with
`PathNotSupportedYet`, on a wire-decoded tree and on a typed one alike, while the Python, Go, Rust and TypeScript hosts
wrote all six, read the same value the same way and agreed byte for byte; a wrong shape was `KindMismatch` on all five.
The ruling, in the words of the design note (`docs/design/updateprop-reach.md` §9) and of §3.4:

**Ruled (Phase 2968): a member typed by the reference host's message type is reached on every tree, and a typed tree refuses only a message the wire cannot carry.** Six reached members have a type the reference host makes generic in its message type: `Button.OnClick`, `Form.OnSubmit` and `Modal.OnDismiss` (an `Action`), and `DataGrid.Columns`, `Form.Fields` and `Filters.Items` (lists whose cells and controls carry handlers). An `UpdateProp` at one of them reads its value by the member's own decode rule, as at any member, and writes the decoded form. A handler in a column, a form field or a filter is read as present and inert, so the three lists' decoded forms hold no message and are written on every tree. An action can hold one: a `Dispatch`, a `Call`'s `onResult` and a `ReadFileBody`'s `onRead` hold an in-process message, which the wire carries only as the `"<closure>"` placeholder. A wire tree holds the placeholder as written. A tree typed by a message type that cannot hold the placeholder refuses such an action with `KindMismatch` and is unchanged; an action that holds no message is written there, replacing the one it held. Ruled under the operator's standing autonomous approval of 2026-12-03 (driver drv-t2-2968); the operator may overturn it, for option 1 (a typed tree refuses all six) or option 3 (no host reaches them).

**Rejected:** option 1, a typed tree refusing all six (it refuses the inert lists and every message-free action, which
the wire carries whole, so a typed host would answer differently from a wire host on a value both can hold); option 3,
no host reaching them (it moves four hosts from applied to refused, and the corpus from six written vectors to six
refused ones, to keep one host's gap); and reaching them by re-decoding the whole node with the host's message type (it
would re-run every decode rule of the kind on each op, where the table runs the one rule of the member, D56). **To
overturn:** change the ruled paragraph in §3.4, then the six vectors' expectations and the three placeholder vectors in
`apply/update-prop-reach-apply.json`, then this host's group 4 in the `written` table of
`src/Fuaran.UI.Idl/WireShapes.fs`, and regenerate.

**Consequence.** An `UpdateProp` at `Button.OnClick`, `DataGrid.Columns`, `Filters.Items`, `Form.Fields`,
`Form.OnSubmit` or `Modal.OnDismiss` applies here where it was refused. The six arms are generated into
`UpdatePropReach.fs`, and the hand arms `Apply.fs` carried for `OnClick`, `Fields`, `OnSubmit`, `OnDismiss` and
`Columns` (which answered `PathNotSupportedYet`) are removed. The `Action` decoder is generic in the message it reads:
a wire tree reads the placeholder as before, and the table's readers read it into the tree's own message type,
refusing with `KindMismatch` where that type cannot hold it. Under Fable a cast to the message type does not fail, so
there the placeholder is written on a typed tree too, as the binding casts are (Phase 191). The reference host's
`proposed` list loses the six ids, and three new vectors pin the placeholder writes. No public type, member or
signature moves: the readers are internal, the decoders private, the table module internal.

## 2026-12-04 — D56: this host's `UpdateProp` reach is a table generated from the IDL, and its members land in four groups

**Decided (Phase 2965; WIRE_FORMAT §3.4).** Which top-level members `UpdateProp` reaches on this host, and the typed
write of each member the table owns, are GENERATED from the committed `idl.json` into
`src/Fuaran.UI.Ops/UpdatePropReach.fs`, by the command that regenerates `WireShapes.fs`
(`FUARAN_REGEN=1 dotnet run --project src/Fuaran.UI.Idl.Tests`), and a drift test fails the gate when the committed file
is not what the IDL renders. The predicate is §3.4's: every member a kind declares is reached except a closure-typed one
(`hostOnly`, or of a function type) and one that holds a node; a reached member of the `Binding` union is marked, since
it applies as `ReplaceBinding` at that slot. It is the predicate the Rust host's `UPDATE_PROP_REACH` projection
computes, and the two tables list the same 237 members. `Apply`'s top-level `UpdateProp` asks the table first: an
excluded member answers `PathNotSupportedYet` (D55); a member the table writes is read by its member's own decode rule
(`JsonDecode.Coerce`) and written; any other name goes to the hand arms, and a name none of them writes answers
`PathNotSupportedYet` where the kind declares it and `FieldNotFound` where it does not. The reached members land in four
groups, each its own phase: **(1) Phase 2965** — the scalar and scalar-list members (34, among them `Chart.XTitle`,
`DataGrid.PageSize`, `Select.Multiple`, `Switch.StateKey`, `Tabs.TabTags`), written by the table through their type's
reader or, where the decoder's rule is more than the type's (a page size at least 1, an auto-advance above 0, an empty
exposed-id list read as absent, a multi-select dropping its `value`, `stateKey` as the `State` form of `on`), through a
rule the generator names; and the nested `DataGrid.Columns[i].Field` leaf, by its hand arm; **(2) Phase 2966** — the
binding-typed members, applied as the `ReplaceBinding` naming the member as its slot; **(3) Phase 2967** — the structured
members, which need readers this host does not have yet; **(4) Phase 2968** — the members typed by the host's `'Msg`,
which wait on a ruling of their own. A member of groups 2 to 4 that no hand arm writes yet answers `PathNotSupportedYet`:
it is declared, so `FieldNotFound` would send a consumer looking for another field. `Button.Tooltip` is the superseded
host-only hint, closure-typed in the IDL: this host applied it, and now refuses it with `PathNotSupportedYet` as every
other host does; the node-level tooltip trait is the wire's tooltip. A value spelled as a `Static` envelope at a scalar
member is read as its bare value by the member's own decode rule, on all five hosts (three vectors pin it). **Ruled under
the operator's standing approval of 2026-12-03.** **Rejected:** a hand list of declared members per kind (the
`declaredOnly` lists `Apply.fs` carried, removed; a list kept by hand drifts from the IDL silently); reading `idl.json`
at run time (the apply engine is Fable-portable and ships no IDL); and writing a member by re-encoding the node,
setting the member and decoding again (the Python host's route; here it would re-run every decode rule of the kind on
each op, where the table runs the one rule of the member). **To overturn:** change §3.4's reach rule, then the
predicate and the `written` table in `src/Fuaran.UI.Idl/WireShapes.fs`, and regenerate; no hand arm restates either.

**Consequence.** An `UpdateProp` at any of the 34 members, or at `Columns[i].Field`, applies here where it was refused
(`FieldNotFound`, or `PathNotSupportedYet` at the seven kinds whose dispatch wrote no member), and one at
`Button.Tooltip` is refused where it applied. `Introspect` advertises `Columns[i].Field` and no longer advertises
`Tooltip`. The reference host's `proposed` list in `corpus-producers.json` loses those 36 vectors, and the family is
certified here by the shared corpus harness. No public type, member or signature moves: the table is an internal
module and its readers are internal.

## 2026-12-04 — D55: an `UpdateProp` at a member that holds a node or at a closure-typed member is refused with `PathNotSupportedYet`, and at an undeclared name with `FieldNotFound`

**Decided (Phase 2950; WIRE_FORMAT §3.4, the apply-time error mapping).** Section 3.4's rule (Phase 2948) refuses a
top-level `UpdateProp` at an undeclared name, at a closure-typed member and at a member that holds a node, and named
the codes only as "those of the error mapping". The mapping decides the first (an unknown root field is
`FieldNotFound`) and not the other two. Measured on the five codec hosts after Phase 2949: at the 29 excluded members
the hosts answered `PathNotSupportedYet` or `FieldNotFound` member by member (all five `FieldNotFound` at
`Disclosure.OnToggle`, `FragmentDecl.Body`, `FragmentRef.Args`, `Stepper.OnSelect`, `Tabs.OnSelect` and
`Tabs.OnSelectTag`; the TypeScript and Rust hosts `FieldNotFound` at `Modal.Children`, `ScrollArea.Children` and
`Tree.OnSelect`; this host `FieldNotFound` at `Select.OnChangeMulti` and `Tree.OnSelect`), and at an undeclared name
24 of 44 kinds answered `PathNotSupportedYet` on at least one host. **Ruled under the operator's standing approval of
2026-12-03:** a member that holds a node and a closure-typed member, top level or nested, answer
`PathNotSupportedYet`; an undeclared top-level name answers `FieldNotFound` at every kind. Both ruled cases are
declared members, so `FieldNotFound` (whose remedy is another field, or another node that has it) misleads; no value
satisfies either, so `KindMismatch` invites a retry that cannot succeed; `PathNotSupportedYet`'s hint names the
reachable members and its remedy the structural ops, where a node position's edit lives and where `EditNode` of the
whole kind is the only edit of a closure; and it is the code every host already gave a closure-bearing nested
sub-field (`Columns[i].Kind`). **Rejected:** a new code (it would move `ApplyErrorCode`, a public type); `FieldNotFound`
at the ruled cases (a consumer would hunt for a field that exists); different codes for the two ruled cases (both
route the consumer to the same ops). **To overturn:** change the two ruled rows of WIRE_FORMAT §3.4's error mapping
and the codes of the excluded-member vectors in `apply/update-prop-reach-apply.json`; every host reads the table, so
no host keeps a second copy of the ruling.

**Consequence.** This host's top-level dispatch answers `NotSupportedYet` at `Disclosure.OnToggle`,
`FragmentDecl.Body`, `FragmentRef.Args`, `Select.OnChangeMulti`, `Stepper.OnSelect`, `Tabs.OnSelect`,
`Tabs.OnSelectTag` and `Tree.OnSelect`, and the seven kinds it writes no member of (`Custom`, `Drawing`,
`ErrorBoundary`, `Filters`, `Mount`, `Sparkline`, `Switch`) answer `FieldNotFound` at a name the kind does not declare
instead of `PathNotSupportedYet` at every name. No op moves between applied and refused, and no public type moves. The
code at a declared member this host does not reach yet (Phases 2965 to 2968) is unchanged, and `Button.Tooltip`, which
this host applies where the rule refuses it, is left to Phase 2965. A nested `Children[i]` path answers
`FieldNotFound` on all five hosts and is not one of the ruled cases.

## 2026-12-04 — D54: a ReplaceBinding's State default still holding a null is not written, as its Static value is not

**Decided (Phase 2953; WIRE_FORMAT §5 rule 4 and §15.8 rule 3).** A `State` default a `ReplaceBinding` decoded that
still holds a `null` once rule 3 has dropped every member that is or holds one (a `null` array element, at any depth:
`[1,null]`, `[null]`, `[[1,null]]`) is not written at all, and is then no default: the binding is written
`{"$type":"State","key":k}`. This host wrote `"defaultValue":"<opaque>"` there, a string default the author never
wrote, while the Python, Go, Rust and TypeScript hosts wrote none (measured on all five before the change). A default
rule 3 leaves something of (`{"a":null}` as `{}`, `[{"a":null,"b":1}]` as `[{"b":1}]`) was already written alike on
every host, by the op's kept slot at `binding.defaultValue` (D50), and is unchanged. A default that is a JSON string,
`"<opaque>"` among them, is a readable scalar and is written as it was, so the placeholder reading of a default spelled
`"<opaque>"` (ruled 2026-12-01) does not move. **Rejected:** carrying such a default in the kept slot (rule 4 says it is
not written, and the slot holds only what is written); and widening the rule to every in-process `State` default the
writer cannot decompose (a host's own object keeps `"<opaque>"`, rule 11, as under D53).

**Consequence.** The canonical writer asks the decoder's own reading (`JsonDecode.Coerce.staticValue`) of a `State`
default it would otherwise write `"<opaque>"`, and drops the default where that reading is "still holds a null"
(`CanonicalJson.writtenAsCarried`, D53's `staticAsCarried` renamed now that it covers both arms); no public type moves.
A stored `ReplaceBinding` whose `State` default holds a `null` array element re-encodes to different bytes, so its
content hash and op-stream chain move; every other op is byte-unchanged. The kept-member family's
`state-default-op-*` op vectors pin it. The same writer still writes `"<opaque>"` for such a default on a `Filter` or
`Selection` binding, where the other hosts write none; that is not this ruling's, and is reported for its own phase.

---

## 2026-12-03 — D53: a ReplaceBinding's Static value is written as carried, never as `"<opaque>"`

**Decided (Phase 2944; ruled 2026-12-02).** A `ReplaceBinding` does not type its binding, so its `Static` value is
an `obj`. An object or an array the op decoded is now written as carried (WIRE_FORMAT §5, *Inside an op*): re-encoded
canonically, members Ordinal-sorted and numbers in the pinned layout, exactly as §15.8 rule 2 writes a kept value. A
`null` inside it follows §5 rule 4: a member that is or holds a `null` is not written, and a value still holding a
`null` (an array element, at any depth) after that is not written at all, so the binding is written
`{"$type":"Static"}`. `"<opaque>"` stays the form of this host's own in-process object the wire cannot decompose (a
record, a `JVal` boxed as `obj`, rule 11), and is still accepted on decode. **Rejected:** the `"<opaque>"` stand-in
for a decoded value (an op whose bytes do not hold its value cannot be replayed); holding the value in the op's
`KeptMembers` slot at `binding.value`, as D50 holds a structured default (applying the op lands what sits under the
binding in the node, so it would change apply, which this ruling does not touch); and writing only the decoder's exact
shapes (`obj list`, `Map<string,obj>` of floats), which needs a generic type test Fable refuses, so the two pipelines
would write one value differently.

**Consequence.** The canonical writer asks the decoder's own reading (`JsonDecode.Coerce.staticValue`, the reading
D50's carried defaults use) and writes what it returns (`CanonicalJson.staticAsCarried`); no public type moves. An
in-process list or map of readable values is indistinguishable from a decoded one and is written the same way, so
`Binding.Static(Some(box [ 1; 2 ]))` is written `[1,2]`, no longer `"<opaque>"`. A stored op holding such a value
re-encodes to different bytes, so its content hash and op-stream chain move; every other op is byte-unchanged. The
kept-member family's `static-value-op-*` op vectors pin it.

---

## 2026-12-02 — D52: a Switch.on State carrying a default its selector cannot read is written as `on`, not as the compact `stateKey`

**Decided (Phase 2946; D49's ruling 1, ruled 2026-11-30, at one more slot).** A `Switch` writes its `on` State with no
default in the compact `stateKey` spelling (WIRE_FORMAT §3.2). A default the document carried that the string
selector cannot read (a number, a boolean, an object, an array) is no default to the reader but is still written
back as carried (§5), so the binding is written in full: `"on":{"$type":"State","defaultValue":<as carried>,"key":…}`,
the bytes every other codec host writes. A default that is `null`, or that holds only a `null` (`[1,null]`), is no
default and keeps the compact spelling, as a State with none does; a string default was `on` already. The same holds
for a `Switch` kind an op carries (an `EditNode`'s new kind). **Rejected:** keeping the compact spelling and dropping
the default (it destroys what the author wrote, which §5 forbids), and writing the default into a bare `on` object
beside `stateKey` (it does not decode as a binding).

**Consequence.** On this host the decoder's kept-member walk records the default where the generated encoding wrote
the compact spelling (`JsonDecode.writtenCompact`), and the canonical writer writes the binding in full around it
(`CanonicalJson.expandCompact`); no public type moves. A stored tree or op holding such a `Switch` re-encodes to
different bytes, so its content hash and op-stream chain move; every other tree is byte-unchanged. The kept-member
family's `unreadable-default-switch-on-state-*` decode vectors pin it.

---

## 2026-12-02 — D50: an op's payload carries an unreadable default and a kept member under an auto-binding as a node does, and apply reads what it writes by the slot's own rule

**Decided (Phase 2926; D49's rulings, ruled 2026-11-30, inside an op).** Four rulings, which every host follows.

1. **Every position where an op's payload holds a binding carries an unreadable default as written** (WIRE_FORMAT §5):
   an `EditNode`'s new kind, an `InsertChild`'s child, a `ReplaceRoot`'s or `UpdateState`'s nodes, an
   `UpdateAccessibility` record, an `UpdateTooltip` text, an `UpdateProp` value (a rule-12 payload, carried whole) and
   a `ReplaceBinding`'s binding. The last is a position the op does not type, so its default is carried
   structurally: this host holds an object or array default in the op's `KeptMembers` slot at
   `binding.defaultValue`, since its in-process `Binding<obj>` has no spelling for one. **Rejected:** the
   `"<opaque>"` stand-in, which §5 names as a fabrication.
2. **Applying an op reads the value by the slot's own decode rule** (§3.4): a default the rule reads is held typed, and
   one it cannot read is carried into the node as written, never dropped, coerced to the slot's type or refused.
   `ReplaceBinding` reads its binding's default through the slot's decoder when the slot's cast cannot take it, so a
   readable default the cast refused (a number at an integer slot, an options list) is accepted too. **Rejected:**
   refusing the op with `KindMismatch` (an unreadable default is not a type error, §5), and coercing the default to
   the slot's type (`"x"` written back as `"NaN"` or `true`).
3. **§15.8 rule 5 holds inside an op as it does in a node.** An `EditNode`'s new `Form` or `Filters` kind writes a
   field's or chip's `value` equal to its auto-binding, with the object, when kept members sit under it in the op's
   slot, and applying the op lands the members in the node, which writes them.
4. **`FUARAN175` reports nothing for a default an op carries into a node.** It lands at the binding's
   `defaultValue`, the declared member's path, exactly as a default decoded with the node does (D49 ruling 4).

**Consequence.** On this host the change is in the op decoder's walk, the op encoder's `EditNode` and `Batch` arms,
and the apply engine's `UpdateProp` and `ReplaceBinding` arms; no public type moves. A stored op holding one of these
shapes re-encodes, and replays, to different bytes on the hosts that changed. The kept-member family's
`kept-op-*-auto-binding*` and `unreadable-default-op-*` op vectors and its `*-carries-an-unreadable-default*` and
`editnode-writes-a-kept-member-under-*` apply vectors pin it.

---

## 2026-12-01 — D49: a default a slot cannot read is a value, written back as carried; an auto-binding holding a kept member is written as the object it is

**Decided (Phase 2911; ruled 2026-11-30).** WIRE_FORMAT §5's open paragraph, *What the posture does NOT settle*, is
closed, and §15.8 rule 5 decides the auto-binding. Five rulings, which every host follows.

1. **An unreadable `defaultValue` is a VALUE.** A default a `State`, `Filter` or `Selection` binding carries and its
   slot's parser cannot read — an empty or one-ended `DateTimeRange` or `Range` pair, a number where options are typed,
   an object where text is — is written back as the document carried it, re-encoded canonically (§15.8 rule 2's form),
   and resolves to nothing, as an absent default does (§24.8). **Rejected:** (a) dropping it to "no default", which
   destroys bytes the author wrote; (c) substituting the slot's typed placeholder, which declares something the author
   did not — §5 already names that fabrication for an absent default.
2. **The scope is every typed slot**, not the `DateTimeRange` pair alone. **Rejected:** a pair-only rule, which would
   leave `Range` and every other slot divergent. On a typed host one fallback serves every slot, so the wider rule
   costs no more.
3. **`null`.** A default that is `null` stays "no default" (§5, Phase 1656). Inside a carried default §15.8 rule 3
   applies: a member that is or holds a `null` is not written, and a default still holding a `null` array element is
   not written at all.
4. **A carried default is a declared member, not a kept one.** The typed hosts hold it in their host-only kept-member
   slot at the member's own path (this host: `KeptMembers`, recorded by the kept-member walk where the typed decode
   holds no default for a binding the decoder logged as unreadable), so it moves, is replaced and is diffed with its
   node exactly as a kept member is; but `FUARAN175` does not report it (an entry at a `State` / `Filter` /
   `Selection` binding's `defaultValue`, a declared member's path no undeclared member can hold), and §15.8's
   narrow-policy refusal does not reach it. The structural hosts carry it in place and report nothing either.
   **Rejected:** a public type change to carry the raw value (a new member on a node or a binding), which no host
   needs.
5. **A control `value` equal to its auto-binding is written, with the object, when kept members sit under it** —
   a form field's as `{"$type":"State","defaultValue":<placeholder>,"key":<id>,…}`, its declared default written with
   it, a chip's as `{"$type":"Filter","name":<n>,…}`. A bare `{"$type":"State","key":<id>}` declares no default, is
   not the auto-binding, and is written as itself. **Rejected:** writing the form field's object as a bare `State`
   holding the member, which drops a declared default and names a binding that resolves differently.

**Consequence.** A stored tree or op holding an unreadable default, a kept member under an auto-binding value, or a
bare `State` at a field's own key re-encodes to different bytes on the hosts that changed, so its content hash and its
op-stream chain move there; a tree holding none of them is byte-unchanged. On this host the change is in the decoder,
the auto-binding collapse and the validator; four of this repository's stored malformed-recovery emissions carry a
`Filter` default spelled `{"start":…,"end":…}` and now keep it, so the decoder-parity baseline was re-recorded. The
kept-member family's `unreadable-default-*`, `kept-auto-binding-*`, `dropped-null-in-a-rows-default` and
`bare-state-at-the-field-key` vectors pin it.

---

## 2026-11-30 — D48: a curve's knots are its value, held to `Interpolate`'s rule where they are visible, and read by a pipeline through a named list parameter

**Decided (Phase 2755, on the operator's ruling of 2026-11-29 admitting `FormFieldKind.Curve` as proposed).** Five
rulings on how the curve input's value is spelled, refused and read, which every host follows (WIRE_FORMAT §3.6.39).

1. **The value is the `Interpolate` literal's own `knots` shape**, `[[x, y], …]`, in the document's order. **Rejected:**
   the flat `x0, y0, x1, y1, …` cells the compute layer's list environment holds — that is the seam's shape, not an
   author's, and a flat list hides the pairing an emitter has to get right.
2. **The knot rule is the compute layer's, word for word, and each half is held where the value is visible.** Decode
   refuses a `Static` literal that is no knot list (`WRONG_TYPE` at the value slot, whatever member is at fault: a
   member that is not a pair is the same mistake as two knots out of order); the authoring validator (FUARAN179) and
   the submission floor re-state it; the controls clamp every move. A knot outside the declared scales is a property
   of the value (FUARAN180 and the floor), never a decode refusal — `Rating`'s split. **Rejected:** a type error at the
   offending element, which would give one rule two paths and two codes.
3. **The scales are required and are refused at decode when they are not scales**, `WRONG_TYPE` at `x` or `y`: a
   control with no extent cannot be drawn (`Rating.max < 1`). They reuse the `RangePair` record. **Rejected:** scales
   inferred from the knots, which move under the reader's drag.
4. **A pipeline reads the value through a NAMED LIST PARAMETER**, `InterpolateParam` (route (ii) of the walk). The
   resolver binds an array of `[x, y]` pairs as the flattened cells, through the same list environment and
   substitution `InParam` uses; any other array of arrays keeps the "non-scalar value" refusal. **Rejected:** a second
   substitution mechanism, and substituting into a literal by convention (route (i)'s variant).
5. **`method` is spelled as `Interpolate`'s `kind` tags** (`linear`, `step`, `monotoneCubic`) and omits at `linear`,
   so the drawn curve and the computed one name one method one way.

**Consequence.** The compute pin moved to 0.50.1 in the same change. Hosts that do not yet evaluate `Interpolate`
decode and render the control; the parameter-form refusal (`InterpolateBound`'s `TypeError`) reaches them with the
evaluator.

---

## 2026-11-29 — D47: the style ops, the hand-decoded positions, the hosted slot and a re-spelled object, for a kept member

**Decided (Phase 2893, ruled 2026-11-29; it extends D45 and D46).** Four rulings on where D45's kept member is kept,
and the three choices this host made to keep it there.

1. **The style ops.** `UpdateStyle` writes the declared member `style`, so it replaces the kept members under `style`
   with those its value brings. `PatchStyle` writes declared members inside `style`, so the node's kept style members
   stay, also when the patch returns every declared member to its default; a member its payload carries undeclared
   stays on the op (the op re-encodes it) and applying the op moves it onto no node. **Rejected:** merging the
   payload's kept members into the node's style, which moves a member off the object it was read from.
2. **The hand-decoded positions are ordinary positions.** An object that a host's own codec decodes against a closed
   table is kept like any other, though `idl.json` types its member `hosted`: a `Binding` or `TextSource` case in a
   form-field or filter `value` (and a `Local` binding's `flushOn`, `codec` and `initialFrom`), an `I18n` argument
   written as a binding, the `Static` option, source and suggestion rows and their labels, and a `Range` or
   `DateTimeRange` value, bare or bound. **Rejected:** treating every `hosted` member as a hosted slot, which would
   let a host drop a member on a UI-owned object because of how one host's generator spells its codec.
3. **The hosted slot is the column codec's whole `Transform` and every expression.** The pipeline and every stage in
   it, the columnar source and schema, the `Expr` binding's expression and every `Expr` node and cell value are
   decoded by the column codec that owns them, and keep its rule. No UI host changes there; keeping inside them is
   that codec's change, with its vectors.
4. **A re-spelled object is the same object.** A bare `Grid` layout canonicalised to `Auto` keeps its undeclared
   member on the `Auto`.

**This host's choices.** (a) The declared-member table (D46) walks a `hosted` member whose `wire` names a type as that
type, and a generic union applied to an argument that holds objects (a `Binding` of `SelectOption` or `MapMarker`
rows) as its own entry, named by the union and the argument; the generated `Shape` type, `idl.json` and
`Generated.fs` are unchanged. (b) The three `hosted` positions `idl.json` carries as `json` and this host's codec
reads against closed tables (`Range.value`, `DateTimeRange.value`, a `TextSource.I18n` argument) are named in one
private table beside the decoder's walk. **Rejected:** typing them in `idl.json`, a vocabulary change beyond this
ruling. (c) The re-encode writes a kept member whose enclosing record the generated encoding omitted at its default,
creating the record at its ordinal place; an absent union case is not created, since it has no default spelling.

**Consequence.** WIRE_FORMAT §15.8 names all four rulings. The corpus pins the style rows, the two style ops and a
`FragmentDecl` body (whose node this host had not written its kept members back to) in `kept-member/`; the
hand-decoded positions and `Grid` to `Auto` are pinned on this host and the Go host by the every-position test over
the `nodes/` fixtures, and join the corpus when every host keeps them.

## 2026-11-28 — D46: what a member is declared on is read from a table generated from `idl.json`, and an op's kept members ride beside it

**Decided (Phase 2880, building D45).** Two choices the build of D45 needed and the design did not name.

1. **The declared-member table.** The decoder keeps a member when its object's shape does not declare it and no
   decoder read it. The read log alone over-keeps: many kinds are decoded through the generated layer, which records
   no reads, so every member of theirs would look unread. So the declared members of every object shape (the node
   envelope, each kind, each record, each union case and each op) are a second artefact generated from `idl.json`,
   `src/Fuaran.UI.Ops/WireShapes.fs`, rendered by `src/Fuaran.UI.Idl/WireShapes.fs` under `FUARAN_REGEN` and
   drift-checked by `Fuaran.UI.Idl.Tests`, as `Generated.fs` is. The table speaks for the declared spelling and the
   read log for this decoder's own lenient spellings, which the IDL does not list. **Rejected:** a hand-kept list
   beside the decoder, which would drift from the vocabulary it restates; and asking the code generator to emit the
   table, which would be a generator change and release for a fact this repository can render itself.
2. **The op's slot.** `TreeOp` keeps its shape. A decoded op's kept members ride in `KeptOp` (`Op` and
   `KeptMembers`), filled only by `JsonDecode.decodeOpKept`, written by `CanonicalJson.encodeOpKept`, applied by
   `Apply.applyKept` and produced by `TreeOpDiff.diffKept`. The existing entry points are unchanged in signature: they
   carry an empty op slot, while a node's own kept members travel with the node everywhere. **Rejected:** a field on
   every `TreeOp` case, which breaks every pattern and construction of the union for a slot most callers never fill.

**Consequence.** A new member in `idl.json` regenerates the table with `Generated.fs`, so it is declared the moment
it is admitted. A caller that replays ops through the hash chain and must reproduce a producer's op bytes decodes with
`decodeOpKept` and re-encodes with `encodeOpKept`. The op-stream envelope codecs take an injected `TreeOp` codec
today, so an envelope decoded through them carries the nodes' kept members and not an op's own; routing them
through the kept pair is a change to those codecs, not made here. **Amended (Phase 2888, D67):** each envelope
codec now has a kept path beside its plain one (`StreamEntry.decodeKept` / `encodeKept` / `chainHashKept` /
`coreWitnessKeptWith`, `DagWire.decodeRecordKept` / `encodeRecordKept`, `Teleport.decodeKeptWith` / `encodeKept`,
`OpJsonCodec.decodeOpKept`), which reproduces a producer's op bytes; the plain paths still drop an op's own member,
and so do the record types that hold a bare op (D67's *What stays*).

## 2026-11-28 — D45: an undeclared member is kept on its object, canonically, in every identity, and behind every gate

**Decided (Phase 2879, ruled 2026-11-28).** A member that a kind does not declare is kept on re-encode, on every
host and every kind. This entry records how. The design is
[`design/undeclared-member-preservation.md`](design/undeclared-member-preservation.md): the options, the measured state
of the five hosts, and the cost on each. Each of its four recommendations was accepted as written.

1. **Carriage.** A kept member belongs to the JSON object it was read from. It travels with that object, it is
   replaced when that object or an enclosing one is replaced, and it never moves onto another object. Python and Go
   hold it in their existing structural map. The reference, TypeScript and Rust hosts hold one host-only slot per
   `Node`, keyed by the member's path inside the node and stopping at child nodes, and one per decoded op. No record
   or case changes shape. The slot's type has no public way to add an entry, so the typed authoring surfaces stay
   closed.
2. **Canonical form.** A kept member sorts among its object's declared keys by §2 rule 2's ordinal order. Its value is
   re-encoded canonically under rule 12, never copied verbatim, so canonical input re-encodes to the producer's
   bytes on every host. A member whose value is or holds `null` is dropped. It is neither refused nor written back.
3. **Identity.** A kept member is part of the canonical encoding, so it counts in the content hash, the op-stream
   chain, the teleport and attested-document digests, the diff and structural equality. No op names one. A change
   confined to kept members lowers to `EditNode` when the member is inside the kind. When the member is on the node
   envelope, it lowers to `RemoveNode` then `InsertChild` at the same index, or `ReplaceRoot` at the root.
4. **Gates.**
   - The default decoder keeps an undeclared member and never refuses one.
   - The enumerated refusals stay refusals: the near-miss sets, the `Print` arm, retired members and the closed
     artefacts.
   - Under any kind admission policy narrower than admit-all, a kept member whose value contains a
     `$type`-discriminated object at any depth is refused with `KIND_NOT_ADMITTED` at the member's path, and the
     refusal is logged. Plain values are kept.
   - Validators judge declared content only. The authoring-facing validator reports each kept member as a warning,
     never an error, under one new warning code.
   - No edit writes or names a kept member. An op that replaces a declared member replaces the kept members inside
     it, and `RemoveNode` removes the node's.

**Why.** An added optional member is the commonest way the format grows. Dropping it on an older host is silent data
loss and a changed hash. It also breaks the attested-document digest, which §26.2 recomputes by decode then re-encode,
whenever a document crosses between a host that keeps and a host that drops.

**Rejected.**
- **A slot on every record and case on the typed hosts.** It changes nothing the vectors can observe, and it breaks
  every record literal and positional match for every consumer.
- **Keeping the parsed document beside the tree.** The copy goes stale at the first op.
- **Verbatim re-encoding.** It puts non-canonical bytes inside a canonical encoding.
- **Excluding kept members from identity.** Every chain and signature would split between a host that declares the
  member and one that keeps it.
- **Ignoring kept members under a policy.** A hidden node would pass a policy-checked host to a consumer that
  declares the member.
- **Dropping every kept member under a policy.** Silent loss.
- **The narrower rule (keep only when the reader is behind the document's declared version).** It is not available:
  an added optional member takes no profile step (§15.4, Phase 1670), so a reader is never behind for one.

**Consequence.** Phase 2880 implements this on all five hosts and in the specification. The vectors go in a corpus
family of their own, demanded of each host as it declares the family covered, beginning with
`lenient-2536-text-field-shaped-as-node`. Phase 2880 also reconciles §2.1, §15.3, §15.4 and §31.7 to keep, and closes
the open note in 3.6.38. Keeping makes §15.4's optional-field row true; today four hosts falsify it. Until a host
adopts, it keeps its present behaviour: the reference, TypeScript and Rust hosts drop at every position, Go keeps on
node kinds only, and Python keeps on kinds and form fields.

---

## 2026-11-27 — D44: the certified fragment library is offered to Fable consumers

**Decided (Phase 2874).** `Fuaran.UI.Fragments` ships its F# sources under `fable/`, as `Fuaran.UI` and
`Fuaran.UI.Telemetry.Default` do, and no longer declares `<FableDotNetOnly>`. This supersedes, for this package, the
standing answer Phase 2128 recorded when it made `FablePackCheck` require every Fable-reachable package to ship its
sources or say why not: the library was declared .NET-only, and whether to offer it to Fable consumers was left as
"a decision of its own". This is that decision.

**Why.** A Fable consumer reads a package without `fable/` sources as a compiled assembly, so a browser client could
not use one certified fragment from published packages, the public gallery among them. The alternative a page is
left with is copying the builders, which certifies nothing: the copy drifts from the library the corpus pins and no
gate sees it. The library references only `Fuaran.UI` and `FSharp.Core`, both already source-shipped, and uses no IO,
reflection or regular expressions, so offering it costs only what every client-tier package already pays.

**What holds it.** The Fable stage's derived portability set picks the project up from its `fable/` content item with
no list edited, and compiles it under its own properties. The law harness (`tests/fable-laws/FragmentsLaw.fs`, law 15)
builds every `Stdlib.all` declaration and example, the bound examples, the parameter panel, the scenario comparison and
the refinable table materialised and built by their typed builders, and `refinedPipeline` over a sorted, filtered and
paged view with the rows it evaluates to, and prints their canonical wire bytes; the stage compares the .NET and Node
outputs line for line. `FablePackCheck` needs no change: a source-shipped package is honest when it declares no
`<FableDotNetOnly>` and every project it references ships sources, which `Fuaran.UI` does.

**Rejected.** Keeping the library .NET-only and shipping a separate Fable package: two packages of one library would
certify one and distribute the other. Offering it without a law: a compile proves the library transpiles, not that a
browser builds the tree the .NET certification measured.

**Consequence.** A later change to the library is held to the Fable stage as well as the certification suite: a
construct Fable cannot lower, or a fragment whose output differs under Node, fails the gate. `Fuaran.UI.Design`, which
references the library, stays .NET-only for its own reason (it renders through the server renderer).

---

## 2026-11-27 — D43: a declared direction keeps the node's alignment and its tile's layout; a bound node's `auto` alignment is not reachable from the stylesheet

**Decided (Phase 2867).** Three rulings on WIRE_FORMAT's declared direction (rules 1 and 5), one entry.

1. **The reference stylesheet takes back the alignment a `dir` attribute implies.** `dir` decides which edge
   `start` names, so a node declaring `ltr` inside right-to-left prose used to start-align to the left while
   its neighbours aligned right, which rule 5 forbids ("not a text alignment"). Three rules answer it:
   - The `.fuaran-dir-ltr, .fuaran-dir-rtl` rule sets `text-align: match-parent`. The `-webkit-` spelling
     comes first, because Chromium parses no other; Firefox and Safari 15.4+ parse the standard one. So the
     node and every descendant that inherits its alignment resolve against the parent's direction.
   - A descendant carrying a `dir` of its own, such as a bound leaf's Phase-1114 `auto`, resolves `start`
     against that direction, as it does undeclared, instead of inheriting the physical edge `match-parent`
     computes. The rule has no specificity, so any sheet rule that aligns the element wins. It states
     `start`, so under an ancestor aligned `center` or `justify` such a descendant starts instead of
     inheriting that value. CSS cannot carry an inherited keyword past a computed physical one.
   - The outermost declared node records the surrounding direction's physical edges as
     `--fuaran-dir-context-start` / `-end` (read with `:dir()` on its parent). Every rule in the sheet that
     names `start` or `end` is written `var(--fuaran-dir-context-start, start)`: the context edge inside a
     declared subtree, the logical value everywhere else. An undeclared document is unchanged.

2. **On a kind with a label and a value (Fact, LabelValueRow, Metric), the declared direction lands on the
   value's run, and the stylesheet puts it there.** Rule 1 places the declaration on "the element that
   carries the node's run". WIRE_FORMAT states the member as one VALUE's own base direction. On the wrapper,
   `dir` also re-directs the tile: measured in Chromium 131, a Fact declaring `ltr` in a right-to-left
   document packed its value and icon to the left, and a label-value row swapped its label and value sides.
   So, per kind:
   - The declared wrapper takes its context's direction back. An author `direction` overrides the `dir`
     attribute's mapping, while `:dir()` still reads the attribute.
   - The value's own run element carries the declared direction and the isolation.

   Measured against undeclared twins in both directions, every part of all three kinds sits where it sits
   undeclared, and the value run computes the declared direction, isolated. **The trade-off:** the sheet
   now restates, per kind, which child is that kind's run. A new label-and-value kind, or a change to which
   element carries a value, must be added beside them. `RenderObligationTests` pins the three by the
   renderer's own class constants, so a renamed run class goes red. The alternative is the renderer emitting
   the declaration on the run element in every host (Phase 2869). That would make the per-kind rules
   obsolete, and they are removed when it lands.

3. **A declared BOUND node aligns with its context, not with the content-resolved direction it has
   undeclared, and no stylesheet can do otherwise.** Undeclared, a display leaf with runtime-bound text
   carries `dir="auto"` (D6, `Accessibility.bidiAttributes`), so it aligns by its first strong character. A
   bound Latin identifier aligns left in a right-to-left document. A declaration replaces `auto` with the
   declared direction on the same element, and the renderer then emits identical markup for a bound and a
   literal node with the same text. Undeclared, those two nodes align differently: content-resolved for the
   bound one, context for the literal one. One stylesheet rule over identical markup cannot reproduce both,
   so the sheet takes the context reading. It is the one the literal and composite cases need.

   Measured in Chromium 131, a declared bound Latin `ltr` leaf in a right-to-left document now aligns right,
   where undeclared it aligned left. A declared bound Hebrew `rtl` leaf in a left-to-right document aligns
   left, where undeclared it aligned right. **This is a change from before Phase 2867.** Then a declared
   bound node aligned by its declared direction, which matched its undeclared rendering whenever the
   content's first strong character agreed with the declaration.

   Making it reachable is renderer work: the wrapper keeps the Phase-1114 posture and the declaration goes
   on the run (Phase 2869). That phase has to answer one more thing. A `dir="auto"` wrapper's resolution
   skips any descendant that carries `dir`, so once the run carries the declaration, the wrapper no longer
   resolves from the value's characters.

**Rejected.**

- **A generic reset of the wrapper's `direction` with the declaration re-stated on text-bearing
  descendants.** CSS cannot tell a layout container from an element holding mixed inline text, so a rule
  over every declared node breaks rule 1 for any node whose own text sits beside inline children. The
  per-kind form in ruling 2 avoids that, because the sheet already knows each kind's value element by
  class.
- **Per-kind counter-mirroring** (`row-reverse`, physical `justify-content`) under a declared wrapper. It
  restates every composite kind's layout a second time and gets it wrong when the kind's layout changes.
  Giving the wrapper its context direction back restates nothing but which element is the run.
- **Physical alignment (`left` / `right`) on the declared node.** It assumes the context was `start`; a
  node inside a centred region would lose its centring. `match-parent` keeps whatever the parent had.

**Consequences.**
- All three rulings ship in this phase, in the canonical sheet and every tier's byte copy.
- A declared generic container still lays out its own descendants (a table's columns, a stack's logical
  margins) in the declared direction. That is the direction's inheritance, which rule 5 leaves to the
  receiving surface; only alignment is taken back for it.
- In an engine with no `:dir()` (Chromium before 120, December 2023; Firefox has had it since 49 and
  Safari since 16.4), the context-edge and per-kind rules do not apply: explicit `start` / `end` rules keep
  the logical value, and a label-and-value tile keeps the mirrored layout.
- The context is read from `dir` attributes. A host that sets the document's direction with CSS `direction`
  alone, rather than `dir` on `<html>` as D6 asks, gets the logical fallbacks.

Roadmap: [Phase 2867](../../roadmap/phases/2867-a-declared-direction-keeps-the-nodes-alignment.md).

---

## 2026-11-26 — D42: the model summary is an F# authoring form until every corpus host decodes `fit` and `predict`

**Decided (Phase 2754).** The model summary ships as `Stdlib.modelSummaryOf` in `Fuaran.UI.Fragments`, a builder
beside `scenarioComparisonOf` and `refinableTableOf`, and NOT as an entry of `Stdlib.all`. Its views read a `Fit`
step's `Coefficients` and `Summary` tables and a `Predict` step's scores, and it computes no figure of its own.

**Why not an entry.** An entry of `Stdlib.all` is emitted as two `node-round-trip` fixtures in the shared corpus.
Every host decodes those fixtures, the pipeline inside them included. The `fit` and `predict` verbs are in the
.NET reference's codec (Fuaran.Compute). They are not in the TypeScript host's (`decodeTransformCore` refuses any
verb past `except`) or the Python host's (`unknown Transform`), and WIRE_FORMAT names neither verb. A
`model-summary` entry would therefore put a fixture in the corpus that two of the three corpus hosts refuse. The
phase was accepted on the premise that the two steps were usable on the wire. On .NET they are; across the corpus
hosts they are not.

**Rulings.**

1. **The interval follows the step's own rule.** The `Predict` step states a prediction interval for the gaussian
   family under the identity link only. The summary asks for one there, asks for a confidence interval for the
   mean everywhere else, and names which it drew (`Stdlib.modelIntervalKind`).
2. **The fit chart is a `Scatter` joined by `pathField`.** It is not a `Line`. The scatter arm's x axis is linear,
   so the fitted line keeps the predictor's spacing. The interval channel (D39) reads one series, so the observed
   response is not drawn beside the fitted values.
3. **A refusal is shown in place, in the step's words.** Each view's `onError` state renders the payload the
   resolver hands it, which is the step's `EvalError` as the evaluator prints it. The payload is a string, so the
   error's case does not cross the renderer seam, and `onError` is an in-process closure. A wire tree therefore gets
   the renderer's generic placeholder for a refused source, not the refusal.

**Rejected.** Shipping the entry with fixtures that only the .NET host round-trips. The corpus is the contract every
host certifies against, so a fixture one host emits and two refuse is a red gate moved onto the other hosts.
Expanding the fit into pipeline steps the hosts do carry, as Phase 2752 expands a defined function, is also
rejected: no composition of those verbs is a least-squares or IRLS fit.

**Consequence.** The library stays at eleven entries, under D41's bound of twelve. The twelfth, `model-summary`,
waits for a phase that gives the TypeScript and Python pipeline codecs `fit` and `predict`. That phase then adds the
entry, its typed holes (the source, the fit specification and the plotted predictor) and its fixtures over a
gaussian and a non-gaussian fit, and it reads this entry first.

---

## 2026-11-26 — D41: the certified fragment library holds at most twelve entries, and each of the eleven earns its place

**Decided (Phase 2753; bound ruled 2026-11-26).** The library suite's size check is a tripwire: past its bound it asks
for a second look at whether every entry earns its place. Phase 2753 adds an eleventh entry and the bound was ten.
This is the second look. The bound moves from ten to twelve, and the size check now reads 6 to 12.

Each entry composes shipped kinds and names a shape that consumer screens otherwise re-derive by hand:

1. **`labelled-metric-row`**: the smallest read-only composite, a label beside its figure, which every summary uses.
2. **`kpi-strip`**: a dashboard's top band. Its per-figure format, trend and polarity holes replace one hand-built row
   per screen.
3. **`filter-bar`**: chips bound to their own filter keys, the control side of every filtered view.
4. **`confirm-action-pair`**: a confirm and a cancel that write one declared key; the smallest state-writing composite.
5. **`empty-state-panel`**: the nothing-to-show card whose call to action is a slot, so the action stays the caller's.
6. **`section-header`**: an eyebrow over a title at a chosen level, the most repeated heading shape.
7. **`metric-card`**: one headline figure with its qualifying caption.
8. **`loading-placeholder`**: skeleton rows of a bounded count, the shape a list takes while its query is in flight.
9. **`parameter-panel`**: controls that write the filter keys a pipeline's parameters read, the input side of a what-if.
10. **`scenario-comparison`**: one model under two parameter sets with the difference computed by the pipeline. Models
    get this wrong by computing figures themselves.
11. **`refinable-table`**: a grid whose sort, page and membership filters are its view, restated as one substituted
    pipeline that a host can store and re-apply.

**Why twelve.** The fragments that present data and computation were accepted as three, a pair (Phase 2752), this table, and a
model summary (Phase 2754). Twelve holds that set with no slack. A thirteenth trips the check again, and that is
where the next second look belongs.

**Rejected.** Removing the bound: a curated set with no ceiling stops being curated. Folding an entry into another to
stay at ten: `parameter-panel` and `scenario-comparison` compose but each is used alone, and the table shares no
holes with either.

**Consequence.** A consumer that pinned the library's size sees eleven entries now, and twelve after Phase 2754.

---

## 2026-11-25 — D40: a `$type` is read in the family its position names; one tag may name a node kind and a form field

**Decided (Phase 2536; ruled 2026-11-25).** WIRE_FORMAT.md §11.4 required the `NodeKind` and `FormFieldKind` tag
sets to stay disjoint, and this host's emitter-acceptance leg asserted that no tag was in both. Phase 2536 adds a
running-text node named `Text`, and `Text` is already the text-input form field (and the plain cell kind of a
`DataGrid` column). The ruling: the node kind keeps the name `Text`, and §11.4 is positional.

1. **A `$type` is read in the family its position names.** A node position reads the node kinds; a `Form`'s
   `fields[]` and a `Filters`' `items[]` read the form-field kinds; a column's `kind` reads the cell kinds. The
   families are separate namespaces, so one tag may name a member of each.
2. **A profile declares each family apart, and one family grants nothing in the other.** A revision whose
   `formFieldKinds` holds `Text` and whose `kinds` does not refuses a document carrying a `Text` node, and the
   reverse. The disjointness assertion is replaced by that test, over two revisions declared inside the test,
   never in the manifest: a declared lineage carries the §15.6 commitment, and a test fixture must not.
3. **The corpus pins the reading on every codec host.** `nodes/text-beside-text-field` holds a `Text` field
   beside a `Text` node in one tree; `reject/reject-text-node-shaped-as-field` is a node-position `Text` written in
   the field's shape, refused `MISSING_FIELD` at `$.kind.text`. All five codec hosts agree on both.

**Why.** Positions already decided every reading: no decoder on any host resolves a `kind.$type` without knowing
which family its position reads, and the subset check already classified controls by position (§11.4's leg
reads a control's tag only inside `fields[]` and `items[]`). Disjointness protected only the self-identification
of a bare `{"$type":…}` fragment read with no position, which no consumer does. The name is the one models reach
for: a sampled stored emission wrote `{"$type":"Text"}` at a node position, refused `WRONG_NODE_KIND` while no node
kind had the name; it now reads as the node kind missing its words.

**Rejected.** Renaming the node kind (`Paragraph`, `PlainText`, `Prose`): `Paragraph` implies a block `<p>` where
the kind is an inline container, and every rename leaves the emission above a miss. Renaming
`FormFieldKind.Text`: a breaking wire change to a field every stored form carries.

**Consequence.** One tag, three families, and a near-synonym pair on the confusion axis: the `Text` node against
the `Text` field, beside the `Text` node against `Markdown`. Both deltas are named in the charter record
(`VOCABULARY.md`, the running-text cluster) and measured on the next evaluation run. **Recorded open:** a `Text`
field written in the node's shape (carrying `text`) is read as the field on every host, but what its re-encode does
with the member it does not declare is answered two ways across the hosts (dropped on four, kept on one), on every
kind and not only this one; that vector is withheld until §2 rule 2's re-encode is ruled on.

---

## 2026-11-22 — D39: a mark channel is an optional field of the one `Chart` kind; orientation and facets are layout, not channels

**Decided (Phase 2654).** A CHANNEL names a column of the chart's rows that a mark reads besides its x and its value:
an `interval` (`ChartInterval`: `low`, `high`), a `sizeField`, a `sortBy` (`ChartSort`: `field`, `direction`), a
`pathField`, and the `ChartAnnotation.ReferenceLineX` address. Each is an optional member of `ChartSpec`, omitted
when absent, so every pre-2654 document and golden is byte-unchanged. The normative rules are WIRE_FORMAT §3.6.37.
Seven rulings follow; 2656's charter walk argues against the first.

1. **What is a channel and what would be a kind.** A channel adds a dimension to a mark the kind already draws,
   and leaves the kind's geometry otherwise alone: an error bar qualifies a bar or a point, a size scales a point,
   a path joins points that are already drawn, an order permutes rows the arm already lays out, a vertical line is
   an annotation at an address the axis already has. A KIND is the line a channel cannot cross: a new mark (a
   funnel's trapezoid, a waterfall's floating step, a dumbbell's paired dot), a new axis arrangement, or a new
   reading of the rows (a slope's two columns as two times). The test is whether the arm's own geometry is still
   the picture with the field removed; when it is not, the field is a kind in disguise and belongs in 2656.
2. **Orientation and facets are not channels of this phase.** Both are LAYOUT: a horizontal bar transposes the
   frame (the category axis, its label fitting and tilt, the value ticks, the data labels and every annotation move
   axis), and a facet grid replicates the frame per facet under shared scales. Neither adds a dimension to a mark.
   They are left to a successor phase that owns the frame (the existing `Orientation` enum is the vocabulary
   `orientation` will reuse); nothing of them is on the wire, so no member is admitted ahead of a lowering.
3. **Combination rules are named refusals, and a lowering handed one anyway NEUTRALISES it.** A channel on a kind
   that does not read it is `FUARAN172` (`ChartChannelKindUnsupported`, naming the channel and the kinds that read
   it); an interval over other than one series is `FUARAN173`; an order on a temporal axis is `FUARAN174`; an
   x reference line on a temporal Scatter is `FUARAN139`'s axis mismatch (`EventMarker` is the date address). The
   lowering of such a chart is byte-identical to the chart without the channel: Phase 882's treatment of `xScale`
   on a Pie, and three corpus vectors pin it. Every column a channel names is grounded like a series (`FUARAN086`)
   and read as a number (`FUARAN087`), the 2568 grounding path, not a second one.
4. **The interval belongs to one series.** It names one low and one high column, so it is read only where
   `yFields` names exactly one series. On the per-datum arms (Bar, Scatter) it is an error bar in the axis ink
   after the mark; on the series arms (Line, Area) it is a translucent band in the series colour behind the series.
   A backwards pair is drawn between its two values (an interval is unordered data, unlike an authored range band,
   whose backwards pair is an authoring mistake that FUARAN141 refuses).
5. **The size is area, with a floor.** Above `ScatterMinRadius` a point's area is proportional to its size value,
   the largest drawn taking `ScatterMaxRadius`; radius proportional to value overstates large values
   quadratically. A size key (a legend of bubble sizes) is not drawn; the summary names the size column.
6. **The gap and withheld rules hold on every channel (D38).** A missing low or high end draws no interval; a
   missing or negative size draws no point; a missing sort key sorts last in source order; a missing path order
   takes the row off the path. A WITHHELD row reads no interval and no size, its sort key is treated as missing
   (its position must not say what its value is), and its point, absent, BREAKS a path rather than being joined
   across: the path order is a position and is still read, so a withheld season is a visible break. The AG adapter
   strips a withheld row's interval ends and size with its series values (`Charts.withheldValuesRemoved`, which since
   D99 keeps only what says where the row was drawn).
7. **The heatmap reads no channel.** Its row and value fields are the grid; an interval, a size, a path and an x
   reference line have no mark there to qualify, and a declared order would fight the grid's own row and column
   order. Each is refused there by FUARAN172.

**Rejected.** Per-series intervals (a list of `{ series; low; high }`): no consumer asked for it, and one interval
per chart is the smallest correct change. A text sort (ordering categories alphabetically): the source already
supplies an order, and a numeric key keeps every host's comparison identical. Mapping the channels onto AG Charts:
the community package has no error bar, and its bubble and cross-line series are a mapping of their own; the AG
path draws the declared order and declares the rest as gaps.

## 2026-11-22 — D38: a withheld value is declared by a flag column the chart names; a missing value is a gap, never a zero

**Decided (Phase 2809).** A chart fed from governed data meets three kinds of value: a **released** one; an **absent**
one (no records, or a pair that does not occur); and a **withheld** one, where a disclosure gate suppressed a value
that does exist. Until this phase the language could not say the third, and the shipped arms said the first instead:
the lowering read a missing or non-numeric cell as `0.0`, so a missing bar was drawn at height zero, its tip read a
zero and the summary counted it as data. For a withheld value that is the one reading that is certainly false. Six
rulings follow.

1. **The charter walk: a declared field, not a cell marker.** `ChartSpec.withheldField` (optional) names a column of
   the chart's rows. A row whose cell in that column is the boolean `true` is WITHHELD: every series value of that row
   is withheld, whatever its own value cells hold. Any other cell (`false`, empty, absent) leaves the row to its
   values. The rejected alternative was a cell-level marker: a sentinel in a value column (a reserved string, a
   tagged object). A sentinel in a value column is a value. It needs a reserved spelling every host decodes alike,
   it collides with real data that happens to spell it, and it turns every value reader into a three-way reader. A
   flag column is ordinary data a gate already produces beside its value, and the chart only has to be told which
   column it is. The withholding is per ROW because the consumer's unit of suppression is the row (a bin, a
   category, a cell of a heatmap, which is one row per cell): a row's series withheld one by one would need a flag
   per series, and nothing asks for it yet.
2. **A value is PRESENT or it is MISSING, on every arm.** Present is a finite number, an exact decimal the float
   range holds, or a boolean (read 1/0, as the heatmap arm and FUARAN087 already read it). Everything else is
   missing: an absent key, a null, a text, a date, a non-finite number. One reader decides it for every arm
   (`presentValueOf`, which the Heatmap arm's own reader of the same rule folded into).
3. **A missing value is a gap.** No bar, no point, no wedge; a Line or an Area breaks into the maximal runs of
   consecutive present points, and each run draws exactly as a whole series drew before. A missing or withheld
   value adds nothing to a stack's running sum, to the value domain, to a pie's total, to the peak or to a data
   label, so every domain is computed from present values only. On a Pie a missing category draws no wedge and no
   legend entry: a `0%` entry would be the zero this ruling removes. This changes the geometry of an input the
   shipped arms drew wrongly, so it is recorded as a **correction**, not a redesign; the one golden that exercised
   it (`derived-series/derived-mixed-columns`, an empty `orders` cell) is re-cut.
4. **A withheld value draws a placeholder that implies no value.** An outlined, unfilled square of
   `ChartStyle.WithheldMarkSize`, centred on the value axis's zero line, inked like the axis (`currentColor` at the
   axis opacity, so it is theme-invariant and never reads as a series colour). A grouped bar's placeholder spans
   its own bar slot; a stacked bar's slot is split evenly between its series; on a Line, an Area or a Scatter the
   series' placeholders sit side by side, centred on the datum's x. Each carries the datum's own mark identity
   (`series|category`, so a click resolves the row) and the tip `series · category · withheld`, with no number. On
   a Pie the placeholder is the category's legend swatch, outlined, and its entry reads `name (withheld)`; the
   shares are of the released total. A Scatter row whose x is missing has no position and draws nothing.
5. **The summary says so.** After the peak clause, `1 value withheld` or `<k> values withheld`, where `k` is the
   withheld rows times the series count, under the summary's existing caps. A chart with nothing withheld gains no
   clause, so every pre-2809 summary is byte-unchanged.
6. **The validator grounds the declaration.** A `withheldField` naming a column the chart's source does not produce
   is FUARAN086 (`ChartFieldUngrounded`), the rule every other chart field already answers to. One naming a
   decidable column that is not boolean is FUARAN171 (`ChartWithheldFieldNotBoolean`): a text column spelling
   "yes" would never withhold anything, silently. FUARAN087's message no longer says the lowering reads a
   non-numeric cell as `0.0`; it draws a gap, so such a series draws nothing.

**Rejected.** Drawing a withheld value at a fixed height, or at the category's mean, or at the axis floor: each is a
number the data did not state. Counting a withheld value in a stack at zero while drawing a placeholder: a stack is a
sum of what is shown. A per-point marker on a Line run of one point: a run draws as a whole series drew, so an
isolated present point is a one-point polyline exactly as a one-row Line chart is today. Point markers on a line are
their own question, and making them is not this phase's.

**Consequence.** A chart over gated data can no longer misstate a suppressed value as zero, and a chart with neither
a missing nor a withheld value lowers to the bytes it did. The data-table alternative (Phase 2776) lands second and
shows a withheld cell as "withheld". The Heatmap arm draws its withheld cell in Phase 2810, on the same flag and the
same placeholder rule. Vectors: `chart-lowering/withheld/` (WIRE_FORMAT §3.6.36).

---

## 2026-11-22 — D37: a heatmap's colour is a declared scale binned onto a gated ramp; "Gap 6" closes without a per-cell colour

**Decided (Phase 2655).** The 2026-05-28 deferral called "Gap 6" left `Heatmap` in the `Custom` escape. A per-cell
colour would have needed a `Style.InlineBackground`, which lets an author emit raw RGB, and that inverts the
vocabulary's rule that a tree states meaning and the host chooses treatment. Gap 6 closes at the level that rule
allows: a **declared scale**. Five rulings follow from it.

1. **The author declares a scale and never a colour.** `ChartSpec.scale` is `Sequential { min?, max? }` or
   `Diverging { midpoint?, min?, max? }`. An absent bound is the data's own extent, and an absent midpoint is zero.
   No hex crosses the wire. The scale is meaningful on `Heatmap` alone until a later phase admits it on a sized or
   coloured mark, so any other kind carrying it is refused pre-emit (`FUARAN169`). `midpoint` is OPTIONAL rather
   than an omit-at-default `0`: no IDL float slot carries a declared default yet, and minting the first one would
   have moved every host's generator for one member. So `midpoint: 0` and an absent midpoint are two spellings of
   one picture. The lowering treats them alike, and the corpus pins the absent form.
2. **The colour is a bin, never an interpolation.** A value maps to a fraction under the scale, and the fraction
   maps to one ramp stop by `floor(t · n)`, clamped to the last stop. The stop count is the declared bin count.
   That is IEEE `+ − × ÷` and `floor` in a fixed order, so every host picks the same stop and writes the same
   literal hex. An interpolated colour would need a float-to-hex rounding rule that each host would have to agree
   on to the bit. A non-finite declared bound reads as absent.
3. **The ramps belong to `ChartStyle` and are gated at install, on the palette gate's calibration.** The palette
   gate measures the categorical palette (`Fuaran.UI.ChartPalette`, Phase 2482), and the ramp gate extends it there.
   Adjacent stops must differ by an OKLab ΔE ×100 of at least 6 under full colour vision, and by at least 6 under
   simulated protanopia and deuteranopia (the palette's own `CvdFloor`). Every stop must clear the 4.5:1
   small-text contrast floor against the ramp's LABEL TONE: the literal ink of a cell's value label, which sits
   on the cell, not on the surface. A diverging ramp has an odd count, so its midpoint has a centre stop. The
   categorical lightness band and chroma floor do not apply: a ramp is light to dark by design. A failing ramp is
   refused by name, and the install path keeps the default; a failing ramp is never degraded. The shipped ramps are
   generated in OKLab. The sequential one runs along the primary's hue from a near-surface tint (L 0.955) to L 0.62,
   the darkest a stop may go and still carry the dark label at 4.5:1. The diverging one adds the palette's validated
   neighbour, ochre, as its high side. Worst steps are 8.3 / 7.7 (sequential) and 11.3 / 10.3 (diverging), and the
   worst contrast is 4.67:1. So "from the surface tone to the categorical primary" holds as a direction, not an
   endpoint: the primary itself (`#1a86ac`, 4.18:1 against the label tone) fails the contrast floor, and the
   go-red test uses exactly that stop.
4. **An absence is the surface, never a zero.** A pair no row carries, and a row whose value cell is empty, text or
   non-finite, draws `fill="none"` under a gridline-weight outline. The surface shows through on either theme, and
   the outline still marks a cell. A zero is a value and takes the lowest stop.
5. **The cell grid is the cost, and it is held to the Phase-790 budget.** n distinct columns by n distinct rows from
   n rows draw n² cells, so the row cap alone does not bound the work. The grid is held to `MaxPointsPerSeries`,
   since a heatmap is one value series whose points are its cells. A grid over the budget is `TooManyPoints(cells,
   limit)`, the existing typed case, so `ChartRefusal` and `ChartLimits` did not widen.

**Rejected.** A per-cell `Style.InlineBackground` (Gap 6's original shape): it puts treatment in the tree. A
continuous gradient: the bytes would depend on each host's colour rounding. A gradient the ramps cannot express
stays in the `Custom` escape. A third `ChartRefusal` case for cells: the existing case says the same thing.
Theme-supplied ramps: the theme token group carries no ramp yet, and a hand-built style reaches the gate through
`tryInstallChartStyle`.

**Consequence.** `isLowered` is true for every `ChartKind`. Three hosts reproduce the arm byte for byte on the
`chart-lowering/heatmap/` subfamily: this one, which generates the goldens, the TypeScript host and the Python
host. The Rust and Go hosts are pending: the vectors sit in a subfamily so their top-level enumeration does not
reach them (WIRE_FORMAT §11.0). The AG adapter takes the ramp as its colour range and nothing else, because AG
interpolates over its own data-derived domain.

## 2026-11-19 — D36: the closure share is certified at the UI witness by its family read here and by its shapes walked here

**Decided (Phase 2813).** `Fuaran.Program` 0.16.0 carries a closure share on every tier of the demanded document
(that repository's D71) and certifies it with a conformance family, `demanded-closure-share.json`, whose vectors were
produced by walks at its own toy witness. The UI tier adopts the release, so it certifies the same family. Three things
were decided about how.

1. **Two halves, because the family's documents are not UI documents.** The family's readable vectors name toy effects
   and toy host calls, so no UI program writes them. Reading them here proves this tier's reader agrees with the
   definition and nothing about the UI witness. So `ClosureShareTests` does both. (a) **The family, read here.** Every
   readable vector decodes through the pinned reader with the client and server shares its reading records, and
   re-encodes byte for byte. Every recorded basis-point figure is the one its counts define. Every refusal vector is
   refused for its defect, at its field. (b) **The same shapes, walked here.** Each readable vector names a shape of
   program, and for each one a UI program of that shape is walked by the UI witness. The shapes are: all inside, one host
   call, one call action, a server handler mixing compute stages and performed effects, closure-held handlers, an opaque
   leaf, and a server walk that found nothing. Each walk projects exactly the vector's shares, client and server. A test
   holds the set of UI programs to the set of readable vectors, so a shape the family adds is red here until it has a UI
   program.

2. **The family is a copy here, declared in `copies.json` in the copy-HERE direction.** The program packages ship no
   conformance files, and this suite runs where the program repository is not checked out. So the family is committed
   beside the demanded corpus at the tag of the release `FuaranProgramVersion` names, and declared with the program
   repository's file as the consumer path to copy FROM. That is the direction the schema-to-form parity table's record
   already runs. The demanded corpus keeps its own record, whose writer is this repository. At version 15 the program
   repository re-cut that corpus by hand. The emitter here writes those bytes exactly, because its literal documents
   carry the shares their lists project.

3. **The raise rides the 0.105.0 draft.** `v0.104.0` is tagged, and `STABILITY.md`'s 0.105.0 slot is an untagged draft
   of class breaking. The raise is breaking for a consumer of the program adapters, by dependency, so it rides that
   draft. `<Version>` moves to 0.105.0 with it.

**Rejected.** Reading the family's documents alone. It certifies the reader, which the program repository already
certifies, and says nothing about the UI witness the adapters ship. Restating the definition in a UI-side counter and
comparing it with `Closure`. That is a second implementation of D71 that agrees with the first by construction, so it
cannot fail. Taking the family from a sibling checkout at test time. The suite would then pass or fail on a tree it
does not pin.

**Consequence.** A later Program release that moves the definition or the family moves this copy. Then
the copy declared in `copies.json` reads stale, or this suite goes red, whichever comes first. A new shape in the family needs a
UI program before this suite is green.

---

## 2026-11-18 — D35: a gap-spaced layout container owns the spacing between its children; a node's margin is plain-flow spacing

**Decided (Phase 2794).** The reference stylesheet gave every node wrapper `.fuaran-node { margin-bottom:
var(--fuaran-space-sm, 8px) }` and gave every layout container a `gap`, and nothing turned the margin off inside a
container, so a container's children were spaced twice. Measured on the server renderer's own output (Chromium,
1280px): a vertical stack declared at 12px read 20px; a stack declared at 16px read 24px; a grid's rows sat 20px apart
and its columns 12px; a dashboard read 24px against its 16px; and in a row bottom-aligning its children, a box of three
selects sat 8px higher than the lone selects beside it, one margin per level of nesting. The model is now:

1. **Covered containers.** The direct child nodes of `.fuaran-layout-stack` (both directions, wrapping or not),
   `.fuaran-layout-grid` and `.fuaran-layout-dashboard` keep no margin: `margin-bottom: 0` on `<container> >
   .fuaran-node`. The container's gap (its class token, or the `gap` a `BoxLayout.Flex` / `Grid` declares inline) is the
   only space between them, so a declared gap is the spacing a reader sees, a grid's rows and columns are spaced alike,
   and a nested box bottom-aligns with lone controls beside it with no host CSS. The selector outranks `.fuaran-node`
   (two classes against one), so the rule holds wherever a host's sheet places it.
2. **Vertical rhythm is deliberately tightened to the tokens, not preserved.** The stack and grid keep
   `--fuaran-space-md` (12px) and the dashboard `--fuaran-space-lg` (16px), so vertical spacing between a container's
   children falls by 8px. Preserving today's 20px would need a value the spacing scale does not have (4 / 8 / 12 / 16 /
   24) — a `calc` of two tokens, which re-encodes the double spacing this decision removes as a new magic number, and
   would leave a vertical stack spaced differently from a horizontal one and a grid's rows from its columns. A host
   that wants the looser rhythm raises `--fuaran-space-md` (or declares a gap) and gets it everywhere, coherently.
3. **Plain flow keeps the margin.** `.fuaran-node` keeps `margin-bottom: var(--fuaran-space-sm, 8px)`: it is the
   spacing of a node no layout container spaces — at a page root, in a card body, a split pane, a tab panel, a
   disclosure body, a summary-list body, a modal or popover body, a scroll area.
4. **Left alone, deliberately.** `.fuaran-layout-masonry`: multi-column layout has no row gap, so its own
   `.fuaran-layout-masonry > * { margin-bottom }` already is container-owned row spacing and is not a node margin.
   `.fuaran-layout-split-panel`: its children are panes, not nodes; the nodes inside a pane are in flow (3).
   `.fuaran-layout-card` and the other padded surfaces in (3): not gap-spaced. Container-internal flex boxes that hold
   no child nodes (`.fuaran-form`, `.fuaran-filters`, `.fuaran-form-field`, `.fuaran-media-group`, …) are untouched;
   their children are a kind's own elements. A kind's own inner margins (`.fuaran-heading`, `.fuaran-markdown p`, a
   divider, a code block) are the kind's typography, not node spacing, and are out of this rule.

Rejected: **raising the gap tokens** to keep the 20px (above); **`> *` instead of `> .fuaran-node`** — it would also
strip margins from a non-node child a host renders into a container, and at one class it would lose to any later
single-class kind rule; **`margin: 0`** — it would reach margins this sheet never set (a host's `margin-inline-start:
auto` push), where only the node margin is the defect; **removing the node margin altogether** — plain flow has no
other spacing, so every card body would collapse.

Consequence: every host that serves the sheet changes its vertical spacing inside these three containers (the
stylesheet is a byte-copy in every tier). A consumer stylesheet that zeroed node margins inside its own containers to
work around the defect is now redundant and harmless. `HOST-STYLING-CHECKLIST.md` §6 carries the rule for a host
stylesheet; `src/Fuaran.UI.Tests/LayoutSpacingTests.fs` pins it.

---

## 2026-11-15 — D34: a precedence refusal's class is the reading that refused it — `NotInBothOrders` or `StaleReassertion`, beside `DeleteModify`

**Decided (Phase 2743; operator ruling 2026-11-15 on Phase 2725's t2 decision).** Phase 2725 refused the pairs a named
precedence side cannot settle with the entry the default context gives them, and stated the reason in prose in
WIRE_FORMAT §34.4. The reason is now the entry's class. The set a precedence refusal can carry is closed at three:

1. **`DeleteModify`** — reading 1 (Phase 2695), a removal of the node the other op touches. Unchanged: the class already
   names the action, and keeping it keeps Phase 2695's fixtures byte-identical.
2. **`NotInBothOrders`** — reading 2 (Phase 2725), the two ops do not both apply in either order (two inserts of one
   id; two moves that would put each container inside the other). No naming of either side settles the pair.
3. **`StaleReassertion`** — reading 3 (Phase 2725), the named side's op no longer applies where it is re-asserted. The
   other naming may settle it, or the op must be restated against its own branch's head.

The readings are checked in that order and the first decides: every reading-1 pair also fails reading 2. A precedence
refusal is never `Conflict`; the default context never gives values 2 or 3, so no `foldFixtures` envelope carries them.
Each entry still names a pair the default envelope names (address, shape, slot, ops).

Rejected: **one value** for both 2725 readings — it would not let a reader act, because the two readings call for
different actions (another naming can settle a stale re-assertion, nothing can settle a pair that applies in neither
order); **one value per shape** (same-id insert, mutual move, own-branch removal, changed child list) — it separates
cases whose action is the same; **re-classing reading 1** too — it would move four fixtures and a shipped class for no
reader gain. Also rejected: retiring the seven re-classed `precedenceFixtures` ids under new ones. Each still refuses
the same pairs, only the reference reads the array, and the retirement convention is stated for `foldFixtures`
verdicts; the ids are kept and their hashes move.

Consequence: `RefusalClass` is a closed DU that gained two cases (breaking for an exhaustive F# match; it rides the
0.105.0 draft, already breaking). A host that adds a precedence merge adds the two values with it.

---

## 2026-11-14 — D33: the checkpoint re-seal is removed, and `v0.104.0` is the last tree that carries it

**Decided (Phase 2726).** D31 named the one-shot re-seal (`CheckpointReseal.reseal`, `SqliteSink.resealCheckpoints`)
as the migration for the 2305 seal change, and its header promised removal in the release after the one that ships
it. That release is this one. Both are removed.

1. **The re-seal is scaffolding, and the only place the pre-2305 pre-image lived.** Nothing on a live path computed
   it. Keeping it past its release would keep a second seal rule in a package whose point is that there is one.
2. **A store not re-sealed is re-sealed from a checkout of the `v0.104.0` tag.** The migration note says so and names
   the tag. The tool is not carried forward under any other name.
3. **No bytes move.** A test that pinned a hash through the removed entry is re-pinned through `CheckpointSeal.seal`
   at the same value; the artefact pin in `CoreHashPinTests` already was, and is unchanged.

Rejected: keeping the re-seal for one more release. The operator ruled the removal on 2026-11-14 on the ground that
no consumer outside the operator's control holds a pre-2305 store, and a search of the sibling repositories found no
caller of either name.

---

## 2026-11-14 — D32: a DAG sink verifies on write and at load, and a read trusts what it holds

**Decided (Phase 2716; ruled by the operator 2026-11-14: option A).** A DAG sink verifies every record on WRITE
(`DagWriteAdmission.admit`: the address recomputes, every parent is present) and every record it LOADS from a backing
store (`DagVerify.recordsResolving`, both legs, unless the host names `LoadVerification.Off`). A READ (`Records`,
`TryGet`, `Reachable`, and the new `Reach`) trusts the records the sink holds and re-checks nothing. This supersedes
Phase 793's verify-on-read for the two DAG sinks. There is one mode; no sink offers a second.

1. **What "load" is.** The in-memory sink has no backing store: every record it holds entered through `Add`, so it
   has no load, and its read check could never fail through its own API. The SQLite sink loads a stream the first
   time a read touches it in a sink instance (opening the sink loads nothing), and again when the file moved under
   it: every read compares the stream's live and pruned row counts with what it holds. Records another writer ADDED
   are read and verified as at load; a prune by another writer, or a held row that is gone, re-loads the stream.
2. **What is therefore not detected by a read:** a record changed in the backing store after the sink loaded it, by
   something other than this sink (a hand-run `UPDATE`, a bit-flip, a tool writing the file), when the change does not
   move the row counts. It is caught by the next load (another sink instance) or on demand.
3. **The old guarantee is on demand, never silent.** `IDagOpStreamIndexedSink.Reverify streamId` re-reads and
   re-checks the stream, rebuilds the index, and refuses by name on a mismatch (and then holds nothing for the stream,
   so every read after it loads and refuses again). It verifies under `LoadVerification.Off` too: asking is the opt-in.
4. **The index the ruling buys.** Each sink holds Core's `Dag.Reach` beside its node map, built at the first ancestry
   question and extended by `Dag.appendIndexed` / `Dag.mergeIndexed` with every admitted record (`DagSinkIndex`); a
   prune drops it and the next question rebuilds it. `DagMerge.mergeWith` merges a sink that holds one through
   `mergeIndexed`. A caller holding only a `Dag.T` keeps Core's unindexed functions.

**The measurement beside it** (`merge-rate 3 1000,5000,20000`, Release, the host not idle so allocation is the
figure to read; full tables in `DAG_STRATEGY.md`). A merge through the in-memory sink, with a checkpoint at the fork,
allocated 43.4 MB / 244.1 MB / 1,084.4 MB at 1,000 / 5,000 / 20,000 records of shared history before, and 3.3 MB /
13.8 MB / 59.2 MB after, which is what `mergeIndexed` allocates for a caller holding the DAG to within 1 KB. Of the
before, verification alone was 10.7 MB / 45.0 MB / 177.0 MB and 391 ms at 20,000 on every `Records` call. The price:
the index holds 26.7 MB at 20,000 records (N²/16 bytes of bitsets, measured retained), costs 1.27 s and 127 MB of
allocation to build once, and adds about 3.3 ms and 586 KB per write while held (0.23 ms and 10 KB without it).

**The threat statement**, for an attacker who can write the store between calls but does not hold the sink's API. In
every option the address is UNKEYED (`CRYPTO.md`): an attacker who edits a record and recomputes its address and its
children's passes every check, at write, at load and at read. What differs is the naive edit.

- **A (ruled).** An in-place edit of a held row is not seen by this process's reads until the next load or
  `Reverify`; the process keeps serving and merging the records as it loaded them, so the edit does not reach its
  answers, but it also does not know the file is corrupt. A forged ADDED row is refused at the next read. Another
  process, or this one after a restart, refuses the edit at load.
- **B (rejected: verify on read stays, no held index).** A naive edit is refused at the next read of every process.
  The price is the full verification and a DAG rebuild on every read, and a merge through a sink at 20,000 records
  costing 7.1 s and 1.08 GB where it costs 0.36 s and 59 MB here.
- **C (rejected: the index opt-in per sink, verify on read the default).** B's exposure for default sinks and A's for
  opted-in ones: two read contracts, so a reader of a sink it did not construct cannot tell which guarantee it holds.
  With no consumers outside the operator's control yet, changing the contract now costs less than keeping two.

**Consequence.** `STABILITY.md` records this as a behaviour change (0.105.0, advanced from the 0.104.1 draft): a
caller that relied on a read to detect a store changed underneath the process calls `Reverify`.

## 2026-11-13 — D31: there is one checkpoint seal, Core's strict seal, and the format DID move

**Decided (Phase 2652).** This supersedes the last sentence of D30's ruling 1, "the rule is adopted, the format is
not moved". Two phases after D30 moved it, and this entry records what they moved.

1. **The linear checkpoint is sealed by Core (Phase 2305).** `HashChain.snapshotHash`, the pre-image D30 cited as
   the reason not to hold a `Compacted`, is removed. A checkpoint IS a `Fuaran.Core.Snapshot<Node<'Msg>>`: its
   `SnapshotHash` is Core's strict `Sealed.seal` at the anchor `(Sequence, PreviousChainHead)`, over
   `{"snapshot":true,"seq":N,"state":<canonical tree>}` where the old pre-image said `"tree"`. The key moved, so
   every persisted linear checkpoint hash moved once. The migration was a one-shot re-seal
   (`CheckpointReseal.reseal`, `SqliteSink.resealCheckpoints`, `docs/migrations/2305-core-snapshot.md`): a
   checkpoint that verifies under the old seal is re-sealed, and one that does not is refused as already corrupt.
   With the format moved, replay from a checkpoint is Core's `Compacted` fold, which is what D30 declined.
2. **The DAG checkpoint is sealed by the same rule (Phase 2645).** The cut deleted `DagCheckpoint` and its own
   pre-image (`{"snapshot":true,"tree":…}` under the node). A DAG checkpoint is Core's `Dag.Checkpoint`, sealed by
   the same strict `Sealed.seal` at the anchor `(0, node)`: the linear seal of a history that begins at the node.
   The tier holds one seal, and `RetentionTests` pins that a DAG checkpoint's hash equals both Core's seal and
   `CheckpointSeal.seal node 0` over the same state. `Conformance.checkpointLaws` certifies the tier's DAG
   checkpoints (`CoreDagLawTests`, enrolled in the census).
3. **The DAG case of the migration is a re-take, not a re-seal.** A DAG checkpoint stands at a node address, and the
   cut re-addressed every node (`WIRE_FORMAT.md` §5.3.3). A pre-cut DAG checkpoint therefore names a node that no
   longer exists under that address, so re-sealing it in place would produce a valid seal over a dangling anchor. A
   host that persisted DAG checkpoints re-mints its store (fuaran#2648) and re-takes each checkpoint at the
   re-minted node: `DagFold.checkpointAt` where the history behind it is held, `DagFold.sealAt` over a state it
   verified under the old seal where it is not. No shipped sink persists a DAG checkpoint, so the library has no
   store of its own to migrate.

**Specified.** `WIRE_FORMAT.md` §5.3.6 states the seal (its pre-image, the strict rule, both anchors, worked
examples) and the refusal classes a verifier reports over the tail (`seal`, then `sequenceMismatch`,
`prevHashLinkBroken`, `hashMismatch` per tail record), and `corpus-producers.json` names the producer of
`chain/checkpoint-corpus.json`.

Rejected: a format tag on the checkpoint. The chain format stays 2 (D30 ruling 3 stands): the records did not move,
only the seal beside them, and a seal made under an earlier rule simply does not recompute, which is the refusal a
reader needs.

**Amended 2026-11-14 (Phase 2727, operator ruling).** A DAG checkpoint taken before the identity cut is RE-TAKEN,
never migrated: point 3 stands as the rule and is now a library act. `DagFold.checkpointAt` at the re-minted node is
the re-take. `DagRetention.admitCheckpoint` refuses a checkpoint whose anchor the DAG does not hold as
`CheckpointRefusal.StaleAnchor`, matched by case, and the message says the checkpoint predates the cut and must be
re-taken; it never falls back to a fold from genesis. It runs at read, not at load: no shipped sink stores a checkpoint
(the host holds it), and the sinks' load verification (Phase 2716, D32) covers the nodes. Core's own `UnknownNode`
already refuses an absent anchor; the tier's case adds the cause and the remedy.

## 2026-11-08 — D30: a compacted stream keeps its boundary and its keys; the chain format stays 2

**Decided (Phase 1937).** Three rulings, one entry.

**1. Compaction keeps the boundary, read from the snapshot.** Truncating a stream's ops never moves its head.
While records remain, the head is the record at the highest sequence; once compaction has truncated every record,
`LatestSequence` and `Head` are read from the checkpoint the truncation kept at the head — its `Sequence` and its
`PreviousChainHead`, the hash of the record it replaced — and never reset to `0` / genesis. This is the rule Core's
`Compacted` value states (Core Phase 301: the next sequence is the snapshot's plus the tail's length, the head of an
empty tail is the snapshot's `PrevHash`), applied by every sink here. Before it, `CompactionPolicy.keep 1` with the
newest checkpoint at the head (the ordinary case) truncated every op, the stream read as empty, and the next append
restarted the chain at sequence 1 underneath a checkpoint that claimed 1..N. The consequence a sink now enforces: a
truncation that would remove the head record with no checkpoint at the head, or drop the boundary checkpoint of a
stream that holds no records, is refused by name, because there would be no snapshot to read the boundary from.
`Streams` lists a stream compacted through its head (its boundary checkpoint is what lists it).

Rejected: a UI-local watermark row beside the store. It would be a second record of the boundary that can disagree
with the snapshot it summarises; the snapshot already carries both numbers, and Core's shape reads them from there.
Not adopted literally: Core's `Compacted` value itself. The UI checkpoint's snapshot address is this tier's
position-bound `HashChain.snapshotHash`, not Core's `Sealed` hash, so holding a `Compacted` would mean a second
snapshot format; the rule is adopted, the format is not moved.

**2. The invocation keys of the truncated prefix are KEPT.** A retried `AppendKeyed` whose first attempt landed
below the compaction boundary answers `Duplicate` with the receipt that attempt produced, rather than appending the
op a second time. This REVERSES Phase 1525 L-A15, which deleted the keys with the records they named so that a key
could not answer with a receipt naming a sequence the stream no longer holds. Both horns are real: a kept key names a
record `Replay` cannot return; a deleted key lets a retry write the same op twice. Core resolved it by keeping the keys
(`Compacted.Keys`) and certifying the retry under a conformance law, and a duplicate op in the chain is a corruption
of the history while a receipt below the boundary is not — the caller learns its op is durable, and the boundary
says why it cannot be read back. The receipt is the original one (Core's `CompactedOutcome.Duplicate existing`);
`KeyedAppendOutcome` gains no case.

**3. `chainFormatVersion` stays 2.** From Core 0.30.0 to 0.32.0 the linear chain's payload spelled `\n`, `\r` and
`\t` in an actor's strings as the short escapes; since 0.33.0 (fuaran-core#287) every control character is `\u00xx`,
the spelling this tier's DAG address and the TypeScript twin always used. A UI store written at those pins whose
actors carry such a character could hold the old bytes — nothing refuses a control character in an actor id — so
"provably none" cannot be stated. The format is not bumped because a bump moves every record's hash (the version is
inside the pre-image) in every host, in lock-step, for a change that touches only records whose actor holds one of
three characters. Instead the migration is shipped on Core's `rehash` shape: `ChainMigration.migrateLegacyEscape`
verifies a stream under Core's `StreamConfig.legacyEscape` payload and re-chains it to the canonical one, refusing a
stream that verifies under neither; a control-free stream comes back with every hash unchanged. Rejected: bumping to
3 (above); leaving it unrecorded (the change already happened, silently, at the 0.33.0 raise).

**Consequence.** The actor this tier carries is `Fuaran.Core.Actor` (an alias); the control-character chain-corpus
record hashes identically on the .NET linear path, the .NET DAG path's actor bytes and the TypeScript twin. The
DAG sinks admit what they verify (`DagWriteAdmission`: the address recomputed, parents present, a held address a
no-op), and the content fingerprint the Phase 2289 ruling retired is gone.

## 2026-11-07 — D29: the client-effect decoder holds every member the program wire marks non-empty to it, on `missing-member`

**Decided (Phase 2620).** The program wire specification's §2 states, once, that a member naming something a host
acts on must not be empty, and tables the members per document. For the client effect they are `Navigate`'s and
`PushState`'s `route`, `Focus`'s and `ReadFileBody`'s `nodeId`, `Download`'s `url` and `name`, and `Confirm`'s
`prompt` and `token`. `UiWitness.decodeClientEffect` read all eight with `requireString`, so this host accepted
documents the specification it certifies against calls malformed, and no vector said so.

1. **One check, the program core's.** Each of the eight reads through `ProgramWire.requireNonEmpty`, the helper the
   generic core already uses for its own non-empty members. A present-and-empty member is refused on
   `missing-member`, the class an absent one is refused on, with the detail `member '<name>' is empty`, which names
   the member and never echoes a value.
2. **`WriteToClipboard`'s `text` stays readable empty.** It is content, not a name, and §2 lists it among the
   members that may be empty; the single-member arm reader now takes its reader as an argument so that the one
   content member says so at its call site.
3. **The encoder does not refuse.** An empty member in a typed `ClientEffect` is the host's construction, not a
   document it received; it encodes as it is, and the decoder refuses what it wrote, as the program core decided
   for its own members.

**Premises checked.** The specification's corpus had no vector for any of the eight empty values (its only
`Confirm` reject is a token that is ABSENT), so the conformance suite stayed green. The program specification now
carries one reject vector per member; this suite certifies all of them for their class.

**Not moved here, and why.** The specification's rule also covers a `HostCall`'s `into`, an outcome's notification
channel and every capability string in an outcome. This host reads those documents through the generic core's
server package, pinned at a release that predates the rule, so their vectors land at the toy subject first and the
referenced counterparts wait for this repository's raise of that pin.

**Consequence:** a breaking narrowed decode, recorded on the open `0.103.0` draft in `STABILITY.md`.

---

## 2026-11-07 — D28: the wire-profile step stays here until a released Core carries the decode rule; a loosening or a widening moves the minor

**Decided (Phase 2509).** fuaran-core Phase 587 taught Core's IDL diff classifier the profile's decode rule
(`Versioning.DecodeRule.IgnoresUnknownMembers` and `Diff.bumpProfileUnder`), so the step `Fuaran.UI.WireProfile`
computes for itself (Phase 1670) can be read off Core instead. The phase measured three things before moving it.

1. **The re-point waits on a release.** This repository pins `Fuaran.Core.Idl.Codegen` 0.40.2 on the public restore
   path. Neither 0.40.2 nor the latest tagged and published Core, 0.40.3, carries Phase 587: its commit is not an
   ancestor of `v0.40.3`, and it sits in Core's untagged 0.41.0 draft. A pin must name a version its producer has
   released, so `WireProfile` cannot call `Diff.bumpProfileUnder` yet. The host's `step` is deleted for that call in
   the cohort raise that follows Core's next release, which is an operator act. The call then maps Core's `Bump`
   back to this module's four-way `ProfileStep`, so the regeneration command keeps its advisory report.
2. **Case 1: a required member loosened to optional, or an `int` slot widened to `float`, moves the minor.** Core
   grades both `Additive`, because every old document still decodes. The host read any additive row other than a
   new tag as no step, and that was wrong. A behind consumer requires the member, or reads an integer, so it refuses
   a new document that omits the member or carries `2.5`, and §2 rule 2's must-ignore does not help it. That is the
   minor's job, as for a new tag. The alternative the phase offered, showing the case cannot arise here, is false:
   the vocabulary declares 317 required members and 43 `int` slots, and either change is ordinary authoring. The
   host's step now answers minor for both, which is Core's answer under either decode rule.
3. **Case 2: a wire break beside an undecided row stays a major here, and is the one remaining divergence.** Core
   answers undecided, because it cannot decide the erased-slot row. The host answers major, because nothing an erased
   slot does can soften a removal beside it. Which takes precedence is the open operator question in Core's D242.
   Until it is ruled, the host keeps major, and a test pins the case so that closing it is a deliberate edit.

Measured over the total `Change` match in Core's `absorbedWhenUnknownMembersIgnored` (Phase 587) against the host's
step, those are the only two cases where the answers differed. An absorbed row, a host-surface row and an
emitter-only row move nothing in both, and a tag, a break and an undecided row alone agree.

**Rejected:** pinning the untagged 0.41.0 draft from the local feed to make the call now. This repository restores
Core from the public feed, so that pin resolves on one machine only, and a reader of the published source could
not reproduce the build. Also rejected: deleting the host's step and re-stating Core's rule in a comment until the
release. That would leave the regeneration command with no answer.

**Consequence:** the regeneration command now reports a minor for a loosening or a widening, where it reported no
step before. It is advisory and fails no build. `WIRE_FORMAT.md` §15.4 needs a row saying the same; until it gains
one, the table is silent on both changes and the derived answer is the one stated here. No published API and no
document moves.

**Amended 2026-11-12 (Phase 2626): the re-point has landed, and case 2 is now Core's answer.** Core 0.41.0 and
0.42.0 are tagged and published, both carry Phase 587, and this repository has pinned `Fuaran.Core.*` 0.42.0 since
Phase 2691, so item 1's precondition holds with no further raise. `WireProfile.step` now takes Core's `Verdict` and
calls `Diff.bumpProfileUnder Versioning.DecodeRule.IgnoresUnknownMembers` from `core@1.0`; it reads which counter
moved (major, minor, neither) or `Bump.Undecided`, and words the report. The host's own computation
(`behindConsumerRefuses` and the severity ladder over it) is deleted. The report's shape and its sentences are
unchanged; the minor's member list is now the rows Core does not absorb.

- **Case 1 holds unchanged.** Core moves the minor for a loosening or a widening under either rule, which is the
  answer the host already gave. `WIRE_FORMAT.md` §15.4 gains the row (Phase 2626), and its "new REQUIRED field"
  row is corrected to **major**, the grading Core has given it since fuaran-core Phase 304 (`Fuaran.Core` 0.34.0).
- **Case 2 is no longer a divergence, and its answer changed.** With no step of its own, the host cannot keep major
  beside an undecided row: it answers **undecided**, as Core does. The wire break is not hidden, because Core's own
  `Verdict.ProfileAdvice` already says major there, and the undecided report now prints that advice whenever a
  decided row breaks the wire. Which answer `bumpProfile` should give is still Core D242's open question. If it is
  ruled major, the host follows with no edit here beyond the test that pins case 2.
- **The decode rule is held by a go-red.** The same verdict for an added optional field bumps the minor under
  `RefusesUnknownMembers` and moves nothing under this format's rule; a host that dropped the rule, or a Core that
  stopped honouring it, turns the suite red (`WireProfileTests`). This closes fuaran-core#127's adoption task.

*Rejected:* keeping major for case 2 by a host-side precedence over Core's answer. That is a step computation of
the host's own, the thing this re-point exists to remove, and it would re-open a second grading the moment Core
rules.

---

## 2026-11-07 — D27: every document over a tree reads its demand through the demand view, and every posture through the fold view

**Decided (Phase 2430).** `ServerAliases.fs` builds four documents from handlers, and they disagreed about what a tree
demands. `ServerDemanded.ofTreeAndHandlers` read the **demand view** (`UiWitness.demandWitnessIn root`: a commit names
the key its field's `commitTo` writes, D15; a confirm demands both continuations, D11), while `Replay.ofTreeAndHandlers`
and `Harvest.ofProgram` handed the core the **fold view** (`UiWitness.witness`) for the whole document. For one tree
the replay document and the harvested demand therefore named fewer state namespaces than the demanded projection, and
posted no posture at all for a handler reachable only through a confirm's continuation. The registration-only
`Harvest.ofRegistration` had the same divergence from `ServerDemanded.ofHandlers`, which reads the tree-free
`UiWitness.demandWitness`.

The rule now, alias by alias:

1. **The demand, and the reachability the postures are posted for, read the demand view.** `Replay.ofTreeAndHandlers`
   is this file's `ServerDemanded.ofTreeAndHandlers` with postures joined over this file's `ServerDemanded.reachable`;
   `Harvest.ofProgram` adds the undo postures over the same reachability and publishes; `Harvest.ofRegistration` is
   this file's `ServerDemanded.ofHandlers` with both postures joined. So the posture-joined documents ARE the demanded
   projection plus postures, by construction, and pinned by tests that failed before the change.
2. **A posture reads the fold view.** A replay or undo posture describes what re-running a handler FOLDS, and the fold
   never reads `demandView` (its own doc comment: it would ask the question and run an arm in one event). The posture a
   document posts is therefore exactly `Replay.postureOf` / `Undo.postureOf` under `UiWitness.witness`, the one
   `Replay.admit` decides by. The two views differ on a server handler whose compute stage holds a confirm: the demand
   view adds the continuations' defects (a `non-literal-write`, say) to a stage whose fold only asks. A document whose
   posture disagreed with the admission decision would be a second, unenforced answer to the same question.
3. **`Replay.withPostures` reads the fold view and stays as it was:** it joins postures and computes no demand, so
   rule 2 is all that applies. It takes no tree because a posture needs none.
4. **`Harvest.ofRegistration` takes no tree, yet still has a demand view to read**: the tree-free `demandWitness`. The
   phase's premise that a tree-less alias has no demand view was half right: it has no `demandWitnessIn`, because
   there is no tree for a commit to be resolved in, but a confirm's continuations are visible without one, and
   `ServerDemanded.ofHandlers` already read them.

**Rejected:** passing `demandWitnessIn root` to the core's one-call `Replay.ofTreeAndHandlers` / `Harvest.ofProgram`.
The core reads one witness for both the demand and the postures, so the postures would have read the demand view and
disagreed with `Replay.admit` on exactly the handlers rule 2 names. The aliases compose the core's own public steps
instead (`ServerDemanded.*`, `Replay.withPostures`, `Undo.withPostures`, `Harvest.publish`), in the core's own order,
so the documents still come from one reachability. A core signature taking the two witnesses separately would let the
aliases call one function again; that is the core's change to make, not this adapter's.

**Consequence:** for a tree with a commit or a confirm, the replay document and the harvested demand now name more:
the commit's namespace, a confirm continuation's effects, and a posture for every handler the continuation reaches.
That is additive on the published document and changes no signature: a consumer reading either document sees the
same shape, with more entries for a tree that commits or confirms. It rides the next draft slot after 0.102.0 as an
additive change.

## 2026-11-07 — D26: a decoded `Local`'s `onCommit` stand-in flushes nothing; the server-driven flush commits through `commitTo` alone

**Decided (Phase 2431).** The verification branch was **"it throws"**. A tree decoded from the wire, by either decoder
(`Fuaran.UI.Ops.JsonDecode` and the generated `Fuaran.UI.Generated.decodeNode`), carries `onCommit = Some stand-in`
whenever the document wrote `"onCommit":"<closure>"` (the corpus's `nodes/form-local-1.json` is that shape), and the
stand-in answers the sentinel string `"<closure>"`. `FormBuffer.fieldFlushAction` unboxed that answer as
`Action<'Msg>` and threw `InvalidCastException`; on a form submit the exception escaped `commitActions`, so one such
field took down the whole flush, the declared `commitTo` writes of its sibling fields included. A field carrying
`commitTo` or neither destination decodes with `onCommit = None` and was always safe. The decoder refuses the two
destinations together, so a decoded `Local` has at most one.

The flush now reads the stand-in's answer as **"no handler here"**: `FormBuffer.authoredCommit` maps the sentinel
string to no action and unboxes anything else, so an in-process handler of the wrong type still fails loudly. A decoded
`Local` therefore commits through its declared `commitTo` alone, and an `onCommit`-only decoded field flushes nothing,
which is what the wire already says a decoding host can honour (the both-destinations refusal's own hint). The
`FormBufferTests` "Phase 2431" list pins, for both decoders: what each decoder puts in `onCommit`, each field's flush,
`commitActions` over all three, and a server-driven submit of a decoded form performing the declared write.

**Rejected:**

- **The decoder leaving `onCommit` as `None`**, the phase's preferred "unreachable by construction" route. The slot's
  presence is what re-encodes the member the document wrote; `JsonDecode` was changed from an unconditional `Some` to
  presence-tracking for exactly that reason, and the corpus round-trips `form-local-1`. `None` would make a decoded
  tree drop a member on re-encode. Carrying presence somewhere other than the closure slot is a change to the `Binding`
  type, which is wider than this phase.
- **A type test on `Action<'Msg>`** (`:? Action<'Msg>`). It would also swallow a hand-built handler of the wrong type,
  turning an author's bug into a silent no-op, and a generic type test does not carry to Fable.

**Consequence.** The recognition is of the sentinel's spelling, which both decoders and WIRE_FORMAT's closure sentinel
share; the pin that asserts what each decoder's stand-in answers goes red if either changes it. The client renderer
(`Fuaran.UI.Renderer/Render.fs`, the `Local` field arms) performs the same unbox on the same stand-in and is not
changed here.

---

## 2026-11-07 — D25: the renderer keeps its own sanitisation floor, repeats it to a fixed point, and is certified by Core's family with a stated limit

**Decided (Phase 2010).** `Fuaran.UI.Renderer.Sanitize` stays this tier's own copy of the sanitisation floor rather
than calling `Fuaran.Core.Idl.Sanitize`, and the copy is held to Core's law family
(`Conformance.sanitizeLawsAt`) on both pipelines it ships to.

1. **Measured first.** Run over the renderer's six floor functions, the family's URL laws (three of six) held as
   the copy stood. The markdown scrub was not idempotent: one pass could rebuild a dangerous element from fragments
   an earlier step of the same pass had swept. Under Fable its scans also took an index from a lowered copy of the
   string, which is longer than the original when the text holds U+0130, so the browser's floor rewrote the wrong
   span or threw. Neither showed on .NET's own suite for the second defect, because .NET's lowercase is
   length-preserving.
2. **Fixed by Core's rule.** The sweep repeats until its output stops changing, and every scan folds one unit at a
   time on the string it edits. That is the rule Core adopted, and the renderer's structure does not make another
   one more honest. The termination argument differs from Core's, because a scheme in body text survives here, and
   it is written beside the function.
3. **Certified with a stated limit.** Two of the family's six laws describe a broader floor than this copy claims,
   and the narrowing is decided, not a gap:
   - The attribute law expects `sanitizeAttributes` to keep each key as given. This copy emits the trimmed key,
     because the gate judges `key.Trim()` and emitting the original would emit a string nothing inspected
     (Phase 788). It also refuses any key character outside `[A-Za-z0-9-]`, which the law's claim admits.
   - The markdown floor law forbids every `javascript:` / `vbscript:` and every dangerous element prefix. This copy
     rewrites a scheme only inside a tag, because in body text it is prose the renderer escaped by construction
     (Phase 1523). It strips an element only at a tag-name boundary, because `<metadata>` is not `<meta>`
     (Phase 1546).

   Both adopting runs assert that those two laws are red for that reason and no other, by the first counterexample
   each records. A red law reports one counterexample only, so the witness also records every input the family
   draws, and the run holds each one to this copy's own claim: the floor with its two narrowings, and a key gate
   that admits only what Core's claim admits. The other four laws hold outright.
4. **Not consolidated, yet.** Calling Core's scrub would undo Phases 1523 and 1546, and Core's attribute filter does
   not re-key. `Fuaran.UI.Renderer.Core` would also take its first package dependency beyond `FSharp.Core` and
   `Fuaran.UI`. The copies consolidate once Core's floor claims what this one does: either Core adopts the three
   narrowings, or the family takes the anchoring as a declared part of a witness. Either way the stated limit
   becomes two more held laws, and this entry is what that change retires.

**Rejected.** (a) Rewriting schemes in body text, so that the law passes, because a document explaining the hazard
could then no longer state it. (b) A witness that projects the divergence away, such as filtering the attribute map
the way the law expects. That would certify a function this package does not ship.

**The copies, enumerated.** The .NET tier holds this copy; the browser playground calls it through Fable and through
the TypeScript renderer. The TypeScript, Python, Go and Rust hosts each carry their own copy. Go carries no
attribute floor because the wire omits extra attributes there. The Swift and Kotlin surfaces carry a narrower URL
floor and no markdown floor, because neither renders markup as HTML.

**Consequence.** `docs/core-conformance.md` lists the family as adopted across two ports. A change to the floor in
either copy now fails a law here rather than a comment asking the two to stay in step.

---

## 2026-11-03 — D24: a partial emitter claims a declared profile, and the hosts carry its old spellings under a written commitment

**Decided (Phase 2451).** The wire gains a third role beside the codec host and the render projection: the
**constrained emitter**, a producer that writes a declared subset of the vocabulary in canonical bytes and reads none
of this wire (WIRE_FORMAT §11.0, §11.4). It claims conformance under an **emitter profile** declared in the corpus
manifest (`emitterProfiles`): a lineage of revisions, each naming its axes (`canonical-bytes`, and `integer-only` when
claimed, in the program wire's profile vocabulary), its subset (the `kinds` / `formFieldKinds` / `ops` tags, in §23.2's
allow-list form) and its vectors. Its bar is that every document and frame it writes is accepted by every codec host.
Beside it, a **producer-support commitment** (§15.6): no field of a declared kind is made required on the wire, and no
tag or field a declared revision writes is renamed or removed, without a §16 decode alias every codec host carries for
the life of the wire major the revision names; each host's `oldestAccepted` entry is the record, and that host's leg
reads every revision from it onward.

This host's share of the change-set, decided with it:

1. **The reference emitter writes the declaration.** `manifest.json` is written wholesale by `Corpus.writeManifest`,
   so a hand-added top-level member would vanish at the next `--emit-corpus`. The declaration lives in
   `Corpus.emitterProfiles`, and the emit refuses a revision naming a vector it did not author or one outside the
   three admitted families, and an `oldestAccepted` entry naming no revision.
2. **The vectors are ordinary rows.** The current revision's document and frames are `node-round-trip` /
   `op-round-trip` fixtures authored as the bytes an emitter writes (`Fixtures.fs`, the Phase 2451 block); the old
   revision's are `lenient-accept` fixtures in `LenientFixtures.fs`. So every codec host certifies acceptance through
   the legs it already runs, and no new corpus family, capability-manifest entry or producer record is needed. A
   family of their own, the obvious alternative, would have obliged all five hosts' capability manifests for no
   assertion the existing legs do not already make.
3. **The leg reads the corpus, not the F# values** (`SchemaConformanceTests.fs`, "the constrained-emitter acceptance
   leg"): integer-only on the token, the node-kind subset through `DecodePolicy.admitting` (so nested and op-borne
   nodes are gated exactly as §23 gates them), the control and op tags at their positions, acceptance, schema
   validity of the canonical form, and that `oldestAccepted` names exactly the roster's codec hosts. Each check is
   shown to go red on the corpus's own frames.
4. **The axes bound the writer, never the reader.** A host reading an emitter's output decodes at its default (§23.1).
   Unlike the program wire's profiles, nothing here narrows what a host accepts.

**Rejected.** A sixth roster row for an emitter: it would let "five conformant hosts" be read as six, and a partial
producer would sit beside codec hosts under a bar it does not meet. A calendar period for the shim: the life of the
wire major is checkable from the profile id, and a major step that drops a shim must advance the record in its own
change-set, which a date cannot force. Declaring every binding, action and enum value an emitter writes as part of
the subset: those are fields of declared kinds, which §15.6 already protects, and enumerating them would make every
profile a restatement of the IDL.

**Consequence.** The corpus declares one lineage, `panel` (`panel@1.0`, the spelling before Phase 1811's
`Date` → `DateTime` rename, whose shim is that rename's existing alias; `panel@1.1`, the current spelling), and every
codec host records `panel@1.0` as the oldest it accepts. Phase 2452's emitter is the first to claim the role. A later
rename touching a declared subset now lands with its alias, a `lenient-accept` vector naming the revision, and no
movement of any host's record.

---

## 2026-10-27 — D23: a chart's series palette stays literal in the lowering and is themed by installation, after a gate

**Decided (Phase 2482).** A theme carries a chart series palette (`Theme.Charts`: up to eight series slots in
assignment order, plus the reserved positive / negative / neutral triple; default `Defaults.charts`, the Phase 875
set). It reaches a chart by INSTALLATION, not by inherited CSS: a host derives a chart style from its theme once, at
boot (`Charts.installChartStyleFromTheme`), and `Charts.renderSvg` — the one entry point both renderers' chart arms
call — lowers under the installed style. `lowerWithStyle` is unchanged, and with nothing installed the style is
`ChartStyle.defaults`, so every default chart and every default golden is byte-identical. Before a palette is installed
it is VALIDATED (`Fuaran.UI.ChartPalette`): the lightness band and chroma floor per slot, on both chart surfaces, and
the colour-vision (Machado 2009, protanopia and deuteranopia, ΔE ≥ 6) and normal-vision (ΔE ≥ 15) floors over adjacent
pairs. A failing palette is refused with each failing slot or pair named, and the shipped default is installed in its
place. A failing colour is never drawn.

**Why the palette stays literal in the lowering.** A series colour must stay distinct for every reader on a light or a
dark surface. That is a property of the SET, measured over adjacent pairs, so a palette cannot be assembled from
per-slot CSS variables the way the chrome inks from `currentColor` (Phase 536). Indirection through CSS would make each
slot a cascade function that no gate ever sees as a set, and would make the drawing depend on the page it lands in, so
two hosts could draw the same tree differently. Keeping the colours literal keeps the lowering a pure function of its
inputs. The theme still decides WHICH literals: the style is a lowering parameter, never a `ChartSpec` field, so the
wire does not move.

**Why the palette is checked by one shared gate.** The install path and the theme manifest's new
`ChartSeriesDistinct` invariant, which `ThemeBridge.verify` reports beside the contrast floors, both call the same
`ChartPalette.validateSeries`. A designer therefore sees the same refusal a host would hit. The gate lives in
`Fuaran.UI` because that is the only package both `Fuaran.UI.Charts` and `Fuaran.UI.ThemeManifest` already depend on.
Its thresholds are the ones the Phase 875 default was validated against, and they are calibrated to the Machado
simulation, so changing the simulation would mean recalibrating them. The relief-eligible gates are not refused: CVD in
the 6–8 band, and contrast below 3:1 against the surface. Every lowered series and pie category carries a visible
legend label, which is the relief those gates require.

**Decided with it.**
- **The `--fuaran-chart-*` variables are a read-only projection.** `Theme.toCss` emits them so a host page can match a
  chart (an HTML legend, a table swatch). The reference stylesheet does not declare them, because no rule there reads
  them and overriding one in CSS recolours no chart: declaring them would advertise an override that does nothing.
  `ThemeTests` pins the difference as exactly those eleven names.
- **The browser renderer's `renderWithTheme` installs; the server's does not.** A page has one theme. A server process
  may render several, concurrently, and a per-request install would race on a process-wide style. An SSR host
  installs at boot, or lowers per call with `lowerWithStyle` and `chartStyleOfTheme`.
- **The themed golden is a subfamily, `chart-lowering/themed/`.** It pins the install path on this host. Every other
  host's harness enumerates the family directory non-recursively, so the subfamily adds a contract without failing a
  host that has no install seam to certify. A host that gains an install seam certifies the subfamily too. The input
  carries the palette as a harness-only `palette` selector, following the `axisUnitMode` precedent.

**Rejected.**
- **A per-theme palette chosen by the lowering** (light and dark sets). D8's theme-invariance argument stands: one hex
  set clears both surfaces, and a lowering that picks per surface would need to know the surface.
- **Validating at draw time.** That would repeat the measurement on every render, and the only possible failure
  response there is to draw something else silently. Measuring once at install puts the refusal where it can be
  reported.
- **Threading a style through the renderers' contexts.** That widens every emitter's public record for a value set
  once per process. The provenance scope (Phase 643) uses the same process-global seam for the same reason.

Roadmap: [Phase 2482](../../roadmap/phases/2482-a-host-installed-chart-style-from-the-theme-validated.md).

---

## 2026-10-22 — D22: the reference host parses through Core, and the three answers that moved are every host's

**Resolved (Phase 2286, 2026-10-22).** D21's blocker is gone: `Fuaran.Compute` 0.41.0 and `Fuaran.Program` 0.11.0 are
released on Fuaran.Core 0.40.2. The Core pins move to 0.40.2, `FuaranCoreComputeVersion` to 0.41.0 and
`FuaranProgramVersion` to 0.11.0 in one change-set, and the 89 `TypeLoadException: Fuaran.Core.Canon` failures D21
recorded are gone. `JsonDecode.tryParse` reads through `Reader.read { Null = RejectNull; Limits = wire limits }` and the
hand parser is deleted, so this host's two decode entry points are one parser and the WIRE_FORMAT §20.1 declaration is
retired (the test that carried it asserts agreement instead).

**Decided — the three corpus answers the parse move changed are amended, not declared.** Each is a coordinated corpus
change landed with every codec host in one change-set (the WIRE_FORMAT §11 procedure), never a divergence this host
carries alone:

1. **§20.2 row 7, an overflowing exponent (`1e999`), is `INVALID_JSON`.** D19 recorded the operator's ruling
   (2026-10-16): Core's answer is the row's answer. The row met the admission test the section states for a refusal —
   no conformant encoder can write the token, since the wire has no non-finite float and §7's quoted sentinels are its
   only spelling — so the amendment takes no version step (§20.5's reasoning). The corpus pins it as
   `reject-json-number-overflow-exponent`.
2. **§2 rule 5, an integer token past 2^53, is `INVALID_JSON` unless it is the canonical float layout of the double it
   reads as.** Confirmed with row 7 (2026-10-16). The rule is Core's exactly, token-judged: `10000000000000000` (the
   fixed-point layout of `1E+16`) is read because a conformant encoder writes those bytes; `9007199254740993` is
   refused. The lenient fixture that pinned the rounding is replaced by `reject-json-integer-beyond-int53`.
3. **A depth breach names the breach's path.** §21.2 rule 2 already required it; the `repair-limit-exceeded` case
   pinned `$`, and now pins the path of the first array past `MaxJsonDepth`. Only the hosts that implement repair (this
   one and TypeScript) certify that case, and TypeScript's parser now tracks the path.

Every codec host moved its own parser by the smallest change (TypeScript, Python, Go and Rust each refuse both tokens
in their own number reading; no code is shared). The two projection hosts decode through the Rust core and inherit its
answers.

**Found — the parse move is slower on text.** `decode-rate 100` (STABILITY.md, the 0.98.0 entry for this phase): the
routes that parse text are about 14–23% slower and allocate 8–11% less, and the `JVal` routes are unchanged. Recorded
as a finding, per the phase's rule that a regression is not a reason to keep a second parser. The cost sits in the
reading over Core's token surface and Core's scanner, so the place to buy it back is the substrate, where every entry
point and every host that reads through Core gains it.

**Rejected.**
- **Declaring rows 7 and the integer past 2^53 as this host's divergence (§20.1 rule 2).** That re-opens the
  declaration the phase exists to close, as a dialect of one host.
- **Pre-scanning the text to restore the old answers.** That is a parser of this host's own, in front of Core's.
- **Moving `reject-limit-json-depth`'s `expectedPath` too.** Reject fixtures match the path as a prefix, so `$` already
  admits the breach's path; the repair family matches exactly, which is why its case moved.

Roadmap: [Phase 2286](../../roadmap/phases/2286-the-reference-host-parses-through-core-with-its-own-limits-and-stops-carrying-a-parser-of-its-own.md).

---

## 2026-10-22 — D21: the Core 0.40.2 raise waits on a compute release built on Core 0.39 or later; the parse through Core's reader is ready behind it

**Found (Phase 2286, 2026-10-22).** The decoder's parse through Core's token reader (`Reader.peek` /
`Reader.path` / `Reader.readNull`, fuaran-core#467, Core DECISIONS D213) needs Fuaran.Core 0.40.2, and this
repository cannot take 0.40.2 yet. The blocker is not in this repository. `Fuaran.Compute` 0.40.0, the
newest compute release on nuget.org, was built on Fuaran.Core 0.37. Its `DataFrameCodec.encodeTransform`
calls `Fuaran.Core.Canon`, which Core 0.39 removed (Core Phase 520: every byte rule is a named `Rendering`).
Against the raised pins the solution COMPILES, because the call sits inside the compute assembly, and then
throws at run time:

    System.TypeLoadException: Could not load type 'Fuaran.Core.Canon' from assembly
    'Fuaran.Core.Wire, Version=0.40.2.0'
       at Fuaran.Compute.DataFrameCodec.encodeTransform(Transform t)

In `Fuaran.UI.JsonDecode.Tests` this is 89 errored tests: every corpus fixture carrying a `Binding.Transform`,
the live-Transform suite, the §21.8 expression-bound tests, and the robustness fuzz, which reports the
exception as escaping the refusal contract. The bounded program core is in the same position.
`Fuaran.Program` 0.10.0 and 0.10.2 are built on Core 0.38.1, and their assemblies name `Fuaran.Core.Canon`
too. That half was read from the assemblies, not run.

**Decided.** The pins stay on Fuaran.Core 0.38.1 and Compute 0.40.0. A mixed spine (Core 0.40.2 beside a
compute layer that cannot load on it) is not shipped, and no compute version is pinned that has not been
released. The raise, the parse move and the rest of Phase 2286 resume once the compute repository and the
program core each release a version built on Fuaran.Core 0.39 or later. At that point `FuaranCoreComputeVersion`
and `FuaranProgramVersion` move in the same change-set as the Core pins.

**What the attempt established, for the change-set that lands it.**

1. **Compile breaks at 0.40.2, beyond `JsonDecode.fs`.** These are mechanical, one Core migration line each.
   - `Canon.render` / `renderOrdered` / `tryRender` / `canonicalFloat` / `typed` become `Canonical.write` /
     `tryWrite` under `Rendering.CrossHost` / `Rendering.Declared`, `FloatLayout.canonical` and
     `Canonical.typed` (about thirty files, including the vocabulary support splice).
   - The op engine takes a `Policy` and an `OpScope` (`Ops.apply` / `canApply` / `footprint`,
     `TreePlacement.place` / `move`, `Diff.toOpsWith` / `changes`). `KeyedPosition` gains its slot.
   - The op stream is one `Stream` value: `StreamConfig.canonical`, `OpStream.ofConfig`,
     `firstChainBreak`, and `Jsonl.read` / `write`.
   - `Diff.DiffError` is `Rejection`. `ObserverState` is opaque (`ObserverWitness.isRegistered`).
   - The IDL records widen: `IdlField.Aliases` / `Presence`, `IdlUnion.Annotations` / `TagRule`,
     `IdlUnionCase.Hosted`, `HostedCodec.Refusal`, `IdlRecord.Annotations`. The generator's types move to
     `Fuaran.Core.Idl.Codegen.Types`.
   - `Json.parseTolerantOfNull` becomes `Decoder.parse ReadOptions.tolerantOfNull`, and
     `Versioning.Profile` becomes `Versioning.Capability`.
   - A `Fuaran.Core.Bool` / `Fuaran.Core.Null` cell pattern resolves to the new `JsonToken` case, so it
     takes `Fuaran.Core.Cell.`.
   - The generator no longer emits `encodeStateBehaviourJson` / `encodeSemanticStyleJson`, so the support
     splice declares them.
   - `Artifact.render` no longer writes a default `description`, so `idl.json` keeps its bytes only if the
     vocabulary declares its identity and renders with `Artifact.renderWith`.
2. **No corpus byte moved from the raise itself.** `idl.json` re-rendered byte-identical once the identity
   was declared, and `Generated.fs` and the F* vocabulary model regenerate with only their headers and stamps
   moving.
3. **The parse move changes three answers a corpus vector pins.** The other hosts still give the old answer,
   so each change is a coordinated corpus change and not this host's alone:
   - row 7 (`1e999`) is `INVALID_JSON` (D19, operator 2026-10-16), against the §20.2 test's accept;
   - the `lenient/` fixture whose `beyond` member is 9007199254740993, a non-canonical integer past 2^53, is
     `INVALID_JSON` under Core's reader, where the corpus pins an accept;
   - a depth breach is `LIMIT_EXCEEDED` at the breach's PATH (`$[0][0]…`), which Core reports and Phase
     2286 asks for, where the `repair-limit-exceeded` fixture pins `$`.

   The nine null fixtures, every other §20.2 row and every other `limit` fixture answered as pinned.
4. **Baseline for the benchmark the move is held to.** This is `decode-rate 100` (Release) at Core 0.40.2
   with the hand parser still in place:

   | Route | mean µs | allocated B |
   |---|---|---|
   | node, string | 4195.2 | 6,974,746 |
   | node, render-reparse | 4540.6 | 10,386,760 |
   | node, jval | 2458.5 | 5,221,816 |
   | ops, string | 633.5 | 3,049,136 |
   | ops, render-reparse | 1037.5 | 4,758,136 |
   | ops, jval | 501.1 | 2,127,624 |

   Inputs: a 2,001-node tree of 149,616 characters, and 200 ops of 79,770 characters. No "after" figure is
   recorded: with the transform codec unloadable, the parse move cannot be timed on the same inputs.

**Rejected.**
- **Pinning Core back below 0.39 for the compute packages alone.** That is a diamond on `Fuaran.Core.Wire`,
  and the reader the move needs is 0.40.2's.
- **Shimming `Fuaran.Core.Canon` in this repository.** A type defined here cannot satisfy a reference the
  compute assembly binds to `Fuaran.Core.Wire`.
- **Landing the parse move against a hand-copied token reader.** That would be a parser of this host's own,
  which is what the phase deletes.

Roadmap: [Phase 2286](../../roadmap/phases/2286-the-reference-host-parses-through-core-with-its-own-limits-and-stops-carrying-a-parser-of-its-own.md).

---

## 2026-10-18 — D20: the row feed's codec is this tier's, and it refuses its two hazards at encode

**Decided (operator, 2026-10-18).** The grid / chart row feed is written and read by `Fuaran.UI.RowCodec`, which this
tier owns, and no longer by Fuaran.Core's row codec, which Core 0.37.0 removed. The move keeps every byte except two, and
those two are refused rather than carried:

1. **A `DateTime` of `Unspecified` kind is refused at encode.** Its Unix seconds are not a property of the value. The
   retired codec chose them through `ToUniversalTime()`, which reads the ENCODING machine's time zone, so one value
   encoded to different seconds on two servers.
2. **An `int64` outside ±2^53 is refused at encode.** Every integer in [−2^53, 2^53] is exactly a double, so its bytes
   are exact. Past either bound the retired codec widened it to the nearest double, which is a different number, and no
   reader can tell. This follows D19's ruling that a JSON integer past 2^53 is not a number a conformant reader admits
   (Core's `INVALID_JSON`): this is its encode-side twin, and the reader side still moves with the parse, as D19 says.

The refusal is typed, `RowCellRefusal { Row; Key; Hazard }`, and names the cell: the row's position in the feed and the
cell's key. `tryEncodeRows` returns it as a value. `encodeRows` raises it as `RowCellRefused`, because its callers are the
generated layer's encoders, which are total over every other value. **No new cell kind is minted.** The class is BREAKING
for exactly those two inputs (`STABILITY.md`, 0.97.0), and the wire rule is `WIRE_FORMAT.md` §5 "The two encode refusals",
with the hand-authored `row-encode/` corpus family carrying the vectors: each refusal beside an admitted boundary twin
(±2^53 itself, a UTC date-time), so a host that refuses too much fails as surely as one that refuses too little.

**Every codec host adopts it in the same change-set**, each in the encoder its node encode actually takes, and each
says per vector what its authoring surface cannot hold:

- TypeScript: the 64-bit integer is a `bigint` cell, admitted in range as an integer and refused past it. It used to fall
  to the `"<opaque>"` sentinel, against rule 11. A `Date` always names an instant, so the unspecified date-time is
  unrepresentable there;
- Python: an `int` cell past ±2^53 and a naive `datetime` are refused. An aware `datetime` encodes as Unix seconds, where
  it used to raise a plain `TypeError` (rule 11 lists it);
- Go: an `Int` cell past ±2^53 is refused. The wire model holds no date value, so the date-time vectors are
  unrepresentable there;
- Rust: a row cell's only number is a double and there is no date value, so neither hazard can reach the encoder. The
  family is declared not applicable, with that reason.

**Measured, not assumed.** Before the tier stopped referencing the retired codec, a differential ran both over every
row-source payload in the corpus (58 payloads, none differing) and over a native-cell matrix covering every rule-11 arm,
both hazards' in-range neighbours and the residual sentinel. The matrix's bytes, recorded from the retired codec, are
pinned in `RowCodecTests.fs`, so the identity outlives the codec it was measured against.

**Rejected.**
- *Read an `Unspecified` value as UTC.* That is a stated rule rather than a machine's zone, but it is still a guess. A
  wall-clock value an author meant as local time would encode silently wrong on every machine instead of on some, and
  the encoder cannot tell which the author meant.
- *Carry a large `int64` losslessly* as a canonical integer string with a declared cell kind. That mints a cell kind
  every host would have to read, to serve a value a string cell already carries without one.
- *Refuse at decode as well.* A wire integer past 2^53 is the parser's business. D19 already ruled it and deferred it to
  the parse move, because no host's parser answers it today. Doing it at the row cell alone would need the literal's
  text, which only the parser has.

**Consequence.** No file in this repository references `Fuaran.Core.RowCodec`, and the two `#nowarn "44"` suppressions
added for it in `BindingWalk.fs` and `Charts.fs` are gone. The raise to Core 0.37.0 or later no longer meets the row codec.
It still meets the `Fuaran.Core.Row` alias, which the same Core release removed, and the other classes D19 lists. Those
belong to the cohort raise, Phase 2226.

Roadmap: [Phase 1960](../../roadmap/phases/1960-the-ui-tier-hosts-its-own-row-codec.md).

---

## 2026-10-16 — D19: the decoder does not yet parse through Core's limited parse; two conditions remain, and row 7 is Core's answer

**Decided.** Phase 2286 set out to route `JsonDecode.tryParse` through `Json.parseWithLimits` (Fuaran.Core.Wire
0.38.1, fuaran-core#465) with `WireLimits`' values and delete the private parser. It does not, and D16 stands until
both conditions below are met. What 0.38.1 does close is D16's limits half: Core now takes a limits record and
enforces it on the way down, reporting a breach as a typed `LimitExceeded`, never as malformed JSON. With rows 1 and
5 answered since fuaran-core#462, two of D16's three facts no longer hold. One still does, and the cohort raise is a
prerequisite in its own right.

1. **`JVal` still has no null, and no `NullPolicy` reproduces this host's null answers.** Measured against 0.38.1's
   `parseWithLimits`, over the corpus's null fixtures:
   - under `RejectNull`, every one of the seven `reject/*null*` inputs is `NullNotRepresentable`. That maps to
     `INVALID_JSON` at `$`, where each fixture requires `WRONG_TYPE` at the null's own path (for example
     `$.kind.srcSet`, `$.kind.onClick.payload`). Both `lenient/*null*` inputs, which must be accepted by read-compat,
     are refused;
   - under `EraseMemberNull`, all nine parse, with the null erased to absence. `reject-image-srcset-null` then
     decodes, because an absent `srcSet` is the empty list. The fixture refuses it on purpose: a present null is a
     second spelling of an absence that already has one.

   Neither policy keeps the §6 envelope unchanged for every caller, which was the phase's acceptance. The parse can
   move only when Core carries a null whose answer the decoder chooses by position (D16's rejected option, now the
   only one left), or when the specification moves its null fixtures. The specification move was rejected in D16
   and stays rejected here.
2. **The raise to Fuaran.Core 0.38.1 is not a pin edit.** At 0.38.1, `Fuaran.sln` stops in its first layer with 72
   errors in `Fuaran.UI` and `Fuaran.UI.Idl`. They fall into five classes: `Fuaran.Core.Row` / `RowCodec` removed;
   schema entries become `Field`; the typed column vector; `Validator.Registry` becomes `RuleRegistry` in the
   generated layer; and `KindProjection.MapMsg`. A whole-solution census of the same change set, taken at 0.37.0 on
   2026-10-15, counted about 500 errors in 88 files. Two runtime prerequisites sit outside this repository:
   - `Fuaran.Program` 0.9.0, the newest on nuget.org, is built on Fuaran.Core 0.34 and fails at run time on the
     0.37 column;
   - `Fuaran.Compute` 0.38.1, the version pinned here, is built on Fuaran.Core 0.36. A raised Core needs Compute
     0.39 or later, and 0.40.0 is built on 0.37.0.

   The raise therefore waits on Phase 1960, the tier-owned row codec, whose wire ruling is still open. It also
   waits on a re-scoped Phase 2226 (column, `Field`, timestamp unit), on a Program release built on Core 0.37 or
   later, and on the Compute pin moving with it. Because every project shares one pin, it lands as one change.

**Row 7, confirmed (operator, 2026-10-16).** `WIRE_FORMAT.md` §20.2 row 7 (an overflowing exponent such as `1e999`)
currently requires an accept. It is amended to Core's answer: `INVALID_JSON`, because Core's value model has no
non-finite float. This is the conforming direction, since a
non-finite literal reaches no conformant encoder. The amendment is NOT made to the specification by this entry. All
five hosts accept today, and nothing in this phase changes their parsers, so the text would make every host
non-conformant at once. It lands with the parse move, in the same change-set as each host's leg. Core also refuses
an integer past 2^53 written in a layout that is not a double's canonical one (for example `9007199254740993`,
`MalformedNumber`), where this host reads it. That divergence is outside §20.2's rows; the same ruling covers it,
and it is amended in the same change-set as row 7.

**Measured before the move**, as the baseline the move is held to. Command:
`dotnet run -c Release --project benchmarks/Fuaran.UI.Ops.Benchmarks -- decode-rate 50`, one run at `fe90c4f`.
The inputs are a 2001-node tree (177,216 chars) and 200 ops (79,770 chars):

| Measure | Time (µs) | Allocated (bytes) |
|---|---|---|
| `node.string` | 7686.9 | 7,871,215 |
| `node.jval` | 4204.1 | 5,698,257 |
| `ops.string` | 825.0 | 3,045,937 |
| `ops.jval` | 1611.1 | 2,162,825 |

The figures come from a single run on a developer machine, so they are indicative only.

**Rejected.**
- Routing through `RejectNull` or `EraseMemberNull` and re-pinning the null fixtures to whatever answer results.
  That is a specification change made to suit one host's parser, and in the `EraseMemberNull` case it admits a
  document the format refuses on purpose.
- Pre-scanning the text for nulls or overflowing exponents so that a Core parse returns the old answers. That
  would be a second tokenizer in front of the one being adopted.
- Raising only `Fuaran.Core.Wire`. `Row` lives in that package, so the same first-layer breaks occur, and the
  cohort moves as one.

**Consequence.** `JsonDecode.fs` keeps its parser, and the §20.1 rule-2 declaration in `GeneratedLayerTests.fs`
stays as the executable record of the two accept sets. `WIRE_FORMAT.md` §20.1 and §21.5 are unchanged. The move
becomes possible when Core carries a positional null and the 0.38-or-later raise has landed. When it does, it
deletes the parser, retires the declaration, and makes the row-7 amendment.

Roadmap: [Phase 2286](../../roadmap/phases/2286-the-reference-host-parses-through-core-with-its-own-limits-and-stops-carrying-a-parser-of-its-own.md),
[Phase 2233](../../roadmap/phases/2233-the-codec-seams-private-parser-stays-until-core-carries-a-positional-null-and-the-limits.md),
[Phase 1960](../../roadmap/phases/1960-the-ui-tier-hosts-its-own-row-codec.md), [Phase 2226](../../roadmap/phases/2226-fuaran-dotnet-moves-onto-core-s-typed-column.md).

---

## 2026-10-15 — D18: the C# `*Options` records, the C# factory members and the VB mapping builders stay hand-written

**Decided.** Phase 2241 generated the VB analyzer vocabulary and the C# enum maps from the IDL. The remaining two
authoring mirrors — the C# factory's kind-keyed members over the public `*Options` records, and the VB XML-literal
mapping builders — stay hand-written. Their drift is guarded rather than generated away:

- the positional spec construction in `src/Fuaran.UI.CSharp/Factories/` and `Fuaran.cs` (the
  SPEC-CONSTRUCTION-TRIPWIRE, held by `SpecConstructionTests`): a spec slot added to the vocabulary is a CS7036 at
  the one site that decides whether C# exposes it or passes its default;
- the re-pointed authoring-surface pin (Phase 2241): every attribute the generated analyzer vocabulary admits must
  be a settable property on the C# `<Kind>Options` record — the only route by which VB can read it — or be declared
  a GAP.

**Rejected.** Generating the `*Options` records, the factories and the VB builders from the IDL plus a declared
table of per-kind defaults (Stack vertical, Tabs horizontal, Grid 12 columns, SplitPanel 0.5, Media controls on,
Button Secondary) and wrapper types (`Text` / `OptText` over `TextSource`, `IntBinding?` over `Binding<int>`, the
Video/Audio split of Media, the row-generic `DataGridOptions`, the conveniences that lower onto Box, DataGrid and
Select). It would make the whole public C# and VB authoring surface generator output, need a defaults table the
size of that surface, and remove the tripwire, so a new field would be exposed to C# and VB by default instead of by
decision.

**Consequence.** Adding a field to a spec the authoring surfaces map is a hand edit in the C# factory (forced by
CS7036) and, where VB should read it, a C# `*Options` property (forced by the pin) — plus, as the Phase 2241 probe
showed, the F# record literals that construct that spec in `src/Fuaran.UI/Defaults.fs` and
`src/Fuaran.UI.Ops/JsonDecode.fs`. The analyzer vocabulary and the C# enum maps move on their own. Phase 2241's
deferred tasks (generating the factory members and VB builders; the probe moving all three mirrors with no hand
edit) are closed by this decision rather than built.

Roadmap: [Phase 2257](../../roadmap/phases/2257-whether-the-published-csharp-options-records-and-vb-builders-become-generated.md),
[Phase 2241](../../roadmap/phases/2241-the-csharp-vb-and-analyzer-vocabulary-is-generated-from-the-idl.md).

---

## 2026-10-13 — D17: the hole value-space mapping gets its own small package rather than widening `Fuaran.UI` or the validator

**Decided.** `toCoreSpace` and `toCoreEffect` — the projection of a hole's `ValueSpace` and `EffectClass`
onto the Core function model — will have ONE definition in a new, deliberately small package that both
`Fuaran.UI.AiTools` and `Fuaran.UI.Validator` reference. Neither existing package's dependency closure moves.

**Rejected.** (A) Giving `Fuaran.UI` a reference to `Fuaran.Core.Function`: that drags `Fuaran.Core.OpStream`
and `Fuaran.Core.Ops` into every `Fuaran.UI` consumer, Fable builds included, for a mapping a few dozen lines
long. (B) Giving `Fuaran.UI.Validator` a reference to `Fuaran.UI.AiTools`: a validator that depends on the AI
tools, the ops and the renderer core is a layering inversion a consumer restoring the validator alone would pay
for.

**Consequence.** One more package id to publish and pin, carried as its own `STABILITY.md` slot; the two copies
(Phase 2042 found them on opposite sides of the boundary) are deleted when it lands. The work is Phase 2234.

**Landed (Phase 2234).** The package is `Fuaran.UI.Core.Function`, module `Projection`: named on the
`Fuaran.UI.*` pattern for the Core package it projects onto (`Fuaran.Core.Function`), so a reader looking for
the UI side of that model finds it by name. It references `Fuaran.UI` and `Fuaran.Core.Function` only, ships
Fable sources, and is first published at 0.94.0. Both copies are deleted; `STABILITY.md`'s 0.94.0 entry records
the closure change as breaking, riding the already-breaking draft.

Roadmap: [Phase 2234](../../roadmap/phases/2234-one-home-for-the-hole-value-space-mapping-is-a-packaging-decision.md),
[Phase 2042](../../roadmap/phases/2042-core-predicates-have-one-definition.md).

---

## 2026-10-13 — D16: the decoder keeps its private JSON parser; Core's `JVal` is a value the host lowers, not a parser it adopts

**Decided.** `JsonDecode` keeps its own JSON AST and parser. Core's parser is not adopted at the codec seam, and
the AST is not deleted. The Core-facing seam is the additive entry points Phase 2059 shipped (`decodeNodeJVal`,
`decodeNodeObjJVal`, `decodeOpJVal`), which lower a `JVal` into the host's AST under the same §20 and §21
checks the text route applies, and refuse through the text route so codes, paths and messages are identical.

**Why.** Three facts, none of which a host phase may change: Core's parser is not a §21 host by Core D84
(operator ruling 2026-10-01, option b) — it caps depth at 512 against this tier's 256 and bounds no string, array
or document; Core answers `WIRE_FORMAT.md` §20.2 rows 1, 5 and 7 differently from what the format requires
(it refuses `1e999`, which must accept to infinity, and integers past 2^53 in non-canonical layout); and `JVal`
has no null, while the corpus pins null outcomes BY POSITION (`lenient/*null*` accepts by read-compat;
`reject/reject-null-*` is `WRONG_TYPE` at the null's own path), which a position-free value cannot reproduce.

**Rejected.** Growing Core with a positional null and a limits-taking parse (a closed DU gaining a case —
breaking across the cohort, and a reversal of D84); and moving the corpus's null fixtures to a position-free
form (a specification change made to suit one host's parser).

**Consequence.** The design note in `JsonDecode.fs` justifies the private parser by §20/§21 and D84, not by the
historical Fable.SimpleJson comparison. Phase 2059's deferred task closes as decided-no; Phase 2233 records the
ruling and is shipped on it.

Roadmap: [Phase 2233](../../roadmap/phases/2233-the-codec-seams-private-parser-stays-until-core-carries-a-positional-null-and-the-limits.md),
[Phase 2059](../../roadmap/phases/2059-one-json-value-at-the-codec-seam.md).

---


## 2026-10-10 — D15: a commit is resolved against the tree at lowering and flushed from the event before the fold; it views as an `Assign`, and every flushed write meets the gate on its own

**Decided (Phase 2198).** On the bounded path `CommitLocal` WRITES. The key is the `commitTo` of the `Local`
binding on the form field the commit names, the first in document order, found with the same lookup the
server-driven flush uses (`FormBuffer.tryFindFormField`). The value is the admitted event's payload member
under the field's id, which is the same protocol. Both are resolved where the tree and the event are in
view: the key at LOWERING, the value in the LOOP after the trust boundary and the confirm round trip. The
commit is rewritten into a sealed carrier (`UiWitness.CommitCarrier`, riding `Action.Dispatch`'s in-process
slot as the confirm carriers do), and the carrier views as the core's `Assign` with a literal. So the core
reads nothing new and Program needs no release (Program D46). WIRE_FORMAT §30.1 states the rule, and the
`lowers-to/` vectors pin it with the tree a commit's key is found in.

**Premises checked against the tree first.** (1) *Phase 2130's refutation holds for the per-action view.*
The action carries only a field id, and `UiWitness.view` has no tree. (2) *The server-driven channel
already flushes.* `FormBuffer.step` reads the payload member under the field's id and folds
`SetState(commitTo, value)`, gated. The bounded flush adopts its protocol rather than inventing one.
(3) *A decoded tree's `Local` has no host closure*, so the flush can honour only `commitTo`. The decoder
refuses `commitTo` beside `onCommit`, and a decoded `onCommit` is the inert sentinel. (4) *The bounded
loops fold against a FIXED base tree.* The key the demanded document names is therefore the key the fold
writes. All four held.

**The value is written as the surface sends it, with one narrowing.** The shim harvests a number input as
a number and a text input as a string, and each is written as it arrives. A buffer declaring the `Number`
codec writes only a number. A string is read under the codec's own grammar (`LocalCodec.tryNumberText`)
and anything else is refused. This is narrower than `FormBuffer.fieldFlushAction`, which stringifies the
value and re-parses it through the binding's `parse`. That reading is per slot type and so per host, and
`fuaran-rs` has no typed parse to share. A rule two hosts can state identically was preferred to one only
this host can run.

**Each flushed write meets `CanDispatch` on its own, as the `SetState` it is**, after the commit has passed
the trust boundary. A denied write refuses the event, as a denied confirm continuation does. Without this
rule, a host whose policy admits `CommitLocal` but not a write to a given key would be bypassed by a
`commitTo` the untrusted tree declares. The server-driven flush gates the same write.

**Rejected: lowering a commit to an `Assign` with no key** (2130's refused reading), and **a new core arm
for a flush** (Program D46's three alternatives). Also **rejected: rewriting the commit into a plain
`SetState`.** It would fold the same, but diagnostics would name an action the author never wrote. And a
commit whose event carried no value would read as a malformed `SetState`, where it should read as a
refused flush with its reason.

**The demanded projection of a TREE reads `UiWitness.demandWitnessIn tree`**, which resolves each handler's
commits with `lowerCommits`. The tree-blind `demandWitness` remains what a lone action reads
(`Demanded.ofAction`, a handler stage), because it has no tree to resolve in. In that position a commit is
a leaf that declares nothing, which is true of it: no loop flushes it there.

**Assumptions kept, with the evidence that would falsify each.**

- *Form field ids are unique enough that "first in document order" is the field the surface harvested.*
  Falsified by a tree with two forms sharing a field id where the second is the one rendered under the
  button. The validator's id rules do not cover form fields, so the host and the surface could then
  disagree about which buffer committed.
- *An answer to a confirm re-delivers the originating payload.* The answer's commits flush from the
  answer event's own payload. Falsified by a surface that sends the answer bare, in which case a commit in
  a continuation would find no value and refuse.

**Tidied in the same landing.** Reviewed: `UiWitness.fs` and `BoundedDriver.fs`. In `UiWitness.lower`, the
comment claiming "`CommitLocal`'s flushed value is applied as a state write by the loop before the commit
is interpreted" was false before this phase and is now made true by the flush. It is rewritten to say
which commits still reach the decline. The decline arms are KEPT, not removed. A raw action folded with no
tree (`runBoundedAction`, a server handler's stage) still reaches them, and both the view and the lowering
are total over the closed union. The other paths that 2130 described as "the decline" are the same arms,
and nothing in either file was made dead or duplicate.

---

## 2026-10-10 — D14: the program adapters move onto Fuaran.Program 0.9.0, and the server aliases take the host's query posture rather than defaulting it

**Decided (Phase 2203).** `FuaranProgramVersion` moves 0.8.0 → 0.9.0 and the two adapters and their suites
take every consumer obligation it carries in the same change (Program D42–D45): the value channel's
`OpView.Let` arm, the typed `OpReceipt`, the staged-query defect, the `Report` arm with its `Findings`, and
the demanded document at **version 11**. The proof oracles' translation views a `Let` as a value the UI
state never resolves and refuses a `Report` effect, since the staging model has no report arm (Program
D45), so no differential case draws one. The K7 envelope is re-signed over the same tree, under a new key
whose private half was never kept, because a version-8 envelope is refused by version.

**The server aliases take `QueryPosture` as their first argument, exactly as the core does.** Program D44
puts the host's declaration at the head of every posture derivation so that a staged read is named, not
guessed. An alias that passed `QueryPosture.PureRead` on the host's behalf would publish a pure-read
posture for a host whose registered evaluator is `Reaching`. Its replay posture would then read `safe`
where the runtime stages the read and refuses to undo it. **Rejected: defaulting it in the alias.** It
would keep every call site unchanged, but on a claim this tier cannot make. The conformance suite reads
each handler vector's `queryEvaluator` from the manifest and recomputes under it.

**The demanded corpus is still generated here, and the program repository's hand-moved copy has drifted
in a second vector.** Program 2186 moved its copy to version 9 by inserting `values` after `opaqueLeaves`.
In `missing-opaque-leaves`, which omits `opaqueLeaves`, that insertion had nowhere to land, which is the
mechanism D12 records for `missing-root-member`. That vector now omits four members where its description
names one. In both vectors the recorded read is the same either way. D12's consequence holds: the copy
is re-copied from this one.

---

## 2026-10-09 — D13: `Dispatch` is an opaque leaf of class `in-process`, and no host this tier ships accepts that class by default

**Decided (Phase 2194).** The UI witness views `Action.Dispatch` as an OPAQUE leaf, through the
declaration Program 0.8.0 added (`LeafDeclaration.opaque`, Program D40): reason class `in-process`,
name `Dispatch`. Its message is folded by the host's own `update`, which no walk of the tree can see
into, and a leaf that declares nothing read, in the demanded document, exactly like an action that
does nothing. Now the demanded projection names it in `opaqueLeaves`, a signed envelope over that
projection names it too, and the tree wire specification's §30.1 row and `lowers-to/` vector say so,
certified on this host and on the Rust host. A wire `Dispatch` carries only the inert sentinel and is
marked all the same: the declaration belongs to the arm, and the projection is computed from the
action rather than from where it was decoded. The confirm carriers, which ride the same slot
in-process, are not the escape and still view as the confirm they carry.

**No host coverage this tier builds accepts `in-process` by default.** Program's `HostCoverage.Opaque`
is empty unless a host calls `HostCoverage.acceptingOpaque`, and nothing here calls it:

- `Program.coverageOf` (behind `mkBoundedStrict`) reads its coverage off the effect registry, and a
  bounded client has no `update` to fold a message through, so its fold DECLINES the arm. Accepting
  the class there would claim a capability the placement does not have.
- `BoundedDriver.initStrict` and the server placement's `initStrict` take the caller's coverage, and
  declare nothing on the caller's behalf, for the reason `coverageOf` gives about host-call surfaces:
  inventing a declaration the host never made is this tier asserting something it does not know.

**Consequence:** a strict construction over a tree that contains a `Dispatch` is refused with
`CoverageFinding.UnacceptedOpaqueLeaf("in-process", "Dispatch")` until the host accepts the class.
That is a change from before this phase, when the same tree passed because the leaf declared nothing,
and it is the intended one: the strict paths promise that the host covers everything the tree can ask
for, and no bounded placement covers a message for an `update` it does not have. The DEFAULT
constructions (`mkBounded`, `BoundedDriver.init`) check no coverage and are unchanged, and the fold
still declines the arm exactly as before. A host that genuinely folds `Dispatch` through an in-process
`update`, and wants the strict check, accepts the class explicitly. The decision to accept it is the
host's, and it is visible in the host's own code.

**Rejected: accepting `in-process` in `coverageOf`.** It would keep every strict construction that
passed before passing, but on a false claim, and the class would then be accepted on a placement that
cannot perform it. That is the fail-open default Program D40 refuses.

**Rejected: a public constant for the class name here.** The class is the program core's vocabulary.
A second spelling in this tier's public surface would be one more place for the two to drift, so the
witness names it once, privately.

---

## 2026-10-09 — D12: the program adapters move onto Fuaran.Program 0.8.0, and the demanded corpus stays generated here even where the canonical copy was moved by hand

**Decided (Phase 2191).** `FuaranProgramVersion` moves 0.7.1 → 0.8.0, the first Program release cut
after the adapters moved here, and the two adapters and their suites take every consumer obligation it
carries in the same change: the widened records (`LeafDeclaration.Opaque`, `DemandedProjection`'s
`Iterations` and `OpaqueLeaves`, `HandlerArm.ReadExtent`), the prefix-first op performer and contract
(`OpPrefix`, `OpContract.at`, a LIST at `performedChecked`), the store-bound `Each` shape in the proof
oracles' translation (the UI tier views nothing as one, so the stored arm reaches the model as an
extent it never answers), and the demanded document at **version 8**.

**A withdrawn op performer is ABSENT in every coverage this tier reports, not refused by policy.**
Program D37 amended D28: with ops performed and `ApplyOps` revoked, coverage carries the key in
`Withdrawn`, the gate stays the registry's, and the demanded-effect check reports
`ServerCapabilityWithdrawn "ApplyOps"` before it asks the gate, so a session both suspended and revoked
still reads as withdrawn. The two fuaran#1986 coverage tests assert that reading, and a standing probe
rebuilds the D28 reading from the same coverage (the withdrawal moved onto the gate) and shows both
tests' assertions fail on it.

**The demanded corpus is regenerated through `DemandedCorpus.emit`, never moved by hand, and where it
and the program repository's hand-moved copy disagree the generator is right.** Program's 1991 and
2130 moved their copy to versions 7 and 8 by inserting the new members after `opaqueHandlers`; in the
`missing-root-member` vector, which omits `opaqueHandlers`, that insertion had nowhere to land, so the
copy omits three members where the vector says one. The generator omits exactly `opaqueHandlers`, and
the recorded read is the same either way (`MissingMember` naming `opaqueHandlers`). The five opaque-leaf
vectors Program authored are now generated here, byte for byte. Rejected: making the generator
reproduce the hand-move, which would publish a vector that does not test what its description says.
**Consequence:** the program repository's copy is re-copied from this one (the declared direction in
`copies.json`), not the other way.

**Rejected: declaring `Dispatch` opaque here.** Program 2130 made the mark available; adopting it on
the UI witness changes what every host's coverage reports and is fuaran#2194's change, with its own
migration. This raise declares no opaque leaf, so no host's coverage moves.

## 2026-10-08 — D11: `Confirm` is a two-event round trip on the bounded path; the pending question is host state, carried in reserved store slots

**Decided (Phase 2106).** On the bounded path a `Confirm` is two events. The GESTURE asks: it emits the
`Confirm` client effect with a token naming the confirm's address — the node id, `#`, and the
confirm's structural path in the node's action (dot-joined chain positions and continuation names, the
empty path being the action itself; the same `ConfirmPath` the server-driven host mints) — and runs no
continuation; the rest of an enclosing chain runs around it. The ANSWER is the originating event
re-delivered with `confirmToken` (a string) and `confirmAccepted` (a boolean), re-validated in full; it
folds the addressed confirm as the bounded core's `Choose` with the answer as its entry, `onConfirm`
the true arm and `onCancel` — or the empty sequence — the false. The tree wire specification's §30.1
row and the program specification's driver-semantics rule (§10.5) state it; four scenarios
(`confirm-answer-yes`, `-no`, `confirm-withdrawn`, `confirm-duplicate-answer`) pin it, and this
repository's three bounded placements and a second host reproduce them step for step.

**Where the pending question lives: host-reserved store slots, one per token, under `host.confirm.`.**
The store is the one thing all three placements already thread — the server placement's session is a
core type this repository cannot widen, and a record field on the other two would have been a second
mechanism and a breaking field addition. A tree cannot write a slot (the host-reserved prefix refuses
every tree-originated write, on every path), and it cannot READ one either: the slots are taken out of
the store before a step folds or re-resolves anything and put back after, so they are the loop's state
carried in the store, never a value a binding resolves. The precedent is the upload slot
(`host.upload.<nodeId>`): a fact only the host may state lives under the host prefix.

**The correlation rule.** An answer is admitted only when its token is PENDING and still addresses a
confirm in the node's current action; admitting it consumes the token. Any other admitted event
WITHDRAWS every pending question — a surface holds a confirmation modal, so an event that is not its
answer means the reader moved on, and a late answer must not act on a store they have since changed.
A stale, duplicate or forged answer is refused as an EVENT (the store, pending slots included, is
untouched), and the selected continuation meets the dispatch gate on its own before it runs. A
confirmation remains a courtesy and never an authorisation: a hostile surface answers yes without
asking anyone, and the gate the continuation meets is the only control.

**How a fold tells an ask from an answer: the loop addresses the action it folds.** The core's
`ActionView` has no channel for "this confirm is at path p" or "this event IS the answer", and the UI
union must not grow one — a continuation on the wire is a surface that can perform it without asking
(WIRE_FORMAT §3.6.22). So after the trust boundary admits the event the loop rewrites the action it is
about to fold, wrapping each addressed confirm in a `UiWitness.ConfirmCarrier` riding
`Action.Dispatch`'s in-process payload: an ASK carrier views as the question's leaf and lowers to the
effect; an ANSWER carrier views as `Choose`. The carrier type is this package's own and sealed, so no
decoder produces one — a wire `Dispatch` carries only the inert sentinel. A RAW `Confirm` (a server
handler's stage, `BoundedActions.runBoundedAction` on an unaddressed action) is declined exactly as
before: it has no token, so its question could never be answered.

**The demanded projection reads a separate view.** `UiWitness.demandView` makes a confirm demand its
question and the union of both continuations; every `Demanded.*` / `ServerDemanded.*` entry point,
`sign` / `verify` and the server placement's `initStrict` read `demandWitness`. It is never folded: it
would ask and run an arm in one event.

**Rejected.**
- *Stateless correlation, the server-driven host's design* (the token alone, resolved against the
  tree): it cannot refuse a duplicate answer, so a replayed yes would run the continuation twice. That
  host keeps its design; its §3.6.22 obligation is unchanged by this decision.
- *A token-to-continuation map holding the BRANCHES* rather than the tokens: the continuation is
  re-read from the node's current action, as §5.2 of the program specification already required, so
  only the question needs to be remembered.
- *A new arm in the bounded core's view, or a core change to carry the address*: the core is another
  repository's contract, and the carrier needs none.
- *The ordinal of a confirm among a step's emitted effects as its token*: an unresolvable prompt asks
  nothing, which shifts every later ordinal; a path does not move.

**What the proof oracle covers, stated rather than left to be assumed.** `proofs/program/BoundedFold.fst`
models the fold over RAW actions under `UiWitness.witness`, and its differential host feeds it raw
actions — the oracle's view of a confirm is unchanged (a leaf its lowering declines). The ask carrier's
emitted question and the answer carrier's `Choose` are outside that corpus: the `Choose` arm is the
core fold's own, modelled generically, and the ask's emit is pinned by the driver-semantics scenarios
and `ConfirmRoundTripTests`, not by a theorem.

---

## 2026-10-08 — D10: UI actions keep their compact spelling and lower to the program core by a table; a generic action wire is deferred

**Decided (Phase 2103).** The fourteen `Action` arms keep their UI spelling on the wire. Their
meaning on the bounded path is a **lowering** onto the bounded program core's action view
(`Fuaran.Program.Bounded`'s `Sequence` / `Assign` / `Call` / `Leaf`), stated as a normative table in
the tree wire specification (WIRE_FORMAT.md §30) and pinned by its `lowers-to/` vectors, which this
repository certifies through `UiWitness.view` and a second host certifies through its own bounded
loop. Before this the mapping existed only in those two hosts' code.

**Rejected: re-spelling every action in a generic `Sequence` / `Assign` / `Leaf` form.** Measured, not
estimated, by a throwaway script (not shipped) over the conformance corpus — every parseable `.json`
outside `reject/`, 893 documents, 101 actions at the five action positions it holds (`onClick`,
`onConfirm`, `onCancel`, `onDismiss`, `onSubmit`); 30 deliberately malformed inputs could not be
parsed and were skipped — and over the prompt pack's `few-shot.jsonl` (18 records). Two generic
spellings were measured, both canonical (Ordinal keys, compact): **minimal** — `Chain` becomes
`{"$type":"Sequence","members":[…]}`, `SetState` becomes `Assign` with `valueFrom` renamed `from`,
`Call` is unchanged, and every other arm becomes `{"$type":"Leaf","leaf":"<arm>","args":{<its other
members>}}`; and **self-declaring** — the same, with each leaf also carrying the §30.1 declaration
(`"declares":{"effectKinds":[…]}` or `{"hostCalls":[…]}`), which is what a host that does not know this
vocabulary would need in order to read anything off a leaf at all.

| Measure | Minimal | Self-declaring |
|---|---|---|
| Corpus: bytes added | +1,154 | +2,662 |
| … as a share of the 4,825 bytes of action sub-documents | +23.9% | +55.2% |
| … as a share of the corpus's 2,177,426 bytes | +0.05% | +0.12% |
| Prompt pack: bytes added (2 actions, both `Chain`, 52 bytes) | +14 | +14 |

Per arm over the corpus (occurrences, then bytes added minimal / self-declaring): `Chain` 41, +287 /
+287 (+7 each); `Dispatch` 13, +182 / +182; `Notify` 12, +276 / +1,058; `Call` 9, 0 / 0; `Navigate` 7,
+161 / +441; `SetState` 7, −19 / −19; `WriteToClipboard` 4, +92 / +284; `Confirm` 2, +46 / +46;
`Invoke` 1, +23 / +92; `AiTool` 1, +23 / +90; `ReadFileBody` 1, +23 / +67; `Focus` 1, +23 / +60;
`CommitLocal` 1, +23 / +23; `Print` 1, +14 / +51. Each arm's figure is its own spelling's change,
its children's excluded, so the column sums to the total.

**Why the compact spelling is kept.** The byte cost is real for what it buys and small in absolute
terms, so it does not decide this alone. What decides it is that a generic spelling buys a host that
does not know this vocabulary nothing it can act on: a leaf it cannot perform is still a leaf it
cannot perform, whichever way it is spelled, and the only thing a generic reader gains is the
declaration — which the table already states, once, where every host reads it, instead of in every
document. Against that, the migration would touch every emitter, every decoder, the corpus, the
prompt pack and every stored emission, for a spelling that is a quarter to a half longer where
actions are, in exchange for nothing a current host needs. The two hosts that run actions on the
bounded path agree on the table under its vectors today.

**Revisit when any of these holds:**

1. a second domain's client-side actions must run on a host that is not .NET — at which point a
   domain-neutral action spelling has a consumer the table cannot serve;
2. the program specification's own second-domain condition (its §11.3 deferral of a generic
   instantiation over a second domain) is met; or
3. keeping the per-host lowering implementations in agreement costs more than the migration would —
   measured as the `lowers-to/` family's maintenance across hosts, not asserted.

**Consequence.** A host that runs actions on the bounded path certifies `lowers-to/`. An arm added to
`Action` needs a §30.1 row and a vector in the same change-set: the family's manifest lists the arm
set, and both certifying hosts fail when their closed union and that list disagree.

---

## 2026-10-04 — D9: the program UI adapters take UI-family ids before their first release from here

**Operator decision, 2026-10-04 (Phase 2022).** The two adapters that instantiate the bounded program
core over this tier's types arrived here in Phase 2012 under the ids they had carried in the program
repository, `Fuaran.Program.UI` and `Fuaran.Program.Server.UI`. They are renamed **`Fuaran.UI.Program`**
and **`Fuaran.UI.Program.Server`** — package id, assembly, project directory and root namespace — and
their test, parity and benchmark projects follow as `Fuaran.UI.Program.*`.

**Why.** Since Phase 2012 the adapters live in this tier, depend on it, and version in its lockstep
line; the program core references nothing here. A `Fuaran.Program.*` id on a package this repository
releases says the opposite of that dependency — it reads as a member of the core's family, released
on the core's line, which is the confusion that the move existed to remove. Under the UI prefix the
id says where the package is released, what it depends on, and whose version line it follows.

**Why now.** This is the cheapest point the rename will ever have. Nothing has been published from
this repository under the old ids — the 0.91.0 slot that carries them is an untagged draft — and the
registry's publishing trust for them has not been set up here. After a first release a rename costs
every consumer of that release a second migration; before it, the only consumers are those of the old
ids' last version, 0.7.1, published from the program repository, and they take one move (new ids, the
version jump, new `open` lines) instead of two.

**Consequences.** `STABILITY.md`'s 0.91.0 slot records the rename as breaking for anyone who took the
old ids, and names 0.7.1 as their last version. The old ids are deprecated on the registry in favour
of the new ones once the new ids are published; that is an act on the registry, outside this
repository. The publish workflow's id filter needs no adapter-specific arm any more: every package
this repository packs again carries a `Fuaran.UI.*` id. The program proof models and extractions under
`proofs/program/` are byte copies of the program repository's files and keep their wording; only the
host and project names that point at them moved.

**Rejected.** Keeping the old ids — it leaves a package family prefix that no longer matches the
repository, the version line or the dependency direction, and the rename only grows more expensive.
A forwarding package under each old id — a second package to version and release for consumers who
can change one reference, when the registry's deprecation pointer already tells them where to go.

---

## 2026-09-23 — D8: the temporal vocabulary is renamed on the 0.2.0 clean-break precedent, riding the untagged 0.86.0 draft — not a profile major

**Operator ruling, driver session, 2026-09-23 — recorded before any renamed byte (Phase 1811, task
1).** Phase 1811 renames the temporal family so the names say what the controls already do: the
form-field kinds `Date` → `DateTime` and `DateRange` → `DateTimeRange`, the enum `DateVariant` →
`DateTimeVariant` (its cases `Date` / `Time` / `DateTime` unchanged), the pair record `DateRangePair`
→ `DateTimeRangePair`, and the formatters `Format.Date` → `Format.DateTime` and `CellFormat.Date` →
`CellFormat.DateTime`. `DateStyle` does not move — it still styles only the date part, beside
`TimeStyle`. Four `$type` discriminators move on the wire; two type names move in the IDL, the schema,
`enum-tokens.json` and every host's types. The vocabulary-growth charter (§4.2) classes a rename as a
major-version act, and the phase's first task was to rule on the **versioning vehicle** between

- **(a) a profile major** — `core@1.x` → `core@2.0`, a new `/vN/` + `$id`, `Foreign` hard-refusal
  for every old consumer and a generated migration shim per host (WIRE_FORMAT §15.4's
  removal/rename row), and
- **(b) a coordinated clean-break revision on the 0.2.0 precedent** (WIRE_FORMAT §1.1) — one
  change-set across every host in the §11.0 roster, the corpus regenerated on the new bytes in the
  same change-set, sanctioned by §15.4's pre-1.0 posture.

**Ruled: (b).** The operator's words, against the driver's recommendation of (b) with the ground
below: *"on 1811, do as recommended."*

**The ground.** The fuaran-dotnet `0.86.0` slot is a **draft**: untagged, and pinned by no
public-path consumer. Phase 1810 minted it as BREAKING (its `timeStyle` entry in `STABILITY.md`), and
Phase 1812 rode it. Under the draft-slot rule a change of the same class as the draft already carries
RIDES the slot, so 1811 **rides 0.86.0** — it appends to that `STABILITY.md` entry and moves no
number. A profile major would have been the vehicle for a rename that reaches a *released* consumer;
none does, and spending the profile's major counter on a pre-1.0 rename that no shipped reader has
to negotiate would make the counter say something no consumer can act on — the same reasoning §15.4
records for the optional-field exemption (Phase 1670), applied one row down.

**What the ruling obliges, and where the old names survive.** Every host moves in ONE change-set:
the F# reference, the TypeScript, Python, Go and Rust codecs, and the Swift and Kotlin render
projections, with both bundled corpus snapshots re-synced and re-declared in the same landing window.
The old `$type`s survive **only as §16 lenient-ingest aliases** — `Date`, `DateRange`, `Format`'s and
`CellFormat`'s `Date` each decode to the new name and re-encode canonical — and the canonical encoder
never emits them. That is a departure from the pure 0.2.0 form, where retired names were a hard
decode error, and it is recorded rather than smoothed over: §16 admits a shorthand on evidence that
models emit it and rules out backward compatibility as a ground, so these four aliases are listed in
the §16 table on the same footing as the 0.28.0 column-member aliases (Phase 1821) — kept by this
ruling, never taught, pinned by the corpus. The invented spellings the rename exists to close —
`Time` and `TimeRange` — ARE admitted on §16's own ground, normalising to `DateTime` /
`DateTimeRange` with `variant: "Time"`.

**Rejected.** (a), for the reason above. Also rejected: leaving `Format.Date` / `CellFormat.Date`
behind while the form fields move — `Format.DateTime` is an honest name only once the formatter
renders a time, which Phase 1810 made true, and a family that says `DateTime` on the input side and
`Date` on the presentation side would re-open exactly the discoverability gap the rename closes.

**Consequence a behind reader carries (§15.3).** A reader that predates this change-set meets
`DateTime` / `DateTimeRange` as an unknown discriminator, materialises a transport-only `Unknown`,
preserves the bytes verbatim, and renders the placeholder (or the author-declared `fallback`, Phase
1812). That is the cost the chosen vehicle carries instead of a `Foreign` refusal, and it is the
correct one: the old reader cannot destroy what the new producer authored.

---

## 2026-09-10 — D7: three claims about the language tier that turned out to be false, and the boundaries they mark

**Why they are here rather than in a work log.** Each was written down as a defect, survived long
enough to be planned against, and is wrong for a reason that will produce the same wrong belief
again. What follows is the corrected model in each case, so the next reader meets it before the
mistaken one. (Phase 1646.)

**1. A "required record member" cannot be missing at pre-emit, and a validator family over them
would fire on nothing.** The claim was that every required member of every record reachable from a
kind is unguarded at the pre-emit layer, generalising FUARAN108's shape, with `FormField.required`
as the instance. It is false at this layer by construction: pre-emit validation walks a
`Node<'Msg>` the host has already built, and an F# record's required member always has a value —
there is nothing absent for a rule to find. FUARAN108 is not the same shape either; it reports a
member that is PRESENT and resolves to nothing, which is a question a validator can ask.

The observation behind the claim was real but belongs one boundary away: an emitting model omitted
`required` and the DECODER refused the document (`MISSING_FIELD`). That is the decoder doing its
job. The gap it exposes is in the TEACHING — the material a model is given enumerates the required
fields of every KIND, and `FormField`, `TreeItem`, `SwitchCase` and `TabHeader` are records, so
their required members are taught by nobody and guarded by nothing that measures teaching. That
guard lives in the evaluation harness, which is not this repository, and it is a piece of work in
its own right rather than a tidy-up.

**2. A no-op `Action` is a NAME, not a wire case.** `ButtonSpec.OnClick` and `FormSpec.OnSubmit` are
required, and an enhancement-driven control — one whose behaviour comes from a host enhancement over
the rendered element rather than from the document — genuinely raises nothing. `Action.Chain []` is
already exactly that, on every host and in the corpus; what it lacked was a name, which is why it
read as an oversight at every call site. `Action.none` is that name and encodes to the bytes an
empty chain has always encoded to.

A new wire case was considered and refused on the [vocabulary charter](VOCABULARY.md)'s own ground:
it would be a near-synonym of a shipped case, indistinguishable in meaning, and it would cost a
codec arm, a schema alternative and a corpus fixture on every conformant host to express something
the format already expresses. Making `OnClick` optional was refused separately — a control whose
gesture is unstated is a control nobody can reason about, and "raises nothing" said explicitly is
worth more than said by omission.

**3. A dialect pair whose CANONICAL side does not decode is not a lossy normalisation.** The pack's
lenient-dialect proof reported `1 of 40 pair(s) failed the loss-free proof`, which was read twice as
a shorthand that loses information. It is not one. The pair is a teaching COUNTER-EXAMPLE — a
`Metric` whose value is the formatted string `"1h 20m"`, introduced in the pack by the words *this
exact emission fails to decode* — so the canonical side has no decoded value for the dialect side to
differ from, and the verifier had recorded that correctly as `canonical-fail` rather than `lossy`
all along. Only the summary line added the two together.

The lesson is about the report, not the pack: a check that collapses two verdict classes into one
sentence will have that sentence believed. `dialect-verify.fsx` now counts and words them apart, and
the advisory tier's fallback for a non-decoding hand block is what it always was — the mechanism
working, not a defect to chase.

---

## 2026-09-02 — D6: writing direction is a DOCUMENT fact and a BOUND-TEXT fact; it is not on the wire

**Decided.** Direction enters a Fuaran page at exactly two places, and neither is a wire slot.

1. **The document declares one direction, derived from its locale.** A host says which language the
   page is in — `LocaleSource.Explicit "ar-EG"`, or its ambient locale — and `lang` + `dir` on
   `<html>` follow from that one declaration. The direction is never passed separately, so the two
   cannot disagree. `Formatting.textDirection` is the derivation, shared by every arm.

2. **A display leaf whose text is RUNTIME-BOUND carries `dir="auto"`.** The renderer emits it on the
   node wrapper; the browser then resolves that element from its own first strong directional
   character. The policy is `Accessibility.isBidiIsolated`, kind-level and total, so a new kind
   forces an answer rather than defaulting to silence.

Everything between those two — the layout — is handled by CSS logical properties in the reference
stylesheet, which mirrors from the document's `dir` with no override block and no second sheet.

**The slot set, and why it is that set.** `TextSource.Bound` only. `Literal` is the author writing in
the document's language and `I18n` is a host-resolved translation of the document's own locale; both
are already correct under the document's `dir`, and `auto` on them would let one stray character
re-lay-out a line the author controls. `Bound` is the only case whose direction genuinely cannot be
known at author time. And only on a **display leaf**: `dir` inherits, so `auto` on a layout container
would resolve ONE direction from the first strong character anywhere beneath it and impose it on
every child — the opposite of what a mixed-direction page needs. Data surfaces that own per-cell
emission (`DataGrid` / `Chart` / `Map`) are excluded for the same reason, and `Custom` because this
library cannot know what a host-rendered body puts on the page.

**The wire question — ASSESSED, and the answer is NO.** A per-node direction override was considered
and is **not** admitted to the wire. The vocabulary charter's gate asks for a demonstrated
inexpressible case, and none was found:

- *A page in one language.* Expressible: the document's locale.
- *A page whose data is in another language than its chrome.* Expressible: `dir="auto"` on the bound
  leaves, which is strictly better than a wire slot because it needs no emitter to know the
  direction of a value it is passing through.
- *A region deliberately fixed against its content* — a code block, a table of Latin identifiers on
  an Arabic page. Expressible: `ExtraAttributes` does not carry `dir` (its allowlist is `data-*` /
  `aria-*`), but a **host** composes such a region in its own shell or its own `Custom` renderer,
  which is where a deliberate override belongs; a tree emitted by a model has no business asserting
  one.
- *A single mixed run inside one text value* — Arabic and English in the same sentence, each needing
  its own embedding level. **Genuinely not expressible**, and it is not expressible by a per-node
  slot either: it needs per-SPAN markup inside a text value, which is a markup question
  (`NodeKind.Markdown`'s territory) rather than a direction question. Recorded as the one open case;
  it does not motivate the slot that was under consideration.

So the wire is unchanged by this phase, which is the outcome the assessment was there to establish
rather than to assume.

**Rejected.**

- **A `dir` slot on every node.** Would put a presentational attribute in a semantic tree, and every
  emitter would then have to decide it for every node — with no better information than the browser
  has, and usually worse, since the emitter often does not know the value being bound.
- **Emitting `dir="ltr"` / `dir="rtl"` rather than `auto` on bound leaves.** Requires the renderer to
  guess a direction from a string, which is exactly the analysis the browser already performs
  correctly and to spec.
- **An `[dir="rtl"]` override block in the stylesheet.** Mirrors the page but cannot un-mirror a
  nested LTR island, which is the case a real mixed-direction document is made of. Logical properties
  scope correctly by construction; the catalog's `?dir=rtl` harness exists to show the difference.

**Consequences.** No wire change and no vocabulary change. The reference stylesheet's inline-axis
rules are now logical, so **every host tier's byte-copy inherits the mirroring** — but a tier's own
document SHELL does not, and each must derive `lang`/`dir` from its own locale seam
([Phase 1128](../../roadmap/phases/1128-platform-baseline-host-adoption.md)). The Giraffe shell's
hardcoded `lang="en"` is gone: a shell that declares no locale now emits no `lang` and no `dir`,
because asserting English about a document nobody made a statement about is the defect this phase
exists to remove, not a safe default.

Roadmap: [Phase 1114](../../roadmap/phases/1114-rtl-bidi-document-language.md).

---

## 2026-08-20 — D5: this tier owns its vocabulary; Fuaran.Core ships only the engine

**Decided.** The IDL **engine** is a package — `Fuaran.Core.Idl`, distributed from Fuaran.Core 0.4.0
alongside the rest of the spine. A **vocabulary** — the `Idl` value describing this language's kinds,
unions, enums and records — is not something the engine's repo distributes. It is data belonging to
the domain whose contract it describes, and for the UI wire model that domain is this repo.
Fuaran.Core's DECISIONS.md D14 states the same rule from the other side.

**Rejected: a shared vocabularies package.** The UI vocabulary sitting in a `Fuaran.Core.*` package
would make every kind this language admits a release of the substrate repo, put one release cadence
across every domain's wire, and bake a single domain's name into the substrate's identity
permanently. `VOCABULARY.md`'s admission gates are written and enforced here; the artefact they
govern should not live where the gate does not run.

**The consequence for a second domain, which is the point.** Before 0.4.0 the engine was
`IsPackable=false`, so no workspace could consume it and this tier was necessarily the only domain
using it — via a byte-copy of the generated artefact out of the substrate repo's own test project.
That is not a distribution mechanism; it is the absence of one. Any domain can now
`PackageReference` the engine, declare an `Idl`, and generate its structural layer without either
the declaration or the output passing through anyone else's repo.

**What has NOT moved yet, stated plainly rather than implied.** `uiIdl` and its declared-support
record are still in Fuaran.Core's test project, because they are also that repo's only full-scale
engine-certification fixture — seven suites read them to certify corpus byte-parity, the
compiled-codegen drift guard, the schema leg, the op leg, the diff classifier and the cross-host
fuzz. Neither route out is sound today: a package dependency from the substrate onto this tier
closes a cycle in the feed (this tier already depends on `Fuaran.Core.Idl`), and a compile-link
across a sibling checkout would make that repo's build depend on a checkout it does not control.
Nor can `idl.json` stand in for the declaration — `Artifact` renders, it does not parse, and the
generator needs the declared-support record and the host prelude besides.

So the vocabulary's arrival here is staged, and `scripts/sync-generated-layer.ps1` is **demoted
rather than retired**: its default is now the drift check, and the byte-copy is behind an explicit
`-Adopt`. The copy stops being the mechanism and becomes an opt-in adoption step — which also
removes a live hazard, since a bare run of the old script once erased 292 lines of a tier that was
legitimately ahead. The check is enforced on every push by `apply-parity-fable.yml`, so the two
copies stay pinned rather than trusted.

**When it retires.** Once the vocabulary lands here, the check becomes an in-process
regenerate-and-compare against the packaged engine, with no sibling checkout involved at all. The
`.fantomasignore` entry for `src/Fuaran.UI/Generated.fs` survives that change unaltered — the file
is generated output either way.

**CLOSED 2026-09-03 (fuaran#1181).** The staging above is finished, and the two paragraphs before
this one are kept as the record of why it took two steps rather than as a description of the tree.
What changed: `fuaran-core#114` made `Artifact.parse` a total inverse of `Artifact.render` and gave
the declared-support record and the host-prelude reference a canonical document of their own
(`support.json`), which removed the blocker this decision named — "`Artifact` renders, it does not
parse, and the generator needs the declared-support record and the host prelude besides". So the
vocabulary is here, in `src/Fuaran.UI.Idl/`: `Vocabulary.fs` and `Support.fs` (the declaration), and
`idl.json` + `support.json` rendered from them and committed beside them. The third member of the
triple, the host prelude, was already here — `src/Fuaran.UI/HostPrelude.fs`, which the support
document NAMES rather than inlines.

`scripts/sync-generated-layer.ps1` is deleted, and `apply-parity-fable.yml`'s job is the in-process
check: `src/Fuaran.UI.Idl.Tests` parses the two committed artifacts **from bytes**, emits the
structural layer through the packaged `Fuaran.Core.Idl` / `.Codegen`, and byte-compares
`src/Fuaran.UI/Generated.fs`. One checkout, no sibling repo, no token, and — the property the old
guard lacked — it FAILS rather than exits 0 when it cannot find what it certifies against.

**No cycle was closed in the feed**, which is what this decision was most careful about. The
dependency direction is unchanged: this repo consumes `Fuaran.Core.Idl` and `.Codegen`, the
substrate consumes nothing of ours. `src/Fuaran.UI.Idl` is `IsPackable=false`, so the engine
dependency stops at the vocabulary and never reaches a shipped `Fuaran.UI.*` package.

**What is left on the substrate side** is the fixture's deletion, which is `fuaran-core#123`'s work
and depends on this landing first — deliberately, so no interval exists in which the domain has no
vocabulary. Until it runs, `tests/Fuaran.Core.Tests/UiIdl.fs` and `UiIdlSupport.fs` still hold the
first ~2,492 and ~423 lines this repo now owns; the remainder of each file, and `UiGenerated.fs` and
`UiHostPrelude.fs`, are that repo's own certification fixture and are its call, not ours.

## 2026-08-20 — D4: the accessibility projection targets the node's semantic element, not its wrapper

**Decided.** A node's `Accessibility` projection — and the `aria-*` half of `ExtraAttributes` — is
emitted on the node's **semantic element**: the single element the kind body renders, when that
element rather than the wrapper carries the node's semantics. The set is closed and currently three
kinds: `Link` (`<a>`), `Button` (`<button>`), `Image` (`<img>`). Every other kind keeps the
projection on the wrapper `<div>`, unchanged.

Membership is a property of the body, tested by three conditions that must all hold:

1. the body is a **single root element** — not a container of siblings, not a label-wrapped control;
2. that element carries **native semantics of its own** (an interactive role, or a graphic), so a
   `role` / `aria-*` on an ancestor `<div>` is announced against the wrong node;
3. the element **is** the node — nothing else in the body competes for the accessible name.

Before this, every renderer had exactly one a11y emission site and it was the wrapper, with no seam
by which a kind could opt in: `renderKind` was never passed `node.Accessibility` in any tier. So the
placement was not a per-kind decision that happened to be wrong for `Link` — it was a uniform
architecture that had never been asked the question. The observable cost: a nav projection marking
the current page with an `aria-current` extra-attribute put it on the wrapper `<div>`, and the host
had to reach the anchor with a descendant CSS selector; and `AriaRole.Link` / `AriaRole.Button` on a
node whose body already renders an `<a>` / `<button>` announced two interactive elements where the
author declared one.

**Rejected — a per-kind opt-in list.** It has no falsifier: a kind joins when someone remembers, and
nothing tells a reviewer whether a new kind belongs. Stating the rule as a property of the body means
the vocabulary charter (`VOCABULARY.md`) can answer it once, at admission, for every kind that
follows.

**Rejected — including the form-field kinds** (a tempting reading of "the body is the semantic
element"). `Select` renders `<label><span>…</span><select></label>`: the control is not the body root
(condition 1) and the wrapping `<label>` already supplies an accessible name (condition 3), so a
forwarded `aria-label` would compete with the one the author wrote. Field-level targeting is a
different feature — it needs a per-kind target selector, not this predicate — and is deliberately not
in this rule.

**`ExtraAttributes` splits by prefix, deliberately.** `data-*` stays on the wrapper because it is
addressing: it sits beside `data-fuaran-node-id`, which layout observers, DOM-snapshot hooks and the
in-page introspection surface scan for, and moving it would move the node's address. `aria-*` follows
the projection, because an `aria-*` hatch is an accessibility attribute and belongs where the
accessibility attributes are — that half is the whole of the `aria-current` defect above. On a
non-forwarding kind the split is unobservable: both halves land on the wrapper, in the same
key-sorted order as before.

**Two limits, stated rather than assumed away.** The protected-email `Link` variant renders an
entity-encoded opaque anchor string on the server tier, so the projection lands on its wrap `<span>`
— the only element that arm owns in *both* tiers, and client/server parity outranks reaching one
tier's anchor; writing attribute names into a `dangerouslySetInnerHTML` payload would open a new
injection seam and was declined. And the predicate is **kind-level** by construction, because the
wrapper must decide before the body is rendered and the only thing it has then is the `NodeKind`;
where an arm has a runtime branch, the arm owns placement within its own body.

**Consequence.** Breaking for consumers pinning rendered DOM — host CSS or DOM-snapshot tests
selecting `role` / `aria-*` on a `Link` / `Button` / `Image` wrapper now find them one level in. The
wire is untouched: no field, no encoding and no fixture moves, and a decoded tree renders the same
information at a different address. Every conformant host that emits DOM owes the same placement, or
the emitted DOM forks by host.

---

## 2026-07-28 — D3: the IDL reaches full `Binding` parity by hosting foreign codecs, not by re-modelling them

**Decided.** The generated `Binding<'T>` now carries every case the hand-written encoder can emit
(`Transform`, `Selection`, `I18n`, `Filter.defaultValue`, and host-only `accessor` slots on `Query` /
`Selection` included), and the full 85-fixture node corpus round-trips through the generated layer
alone. Four modelling decisions carry it, each a shape the swap (692–694) inherits:

1. **A hosted slot (`THosted`) delegates to a host codec instead of re-modelling its vocabulary.**
   `Binding.Transform`'s `source` / `pipeline` are real `Fuaran.Core.DataSource` / `Fuaran.Core.Transform`
   values encoded by `ColumnCodec` / `DataFrameCodec` — the codecs the evaluator already trusts, under
   the same `Canon` discipline, so the composite splices in canonical. Re-modelling the DataFrame
   vocabulary as IDL unions was rejected: it would mint a second set of types beside the ones
   `DataFrame.evalPipelineInEnv` consumes, and the two would drift. Everywhere except the generated F#
   (schema, TS backend, interpreter, sampler) a hosted slot is verbatim JSON, exactly like `TJson` —
   its content is the host codec's business.
2. **Obj-erased binding positions instantiate at `JVal`.** `Transform.params[].from` and `I18n.args`
   are `Binding<obj>` in the hand-written tier, encoded best-effort; the generated layer uses
   `Binding<JVal>` — typed, verbatim, byte-faithful. `TOpaque` was rejected for these positions: it
   erases a real `defaultValue` to a sentinel, which is silent data loss (the D1 argument, again).
3. **Absence is authorable.** Every control `value` slot (and `Modal.onDismiss`, and the grid's
   `value`/`field`, `rowKey`/`rowKeyField` siblings) is `option` in the generated types because the
   wire says absence is legal (Phase 596 auto-bind, Phase 425/426). The context-dependent synthesis —
   absent value ⇒ `Filter(name)` / `State(field id, placeholder)` — stays policy in the hand-written
   decoder ABOVE the structural layer; structure carries absence as absence. Consequence for the swap:
   the generated types can express "auto-bind me" (`None`) where the hand-written types must replicate
   the synthesis by hand — strictly more expressive, and a shape change at every construction site.
4. **The `Range` value's transparent Static is a SLOT convention, not a union one.** `Binding.Static`
   of a range pair encodes as the bare `{"max":…,"min":…}` object; other cases stay `$type`-tagged.
   The slot carries its own hosted codec over the generated `encBinding`/`decBinding` + a `RangePair`
   record (the IDL has no tuple type; the record IS the wire object, so the hand-written
   `float * float` becomes `RangePair` at the swap).

**Not modelled — `Deferred<'T>` (`Pending`/`Ready`/`Error`).** It is not a `Binding` case and not wire
vocabulary at all: it is the resolver's runtime envelope for an `Invoke` in flight ("a runtime value;
not wire-serialised"), and the corpus carries no occurrence. It stays a hand-written runtime type,
untouched by the generated layer and by the swap.

**Also corrected in passing.** The IDL's separate `FilterKind` union was pre-0.2.0 drift — the
hand-written `FilterSpec` holds a `FormFieldKind` (the filters-unification), so the IDL now does too,
and the drifted union is deleted.

---

## 2026-07-27 — D2: a closure's HOST type is free, so the generated layer can be the authoring type

**Decided.** A function-typed slot declares its host signature in the IDL (`TFn`), and any type
transitively holding one is generated generic in `'Msg`. The IDL-generated structural layer therefore
*is* the authoring type — `Node<'Msg>` — rather than a `'Msg`-erased projection of it. There is no
handler table, no closure address, and no author facade.

**Why.** The encoder never reads a closure. It emits the fixed sentinel `"<closure>"` and moves on;
the decoder reads presence only. Nothing downstream of the declaration depends on what the slot's
host type is — so the host type was always free, and erasing it to `unit` was a convenience of the
first generator (Phase 317), not a property the wire requires. Once that is seen, the `'Msg` can stay
in the tree exactly where the hand-written tier already puts it.

**Rejected — the handler table.** The programme was planned around addressing each closure by
`(nodeId, slot)` or a positional path, holding the closures in a side table keyed by that address,
and reuniting them at render time. Four things were wrong with it, in ascending order of severity:

1. It needs an addressing scheme, and both candidates have real costs — a path is invalidated by any
   `TreeOp` that moves a node; a minted id must ride the wire or a side channel.
2. It needs `TreeOp` laws for what happens to a binding when its node is replaced, moved or deleted —
   a whole phase of work, and a binding that silently survives onto a *different* node is worse than
   one that errors.
3. It puts `'Msg` on a *pair* while the tree stays monomorphic, so every signature in the renderer and
   apply engine threads a type parameter that no longer matches the thing it describes.
4. **It solves a problem that does not exist.** All of the above is machinery for reattaching
   something that never had to be detached.

**Rejected — the projection** (`toGenerated : Node<'Msg> -> Generated.Node`, feeding the generated
encoder). A case per kind and a line per field is comparable in size to the 2,282-line encoder it
replaces, `Types.fs` survives, and the mirror count does not fall. It buys a rename of where the
mirror lives at the price of a second surface to keep in step.

**Corrected — node ids ARE unique.** The programme recorded "node ids are not unique" as settled
evidence, on the strength of 4 of 85 corpus fixtures repeating one. Measured rather than read: the
tier's own `PreEmitValidate` refuses **exactly those 4** with `DuplicateNodeId`, the validator's
`FUARAN001` is an *Error* citing "§4g op-target stability", the session-bundle path refuses such a
tree outright, and every `TreeOp` addresses by `NodeId` alone — so a duplicate is already ambiguous
for `UpdateProp` and `RemoveNode`, quite apart from handlers. Uniqueness is an invariant the corpus
violates, not a property the language lacks. This does not revive the handler table (it is rejected
on its own merits above), but the record should not stand on a false premise. The four fixtures are a
corpus defect, tracked separately.

**Consequences.**

- **The wire is untouched.** `UiGenerated.fs` regenerates byte-identical, and no corpus fixture moves.
  `'Msg` is a host-side type parameter; it has no wire projection.
- **The decoder is the storage shape.** A closure cannot be rebuilt from `"<closure>"`, so
  `decodeNode` returns `Node<obj>` with declared placeholders in the closure slots — the same
  boundary the hand-written `decodeNodeObj` / `WireTree` already draws, reached independently.
- **`'Msg` does not leak.** The fixpoint puts it only on types that genuinely dispatch: on the real
  vocabulary `Binding<'T>` stays msg-free, because the tier already obj-erases exactly where a `'Msg`
  parameter would be inconvenient (`LocalBinding.OnCommit: 'T -> obj`, `Action.Call`'s
  `onResult: obj -> 'Msg`). The spike proves the fixpoint respects that.
- **Fable is unaffected**, checked rather than assumed: the generated shape is now compiled by the
  `fable-smoke` gate on every verify run.

**Open questions this leaves for adoption.**

1. **Host types in a signature.** `TFn.FSharp` is free text, so a signature naming a type the
   generated module does not have in scope (`BindingContext`, `FileRef`) will not compile. Either
   those types move into the IDL or the module needs a configurable `open` prelude.
2. **`Action.Dispatch of 'Msg` is not a closure.** Its `'Msg` is a wire-*omitted* value, not a
   sentinel — a distinct case from `TFn`, needing a "host-only field" optionality that `Node.Motion`
   and `Node.ExtraAttributes` (`WIRE_FORMAT.md` §9) would share.
3. **A per-type-parameter placeholder.** `Binding<'T>.Computed.fn` decodes to a placeholder that must
   produce a `'T`, which cannot be conjured. The hand-written decoder threads a real placeholder value
   per parameter; the generated one should take one alongside each `decT` codec.

**Where it is enforced.** `Fuaran.Core.Idl.Gen.msgCarrying` (the fixpoint); the `Idl.Spike` mini-IDL,
whose `Tabs` kind and `Binding.Computed` case exercise all three legs and are compiled, snapshot-
gated and Fable-gated on every run.

Roadmap: [Phase 689](../../roadmap/phases/689-handler-binding-design-and-spike.md), and the programme
at [generated-authoring-programme.md](../../docs/domain-explorations/generated-authoring-programme.md).

---

## 2026-07-26 — D1: the wire model has no `null`; absence is structural

**Decided.** `null` is not a value in the Fuaran wire model. It appears in no canonical emission,
in any position, on any host. Absence is expressed **structurally**, by omitting the key.

**Why.** F#'s rejection of null is one of its strongest features, and null is the standing regret of
most languages that carry it. A value that inhabits every type defeats the point of having types.
Fuaran is a typed tree with a canonical serialisation; admitting null would put a hole in every slot.

**What this changed.** The format already said so — rule 4: *"never synthesise `null`"* — but two
positions carved themselves out and emitted it: the obj-erased `Binding.Static` seam, and
`Binding.State.defaultValue`. Both now omit:

| Before | After |
|---|---|
| `{"$type":"Static","value":null}` | `{"$type":"Static"}` |
| `{"$type":"State","defaultValue":null,"key":"k"}` | `{"$type":"State","key":"k"}` |

**Rejected.**

- **A dedicated `Unset` binding case.** Does not compose: `State` still needs its `key`, so you would
  carry `Unset` *and* the key — two concepts where one suffices — and it costs a vocabulary-charter
  admission for a case that adds no information.
- **Typed empty** (`""` / `[]` / `0`). Conflates "no selection" with "selected nothing". That is
  null's trap wearing different clothes, and it is worse than null because it is undetectable.
- **Adding `JNull` to `Fuaran.Core.Wire.JVal`** so the substrate could represent what the wire
  contained. This was the obvious fix and it is the wrong direction: it would have propagated null
  *into* the shared substrate, breaking a public DU across three estates to preserve a mistake.

**Consequences.**

- **Decoders still accept `null`** at those two positions as a §16 lenient shorthand for absence,
  because models emit null naturally and the intent is unambiguous. Accepting is not emitting:
  `encode(decode(x))` never reproduces a null. Everywhere else (rule 12 structured-payload
  positions) null remains a hard decode error, pinned by six `reject/reject-null-*` fixtures.
- **`Fuaran.Core.Wire.JVal` stays null-free and is now correct.** Before this decision its parser
  refused null while the format emitted it, so the substrate could not parse two of the corpus's own
  fixtures. The substrate was right; the format was wrong.
- **A silent-corruption path was deleted rather than fixed.** The tier bridged its own JSON AST to
  Core's with `JNull -> JStr ""`, justified by an unreachability assumption. With null gone from the
  model there is nothing to bridge.
- Breaking for **emitters** only: six `nodes/` fixtures and two `lenient/*.expected` changed bytes.

**Where it is enforced.** `WIRE_FORMAT.md` §2 rule 4 (normative, no exception); the encoder in each
of the five hosts; the corpus, which contains no `null` outside `reject/` and the two lenient
*inputs* that prove the shorthand still decodes.

Roadmap: [Phase 677](../../roadmap/phases/677-reject-null-absence-is-structural.md).
