# mvu-children — three children, each loaded on first visit (Phase 3178)

A browser sample on the [Fuaran.MVU](https://www.nuget.org/packages/Fuaran.MVU) loop, with no element bridge. A shell
component takes its route from the browser's address and hosts three children: a counter, a clock and a sketch pad.
Each child's body is in its own chunk behind a dynamic import, fetched the first time its page is shown, and each
child's view is a Fuaran UI tree placed in the shell's tree by `Fuaran.UI.MVU`'s `Children.placeLinked`.

| File | What it is |
|---|---|
| `Shell.fs` | The shell: the three manifests (`ChildRegistration.manifestOnly`), the loader that imports each body, the route, the view that places the shown child, and the interpreter. |
| `Counter.fs` | The counter child: a count in its model. |
| `Clock.fs` | The clock child: a repeating timer listed as a resource, and the live-timer count a development build prints. |
| `Sketch.fs` | The sketch-pad child: a draft line and the lines kept, all in its model. |
| `Main.fs` | The entry: `Children.install ()`, the loader runtime made once, and `Live.treesWith` drawing under it. |

The sample references `Fuaran.UI.MVU` by project, because the child placement is in that package's unreleased draft.

## Run it

```powershell
dotnet tool restore                                         # at the repository root, once
cd samples/mvu-children
npm install

# Development: DEBUG is what makes the clock print its live-timer count. `dotnet fable` compiles in the
# Release configuration unless told otherwise, so the project's non-Release DefineConstants do not apply;
# pass the symbol (as here) or `-c Debug`.
dotnet fable MvuChildren.fsproj -o output --define DEBUG
npm run dev                                                 # http://localhost:24150/

# Production:
dotnet fable MvuChildren.fsproj -o output -c Release
npm run build                                               # dist/
npm run preview                                             # http://localhost:14150/
```

The ports are this sample's slot in `ports.json`: Vite dev `24150`, preview `14150`.

## How it is put together

**The address is the route.** The shell's flags are the address when the page loads (`Live.href`), each navigation
button pushes `#/<child>` as a history entry (a standard `PushState` effect), and the shell lists the browser's
`Location` resource, so the back and forward buttons and an edited hash reach it as `AddressChanged`. A page loaded
at `#/clock` starts on the clock.

**A child is linked on its first visit.** Every child is registered by its manifest alone. Showing a child that is
not initialised calls `Linking.initChild`, which asks for its body through the load kind; the loader answers with
`importValueDynamic Counter.body` (or `Clock.body`, `Sketch.body`), which Fable emits as
`import("./Counter.js").then(m => m.body)`. The body is erased in the child's own file, where its message type is
concrete (`ChildBody.erasePlain` / `ChildBody.erase`, then `ChildBody.mapView (TreeView.map box)`), so the erasure's
type test is decided against that type. The shell names no child's types and calls into no child's module anywhere
else.

**A child's identity is its id, its incarnation and its value.** Every message a child dispatches reaches the shell
as `ChildMsg` of a `ChildValue` carrying all three, and its scope is `mvu-child:shell:<id>#<incarnation>`.

**State that survives a visit elsewhere lives in the child's model.** The shell keeps a child initialised when the
address moves on, so its model, and with it its incarnation, are kept: the count, the clock's seconds and the
sketch pad's draft and lines are all there when the child is shown again. The sketch pad's draft field dispatches
each change to the child and reads its value from the child's own sources (`TreeView.create`), not from a control's
store. The renderer's store is scoped by incarnation, so a draft held only there would be lost the moment a child
was dropped and initialised again; held in the model it is not.

**Leaving the clock stops its timer.** The clock lists a repeating timer (`Every`) among its resources, and the
shell lists a child's resources only while that child is shown (`Linking.resources` with the shown route as its
`live` predicate), so the runtime stops the timer when the address moves to another child and starts it again on
return. A development build counts the clock's running timers, prints the count to the console
(`[mvu-children] live timers: <n>`) on every change, and writes it to the document element's `data-live-timers`.

**Drawn under the loader itself.** `Main.fs` hands `Live.treesWith` the runtime `Children.runtime` returned, with
nothing wrapped around it, so the children it draws are granted the shell's runtime.

## The checks

Each was run on 2026-12-14, with the output below. CI repeats the Fable compile (failing on a `Cannot type test`
warning) and the chunk count of check 1 on every push, in the `out-of-solution-projects` job of
`.github/workflows/apply-parity-fable.yml`; checks 2 and 3 need a browser and are run by hand.

### 1. One chunk per child, and none of their code in the entry chunk

After the production build:

```powershell
dotnet fable MvuChildren.fsproj -o output -c Release
npx vite build                                              # prints the four chunks below
foreach ($s in 'Increment the count', 'The counter child', 'Seconds counted while this page was shown',
               'The clock child', 'Keep the line on the pad', 'The sketch pad child') {
    "{0,-44} {1}" -f $s, ((Select-String -Path dist/assets/*.js -SimpleMatch $s -List).Filename -join ' ')
}
```

```
dist/assets/Counter-CqUMVtQ0.js      1.16 kB
dist/assets/Sketch-CDq1Deer.js       1.92 kB
dist/assets/Clock-BAJdgf45.js        2.38 kB
dist/assets/index-CGr7HM9M.js    1,489.42 kB

Increment the count                          Counter-CqUMVtQ0.js
The counter child                            Counter-CqUMVtQ0.js
Seconds counted while this page was shown    Clock-BAJdgf45.js
The clock child                              Clock-BAJdgf45.js
Keep the line on the pad                     Sketch-CDq1Deer.js
The sketch pad child                         Sketch-CDq1Deer.js
```

Each string is held by one child's source only, and each is found in that child's chunk and in no other file, the
entry chunk (`index-*.js`) included. The entry chunk reaches each child only through
``import(`./Counter-CqUMVtQ0.js`).then(e=>e.body)`` and its two siblings, and `dist/index.html` preloads none of
them. The bundler split a child reached through the runtime's loader exactly as written; nothing in the sample is
arranged to help it. Neither Fable log (`-c Release`, nor the development build with `--define DEBUG`) contains
`Cannot type test`.

### 2. A child's chunk is requested on its first visit and not again

In a browser, with the production build served (`npm run preview`): open DevTools' Network panel filtered to `JS`,
with the cache disabled, and load <http://localhost:14150/>. Only `index-*.js` is requested. Choose Counter, Clock
and Sketch pad in turn: each requests its own chunk once. Choose each again: nothing more is requested.

Run headless (Microsoft Edge over the DevTools protocol, recording `Network.requestWillBeSent`; the requests to
each child's chunk, counted after each step):

```
chunks requested at load: {}
after first visit to counter: {"Counter":1}
after first visit to clock: {"Counter":1,"Clock":1}
after first visit to sketch: {"Counter":1,"Clock":1,"Sketch":1}
chunks requested after second visits: {"Counter":1,"Clock":1,"Sketch":1}
```

A page loaded at `#/clock` requests the clock's chunk at load, and the counter's on its first visit:
`chunks requested at load: {"Clock":1}`.

### 3. Leaving the clock stops its timer

In a browser, with the development build (`npm run dev`): open the console, choose Clock (`live timers: 1`), then
Sketch pad (`live timers: 0`), then Clock again (`live timers: 1`). The clock's seconds pause while it is not shown.

Run headless against the development build, the same way:

```
live timers on the clock: "1"
live timers after leaving the clock: "0"
live timers on second visit to clock: "1"
after history.back(), address: "#/clock"
live timers after going back to the clock: "1"
console: ["[mvu-children] live timers: 1","[mvu-children] live timers: 0","[mvu-children] live timers: 1",
          "[mvu-children] live timers: 0","[mvu-children] live timers: 1"]
```

The same run showed each child's state kept across a visit elsewhere: `The count is 1.` on the counter's second
visit, and the sketch pad's draft (`half a line`) and kept line both there on its second.

### 4. No React hook and no `Html.` call in the sample's sources

```powershell
Select-String -CaseSensitive -Path *.fs -Pattern '\buse[A-Z][A-Za-z]*\b', 'React\.use', 'Hooks\.', '\bHtml\.'
```

finds nothing. (The hooks `Fuaran.MVU.React`'s mount uses are compiled into `Main.js` from that package's inline
functions; none is written here.)

Apache-2.0 licensed.
