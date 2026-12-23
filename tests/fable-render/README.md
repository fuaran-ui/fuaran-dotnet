# The client render suite (Phase 2550)

The client renderer (`Fuaran.UI.Renderer`) emits React elements through its own binding, which builds properties with an
erased `unbox`: free under Fable, a real cast on .NET, where a `(string * obj)` tuple is not an `IReactProperty`. So the
renderer compiles on .NET but every path that emits an element throws at its first property, and the .NET suites can
pin only the value-level pieces around an element. This suite is where a claim about the ELEMENTS, or about a mounted
DOM, is proved.

It is an Expecto-shaped suite compiled by Fable and run under Node with a DOM, as the **client render suite** leg of
the gate's Fable stage ([`../fable-laws/fable-check.ps1`](../fable-laws/fable-check.ps1)), beside the law harness.

| File | What it holds |
|---|---|
| `Expecto.fs` | Expecto's call shape (`testList`, `testCase`, `Expect.*`) and a small runner. Expecto itself does not transpile. |
| `SubtreeMemoTests.fs` | Phase 2547's subtree memo on real elements: a kept node is the identical element; a store write, a new context and a new node each rebuild; an action sink defeats it. |
| `RawSinkPropTests.fs` | Phase 2069's raw sink: one `dangerouslySetInnerHTML` object per markup, and no `childList` mutation when a mounted markdown sink re-renders with unchanged markup. |
| `CustomWrapperTests.fs` | Phase 2885's `Custom` wrapper on a mounted tree: declared exposed ids or an advisory hash mismatch wrap a registered renderer's body (React form and DOM mount) in the wrapper `RenderParity.customWrapperAttributes` decides, which is the server's; a node declaring neither stays unwrapped. And Phase 2897's two failure routes: an unregistered renderer and a strict content-hash refusal render the placeholder and the refusal element `RenderParity` plans, which are the server's, each with and without an `OnError` slot, which only a registered renderer's refusal reaches. |
| `DomMountTests.fs` | Phase 2513's DOM-mount `Custom` renderer on a mounted tree: one mount into an emptied element, `Update` on changed props only, `Dispose` when the node leaves, and a throwing mount or update reported and shown as the failure placeholder, or as an enclosing `ErrorBoundary`'s fallback. A React-form renderer's element is served unchanged. And Phase 2899's `reactiveTests`: under `renderStateReactiveWith` with the host's runtime and telemetry sink, a DOM mount and a React-form renderer render through the host's registry on the first render and on a reader re-render, a throwing mount reaches the host's sink, and inside an `ErrorBoundary` a mount that throws on either render shows the boundary's fallback. |
| `ReaderBoundaryRenderTests.fs` | Phase 2886's reader re-render under `renderStateReactive`: a node failing on its reader's re-render is routed as on the first render — to an enclosing `ErrorBoundary`'s fallback, else to the per-node placeholder — beside a control write that re-renders the reader. And Phase 2899's `hostContextTests`: under `renderStateReactiveWith`, that re-render's failure reaches the host's telemetry sink, by the route that caught it. |
| `GridTransferMountTests.fs` | Phase 2918's transfer landing control on a mounted tree: hidden on a non-empty receiving list with nothing in flight and shown on an empty one; shown on each receiving list by a `Control+X` lift and on none on another channel; hidden again by Escape and by `dragend`; its text and accessible name; and a release-only handle advertising `Control+X` alone. |
| `SecurityHardeningTests.fs` | Phase 3034's client hardening, which runs only under Fable: `TrustedTypes` minting sanitises markup (script tags, inline handlers and `javascript:` URLs stripped) through the `fuaran-renderer` policy; `JsonBridge.jvalToJs` drops `__proto__`, `constructor` and `prototype` keys without polluting a prototype; and `JsonBridge.jsToJVal` refuses cyclic objects and arrays and input deeper than `WireLimits.MaxJsonDepth`, while still converting a shared, non-cyclic object. |
| `Phase3179Tests.fs` | Phase 3179's render parity on a mounted DOM: an inline-document `Embed` is a strictly sandboxed `iframe` with no `src` or `allow`, and mounts under Trusted Types enforcement at its `srcdoc` sink, assigning an unchanged document once; `Box.ThemeScope` puts its custom properties on the outer container without leaking; and an invalid scope, unvalidated, is marked `data-fuaran-css-refused=themeScope` with the bad key dropped. |
| `Phase3180Tests.fs` | Phase 3180's render parity and behaviour on a mounted DOM: a `TextFormat.Password` field is a password input with autocomplete and spellcheck off; `Box.KeyBindings` makes a focusable container listing its keys, routes through `CanDispatch` and ignores keys typed in an input except Escape; `ScrollArea.FollowEnd` pins to the bottom on update and respects a user's scroll up; and a `FormFieldKind.Slider` is a range input with ARIA bounds, unit and a clamped value. |
| `TreeViewMountTests.fs` | Phase 3175's `Fuaran.UI.MVU` mount on a page mounted with `Live.trees`: a component draws its first view; a dispatched action reaches `update` and the next view is drawn; a bound control keeps its draft across a redraw that does not change its binding; a text bound to a typed field's State key shows what was typed, with no message sent; and the draw function returns an element a hand-written host can place. |
| `ChildTreeTests.fs` | Phase 3176's children placed in a host's tree, on a host mounted with `Live.treesWith`: a child reads binding sources its host does not have, and a guest the hook does not answer for reads its host's; a child's message reaches that child alone; a child that is not live draws the mount's empty state; two children binding one key hold separate values and their host a third, across a redraw; a child dropped and initialised again starts from its seed; a first-party child's navigation runs, and a guest under a scope the adapter does not know is refused; a tree drawn under a live child's scope by a runtime that is not the loader reads neither the child's sources nor its runtime, and under a host's bubble gate its message is gated while the first-party child's is not; and a mount naming a live child's scope inside an unprivileged guest draws the empty state. |
| `FieldValueWidgetTests.fs` | The client renderer's own widget reads over a State key holding a wire value, each over a stored `JVal` and over the raw payload: the combobox, rating and token field (in a form and as a filter chip) show the stored value, the `Binding.Local` text and number buffers start at it, the segmented control's arrow walk starts from it, and a range or date-range pair's handler keeps the end not being edited (in a form and as a chip). |
| `RatingHitLayerTests.fs` | The rating control's click layer on a mounted tree: the class names, the stars and the cells `tests/content-js/rating-geometry.mjs` lays out in a real browser, in a form and as a filter chip, and the score each cell commits. |
| `DrawingCanvasTests.fs` | Phase 3125's canvas for a chart over the policy's mark threshold, on a page whose context, observers, listeners and frames are counted: strictly above the threshold only, with the `<svg>` at it byte for byte the same; the `<svg>` where the page or the drawing cannot be painted, in a string render and in the first render over one; the `<svg>`'s role, name and details; a click and a pointer over every mark answering as the `<svg>` does; repainted for a size, a density, a font and a theme; and nothing held after a redraw, new data or an unmount. |
| `Charts3DTurnTests.fs` | Phase 3131's chart with three real axes on a mounted tree, in the view a host writes for it: a key and a drag each write its two state keys and the picture is the one for what they hold, the data follows the pointer, a turn stops short of straight above, and a chart with no key is still, with no tab stop. |
| `Dom.fs` | The mounted-tree helpers the cases share: a container, a React root over it, and `flushSync`. |
| `Program.fs` | The entry point: runs the suite, publishes the verdict, sets `process.exitCode`. |
| `drive.mjs` | Sets up the DOM, imports the compiled suite, and exits non-zero on any failure or on a run of zero tests. |

Every test file is `#if FABLE_COMPILER` throughout; on .NET the project only says it runs under Fable and exits 1.

## Which DOM, and why

**jsdom**, in the Node process the Fable stage already requires for the law harness. The alternatives were headless
Edge or Chromium through Playwright, as the render-cost benchmark uses. jsdom won on the three things a gate leg needs:

- **Nothing to download at run time and no browser to install.** jsdom, React and React DOM are three pinned npm
  packages (`package-lock.json`), installed by `npm ci` when `node_modules` is absent or older than the lock file and
  read from the npm cache after that. A browser leg needs a browser binary per machine, and on the reference machine
  headless Edge prints nothing at all.
- **Deterministic and in-process.** The suite commits synchronously through `flushSync` and reads mutations with
  `MutationObserver.takeRecords()`, so there is no page, server, port or timeout between the test and its verdict.
- **It implements what the claims need**: element creation through React, a mounted React root, and
  `MutationObserver` with `childList`, `characterData` and `attributes` records.

Nor does it implement Trusted Types, so `drive.mjs` emulates it at the one sink a mounted case reaches through React's
attribute path, an iframe's `srcdoc`: a `trustedTypes` whose policy mints `TrustedHTML`, and a refusal of anything else
there, through `setAttribute` and the property alike, as Chromium refuses it. It is installed before the suite's first
import, so the renderer's policy is that one and every mounted case runs under it.

What it does not do is lay out or paint, so a claim about geometry or timing belongs in the benchmark
(`benchmarks/Fuaran.UI.Renderer.Benchmarks`), not here.

## Running it by hand

```powershell
dotnet fable tests/fable-render/FableRender.fsproj -o tests/fable-render/output --noCache
cd tests/fable-render; npm ci; node drive.mjs output
```

`-o output` is load-bearing: Node resolves `react` and `jsdom` from the compiled files' location, so the output must
sit under this directory, beside `node_modules`.

## The go-red proof

`drive.mjs --plant memo|prop|sink` edits the COMPILED renderer in place to re-create one regression each claim rules
out: a memo whose decision never hits, a `dangerouslySetInnerHTML` object built per emit, and a markdown sink whose
markup differs per render (so it is reparsed). [`../fable-laws/fable-check.tests.ps1`](../fable-laws/fable-check.tests.ps1)
runs the stage with each plant through `FUARAN_FABLE_RENDER_PLANT` and requires it to go red, naming the case that
failed, and once without one and requires it green. A plant that finds nothing to edit is a harness fault (exit 2),
never a pass. A planted run never records a green.

## Adding a case

Add it to the file whose claim it extends, or a new file before `Program.fs` in `FableRender.fsproj` and in
`Program.fs`'s list. Keep the control beside the claim: a case asserting "nothing changed" needs a sibling that shows
the probe sees a change, or its zero measures nothing.
