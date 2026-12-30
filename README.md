# Fuaran (language tier)

[![CI](https://github.com/fuaran-ui/fuaran-dotnet/actions/workflows/ci.yml/badge.svg)](https://github.com/fuaran-ui/fuaran-dotnet/actions/workflows/ci.yml) [![NuGet](https://img.shields.io/nuget/v/Fuaran.UI.svg)](https://www.nuget.org/packages/Fuaran.UI) [![License: Apache-2.0](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](LICENSE)

The Fuaran language tier: a typed UI tree, smart constructors, renderer, apply engine, validator, op-stream persistence, layout observability, and op-apply telemetry — all shipped as the `Fuaran.UI.*` NuGet package set.

This is the OSS-target language tier, licensed Apache-2.0.

## Safety by construction

A model that emits React ships code, and a model that emits HTML ships markup. A `Fuaran.UI`
emission is neither: it is a value over a closed vocabulary, decoded and validated before anything
renders. The properties below are the ones this package set is prepared to be held to, each recorded
where a reader can check it rather than asserted here.

| Property | Recorded in |
|---|---|
| Every string the renderer puts into an attribute, a URL prop or a raw-HTML sink has a posture stated seam by seam | [`SANITIZATION.md`](SANITIZATION.md) |
| A wire-shape violation is a typed refusal carrying a stable code and a path, never a throw | wire format §6 ([specification](https://fuaran-ui.io/guide/wire-format)) |
| A structurally unbounded payload is refused as `LIMIT_EXCEEDED` on the way down rather than walked | wire format §21; `Fuaran.UI.WireLimits` |
| A URL-valued slot takes an allowlisted scheme or nothing, and the protocol-relative spellings are rejected | wire format §19; [`Sanitize.fs`](src/Fuaran.UI.Renderer.Core/Sanitize.fs) |
| Interactive dispatch fails closed: every shipped runtime denies until the host grants, and the permissive posture is reached by name | [`STABILITY.md`](STABILITY.md) 0.14.0; [migration](docs/migrations/782-default-deny-dispatch-gate.md) |
| A decoded `Mount` guest and a custom renderer are scoped by the host, never by the tree that names them | [`STABILITY.md`](STABILITY.md) 0.15.0; [migration](docs/migrations/783-mount-custom-renderer-isolation.md) |

Two qualifications, because a safety claim with no stated edge is not worth much.

The table describes this tier. The wire format is language-neutral and §19 and §21 are obligations on
every conformant host, but adoption is per host and the specification records where each one stands:
§21.5 records the F# host as enforcing every resource limit and the four remaining hosts as having
since adopted them. A tree vetted here is not thereby vetted elsewhere.

Some surfaces are the host's by design, and are written down as such rather than quietly counted as
covered. A registered custom renderer's output is not policed (see "Custom-renderer trust boundary"
in `SANITIZATION.md`); Content Security Policy belongs to the application; and `sanitizeMarkdownHtml`
is a floor over the renderer's own escaped-by-construction output, not a general-purpose HTML
sanitiser.

What this buys is narrow and worth stating exactly. Cross-site scripting has headed MITRE's CWE Top
25 for two consecutive years, and it is the class generative UI multiplies, because a model emitting
markup is an author whose output nobody reads before it runs. This package removes that class at
the language rather than at each sink: the payload cannot be written down. It removes nothing else.
Stolen credentials, mis-scoped roles and poisoned dependencies cause most breaches and belong to the
host, so a `Fuaran.UI` tree secures an interface, not a site.

Reporting a suspected vulnerability: [`SECURITY.md`](SECURITY.md). The reasoning behind the posture:
[default-deny by shape](https://fuaran-ui.io/discussion/default-deny-by-shape); the proportion of
real attacks it removes, with sources:
[inexpressible, not sanitised](https://fuaran-ui.io/discussion/inexpressible-not-sanitised).

## Versions a consumer pins against

| Contract | Version | Where |
|---|---|---|
| **Wire-format profile** | `core@1.0` | the canonical JSON tree/op format — [`WIRE_FORMAT.md`](../wire-format-fixtures/WIRE_FORMAT.md) §15 (negotiation) + §16 (lenient ingest). The F# constant is `Fuaran.Core.Wire.Versioning.Profile.coreV1`; a conformant TS/Python host speaks the same profile. |
| **Op-stream chain format** | `v2` | the hash-chain pre-image envelope — `Fuaran.UI.OpStream.Abstractions.StreamEntry.chainFormatVersion`; self-describing (`{"v":2,…}`) and cross-host, see [`STABILITY.md`](STABILITY.md) → "Chain format version". |
| **Package semver** | pre-1.0 | every minor may break until `1.0.0`; pin the exact patch. See [`STABILITY.md`](STABILITY.md). |

Both wire versions are **cross-host contracts** — the F#, TypeScript, and Python hosts encode/decode
byte-identically against the shared [`wire-format-fixtures/`](../wire-format-fixtures) corpus, which is
the parity gate; neither bumps without all hosts + the corpus moving together.

## What ships here

| Package | Role |
|---|---|
| `Fuaran.UI` | Typed tree + smart constructors + Defaults |
| `Fuaran.UI.Renderer` | Fable + React renderer + reference CSS; returns the opaque `RenderedElement`, with no Feliz in its closure |
| `Fuaran.UI.Renderer.Feliz` | Feliz interop for the renderer — `RenderedElement` to and from Feliz's `ReactElement`, and Custom renderers written in Feliz |
| `Fuaran.UI.MVU` | Fuaran UI on the `Fuaran.MVU` runtime — a component whose view is a tree (`TreeView`) mounted with `Live.trees`, no element bridge; `TreeMount.draw` for a host still on the bridge. First in the slot after 0.116.0 (Phase 3175) |
| `Fuaran.UI.Charts` | The chart family: a `ChartSpec` and its rows lowered to an ordinary `Drawing` |
| `Fuaran.UI.Drawing3D` | A 3D scene and a camera lowered to an ordinary `Drawing`; opt-in |
| `Fuaran.UI.Charts3D` | Charts of data with three real axes, over the two above: a surface, a cloud of points, a slice; opt-in |
| `Fuaran.UI.Ops` | Tree-op apply engine |
| `Fuaran.UI.Profiles` | Language-subset profiles — `ProfileDocument`, profile-enforced decode, and compact Draft 2020-12 tool JSON Schema + description generation (ships the draft `publishing` profile) |
| `Fuaran.UI.AiTools` | Runtime introspection |
| `Fuaran.UI.Core.Function` | Hole value-space and effect-class projection onto the `Fuaran.Core` function model, shared by `AiTools` and `Validator` |
| `Fuaran.UI.Validator` | Build-time F# AST walker |
| `Fuaran.UI.OpStream.*` | Op-stream persistence + replay |
| `Fuaran.UI.LayoutObserver.*` | Layout observability |
| `Fuaran.UI.Telemetry.*` | Op-apply telemetry + drift detection |

> The package set was renamed from `Fern.UI.*` to `Fuaran.UI.*` (workspace roadmap Phase 51) — a breaking, major-version-bump change. Historical `Fern@<hash>` references in docs are preserved as accurate records of what shipped under the old name.

## Build

```powershell
dotnet tool restore
dotnet run --project Build.fsproj                 # Format -> Build -> Test
dotnet run --project Build.fsproj -- Pack         # pack to ../local-nuget-feed/
dotnet run --project Build.fsproj -- Check        # full pre-commit gate
```

The `run.ps1` script at the repo root is the universal "drop in and verify" entry point.

The test gate certifies against the shared wire-format corpus, which it reads from a directory named
`wire-format-fixtures` **next to** this repository — clone it there first:

```sh
git clone https://github.com/fuaran-ui/fuaran-ui-specification wire-format-fixtures
git clone https://github.com/fuaran-ui/fuaran-dotnet
cd fuaran-dotnet && pwsh ./run.ps1
```

Without it the corpus-parity suites fail by design ("`wire-format-fixtures/manifest.json` not found") rather
than passing over an absent oracle. The `local` NuGet source in `nuget.config` is an optional developer
shadow feed; it is not needed to build or test from a clean clone.

## Samples

Under [`samples/`](samples/):

| Sample | What it shows |
|---|---|
| `demo`, `catalog` | Browser apps over the renderer: a demo page, and the visual component catalog |
| `apply-demo` | The in-page apply loop: a wire op decoded, gated and applied in the browser |
| `client-program` | A client program on the bounded program core |
| `mvu-children` | A shell on the `Fuaran.MVU` loop with three children, each in its own chunk, loaded on its first visit and placed in the shell's tree by `Fuaran.UI.MVU`'s `Children` functions (Phase 3178) |
| `hydration`, `resume` | Server-rendered markup hydrated, and resumed, in the browser |
| `server-driven`, `giraffe-ssr` | Server-driven interactivity, and server-rendered pages, on ASP.NET |
| `sdk-integration` | A browser client generating through an ASP.NET route that holds the key |
| `getting-started` | A console walk through authoring, editing by ops, replay, safety and AI authoring |
| `csharp-authoring-poc`, `embedded-renderer-csharp`, `embedded-renderer-vb` | Authoring and embedding from C# and Visual Basic |
| `themes` | The default, dark and high-contrast sample themes |

## The proof tier

This repository carries an F\* proof leg over its own wire vocabulary, in [`proofs/`](proofs/).
It proves ONE theorem and its scope is the whole of the care: for every value of every **modelled**
kind of `src/Fuaran.UI.Idl/idl.json`, decoding its encoding returns that value, and every input
reaches exactly one of `Ok` / `Error`. The models are **generated** from that vocabulary by the same
IDL engine that generates the tier's structural layer, and held to a fresh generation on every run,
so a kind added to the vocabulary re-proves itself rather than waiting for a hand-written clause.

**What it does not prove, stated here rather than left to be assumed.** It is not about any host's
decoder — every conformant host ships a hand-written, tuned decoder certified against the shared
wire-format conformance corpus, and neither is evidence about the other. It covers twenty of the
vocabulary's forty-three kinds, for a measured cost reason, with every excluded kind named in the
generated file's own header. And it covers one direction: everything the encoder can produce is read
back exactly, while an independent characterisation of what else the decoder ACCEPTS is a recorded
halt, not a result.

**It is expensive, and the number is worth knowing before you start one.** One cold run is about an
hour and a half, almost all of it in the round-trip script, and it peaked at 90 GB of committed
memory on the machine that measured it — so the leg is a path-filtered CI job of its own rather than
a stage of the ordinary gate, and that job runs one cold verification rather than the three a
cheaper leg would. The cost is the node envelope rather than the kind count: a new optional
`nodeFields` member doubles the emitted presence-pattern family, where a new kind usually costs
about twenty lemmas.

[`proofs/README.md`](proofs/README.md) is the full statement with the measurements,
[`proofs.json`](proofs.json) is the claims ladder in a form a tool can read, and
`pwsh ./proofs/check.ps1` runs the leg. Nothing generated there ships in a package.

## Repository conventions

See [`CLAUDE.md`](CLAUDE.md) for repo conventions (build pipeline, formatting mandate, sample port allocation).

## Stability

See [`STABILITY.md`](STABILITY.md) for the package-by-package stability statement.

## License

See [`LICENSE`](LICENSE).
