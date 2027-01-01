# Render entries — the hosting matrix

Which entry point to call, and what each one wires for you.

`Fuaran.UI.Renderer.Render` exposes one general entry (`render`, which takes a
`RenderContext` you build with `RenderContext.create`) and a family of convenience
entries for the common host shapes. They are not alternatives to each other so
much as points on a grid: every one of them is `render` over
`RenderContext.create`, and they differ only in which fields they let you supply
and which they pin.

Every entry returns a `RenderedElement` (Phase 2514): opaque, a React element at
runtime, and the only element type the renderer's public surface names. Hand it to a
React root, to `Hydration`, or back into the renderer. A host that authors in Feliz
converts at the edge with `Fuaran.UI.Renderer.Feliz` (`Rendered.toReact` /
`Rendered.ofReact`); a host on Fable.React without Feliz casts it, which is identity
(`unbox<Fable.React.ReactElement>`). See [What the entries return](#what-the-entries-return-renderedelement-phase-2514).

This page is the authoritative hosting story for that grid. It exists because
the alternative — each host reading `Render.fs` and inferring the rule — has
already produced one durable piece of folklore that outlived the behaviour it
described (see [Source-packed hosting](#source-packed-hosting-there-is-no-sink-parameter-trap)).

## Building a context: `RenderContext.create` plus `with`

Every entry below is `render` over one builder:

```fsharp
let ctx = Render.RenderContext.create sources dispatch node
Render.render { ctx with Runtime = myRuntime; TelemetrySink = Some mySink } node
```

`create` runs ONE pre-render walk over `node` (`BindingWalk.renderFacts`, Phase 2069) and
reads two things off it: the declared state seeds, laid under `sources.State`, and the fragment
registry. It pins every other field to its convenience default.
Adjust what you need with `with`. Do **not** spell the record out in full: a full literal is a
construction site that every new field breaks, and the builder is the one place a new field gets its
default. `RenderContext.inScope scopeId ctx` renders under a runtime scope (below).

The settings that decide what a document may do, rather than what it shows, live in one
`Policy: RenderPolicy` record (`Fuaran.UI.Renderer.Core`), and the server's `ServerRenderContext`
holds the same record, so a posture moves on both tiers together:

| `Policy` field | What it does | `RenderPolicy.defaults` |
|---|---|---|
| `Egress` | The destination policy every emitted `href`, `src` and route is checked against. | `Sanitize.denyNonLocalEgress` |
| `CustomHashFloor` | This render's own `Custom` content-hash floor. Raise-only: the stricter of it and the process floor applies. | `None` (the process floor) |
| `Csp` | The Content-Security-Policy posture: `Permissive` emits inline styles, `Strict nonce` emits generated classes. | `Csp.Permissive` |
| `Scope` | The runtime scope this tree renders under. | `None` (the root scope) |
| `MarkSurface` | What the client draws a chart with many marks on: `CanvasAbove n` paints one with more than `n` on a canvas, `SvgOnly` never does. No server render reads it. | `CanvasAbove 5000` |

## Subtree memoisation (Phase 2547)

`SubtreeMemo: bool`, off in `create`. On, `render` returns the element it built last time for a node it
has already rendered, when three keys hold: the **same `Node` value** (by identity, not structure), the
**same `RenderContext`** (by identity: sources, runtime, policy, dispatch and the registries all live in
it), and the **same store write generation** (`StateStore.generation ()`, advanced by every write,
removal or reset on the state, filter, selection and query stores, because some kinds read a store at
construction time). A node rendered under an `ActionSink` is never memoised, because its context is
re-stamped per node there. React skips reconciling a subtree whose element is referentially the one it
mounted, so a hit costs nothing in commit either.

**The authoring rule.** The memo pays only a host that keeps unchanged `Node` values across dispatches.
A view that rebuilds its whole tree from its model on every dispatch gets nothing from it, by design:
every node is new. Build the subtrees that did not change once, keep them (in the model, or a cache keyed
on what they depend on), and rebuild only what moved. Measured on a 200-row table that keeps its rows and
rebuilds its heading: 15 to 16 ms a dispatch without the memo, under 1 ms with it.

```fsharp
let ctx = { Render.RenderContext.create sources dispatch root with SubtreeMemo = true }
Render.render ctx root
```

## The `RenderContext` axes a host cares about

| Axis | `RenderContext` field | What it does | `create`'s default |
|---|---|---|---|
| **Runtime** | `Runtime: IFuaranRuntime` | The host substrate every effecting `Action` runs through — `Call` / `Navigate` / `SetState` / `AiTool` / clipboard / file-read — plus the `CanDispatch` policy gate, the custom-renderer registry, and the `TryLoadGuest` mount seam. | `Runtime.diagnostic` (logs, dispatches nothing) |
| **Sink** | `TelemetrySink: IFuaranTelemetrySink option` | Where render failures go. `Some sink` emits a `RenderFailureTelemetry` on every per-node-guard catch and every `ErrorBoundary` catch. `None` swallows them into the fallback placeholder. | `None` |
| **Scope** | `Policy.Scope: string option` | The runtime scope for `Binding.State` reads and `Action.SetState` writes. Set it with `RenderContext.inScope id`, which also merges `StateStore.forScope id`'s snapshot over `Sources.State`; setting `Policy.Scope` alone skips that merge. `None` uses the process-global store. | `None` |
| **Context** | `SessionContext: Map<string, string>` | The host's opaque correlation slot, stamped onto render-failure telemetry via the well-known keys `Render.promptIdKey` / `Render.userIdKey`. Read once per render — see the warning below. | `Map.empty` |
| **Action sink** | `ActionSink: IActionInvocationSink option` | Where user gestures are recorded. The sink declares its own capture mode. | `None` (nothing recorded) |
| **Upload sink** | `UploadSink: IFuaranUploadSink option` | The host's large-binary upload transport and destination registry. | `None` (no uploads) |

`VisAdapter` is a further field, pinned by `create` to `VisAdapter.noOp`; a host needing a real
visualisation adapter sets it with `with`.

## The matrix

| Entry | Runtime | Sink | Scope | Policy | Reach for it when |
|---|---|---|---|---|---|
| `renderWithSources` | pinned (diagnostic) | pinned `None` | pinned `None` | defaults | Tests, samples, a first spike. Anything effecting is inert. |
| `renderWithSourcesAndEgress` | pinned (diagnostic) | pinned `None` | pinned `None` | **your egress** | The named opt-out from default-deny egress, so a grep finds every host that widened it. |
| `renderWithSourcesAndCsp` | pinned (diagnostic) | pinned `None` | pinned `None` | **your CSP** | The client half of strict-CSP mode, for a hydrating host. See [`../SANITIZATION.md`](../SANITIZATION.md). |
| `renderWithSourcesAndSink` | **yours** | **yours** | pinned `None` | defaults | The ordinary production host. |
| `renderWithSourcesInScope` | **yours** | pinned `None` | **yours** | defaults | State isolation with no observability requirement — a test harness, or a host that has not wired telemetry yet. |
| `renderWithSourcesInScopeAndSink` | **yours** | **yours** | **yours** | defaults | **State isolation AND render-failure telemetry.** The registered-custom-renderer / mount-hosting shape. |
| `render` | **yours** | **yours** | **yours** | **yours** | Any combination the entries above do not cover: `{ RenderContext.create sources dispatch node with … }`. |

Every entry pins `SessionContext` to `Map.empty` and the action and upload sinks to `None`; a host
that needs any of them uses `render` with `with`. Two older entries,
`renderWithSourcesSinkAndContext` and `renderWithSourcesSinkContextAndActionSink`, are marked
`[<Obsolete>]` (Phase 2067): each is one `with` over `create`, which is what their obsolete messages
spell out.

Three wrappers compose over the above rather than adding axes:

| Entry | What it adds |
|---|---|
| `renderWithTheme theme …` | `renderWithSources` plus a `<style>` element carrying the `Theme`'s CSS-variable bundle. Same pinned axes as `renderWithSources`. |
| `renderStateReactive` | `renderWithSources` plus subscriptions, so a State / Filter / Selection / Query write re-renders every node that reads the written key, and only those (Phase 2530; see below). Fable-only behaviour; on .NET it is `renderWithSources`. |
| `renderStateReactiveWith configure …` | `renderStateReactive` under the host's context (Phase 2899): `configure` is applied to the context the surface would otherwise render under, so a host supplies its runtime, sink, action sink or policy with `with`, and it reaches the first render and every reader re-render (on .NET, the single render). `Sources` is the one field it cannot set: the surface's live sources are laid over its result. `renderStateReactive` is `renderStateReactiveWith id`. |

### What a write re-renders under `renderStateReactive`

Since Phase 2530 the reactive entry re-renders the **readers** of a written key, not the surface. Each node that
reads a reactive key renders behind its own component boundary, subscribed to the keys that node reads; the surface
component subscribes to nothing and renders once per host render. One pass over the tree
(`BindingWalk.reactiveRenderFacts`) yields the keys and the readers; `Render.prepareReactive` turns them into the
boundaries (`ReaderBoundaries.plan`). What decides a node's keys:

- **What it reads, not what it declares.** A Transform or Expr param the pipeline does not reference reads nothing, so
  a write to it re-renders nothing. Its seed still seeds.
- **Every slot the render resolves**, its action slots included: a handler resolves against the context its node was
  last rendered under, so a node re-renders when a key its action reads moves.
- **Subtrees the render does not reach on its own belong to the nearest node it does.** A slot argument and an
  envelope `fallback` subscribe their owner; a `FragmentRef` subscribes everything its fragment's body reads, through
  nested references, because the expansion it draws is a copy; an `ErrorBoundary` subscribes its child's keys, and no
  boundary is placed inside its child (its catch is synchronous).
- **An opaque reader subscribes everything the surface reads**: a `Computed` binding or a registered `Custom`
  renderer may read any key.

A boundary re-renders only for its own keys: a nested boundary whose keys did not move is skipped when an enclosing
one re-renders. So the count of boundary renders one write costs is `ReaderBoundaries.rerenderedBy channel key`, and
`ReaderBoundaries.renderCount ()` measures it in a browser (the renderer benchmark asserts the two agree on every
sample). The markup is the markup a fresh render of the same stores draws, and focus held elsewhere on the page
survives the write. Reconciliation keys are untouched: a node's wrapper carries none, and every key sits on an
element enclosing a node's render.

**Correction.** `renderWithSources` holds no subscription at all: a write there updates nothing until the host
re-renders (Phase 2529's measurement). Reactivity on a write is this entry's alone.

Server-side rendering is a different package with a deliberately smaller
surface — `Fuaran.UI.Renderer.Server.Render.render` / `renderWithTheme` /
`renderToElement`, over one context builder (`mkContextWith`) and its by-name policy variants
(`mkContextWithEgress`, `mkContextWithCsp`, `mkContextInScope`). It has **no runtime, no dispatch,
and no sink**: action-bearing nodes render inert by design. See [`SSR.md`](SSR.md).

### Why the family stops growing

Until the matrix was written, `renderWithSourcesInScope` hard-coded
`TelemetrySink = None`. A host wanting state isolation therefore paid for it by
losing every render-failure event — and that is exactly backwards, because the
host most likely to need isolation is a host rendering trees it did not author
(mounted guests, registered custom renderers), which is also the host most
likely to hit render failures worth reporting. So
`renderWithSourcesInScopeAndSink` exists and no entry makes a host choose.

Each further combination used to need either another entry or a host spelling out the whole record.
`RenderContext.create` plus `with` replaces both: a correlation context on top of a scope is
`{ (RenderContext.create sources dispatch node |> RenderContext.inScope id) with SessionContext = context }`.

### `SessionContext` is a value, not a subscription

Every context is read **once, for this render**. A host that
captures a context at construction time and reuses it freezes the first
interaction's id onto every later frame's telemetry. Re-read your current value
at each render call; render is already per-frame, so this is the natural shape.

## Hosts that register custom renderers or mount guests

Two seams matter to this class of host, and both are consulted on the **plain
render path** — not only when an orchestration tier drives the tree.

### `IFuaranRuntime.TryRenderCustom` / `TryGetCustomRenderer`

`NodeKind.Custom` dispatches through the runtime you supply, which means any
entry from `renderWithSourcesAndSink` down the matrix works. `renderWithSources`
does **not** — it pins the diagnostic runtime, whose custom-renderer lookups
return `None`, so every `Custom` node renders a placeholder. A registered custom
renderer is a host trust boundary; see the "Custom-renderer trust boundary"
section of [`../SANITIZATION.md`](../SANITIZATION.md).

### `CustomRendererRegistry.RegisterDomMount` — a renderer that is not a React element

A registration takes one of two forms under one key: a function returning a
`RenderedElement`, or a `CustomDomMount` (Phase 2513), which is given an emptied
element and the node's props and hands back an `Update` and a `Dispose`. Both
are reached through the same `TryGetCustomRendererInScope` lookup, so a DOM mount
needs no runtime member of its own and works through every entry that supplies a
runtime. The mount runs after the commit, so its failure cannot reach an
`ErrorBoundary`'s synchronous catch; the `Custom` arm routes it instead, as a
render failure, to the enclosing boundary's fallback when the node is built in
that boundary's render pass, and otherwise to the labelled failure placeholder.
Under the reactive entries a `Custom` node re-rendered by a write keeps that
route (Phase 2886): no reader boundary is placed inside an `ErrorBoundary`'s
child, so inside a boundary the reader that re-renders is the boundary node and
a failure still reaches its fallback, and outside any boundary it takes the
labelled failure placeholder. A registered renderer renders there only through
`renderStateReactiveWith` with the host's runtime: `renderStateReactive` renders
under the diagnostic runtime, whose registry is empty, so its `Custom` nodes are
the unregistered placeholder. On the server, register
the mount's fallback with `Registry.registerDomMount`. A DOM mount is not
`NodeKind.Mount`, which composes a guest tree (below).

A renderer written in Feliz registers through `Fuaran.UI.Renderer.Feliz`:
`registry.RegisterReact` / `RegisterReactInScope` / `RegisterReactContract`, and
`runtime.RegisterReactRenderer` on `BrowserRuntime` and `MutableRuntime`. Each wraps
the Feliz function in the identity conversion and lands in the same table, under the
same scoped lookup, as `Register`. The DOM mount needs neither Feliz nor the adapter.

### `GuestSeam` — the mount capability policy

`NodeKind.Mount` resolves its guest through `IFuaranRuntime.TryLoadGuest` and
renders it under its own scope, inheriting the host's `Policy` (egress, hash
floor, CSP posture) apart from the scope. With no seam installed the guest renders
against an **unprivileged** runtime (Phase 783), and its dispatch is bridged
through the mount's `OnBubble`.

A host that wants to grant a rendered guest more, or gate it differently, installs a `GuestSeam`:

```fsharp
Render.installGuestSeam
    { WrapRuntime = fun ctx hostRuntime -> myPolicy.RestrictTo(ctx.ScopeId, ctx.Capabilities, hostRuntime)
      GateBubble  = fun ctx rawBubble   -> myPolicy.GateOutbound(ctx.Channel.Direction, rawBubble) }
```

- Installed once per process; `clearGuestSeam ()` restores the unprivileged default
  and `currentGuestSeam ()` reports what is installed.
- Consulted **per rendered mount**, so one policy can vary by scope id,
  declared capabilities, or channel direction — those three are the whole of
  `GuestSeamContext`.
- `WrapRuntime` returns the runtime the guest renders against; returning the
  host runtime unchanged is the identity policy.
- `GateBubble` returns the function the guest's dispatches run through;
  returning `rawBubble` unchanged is the identity policy.
- **With no seam installed, the guest is unprivileged.** Unregistered means
  unprivileged, never the host's own runtime.

The seam is a language-tier-resident hook rather than a direct dependency
because the language tier must not reference the orchestration tier that owns
the policy. The shape mirrors the renderer's existing late-bound
`renderGuestHook`.

## What the entries return: `RenderedElement` (Phase 2514)

`Fuaran.UI.Renderer` builds React elements through its own internal binding and
names no Feliz type anywhere on its public surface; Feliz is not in its restore
closure. What a host sees is `RenderedElement`, an opaque interface. It cannot be
inspected and need not be: every use a host has for it is to pass it on.

| Host | What it does with the element |
|---|---|
| React root (`createRoot(...).render`) or `Hydration` | Passes it as it is |
| Feliz | `Rendered.toReact` into a Feliz tree; `Rendered.ofReact` for a Feliz element handed back (`Fuaran.UI.Renderer.Feliz`) |
| Fable.React without Feliz (an MVU view, say) | `unbox<Fable.React.ReactElement>`, identity at runtime |
| A `Custom` renderer that renders a Fuaran subtree | Returns `Render.render`'s result as it is |

## Source-packed hosting: there is no sink-parameter trap

Consumer-side lore held that passing an `IFuaranTelemetrySink` through
`renderWithSourcesAndSink` tripped a Fable assembly-identity split under
source-packed `PackageReference` consumption, and at least one consumer moved to
a Feliz island to avoid it. **That is not the behaviour.** Verified 2026-07-08: a
concrete `IFuaranTelemetrySink` object expression passed through
`renderWithSourcesAndSink` transpiles clean under Fable 5 from a source-packed
`PackageReference` consumer.

The claim's own citation pointed at a repository that never documented it, which
is the usual signature of folklore: a real symptom, a plausible cause attached
to it, and no source that can be checked. It is recorded here — in the doc a
host reads before choosing an entry — so it does not regrow. **A telemetry sink
is a normal parameter. Pass it.**

If you hit a genuine assembly-identity split, it is a Fable packaging question
(check that every tier resolves one copy of `Fuaran.UI.Telemetry.Abstractions`),
not a reason to pick a sink-less entry.

## Where a client-render claim is proved (Phase 2550)

The client renderer's elements are React elements built by its own binding, which builds properties with an erased
`unbox`: free under Fable, a real cast on .NET. So on .NET every path that emits an element throws at its first property, and a .NET
suite can only pin the value-level pieces around an element (a memo's decision, a plan, a class name), never the
element. A claim about ELEMENTS or about a MOUNTED DOM is therefore proved in
[`tests/fable-render/`](../tests/fable-render/README.md): an Expecto-shaped suite compiled by Fable and run under
Node with a DOM (jsdom), as the `client render suite` leg of the gate's Fable stage (`tests/fable-laws/fable-check.ps1`).
It holds today:

- **The subtree memo** (above): a kept node under the same context and generation is the identical element, a kept
  child under a rebuilt parent too; a store write, a new context and a new node each rebuild; a node under an
  `ActionSink` is never memoised. The .NET `SubtreeMemoTests` keep the value-level half.
- **One `dangerouslySetInnerHTML` object per markup** (Phase 2069): two emits of one markup share the prop object, a
  different markup does not, and a mounted markdown sink re-rendered with unchanged markup records no `childList`
  mutation, while the heading changed beside it records exactly one.

A renderer phase that claims something about elements adds its case there, beside these, rather than proving it only
in the render-cost benchmark, which no gate runs. `tests/fable-laws/fable-check.tests.ps1` plants each of the
regressions above in the compiled renderer and requires the stage to go red on it.

## Local pipeline evaluation: `Fuaran.UI.Query` and `ComputeHost` (Phase 2539, Phase 3359, D110)

`Fuaran.UI` core and `Fuaran.UI.Renderer.Core` carry the `Fuaran.Compute` algebra/delta types, wire codec
(`DataFrameCodec`), and static schema walk (`SchemaWalk`), and emit zero static Fable imports of
`DataFrame.evalPipeline*` or `DataFrame.evalPrepared`. Local pipeline execution lives in the opt-in
`Fuaran.UI.Query` package and enters the renderer through `BindingResolver.IComputeEvaluator`:

| Host need | Packages & wiring |
|---|---|
| Decode, encode, validate (`PreEmitValidate`), read-set analysis (`BindingReadSet`), schema-only dashboard gating (`QuerySource.checkDashboard`), static schema tracing (`Derivation.traceSchema`), recipe JSON codec (`Recipe.decode` / `Recipe.encode`) | `Fuaran.UI` only — no `Fuaran.UI.Query` reference needed |
| Local refinement over fetched rows (`QueryRefine.refineLocally`), derivation table tracing (`DerivationEval.trace`), offline recipe build/verify (`RecipeEval.build` / `RecipeEval.forChart` / `RecipeEval.forGrid` / `RecipeEval.verify*`), or direct `QueryEvaluator` calls | Add `Fuaran.UI.Query` |
| `.NET` and server-side rendering (`Fuaran.UI.Renderer.Server`, `Fuaran.UI.Renderer.Core`, `Fuaran.UI.ServerDriven`, `Fuaran.UI.AiTools`) | **Synchronous out of the box.** `BindingResolver` registers `defaultComputeEvaluator` under `#if !FABLE_COMPILER`, and `Fuaran.UI.Renderer.Server` explicitly wires `Fuaran.UI.Query.QueryEvaluator` in `Markup.fs`. Override per-render with `BindingResolver.withComputeEvaluator` if needed. |
| Browser Fable rendering (`Fuaran.UI.Renderer`) — default zero-boilerplate posture | **Lazy dynamic `import()` on demand (`ComputeHost`).** Non-compute trees never invoke the evaluator loader. When a rendered tree encounters `Binding.Transform` or `Binding.Expr` with no pre-registered evaluator, `BindingResolver` reports `NotResolved` (emitting zero `RenderFailureTelemetry`), `ComputeHost` dynamically imports `QueryEvaluator.bundle` once, installs it, and re-renders waiting mounted subtrees to the exact reference output. |
| Browser Fable rendering wanting instant first-frame pipeline evaluation | Call `ComputeHost.preload () : JS.Promise<unit>` ahead of first mount, or synchronously register an evaluator via `ComputeHost.register (ComputeHost.ofBundle QueryEvaluator.bundle)` / `BindingResolver.withComputeEvaluator`. |

See [`COMPUTE-BUNDLE-READING.md`](COMPUTE-BUNDLE-READING.md) and [`CLIENT-RENDER-COST.md`](CLIENT-RENDER-COST.md) for the measured before/after byte attribution.

## See also

- [`../STABILITY.md`](../STABILITY.md) — which of these surfaces are stable and what a version bump means.
- [`TECHNICAL_GUIDE.md`](TECHNICAL_GUIDE.md) §6 — how the renderer dispatches once an entry has built the context.
- [`SSR.md`](SSR.md) — the server renderer's deliberately smaller surface.
- [`../SANITIZATION.md`](../SANITIZATION.md) — the custom-renderer trust boundary.
