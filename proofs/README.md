<!-- SPDX-License-Identifier: Apache-2.0 -->
# `proofs/` — the proof tier

This directory holds an **F\* proof leg** over this repository's own wire vocabulary: a pinned
prover, `WireDecode` + `Vocabulary` + five stratified `VocabularyProofs*` `.fsti`/`.fst` proof
modules, a claims ladder, and a script that checks each module from a cold cache and holds the
generated ones to a fresh generation from `src/Fuaran.UI.Idl/idl.json`.

**Since Phase 3040, a cold run of the whole vocabulary leg finishes in under five minutes** (~258 s
sequential through the pinned kit engine, ~162 s under `-Parallel`, and ~21.5 s to re-check
`VocabularyProofs.fst` incrementally — down from 5,040 s and 90.6 GB committed RAM on the earlier
monolithic `VocabularyProofs.fst`). "What it costs, measured" below has the numbers.

Run it:

```powershell
pwsh ./proofs/check.ps1                           # cold-cache verification of both legs — what CI runs
pwsh ./proofs/check.ps1 -Leg vocabulary -Runs 1   # cold-cache sequential verification of the vocabulary leg
pwsh ./proofs/check.ps1 -Leg vocabulary -Parallel # cold-cache DAG-parallel check (2 workers, isolated caches)
pwsh ./proofs/check.ps1 -Runs 3                   # the kit's three-run reproducibility claim
pwsh ./proofs/check.ps1 -SkipOracleHost           # leave the host families to the ordinary gate
```

Every run first resolves the pinned proof kit (`proofs-kit.json`: a release asset of the kit's
repository, hash-verified before anything runs, unpacked into the gitignored `proofs/.kit/`; offline,
`-KitAsset <file>` names a locally built one and is verified the same way). The first run then downloads
the prover the kit pins (~200 MB, hash-verified against the asset's `fstar-pin.json`) into
`proofs/.fstar/`, which is gitignored. `$env:FSTAR_HOME` pointing at a matching release is used
instead when it is set.

## What it proves

**One theorem, stated carefully, and its scope is the whole of the care:**

> For every value of every **modelled** kind of this repository's wire vocabulary, decoding its
> encoding returns that value — at every depth, through every list, map, optional member and
> omit-at-default — and every input reaches exactly one of `Ok` / `Error`.

The models it is proved over are **generated** from `src/Fuaran.UI.Idl/idl.json` by
`Fuaran.Core.Idl.Codegen`'s F\* target — the same engine that generates the tier's structural layer
— so a kind added to the vocabulary re-proves itself at the next `check.ps1` rather than waiting
for someone to write a clause. `proofs.json` at the repository root is the claims ladder in a form
a tool can read, and the `Proofs.Ladder` family holds every row of it to this tree.

## What it does NOT prove

The list is longer than the claim, which is the honest shape for a proof tier.

- **It says nothing about any host's decoder.** Every conformant host — the .NET tier here, and
  the TypeScript, Python, Go and Rust tiers — ships a hand-written, tuned decoder, and each is
  certified against the shared wire-format conformance corpus, not against this. What is modelled
  here is the decoder the F\* target derives from the vocabulary. The two are held to the same
  specification and neither is evidence about the other.
- **It says nothing about the twenty-three kinds outside the proof vocabulary.** Twenty of
  forty-three are modelled. The emitted header of `Vocabulary.fst` names every one of the others
  with its reason, and "Coverage" below is the decision and the measurement behind it.
- **It does not characterise what the decoder ACCEPTS.** The round trip covers one direction:
  everything the encoder can produce is read back exactly. The converse — `Ok? (dec el) == wf el`,
  an independent statement of the accept set — is a **named halt**, inherited from the generator
  and repeated here because it is the first thing a reader assumes. The only acceptance predicate
  the emitter could generate from the same walk is the decoder's own accept set restated clause for
  clause, and a theorem relating a definition to a second rendering of itself is true and empty. A
  characterisation worth the name needs a schema-shaped predicate stated independently, which is a
  model-sized artefact of its own and is not in this phase.
- **It is not a second proof engine and not a second pin.** The engine, the prover pin and
  `WireDecode.fst` (with the shared `Twin.fst` it opens) are the kit's, run and opened READ-ONLY from
  the kit's release asset that `proofs-kit.json` pins by sha256 — none of them is a copy, so none can
  drift; this repository moves to a newer kit by moving the pin.
- **Nothing generated here ships in a package.** No `Fuaran.UI.*` assembly gains code, no build
  gains a generation step, and nothing at runtime reads any of it.

## Coverage — the decision, and the measurement that decided it

Coverage is `FStarTarget.proofKinds`: **every kind the target can express that introduces no
declared type beyond the node envelope's own closure**. On this vocabulary that is **20 of 43
kinds**. It is a RULE rather than a list, which is the property that matters — a kind added over
types the model already carries enters at the next regeneration and re-proves itself, and a kind
that brings a new object of its own is named in the emitted header with what it would add.

The twenty-three kinds outside it are of **two different sorts, and the header tells them apart**:

- **Two are a genuine boundary.** `Tabs` and, since Phase 2300, `Stepper` are refused by the target
  outright: `Tabs.activeIndex` and `Stepper.activeStep` are each a
  `Binding<int>` omitted at the declared default `Static { value = 0 }`, the model's numeric carriers
  are **opaque** (`num` / `flt`, as in `WireDecode`), and an opaque carrier has no literal to spell
  that default's inner `VInt 0` with — which is the refusal the emitted header prints verbatim. The
  Core-side ask is to give the target a way to model a declared numeric default against an opaque
  carrier.
  **It is deliberately NOT closed from this side**: the alternative — declaring a renderable default
  on `Tabs.activeIndex` or `Stepper.activeStep` — would change a wire-visible omit-at-default value to
  make a proof convenient, which is the tail wagging the dog.
- **Twenty-one are held out by a cost control**, each named with the declared types it would add.

### The exhaustive set was the instruction, and it is REFUTED

The phase was written to decide coverage exhaustively over the expressible set — every kind the
target can express, which here is 42 of 43. It is not reachable at this vocabulary's scale, and the
gap is not close. Generated both ways from this repository's own `idl.json`, on the `Fuaran.Core`
0.25.0 target, 2026-09-15:

| selection | kinds | `Vocabulary.fst` | `VocabularyProofs.fst` | lemma heads | presence-pattern lemmas |
|---|---|---|---|---|---|
| `proofKinds` (adopted) | 20 of 43 | 1,630 lines / 177 KB | 5,939 lines / 573 KB | 682 | 548 |
| exhaustive expressible | 42 of 43 | 4,470 lines / **5.98 MB** | 713,272 lines / **114 MB** | **71,722** | **71,316** |

The mechanism is `fuaran-core#168`'s per-kind lemma shape, which is what made the round trip
discharge at all: a constructor with *k* conditional members is split into 2^*k* presence-pattern
lemmas so that no query carries more than one constructor's object shapes. That trade is excellent
at *k* = 2 and catastrophic at *k* = 16 — `DataGrid` alone has sixteen conditional members and
contributes 65,536 lemmas, each checked three times over varying seeds. The exhaustive model also
emits a single line of **5,072,945 characters**, which is by itself a sufficient reason not to
commit it.

Two independent corroborations were checked before the measurement was believed, because a
measurement whose falsifier you cannot name is not a measurement. `FStarTarget.proofKinds`'s own
docstring records that the whole expressible set of **this** vocabulary did not finish a single
check in twenty-five minutes; and `fuaran-core#150` measured the emitted proof script at the
`proofKinds` selection of this vocabulary *not discharging* under the pre-168 shape — a 65-goal node
query failing a `--quake` seed, a 2^*k* blow-up in the widest kind's arm — and committed the model
alone. The falsifier for the table above is direct: regenerate with the exhaustive selector and the
emitted file sizes are either what the table says or they are not.

**What was NOT concluded.** `fuaran-core#173` chose the exhaustive set for the engine's own
certification vocabularies, and was right to: there the node envelope is two scalars, so
`proofKinds` kept one kind of five and dropped the four carrying the type-model remainder. That is
the same rule meeting a vocabulary two orders of magnitude smaller, and the conclusion does not
transfer in either direction. The rule is the adopter's instrument at the scale it was measured at —
which is the sentence `fuaran-core#173` itself left for this phase to test, and it holds.

**When to widen it.** When a measurement says so and not before: regenerate, read the lemma count,
and bump the budget in `modules.json` as a recorded act. A kind-by-kind widening is expressible
today (the selector is a function of the IDL), and the cheapest wins are the eight kinds that add a
single declared type each.

## Stratification — five `.fsti`/`.fst` proof modules under `--fuel 1` (Phase 3040)

Monolithic `VocabularyProofs.fst` previously checked 619 declarations in one file — 23 closed string
enum round-trips, 482 presence-lookup definitions (`237` `sk_*` suffix reveals, `189` `lk_*` lookups
at `--fuel 8..14 --ifuel 4`, `56` `rv_*` reader-value lemmas), a single 113-way `let rec ... and ...`
round-trip block, and `dec_node_total` — keeping every helper body in Z3's context (`5,040 s` cold,
`90.6 GB` peak committed RAM).

`Fuaran.UI.FStarVocabularyTests` (`--emit-fstar`) deterministically partitions
`FStarTarget.proofsModuleFrom`'s emitted declarations into five `.fsti`/`.fst` module pairs in
dependency order, each verified under `#set-options "--fuel 1 --ifuel 1 --ext context_pruning"`
(with minimal local `#push-options "--fuel <k> --ifuel 1"` overrides only where fixed-key spans
require `k > 1` `find_field` unfoldings, and `--ifuel 2` only on the two-layer `list (string & V)`
map-entry subterm recursion):

1. **`VocabularyProofsEnums`** (`.fsti`/`.fst`) — Section 1 `rt_e_*` closed string enum round-trips
   (23 lemmas). Opens `WireDecode` and `Vocabulary`; `.fsti` exports `val rt_e_*`.
2. **`VocabularyProofsBindingLookups`** (`.fsti`/`.fst`) — Section 2 `sk_*` / `lk_*` / `rv_*` for
   non-`node` types (`r_accessibility`, `u_format`, `u_binding__*`, `r_semantic_style`). `.fsti`
   exports **only** `val lk_*` and `val rv_*` Lemma signatures, hiding all 111 `sk_*` suffix-reveal
   helpers and all proof bodies.
3. **`VocabularyProofsNodeLookups`** (`.fsti`/`.fst`) — Section 2 `sk_*` / `lk_*` / `rv_*` for
   `node`, `vkind`, and `r_state_behaviour` (independent of `VocabularyProofsBindingLookups`).
   `.fsti` exports **only** `val lk_*` and `val rv_*` Lemma signatures, hiding all 126 `sk_*`
   suffix-reveal helpers and all proof bodies.
4. **`VocabularyProofsBindings`** (`.fsti`/`.fst`) — Section 3 `rt_*` round-trip lemmas for all
   non-`node` types (`r_accessibility`, `u_format`, `u_local_flush_trigger`, `u_locale_source`,
   `u_binding__*`, `r_transform_param`, `r_invoke_arg`, `u_text_source`, `r_semantic_style`) and
   their list/map walkers, decomposed into 73 topological Tarjan SCCs. Opens `VocabularyProofsEnums`
   and `VocabularyProofsBindingLookups`; `.fsti` exports `val rt_*` specifications only.
5. **`VocabularyProofs`** (`.fsti`/`.fst`) — Section 3 `node` / `vkind` / `r_state_behaviour` /
   `rt_items_l_node` round-trip SCCs (15 standalone non-recursive kind lemmas + the 9-function
   `node` mutual cycle) plus Section 4 `dec_node_total`. Opens `VocabularyProofsEnums`,
   `VocabularyProofsNodeLookups`, and `VocabularyProofsBindings`; `.fsti` exports `val rt_node`,
   `val rt_vkind`, `val rt_r_state_behaviour`, `val rt_items_l_node`, and `val dec_node_total`.

`Proofs.Vocabulary` asserts byte-identity of all eleven generated files against `--emit-fstar`,
verifies 100% theorem-specification preservation against `FStarTarget.proofsModuleFrom` (619/619
declarations), checks zero `admit`/`assume` tokens, and confirms that no `.fsti` leaks an `sk_*`
helper or a concrete `let` body.

## Running it

- **`-Runs N` is N cold-cache verifications of every model**, with every SMT query proved three
  times over varying seeds (`--quake 3`) and every `assume` / `admit` reported as an error. **CI
  runs ONE** (declared on the ladder's `proof-leg` row); a developer wanting the kit's three-run
  reproducibility claim runs `-Runs 3` by hand (~13 minutes sequential, ~8 minutes with `-Parallel`).
- **Default sequential kit execution vs `-Parallel`.** By default (`check.ps1 -Leg vocabulary`),
  `check.ps1` delegates all modules in topological order to the unmodified `kit/check-proof-leg.ps1`,
  which enforces single-writer cache provenance (`Assert-CacheProvenance`), two-way `modules.json`
  budget reporting, and the cached-read gate in a per-invocation cache (`proofs/obj/cache-<pid>`).
  Passing `-Parallel` checks the shared prefix (`Twin` -> `WireDecode` -> `Vocabulary` ->
  `VocabularyProofsEnums`) once, forks two isolated branch caches to verify the independent chains
  `VocabularyProofsBindingLookups -> VocabularyProofsBindings` and `VocabularyProofsNodeLookups`
  concurrently with two F\* workers, and joins their `.fsti.checked` artefacts for `VocabularyProofs`.
- **Each module is measured against a budget and a CACHED-READ THRESHOLD** declared in
  `modules.json`. An overshoot is a warning: prover time varies by machine and by load, so a budget
  is a smoke detector. A module whose recorded fastest cold check is long but which verifies under
  the threshold **fails the leg on the spot** as a probable cached read.

### What it costs, measured

Cold-cache verification on the pinned prover (`F* v2026.09.06`, `Z3 4.13.3`, `--z3rlimit 40 --quake 3
--report_assumes error`), every query 3/3 under `--quake`, zero `admit`/`assume`:

| module | pre-split (`fuaran#1754`) | post-split sequential (`check.ps1`) | post-split `-Parallel` | budget (`modules.json`) |
|---|---|---|---|---|
| `Twin` (kit shared) | 0 s | 0 s | 0 s | 20 s |
| `WireDecode` (kit model) | 17 s | 20 s | 16 s | 40 s |
| `Vocabulary` (20 of 46 kinds) | 94 s | 67 s | 55 s | 190 s |
| `VocabularyProofsEnums` | _(in monolith)_ | **1 s** | **1 s** | 20 s |
| `VocabularyProofsBindingLookups` | _(in monolith)_ | **51 s** | **39 s** | 110 s |
| `VocabularyProofsNodeLookups` | _(in monolith)_ | **59 s** | **44 s** | 120 s |
| `VocabularyProofsBindings` | _(in monolith)_ | **30 s** | **20 s** | 60 s |
| `VocabularyProofs` | **5,040 s** (90.6 GB committed) | **24 s** | **20 s** | 50 s |
| **Proof modules subtotal (5 pairs)** | **5,040 s** (1 h 24 m) | **165 s** (2 m 45 s, **30.5×**) | **124 s** (wall **~80 s**) | — |
| **Full vocabulary leg + host suite** | ~5,151 s | **257.6 s** (4 m 18 s) | **162.3 s** (2 m 42 s) | — |

**Incremental single-module verification:** with upstream `.checked` / `.fsti.checked` artefacts
cached and `VocabularyProofs.fst.checked` absent, re-verifying `VocabularyProofs.fst` from source
(`--quake 3 --report_assumes error`) completes in **21.5 s** (**234×** faster than the 5,040 s
monolith); warm `.checked` read-back of an unchanged `VocabularyProofs.fst` takes **0.29 s**.

**Historical baseline note (`fuaran#1754`, 2026-09-15).** Before Phase 3040, the monolithic
`VocabularyProofs.fst` peaked at **90.6 GB committed** (7.2 GB resident) on a 31.5 GB machine, so
most of its 5,040 s was paging, and emitted at a **one-kind** selection it still carried **318** of
its 682 lemma heads because of the node envelope's conditional members:

| kinds selected (Phase 1754 measurement) | lemma heads | proof script |
|---|---|---|
| 1 | 318 | 237 KB |
| 3 | 338 | 250 KB |
| 5 | 348 | 254 KB |
| 20 (`proofKinds`, adopted) | 682 | 573 KB |
| 42 (exhaustive expressible) | 71,722 | 114 MB |

Replacing Phase 168's 2^*k* presence-pattern split with `fuaran-core#182`'s linear presence lookups
(`2k + r'` lemmas) and Phase 3040's five-module `.fsti`/`.fst` SCC stratification under `--fuel 1`
eliminates both the paging cliff and the monolithic re-verification cost.

## The program models — a second leg (fuaran#2012)

The UI adapters of the bounded program core (`src/Fuaran.UI.Program`, `src/Fuaran.UI.Program.Server`)
moved here from the program repository, and the two proof claims ABOUT them moved with them:
`model-agrees-with-shipped-code` (the bounded fold over the UI witness's fourteen arms) and
`budget-model-agrees-with-shipped-code` (the UI witness's weighing and the bounded driver's G2 gate).
Their models are that repository's, and since Phase 2383 they arrive the way the kit does: as ONE
release asset of the program repository, `proofs-program-<version>.tar`, pinned by sha256 in
`proofs-program.json` and verified by `check.ps1` before the leg runs (or taken from the local file
`-ProgramAsset` / `FUARAN_PROOFS_PROGRAM_ASSET` names — the offline path, built from a checkout of
that repository with its `proofs/check.ps1 -AssetOnly -AssetOutDir <dir>`, and verified all the same).
Nothing of it is a copy. `check.ps1 -Leg program` opens `BoundedFold` and `Budget` read-only from the
asset's `models/` (`-ModelDirs`) and re-checks them on this repository's pin (at the program
repository's `z3rlimit`, 60), re-extracts them and byte-diffs each extraction against the committed
oracle, then runs the two differential families in `src/Fuaran.UI.Program.Parity.Tests` beside the
adapter. The runtime floor and the five extractions the differentials compile ARE committed, under
`program/oracle/`, because an oracle project compiles nothing outside its directory; the leg holds
every one of them byte-identical to the asset's `oracle/` (`-FloorDir`), red on any difference and
rewritten under `-Extract`, so they cannot drift either. Its cost declarations are
`program/modules.json`. Three of those extractions (Staging, EffectGate, Undo) carry claims hosted in
the program repository, whose leg holds them to a fresh extraction; they are compiled here only for
the server UI suite's differentials at the UI witness. Moving to a newer program release is moving the
pin's four values, then `check.ps1 -Leg program -Extract` and a cold run.

## What is not here, and why

**No oracle project for the three models above, and no extracted F\# of them.** An oracle exists so a differential can run the
extracted model beside the **production** code over the same inputs. None of the three models has
production code on this side to run beside — `WireDecode` models combinators this repository does
not ship, and the generated pair models a decoder a generator emits into a consuming host rather
than one any package here contains. Extracting them anyway would commit generated F\# that nothing
compiles, calls or compares, which is what an oracle is meant to be the opposite of. All three are
therefore `$proofOnly` in `check.ps1`.

The exemption is narrow and it is not a hole: what an extraction diff buys for an extracted model —
*the artefact is the model, byte for byte* — the generated pair gets from the **generation diff**
one level further up, and `WireDecode` gets from the kit asset, whose sha256 the pin verifies.

No runtime floor and no oracle project are carried. They used to be, declared as copies so they
would be current the day a model with production code beside it landed; since the kit is a pinned
asset, the floor and the oracle template are IN the asset, current by construction, and that day's
work is to write them out of it (`-Extract` writes the floor beside the oracle project the leg then
holds to the asset).

## The files

| File | What it is |
|---|---|
| `check.ps1` | The caller: this repository's three declarations — the models, the extraction exemption, the host families — plus `-Parallel` DAG execution and kit resolution. The engine is `kit/check-proof-leg.ps1` in the asset. |
| `proofs-kit.json` | The kit pin: the release asset of the kit's repository this leg runs, and its sha256. The asset carries the engine, the templates, the prover pin and the models opened here (`Twin`, `WireDecode`). |
| `Vocabulary.fst` | **GENERATED** from `src/Fuaran.UI.Idl/idl.json`: the vocabulary's types, its discriminated encoder, its tag-dispatch decoder. |
| `VocabularyProofsEnums.fsti` / `.fst` | **GENERATED**: Section 1 closed string enum round-trip interface and proofs (`rt_e_*`). |
| `VocabularyProofsBindingLookups.fsti` / `.fst` | **GENERATED**: non-`node` Section 2 presence lookup interface (`lk_*`, `rv_*`; `sk_*` hidden) and proofs. |
| `VocabularyProofsNodeLookups.fsti` / `.fst` | **GENERATED**: `node` / `vkind` / `r_state_behaviour` Section 2 presence lookup interface (`lk_*`, `rv_*`; `sk_*` hidden) and proofs. |
| `VocabularyProofsBindings.fsti` / `.fst` | **GENERATED**: stratified non-`node` Section 3 round-trip interface and proofs (`rt_*`). |
| `VocabularyProofs.fsti` / `.fst` | **GENERATED**: top-level `node` mutual round-trip SCC (`rt_node`) and decoder totality (`dec_node_total`). |
| `modules.json` | What the leg costs, per module: the budget (a smoke detector), with its seeding rule, and the one cached-read threshold (a gate). |
| `proofs-program.json` | The program pin (Phase 2383): the program repository's release asset this leg's second half runs, and its sha256. The asset carries the models opened here (`BoundedFold`, `Budget`), the runtime floor and the extractions. |
| `program/` | The program models' leg (fuaran#2012): the committed runtime floor and extractions the oracle project compiles (`program/oracle/`), each held to the program asset's bytes, and `program/modules.json`. No model is here: they are opened from the asset. |
| `../proofs.json` | The claims ladder. Checked against this tree by `Proofs.Ladder`. |

### One template is deliberately not carried

`templates/proofs.json`, the claims-ladder template, is **not** copied into this repository and has
no `copies.json` record. It is not a judgement about the template: the estate's `proofs` registry
walks **any** `proofs.json` under the workspace root, so a verbatim copy of the template inside an
adopter is read as a claims ladder and reports a phantom repository `<Your-Repo>` with two
`RM-PROOF-EVIDENCE-MISSING` warnings — a `proved` row citing `proofs/<Model>.fst` and a `policy` row
citing `proofs/README.md`, neither of which exists — on every estate sweep, for ever. Measured
2026-09-15: `roadmapctl proofs <workspace-root>` reports exactly that pair today, from the kit's own
copy, and an adopter carrying a second copy doubles it.

The template's content is preserved where it belongs — in this repository's own `../proofs.json`,
which was cut from it and which keeps its `$levels` block verbatim, since the CLOSED level set is
the part a ladder must not widen. The finding belongs to the kit rather than to this adopter, and
is reported upward as such: the fix is on the kit's side (a name the registry does not walk, or a
marker the registry skips), not a local workaround here.

## Regenerating

```powershell
dotnet run --project src/Fuaran.UI.Idl.Tests -- --emit-fstar
```

The one sanctioned write path for `Vocabulary.fst` and the five `VocabularyProofs*` `.fsti`/`.fst`
pairs. All eleven files are committed, and the `Proofs.Vocabulary` family holds each to a fresh
generation from the committed `idl.json` — a vocabulary that moves without a regeneration is
**vocabulary drift**, and that family is where it is named. Do not hand-edit any generated file; a
hand edit that happens to verify is a theorem about a document this repository does not send.
