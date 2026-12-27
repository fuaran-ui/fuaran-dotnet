#Requires -Version 7.0
<#
.SYNOPSIS
  The repo's FABLE STAGE: compile the client tier under its own settings, then run the Fable law
  harness under Node and compare it to the same harness on .NET.

.DESCRIPTION
  WHY THIS EXISTS. Until Phase 1488 the only Fable target in this repo was the FAKE `Catalog`
  target — a transpile of a sample, run standalone, executing no assertions. So `Check` and
  `run.ps1` could both be green while the client tier did not compile under a consumer's settings,
  and neither could say anything at all about whether the transpiled algebra still behaves. Both
  halves of that gap are closed here, and this ONE script is what both entry points call: the FAKE
  `FableCheck` target and `run.ps1`. Declared once, read by both — the same posture
  `test-suites.json` takes for the test roster, and for the same reason.

  TWO STAGES, and they answer different questions.

  1. PORTABILITY. The client-tier projects that ship `Content Include="**\*.fs"
     PackagePath="fable\"` are Fable-compiled UNDER THEIR OWN MSBuild PROPERTIES. Under Fable it is
     the ENTRY project's properties that govern the whole transpiled source graph, so a compile
     entered through a `<Nullable>disable</Nullable>` sample says nothing about a nullable-enabled
     consumer — which is exactly what every Fable lane in this repo did before 2026-07-29, and why
     CI's `fable-portability` job exists. This stage is that job, reachable locally. A server-only
     API leaking into a Fable-consumed file, or an F# 10 nullness cascade through a pre-nullable
     Fable library, fails HERE rather than in a consumer's browser.

     WHICH projects is DERIVED FROM THE TREE, not hand-kept (Phase 1606). See "The derivation"
     below; `-List` prints the answer with the reason beside each entry and compiles nothing.

  2. THE LAWS. `FableLaws.fsproj` beside this script is compiled and run under Node, and its output
     is compared BYTE FOR BYTE against the same program on .NET. Each line carries counts, so two
     pipelines that are each internally lawful and disagree about a merge outcome still differ
     line-for-line; a law-only probe would report that as two green runs.

     THIS STAGE IS THE ONLY RUNNER OF THE .NET LEG (Phase 1647). It used to be rostered in
     `test-suites.json` as well, so every full gate ran the .NET half TWICE — once as suite 31 and
     once here as the comparison baseline — while the roster's own note described the stage as if
     it were the only runner. The roster entry is the one that went, because THIS run cannot: it is
     the baseline the byte comparison is against, so dropping it would leave nothing to compare
     Node's output to. One consequence, stated rather than discovered: `-SkipFable` (and only
     `-SkipFable` — no LANE drops this stage) now skips the .NET laws too. That is what the switch
     already meant for the Node leg, and the laws are one subject with two legs.

  AND A THIRD SUBJECT, SINCE PHASE 217: THE FUARAN.CORE GATE. `tests/core-fable/core-fable.ps1`
  compiles every public Fuaran.Core package under Fable and byte-compares Core's own parity table
  (`Fuaran.Core.ParityVectors`) between .NET and Node. Fuaran.Core runs no Fable compiler, so this
  repository runs that gate on its behalf; it is run here as its own child process (section 2b) and
  is skipped only by `-SkipCoreFable` or by a matching address in a narrow lane. Its header says why
  a Core pin that predates the parity table is STATED rather than skipped, and how every Core
  version cut runs the same script against its candidate packages.

  AND A FOURTH, SINCE fuaran#2012: THE PROGRAM UI ADAPTER'S PARITY LEG (c). The bounded program
  core's UI adapter moved here from the program repository with its suites; its client placement is
  compiled to JavaScript and RUN under node over the program specification's driver-semantics family
  (section 2c). That corpus is a sibling clone of the public specification repository, and its
  absence FAILS the stage (Phase 2014).

  AND, SINCE PHASE 2683, THE APPLY PARITY LEG (section 2c'). `samples/apply-demo` Fable-compiled
  and run under node against `src/Fuaran.UI.Ops.Tests/apply-parity.golden.json`, the oracle the .NET
  suite asserts every corpus op's apply outcome against. It is `apply-parity.ps1` beside this
  script, which CI's `fable-parity` job runs too; skipped by `-SkipApplyParity` or `-SkipLaws`.

  AND A FIFTH, SINCE PHASE 2128: THE PACKED-CONSUMER LEG (section 2d). Every compile above enters a
  project and reaches the rest by ProjectReference, which Fable always compiles from SOURCE, so none of
  them can see a package that ships no `fable/` sources. `tests/fable-pack-consumer/` packs
  `Fuaran.UI.Telemetry.Default` and its closure and Fable-compiles a consumer against the PACKAGES,
  which is what a downstream client sees; it is skipped only by `-SkipPackConsumer` or by a matching
  address in a narrow lane. Its static twin, over every published package, is the FAKE
  `FablePackCheck` target (`build/FablePackCheck.fs`).

  AND A SIXTH, SINCE PHASE 2174: THE WATCH-MODE LEG (section 2e). Every compile above is Fable's
  ONE-SHOT compile, and Fable's WATCH mode reports diagnostics the one-shot compile does not: Fuaran.UI
  0.92.0 carried two "Cannot get type info of generic parameter T" errors that only `fable watch`
  printed, so a consumer whose dev script runs Vite from the watcher never reached Vite while this
  stage stayed green. `tests/fable-watch-consumer/` compiles a client-tier consumer under
  `dotnet fable watch` and requires that it prints no error and runs its `--run` command; it is
  skipped only by `-SkipWatchConsumer` or by a matching address in a narrow lane.

  THE DERIVATION (Phase 1606). Fuaran.UI 0.78.0 shipped a Renderer whose `#if FABLE_COMPILER` arm
  did not compile — four bare `JVal` / `JStr` uses with no `open Fuaran.Core` — invisible to the
  .NET build, which compiles only the `#else` arm, and to this gate, whose hand-kept list did not
  name the Renderer. The 0.78.1 fix added it here and to the mirrored list in
  `.github/workflows/apply-parity-fable.yml`, by hand. Two lists that must agree, and that must be
  extended whenever a project gains a conditional arm, drift again. So they are computed:

    shipping   every `src/**/*.fsproj` packing its `.fs` sources under `PackagePath="fable\"` —
               i.e. every package a Fable consumer can transpile. THIS is the set the gate is
               responsible for, and it needs no list: a new package joins it by shipping the
               sources, which is the same act that makes it a Fable package at all.

    exempt     a shipping project may declare `<FablePortabilityExemption>why</...>` in its OWN
               fsproj, beside the pack path it qualifies. The property's VALUE is the reason, so an
               exemption without one cannot be written; the stage prints every exemption by name on
               every run, so it stays visible rather than becoming a list nobody re-reads. Default
               is GATED — a new package is covered on its first commit with no edit here.

    entries    the gated projects that are Fable-compiled directly, as the union of two rules:

               (a) the ROOTS of the gated reference graph — projects no other gated project
                   references. Every gated project is reachable from some root (project references
                   are acyclic), so entering the roots COVERS the whole set, and each covered
                   project's sources — conditional arms included — are compiled by some entry.
                   This is what the 0.78.0 hole actually was: `Renderer.Core` was reached through
                   `ServerDriven` and was fine; `Renderer` was reached by nothing.

               (b) every gated project holding a `#if [!]FABLE_COMPILER` arm. Redundant for
                   coverage — (a) already reaches it — but not for the PROPERTIES it is compiled
                   under, which is the question this stage exists to answer: reached transitively,
                   a project is compiled under the ENTRY's properties, not its own. A project whose
                   behaviour genuinely forks on the pipeline is the one where that distinction
                   costs something, so it is entered on its own account.

    coverage   asserted, not assumed: the closure of the entries over `ProjectReference` must equal
               the gated set. (a) makes that true by construction, so a failure here means the
               derivation stopped seeing part of the tree — which is exactly when a silent gap
               would otherwise open.

    audit      a PACKABLE `src/` project holding a conditional arm while shipping NO `fable\`
               sources fails by name. Such an arm is compiled by nothing and reaches no consumer;
               it is the 0.78.0 shape one step earlier, before the pack path is added.

  THE CONTENT-ADDRESSED SKIP (Phase 1619). The portability stage above is ~65% of this repo's
  gate: twelve `--noCache` compiles, four to five minutes, and on an unchanged tree every one of
  them recomputes an answer nothing has invalidated. So each compile is keyed on a CONTENT ADDRESS,
  and in a NARROW LANE (`run.ps1 -Lane pure|fast`, read here from `FUARAN_TEST_LANE`) a compile
  whose address matches its last recorded green is SKIPPED BY ADDRESS — named, with the address
  printed. THE FULL LANE ALWAYS COMPILES: it writes the address and never reads one, so the skip is
  structurally unreachable on the lane a release cites.

  Nothing here trusts Fable's own cache — `--noCache` is untouched, and the rule that a stale cache
  must never serve a compile is not weakened but made unreachable, because a byte that changes the
  compile changes the address. What the address covers:

    * every `.fs` / `.fsi` and every `.fsproj` in the entry's TRANSITIVE `ProjectReference` closure,
      by content hash — the whole source graph Fable actually reads, not just the entry's own files;
    * every `<Compile Include>` resolving OUTSIDE its project's directory (a linked file), which a
      directory walk would otherwise miss;
    * the MSBuild files GOVERNING each project in that closure — the nearest `Directory.Build.props`
      / `.targets`, `Directory.Packages.props`, `nuget.config`, `global.json` — so a property or a
      package version moving one directory up still moves the address;
    * the Fable tool version from the nearest `.config/dotnet-tools.json`;
    * the entry's own Fable-relevant properties (`Nullable`, `LangVersion`, `DefineConstants`,
      `TargetFramework(s)`), which under Fable govern the WHOLE transpiled graph;
    * the exact compile the record stands for, as a string, so a green recorded under one command
      can never be honoured for a different one;
    * `$addressSchema` — bump it and every recorded green misses, which is the correct direction
      whenever WHAT the address covers changes.

  THE SAFETY DIRECTION IS ALWAYS "COMPILE". An unresolvable reference, an unreadable project, a
  missing tool manifest, an unrecognised lane, an absent or unparseable record: every one of them
  yields NO ADDRESS and therefore a compile. A skip needs a positive match on all of it. A record is
  written only from a GREEN compile, and a RED one deletes the record for that subject outright, so
  the next narrow run recompiles even if the tree is later restored to a state that once passed.

  Records live under the system temp root beside the portability output — outside the repo tree for
  the MAX_PATH reason below, and never committed. They are keyed by the resolved source root, so a
  second worktree and the self-test's scratch tree each keep their own.

  `-Addresses` prints the derived address per compile and exits, the way `-List` prints the derived
  set. `-ProveAddressing` runs the go-red proof for the address function itself over a scratch tree
  of plain files — no compiling, milliseconds — and it runs AUTOMATICALLY at the head of any run
  that could skip. It perturbs real inputs on disk rather than the manifest the hash is taken over:
  editing that manifest would prove only that SHA-256 is sensitive to its input, which is true of
  every hash and says nothing about whether this address reads the tree. The remaining proof — that
  the FULL lane compiles with a matching record present — needs a real end-to-end run and lives in
  `fable-check.tests.ps1` beside this file, with the rest of the derivation's go-red proof.

  AND SINCE PHASE 1623 THE SKIP IS ON THE DEFAULT PRE-MERGE PATH rather than an opt-in curiosity.
  The side's declared fast lane named `-SkipFable` until the WHOLE LANE was measured rather than
  this stage: `run.ps1 -Lane fast` costs 90.6s against 86.4s with the stage dropped on an unchanged
  tree — this stage 3.0s of it, 13 subjects skipped by name — and 116.2s against 80.8s after one
  file in `Fuaran.UI.Renderer` changed, this stage 35.2s for one recompile and twelve skips
  (2026-09-08, this machine, one run each). The declaration dropped the switch on that result, and
  the consequence for anything edited here is worth stating plainly: an address that is wrong is now
  wrong on the run a worker makes before EVERY merge, not only on a lane somebody opted into. That
  is why the go-red proof above runs in-gate and WITHDRAWS skipping rather than warning, and why
  every uncertainty below resolves to "compile" rather than to "skip".

  WHAT A LANE DECIDES IS WHETHER THE SKIP IS ARMED, NEVER WHICH HALF OF THIS STAGE RUNS. Both halves
  are reached by every lane. Phase 1620 measured them at 134.1s (portability, concurrent) and 176.8s
  (the laws), so a lane that dropped one would have looked like the obvious economy — but the
  address makes each of them seconds on an unchanged tree, which leaves a half-dropping lane nothing
  to buy and costs it the coverage. Selecting a half is what `-SkipPortability` / `-SkipLaws` are
  for: switches, named in whatever command a result quotes, for exactly the reason `-SkipFable` is
  not a lane.

  THE POOL, THE TIMINGS AND THE BUDGET (Phases 1620, 3257, 3258). Every leg above runs as a JOB of one
  bounded pool: each portability entry, the two halves of the laws, the render suite, the Core gate, the
  program and apply parity legs, the packed consumer and its self-test, and the watch leg. The degree is
  chosen from the machine as it is just then: the smallest of the job count, a cap, the cores and the
  free memory (`Get-CompileParallelism`), printed with the bound that set it.
  `FUARAN_FABLE_PARALLELISM` overrides the choice, and `1` runs the jobs one at a time in the order the
  sections below stand in. A leg's section decides (the address, the skip, what to run) and says how the
  outcome is read; the pool only runs commands. So the concurrency changes WHEN a leg runs and nothing
  about what it must show.

  THE LOG READS IN SECTION ORDER whatever order the jobs end in. One line is printed as each step
  finishes, with its exit and its seconds, and each leg's output is then printed whole under its own
  heading. A JOB THAT RETURNS NOTHING IS A FAILURE, NOT AN ABSENCE: a queued leg with no result is named
  and fails like one that exited non-zero, because the obvious way to write a pool loses it quietly.

  WHAT JOBS SHARE IS WRITTEN BEFORE THE POOL STARTS, OR NOT AT ALL. `docs/DECISIONS.md` D101 lists what
  each leg writes. In short:
    * Output directories are one per job, named by the job (`-Writes`), and `Invoke-Pool` refuses to
      start when two jobs would write one directory or one inside the other.
    * RESTORES and .NET BUILDS write the `src/*/obj` and `src/*/bin` every crack reads, and two at once
      raced on them ("already exists", intermittently, on Linux). They run first, one at a time, and
      every job then runs `--noRestore` / `--no-build`.
    * A CRACK design-time-builds every project of its closure in place and rewrites two files there.
      Both are turned off for the pool: see section 2f.
  `fable-check.tests.ps1` asserts that no crack restores and that neither file appears.

  THE TIMINGS ARE PRINTED because the stage's cost was invisible: it is ~65% of this repo's gate and
  nothing said so until someone measured a whole run by hand. Every compile reports its wall-clock
  beside Fable's OWN two figures — `parsed in Nms` (cracking the project graph) and `compilation
  finished in Nms` (emitting) — read out of its captured output, because the split between them is
  what says whether a stage grew by gaining a project or by growing one.

  THE BUDGET IS DECLARED, AND IT WARNS. `$FableStageBudgetSeconds` below carries its measurement and
  its date; a run past it prints a WARNING naming the largest contributors. Warn-only, deliberately:
  a gate that goes red because a machine is slow is a gate people learn to step over, and this
  number is a tripwire for a stage that GREW — Phase 1606 derives the entry set from the tree, so a
  new Fable-shipping package adds a full parse with no edit here and nothing else would say so. What
  it cannot do is ATTRIBUTE the growth: no per-compile baseline is stored, so it names the biggest
  contributors and says plainly that is what it is naming. `FUARAN_FABLE_BUDGET_SECONDS` overrides
  the number — which is also how the warning itself is falsified end to end, in
  `fable-check.tests.ps1`.

  THE PROJECT CRACK, AND WHY `--noCache` STAYS (Phase 1622 — a spike, closed as a no-op). The
  `parsed` column above is the biggest single item in this stage, and it is worth knowing exactly
  what it is before anyone tries to remove it.

  WHAT WAS MEASURED, on Fable 5.0.0, 2026-09-08, this machine. `dotnet fable` was run against a
  subject twice: once cold with `--noCache`, and once re-entering an out directory a previous
  non-`--noCache` run had left a `fable_modules/project_cracked.json` in, with one source touched
  so the emit could not be skipped. Two subjects, both at the expensive end of the range below,
  because that is where the question is:

                                     parsed      emitted    wall
    FableLaws (10-project closure)
      cold, --noCache                48,756ms    18,680ms   68.4s
      crack served from cache            116ms   20,200ms   21.8s
    Fuaran.UI.ServerDriven (8)
      cold, --noCache                46,358ms    17,095ms   64.2s
      crack served from cache            105ms   19,032ms   20.5s

  Read that as an observation and not as a theory of Fable's internals: with the crack served from
  disk the `parsed` figure falls by ~99.8% while the EMIT figure does not move, and the whole
  saving shows up in the wall clock. Whatever else `parsed` may cover, essentially all of it is
  work a persisted crack removes — and the compile still does everything it did before. `--noRestore`
  is NOT the lever: it took `parsed` to 43.1s / 45.9s, ~10%, so the cost is the per-project MSBuild
  design-time builds themselves.

  AND THE COST IS A FUNCTION OF THE PROJECT GRAPH, not of the source. Every entry in one full-lane
  run of this stage, against the size of its transitive `ProjectReference` closure:

    closure   1     2     2     2     3      4      4      4      5      6      7      8      10
    parsed   2.3s  3.9s  4.9s  5.1s  12.6s  23.6s  23.7s  24.3s  41.2s  54.5s  38.6s  76.2s  115.3s

  Steeply, and not linearly. Those are the CONTENDED figures — one run at degree 4, 731.2s of
  compile inside 330.8s of wall-clock — so read the shape and not the absolute values; the
  uncontended pair above puts the same eight-project closure at 46.4s rather than 76.2s. The
  `parsed` column is therefore a graph-size meter, and a package that gains a reference EDGE grows
  this stage more than one that gains a thousand lines. (`Fuaran.UI.Renderer`, closure 7 at 38.6s,
  sits below its neighbours — the relation is a shape, not a formula.)

  THE PHASE'S PREMISE WAS THAT THIS FIGURE WAS THE CRACK **PLUS** THE FCS PARSE, and that the split
  decided whether caching the crack was worth anything. The split is ~100/0, so it is worth a great
  deal — which is why the answer below is a refusal on safety grounds rather than on value.

  WHY IT IS NOT DONE. Two findings, and either alone is decisive.

    * FABLE 5.0.0 EXPOSES NO SEAM THAT SEPARATES THE CRACK FROM THE OUTPUT. It already persists the
      crack — `CacheInfo.TryRead`/`Write` over `fable_modules/project_cracked.json`, invalidated by
      `isOlderThanCache` — and `--noCache` is the ONE flag that suppresses it, the same flag that
      suppresses reuse of emitted files ("Recompile all files, including sources from packages",
      per `--help`). The CLI carries no argument that injects a crack, names a pre-computed one, or
      selects a resolver; the `ProjectCrackerResolver` interface is a LIBRARY seam, reachable only
      by a bespoke host that references `Fable.Compiler` and reimplements the compile pipeline. That
      host would no longer be the `dotnet fable` a consumer runs, which is the one thing this stage
      exists to be. (`--noCache` is a real, validated flag, not a tolerated unknown: Fable rejects
      `--zzzNotAFlag` by name, and a `--noCache` run demonstrably writes no `project_cracked.json`.)

    * THE PERSISTED CRACK IS INSEPARABLE FROM `fable_modules`, AND REUSING THAT DIRECTORY
      REINTRODUCES A STALE-GREEN CLASS THIS ESTATE HAS ALREADY RECORDED. The record is bound by
      absolute path to the `fable_modules` inside its own out directory, so reusing it means
      persisting that directory — which also holds the COPIED PACKAGE SOURCES and their emitted
      JavaScript, in version-named folders that a same-version repack off the local feed does not
      rename. Fable copies such a folder only if it is absent. So a repacked `Fuaran.Core.*` at an
      unchanged version would be compiled from the OLD copied sources, silently and green. Phase
      1619's content address does not see it either: it hashes the PIN in
      `Directory.Packages.props`, which a same-version repack does not move.

  WHAT A LATER PHASE WOULD HAVE TO SETTLE, stated so it is a decision and not a rediscovery. It
  would need its own content address over the CRACK's inputs alone (the fsproj graph, the governing
  MSBuild files, the package versions, the tool version) deciding whether to keep or destroy
  `project_cracked.json`; an answer to the same-version-repack hole above, which no file hash in
  this repo can currently supply; a reconciliation with `Get-TreeScratchRoot`'s wipe-at-start
  invariant, which exists because two gates once deleted each other's output mid-compile; and — the
  part that is a policy call rather than an engineering one — a deliberate decision to let the FULL
  lane consult a cache, which Phase 1619 made structurally unreachable there on purpose. Three of
  those are work; the fourth is not this script's to take.

  SO THE RULE STANDS UNCHANGED: every compile here passes `--noCache`, and the only mechanism that
  avoids paying for one is Phase 1619's skip, which declines to INVOKE Fable at all and never asks
  Fable to trust anything.

  ONE ENTRY PER PROPERTY SIGNATURE, AND WHY IT IS NOT DONE (Phase 1621 — a spike, closed as a
  no-op). Phase 1622 above established that the `parsed` column is a GRAPH-SIZE meter, so the
  remaining headroom in this stage is in entering fewer projects rather than in parsing each one
  faster. The obvious lever is this stage's own rule (b): a project is entered on its own account
  for the PROPERTIES it is compiled under, so entries sharing a property signature appear to be
  re-proving one settled question. Compile one synthetic entry per distinct signature, carrying
  that signature and project-referencing every member, and twelve compiles become two.

  THE SIGNATURE SET, read from the tree on 2026-09-08. Four Fable-relevant properties resolved
  through the repo's single governing `Directory.Build.props` (there is no other — no `src/` or
  `tests/` override exists, which is why a synthetic entry could have lived anywhere in the repo):

    Nullable=enable  LangVersion=latest  DefineConstants=  TargetFramework=net10.0   10 entries
      Fuaran.UI, .Ops, .Ops.CleanRoom, .OpStream.Abstractions, .OpStream.Dag.Abstractions,
      .OpStream.Replay, .ServerDriven, .StyleObserver, .ThemeManifest, .FastPath
    Nullable=disable LangVersion=latest  DefineConstants=  TargetFramework=net10.0    2 entries
      Fuaran.UI.Renderer, Fuaran.UI.Renderer.Core

  Note which projects those are, because the roadmap phase that proposed this named a different
  pair: `ServerDriven` declares NO `Nullable` and inherits `enable` — its own fsproj says so, in
  the comment recording that Renderer.Core "failed with 31 FS3261s via THIS project (nullness on,
  per Directory.Build.props)". The two nullable-disabled entries are the two Renderers. The union
  reference closures the grouping would have produced are 14 projects (enable) and 7 (disable),
  against per-entry closures of 1 to 8 today.

  WHAT WAS MEASURED, on Fable 5.0.0, 2026-09-08, this machine. Three scratch packages: `Borrowed`
  exporting a value; `User`, whose `#if FABLE_COMPILER` arm names `Probe.Borrowed.value` while
  declaring NO ProjectReference to it — the shape of a Fable arm that has not declared its own
  dependency; and a synthetic group entry referencing both, exactly as the grouping would generate.

    User compiled ALONE, as its own entry                            FAILS  — "'Probe' is not defined"
    the same User inside a group entry listing (User, Borrowed)      PASSES — the failure is masked
    the same User inside a group entry listing (Borrowed, User)      FAILS
    a group entry with <Nullable>disable</Nullable> over a member
      whose source is a nullness offence                             PASSES
    the same member under a group entry with <Nullable>enable</...>  FAILS  — FS3261 on the MEMBER

  The last pair is the good news and it is worth keeping: it demonstrates directly, rather than by
  inference from a comment, that a multi-reference ENTRY's properties govern a MEMBER's sources —
  the premise this stage's whole rule (b) rests on and which had never been executed anywhere.

  THE FIRST THREE ARE THE REFUSAL. Fable flattens the whole reference graph into ONE compilation,
  and per-project reference boundaries are NOT enforced within it: whether a member can see another
  member's namespace is decided purely by flattened SOURCE ORDER, which tracks the group entry's
  reference declaration order (inverted — the two group rows above differ in nothing else). So a
  member's undeclared borrow is caught or masked depending on an ordering that the derivation would
  pick arbitrarily and that no author controls.

  WHY THAT IS DECISIVE RATHER THAN A CAVEAT. It re-opens the exact hole this stage was built to
  close. Fuaran.UI 0.78.0's Renderer arm did not compile because four bare `JVal` / `JStr` uses had
  no `open Fuaran.Core` — a MISSING-DEPENDENCY defect inside a `#if FABLE_COMPILER` arm, which
  `dotnet build` cannot see because it compiles only the `#else` arm. Under grouping, a sibling
  member that did bring that namespace into scope earlier in the flattened order would have made
  that defect compile green. The isolated per-entry compile is what proves a package's Fable arm
  declares its own dependencies, which is the question a CONSUMER transpiling that package alone
  asks — and it is not redundant with anything else in this repo's gate.

  AND THE NARROWING CANNOT BE ENGINEERED AWAY BY GROUPING LESS. Member `M` keeps its isolation only
  when the group's union closure equals `C(M)`, which can hold for at most the ONE member whose
  closure already contains every other's. Read against the sets above that is not a hedge, it is
  the whole result: the enable group's largest member closure is 8 against a union of 14, so all
  ten of its members lose their isolation; the disable group's union is 7, which IS `Renderer`'s
  own closure, so `Renderer` keeps its isolation and `Renderer.Core` — entered on its own account
  precisely BECAUSE it carries a conditional arm — is the one that loses. That group is also the
  one worth the least: collapsing it saves exactly one compile of twelve. A member that IS spared
  is by construction the graph root the derivation would have entered anyway. So the sound group
  size is one, which is the derivation this stage already has.

  WHAT A LATER PHASE WOULD HAVE TO SETTLE, stated so it is a decision and not a rediscovery: a way
  to enforce reference boundaries INSIDE one Fable compilation (Fable 5.0.0 offers none, and the
  ordering above is not a documented contract to build on); or a second, cheap per-member check
  that the Fable arm's dependencies are declared, at which point grouping becomes a pure scheduling
  question again. The assertions that would falsify this note if Fable's semantics change live in
  `fable-check.tests.ps1` beside this file — a masking that stops masking turns those red and sends
  the reader back here, rather than leaving this paragraph to age quietly into being wrong.

  THREE DEFECTS THIS STAGE NO LONGER HAS, AND WHY THE RECORD IS HERE (Phase 1749). A 2026-09-14
  roadmap phase was authored against this stage from a bundle six workers voted during the
  2026-09-06 campaign — none of whom could fix a gate script, which is under the campaign hard-deny
  floor. By the time it was dispatched, three of its four claims described a tree that had moved.
  They are recorded here rather than only in that phase's outcome because this header is what the
  next person auditing this stage reads, and because a defect list nobody re-checks is re-filed:

    * "THE PORTABILITY SCRATCH ROOT IS PROCESS-GLOBAL, KEYED BY PROJECT NAME, AND WIPED AT START,
      SO TWO CHECKOUTS DESTROY EACH OTHER'S IN-FLIGHT OUTPUT." True until Phase 1605/1619; see
      `Get-TreeScratchRoot` below, which keys the leaf on this script's own location. The phase's
      proposed remedy was a worktree- OR PID-derived suffix: the worktree half is what shipped, and
      the PID half is declined in that function's own note, because a stable per-tree path is what
      leaves a failed compile's output on disk to read afterwards. Its go-red proof shipped with it
      — `fable-check.tests.ps1` runs a SECOND COPY of this script from another path over the same
      `-SrcRoot` and asserts the two roots differ, which a fixed leaf fails.
    * "THE PORTABILITY LIST OMITS `Fuaran.UI.Renderer`, THE LARGEST CLIENT-TIER PROJECT." True
      until Phase 1606 made the set DERIVED from the pack path rather than hand-kept in two places.
      Renderer has been an entry since; the 1622 measurement table above times it at closure 7.
      There is no list to omit anything from, which is the point of that derivation.
    * "`$lineShape` NEEDS `SELECTIONFIELD|DATESENTINEL` SO THE 1531 LAWS' PER-CASE LINES JOIN THE
      BYTE COMPARISON." Both tokens have been in it since those laws landed, alongside 1674's
      `DAGCHECKPOINT`. Note what would have happened had this been implemented from the shard
      instead of checked: nothing, silently — adding a token already present is a no-op, and the
      phase would have shipped green having changed nothing.

  The fourth claim WAS live and is what 1749 shipped: `Fuaran.UI.LayoutObserver` carried a
  `<FablePortabilityExemption>` from 1606 because its `#if FABLE_COMPILER` arm opened `Browser` /
  `Browser.Types` against a `Fable.Browser.Dom` the project does not reference. The exemption's
  reason held; its implied remedy — add the PackageReference, a versioned widening of a published
  package's dependency set — did not, because neither `open` was load-bearing: every browser call
  in that arm goes through `[<Emit>]` over `obj`. Deleting them, plus three signatures that were
  lying about null, made the arm compile under the project's own nullness-ON settings. The
  exemption is gone and the project is an ordinary entry here.

  METHOD NOTES — both learned the hard way, both recorded in `CLAUDE.md` under "Fable method
  traps", and both binding on anything added here:

    * `dotnet fable`'s exit code is read DIRECTLY from `$LASTEXITCODE`. It is never piped — a pipe
      reports the LAST command's status, so `dotnet fable ... | tail` reports `tail`'s success and a
      failed compile reads as a pass. CAPTURING is not piping: `$out = & dotnet fable ...` leaves
      `$LASTEXITCODE` carrying Fable's own status, and capture is what concurrency forces — a dozen
      interleaved live streams cannot be read.
    * The output directory is never `obj/`. Fable writes beside the project's own build
      intermediates there, re-parses part of the project, and reports errors against files the
      change never touched — an hour of looking in the wrong place.

  `dotnet fable` is a .NET local tool and `node` is a real executable, so neither meets the npm
  PowerShell shim. The one npm command here, the render suite's install, goes through `Invoke-NpmAnyOs`.

  EXIT 0 = every leg this run was asked for is green, and each one skipped is named.
#>
[CmdletBinding()]
param(
    # Skip the client render suite (`tests/fable-render/`, Phase 2550) alone — a switch, never a
    # lane. `-SkipLaws` skips it too: both are the behavioural half that runs under Node.
    [switch] $SkipRender,
    # Skip the client-tier portability compiles (the slow half).
    [switch] $SkipPortability,
    # Skip the law harness (the half that needs Node).
    [switch] $SkipLaws,
    # Skip the Fuaran.Core Fable gate (`tests/core-fable/`, Phase 217) — a switch, never a lane,
    # for the reason `-SkipFable` is not one: a lane decides whether a skip is ARMED, not which
    # part of the stage runs.
    [switch] $SkipCoreFable,
    # Skip the packed-consumer leg (`tests/fable-pack-consumer/`, Phase 2128) — a switch, never a
    # lane, for the same reason.
    [switch] $SkipPackConsumer,
    # Skip the watch-mode leg (`tests/fable-watch-consumer/`, Phase 2174) — a switch, never a lane,
    # for the same reason.
    [switch] $SkipWatchConsumer,
    # Skip the apply parity leg (`apply-parity.ps1`, Phase 2683) alone — a switch, never a lane.
    # `-SkipLaws` skips it too: it is behaviour run under Node, like the laws.
    [switch] $SkipApplyParity,
    # Keep the emitted JavaScript and the two captured outputs for inspection.
    [switch] $KeepOutput,
    # Print the derived portability set — entries, why each is one, what they cover, and every
    # declared exemption — then exit without compiling anything. This is the surface a reader (or
    # a workflow) consumes instead of re-deriving the list by hand.
    [switch] $List,
    # The directory the derivation walks. Defaults to `src/`, the repo's package tree. Overridden
    # ONLY by `fable-check.tests.ps1` beside this script, which runs this same derivation over a
    # scratch tree to prove the gate can go red. A gate whose scope is redirectable in ordinary use
    # would be no gate at all, so nothing else passes it.
    [string] $SrcRoot,
    # Print the content address of every compile this stage would perform — the entries and the law
    # harness — then exit without compiling anything. The `-List` posture, one question along.
    [switch] $Addresses,
    # Run the go-red proof for the ADDRESS FUNCTION over a scratch tree of plain files and exit. It
    # compiles nothing and costs milliseconds, which is why the same proof also runs automatically
    # at the head of any run that could skip a compile.
    [switch] $ProveAddressing,
    # Run the go-red proof for the LEG DIAGNOSTICS and exit (Phase 2253): test doubles that kill a
    # child, exit with a status of their own and name a command that does not exist, each required
    # to produce a full account of the leg. Compiles nothing; costs about a second.
    [switch] $ProveLegDiagnostics
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..' '..')).Path
$scriptRoot = $PSScriptRoot
$failures = New-Object System.Collections.Generic.List[string]
$stageClock = [Diagnostics.Stopwatch]::StartNew()

# ── The declared cost of this stage (Phase 1620) ────────────────────────────
#
# MEASURED 2026-12-23 on 16 logical cores and 32,281 MB of memory: the full lane, 23 portability entries
# plus the law harness and the other legs, nothing skipped by address, warm NuGet caches,
# `FUARAN_FABLE_PARALLELISM` unset. The stage chose 4, set by the cap.
#
#   Phase 3257, the entries in the pool and eight legs after it, no other gate running      1033.7s
#   Phase 3258, every leg in the pool, beside other sessions' builds                          717.1s
#
# A compile's own wall-clock inflates under contention, so a row in the timing table is what that
# compile cost ON THIS RUN, never what it would cost alone.
#
# The budget is the stage's WALL CLOCK, because that is what a person waits for and what grew
# unnoticed. It is 1.5x the first figure, and Phase 3258 left it: its own runs were never alone on the
# machine, and CI's `fable-portability` job, the one other host, took 1440.5s before the pool held
# every leg (`-SkipLaws`, a 4-core Linux runner, 2026-12-23) and has not been timed since. Move the
# number WITH a fresh measurement beside it, never silently: a budget whose provenance has been edited
# away is not a measurement.
$FableStageBudgetSeconds = 1550

# How many jobs may run at once, whatever the machine; each has at most one `dotnet fable` at a time. The degree is also held to
# the core count and to the free memory: see `Get-CompileParallelism`.
#
# The cap is a measured bound. Phase 2253 ran the portability half, then 17 compiles, at 12 at once on
# 8 logical cores: 1554s, against about 135s at 4, because twelve project graphs each stayed in memory
# for far longer. Raising it adds the load that gets a leg killed without shortening the stage.
$FableStageMaxParallelCompiles = 4

# The memory one job needs, in MB: the peak working set of the WHOLE process tree of the largest job in
# the pool, sampled about three times a second. MEASURED 2026-12-23 on 16 logical cores and 32,281 MB,
# Fable 5.0.0. The entries and the law harness's 1,928 MB were taken one at a time (Phase 3257); the rest
# are the higher of a run on its own and a run in the pool (Phase 3258), where the law harness read less:
#
#   the law harness's Fable compile    1,928 MB     the program parity leg      1,501 MB
#   the packed consumer                1,910 MB     the Core gate               1,182 MB
#   the watch leg                      1,819 MB     Fuaran.UI.Ops (middle)      1,187 MB
#   the apply parity leg               1,798 MB     Fuaran.UI.Design.Seam         264 MB
#   the render suite                   1,704 MB
#   Fuaran.UI.Program (an entry)       1,515 MB
#
# The peak is the compiler process at the end of the emit; MSBuild's own processes are gone by then.
$FableCompilePeakMB = 1928

# One row per compile this run performed, skipped, or failed — in the order it met them.
$timings = New-Object System.Collections.Generic.List[object]

function Add-Timing {
    param(
        [string] $label,
        [string] $state,
        [double] $seconds,
        [object] $parsedMs = $null,
        [object] $emittedMs = $null
    )
    $timings.Add([pscustomobject]@{
            Label     = $label
            State     = $state
            Seconds   = $seconds
            ParsedMs  = $parsedMs
            EmittedMs = $emittedMs
        })
}

function Get-FableTiming {
    <#
      Fable's own two figures, read out of a captured compile's output: `... parsed in 7319ms` (the
      project graph cracked) and `Fable compilation finished in 15124ms` (the emit). Either may be
      absent — a compile that failed while cracking never reaches the second — and an absent figure
      is `$null`, printed as `-`. Never zero: a zero is a measurement, and nobody made this one.
    #>
    param([string[]] $lines)
    $parsed = $null
    $emitted = $null
    foreach ($line in $lines) {
        if ($line -match 'parsed in (\d+)ms') { $parsed = [int] $Matches[1] }
        elseif ($line -match 'compilation finished in (\d+)ms') { $emitted = [int] $Matches[1] }
    }
    return [pscustomobject]@{ ParsedMs = $parsed; EmittedMs = $emitted }
}

function Get-CompileParallelism {
    <#
      How many of `-Count` Fable jobs may run at once, and WHICH BOUND SAID SO: an object carrying
      `Degree`, `Bound` and `Readings`, the last being the figures the choice was made from.

      The degree is the smallest of four: the job count, `$FableStageMaxParallelCompiles`, the logical
      core count, and the free memory divided by `$FableCompilePeakMB`. On a tie the earlier in that
      order is named. It is never below 1: a machine with too little memory for one compile still has
      to run the stage, and one at a time is the least it can ask for.

      `-FreeMB` is what `Get-HostMemory` read, passed in rather than read here so that
      `fable-check.tests.ps1` can supply its own. `$null` means "could not be read" and drops that
      bound, which leaves the rule this stage had before it read memory. It is untyped because `[int]`
      would turn `$null` into 0, and 0 is a reading.

      `FUARAN_FABLE_PARALLELISM` overrides the cap, the cores and the memory, and `1` is the sequential
      lane. An unparseable or non-positive value falls back to the choice above: the safety direction
      here is "run the stage", never "fail deciding how to".
    #>
    param(
        [Parameter(Mandatory)] [int] $Count,
        [Parameter(Mandatory)] [AllowNull()] [object] $FreeMB,
        [int] $Cores = [Environment]::ProcessorCount
    )

    $bounds = @([pscustomobject]@{ Name = 'job count'; Limit = $Count })
    $requested = 0
    if ([int]::TryParse("$env:FUARAN_FABLE_PARALLELISM".Trim(), [ref] $requested) -and $requested -ge 1) {
        $bounds += [pscustomobject]@{ Name = 'FUARAN_FABLE_PARALLELISM'; Limit = $requested }
    }
    else {
        $bounds += [pscustomobject]@{ Name = 'cap'; Limit = $FableStageMaxParallelCompiles }
        $bounds += [pscustomobject]@{ Name = 'cores'; Limit = $Cores }
        if ($null -ne $FreeMB) {
            $bounds += [pscustomobject]@{ Name = 'memory'; Limit = [int] [Math]::Floor($FreeMB / $FableCompilePeakMB) }
        }
    }

    $tightest = $bounds[0]
    foreach ($bound in $bounds) { if ($bound.Limit -lt $tightest.Limit) { $tightest = $bound } }

    $memory = if ($null -eq $FreeMB) { 'free memory unreadable' } else { "$FreeMB MB free at $FableCompilePeakMB MB a job" }
    return [pscustomobject]@{
        Degree   = [Math]::Max(1, $tightest.Limit)
        Bound    = $tightest.Name
        Readings = (@($bounds | ForEach-Object { "$($_.Name) $($_.Limit)" }) + $memory) -join ', '
    }
}

function Get-BudgetSeconds {
    # The declared literal, unless the environment names another. Anything unreadable falls back to
    # the literal rather than disabling the check.
    if ($env:FUARAN_FABLE_BUDGET_SECONDS) {
        $requested = 0.0
        $styles = [Globalization.NumberStyles]::Float
        $invariant = [Globalization.CultureInfo]::InvariantCulture
        if ([double]::TryParse($env:FUARAN_FABLE_BUDGET_SECONDS.Trim(), $styles, $invariant, [ref] $requested) -and $requested -gt 0) {
            return $requested
        }
    }
    return [double] $FableStageBudgetSeconds
}

function Write-Stage {
    param([string] $message)
    Write-Host ""
    Write-Host "── Fable: $message ──────────────────────────────" -ForegroundColor Cyan
}

# ── Legs: running one and reporting one that failed (Phase 2253) ────────────
#
# Under machine load a leg was seen to end `exit -1` with nothing else: the failure line said
# `(exit -1)`, so a killed child, a crashed compiler and a real defect read the same and the only way
# to tell was a re-run. Every leg that ends non-zero now goes through `Write-LegFailure`, which
# prints the leg, the command, the exit and what that status usually means, the elapsed time,
# whether a timeout fired, the host's memory and process pressure, and the tail of the leg's output.
#
# THIS SCRIPT SETS NO PER-LEG TIMEOUT: a leg ends when its process does, so "timeout fired" is
# always "no" and is printed as such rather than omitted. A -1 is therefore a child that was KILLED
# or CRASHED (an out-of-memory kill, a sibling session reaping `dotnet`, a runspace torn down), and
# the memory line is the evidence for the first of those. What bounds the load this script adds
# itself is `$FableStageMaxParallelCompiles`, with its measurement.

$LegTailLines = 25

function Get-ExitMeaning {
    param([object] $exit)
    if ($null -eq $exit) { return 'no exit status was produced: the command never started, or its host was torn down' }
    switch ([int] $exit) {
        0 { return 'success' }
        -1 { return 'killed or crashed: -1 (0xFFFFFFFF) is not a status Fable or fsc return, it is how a child that was terminated reads' }
        137 { return '128+9 = SIGKILL, typically the out-of-memory killer' }
        143 { return '128+15 = SIGTERM, the process was asked to stop' }
        -1073741510 { return '0xC000013A, interrupted (Ctrl+C or the console closed)' }
        -1073741819 { return '0xC0000005, access violation (a crash)' }
        -1073740791 { return '0xC0000409, stack buffer overrun (a crash)' }
        default { return 'the command reported this status itself' }
    }
}

function Get-HostMemory {
    # The one reading of this machine's memory, for the parallelism choice and for a failed leg's
    # account. It is CIM, so Windows only: elsewhere `FreeMB` is `$null` and `Unreadable` says why.
    try {
        $os = Get-CimInstance Win32_OperatingSystem -ErrorAction Stop
        return [pscustomobject]@{
            FreeMB     = [int] [Math]::Round($os.FreePhysicalMemory / 1024)
            TotalMB    = [int] [Math]::Round($os.TotalVisibleMemorySize / 1024)
            Unreadable = $null
        }
    }
    catch {
        return [pscustomobject]@{ FreeMB = $null; TotalMB = $null; Unreadable = $_.Exception.Message }
    }
}

function Get-HostPressure {
    $memory = Get-HostMemory
    if ($memory.Unreadable) { return "unreadable here ($($memory.Unreadable))" }
    $dotnet = @(Get-Process -Name dotnet -ErrorAction SilentlyContinue).Count
    return "free memory $($memory.FreeMB) MB of $($memory.TotalMB) MB; $dotnet dotnet process(es); $([Environment]::ProcessorCount) logical core(s)"
}

function Write-LegFailure {
    <#
      Prints the account of one failed leg and returns the one-line summary to put in `$failures`.
      `-Note` carries a reason the exit status cannot (a leg that returned no result at all).
    #>
    param(
        [string] $Leg,
        [string] $Command,
        [object] $Exit,
        [double] $Seconds,
        [string[]] $Output = @(),
        [string] $Note = ''
    )

    $exitText = if ($null -eq $Exit) { 'none' } else { "$Exit" }
    $meaning = Get-ExitMeaning $Exit
    $lines = @($Output | Where-Object { $null -ne $_ })
    $tail = @($lines | Select-Object -Last $LegTailLines)

    Write-Host "  LEG FAILED: $Leg" -ForegroundColor Red
    Write-Host "    command : $Command" -ForegroundColor Red
    Write-Host "    exit    : $exitText ($meaning)" -ForegroundColor Red
    Write-Host ("    elapsed : {0:F1}s" -f $Seconds) -ForegroundColor Red
    Write-Host '    timeout : did not fire (this script sets no per-leg timeout; the leg ended when its process did)' -ForegroundColor Red
    Write-Host "    host    : $(Get-HostPressure)" -ForegroundColor Red
    if ($Note) { Write-Host "    note    : $Note" -ForegroundColor Red }
    if ($tail.Count -eq 0) {
        Write-Host '    output  : none captured - the leg wrote nothing before it ended' -ForegroundColor Red
    }
    else {
        Write-Host "    output  : last $($tail.Count) of $($lines.Count) line(s)" -ForegroundColor Red
        foreach ($line in $tail) { Write-Host "      | $line" -ForegroundColor Red }
    }

    $noteText = if ($Note) { "; $Note" } else { '' }
    return ("{0} FAILED (exit {1} after {2:F1}s: {3}; no script timeout set{4}) - full account above" -f $Leg, $exitText, $Seconds, $meaning, $noteText)
}

function Invoke-Leg {
    <#
      Runs ONE native command as a leg: echoes its output live (stderr merged), keeps every line, and
      reads the exit status from the command itself. `$LASTEXITCODE` is seeded `$null`, not zero, so a
      command that never starts reads as "no status" and fails, rather than inheriting a previous
      leg's zero. The status is read off the pipeline's native command, never off a pipe's last stage.
      Returns `Exit`, `Seconds`, `Output` and `Command` for `Write-LegFailure`.
    #>
    param(
        [Parameter(Mandatory)] [string] $Exe,
        [string[]] $Arguments = @(),
        [string] $Indent = '  ',
        [switch] $Quiet
    )

    $legLines = New-Object System.Collections.Generic.List[string]
    $ErrorActionPreference = 'Continue'
    $global:LASTEXITCODE = $null
    $legClock = [Diagnostics.Stopwatch]::StartNew()
    try {
        & $Exe @Arguments 2>&1 | ForEach-Object {
            $text = [string] $_
            $legLines.Add($text)
            if (-not $Quiet) { Write-Host "$Indent$text" }
        }
    }
    catch {
        $legLines.Add("could not run: $($_.Exception.Message)")
    }
    $legExit = $global:LASTEXITCODE
    $legClock.Stop()

    return [pscustomobject]@{
        Exit    = $legExit
        Seconds = $legClock.Elapsed.TotalSeconds
        Output  = $legLines.ToArray()
        Command = (@($Exe) + $Arguments) -join ' '
    }
}

function Invoke-LegDiagnosticsProof {
    <#
      The go-red proof for the reporting above, run over test doubles that fail the way a loaded
      machine made legs fail: a child that is KILLED mid-run, one that exits with a status of its
      own, and a command that does not exist. For each, the account must name the leg, the command,
      the exit, the elapsed time and the timeout verdict, and carry the tail of what the leg wrote.
      Nothing is compiled; it costs about a second. Returns the failures it found.
    #>
    $found = New-Object System.Collections.Generic.List[string]
    $pwshExe = (Get-Process -Id $PID).Path

    $cases = @(
        @{ Leg = 'killed double'; Arguments = @('-NoProfile', '-Command', 'Write-Output "last words before the kill"; Stop-Process -Id $PID -Force'); Expect = 'last words before the kill'; ExpectExit = $null }
        @{ Leg = 'exit-7 double'; Arguments = @('-NoProfile', '-Command', 'Write-Output "about to fail"; exit 7'); Expect = 'about to fail'; ExpectExit = 7 }
        @{ Leg = 'unstartable double'; Arguments = $null; Expect = 'could not run'; ExpectExit = $null }
    )

    function Assert-Account {
        param([string] $leg, [string] $what, [bool] $held)
        if (-not $held) { $found.Add("leg diagnostics proof ($leg): $what") }
    }

    foreach ($case in $cases) {
        $leg =
            if ($null -eq $case.Arguments) { Invoke-Leg -Exe 'fuaran-no-such-command-2253' -Quiet }
            else { Invoke-Leg -Exe $pwshExe -Arguments $case.Arguments -Quiet }

        # The account is a Write-Host stream, so it is read back from the information stream; the
        # one-line summary is the function's return value and is kept apart from it.
        $printed = & {
            $script:proofSummary = Write-LegFailure -Leg $case.Leg -Command $leg.Command -Exit $leg.Exit -Seconds $leg.Seconds -Output $leg.Output
        } 6>&1 | ForEach-Object { [string] $_ }
        $summary = $script:proofSummary
        $text = $printed -join "`n"

        Assert-Account $case.Leg 'a non-zero or missing status is a failure, never a pass' ($leg.Exit -ne 0)
        Assert-Account $case.Leg 'the account names the leg' ($text -match [regex]::Escape("LEG FAILED: $($case.Leg)"))
        Assert-Account $case.Leg 'the account carries the command' ($text -match 'command : \S')
        Assert-Account $case.Leg 'the account carries the exit' ($text -match 'exit    : ')
        Assert-Account $case.Leg 'the account carries the elapsed time' ($text -match 'elapsed : \d')
        Assert-Account $case.Leg 'the account states the timeout verdict' ($text -match 'timeout : did not fire')
        Assert-Account $case.Leg 'the account carries the tail of the output' ($text -match [regex]::Escape($case.Expect))
        Assert-Account $case.Leg 'the one-line summary names the leg' ($summary -match [regex]::Escape($case.Leg))
        if ($null -ne $case.ExpectExit) {
            Assert-Account $case.Leg "the exit is the leg's own status ($($case.ExpectExit))" ($leg.Exit -eq $case.ExpectExit)
        }
    }

    return $found
}

# ── 1. Portability ──────────────────────────────────────────────────────────
#
# The set is DERIVED — see "The derivation" in the header above. Nothing below is a list of
# projects: a project joins the gate by shipping `fable\` sources, and leaves it only by declaring
# `<FablePortabilityExemption>` in its own fsproj.

# Repo-relative, forward slashes — stable across platforms and readable in a failure line.
function ConvertTo-RepoRelative {
    param([string] $path)
    ([IO.Path]::GetRelativePath($repoRoot, $path)) -replace '\\', '/'
}

# `XmlDocument.Load` (rather than an `[xml]` cast over `Get-Content`) so a byte-order mark or a
# declared encoding is handled by the parser rather than by luck.
function Read-ProjectXml {
    param([string] $path)
    $doc = New-Object System.Xml.XmlDocument
    $doc.Load($path)
    $doc
}

# A project ships Fable sources when it packs `*.fs` under `fable\`. The `*.fsproj` half of the
# same Include is deliberately not enough on its own: a project packing only its fsproj would give
# a consumer nothing to compile.
function Test-ShipsFableSources {
    param([System.Xml.XmlDocument] $doc)
    foreach ($content in $doc.SelectNodes('//Content[@PackagePath][@Include]')) {
        if ($content.GetAttribute('PackagePath') -notmatch '^fable[\\/]?$') { continue }
        foreach ($pattern in ($content.GetAttribute('Include') -split ';')) {
            if ($pattern.Trim() -match '\*\.fs$') { return $true }
        }
    }
    return $false
}

# `#if` / `#elif` only — a bare mention of FABLE_COMPILER in a comment or a string is not an arm.
$armPattern = '(?m)^\s*#(if|elif)\b[^\r\n]*\bFABLE_COMPILER\b'

function Test-HasConditionalArm {
    param([string] $projectDir)
    $sources = Get-ChildItem -Path $projectDir -Recurse -Filter *.fs -File -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }
    foreach ($source in $sources) {
        if ([IO.File]::ReadAllText($source.FullName) -match $armPattern) { return $true }
    }
    return $false
}

$srcRoot = if ($SrcRoot) { (Resolve-Path $SrcRoot).Path } else { Join-Path $repoRoot 'src' }
$projects = [ordered]@{}

foreach ($file in (Get-ChildItem -Path $srcRoot -Recurse -Filter *.fsproj -File | Sort-Object FullName)) {
    $doc = Read-ProjectXml $file.FullName
    $dir = $file.Directory.FullName

    $exemptionNode = $doc.SelectSingleNode('//PropertyGroup/FablePortabilityExemption')
    $packableNode = $doc.SelectSingleNode('//PropertyGroup/IsPackable')

    $references = @(
        foreach ($node in $doc.SelectNodes('//ProjectReference[@Include]')) {
            [IO.Path]::GetFullPath((Join-Path $dir ($node.GetAttribute('Include') -replace '\\', [IO.Path]::DirectorySeparatorChar)))
        }
    )

    $projects[$file.FullName] = [pscustomobject]@{
        Path       = $file.FullName
        Relative   = ConvertTo-RepoRelative $file.FullName
        Name       = [IO.Path]::GetFileNameWithoutExtension($file.Name)
        Ships      = Test-ShipsFableSources $doc
        Packable   = -not ($packableNode -and $packableNode.InnerText.Trim() -eq 'false')
        Exemption  = if ($exemptionNode) { ($exemptionNode.InnerText.Trim() -replace '\s+', ' ') } else { '' }
        HasArm     = Test-HasConditionalArm $dir
        References = $references
    }
}

$shipping = @($projects.Values | Where-Object Ships)
$exempt = @($shipping | Where-Object { $_.Exemption })
$gated = @($shipping | Where-Object { -not $_.Exemption })
$gatedPaths = [System.Collections.Generic.HashSet[string]]::new(
    [string[]] @($gated | ForEach-Object Path), [StringComparer]::OrdinalIgnoreCase)

# Rule (a) — the roots: no OTHER gated project references them.
$referenced = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($project in $gated) {
    foreach ($reference in $project.References) {
        if ($gatedPaths.Contains($reference)) { [void] $referenced.Add($reference) }
    }
}

# Rule (a) ∪ rule (b).
$entries = @($gated | Where-Object { (-not $referenced.Contains($_.Path)) -or $_.HasArm } | Sort-Object Relative)

function Get-EntryReason {
    param($project)
    $reasons = @()
    if (-not $referenced.Contains($project.Path)) { $reasons += 'graph root' }
    if ($project.HasArm) { $reasons += 'conditional arm' }
    return ($reasons -join ' + ')
}

# What the entries actually cover, over ProjectReference within the gated set.
$covered = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$pending = New-Object System.Collections.Generic.Queue[string]
foreach ($entry in $entries) { $pending.Enqueue($entry.Path) }
while ($pending.Count -gt 0) {
    $path = $pending.Dequeue()
    if (-not $covered.Add($path)) { continue }
    foreach ($reference in $projects[$path].References) {
        if ($gatedPaths.Contains($reference)) { $pending.Enqueue($reference) }
    }
}

$uncovered = @($gated | Where-Object { -not $covered.Contains($_.Path) })
$orphanArms = @($projects.Values | Where-Object { $_.HasArm -and $_.Packable -and (-not $_.Ships) })

# ── The content address (Phase 1619) ────────────────────────────────────────
#
# See "THE CONTENT-ADDRESSED SKIP" in the header for what the address covers and why. Everything in
# this section is READ-ONLY over the tree; the only thing it writes is one small JSON record per
# compile, under the system temp root.

# WHAT the address covers, versioned. Bump this whenever that set changes and every recorded green
# misses on the next run — which is the correct direction: a record minted under an older, narrower
# notion of "the inputs" is precisely the stale green this mechanism exists to make impossible.
$addressSchema = 'fable-address/1'

# The lane arrives through the environment `run.ps1` already sets for the test stage, so the stage
# needs no parameter of its own and cannot be handed a lane the rest of the gate did not run under.
$lane = if ($env:FUARAN_TEST_LANE) { $env:FUARAN_TEST_LANE.Trim().ToLowerInvariant() } else { 'full' }

# ONLY the two narrow lanes may consult a record. `full`, an unset variable and a lane name this
# script has never heard of all compile. That the unknown case resolves to "compile" rather than to
# "skip" is the whole safety posture in one line.
$laneMaySkip = $lane -in @('pure', 'fast')

# Keyed by the resolved source root: a second worktree of this repo, and the scratch tree
# `fable-check.tests.ps1` points `-SrcRoot` at, each keep their own records rather than answering
# for one another.
$addressRoot = $null

function Get-TextSha256 {
    param([string] $text)
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        return ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($text))) -replace '-', '').ToLowerInvariant()
    }
    finally { $sha.Dispose() }
}

function Get-TreeScratchRoot {
    <#
      A scratch output root for THIS tree.

      The scratch roots live outside the repo on purpose (see the portability root's own note for
      the MAX_PATH reasoning), and that is exactly what makes them shared: every worktree of this
      repo resolves the same fixed path under %TEMP%. Both stages that use one WIPE it at start to
      guarantee a clean compile, so two gates running at once delete each other's output mid-run.

      Phase 1605 hit it: 31 path exceptions and 1,867 cascading F# errors naming `Fuaran.Core.*`,
      which reads as a real portability break and is not one. Phase 1619's fold hit the same thing
      from the other side, its verify arm colliding with a sibling worker's gate.

      Keying the leaf on this script's own location gives one root per worktree — the same trick
      `Get-RecordPath` already plays, but keyed on the TREE rather than on `-SrcRoot`: the address
      records are a cache that two trees over identical sources SHOULD share, while scratch output
      is per-invocation and must not be. Twelve hex characters keeps the path well short of the
      MAX_PATH headroom the out-of-tree placement buys.

      Not per-PROCESS: two concurrent gates in one worktree would still collide, and that is
      deliberate. A stable per-tree path is what makes a failed compile's output still there to
      read afterwards, which is most of why these roots are outside the repo in the first place.

      `-Of` keys it on another directory: the core, pack and watch scripts key their own roots on where
      THEY stand, and the pool names those roots as what their jobs write.
    #>
    param([Parameter(Mandatory)] [string] $Name, [string] $Of = $PSScriptRoot)

    return Join-Path ([IO.Path]::GetTempPath()) "$Name-$((Get-TextSha256 $Of.ToLowerInvariant()).Substring(0, 12))"
}

$fileHashCache = @{}
$governingCache = @{}
$toolVersionCache = @{}
$projectXmlCache = @{}
$projectInputCache = @{}

function Clear-AddressCaches {
    # The caches assume the tree does not move under them, which is true of a gate run and false of
    # the proof below, which perturbs files on purpose.
    $script:fileHashCache = @{}
    $script:governingCache = @{}
    $script:toolVersionCache = @{}
    $script:projectXmlCache = @{}
    $script:projectInputCache = @{}
}

function Get-CachedFileSha256 {
    param([string] $path)
    if ($fileHashCache.ContainsKey($path)) { return $fileHashCache[$path] }
    $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    $fileHashCache[$path] = $hash
    return $hash
}

# The MSBuild files that govern a project without living beside it. `Nullable` and `LangVersion` are
# set in this repo's root `Directory.Build.props`, not in any fsproj, so an address blind to them
# would be blind to the two properties the portability stage exists to vary.
$governingFileNames = @('Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props', 'nuget.config', 'global.json')

function Get-NearestFile {
    # The first file of that name at or above $startDir — MSBuild's own resolution order for the
    # names above, and the same walk `dotnet` performs for a tool manifest.
    param([string] $startDir, [string] $name)
    $dir = $startDir
    while ($dir) {
        $candidate = Join-Path $dir $name
        if (Test-Path -LiteralPath $candidate -PathType Leaf) { return (Resolve-Path -LiteralPath $candidate).Path }
        $parent = Split-Path -Parent $dir
        if (-not $parent -or $parent -eq $dir) { return $null }
        $dir = $parent
    }
    return $null
}

function Get-GoverningFiles {
    param([string] $projectDir)
    if ($governingCache.ContainsKey($projectDir)) { return $governingCache[$projectDir] }
    $found = @(foreach ($name in $governingFileNames) {
            $path = Get-NearestFile $projectDir $name
            if ($path) { $path }
        })
    $governingCache[$projectDir] = $found
    return $found
}

function Get-FableToolVersion {
    # Resolved from the entry's own directory upward, so the proof's scratch tree can carry its own
    # manifest and a bump there is a real bump rather than a simulated one. `$null` on anything
    # unreadable, which propagates to "no address" and therefore to "compile".
    param([string] $startDir)
    if ($toolVersionCache.ContainsKey($startDir)) { return $toolVersionCache[$startDir] }
    $version = $null
    $manifest = Get-NearestFile $startDir (Join-Path '.config' 'dotnet-tools.json')
    if ($manifest) {
        try {
            $parsed = (Get-Content -Raw -LiteralPath $manifest | ConvertFrom-Json).tools.fable.version
            if (-not [string]::IsNullOrWhiteSpace($parsed)) { $version = [string] $parsed }
        }
        catch { $version = $null }
    }
    $toolVersionCache[$startDir] = $version
    return $version
}

function Get-CachedProjectXml {
    param([string] $path)
    if ($projectXmlCache.ContainsKey($path)) { return $projectXmlCache[$path] }
    $doc = $null
    try { $doc = Read-ProjectXml $path } catch { $doc = $null }
    $projectXmlCache[$path] = $doc
    return $doc
}

function Get-ProjectInputs {
    <#
      One project's contribution to an address: the files whose bytes can change what Fable emits,
      and the projects it references. `Ok = $false` means something could not be resolved — a
      missing project, an unreadable fsproj, a `<Compile Include>` naming a file that is not there —
      and every such case ends as "no address", so the compile happens.

      The `.fs` set is taken by walking the project's directory rather than by reading `<Compile>`,
      which is deliberately a SUPERSET: a file the project does not compile can only cause a
      spurious MISS, never a false hit. Linked `<Compile>` items pointing outside the directory are
      added on top, because for those the walk is a subset and the error would run the other way.
    #>
    param([string] $projectPath)

    if ($projectInputCache.ContainsKey($projectPath)) { return $projectInputCache[$projectPath] }

    $result = [pscustomobject]@{ Ok = $false; Files = @(); References = @() }

    if (Test-Path -LiteralPath $projectPath -PathType Leaf) {
        $doc = Get-CachedProjectXml $projectPath
        if ($doc) {
            $dir = (Resolve-Path -LiteralPath (Split-Path -Parent $projectPath)).Path
            $files = New-Object System.Collections.Generic.List[string]
            $files.Add((Resolve-Path -LiteralPath $projectPath).Path)

            foreach ($governing in (Get-GoverningFiles $dir)) { $files.Add($governing) }

            foreach ($source in (Get-ChildItem -LiteralPath $dir -Recurse -File -ErrorAction SilentlyContinue |
                    Where-Object { ($_.Extension -eq '.fs' -or $_.Extension -eq '.fsi') -and $_.FullName -notmatch '[\\/](bin|obj)[\\/]' })) {
                $files.Add($source.FullName)
            }

            $ok = $true
            $references = New-Object System.Collections.Generic.List[string]

            foreach ($node in $doc.SelectNodes('//ProjectReference[@Include]')) {
                $reference = [IO.Path]::GetFullPath((Join-Path $dir ($node.GetAttribute('Include') -replace '\\', [IO.Path]::DirectorySeparatorChar)))
                if (-not (Test-Path -LiteralPath $reference -PathType Leaf)) { $ok = $false; break }
                $references.Add($reference)
            }

            if ($ok) {
                foreach ($node in $doc.SelectNodes('//Compile[@Include]')) {
                    foreach ($pattern in ($node.GetAttribute('Include') -split ';')) {
                        $trimmed = $pattern.Trim()
                        if (-not $trimmed) { continue }
                        $full = [IO.Path]::GetFullPath((Join-Path $dir ($trimmed -replace '\\', [IO.Path]::DirectorySeparatorChar)))
                        # Inside the project directory the walk above already has it.
                        if ($full.StartsWith($dir + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { continue }
                        if ($trimmed -match '[*?]') {
                            foreach ($match in (Get-ChildItem -Path $full -File -ErrorAction SilentlyContinue)) { $files.Add($match.FullName) }
                        }
                        elseif (Test-Path -LiteralPath $full -PathType Leaf) { $files.Add((Resolve-Path -LiteralPath $full).Path) }
                        else { $ok = $false; break }
                    }
                    if (-not $ok) { break }
                }
            }

            if ($ok) {
                $result = [pscustomobject]@{ Ok = $true; Files = @($files); References = @($references) }
            }
        }
    }

    $projectInputCache[$projectPath] = $result
    return $result
}

# Under Fable the ENTRY project's properties govern the whole transpiled graph, so these four (five,
# counting the multi-targeting spelling) are read from the entry itself and named in the address.
#
# BE CLEAR ABOUT WHAT THIS ADDS, because it is easy to overstate: for a property declared in a file
# the address already hashes — the entry's own fsproj, or a `Directory.Build.props` above it — this
# component is REDUNDANT, and measurably so: emptying this list leaves the proof's Nullable
# assertion passing, carried entirely by the fsproj's content hash. It is kept because redundancy
# runs in the safe direction and because naming these four makes the manifest say what the address
# is FOR, not because it widens what the address can see. Nothing here reads an environment-set or
# command-line-set property, and a compile whose properties arrive that way is outside what any of
# this can address.
$fableRelevantProperties = @('Nullable', 'LangVersion', 'DefineConstants', 'TargetFramework', 'TargetFrameworks')

function Get-CompileAddress {
    <#
      The content address of one compile, or `$null` when any input could not be resolved. `$null`
      never means "unchanged"; it means "compile", and every caller reads it that way.
    #>
    param([string] $entryPath, [string] $semantics)

    if (-not (Test-Path -LiteralPath $entryPath -PathType Leaf)) { return $null }

    $entryPath = (Resolve-Path -LiteralPath $entryPath).Path
    $entryDir = Split-Path -Parent $entryPath

    $toolVersion = Get-FableToolVersion $entryDir
    if (-not $toolVersion) { return $null }

    $entryDoc = Get-CachedProjectXml $entryPath
    if (-not $entryDoc) { return $null }

    # The transitive closure over ProjectReference — the graph Fable reads, which is wider than the
    # gated set the derivation above selects over.
    $seen = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $pending = New-Object System.Collections.Generic.Queue[string]
    $pending.Enqueue($entryPath)
    $files = New-Object System.Collections.Generic.List[string]

    while ($pending.Count -gt 0) {
        $path = $pending.Dequeue()
        if (-not $seen.Add($path)) { continue }
        $inputs = Get-ProjectInputs $path
        if (-not $inputs.Ok) { return $null }
        foreach ($file in $inputs.Files) { $files.Add($file) }
        foreach ($reference in $inputs.References) { $pending.Enqueue($reference) }
    }

    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add("schema $addressSchema")
    $lines.Add("entry $(ConvertTo-RepoRelative $entryPath)")
    $lines.Add("semantics $semantics")
    $lines.Add("tool fable=$toolVersion")

    foreach ($name in $fableRelevantProperties) {
        $values = @(foreach ($node in $entryDoc.SelectNodes("//PropertyGroup/$name")) { $node.InnerText.Trim() })
        $lines.Add("prop $name=$($values -join '|')")
    }

    $unique = @($files | Sort-Object -Unique)
    foreach ($file in ($unique | Sort-Object { ConvertTo-RepoRelative $_ })) {
        $lines.Add("file $(Get-CachedFileSha256 $file) $(ConvertTo-RepoRelative $file)")
    }

    return Get-TextSha256 ($lines -join "`n")
}

# ── The record ──────────────────────────────────────────────────────────────

function Get-RecordPath {
    param([string] $subject)
    if (-not $addressRoot) {
        $key = (Get-TextSha256 $srcRoot.ToLowerInvariant()).Substring(0, 16)
        $script:addressRoot = Join-Path ([IO.Path]::GetTempPath()) (Join-Path 'fuaran-fable-addresses' $key)
    }
    return Join-Path $addressRoot ((($subject -replace '[^A-Za-z0-9._-]', '_')) + '.json')
}

function Test-RecordedGreen {
    <#
      True only on a positive match of every field: the schema this binary writes, the address, and
      the exact compile the record stands for. An absent, unreadable or stale-schema record is a
      miss, never an error.
    #>
    param([string] $subject, [string] $address, [string] $semantics)
    if (-not $address) { return $null }
    $path = Get-RecordPath $subject
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $null }
    try { $record = Get-Content -Raw -LiteralPath $path | ConvertFrom-Json } catch { return $null }
    if ($record.schema -ne $addressSchema) { return $null }
    if ($record.address -cne $address) { return $null }
    if ($record.semantics -cne $semantics) { return $null }
    return $record
}

function Write-RecordedGreen {
    param([string] $subject, [string] $address, [string] $semantics)
    if (-not $address) { return }
    $path = Get-RecordPath $subject
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $path) | Out-Null
    ([pscustomobject]@{
            schema      = $addressSchema
            subject     = $subject
            address     = $address
            semantics   = $semantics
            lane        = $lane
            recordedUtc = [DateTime]::UtcNow.ToString('o')
        } | ConvertTo-Json) | Set-Content -LiteralPath $path -Encoding utf8NoBOM
}

function Clear-RecordedGreen {
    # A red compile deletes the record outright rather than merely failing to write one, so a tree
    # later restored to a state that once passed still recompiles. Strictly more conservative than
    # soundness requires, and deliberately so.
    param([string] $subject)
    Remove-Item -LiteralPath (Get-RecordPath $subject) -Force -ErrorAction SilentlyContinue
}

# The exact compile each subject's record stands for. A flag added to either line changes the
# semantics string, which misses every record written before it — which is the point of recording
# the command rather than assuming it.
$portabilitySemantics = 'dotnet fable <entry> -o <tmp> --noCache'
$lawsProject = Join-Path $PSScriptRoot 'FableLaws.fsproj'

$nodeVersionCache = $null

function Get-NodeVersionTag {
    # The laws record stands for a byte-comparison one side of which is produced by `node`, so the
    # runtime that produced it is an input to that green in a way it is not for a mere compile.
    # Probed lazily — nothing but the laws subject needs it.
    if ($null -ne $script:nodeVersionCache) { return $script:nodeVersionCache }
    $version = 'absent'
    if (Get-Command node -CommandType Application -ErrorAction SilentlyContinue) {
        try { $version = (@(& node --version) | Select-Object -First 1).Trim() } catch { $version = 'unreadable' }
    }
    $script:nodeVersionCache = $version
    return $version
}

function Get-LawsSemantics {
    "dotnet run --no-build -c Release + dotnet fable -o output --noCache --noRestore + node $(Get-NodeVersionTag), byte-compared"
}

function Get-AddressSubjects {
    # Every compile THIS invocation can perform, in the order it performs them — so `-Addresses`
    # under `-SkipLaws` reports the run that would actually happen rather than a hypothetical one.
    $subjects = @(if (-not $SkipPortability) {
            foreach ($entry in $entries) {
                [pscustomobject]@{ Subject = $entry.Name; Label = $entry.Relative; Entry = $entry.Path; Semantics = $portabilitySemantics }
            }
        })
    if ((-not $SkipLaws) -and (Test-Path -LiteralPath $lawsProject)) {
        $subjects += [pscustomobject]@{ Subject = 'FableLaws'; Label = (ConvertTo-RepoRelative $lawsProject); Entry = $lawsProject; Semantics = (Get-LawsSemantics) }
    }
    return $subjects
}

if ($Addresses) {
    Write-Host "Fable content addresses — lane '$lane' ($(if ($laneMaySkip) { 'may skip a matching record' } else { 'always compiles' }))"
    # Named rather than merely used: the records are outside the repo and keyed by a hash, so
    # without this line the one place a reader would look to clear or inspect them is unguessable.
    Write-Host "records $(Split-Path -Parent (Get-RecordPath 'any'))"
    Write-Host ""
    foreach ($subject in (Get-AddressSubjects)) {
        $address = Get-CompileAddress $subject.Entry $subject.Semantics
        $recorded = Test-RecordedGreen $subject.Subject $address $subject.Semantics
        $state = if (-not $address) { 'NO ADDRESS — will compile' } elseif ($recorded) { "recorded green (lane $($recorded.lane), $($recorded.recordedUtc))" } else { 'no recorded green' }
        Write-Host ("  {0,-58} {1}" -f $subject.Label, ($address ?? '-'))
        Write-Host ("  {0,-58} {1}" -f '', $state) -ForegroundColor DarkGray
    }
    exit 0
}

if ($List) {
    Write-Host "Fable portability set — derived from $($shipping.Count) package(s) shipping fable\ sources"
    Write-Host ""
    Write-Host "  entries ($($entries.Count)) — Fable-compiled directly, under their own properties:"
    foreach ($entry in $entries) {
        Write-Host ("    {0,-58} ({1})" -f $entry.Relative, (Get-EntryReason $entry))
    }
    Write-Host ""
    Write-Host "  covered: $($covered.Count) of $($gated.Count) gated — entered directly or reached by ProjectReference."
    foreach ($project in $uncovered) {
        Write-Host "    UNCOVERED $($project.Relative)" -ForegroundColor Red
    }
    if ($exempt.Count -gt 0) {
        Write-Host ""
        Write-Host "  exempt ($($exempt.Count)) — declared in the project's own fsproj:"
        foreach ($project in $exempt) {
            Write-Host "    $($project.Relative)" -ForegroundColor Yellow
            Write-Host "      $($project.Exemption)" -ForegroundColor DarkGray
        }
    }
    foreach ($project in $orphanArms) {
        Write-Host "    ORPHAN ARM $($project.Relative) — conditional arm, no fable\ sources" -ForegroundColor Red
    }
    exit 0
}

# ── The go-red proof for the address function (Phase 1619) ──────────────────

function Invoke-AddressingProof {
    <#
      Proves the address MOVES when the things it claims to cover move. It builds a scratch tree of
      plain files, perturbs REAL INPUTS on disk, and re-derives through the same `Get-CompileAddress`
      the stage uses — never by editing the manifest the hash is taken over, which would prove only
      that SHA-256 is sensitive to its input.

      Nothing is compiled, so it costs milliseconds and can therefore run on every invocation that
      could skip a compile — which is exactly when a broken address function would serve a stale
      green. Returns the failures it found; an empty list means every assertion held.
    #>
    param([switch] $Quiet)

    $proofRoot = Get-TreeScratchRoot 'fuaran-fable-address-proof'
    $found = New-Object System.Collections.Generic.List[string]

    function New-ProofProject {
        param([string] $root, [string] $name, [string[]] $references = @(), [string] $nullable = 'enable')
        $dir = Join-Path $root $name
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        $referenceItems = ($references | ForEach-Object { "    <ProjectReference Include=`"..\$_\$_.fsproj`" />" }) -join "`n"
        @"
<?xml version="1.0" encoding="utf-8"?>
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>$nullable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Library.fs" />
  </ItemGroup>
  <ItemGroup>
$referenceItems
  </ItemGroup>
</Project>
"@ | Set-Content -LiteralPath (Join-Path $dir "$name.fsproj") -Encoding utf8NoBOM
        "module Proof.$name`n`nlet describe () = `"$name`"`n" | Set-Content -LiteralPath (Join-Path $dir 'Library.fs') -Encoding utf8NoBOM
    }

    function Get-ProofAddress {
        param([string] $root, [string] $name)
        # The caches assume a tree that does not move; this one moves on purpose.
        Clear-AddressCaches
        return Get-CompileAddress (Join-Path (Join-Path $root $name) "$name.fsproj") 'proof'
    }

    function Assert-Proof {
        param([string] $what, [bool] $held)
        if ($held) { if (-not $Quiet) { Write-Host "    ok   $what" -ForegroundColor DarkGray } }
        else { $found.Add("addressing proof: $what") }
    }

    Remove-Item -Recurse -Force $proofRoot -ErrorAction SilentlyContinue
    try {
        New-Item -ItemType Directory -Force -Path (Join-Path $proofRoot '.config') | Out-Null
        '<Project><PropertyGroup><LangVersion>latest</LangVersion></PropertyGroup></Project>' |
            Set-Content -LiteralPath (Join-Path $proofRoot 'Directory.Build.props') -Encoding utf8NoBOM
        $manifestPath = Join-Path (Join-Path $proofRoot '.config') 'dotnet-tools.json'
        '{"version":1,"isRoot":true,"tools":{"fable":{"version":"1.0.0","commands":["fable"]}}}' |
            Set-Content -LiteralPath $manifestPath -Encoding utf8NoBOM

        New-ProofProject -root $proofRoot -name 'Leaf'
        New-ProofProject -root $proofRoot -name 'Root' -references @('Leaf')

        $rootBefore = Get-ProofAddress $proofRoot 'Root'
        $leafBefore = Get-ProofAddress $proofRoot 'Leaf'

        Assert-Proof 'an address is derived at all' ([bool] $rootBefore)

        # Determinism first: an address that moved on its own would make every skip a miss, which
        # LOOKS like a working gate and is a silently broken cache.
        Assert-Proof 'the same tree yields the same address twice' ((Get-ProofAddress $proofRoot 'Root') -ceq $rootBefore)

        # (a) one byte in a TRANSITIVELY-REFERENCED source — the file the entry never names.
        Add-Content -LiteralPath (Join-Path (Join-Path $proofRoot 'Leaf') 'Library.fs') -Value '// one byte' -Encoding utf8NoBOM
        $rootAfterLeaf = Get-ProofAddress $proofRoot 'Root'
        Assert-Proof 'a one-byte edit to a transitively-referenced .fs changes the address' ($rootAfterLeaf -cne $rootBefore)

        # (b) the Fable tool version — every address, not merely the one that happened to be checked.
        '{"version":1,"isRoot":true,"tools":{"fable":{"version":"2.0.0","commands":["fable"]}}}' |
            Set-Content -LiteralPath $manifestPath -Encoding utf8NoBOM
        $rootAfterTool = Get-ProofAddress $proofRoot 'Root'
        $leafAfterTool = Get-ProofAddress $proofRoot 'Leaf'
        Assert-Proof 'a Fable tool-version bump changes the entry address' ($rootAfterTool -cne $rootAfterLeaf)
        Assert-Proof 'a Fable tool-version bump changes EVERY address' ($leafAfterTool -cne $leafBefore)

        # The entry's own Fable-relevant properties — under Fable these govern the whole graph.
        (Get-Content -Raw -LiteralPath (Join-Path (Join-Path $proofRoot 'Root') 'Root.fsproj')) -replace '<Nullable>enable</Nullable>', '<Nullable>disable</Nullable>' |
            Set-Content -LiteralPath (Join-Path (Join-Path $proofRoot 'Root') 'Root.fsproj') -Encoding utf8NoBOM
        Assert-Proof "a change to the entry's Nullable setting changes the address" ((Get-ProofAddress $proofRoot 'Root') -cne $rootAfterTool)

        # An unresolvable graph must yield NO address — the safety direction, asserted rather than
        # assumed, because it is the branch that decides whether an unknown tree skips or compiles.
        Remove-Item -Recurse -Force (Join-Path $proofRoot 'Leaf')
        Assert-Proof 'a missing referenced project yields no address (so the compile happens)' (-not (Get-ProofAddress $proofRoot 'Root'))
    }
    finally {
        Remove-Item -Recurse -Force $proofRoot -ErrorAction SilentlyContinue
        Clear-AddressCaches
    }

    return $found
}

if ($ProveLegDiagnostics) {
    Write-Host ''
    Write-Host '── Fable: leg diagnostics go-red proof ───────────────────' -ForegroundColor Cyan
    $legProofFailures = Invoke-LegDiagnosticsProof
    Write-Host ''
    if ($legProofFailures.Count -gt 0) {
        Write-Host "==== leg diagnostics go-red proof: FAILED ($($legProofFailures.Count))" -ForegroundColor Red
        foreach ($f in $legProofFailures) { Write-Host "     $f" -ForegroundColor Red }
        exit 1
    }
    Write-Host '==== leg diagnostics go-red proof: green' -ForegroundColor Green
    exit 0
}

if ($ProveAddressing) {
    Write-Host ''
    Write-Host '── Fable: address go-red proof ───────────────────────────' -ForegroundColor Cyan
    $proofFailures = Invoke-AddressingProof
    Write-Host ''
    if ($proofFailures.Count -gt 0) {
        Write-Host "==== address go-red proof: FAILED ($($proofFailures.Count))" -ForegroundColor Red
        foreach ($f in $proofFailures) { Write-Host "     $f" -ForegroundColor Red }
        exit 1
    }
    Write-Host '==== address go-red proof: green' -ForegroundColor Green
    exit 0
}

# The proof runs automatically whenever a skip is possible — a broken address function is only
# dangerous on the lane that consults one, and this is the last moment before it does.
if ($laneMaySkip) {
    Write-Stage "address go-red proof (lane '$lane' may skip a matching compile)"
    $proofFailures = Invoke-AddressingProof -Quiet
    if ($proofFailures.Count -gt 0) {
        # Skipping is withdrawn, not merely reported: an address function that cannot be shown to
        # move is one no compile may be skipped on.
        $laneMaySkip = $false
        foreach ($f in $proofFailures) { $failures.Add($f) }
        Write-Host '  FAILED — every compile will run; see the failures below.' -ForegroundColor Red
    }
    else {
        Write-Host '  green — the address moves with the sources, the tool version and the entry properties.' -ForegroundColor DarkGray
    }
}

# ── The pool: every leg runs as a job (Phases 1620, 3258) ───────────────────
#
# A leg's section below only DECIDES. It works out whether the leg runs, queues what it runs with
# `Add-Job`, and says with `Add-Report` how the outcome is read. Section 2f then runs the jobs, several
# at a time, and the reports, one after another in the order the sections stand in.

$nodePresent = [bool] (Get-Command node -CommandType Application -ErrorAction SilentlyContinue)
# The derivation's self-test redirects `-SrcRoot`, and only the portability entries and the laws follow it.
# Read off `$PSBoundParameters`, never off `$SrcRoot`: PowerShell variables are case-insensitive, so the
# `$srcRoot = ...` default above has already filled it.
$redirected = $PSBoundParameters.ContainsKey('SrcRoot')

$jobs = New-Object System.Collections.Generic.List[object]
$reports = New-Object System.Collections.Generic.List[object]
# What each step that ran left behind, by its leg's name: `Invoke-Leg`'s object.
$results = @{}

function Add-Job {
    <#
      Queues one job. It holds one slot of the pool and runs its `-Steps` in order, stopping at the
      first that fails, so a step that needs the one before it (a Node run over a compile) belongs in the
      same job. A step is `@{ Leg; Exe; Arguments }`, and `Leg` is the name a failure is reported under.

      `-Writes` names every directory the job writes. No two jobs may share one (`Get-SharedWrite`).
      `-Prepare` is a step that writes what other jobs read (a build under `src/`), and `-Restore` the
      project a job's compile cracks: both are run before the pool starts, one at a time.
      `-Entry` marks a portability compile, which gives way to the other legs when jobs overlap.
    #>
    param(
        [Parameter(Mandatory)] [hashtable[]] $Steps,
        [string[]] $Writes = @(),
        [hashtable] $Prepare,
        [string] $Restore,
        [switch] $Entry
    )
    $jobs.Add([pscustomobject]@{
            Steps = $Steps; Writes = $Writes; Prepare = $Prepare; Restore = $Restore; Entry = [bool] $Entry; NotStarted = ''
        })
}

function Add-Report {
    # `-Data` is what a report shared by several legs is told about this one.
    param([scriptblock] $Body, [object] $Data = $null)
    $reports.Add([pscustomobject]@{ Body = $Body; Data = $Data })
}

function Get-SharedWrite {
    <#
      Every pair of jobs that would write one directory, or a directory inside the other's, as a sentence
      each. Two jobs writing one place is the collision `Get-TreeScratchRoot` answers between gates, met
      inside one: it shows as path exceptions and F# errors in files nobody touched.
    #>
    param([object[]] $Jobs)
    $claims = @(foreach ($job in $Jobs) {
            foreach ($directory in $job.Writes) {
                [pscustomobject]@{ Job = $job; Path = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($directory)) + [IO.Path]::DirectorySeparatorChar }
            }
        })
    for ($i = 0; $i -lt $claims.Count; $i++) {
        for ($j = $i + 1; $j -lt $claims.Count; $j++) {
            $a, $b = $claims[$i], $claims[$j]
            if ([object]::ReferenceEquals($a.Job, $b.Job)) { continue }
            if ($a.Path.StartsWith($b.Path, [StringComparison]::OrdinalIgnoreCase) -or $b.Path.StartsWith($a.Path, [StringComparison]::OrdinalIgnoreCase)) {
                "'$($a.Job.Steps[0].Leg)' writes $($a.Path) and '$($b.Job.Steps[0].Leg)' writes $($b.Path)"
            }
        }
    }
}

function Invoke-Preparation {
    <#
      Runs one step before the pool starts, and reports it there and then. `Directory` is where it runs,
      `Row` its line in the timing table, `OnGreen` what to do when it succeeds. Returns whether it did.
    #>
    param([hashtable] $Step)
    if ($Step.Directory) { Push-Location $Step.Directory }
    try { $result = Invoke-Leg -Exe $Step.Exe -Arguments $Step.Arguments -Quiet }
    finally { if ($Step.Directory) { Pop-Location } }

    $green = $result.Exit -eq 0
    if ($Step.Row) {
        Add-Timing $Step.Row $(if ($green) { 'ran' } else { 'FAILED' }) $result.Seconds
        Write-Host ('  before the pool: {0} (exit {1}, {2:F1}s)' -f $Step.Leg, ($result.Exit ?? 'none'), $result.Seconds)
    }
    if (-not $green) {
        $failures.Add((Write-LegFailure -Leg $Step.Leg -Command $result.Command -Exit $result.Exit -Seconds $result.Seconds -Output $result.Output))
    }
    elseif ($Step.OnGreen) { & $Step.OnGreen }
    return $green
}

function Invoke-Pool {
    <#
      Runs `-Jobs`, at most `-Degree` at a time, and returns what each step left, by its leg's name.
      One line is printed as each step finishes; its output is kept for the leg's report, because a
      dozen interleaved live streams cannot be read.

      A parallel runspace holds none of this script's functions, so it is given the text of the one it
      needs: a step in the pool is run, timed and read by the same `Invoke-Leg` as a step outside it. A
      runspace that dies takes its own result with it and no other's, and `Get-LegResult` names the leg.
    #>
    param([Parameter(Mandatory)] [object[]] $Jobs, [Parameter(Mandatory)] [int] $Degree)

    # A mistake in this script and not in the tree, so it stops the stage before anything is written.
    $sharedWrites = @(Get-SharedWrite $Jobs)
    if ($sharedWrites.Count -gt 0) { throw "two jobs would write one directory: $($sharedWrites -join '; ')" }

    # A runspace that throws reports it here as an error, and `Stop` would end the pool for the others.
    $ErrorActionPreference = 'Continue'
    $collected = @{}
    $total = @($Jobs | ForEach-Object { $_.Steps }).Count
    $runner = ${function:Invoke-Leg}.ToString()
    try {
        $Jobs | ForEach-Object -ThrottleLimit $Degree -Parallel {
            # A runspace starts in a location of its own. Fable prints paths relative to this one.
            Set-Location $using:scriptRoot
            ${function:Invoke-Leg} = $using:runner
            foreach ($step in $_.Steps) {
                $result = Invoke-Leg -Exe $step.Exe -Arguments $step.Arguments -Quiet
                $result | Add-Member -NotePropertyName Leg -NotePropertyValue $step.Leg -PassThru
                if ($result.Exit -ne 0) { break }
            }
        } | ForEach-Object {
            $collected[$_.Leg] = $_
            Write-Host ('  [{0}/{1}] finished {2} (exit {3}, {4:F1}s)' -f $collected.Count, $total, $_.Leg, ($_.Exit ?? 'none'), $_.Seconds)
        }
    }
    catch {
        # Recorded rather than rethrown, so the reports still name every leg that has no result.
        $failures.Add("the pool raised: $($_.Exception.Message)")
    }
    return $collected
}

function Get-LegResult {
    # A queued leg with no result did not complete, and nothing proves it succeeded. It is given one that
    # reads as the failure it is, never left out.
    param([string] $Leg)
    if ($results.ContainsKey($Leg)) { return $results[$Leg] }
    $job = $jobs | Where-Object { $_.Steps.Leg -contains $Leg } | Select-Object -First 1
    $step = $job.Steps | Where-Object { $_.Leg -eq $Leg }
    return [pscustomobject]@{
        Exit    = $null
        Seconds = 0
        Output  = @()
        Command = (@($step.Exe) + $step.Arguments) -join ' '
        Note    = if ($job.NotStarted) { $job.NotStarted } else { 'the concurrent job returned no result, so it did not complete (its runspace died or was stopped)' }
    }
}

function Receive-Leg {
    <#
      Reports one leg that was queued: its output, its row in the timing table, and its failure if it
      failed or left no result. `-Figures` reads Fable's own two figures into the row. Returns the result.
    #>
    param([string] $Leg, [string] $Row, [string] $State = 'compiled', [string] $Indent = '  ', [switch] $Figures, [switch] $Quiet)

    $result = Get-LegResult $Leg
    if (-not $Quiet) { foreach ($line in $result.Output) { Write-Host "$Indent$line" } }

    if ($result.Exit -ne 0) {
        $failures.Add((Write-LegFailure -Leg $Leg -Command $result.Command -Exit $result.Exit -Seconds $result.Seconds -Output $result.Output -Note $result.Note))
        $State = if ($result.Note) { 'NO RESULT' } else { 'FAILED' }
    }
    if ($Row) {
        $timing = if ($Figures) { Get-FableTiming $result.Output }
        Add-Timing $Row $State $result.Seconds $timing.ParsedMs $timing.EmittedMs
    }
    return $result
}

function Write-LegSkip {
    # A leg that does not run says so, by name, on every run.
    param([string] $Message, [ConsoleColor] $Colour = 'Yellow')
    Write-Host ''
    Write-Host "  $Message" -ForegroundColor $Colour
}

function Write-AddressSkip {
    # Names what a narrow lane skipped and prints the address it matched, rather than merely using it.
    param([string] $Label, [string] $Address, [object] $Recorded)
    Add-Timing $Label 'skipped' 0
    Write-Host "  SKIPPED BY ADDRESS $Label" -ForegroundColor Yellow
    Write-Host "    address $Address" -ForegroundColor DarkGray
    Write-Host "    recorded green in lane '$($Recorded.lane)' at $($Recorded.recordedUtc)" -ForegroundColor DarkGray
}

function Save-LegRecord {
    # Written on EVERY lane and consulted on the narrow ones only, so the full lane's greens are what the
    # next narrow run stands on. A red leg clears its record.
    param([string] $Subject, [string] $Address, [string] $Semantics, [bool] $Green)
    if ($Green) { Write-RecordedGreen $Subject $Address $Semantics } else { Clear-RecordedGreen $Subject }
}

# Outside the repo tree on purpose: Fable emits a deep `fable_modules/` graph, and a deep output
# path under an already-deep worktree hits MAX_PATH, where fsc fails without a readable error.
# Keyed per tree because being outside the repo is precisely what made every worktree share one
# directory — and this stage wipes its root at start. See `Get-TreeScratchRoot`.
$portabilityRoot = Get-TreeScratchRoot 'fuaran-fable-portability'

if (-not $SkipPortability) {
    Remove-Item -Recurse -Force $portabilityRoot -ErrorAction SilentlyContinue

    foreach ($project in $entries) {
        # The address is derived, and the skip decided, before anything runs: a leg's output directory
        # may stand inside a tree an address is taken over.
        $address = Get-CompileAddress $project.Path $portabilitySemantics

        # The full lane never reaches the second operand: `$laneMaySkip` is false there, so the
        # record is written below and never read, and the skip is unreachable rather than declined.
        $recorded = if ($laneMaySkip) { Test-RecordedGreen $project.Name $address $portabilitySemantics } else { $null }

        # Its OWN leaf under the per-tree root.
        $outDir = Join-Path $portabilityRoot $project.Name

        if (-not $recorded) {
            # --noCache is mandatory: a stale .fable cache can serve a compile that no longer reflects
            # the sources, which is the one answer this stage must never give. The address does not
            # soften that — it decides whether to INVOKE Fable at all, and it moves with every byte
            # Fable would read. It also costs almost all of the `parsed` figure in the timing table:
            # see "THE PROJECT CRACK, AND WHY `--noCache` STAYS" in the header before dropping it.
            Add-Job -Entry -Restore $project.Path -Writes $outDir -Steps @{
                Leg = "Fable portability compile $($project.Relative)"; Exe = 'dotnet'
                Arguments = @('fable', $project.Path, '-o', $outDir, '--noCache', '--noRestore')
            }
        }
        $project | Add-Member -NotePropertyMembers @{ Address = $address; Recorded = $recorded }
    }

    Add-Report {
        Write-Stage "portability — $($entries.Count) entries covering $($covered.Count) of $($gated.Count) gated projects (lane '$lane': $(if ($laneMaySkip) { 'an unchanged entry may be skipped by address' } else { 'every entry compiles' }))"

        # Printed because it is not guessable and it is where a confusing failure comes from: a wiped
        # or half-wiped output root surfaces as path exceptions and cascading F# errors that name
        # `Fuaran.Core.*` and read as a portability break. Seeing the root is most of the diagnosis.
        Write-Host "  output root: $portabilityRoot" -ForegroundColor DarkGray

        foreach ($project in $exempt) {
            Write-Host "  EXEMPT $($project.Relative) — $($project.Exemption)" -ForegroundColor Yellow
        }

        # A derivation that stops seeing part of the tree is the silent gap this stage exists to close,
        # so it fails rather than quietly compiling a smaller set.
        foreach ($project in $uncovered) {
            $failures.Add("$($project.Relative) ships fable\ sources, is not exempt, and no entry reaches it")
        }

        foreach ($project in $orphanArms) {
            $failures.Add("$($project.Relative) holds a #if FABLE_COMPILER arm but packs no fable\ sources — the arm is compiled by nothing")
        }

        # Reported in DERIVATION order, not completion order, so two runs of an unchanged tree print
        # the same thing.
        foreach ($project in $entries) {
            if ($project.Recorded) {
                Write-AddressSkip $project.Relative $project.Address $project.Recorded
                continue
            }
            Write-Host "  fable $($project.Relative)  [$(Get-EntryReason $project)]" -ForegroundColor DarkGray
            $compile = Receive-Leg "Fable portability compile $($project.Relative)" -Row $project.Relative -Indent '    ' -Figures
            Save-LegRecord $project.Name $project.Address $portabilitySemantics ($compile.Exit -eq 0)
        }

        $skipped = @($entries | Where-Object Recorded).Count
        if ($skipped -gt 0) {
            Write-Host "  $skipped of $($entries.Count) entries skipped by address (lane '$lane'); the full lane compiles all $($entries.Count)." -ForegroundColor Yellow
        }

        if (-not $KeepOutput) {
            Remove-Item -Recurse -Force $portabilityRoot -ErrorAction SilentlyContinue
        }
    }
}

# ── 2. The laws ─────────────────────────────────────────────────────────────

$lawsOut = Join-Path $PSScriptRoot 'output'
# EVERY prefix the harness emits, and the set is the byte comparison's SUBJECT rather than a
# display filter: a line the pattern does not name is dropped from BOTH captures, so the two
# pipelines can disagree about it line-for-line and still compare equal. Only `TOTAL` would then
# catch the divergence, and only if the violation COUNT moved with it. Phase 1531's two laws
# (SELECTIONFIELD, DATESENTINEL) and Phase 1674's (DAGCHECKPOINT) each landed a per-case line and
# none of them was added here, so all three were invisible to the comparison from the day they
# shipped -- the exact shape of silent-pass this stage exists to refuse.
#
# A NEW LAW ADDS ITS PREFIX HERE IN THE SAME CHANGE-SET AS ITS LINES. There is no derivation that
# would make that automatic without parsing the harness's source, and a pattern derived from the
# output would admit whatever either leg happened to print.
#
# The same gap recurred after that note: the escape law (`escape`, 144 lines), the operability law
# (`operability`, 42), `SANITIZE`, `FLOATLAYOUT` and the dag batch probe (`law`) all printed lines
# this pattern did not name, so 189 of the harness's 287 lines never reached the comparison. They
# are named below, and the pattern is matched CASE-SENSITIVELY (`-cmatch`) because the lowercase
# prefixes are as printed. What stops a NEXT law falling outside it is the unshaped-line guard after
# the Node run: the Node leg prints nothing but the harness's own lines, so any non-empty line there
# that this pattern does not name fails the stage, naming the line.
$lineShape = '^(MERGE|MERGELAW|MERGEFINDING|MERGEFAIL|ADEQUACY|KIT|KITFAIL|DEFLATE|DEFLATEFAIL|SELECTIONFIELD|DATESENTINEL|DAGCHECKPOINT|NUMBERFORMAT|BOARD-SNAPSHOT|ATTESTATION|FRAGMENTS|PAGE-LAYERS|BINDING-TYPE|NATIVE-DIFF|PROGRAM-DETAIL|THEME-NUMBER|STATE-TEXT|LABEL3D|FIELD-VALUE|CHART3D|GRID-TEXT-ORDER|escape|operability|SANITIZE|FLOATLAYOUT|law|TOTAL) '
# The ONLY lines the Node leg may print outside `$lineShape`: Node's own process warnings, which go
# to stderr (merged by `Invoke-Leg`) as `(node:<pid>) …` plus a `(Use `node --trace-warnings …`)`
# hint. They are the runtime's, not the harness's, and they vary with the Node version.
$nodeChatter = '^\(node:\d+\) |^\(Use `node --trace-'

if (-not $SkipLaws) {
    # The laws stage is one addressed subject rather than two: its record stands for the whole
    # green — both legs run, byte-identical, zero violations — so honouring it skips exactly the
    # work that produced it. Its semantics string carries the `node` version, because one side of
    # that comparison is produced by a runtime a compile-only subject never touches.
    $lawsSemantics = Get-LawsSemantics
    $lawsAddress = Get-CompileAddress $lawsProject $lawsSemantics
    $lawsRecorded = if ($laneMaySkip) { Test-RecordedGreen 'FableLaws' $lawsAddress $lawsSemantics } else { $null }
    $lawsLabel = ConvertTo-RepoRelative $lawsProject

    if ($nodePresent -and -not $lawsRecorded) {
        Remove-Item -Recurse -Force $lawsOut -ErrorAction SilentlyContinue

        # Two jobs, because the .NET run and the Fable compile need nothing of each other. The BUILD under
        # the .NET run writes `src/*/obj` and `src/*/bin`, which every crack reads, so it is done before
        # the pool and the run is `--no-build`.
        Add-Job -Prepare @{
            Leg = 'law harness .NET build'; Row = "$lawsLabel (.NET build)"; Exe = 'dotnet'
            Arguments = @('build', $lawsProject, '-c', 'Release', '--nologo')
        } -Steps @{
            Leg = 'law harness .NET run'; Exe = 'dotnet'
            Arguments = @('run', '--no-build', '--project', $lawsProject, '-c', 'Release')
        }
        Add-Job -Restore $lawsProject -Writes $lawsOut -Steps @{
            Leg = 'law harness Fable compile'; Exe = 'dotnet'
            Arguments = @('fable', $lawsProject, '-o', $lawsOut, '--noCache', '--noRestore')
        }, @{
            Leg = 'law harness Node run'; Exe = 'node'; Arguments = @((Join-Path $lawsOut 'Program.js'))
        }
    }

    Add-Report {
        Write-Stage 'laws — DagMerge.mergeDag + FoldConfluence.laneFoldLaws + Deflate.inflate + Formatting.formatNumber, .NET vs Node'

        if ($lawsRecorded) {
            Write-AddressSkip $lawsLabel $lawsAddress $lawsRecorded
            Write-Host "    (the full lane runs both legs and byte-compares them regardless)" -ForegroundColor DarkGray
            return
        }
        if (-not $nodePresent) {
            Add-Timing $lawsLabel 'no node' 0
            # A NAMED skip, never a silent one — the posture `test-suites.json`'s corpus gate takes.
            # The portability stage needs no Node, so the compile half of this gate is intact on a
            # machine that has never installed one.
            Write-Host 'SKIPPED — no `node` on PATH; the law harness needs a JS runtime.' -ForegroundColor Yellow
            Write-Host '         (The portability compiles above ran; only the behavioural half is skipped.)' -ForegroundColor Yellow
            return
        }

        $before = $failures.Count

        # The legs are timed separately because they answer different cost questions: the .NET run is an
        # execution, the Fable compile is one more `--noCache` parse of the same shape the portability
        # stage measures, and the Node run is a JS runtime's. A single laws number would hide which of
        # them grew.
        #
        # The .NET leg is filtered to the harness's own line shapes so that nothing `dotnet run` says
        # can enter the comparison; its failure account still carries every line.
        $dotnetLeg = Receive-Leg 'law harness .NET run' -Row "$lawsLabel (.NET run)" -State 'ran' -Quiet
        $dotnetOut = @($dotnetLeg.Output | Where-Object { $_ -cmatch $lineShape })

        $lawsFableLeg = Receive-Leg 'law harness Fable compile' -Row "$lawsLabel (Fable compile)" -Figures

        if ($lawsFableLeg.Exit -eq 0) {
            $nodeLeg = Receive-Leg 'law harness Node run' -Row "$lawsLabel (Node run)" -State 'ran' -Quiet
            $fableOut = @($nodeLeg.Output | Where-Object { $_ -cmatch $lineShape })

            # The unshaped-line guard. A harness line `$lineShape` does not name is dropped from
            # BOTH captures and so is compared by nobody; refusing it here is what keeps the
            # pattern total over what the laws print. Read off the Node leg because it carries no
            # chatter of a tool's (`dotnet run` may print some).
            $unshaped = @($nodeLeg.Output | Where-Object {
                    -not [string]::IsNullOrWhiteSpace($_) -and $_ -cnotmatch $lineShape -and $_ -notmatch $nodeChatter
                })
            if ($unshaped.Count -gt 0) {
                $failures.Add("$($unshaped.Count) law harness line(s) match no prefix in the line-shape pattern, so the byte comparison cannot see them; name their prefix in it")
                foreach ($line in $unshaped | Select-Object -First 10) {
                    Write-Host "    unshaped: $line" -ForegroundColor Red
                }
            }

            if ($dotnetOut.Count -eq 0) {
                $failures.Add('the law harness produced no output on .NET — it did not run to completion')
            }
            elseif ($fableOut.Count -ne $dotnetOut.Count) {
                # A count mismatch means one side did not run the laws at all. Reporting that as
                # "0 divergences" would be a vacuous green, so it is a failure in its own right.
                $failures.Add("the law harness emitted $($dotnetOut.Count) lines on .NET and $($fableOut.Count) under Node")
            }
            else {
                $diverged = @(0..($dotnetOut.Count - 1) | Where-Object { $dotnetOut[$_] -cne $fableOut[$_] })

                if ($diverged.Count -gt 0) {
                    $failures.Add("$($diverged.Count) of $($dotnetOut.Count) law lines diverge between the pipelines")
                    Write-Host '  (.NET is the canonical side)' -ForegroundColor Red
                    foreach ($i in $diverged | Select-Object -First 10) {
                        Write-Host "    .NET  $($dotnetOut[$i])" -ForegroundColor Red
                        Write-Host "    Fable $($fableOut[$i])" -ForegroundColor Red
                    }
                }
            }

            # Both the exit codes AND the summary line are asserted. Fable drops `main`'s return
            # value, so the Node exit status is set by hand in `Program.fs`; reading only that
            # would make the whole stage depend on one line of interop staying correct.
            foreach ($line in $dotnetOut) { Write-Host "  $line" }

            $total = $dotnetOut | Where-Object { $_ -match '^TOTAL ' } | Select-Object -Last 1

            if (-not $total) {
                $failures.Add('no TOTAL line — the law harness did not run to completion')
            }
            elseif ($total -notmatch 'violations=(\d+)') {
                $failures.Add("unreadable summary line: $total")
            }
            elseif ([int]$Matches[1] -ne 0) {
                $failures.Add("$([int]$Matches[1]) law violation(s) — $total")
            }
        }

        if (-not $KeepOutput) {
            Remove-Item -Recurse -Force $lawsOut -ErrorAction SilentlyContinue
        }

        # Only a run that actually PERFORMED the comparison may record it. A skipped-by-address run has
        # nothing new to say, and a Node-absent run ran half the stage — recording either would be a
        # green standing on work nobody did.
        Save-LegRecord 'FableLaws' $lawsAddress $lawsSemantics ($failures.Count -eq $before)
    }
}

# ── 2'. The client render suite (Phase 2550) ────────────────────────────────
#
# The client renderer's elements are Feliz's, which build only under Fable: on .NET a property is a
# tuple that is not an `IReactProperty`, so every path that emits an element throws at its first
# property and no .NET suite can assert anything about an element. The law harness above cannot
# either: it prints byte-identical output on both pipelines, so it mounts nothing. A claim about
# ELEMENTS or a MOUNTED DOM (Phase 2547's subtree memo, Phase 2069's one prop object per markup) is
# proved here: `tests/fable-render/` is compiled by Fable and run under Node with a DOM (jsdom) by its
# `drive.mjs`, which exits non-zero on any failed case and on a run of zero cases. Its README says why
# jsdom rather than a browser.
#
# Three legs, each a native command whose exit is read from `$LASTEXITCODE` by `Invoke-Leg`, never off
# a pipe: `npm ci` (only when `node_modules` is absent or older than the lock file, so a warm run
# installs nothing), the Fable compile into `tests/fable-render/output` (Node resolves `react` and
# `jsdom` from the compiled files' location, so the output sits beside `node_modules`), and the node
# run. `-SkipRender` skips it alone; `-SkipLaws` skips it with the law harness, because both are the
# behavioural half that runs under Node (CI's portability job passes `-SkipLaws` and keeps its scope).
# Not run under a redirected `-SrcRoot`, for 2b's reason. Addressed like every other subject: the
# project's transitive sources plus the driver, the lock file and the node version.
#
# `FUARAN_FABLE_RENDER_PLANT` (memo | prop | sink) is read by `fable-check.tests.ps1` alone: the leg
# passes it to `drive.mjs --plant`, which edits the compiled renderer to re-create one regression the
# suite exists to catch, so that script can show this leg goes red on it. A planted run consults no
# record and never writes one.

function Invoke-Npm {
    # Node 22.x ships an npm.ps1 shim that rebuilds args from the caller's command-line text via
    # Substring(InvocationName.Length). Called from inside another .ps1 as `& npm ci ...`, the
    # 3-char slice eats `& n` and npm sees `pm ci ...` — `Unknown command: "pm"`. Resolving npm.cmd
    # directly skips the shim.
    #
    # `Get-Command npm.cmd` returns EVERY npm.cmd on PATH — typically two (Program Files installer
    # shim + %APPDATA%\npm self-update shim). `$cmd.Source` would then be an array and `& $cmd.Source`
    # concatenates the paths into one bogus string. Pin to the first match — both shims behave alike.
    [CmdletBinding()]
    param([Parameter(ValueFromRemainingArguments = $true)] $Arguments)
    $cmd = Get-Command npm.cmd -CommandType Application -ErrorAction Stop | Select-Object -First 1
    & $cmd.Source @Arguments
}

function Invoke-NpmAnyOs {
    # Windows takes the canonical helper (the shim bug it dodges is Windows-only); elsewhere resolve the
    # npm APPLICATION on PATH explicitly — never a bare `& npm`. Pin to the first match, as above.
    param([Parameter(ValueFromRemainingArguments = $true)] $Arguments)
    if ($IsWindows) {
        Invoke-Npm @Arguments
    }
    else {
        $cmd = Get-Command npm -CommandType Application -ErrorAction Stop | Select-Object -First 1
        & $cmd.Source @Arguments
    }
}

$renderDir = Join-Path $repoRoot 'tests' 'fable-render'
$renderProject = Join-Path $renderDir 'FableRender.fsproj'
$renderOut = Join-Path $renderDir 'output'
$renderDrive = Join-Path $renderDir 'drive.mjs'
$renderLock = Join-Path $renderDir 'package-lock.json'
$renderStamp = Join-Path $renderDir 'node_modules' '.fuaran-lock.sha256'
$renderPlant = if ($env:FUARAN_FABLE_RENDER_PLANT) { $env:FUARAN_FABLE_RENDER_PLANT.Trim() } else { '' }

if ($SkipRender -or $SkipLaws) {
    Add-Report { Write-LegSkip "the client render suite: SKIPPED by $(if ($SkipRender) { '-SkipRender' } else { '-SkipLaws' })" }
}
elseif ($redirected) {
    Add-Report { Write-LegSkip 'the client render suite: not run under a redirected -SrcRoot' DarkGray }
}
elseif (-not $nodePresent) {
    # A NAMED skip, as the law harness takes it: the portability half needs no Node and has run.
    Add-Report { Write-LegSkip 'the client render suite: SKIPPED - no `node` on PATH; the suite needs a JS runtime.' }
}
else {
    $renderLabel = ConvertTo-RepoRelative $renderProject
    $renderLockSha = Get-CachedFileSha256 $renderLock
    $renderSemantics = @(
        "dotnet fable -o output --noCache --noRestore + node drive.mjs $(Get-CachedFileSha256 $renderDrive)"
        "lock $renderLockSha"
        "node $(Get-NodeVersionTag)"
    ) -join ' + '
    $renderAddress = Get-CompileAddress $renderProject $renderSemantics
    $renderRecorded = if ($laneMaySkip -and (-not $renderPlant)) { Test-RecordedGreen 'FableRender' $renderAddress $renderSemantics } else { $null }

    if (-not $renderRecorded) {
        Remove-Item -Recurse -Force $renderOut -ErrorAction SilentlyContinue

        # The install. Keyed on the lock file's bytes through a stamp written after a green `npm ci`,
        # so an edited lock reinstalls and an unchanged one costs nothing.
        $renderStamped = if (Test-Path -LiteralPath $renderStamp -PathType Leaf) { (Get-Content -LiteralPath $renderStamp -Raw).Trim() } else { '' }
        $renderInstall = if ($renderStamped -ne $renderLockSha) {
            @{
                Leg = 'the client render suite npm ci'; Row = "$renderLabel (npm ci)"; Directory = $renderDir
                Exe = 'Invoke-NpmAnyOs'; Arguments = @('ci', '--no-fund', '--no-audit')
                OnGreen = { Set-Content -LiteralPath $renderStamp -Value $renderLockSha -NoNewline }
            }
        }

        Add-Job -Prepare $renderInstall -Restore $renderProject -Writes $renderOut -Steps @{
            Leg = 'the client render suite Fable compile'; Exe = 'dotnet'
            Arguments = @('fable', $renderProject, '-o', $renderOut, '--noCache', '--noRestore')
        }, @{
            Leg = 'the client render suite run under node'; Exe = 'node'
            Arguments = @($renderDrive, $renderOut) + $(if ($renderPlant) { @('--plant', $renderPlant) } else { @() })
        }
    }

    Add-Report {
        Write-Stage "the client render suite — $renderLabel under Node + jsdom"

        if ($renderPlant) {
            Write-Host "  PLANTED REGRESSION '$renderPlant' (FUARAN_FABLE_RENDER_PLANT): this run must go red, and records nothing" -ForegroundColor Yellow
        }
        if ($renderRecorded) {
            Write-AddressSkip $renderLabel $renderAddress $renderRecorded
            return
        }

        $before = $failures.Count

        if ((Receive-Leg 'the client render suite Fable compile' -Row "$renderLabel (Fable compile)" -Figures).Exit -eq 0) {
            $renderNodeLeg = Receive-Leg 'the client render suite run under node' -Row "$renderLabel (Node run)" -State 'ran'

            # Both signals, so neither is the only one: the exit status AND the summary line, which
            # must count at least one case and no failure.
            $renderTotal = $renderNodeLeg.Output | Where-Object { $_ -match '^TOTAL tests=\d+ failed=\d+$' } | Select-Object -Last 1

            if ($renderNodeLeg.Exit -eq 0) {
                if (-not $renderTotal) {
                    $failures.Add('the client render suite printed no TOTAL line - it did not run to completion')
                }
                elseif ($renderTotal -notmatch '^TOTAL tests=([1-9]\d*) failed=0$') {
                    $failures.Add("the client render suite exited 0 over a red or empty summary: $renderTotal")
                }
            }
        }

        if (-not $KeepOutput) {
            Remove-Item -Recurse -Force $renderOut -ErrorAction SilentlyContinue
        }

        # Only an unplanted run may record the suite, and a red one clears the record.
        if (-not $renderPlant) {
            Save-LegRecord 'FableRender' $renderAddress $renderSemantics ($failures.Count -eq $before)
        }
    }
}

# ── The legs that are one script with a verdict of its own (2b, 2c', 2d, 2e) ─
#
# Each is a child process, never piped: its exit status is the verdict, and the environment variables
# it sets are its own. That second half is why these are not calls in a runspace of the pool: runspaces
# share one process environment.

function Add-ScriptLeg {
    <#
      Queues one such leg and its report. `-Leg` names it in a failure, `-Heading` in the log and
      `-Subject` in the record store. `-Semantics` lists what its record stands for beyond the project's
      own address; the script's bytes are added here. An empty entry is something that could not be
      read, so the leg gets no address, and no address means no skip.
    #>
    param(
        [string] $Leg, [string] $Heading, [string] $Subject, [string] $Script, [string] $Project,
        [string[]] $Semantics = @(), [string[]] $Arguments = @(), [string[]] $Writes, [hashtable] $Prepare, [string] $Restore
    )

    $data = [pscustomobject]@{
        Leg = $Leg; Heading = $Heading; Subject = $Subject; Label = ConvertTo-RepoRelative $Project
        Missing = if (Test-Path -LiteralPath $Script -PathType Leaf) { '' } else { $Script }
        Semantics = ''; Address = $null; Recorded = $null
    }

    if (-not $data.Missing) {
        $data.Semantics = (@("pwsh $(Split-Path -Leaf $Script) $(Get-CachedFileSha256 $Script)") + $Semantics) -join ' + '
        if ($Semantics -notcontains '') { $data.Address = Get-CompileAddress $Project $data.Semantics }
        $data.Recorded = if ($laneMaySkip) { Test-RecordedGreen $Subject $data.Address $data.Semantics } else { $null }

        if (-not $data.Recorded) {
            Add-Job -Prepare $Prepare -Restore $Restore -Writes $Writes -Steps @{
                Leg = $Leg; Exe = 'pwsh'; Arguments = @('-NoProfile', '-File', $Script) + $Arguments
            }
        }
    }

    Add-Report -Data $data {
        param($leg)
        Write-Stage $leg.Heading
        if ($leg.Missing) { $failures.Add("$($leg.Leg): the script is missing: $($leg.Missing)") }
        elseif ($leg.Recorded) { Write-AddressSkip $leg.Label $leg.Address $leg.Recorded }
        else { Save-LegRecord $leg.Subject $leg.Address $leg.Semantics ((Receive-Leg $leg.Leg -Row $leg.Label).Exit -eq 0) }
    }
}

# ── 2b. The Fuaran.Core Fable gate (Phase 217) ──────────────────────────────
#
# Fuaran.Core runs no Fable compiler of its own: the compiler belongs where a Fable toolchain
# already lives, and its compile leg and cross-pipeline VALUE leg moved here. The gate is its own
# script — `tests/core-fable/core-fable.ps1`, whose header says what each leg proves, how it reads
# whether the pinned Core ships the parity table, and why a pin that predates the table is stated
# rather than skipped. This stage runs it, reads its exit status, and records it like any other
# subject: a narrow lane may skip it by content address, the full lane always runs it.
#
# The address is the project's own (its sources and governing MSBuild files) PLUS what that does not
# cover: the gate script, the repository's Core pins (the nearest `Directory.Packages.props` to the
# project is its own, which only imports the pins), the exclusions, and the node that runs one side
# of the comparison. Any of them moving misses the record.
#
# Not run under a redirected `-SrcRoot`: that is the derivation's self-test, and this subject is not
# derived from the tree it redirects. A skip here is always named.

$coreFableDir = Join-Path $repoRoot 'tests' 'core-fable'

if ($SkipCoreFable) {
    Add-Report { Write-LegSkip 'the Fuaran.Core Fable gate: SKIPPED by -SkipCoreFable' }
}
elseif ($redirected) {
    Add-Report { Write-LegSkip 'the Fuaran.Core Fable gate: not run under a redirected -SrcRoot' DarkGray }
}
else {
    $coreFableScratch = Get-TreeScratchRoot 'fuaran-core-fable' -Of $coreFableDir
    Add-ScriptLeg -Leg 'the Fuaran.Core Fable gate' -Subject 'CoreFable' `
        -Heading 'the Fuaran.Core Fable gate — tests/core-fable/core-fable.ps1' `
        -Script (Join-Path $coreFableDir 'core-fable.ps1') -Project (Join-Path $coreFableDir 'CoreFable.fsproj') `
        -Arguments '-Scratch', $coreFableScratch `
        -Writes $coreFableScratch, (Join-Path $coreFableDir 'obj'), (Join-Path $coreFableDir 'bin') `
        -Semantics @(
        "pins $(Get-CachedFileSha256 (Join-Path $repoRoot 'Directory.Packages.props'))"
        "exclusions $(Get-CachedFileSha256 (Join-Path $coreFableDir 'exclusions.json'))"
        "node $(Get-NodeVersionTag)"
    )
}

# ── 2c. The program UI adapter's tier-parity leg under Fable (fuaran#2012) ───
#
# The UI adapter of the bounded program core (src/Fuaran.UI.Program) moved here from the program
# repository, and its parity leg (c) moved with it: the client placement compiled to JavaScript and
# RUN under node over the program specification's driver-semantics family, compared step by step
# with the recorded expectation the .NET legs (src/Fuaran.UI.Program.Parity.Tests) compare with.
# The portability half above already compiles the adapter under its own settings; this is the
# behaviour half, because "it compiles under Fable" and "it behaves the same under Fable" are
# different claims. --noCache is load-bearing for the reason the law harness gives.
#
# The corpus is the program specification's, a sibling clone (or FUARAN_PROGRAM_SPEC) — the same
# input the program adapters' suites read. The specification is public (Phase 2014), so an absent
# corpus FAILS this leg, naming where to clone it from, exactly as it fails those suites.
# A narrow lane may skip it by content address, like every other subject; the full lane always runs
# it. Not run under a redirected -SrcRoot, for 2b's reason.

$programParityProject = Join-Path $repoRoot 'src' 'Fuaran.UI.Program.Parity.Fable' 'Fuaran.UI.Program.Parity.Fable.fsproj'
$programSpecRoot =
    if ($env:FUARAN_PROGRAM_SPEC) { $env:FUARAN_PROGRAM_SPEC.Trim() }
    else { Join-Path $repoRoot '..' 'fuaran-program-spec' }
$programSpecCorpus = Join-Path $programSpecRoot 'wire-fixtures'

if ($redirected) {
    Add-Report { Write-LegSkip 'the program UI parity leg: not run under a redirected -SrcRoot' DarkGray }
}
elseif (-not (Test-Path -LiteralPath (Join-Path $programSpecCorpus 'manifest.json') -PathType Leaf)) {
    Add-Report {
        Write-LegSkip "the program UI parity leg: RED - the program specification corpus is absent at $programSpecCorpus" Red
        $failures.Add("the program UI parity leg could not run: the program specification corpus is absent at $programSpecCorpus - clone https://github.com/Fuaran-Core/fuaran-program-specification beside this repository as 'fuaran-program-spec', or point FUARAN_PROGRAM_SPEC at a clone of it")
    }
}
elseif (-not $nodePresent) {
    Add-Report { Write-LegSkip 'the program UI parity leg: SKIPPED - no `node` on PATH; the leg needs a JS runtime.' }
}
else {
    $programParityLabel = ConvertTo-RepoRelative $programParityProject
    $programParityOut = Join-Path (Split-Path -Parent $programParityProject) 'output'
    $programParitySemantics = @(
        "dotnet fable -o output --noCache --noRestore + node $(Get-NodeVersionTag) over the driver-semantics family"
        "corpus $(Get-CachedFileSha256 (Join-Path $programSpecCorpus 'manifest.json'))"
    ) -join ' + '
    $programParityAddress = Get-CompileAddress $programParityProject $programParitySemantics
    $programParityRecorded = if ($laneMaySkip) { Test-RecordedGreen 'ProgramUiParity' $programParityAddress $programParitySemantics } else { $null }

    if (-not $programParityRecorded) {
        Remove-Item -Recurse -Force $programParityOut -ErrorAction SilentlyContinue

        Add-Job -Restore $programParityProject -Writes $programParityOut -Steps @{
            Leg = 'program UI parity Fable compile'; Exe = 'dotnet'
            Arguments = @('fable', $programParityProject, '-o', $programParityOut, '--noCache', '--noRestore')
        }, @{
            Leg = 'program UI parity run under node'; Exe = 'node'
            Arguments = @((Join-Path $programParityOut 'Main.js'), (Resolve-Path -LiteralPath $programSpecCorpus).Path)
        }
    }

    Add-Report {
        Write-Stage "the program UI parity leg (c) — $programParityLabel"

        if ($programParityRecorded) {
            Write-AddressSkip $programParityLabel $programParityAddress $programParityRecorded
            return
        }

        # One row for the leg: the compile and the run together, or the compile alone when it failed.
        $compile = Receive-Leg 'program UI parity Fable compile'
        $run = if ($compile.Exit -eq 0) { Receive-Leg 'program UI parity run under node' }
        $green = $run.Exit -eq 0 -and $null -ne $run
        Add-Timing "$programParityLabel$(if (-not $run) { ' (Fable compile)' })" $(if ($green) { 'compiled' } else { 'FAILED' }) ($compile.Seconds + $run.Seconds)
        Save-LegRecord 'ProgramUiParity' $programParityAddress $programParitySemantics $green

        if (-not $KeepOutput) {
            Remove-Item -Recurse -Force $programParityOut -ErrorAction SilentlyContinue
        }
    }
}

# ── 2c'. The apply parity leg (Phase 2683) ───────────────────────────────────
#
# The .NET suite (src/Fuaran.UI.Ops.Tests/ApplyParityTests.fs) asserts every corpus op's apply
# outcome against the committed golden; this leg replays the same golden through the apply engine
# compiled by Fable and requires the same bytes. The work is `apply-parity.ps1`, one entry point
# that CI's `fable-parity` job runs as well. It reads no corpus (the golden embeds each op), so it
# needs only Node. A narrow lane may skip it by content address; the full lane always runs it. Not
# run under a redirected -SrcRoot, for 2b's reason.

if ($SkipApplyParity -or $SkipLaws) {
    Add-Report { Write-LegSkip 'the apply parity leg: skipped (-SkipApplyParity or -SkipLaws)' DarkGray }
}
elseif ($redirected) {
    Add-Report { Write-LegSkip 'the apply parity leg: not run under a redirected -SrcRoot' DarkGray }
}
elseif (-not $nodePresent) {
    Add-Report { Write-LegSkip 'the apply parity leg: SKIPPED - no `node` on PATH; the leg needs a JS runtime.' }
}
else {
    $applyDemoDir = Join-Path $repoRoot 'samples' 'apply-demo'
    $applyParityProject = Join-Path $applyDemoDir 'ApplyDemo.fsproj'
    $applyParityOut = Join-Path $applyDemoDir 'output'
    Add-ScriptLeg -Leg 'apply parity (Fable compile + node against the golden)' -Subject 'ApplyParity' `
        -Heading 'the apply parity leg — samples/apply-demo/ApplyDemo.fsproj' `
        -Script (Join-Path $scriptRoot 'apply-parity.ps1') -Project $applyParityProject `
        -Arguments (@('-NoRestore', '-OutDir', $applyParityOut) + $(if ($KeepOutput) { '-KeepOutput' })) `
        -Restore $applyParityProject -Writes $applyParityOut `
        -Semantics @(
        "node $(Get-NodeVersionTag)"
        "runner $(Get-CachedFileSha256 (Join-Path $applyDemoDir 'parity-runner.mjs'))"
        "golden $(Get-CachedFileSha256 (Join-Path $repoRoot 'src' 'Fuaran.UI.Ops.Tests' 'apply-parity.golden.json'))"
    )
}

# ── 2d. The packed-consumer leg (Phase 2128) ───────────────────────────────
#
# Every other compile here reaches its dependencies by ProjectReference, and Fable compiles a
# ProjectReference from source whatever the package ships — so this stage could not see that
# `Fuaran.UI.Telemetry.Default` packed no `fable/` sources, and every downstream Fable consumer of it
# failed with FS0074. `tests/fable-pack-consumer/fable-pack-consumer.ps1` packs it and its
# ProjectReference closure, restores a consumer against those PACKAGES and Fable-compiles it; its
# header says what green means.
#
# The address is the consumer's own PLUS each producer root's: `Get-CompileAddress` over every root
# the script packs covers every source and project file in the closure, so an edit to any packed
# package misses the record; and the CLI's `Scaffold.fs`, whose panel the consumer compiles. Not run
# under a redirected -SrcRoot, for 2b's reason.

$packConsumerDir = Join-Path $repoRoot 'tests' 'fable-pack-consumer'
$packConsumerScript = Join-Path $packConsumerDir 'fable-pack-consumer.ps1'

if ($SkipPackConsumer) {
    Add-Report { Write-LegSkip 'the packed-consumer leg: SKIPPED by -SkipPackConsumer' }
}
elseif ($redirected) {
    Add-Report { Write-LegSkip 'the packed-consumer leg: not run under a redirected -SrcRoot' DarkGray }
}
else {
    # Every producer root the script packs, so an edit to any packed package misses the record.
    $packProducerAddresses = @(
        foreach ($name in 'Fuaran.UI.Telemetry.Default', 'Fuaran.UI.OpStream.Dag.Merge', 'Fuaran.UI.Ops', 'Fuaran.UI.Renderer.Feliz') {
            Get-CompileAddress (Join-Path $repoRoot 'src' $name "$name.fsproj") 'packed producer'
        }
    )
    $packConsumerScratch = Get-TreeScratchRoot 'fuaran-fable-pack-consumer' -Of $packConsumerDir

    # `dotnet pack` builds, and restores under a version of its own, in the `src/*/obj` every crack reads.
    # So the build is done before the pool, and the packs are `--no-build`: what they still write under
    # `src/` is each package's own `obj/Release/<id>.<version>.nuspec`, which nothing else reads.
    Add-ScriptLeg -Leg 'the packed-consumer leg' -Subject 'PackConsumer' `
        -Heading 'the packed-consumer leg — tests/fable-pack-consumer/fable-pack-consumer.ps1' `
        -Script $packConsumerScript -Project (Join-Path $packConsumerDir 'FablePackConsumer.fsproj') `
        -Prepare @{
        Leg = 'the packed-consumer build'; Row = 'tests/fable-pack-consumer/FablePackConsumer.fsproj (.NET build)'
        Exe = 'pwsh'; Arguments = @('-NoProfile', '-File', $packConsumerScript, '-BuildOnly')
    } `
        -Arguments '-NoBuild', '-Scratch', $packConsumerScratch `
        -Writes $packConsumerScratch, (Join-Path $packConsumerDir 'obj'), (Join-Path $packConsumerDir 'scaffold-panel' 'obj') `
        -Semantics @(
        # An unresolvable producer address must never match a record.
        $(if ($packProducerAddresses -notcontains $null) { "producer $($packProducerAddresses -join ' ')" } else { '' })
        # The scaffold panel the second consumer (`scaffold-panel/`) compiles is read from the CLI's source.
        "scaffold $(Get-CachedFileSha256 (Join-Path $repoRoot 'src' 'Fuaran.UI.Cli' 'Scaffold.fs')) $(Get-CachedFileSha256 (Join-Path $packConsumerDir 'scaffold-panel' 'ScaffoldPanel.fsproj'))"
        "version $(Get-CachedFileSha256 (Join-Path $repoRoot 'Directory.Build.props'))"
    )

    # ── 2d'. The packed-consumer leg's cache repair (Phase 2789) ───────────
    #
    # The leg reuses a cached package only when it is whole. Its `-SelfTest` seeds an emptied entry in
    # a throwaway cache and requires the repair to delete it and keep a whole one. It compiles nothing,
    # costs about a second, and runs wherever the leg itself is not skipped, so the repair cannot rot.
    if (Test-Path -LiteralPath $packConsumerScript -PathType Leaf) {
        Add-Job -Steps @{
            Leg = 'the packed-consumer cache-repair self-test'; Exe = 'pwsh'
            Arguments = @('-NoProfile', '-File', $packConsumerScript, '-SelfTest')
        }
        Add-Report {
            Write-Stage "the packed-consumer leg's cache repair — $(ConvertTo-RepoRelative $packConsumerScript) -SelfTest"
            [void] (Receive-Leg 'the packed-consumer cache-repair self-test')
        }
    }
}

# ── 2e. The watch-mode leg (Phase 2174) ────────────────────────────────────
#
# Every other compile here is Fable's one-shot compile, and Fable's watch mode reports diagnostics the
# one-shot compile does not — two "Cannot get type info of generic parameter T" errors in Fuaran.UI
# 0.92.0 among them, which kept a consumer's `fable watch --run vite` from ever starting Vite.
# `tests/fable-watch-consumer/fable-watch-consumer.ps1` compiles a client-tier consumer under
# `dotnet fable watch`, stops the watcher, and requires no error and a reached `--run` command; its
# header says what green means.
# The address is the consumer project's, which covers the transitive source graph of everything it
# references, plus the script's own bytes. Not run under a redirected -SrcRoot, for 2b's reason.

if ($SkipWatchConsumer) {
    Add-Report { Write-LegSkip 'the watch-mode leg: SKIPPED by -SkipWatchConsumer' }
}
elseif ($redirected) {
    Add-Report { Write-LegSkip 'the watch-mode leg: not run under a redirected -SrcRoot' DarkGray }
}
else {
    $watchConsumerDir = Join-Path $repoRoot 'tests' 'fable-watch-consumer'
    $watchConsumerProject = Join-Path $watchConsumerDir 'FableWatchConsumer.fsproj'
    $watchConsumerScratch = Get-TreeScratchRoot 'fuaran-fable-watch-consumer' -Of $watchConsumerDir
    Add-ScriptLeg -Leg 'the watch-mode leg' -Subject 'WatchConsumer' `
        -Heading 'the watch-mode leg — tests/fable-watch-consumer/fable-watch-consumer.ps1' `
        -Script (Join-Path $watchConsumerDir 'fable-watch-consumer.ps1') -Project $watchConsumerProject `
        -Arguments '-NoRestore', '-Scratch', $watchConsumerScratch `
        -Restore $watchConsumerProject -Writes $watchConsumerScratch
}

# ── 2f. The pool runs, and every leg reports (Phase 3258) ──────────────────

if ($jobs.Count -gt 0) {
    Write-Stage "the pool — $($jobs.Count) job(s) queued"

    # WHAT JOBS SHARE IS WRITTEN HERE, one step at a time, before any job starts. Builds come first:
    # each restores what it builds, and the restores after them have the last word on every
    # `obj/project.assets.json` the cracks read.
    foreach ($job in $jobs | Where-Object Prepare) {
        if (-not (Invoke-Preparation $job.Prepare)) { $job.NotStarted = "not started, because $($job.Prepare.Leg) failed: see its account above" }
    }

    # The RESTORE. Left to Fable, every compile restores its own entry's closure, and nearly every
    # closure holds `Fuaran.UI`, so concurrent compiles restored that one project at once and raced on
    # writing its `obj/*.nuget.g.props` ("The file ... already exists", intermittently, on Linux CI).
    # Each job's project is restored in turn with the restore-relevant properties Fable's own crack
    # passes, and every compile in the pool runs `--noRestore`, so nothing it does writes restore output.
    $restoreClock = [Diagnostics.Stopwatch]::StartNew()
    $restored = @($jobs | Where-Object Restore)
    foreach ($job in $restored) {
        $restore = @{
            Leg = "Fable restore $(ConvertTo-RepoRelative $job.Restore)"; Exe = 'dotnet'
            Arguments = @(
                'msbuild', $job.Restore, '-t:Restore', '-nologo', '-v:q',
                '-p:Configuration=Release', '-p:DesignTimeBuild=True',
                '-p:RestoreUseStaticGraphEvaluation=False', '-p:RestoreLockedMode=false',
                '-p:RestorePackagesWithLockFile=false', '-p:NuGetLockFilePath=Fable.lock',
                '-p:FABLE_COMPILER=True', '-p:FABLE_COMPILER_5=True', '-p:FABLE_COMPILER_JAVASCRIPT=True')
        }
        if (-not (Invoke-Preparation $restore)) { $job.NotStarted = "not started, because $($restore.Leg) failed: see its account above" }
    }
    $restoreClock.Stop()
    Write-Host ("  restored {0} project(s) serially in {1:N1}s; the compiles run --noRestore" -f $restored.Count, $restoreClock.Elapsed.TotalSeconds) -ForegroundColor DarkGray

    $ready = @($jobs | Where-Object { -not $_.NotStarted })
    if ($ready.Count -gt 0) {
        # Chosen here and not before the preparations, so the memory it reads is what the jobs will have.
        $parallelism = Get-CompileParallelism -Count $ready.Count -FreeMB (Get-HostMemory).FreeMB
        Write-Host "  parallelism $($parallelism.Degree) over $($ready.Count) job(s), set by $($parallelism.Bound) ($($parallelism.Readings))" -ForegroundColor DarkGray

        # One at a time, the jobs run in the order their sections stand in. Overlapped, the portability
        # compiles go last: they are the short ones, so they fill the slots the long legs leave and the
        # stage does not end on one long leg with three slots empty.
        if ($parallelism.Degree -gt 1) { $ready = @($ready | Sort-Object -Stable Entry) }

        # A CRACK OF A RESTORED TREE WRITES TWO KINDS OF FILE, both turned off for every process of the
        # pool. A crack is a design-time build of every project in the closure, in that project's own
        # `obj/`, and nearly every closure holds `Fuaran.UI`.
        #   * `obj/<cfg>/<tfm>/ILLink.Substitutions.xml`: the F# SDK's `GenerateFSharpILLinkSubstitutions`
        #     (BeforeTargets="CoreCompile", no Inputs/Outputs) rewrote it on every crack, and two cracks of
        #     one project raced on it ("being used by another process", exit 0xE0434352). It is a trimming
        #     resource for a .NET assembly, which a Fable compile never produces.
        #   * `obj/<cfg>/<tfm>/<project>.assets.cache`: the .NET SDK's own reading of
        #     `project.assets.json`, rewritten by the first crack after a restore changed that file. With
        #     the cache off, a crack reads the assets file itself.
        # MSBuild reads the environment as properties, and the pool's processes inherit it. No job builds
        # .NET output that ships or that another leg runs, and both are put back afterwards.
        $prior = $env:DisableILLinkSubstitutions, $env:DisablePackageAssetsCache
        $env:DisableILLinkSubstitutions = $env:DisablePackageAssetsCache = 'true'
        try { $results = Invoke-Pool -Jobs $ready -Degree $parallelism.Degree }
        finally { $env:DisableILLinkSubstitutions, $env:DisablePackageAssetsCache = $prior }
    }
}

foreach ($report in $reports) { & $report.Body $report.Data }

# ── 3. Timings and the declared budget (Phase 1620) ─────────────────────────
#
# What this reports and what it does NOT. It reports where the stage's wall-clock went, split per
# compile and split again into Fable's own cracking and emitting figures, and whether the total sat
# inside the number declared at the top of this file. It does not compare any of that to a previous
# run: nothing here stores a per-compile baseline, so "the compile that grew" is not a question this
# can answer, and it says so rather than naming the largest contributor as though it were.

if ($timings.Count -gt 0) {
    Write-Stage 'timings'

    $performed = @($timings | Where-Object { $_.State -notin @('skipped', 'no node') })
    $stageSeconds = $stageClock.Elapsed.TotalSeconds
    $budget = Get-BudgetSeconds
    $budgetSource = if ($env:FUARAN_FABLE_BUDGET_SECONDS -and ($budget -ne [double] $FableStageBudgetSeconds)) {
        'FUARAN_FABLE_BUDGET_SECONDS'
    }
    else { 'declared' }

    foreach ($row in ($timings | Sort-Object -Property @{ Expression = 'Seconds'; Descending = $true })) {
        $parsed = if ($null -ne $row.ParsedMs) { '{0,7}ms' -f $row.ParsedMs } else { '{0,9}' -f '-' }
        $emitted = if ($null -ne $row.EmittedMs) { '{0,7}ms' -f $row.EmittedMs } else { '{0,9}' -f '-' }
        $colour = switch ($row.State) {
            'skipped' { 'Yellow' }
            'no node' { 'Yellow' }
            'compiled' { 'Gray' }
            'ran' { 'Gray' }
            default { 'Red' }
        }
        Write-Host ("  {0,7:F1}s  parsed {1}  emitted {2}  {3,-9} {4}" -f `
                $row.Seconds, $parsed, $emitted, $row.State, $row.Label) -ForegroundColor $colour
    }

    $compileSeconds = [double] (($timings | Measure-Object -Property Seconds -Sum).Sum)
    Write-Host ""
    Write-Host ("  {0} compile(s) performed, {1} skipped; {2:F1}s of compile in {3:F1}s of wall-clock" -f `
            $performed.Count, ($timings.Count - $performed.Count), $compileSeconds, $stageSeconds)

    # ALWAYS assessed, and the coverage line above is what keeps that honest: a narrow lane that
    # skipped most of the stage sits far inside the budget and says so beside the count that
    # explains why. Suppressing the verdict on a partial run would make the one instrument that can
    # go off unreachable from any run a test can drive — and a budget nothing can breach is not a
    # budget.
    if ($stageSeconds -gt $budget) {
        Write-Host ""
        Write-Host ("  BUDGET EXCEEDED — {0:F1}s against a {1} budget of {2:0.###}s." -f $stageSeconds, $budgetSource, $budget) -ForegroundColor Yellow
        Write-Host "  This is a WARNING and not a failure: a gate that goes red because a machine is slow" -ForegroundColor Yellow
        Write-Host "  is a gate people learn to step over. What it is for is a stage that GREW." -ForegroundColor Yellow
        Write-Host "  The largest contributors to this run (NOT a comparison — nothing here holds a" -ForegroundColor Yellow
        Write-Host "  previous run to compare against; a stage that gained a compile shows up as a new" -ForegroundColor Yellow
        Write-Host "  row rather than as a grown one):" -ForegroundColor Yellow
        foreach ($row in ($performed | Sort-Object -Property Seconds -Descending | Select-Object -First 3)) {
            Write-Host ("    {0,7:F1}s  {1}" -f $row.Seconds, $row.Label) -ForegroundColor Yellow
        }
    }
    else {
        Write-Host ("  within the {0} budget of {1:0.###}s." -f $budgetSource, $budget) -ForegroundColor DarkGray
    }
}

# ── 4. Verdict ──────────────────────────────────────────────────────────────

Write-Host ""

if ($failures.Count -gt 0) {
    Write-Host "==== Fable stage: FAILED ($($failures.Count))" -ForegroundColor Red
    foreach ($f in $failures) { Write-Host "     $f" -ForegroundColor Red }
    exit 1
}

Write-Host '==== Fable stage: green' -ForegroundColor Green
exit 0
