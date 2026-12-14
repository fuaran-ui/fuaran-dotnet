# Fuaran starter — F# (Fable + Fuaran.MVU + Vite)

The 30-second on-ramp: author a typed Fuaran tree in F#, run it on the
`Fuaran.MVU` runtime, which draws it through the language-tier renderer.

```powershell
npm install
dotnet tool restore        # restores the Fable compiler
dotnet fable -o output     # F# -> JS (re-run, or add --watch, on every .fs edit)
npm run dev                # http://localhost:24001
```

Or `npm run build` (transpile + Vite bundle) for a production build. You should
see a "Hello, Fuaran" heading, a Counter metric, and two buttons that move it —
the typed `Node` tree in [`Main.fs`](Main.fs), no hand-written Feliz.

## How it's wired

| File | Role |
|---|---|
| [`Main.fs`](Main.fs) | The whole app — `Model`/`Msg`/`update` (MVU core), the authored `tree`, `buildSources`, the `view` that returns both as a `TreeView`, and the mount of the component |
| [`Starter.fsproj`](Starter.fsproj) | `Fuaran.UI.*` (with `Fuaran.UI.MVU`) and `Fuaran.MVU.*` package refs, `Nullable disable`, `FABLE_COMPILER` define |
| [`index.html`](index.html) | The mount root (`#fuaran-app-root`) + the `output/Main.js` script |
| [`vite.config.mts`](vite.config.mts) | Bundles the Fable-transpiled `output/*.js`; ignores raw `.fs` (the Fable watcher handles those) |

## The loop

`Model` → `view` returns a `TreeView`: the typed `Node` tree `tree` projects,
and the binding sources `buildSources` gives its bindings → the mount draws it →
a click emits the `Msg` its action names (`Action.dispatch Increment`) →
`update` folds it into the next `Model` and the steps it asks for → the runtime
draws again. The view is data: it holds no React element and no `dispatch`.

A control's draft (a text field's typed value, a disclosure's open flag) stays
in the renderer's store across redraws, so it need not be moved into `Model`:
the mount draws through the renderer's state-reactive entry. It draws under the
renderer's default context, whose diagnostic runtime makes a navigation, a call
or a clipboard write inert — mount with
`Live.treesWith (fun ctx -> { ctx with Runtime = … })` once you wire a real
`IFuaranRuntime`, a dispatch policy, a visualisation adapter (Grid/Chart) or a
telemetry sink.

## The runtime: Fuaran.MVU

The program is a component (`Component.plain init update resources view`): four
pure functions. `update` returns the next model and a list of steps, each an
effect to perform (`Do`) or a follow-up message (`Then`); this starter asks for
none, so its effect type is `NoEffect` and its steps are `[]`. The view returns
a `TreeView` (`TreeView.create sources tree`), and `Live.trees` from
`Fuaran.UI.MVU` mounts the component at `#fuaran-app-root` with the browser host
from `Fuaran.MVU.Browser`. A view built from child views lifts each child's
messages into its own with `TreeView.map`.

When the app needs the browser (clipboard, navigation, history, focus, download,
file reads, print, confirm, storage, timers), make
`Fuaran.MVU.Browser.StandardEffect` a case of your effect type and build the
interpreter with `StandardInterpreter.embed`: each of those is a standard effect
with its classes registered, so a gate can decide it.

An effect of your own gets a performer you write, handed to `Interpreter.create`
beside its kinds. A performer is a `Handled<'msg>`: the effect's `Invocation`
and `Perform: Placement -> Performance<'msg>`. It is handed its placement (the
emitting step's sequence number and the effect's position in it; `fun _ -> …`
where it needs none), and it hands each message over with its kind,
`Reply(fun deliver -> deliver "Kind" msg)`. The runtime refuses a message whose
kind the effect kind's `Replies` does not declare, so declare there every kind
the performer delivers.

The template takes `Fuaran.MVU` **0.4.0** (with `Fuaran.MVU.React` and
`Fuaran.MVU.Browser` 0.4.0) on `Fuaran.UI` **0.117.0**, the first release that
carries `Fuaran.UI.MVU`. The two go together
because both are built on `Fuaran.Core` 0.47.1, so the restore graph holds one
`Fuaran.Core` version (`Fuaran.MVU` names Core's types in its surface). Raise
the pair together, onto releases that name the same Core.

## Project facts (Fable)

- **`<Nullable>disable</Nullable>`** — Feliz, which the renderer draws with,
  pre-dates F# 10 nullness; the checker is off here (the `Fuaran.UI` typed-tree library keeps it
  on separately).
- **`FABLE_COMPILER` define** — gates Fable-only code (Browser/DOM APIs) so it
  compiles under Fable but a plain `dotnet build` doesn't try to.
- **`NumberStyles` / `IFormatProvider` caveat** — Fable's culture support is
  partial. Prefer the renderer's `format.*` helpers (`format.currency`,
  `format.percent`, `format.number`) for numeric display rather than calling
  `Double.Parse` / `.ToString(provider)` directly in transpiled code; a
  `NumberStyles`/`IFormatProvider` overload that works on .NET can no-op or throw
  under Fable.

## Next steps

1. **Add a node** — author another `Fuaran.*` node in `tree` (a `Fuaran.button`,
   `Fuaran.grid`, `Fuaran.form`, …). If it reads state, add the key to
   `buildSources`; if it emits, add the case to `Msg`.
2. **Register a query** — back `binding.query key accessor` with live data by
   adding a `QueryResults` entry in `buildSources`.
3. **Register a custom renderer** — wire an `IFuaranRuntime` through
   `Live.treesWith` and `RegisterCustomRenderer` for the bounded
   `NodeKind.Custom` escape hatch.

## Packages

The template restores from nuget.org only ([`nuget.config`](nuget.config) clears
every other source), so a copy anywhere builds with no extra feed. Two
properties in [`Starter.fsproj`](Starter.fsproj) pin the packages:
`FuaranUIVersion` every `Fuaran.UI.*` package (`Fuaran.UI.MVU` included) and
`FuaranMVUVersion` every `Fuaran.MVU.*` one; raise them to move onto a newer
release.
