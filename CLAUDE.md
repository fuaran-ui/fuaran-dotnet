# CLAUDE.md — fuaran (language tier)

This repo is the **Fuaran language tier**: the typed UI tree, smart constructors, renderer, apply engine, validator, op-stream persistence, layout observer, and op-apply telemetry. Ships as the `Fuaran.UI.*` NuGet package set.

> **The `Fern` → `Fuaran` rename has landed** (workspace roadmap Phase 51). Package ids, namespaces, module names, the CSS contract, wire attributes, and validator codes are all `Fuaran.*` / `fuaran-*` / `FUARAN*`. Historical `Fern@<hash>` commit references in docs are preserved as accurate records of what shipped under the old name.

Cross-repo development conventions (port allocation, launcher patterns, formatting mandate, language-baseline pinning) live at the maintainers' workspace level and are not shipped here; everything a contributor needs for this repo is below.

## Shipped packages

| Package | Role |
|---|---|
| `Fuaran.UI` | Typed tree, smart constructors, Defaults |
| `Fuaran.UI.Renderer` | Fable + React renderer + reference CSS; returns the opaque `RenderedElement`, with no Feliz in its closure |
| `Fuaran.UI.Renderer.Feliz` | Feliz interop for the renderer — `RenderedElement` to and from Feliz's `ReactElement`, and Custom renderers written in Feliz |
| `Fuaran.UI.MVU` | Fuaran UI on the `Fuaran.MVU` runtime — a component whose view is a tree (`TreeView`) mounted with `Live.trees`, no element bridge; `TreeMount.draw` for a host still on the bridge. First in the slot after 0.116.0 (Phase 3175) |
| `Fuaran.UI.Ops` | Tree-op apply engine |
| `Fuaran.UI.AiTools` | Runtime introspection (`fuaran.getNodeState` etc.) |
| `Fuaran.UI.Validator` | Build-time F# AST walker |
| `Fuaran.UI.OpStream.Abstractions` | Op-stream type contract + canonical-JSON + hash-chain |
| `Fuaran.UI.OpStream.InMemory` | In-memory sink |
| `Fuaran.UI.OpStream.Sqlite` | SQLite-backed sink |
| `Fuaran.UI.OpStream.Replay` | Replay engine |
| `Fuaran.UI.LayoutObserver.Abstractions` | Flag DU + observer interface |
| `Fuaran.UI.LayoutObserver` | InMemory + Browser (ResizeObserver) observers |
| `Fuaran.UI.Telemetry.Abstractions` | Telemetry record types + `IFuaranTelemetrySink` |
| `Fuaran.UI.Telemetry.Default` | NoOp / InMemory / Console sinks + `applyWithTelemetry` |
| `Fuaran.UI.Telemetry.Drift` | Aggregate metrics + window-over-window regression detector. **Not published** — `IsPackable=false` since Phase 1532; a project in this repo, run by hand, and the last version any registry serves is 0.77.0 |
| `Fuaran.UI.Client` | Typed F#/.NET client over the generation endpoint — `generate` + session turn-loop (repair diffs) + the closed repair loop + decode glue. Published from 0.88.0 (the 0.87.0 slot, superseded before release) |
| `Fuaran.UI.Cli` | The `fuaran` dotnet tool — `generate` / `validate` / `scaffold` / `design-system export` over the public surfaces. Published from 0.88.0 (the 0.87.0 slot, superseded before release) |
| `Fuaran.UI.Renderer.Web` | Embedded browser renderer for .NET hosts — the built `@fuaran-ui/renderer` bundle + reference CSS as embedded static web assets, `MapFuaranRenderer()`, and the mount snippet. No Node toolchain on the consumer side |
| `Fuaran.UI.AiWire` | Portable AI-connector wire substrate — ordered `JsonValue` + byte-stable canonical writer + host-bridged parser, the provider contract records and error vocabulary, and the one-method `IHttpTransport` egress seam. FSharp.Core + Fable.Core only; references no other package here and none references it |
| `Fuaran.UI.Core.Function` | The projection of a fragment's hole value-spaces and effect class onto the `Fuaran.Core` function model (`toCoreSpace` / `toCoreEffect`), one definition shared by `AiTools` and `Validator`. FSharp.Core + `Fuaran.UI` + `Fuaran.Core.Function`; Fable-clean. First published at 0.94.0 (Phase 2234) |
| `Fuaran.UI.Ops.Abstractions` | The pure op type contract (`TreeOp`, `ErrorPayload`, `ApplyHint`) without the apply engine or decoder. FSharp.Core-only, Fable-portable |
| `Fuaran.UI.Ops.CleanRoom` | Structure-only clean room for `Fuaran.UI.Ops` — a content-free skeleton projection plus a substitutable structural-op gate for untrusted op sources. Published as a compiled assembly for .NET hosts |
| `Fuaran.UI.OpStream.Dag.Abstractions` | Opt-in branching-DAG op-stream contract — multi-parent content-addressed records and the `IDagOpStreamSink` interface with an atomic head compare-and-swap |
| `Fuaran.UI.OpStream.Dag.InMemory` | In-memory DAG sink, for tests and ephemeral environments |
| `Fuaran.UI.OpStream.Dag.Sqlite` | SQLite-backed durable DAG sink |
| `Fuaran.UI.OpStream.Dag.Merge` | Branch-merge engine for the op-stream DAG — common-ancestor search, fast-forward and disjoint auto-merge |
| `Fuaran.UI.OpStream.Dag.Inspect` | Read-only DAG inspector substrate — layered render model and replay-to-snapshot by content-addressed coordinate |
| `Fuaran.UI.StyleObserver.Abstractions` | Resolved-style feedback channel contract — flag DU, observer interface, effective-background and WCAG contrast derivation. Twin of the layout-observer contract |
| `Fuaran.UI.StyleObserver` | Concrete style observers — a browser (Fable) observer and an in-memory observer for tests |
| `Fuaran.UI.ThemeManifest` | Declared token contract — a DTCG-compatible theme manifest with per-token tone roles and soft-weighted invariants |
| `Fuaran.UI.Renderer.Core` | The emission-agnostic render spine shared by both renderers — class-name vocabulary, accessibility projection, sanitisation, binding resolution, locale formatting, deterministic ids. FSharp.Core only |
| `Fuaran.UI.Renderer.Server` | Server-side renderer — Node tree to an HTML string on plain .NET through its own string emitter (no Feliz package), with class and ARIA parity with the client renderer |
| `Fuaran.UI.Giraffe` | Giraffe / ASP.NET adapter that serves a Node tree as a crawlable page, with a typed document shell (meta, canonical, OG, JSON-LD) |
| `Fuaran.UI.Site` | Page-set layer for pure-SSR sites — markdown page discovery, a typed site check, and a computed render plan |
| `Fuaran.UI.Site.Giraffe` | Giraffe host for `Fuaran.UI.Site` — one route per pre-rendered page, optional raw-markdown routes, sitemap and robots |
| `Fuaran.UI.ServerDriven` | Transport-agnostic core for server-driven interactivity — DomPatch and ClientEffect wire vocabularies, op-to-patch lowering and the per-connection driver |
| `Fuaran.UI.ServerDriven.AspNetCore` | Default server-driven backend — SSE push with POST receive over ASP.NET |
| `Fuaran.UI.ServerDriven.WebSocket` | Second server-driven backend — one bidirectional WebSocket channel for high-frequency interaction |
| `Fuaran.UI.Program` | UI adapter for the bounded program core — the UI witness and the transport loop (bounded driver) |
| `Fuaran.UI.Program.Server` | Server-placement adapter for the bounded program core — the event step with its validation gate, for the server session and durable interpreter |
| `Fuaran.UI.Charts` | Render-time chart lowering — bounded, deterministic `ChartSpec` plus data to a canonical `Drawing` subtree |
| `Fuaran.UI.Content` | Host-neutral validated-exemplar seam for content pipelines — decode, pre-emit validation and a canonical round-trip gate |
| `Fuaran.UI.Fragments` | Certified fragment library — parameterised `FragmentDecl`s with typed holes, declared effect classes and conformance fixtures |
| `Fuaran.UI.FastPath` | Signature-searchable pattern bank — deterministic, server-free structural retrieval over the artifact-function registry. Fable-clean |
| `Fuaran.UI.Memo` | Effect-aware memoisation over fragment apply — a value-parameter change recomputes only the affected hole-addressed bindings |
| `Fuaran.UI.Design` | The language as a design-system bundle — a preview card per IDL kind, stdlib fragment and theme scale, rendered by `Renderer.Server` under a `Theme`, beside a DTCG manifest and a content-hashed bundle manifest; colours offered as roles, never values. .NET-only (it renders). First published at 0.95.0 (Phase 2294); see `docs/DESIGN-SYSTEM-EXPORT.md` |
| `Fuaran.UI.Design.Seam` | The design-provider seam — the records a design tool and the language exchange (`DesignSystemRef`, `DesignBrief`, `DesignRequest`, `DesignResult`), their canonical codec and the `IDesignProvider` interface; certified by the corpus's `design/` family (`DESIGN_SEAM.md`). FSharp.Core + `Fuaran.Core.Wire`; Fable-portable. First published at 0.97.0 (Phase 2295) |
| `Fuaran.UI.Profiles` | Language-subset profiles — `ProfileDocument` codec, type-model load check (`Profile.load`), profile-enforced tree decode (`Profile.decodeNode` / `decodeNodeObj`), and Draft 2020-12 tool JSON Schema + description generation (`Profile.generateToolSchema` / `generateDescription`), packed with the draft `publishing` profile (`profiles/publishing.*`). Fable-clean (Phase 2771, `docs/DECISIONS.md` D102) |

All packs land in `../local-nuget-feed/` for local downstream consumption.

## Layout

```
fuaran-dotnet/
├── src/                    # Language-tier projects
│   ├── Fuaran.UI/
│   ├── Fuaran.UI.Renderer/
│   ├── Fuaran.UI.Ops/, Fuaran.UI.Ops.Tests/
│   ├── Fuaran.UI.AiTools/, Fuaran.UI.AiTools.Tests/
│   ├── Fuaran.UI.JsonDecode.Tests/
│   ├── Fuaran.UI.Validator/, Fuaran.UI.Validator.Tests/
│   ├── Fuaran.UI.LayoutObserver{,.Abstractions,.Tests}/
│   ├── Fuaran.UI.OpStream.{Abstractions,InMemory,Sqlite,Replay,Tests}/
│   ├── Fuaran.UI.Telemetry.{Abstractions,Default,Drift,Tests}/
│   └── Fuaran.UI.Tests/      # Language-tier integration tests
├── samples/
│   ├── demo/               # Browser demo
│   ├── catalog/            # Visual component catalog
│   └── themes/             # Default/Dark/HighContrast sample themes
├── docs/                   # Language-tier docs (authoring guide, error codes, theme bridge, etc.)
├── Fuaran.sln                # Solution file
├── Build.fs, Build.fsproj  # FAKE pipeline — Format / Build / Test / Validate / Pack
└── run.ps1                 # Stage-0 entry point — verify-shape (Format/Build/Test/Pack)
```

## Build pipeline (FAKE)

```powershell
dotnet run --project Build.fsproj                  # default 'All' = Format -> Build -> Test
dotnet run --project Build.fsproj -- Pack          # pack the shipping packages to ../local-nuget-feed/
dotnet run --project Build.fsproj -- Validate      # run Fuaran.UI.Validator across src/
dotnet run --project Build.fsproj -- Check         # Format -> Build -> Test -> Validate (the pre-commit gate)
dotnet run --project Build.fsproj -- Css           # regenerate the reference stylesheet's tier copies
dotnet run --project Build.fsproj -- CssCheck      # fail on any tier copy that has drifted (in `Check`)
dotnet run --project Build.fsproj -- RendererWeb      # re-sync the embedded browser-renderer assets
dotnet run --project Build.fsproj -- RendererWebCheck # fail when the embedded copy is stale (in `Check`)
dotnet run --project Build.fsproj -- FableCheck       # the Fable stage: client-tier portability + the law harness (in `Check`)
dotnet run --project Build.fsproj -- ChangeSet        # the WIRE_FORMAT §11 change-set as one command: regenerate, emit, re-sync,
                                                      #   certify every roster host; --dry-run prints the plan, --legs narrows (PARTIAL)
```

## Gate lanes

`run.ps1 -Lane pure|fast|full` selects TESTS rather than dropping a stage, so a change can be
gated in seconds before a merge and the full gate spent once, on the merged tree. Default `full`
is byte-identical to the pre-lane gate and is the only lane a shipping claim may cite.

```powershell
pwsh ./run.ps1                             # full — the ship lane (unchanged)
pwsh ./run.ps1 -Lane fast                  # the pre-merge lane — Fable stage IN, skip armed
pwsh ./run.ps1 -Lane pure -SkipFable       # the tightest per-commit loop, seconds
```

A lane is decided at two granularities, because the two costs live at different granularities:

- **Suite level** — `"lane": "pure" | "slow"` in [`test-suites.json`](test-suites.json), read by
  this script AND by `Build.fs`'s `Test` target, so the two entry points cannot select different
  sets. `pure` lives here: every suite costs a ~1.0s `dotnet run` floor whatever it contains, so a
  seconds-fast lane is one that runs fewer PROCESSES.
- **Test level** — `Lanes.slow` markers from [`tests/lanes/Lanes.fs`](tests/lanes/Lanes.fs), read
  at a suite's own Expecto entry point via `FUARAN_TEST_LANE`. `slow` lives here: fourteen
  generative/fuzz tests in one suite carry ~15s of the test stage, and no suite-level switch drops
  them without also dropping the ~1,420 cheap corpus assertions beside them.

A test runs in lane L iff its suite admits L and it is not slow-marked. Both readers REFUSE an
unrecognised `lane` value, and a narrow lane that would admit no test raises rather than running
nothing and exiting 0.

**`-SkipFable` is not implied by any lane** — the Fable leg is a stage, not a lane. It used to be
named explicitly in the fast-lane invocation above because on measurement it was the single largest
share of this gate's wall-clock, so a pre-merge lane that left it in was not fast. It still is what
the tightest per-commit loop reaches for; it is no longer what the **declared** fast lane is, for
the measured reason below.

**Phase 1619 narrowed that last point rather than retiring it: the lane now reaches the Fable stage
too**, where a narrow lane may skip a compile whose CONTENT ADDRESS matches its last recorded green.
Measured when that landed, over 12 entries and the law harness: **475s cold**, **2s on an unchanged
tree** (every one skipped by name with its address printed), and **38s after editing one file in
`Fuaran.UI.Renderer`** — one recompile, twelve skips. The stage has grown since: 23 entries and the
other legs took **592s cold** at four jobs at a time (Phase 3258). An edit deep in the substrate
invalidates most entries and approaches the cold figure; the skip is worth what the edit is narrow.
`full` writes addresses and consults none, so the skip is structurally unreachable on the lane a
release cites, and `-SkipFable` remains the right switch for a loop that wants no Fable stage at
all rather than a cheap one. See "The Fable stage" below.

**Phase 1623 measured the WHOLE LANE rather than the stage, and the side's declared fast lane
(`gates.verify.fastLane`) dropped `-SkipFable` on the result.** On this repo, 2026-09-08, 16 logical
cores, warm caches, one run each:

| `pwsh ./run.ps1 …` | unchanged tree | one file edited in `Fuaran.UI.Renderer` |
|---|---|---|
| `-Lane fast -SkipFable` | 86.4s | 80.8s |
| `-Lane fast` | **90.6s** (stage 3.0s, 0 compiled / 13 skipped) | **116.2s** (stage 35.2s, 1 compiled / 12 skipped) |

So the pre-merge lane buys back the Fable coverage a worker most needs before a merge — a
client-tier break, a law divergence — for **~4s** on an unchanged tree, which is inside this gate's
own run-to-run noise (the two `-SkipFable` rows differ by 5.6s for no reason but the machine), and
for ~35s when the edit is one that actually reaches the client tier. The FIRST run in a fresh clone
or worktree, with no record to match, still pays the stage in full: 145.1s against 291.2s, once.

**What a lane decides is whether the skip is ARMED, never which half runs.** Both halves —
portability and the laws — are reached by every lane, and 1619's address makes each of them seconds
on an unchanged tree, so there is nothing left for a half-dropping lane to buy. Selecting a half is
what the stage script's own `-SkipPortability` / `-SkipLaws` are for; they stay switches, named in
whatever command a result quotes, for exactly the reason `-SkipFable` is not a lane. The wiring both
statements rest on — that `run.ps1` forwards the lane into the STAGE, and that the full lane can
never arm the skip — is pinned as a source read in
[`LaneTests.fs`](src/Fuaran.UI.Tests/LaneTests.fs), claim 4.

## The Fable stage

**Every leg is a job of one bounded pool** (Phase 3258, [`docs/DECISIONS.md`](docs/DECISIONS.md) D101).
The stage picks how many run at once from the job count, a cap of 4, the cores and the free memory,
and prints which one decided; `FUARAN_FABLE_PARALLELISM` overrides it, and `1` runs the legs in
sequence. What the legs share is written before the pool starts: the .NET builds and every restore.
A new leg is queued with `Add-Job`, and a step that builds or restores under `src/` is its
`-Prepare` or its `-Restore`, never a step of the job.

`Check` and `run.ps1` both run [`tests/fable-laws/fable-check.ps1`](tests/fable-laws/fable-check.ps1)
— declared once, called by both, the same posture `test-suites.json` takes for the test roster. It
does three things, and they answer different questions:

1. **Portability.** The client-tier projects that ship their `.fs` sources in the package are
   Fable-compiled **under their own MSBuild properties**, with `--noCache`. Under Fable it is the
   ENTRY project's properties that govern the whole transpiled source graph, so a compile entered
   through a `<Nullable>disable</Nullable>` sample proves nothing about a nullable-enabled
   consumer. A server-only API leaking into a Fable-consumed file fails here, naming the file.

   **Which projects is DERIVED, not listed** (Phase 1606). The set is every `src/**/*.fsproj`
   packing `.fs` under `PackagePath="fable\"` — so a new package is gated on its first commit with
   no edit anywhere — minus any project declaring `<FablePortabilityExemption>reason</...>` in its
   OWN fsproj, which the stage echoes by name on every run. Of those, the ones compiled *directly*
   are the roots of the reference graph (which makes coverage total, since project references are
   acyclic) plus every project holding a `#if FABLE_COMPILER` arm (which compiles it under its own
   properties rather than an entry's). `pwsh ./tests/fable-laws/fable-check.ps1 -List` prints the
   answer with the reason beside each entry and compiles nothing; CI's `fable-portability` job runs
   the same script rather than mirroring its result. Before 1606 the list was hand-kept in two
   places, and 0.78.0 shipped a Renderer whose Fable arm neither of them named.

   The derivation's own go-red proof is `tests/fable-laws/fable-check.tests.ps1` — it builds a
   scratch package tree, puts the 0.78.0 defect shape into it, and asserts the gate fails with no
   list edited. It is not part of the gate; run it when the derivation changes.

   **A narrow lane may SKIP an unchanged compile by content address** (Phase 1619). Each compile is
   keyed on a hash of the entry's transitive `.fs` / `.fsproj` graph, the MSBuild files governing
   every project in it, the Fable tool version, and the entry's own Fable-relevant properties; in
   `-Lane pure|fast` a compile whose address matches its last recorded green is reported as
   `SKIPPED BY ADDRESS` with the address printed, and in `full` the address is written and never
   read. `--noCache` is untouched — nothing here trusts Fable's cache; the address decides whether
   to invoke Fable at all, and a byte that changes the compile changes the address. Every
   uncertainty resolves to "compile": an unresolvable reference, a missing tool manifest, an
   unrecognised lane, an absent or stale-schema record. A red compile DELETES its record, so a tree
   restored to a state that once passed still recompiles.

   `pwsh ./tests/fable-laws/fable-check.ps1 -Addresses` prints each address, its record state and
   the record store's path. `-ProveAddressing` is the address function's own go-red proof — a
   scratch tree of plain files, no compiling, milliseconds — and it runs **inside the gate** on
   every invocation that could skip; if it fails, skipping is withdrawn for that run and the stage
   goes red. The end-to-end half (a narrow lane skips, a one-byte edit to a transitively-referenced
   file misses, the full lane compiles anyway, a red run clears the record) is in
   `fable-check.tests.ps1` beside it, which needs real compiles and so stays out of the gate.
2. **The laws.** [`tests/fable-laws/`](tests/fable-laws/) is a Fable-compilable law project. It runs
   on both pipelines and its output is compared byte for byte, so two pipelines that are each
   internally lawful and disagree about a result still fail. Its `.NET` leg is run by this stage and
   is not a rostered suite (Phase 1647, below). It currently states `DagMerge.mergeDag`'s order-independence over
   generated branch pairs, runs `FoldConfluence.laneFoldLaws` over this tier's reducer, op
   codec and footprint projection, and inflates a committed foreign **dynamic-Huffman** DEFLATE
   stream — the block type `Deflate.compress` never emits and every standard deflate library
   always does, whose .NET conformance check goes through `System.IO.Compression` and therefore
   could never run on the pipeline that actually receives foreign bundles.

   **This stage is the ONLY runner of the .NET leg** (Phase 1647). It was also rostered in
   `test-suites.json`, so every full gate ran the .NET half twice — once as a suite and once here
   as the comparison baseline — while the roster's note described the stage as the only runner.
   The roster entry went; this run could not, being the baseline. One consequence worth knowing:
   `-SkipFable` now skips the .NET laws too, which is what it already meant for the Node leg.

Add a law by adding it to `tests/fable-laws/Laws.fs`; nothing there may use a construct Fable cannot
lower (no Expecto, no `System.IO`, no reflection).

3. **The Fuaran.Core gate** (Phase 217). Fuaran.Core runs no Fable compiler of its own, so this
   repository runs its Fable gate: [`tests/core-fable/core-fable.ps1`](tests/core-fable/core-fable.ps1),
   called from the Fable stage as its own subject (skipped only by `-SkipCoreFable`, or by address
   in a narrow lane). Its **compile leg** Fable-compiles every public `Fuaran.Core.*` package from a
   smoke program that touches each one's encode/decode surface, and checks that every reference was
   transpiled. Its **value leg** prints `Fuaran.Core.ParityVectors.lines ()` on .NET and under Node
   and byte-compares them, failing rather than skipping without Node. Membership is checked against
   this repository's `Fuaran.Core.*` pins plus `tests/core-fable/exclusions.json`. Two things to know:

   - **At a Core pin below `0.31.0` the value leg cannot run**, because the restored Conformance
     package has no `ParityVectors`. The script says so on every run, and it FAILS if a pin at or
     above `0.31.0` restores a package without the table. That is the tripwire; do not "fix" it by
     moving the version constant.
   - **Every Fuaran.Core version cut runs this script against the candidate packages**:
     `pwsh ./tests/core-fable/core-fable.ps1 -CoreVersion <v> -CoreFeed <folder of .nupkg>`. That
     mode restores Core from the folder alone, into an isolated package cache, derives membership
     from the candidate's packages, and requires the value leg. A Core pin raise here is also a
     moment to raise the six `Fuaran.Core.*` pins this gate alone uses, with the others.
   - **The compute layer has its own producer and its own flags.** From 0.33.0 the compute
     packages ship from a separate repository, from its 0.36.0 as `Fuaran.Compute.DataFrame`,
     `Fuaran.Compute.ColumnOps`, `Fuaran.Compute.Conformance` and `Fuaran.Compute.PipelineQuery`, and from its 0.43.0
     `Fuaran.Compute.LinearAlgebra` (namespace `Fuaran.Compute`); they are pinned on `FuaranCoreComputeVersion` in
     `Directory.Packages.props`. A compute cut runs
     `pwsh ./tests/core-fable/core-fable.ps1 -ComputeVersion <v> -ComputeFeed <folder of .nupkg>`,
     independent of the Core pair (either pair alone, or both together); with neither pair, every
     package follows `Directory.Packages.props`. **A Core-only cut skips the compute packages and
     prints that it did**: they pin an older Core until the Core release under test is published, so
     they are gated by their own producer's cut, not compiled against the Core candidate
     (`CoreFableSkipCompute` drops their references; `CORE_FABLE_COMPUTE` gates their touches in
     `Program.fs`). The smoke program is written for the pinned Core line; the version-conditional
     arms that let it compile against two lines at once are retired by the pin raise that ends the
     need for them.
   - **Its law-family calls are not adoption.** `CoreFable.fsproj` declares
     `<CoreConformanceCensusExemption>reason</...>`, so the Core-conformance census
     (`src/Fuaran.UI.Tests/CoreConformanceCensus.fs`) skips it and prints the exemption on every
     run. An exemption with an empty reason fails the census rather than exempting.

### Fable method traps

Five, each of which cost real time and none of which announces itself:

- **The stage's scratch output root is OUTSIDE the repo, so every worktree shared it — and the
  stage WIPES it at start.** Two gates running at once therefore deleted each other's output
  mid-compile. It surfaces as a wall of path exceptions followed by cascading F# errors naming
  `Fuaran.Core.*`, which reads as a genuine portability break and is not one; the first instinct is
  to go looking at the substrate. The root is now keyed on the gate script's own location, so each
  worktree gets its own, and the portability stage prints `output root:` on every run because the
  path is not guessable and seeing it is most of the diagnosis. Out-of-repo placement is still
  deliberate (MAX_PATH — see the stage's own note); it is being out of the repo that made the
  sharing possible in the first place. The address-record store was already keyed this way, but on
  `-SrcRoot` rather than on the tree: a cache two trees over identical sources SHOULD share, while
  scratch output must not.

- **A transpile is not a run.** `dotnet fable` can finish green on JavaScript that dies at its first
  `import`. With nullness ON at the entry project, the canonical wire encoder emits
  `StringBuilder__ToString(sb)`, which the bundled `fable-library-js` 5.0.0 does not export — so
  every module importing the wire types throws a `SyntaxError` before a line of it runs. That is why
  `tests/fable-laws/FableLaws.fsproj` sets `<Nullable>disable</Nullable>` (as `samples/apply-demo`
  does, the other Fable entry project that is actually executed) and why the nullness-ON compile is
  a separate stage that only has to COMPILE.
- **Never pipe `dotnet fable`.** A pipeline reports the LAST command's status, so
  `dotnet fable … | tail` reports `tail`'s success and a failed compile reads as a pass. Read
  `$LASTEXITCODE` from the unpiped call. The same trap catches `node …  | tail` — and note that
  Fable does not wire `[<EntryPoint>] main`'s return value to the process exit status at all, so a
  Fable console must set `process.exitCode` itself (`tests/fable-laws/Program.fs` does).
- **Never Fable-output into `obj/`.** Fable writes beside the project's own build intermediates
  there, re-parses part of the project, and reports errors against files the change never touched.
  Use a fresh directory — `output/` (gitignored) or a temp path.
- **A `let` used exactly ONCE is inlined at its use site — including into a `for` loop's bound,
  which JavaScript re-evaluates every iteration.** So `let n = reader.Read()` followed by
  `for i in 0 .. n - 1` calls `reader.Read()` once per iteration under Fable and once here. Any
  `let` bound to a SIDE-EFFECTING expression and consumed once by a loop bound is this bug; it is
  silent, and the arithmetic downstream of it looks like a data defect rather than a control-flow
  one. `Deflate.readDynamicTables` hit it on HCLEN (`Compression.fs`) and every foreign
  dynamic-Huffman bundle was undecodable in a browser while the .NET suite stayed green. The fix
  is a `mutable` the loop mutates — a mutated binding cannot be inlined. To check: read the
  emitted JavaScript for a `for (...; i <= (...(...));` whose bound contains a call.

`Fuaran.UI.Renderer.Web` embeds a **built artefact from `fuaran-ts`** — the standalone
`@fuaran-ui/renderer` browser bundle — so a .NET consumer needs no Node toolchain. The copy is
generated by [`scripts/sync-renderer-web.ps1`](scripts/sync-renderer-web.ps1) and committed;
`RendererWebCheck` is the drift gate and runs as part of `Check`. **A renderer or reference-CSS
change re-syncs the embedded copy in the same change-set.** The check makes two different
statements depending on what is present and says which: a version-and-vocabulary match is
answerable from committed text always, a byte match needs the bundle built in the sibling and is
reported as *not checked* when it is not — or when it is present but **older than the sources it is
built from** (the renderer and every workspace package it bundles), since a build output nothing rebuilt describes a tree that has since moved, and the drift
it would report names a repair that regresses the embedded copy. See
[`docs/EMBEDDED-RENDERER.md`](docs/EMBEDDED-RENDERER.md).

`content/fuaran-reference.css` is the **canonical** stylesheet and every other host tier ships a byte-copy of it. The copies are generated by `-- Css`, never hand-copied; `-- CssCheck` (also `-- Css --check`) is the drift gate and runs as part of `Check`. A tier whose repo is not in the checkout is reported as *not checked* rather than passing quietly. See [`docs/HOST-STYLING-CHECKLIST.md`](docs/HOST-STYLING-CHECKLIST.md) §1.5c.

The maintainers' workspace-level pack step packs this repository ahead of its downstream consumers, so callers don't have to chain themselves.

## Formatting mandate

Per the workspace mandate, every commit is preceded by a Fantomas pass over changed F# files. `dotnet fantomas` is available via [`.config/dotnet-tools.json`](.config/dotnet-tools.json) (`dotnet tool restore` first if it's missing).

The gate's format stage checks **tracked sources only** — [`.fantomasignore`](.fantomasignore) excludes `bin/` and `obj/`, so the `.fs` copies a build drops into its own output (e.g. `src/Fuaran.UI.Tests/bin/**/renderer-sources/`) cannot redden the stage when a session builds before it formats.

## Cross-repo dependencies

This repo has **no upstream dependencies on any private repo**. It packs into `../local-nuget-feed/` for consumption by downstream apps and runtime tiers, which consume these packs as `PackageReference`s, not `ProjectReference`s.

Downstream tiers' tests reference behaviour that lives partly in this repo (e.g. the canonical-JSON encoder validation against `ArgsJsonContract`). Those tests live with the consuming tier, not here.

## Samples

`samples/demo/` and `samples/catalog/` are browser-driven F#/Fable apps. Ports are allocated from the workspace's 14000-band server + 24000-band Vite range:

- `samples/demo` — server `14000–14009`, Vite `24000–24009`
- `samples/catalog` — server `14010–14019`, Vite `24010–24019`

If `vite.config.mts` / `launchSettings.json` in either sample still references the pre-migration ports, update them to the band above.

## Test partition note

The pre-migration `Fuaran.UI.Tests` project mixed language-tier tests with tests belonging to a downstream runtime tier; those moved out with the split. If a test in this repo grows a dependency on a downstream tier, it belongs over there.

## Render-time sanitization contract

[`SANITIZATION.md`](SANITIZATION.md) declares the injection-safety posture at every string→DOM seam the renderer exposes (Phase 56). New renderer code that touches `prop.custom`, `prop.href`, `prop.src`, or `prop.dangerouslySetInnerHTML` must route through `Fuaran.UI.Renderer.Sanitize.*` or document why the seam is already safe. Custom renderers registered via `IFuaranRuntime.RegisterCustomRenderer` are a host trust boundary — see the "Custom-renderer trust boundary" section of SANITIZATION.md for the contract hosts must follow.

## Public vocabulary discipline

Anything under this repo is visible to OSS consumers. **Do not reference private, unpublished projects or package names in shipped artefacts** — code comments, READMEs, and sample files that ship to NuGet or get rendered into public docs name only the public `Fuaran.UI.*` package set and generic "downstream consumer" framing. Cross-references stay one-way: private consumers may reference this repo; this repo never references them.
