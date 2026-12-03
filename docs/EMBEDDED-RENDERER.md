# The embedded browser renderer — `Fuaran.UI.Renderer.Web`

A .NET app that wants a **live client-side render** of a Fuaran tree has had exactly one route:
compile the client from F# with Fable, through a Node toolchain. That excludes C# and VB
outright and asks every other host to adopt a build pipeline it may want nothing else from.

`Fuaran.UI.Renderer.Web` closes the gap. It embeds the built `@fuaran-ui/renderer` browser bundle
and the canonical reference stylesheet **inside the assembly**, serves them from one
`MapFuaranRenderer()` call, and emits the HTML snippet that hydrates a serialized tree. Author in
any .NET language; the browser renders it; no Node anywhere on the consumer side.

The package README carries the API. This page carries the two things that are easy to get wrong:
**which tier to choose**, and **how interaction actually reaches the host**.

---

## 1. Choosing a tier

Three ways to put a tree in front of a user. They are not a ladder — each answers a different
question, and the middle one is not a compromise between the other two.

| | **Server-driven** | **Embedded renderer** | **Full Fable** |
|---|---|---|---|
| Package | `Fuaran.UI.ServerDriven.*` | `Fuaran.UI.Renderer.Web` | `Fuaran.UI.Renderer` |
| Where the tree lives | server | server, hydrated in the browser | browser |
| Client toolchain | none | none | Node + Fable |
| What crosses the wire | rendered HTML, then patches | the tree as wire JSON, once | nothing — the tree never serialises |
| Interaction cost | a round trip each | wire action → host → optional re-render | in-process, immediate |
| Offline / no-server | no | the rendered tree stays live | yes |
| `Action.Dispatch` | not available | not available | **available** |
| Authoring language | any .NET | any .NET | F# only |
| First paint | server HTML | server HTML, or client-rendered | client-rendered (or SSR + hydrate) |

**Take server-driven** when the page is mostly static, or the interaction is inherently a server
round trip anyway, and you want no client-side state to reason about at all. The client holds
nothing; the server holds everything.

**Take the embedded renderer** when you want a live client-side render — local state, instant
control response, a tree that keeps working while the network is slow — from a host that is not
going to run a JavaScript build. This is the C# and VB story, and it is the F# story for a team
that does not want Fable.

**Take full Fable** when you want typed in-process message dispatch: an `Action.Dispatch of 'Msg`
delivering your own message type to your own `update`, with no serialisation between them. That
is a real capability the other two tiers cannot offer, and it costs an F#-only client and a Node
build.

### They compose

The tiers are not exclusive. An app can server-render its first paint and hand the same tree to
the embedded renderer to hydrate; an app can serve most pages server-driven and one dashboard
through the embedded renderer. The wire format is the same in every case, which is what makes the
choice reversible.

---

## 2. The interaction model

**The browser raises a wire action. The host binds the behaviour.**

This is the part that is silent when you get it wrong, so it is worth stating exactly.

### `Action.Dispatch` does not cross the wire

`Action.Dispatch of 'Msg` carries a **host closure**. The canonical encoder emits the case's
discriminator and **drops the payload** — a `Dispatch` encodes as `{"$type":"Dispatch"}` — and the
decoder rebuilds it as the `"<closure>"` sentinel. This is documented wire behaviour, not a
defect.

The consequence is precise: a button whose `onClick` is a `Dispatch`, serialised and rendered in
the browser, **still renders and still fires**. It just does nothing. And the emitted bytes carry
no trace of the loss — nothing downstream can distinguish a `Dispatch` that lost a message from
one that never had a payload.

It is three cases, not one: `Dispatch`'s `msg`, `Call`'s `onResult`, and `ReadFileBody`'s
`onRead` all carry closures and all erase.

**Full Fable is the one tier where `Dispatch` survives, because there the tree is never
serialised.**

### What does cross

- **`Action.Notify(channel, payload)`** — a channel name and a JSON payload. The standalone
  bundle surfaces it through its `onNotify` mount option; set `MountOptions.NotifyEndpoint` and
  the emitted snippet POSTs `{"channel": …, "payload": …}` there. The POST is same-origin and
  carries the host's cookies, so an endpoint that mutates anything also wants
  `MountOptions.AntiforgeryHeader` — the header's name and value, stated by the host, because a
  token this package invented would fail every request while looking like protection. A delivery
  failure and a refusing 4xx/5xx both reach the snippet's `onError`.
- **`Action.Call(endpoint, into: …)`** — the wire-native round trip. The response is written into
  a `$state` slot or a named query result, and every reader of that binding re-renders. Note
  `into:` and **not** `onResult`: `onResult` is a closure and does not survive either.
- **State-bound controls** — `open` / `activeIndex` / `value` bound to `$state`. A `Disclosure`
  bound to state renders as a native `<details>` honouring it, with no host involvement at all.
- **Declarative op chains** — `SetState`, `WriteToClipboard`, tree ops.

### Render failures: a page-side telemetry sink (Phase 2930)

A node that fails to render shows the renderer's failure element in place of itself, and the
bundle can also **record** that failure, once per failure shown, through a telemetry sink. Two
optional `FuaranRenderer.mount` options carry it:

- **`telemetrySink`** — an object with `recordDeny` and `recordRenderFailure` (the
  `@fuaran-ui/telemetry` sink contract). Each record is a `RenderFailureTelemetry` carrying the
  node id, its kind, the message, the seam that caught it, and the correlation id the failure
  element shows — the id the reference host derives, so a server log and a browser record of the
  same failure agree.
- **`sessionContext`** — the host's opaque correlation map. Its `"promptId"` and `"userId"` values
  are stamped onto every record; other keys are ignored and nothing of it reaches the page.

Omit both and the mount records nothing and renders exactly as before.

**`Snippet.mount` does not emit either, and `Snippet.MountOptions` has no field for them.** A sink
is a JavaScript object that lives in the page — it forwards to the host's own log endpoint, its
analytics client, or the console — so there is nothing for the server to serialise, and a field
naming one would be a string the page still has to resolve. A page that wants the records calls
the bundle itself, with the tree the snippet's `<script type="application/json">` element carries
or any canonical wire JSON:

```html
<div id="app"></div>
<script src="/_fuaran/fuaran-renderer.js"></script>
<script>
  const sink = {
    recordDeny: () => {},
    recordRenderFailure: (record) =>
      navigator.sendBeacon('/telemetry/render-failure', JSON.stringify(record)),
  };
  window.fuaranHandles = window.fuaranHandles || {};
  window.fuaranHandles.app = FuaranRenderer.mount(document.getElementById('app'), treeJson, {
    telemetrySink: sink,
    sessionContext: { promptId: 'prompt-7', userId: 'user-42' },
  });
</script>
```

A sink must not throw and must not block; one that does is caught and never breaks the render.

### Typed dispatch, without inventing anything

An untyped `(channel, payload)` pair is not where the story ends. The typed answer is
**hole-binding**: the artifact is a pure tree with **declared action holes**, and typed dispatch
is a host-supplied **handler table bound to those holes**, validated against the artifact's
signature — every key addresses a declared hole, every handler's effect is within its hole's
ceiling, every hole is bound.

That mechanism is uniform across hosts and across languages, which is exactly why this package
does not invent a second one. A `MessageContract` that lowered typed messages onto `Notify` was
prototyped for this package and **withdrawn**: it duplicated hole-binding with a weaker
guarantee — an unchecked channel string across a language boundary and a hand-written codec.

So the division of labour is:

1. The browser raises a wire action (`Notify`, or `Call` with `into:`).
2. Your host receives it — a POST for `Notify`, an endpoint hit for `Call`.
3. Your host binds typed behaviour to the artifact's declared action holes.
4. If the tree changed, send the new tree (or ops) to `handle.update` / `handle.applyOps`.

---

## 3. Encoding a tree for the browser

Encode with **`CanonicalJson.encodeNodeForTransport`**, not `encodeNode`:

```fsharp
match CanonicalJson.encodeNodeForTransport tree with
| Ok json -> Snippet.mount options Theme.vocabularyFingerprint json
| Error paths ->
    // paths names every node id and slot whose interaction would be lost
    failwithf "tree carries closures that will not survive: %A" paths
```

`encodeNode` feeds the op-stream hash chain, where two ops differing only in an opaque `'Msg`
hash identically **by design**; making that path refuse would break the property it exists to
have. So intent is taken from which encoder you call. `encodeNodeForTransport` produces the same
canonical bytes and refuses a tree whose interaction would be lost.

Two more checks sit beside it, and neither replaces the other:

- **`PreEmitValidate.validateForTransport`** reports **FUARAN112** (Warning) for the same three
  slots. The backstop for an author who reaches past the encoder.
- **`Action.dispatch`'s doc comment** names the constraint at the authoring site.

`PreEmitValidate.validate` says nothing about a closure, deliberately: an in-process Fable host
renders `Dispatch` correctly and forever, so relevance is the caller's to declare.

### What is *not* claimed

Only the `Action` DU's three closure slots are refused. Other slots erase too — a
`FormFieldKind.onChange`, a `TabsSpec.onSelect`, a `DisclosureSpec.onToggle` — and are
deliberately out of scope, because the renderers' write-back default reconstructs their behaviour
from the control's own writable binding: the closure is lost and the interaction is not.
`Binding.Computed` is FUARAN084's subject already.

A tree `encodeNodeForTransport` accepts carries no **unrecoverable** interaction. That is
narrower than "nothing about it erased", and the narrower claim is the true one.

---

## 4. Keeping the embedded copy honest

The bundle is a built artefact from another repository, byte-copied and committed. A copy across a
repo boundary goes stale silently, so it carries a fingerprint and three things read it:

- `scripts/sync-renderer-web.ps1 -Sync` writes it, from the sources it copied. Idempotent: run it
  twice and the second run writes identical bytes.
- `dotnet run --project Build.fsproj -- RendererWebCheck` fails when it disagrees with this
  checkout, and runs inside `Check`.
- `Snippet.mount` warns at **development** time when it disagrees with the authoring constants a
  consumer actually restored — a pair no gate in this repo ever sees.

The gate makes two different statements depending on what is present, and says which: a **version
and vocabulary** match is answerable from committed text always; a **byte** match needs the
bundle built in the `fuaran-ts` sibling, and is reported as `NOT CHECKED` when it is not. "Nothing
to check here" and "everything checked" must not read alike.

**A third case, and it is the one that misleads: the bundle is present but STALE.** That artefact is
a gitignored build output in a checkout this repo does not own, so nothing rebuilds it — it is
whatever that checkout last happened to produce, and where its own renderer sources have moved since,
it describes a tree that no longer exists. Compared against a correctly-synced embedded copy it
reports **drift**, and the remedy it names would overwrite a current bundle with an old one, leaving
the gate green on the regression. So the artefact's age decides whether it may answer at all: older
than the sources it is built from, and the byte check is withdrawn as `NOT CHECKED` naming both
timestamps, never asserted as drift. The check keeps running wherever the artefact is genuinely
current — build-then-check, the ordinary flow — and a real drift there still fails. "The sources
it is built from" are the renderer package's and those of every workspace package the bundle
inlines: the closure of its `workspace:` dependencies and peer dependencies, read from the
manifests (devDependencies are not followed, being test-only). To get the byte
check back on a stale sibling, rebuild it there, or point `FUARAN_TS_ROOT` at a checkout you own and
have built.

Measured on 2026-09-13, which is why this paragraph exists: the sibling's artefact was five days old
and six renderer commits behind its own sources, and the embedded copy it called stale was
byte-identical to a fresh build of exactly those sources.

### Where a renderer move is named: beside the file that moved (Phase 2445)

The gate above runs in THIS repository, so a renderer change that lands in `fuaran-ts` alone is met by
whichever unrelated change next runs it here, which cannot tell what moved or why. Twice the embedded
bundle fell behind that way (the sidecar recorded `0.27.1` while the sibling had reached `0.28.1`).
The drift is now also named from the other side, by the workspace's **declared-copies sweep**: the
`copies.json` at this repository's root, read by a check that sees every cloned sibling at once and
needs no gate here to run.

**What is declared.** `-Sync` writes a third file beside the bundle and its fingerprint:
`content/fuaran-renderer.package.json`, a byte copy of the renderer package's own `package.json` at
sync time. `copies.json` declares it against `fuaran-ts/packages/renderer/package.json` with a
`bytes` check. When the sibling's manifest moves (a version bump, most often), the sweep reports the
sibling's file as no longer matching and quotes the re-sync command, naming the file in `fuaran-ts`
whose history holds the change that caused it. The file is **not** an embedded resource: it ships in
no package, and the packed surface does not move.

**Why the manifest, and not the bundle.** A declared copy is a comparison of two whole files. The
bundle's real source is a gitignored build output, absent from most checkouts and stale in others
(the third case above), and its bytes do not change when only the version does: a renderer release
that moves no source moves no byte of the bundle. The manifest is the tracked file in `fuaran-ts`
that does move, and any change to it (a dependency, an entry point, the build script) is one a
re-sync should at least look at. A version-only field comparison is not expressible as a declared
copy, so the whole manifest is recorded instead.

**The gate asks the same question.** `RendererWebCheck` compares the recorded manifest with the
sibling's byte for byte, and checks offline that the fingerprint's `rendererVersion` and the recorded
manifest's `version` agree, so the gate and the sweep cannot disagree about one tree. A manifest
change that is not a version move is reported as such, not as a version drift.

**Rejected: a landing-order declaration between the two repositories.** Such a declaration binds a
change only when that change already spans both repositories, which is exactly the change that
follows the rule below. The change that breaks it, a renderer edit made in `fuaran-ts` alone, spans
one repository and would never be bound.

**Proved by making it fire** (2026-11-19): in a scratch workspace holding copies of this repository's
`copies.json` and recorded manifest beside a copy of `fuaran-ts`'s renderer manifest, the sweep read
`ok` at `0.29.2`; bumping the scratch sibling to `0.29.3` turned the record `STALE`, naming
`fuaran-ts/packages/renderer/package.json`, before any gate in this repository ran; reverting the bump
turned it back to `ok`. The same bump in a built sibling checkout made `RendererWebCheck` fail with
"built from @fuaran-ui/renderer 0.29.2 but the sibling is now 0.29.3".

The maintainers' rule: **a renderer or stylesheet change re-syncs the embedded copy in the same
change-set.**

---

## 5. Which URL to embed: the hashed path and the plain path

Every asset except the fingerprint answers on **two** paths under the mount prefix (Phase 1929):

| Path | Example | `Cache-Control` | Embed it? |
|---|---|---|---|
| **content-hashed** | `/_fuaran/fuaran-renderer.<hash8>.js` | `public, max-age=31536000, immutable` | **yes** |
| **plain** | `/_fuaran/fuaran-renderer.js` | `no-cache`, with the strong ETag | only if you must |

`<hash8>` is the first eight hex digits of the SHA-256 of the embedded bytes — the same digest the
ETag is cut from — so a package upgrade that changes the bundle changes the URL. **Embed the hashed
path.** `Snippet.styleLink`, `Snippet.scriptTag` and `Snippet.assetTags` emit it already;
`Snippet.assetUrl prefix asset` (or `Assets.versionedPath asset`) names it for a tag you write
yourself, such as the two enhancement scripts.

**Why `immutable` moved.** The plain paths used to be served `immutable` for a year, on the premise
that the bytes change only when the package version does — which is exactly the case in which a
fixed URL does not change. After an upgrade, a returning browser ran the old renderer for up to a
year and never sent the conditional request the ETag would have answered. `immutable` is now earned
by the URL: it is sent only where a change to the bytes is a change to the name.

**The plain path stays served**, for pages that wrote it by hand, as `no-cache` with the ETag: the
browser revalidates on every load and an unchanged asset costs a `304`. It is correct, and it is a
round trip per page load that the hashed path does not pay.

**A hashed path carrying another build's hash** — a page rendered by the previous deployment, met
mid-rollout or from a cached document — is served the current bytes as `no-cache`, never
`immutable` (the bytes do not match the name) and never `404` (which would leave that page with no
renderer at all). A name that is not an eight-digit lowercase hex hash gets a `404`.

The **fingerprint** (`/_fuaran/fingerprint.json`) has only the plain path and is always `no-cache`:
it is the drift oracle, and an oracle a cache answers from last year answers about last year.

---

## See also

- [`../src/Fuaran.UI.Renderer.Web/README.md`](../src/Fuaran.UI.Renderer.Web/README.md) — the package API.
- [`SERVER_DRIVEN.md`](SERVER_DRIVEN.md) — the server-driven tier.
- [`SSR.md`](SSR.md) — server-side rendering, the first paint this tier can hydrate onto.
- [`ERROR_CODES.md`](ERROR_CODES.md) — the `FUARAN###` band, FUARAN112 included.
