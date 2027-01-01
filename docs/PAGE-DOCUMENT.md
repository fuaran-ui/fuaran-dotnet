# The page document

A **page document** is a stored page: a Fuaran UI tree, a sidecar of the **requests** its data sources name,
and the **provenance** of the document. A host stores it, verifies it and renders it without compiling
anything, because every number the page shows comes from a request the host resolves at render, never from
the tree. Beside it sits a derived **demanded document** — what the page can ever reach — which a signer signs
and a verifier recomputes.

The normative text is the specification's §32 (`WIRE_FORMAT.md` in the specification repository), and its
`page-document/` corpus family is the executable specification. This page is the .NET surface.

Phase 2522. Package `Fuaran.UI`; FSharp.Core, `Fuaran.Core.*`, `Fuaran.Compute.DataFrame` and
`Fuaran.Program.Bounded`; Fable-clean.

## The document

```fsharp
type PageRequest = { Kind: string; Payload: JVal; DependsOn: string list }
type PageProvenance = { SeededFrom: string option; OpsHeads: Map<string, string>; Author: string; At: string }
type PageDocument = { Tree: Node<obj>; Requests: Map<string, PageRequest>; Provenance: PageProvenance }
```

A data-bearing node names a request by binding its source as a `Binding.Query` on the request's key:

```json
{ "id": "revenue-today", "kind": { "$type": "Metric", "label": "Revenue today",
                                    "value": { "$type": "Query", "name": "revenue-today" } } }
```

| Call | What it does |
|---|---|
| `PageDocument.decode json` | Reads a document: one version, every undeclared member refused, each declared request kind's fields checked, then the binding rule. `Error (PageRefusal.Malformed e)` carries Core's `DecodeError` (code + path); `Error (PageRefusal.Unbound defects)` names every `DanglingRequestKey` (a query naming no request) and `UnnamedRequest` (a request no query names). |
| `PageDocument.encode doc` | The canonical bytes (`Rendering.CrossHost`). A canonical document round-trips byte-identically. |
| `PageDocument.validate doc` | What `decode` would refuse, for a document built in code. |
| `PageDocument.parameterDependents doc` | Parameter name to the request keys whose `dependsOn` names it — the map a selector change re-resolves by. |
| `PageDocument.treeHash` / `requestsHash` | The two `sha256:` content addresses a signature binds. |
| `PageRequest.reach request` | What a request of a declared kind reads: `presentation` (`tableId`, `metrics`, optional `subjectLevel`) and `pipeline` (`tableId`, `metrics`, `pipeline`). `Ok None` for any other kind, which is carried and never read. |

## The demanded projection

```fsharp
DemandedPage.ofDocument : PageDocument -> Result<DemandedPage, PageRefusal>
DemandedPage.check      : coverage: DemandedPage -> demanded: DemandedPage -> Result<unit, DemandedPage>
```

`ofDocument` derives the tables, metrics and subject levels the requests read, the pipeline verbs they run,
the node kinds the tree uses, the capabilities (`Mount` tags, `Invoke` ids) and endpoints (`Call`) the tree
names, and the request kinds the sidecar holds. `encode` / `decode` are its canonical wire form. `check` holds
a page to a host's declared coverage, itself written as a demanded document, and answers the **excess** in the
same vocabulary — every table, metric, level, verb, kind, capability, endpoint and request kind beyond it.

## Signing and verifying

```fsharp
SignedPage.sign   : IAttestationSink -> PageDocument -> Result<SignedPage, PageSignRefusal>
SignedPage.verify : ClaimVerifier<'Key> -> 'Key option -> PageDocument -> SignedPage
                    -> Async<Result<VerifiedPage, PageVerifyRefusal>>
```

The pattern is the bounded program core's signed envelope (`Fuaran.Program.Bounded.SignedEnvelope`), consumed
as a package: the signature is over a canonical preimage of (tree hash, requests hash, demanded bytes), made
through `Fuaran.Core.IAttestationSink`, and verification **recomputes** the demanded document from the page
before it checks the signature over the preimage it computed. The refusals are named apart: `NoKey` (a verify
with no key refuses), `ForeignKey`, `InvalidDocument`, `PageRulesBroken`, `Drift` (the excess and the
shortfall, each a demanded document) and `BadSignature` (carried and recomputed hashes beside each other).

The signature does not cover the provenance, and it does not say the reach is acceptable — that is
`DemandedPage.check`'s question. `SignedPage.refusalName` gives a refusal's §32.5 name, the token a report and
a corpus vector use.

### The published verifier — in the browser too (Phase 2570)

```fsharp
UiWitness.ecdsaP256 : ClaimVerifier<KeyDirectoryEntry>      // package Fuaran.UI.Program
```

A host verifying a stored page names this and writes no crypto: `SignedPage.verify UiWitness.ecdsaP256 (Some
entry) doc signed`, with `entry` the signer's `KeyDirectoryEntry` from the host's own key directory. It is
`UiWitness.claimVerifier EcdsaP256.claimVerifier` (`Fuaran.UI.OpStream.Abstractions`), and it is ONE name on
both pipelines: on .NET `EcdsaP256` is the BCL provider, which also signs; under Fable it is a WebCrypto verifier
(`crypto.subtle.importKey("spki", …)` + `verify`) over the same base64 SPKI public half and the same base64
IEEE P1363 signature, and it never signs. Both refuse a key on any curve but P-256, and malformed key or
signature bytes, as a `BadSignature`.

**The asynchronous form — no new one.** WebCrypto's verify is a promise, and every seam it sits behind was
already asynchronous: `ClaimVerifier.Verify` and `IClaimSignatureVerifier.VerifyClaim` answer `Async<bool>`, and
`SignedPage.verify` answers an `Async`. The promise is awaited inside the provider, so the .NET provider is
unchanged and a host's stored view awaits `SignedPage.verify` exactly as it did; there is no synchronous browser
form, and none is needed.

## The page rules

`PreEmitValidate.validatePage options requestKeys tree` is the validator's page-document mode: the ordinary
walk, then two rules over the data-bearing slots (`Chart.source`, `DataGrid.source` / `rowTotal` /
`staticRows`, `Metric.value` / `trend` / comparison values, `Sparkline.source`):

- **FUARAN166** — the slot is not a `Binding.Query` naming a request in the sidecar.
- **FUARAN167** — the slot carries inline data (a `Static` with a value, or `staticRows`).

`pageRuleDefects` runs the two rules alone. `PageDocument.ruleDefects doc` runs them and then the projection
rules (below) over a whole document; `SignedPage.sign` refuses a page that breaks either, `SignedPage.verify`
refuses to load one, and the layers fold refuses a prefix that does.

Inside a page, a `Query`'s `dependsOn` names page parameters — state keys and filter names alike — so the
page-document mode does not raise the ordinary walk's FUARAN075 for a name there (Phase 3014). The ordinary
walk keeps the rule.

## Projections and answer disclosure (Phase 3014, Phase 3368, Phase 3369)

A chart card states values of the rows it draws — a headline total and its change, a legend, a change table, a
dated label — together with what its data left out (dynamic chart marks, disclosure notes, and whether anything
was withheld or missing). A host's answer (`ResolvedSource`) carries `Complete: bool`, `Marks: ChartAnnotation list`
and `Notes: string list` beside `Value` and `Schema`, held per source in `BindingSources.SourceAccounts`
(`SourceAccount.complete` when absent). Any `Chart` whose `source` is a `Binding.Query` on a request draws that
request's `Marks` appended in order after any authored `ChartSpec.Annotations` on both client and server
(`BindingResolver.withSourceMarks`), with no change to `ChartSpec`'s wire form.

A stored page states derived figures, notes and completeness predicates as **projections** — requests of the
declared kind `projection`, read by a node with a `Binding.Query` on the key like any other source:

```json
"change": { "kind": "projection",
  "payload": { "kind": "difference", "source": "comparison", "node": "store-comparison",
               "from": { "series": 0 }, "to": { "series": 1 }, "relative": true } }
"headline-label": { "kind": "projection",
  "payload": { "kind": "pipeline", "output": "text", "source": "trend",
               "steps": [ { "$type": "filter", "pred": { "$type": "not", "expr": { "$type": "isNull", "expr": { "$type": "col", "name": "x" } } } },
                          { "$type": "groupBy", "aggs": [ { "fn": "max", "name": "day", "of": "x" } ], "keys": [] },
                          { "$type": "derive", "expr": { "$type": "apply", "args": [ { "$type": "lit", "cell": { "$type": "Str", "value": "All sites, " } }, { "$type": "col", "name": "day" } ], "fn": "concat" }, "name": "label" },
                          { "$type": "project", "columns": [ [ "label", "label" ] ] } ] } }
"is-complete": { "kind": "projection",
  "payload": { "kind": "complete", "source": "comparison" } }
"has-notes": { "kind": "projection",
  "payload": { "kind": "notes", "output": "boolean", "source": "comparison" } }
"disclosure-notes": { "kind": "projection",
  "payload": { "kind": "notes", "output": "text", "source": "comparison" } }
```

`kind` is `sum`, `distinct`, `difference` (Phase 3014), `pipeline` (Phase 3368), `notes` or `complete`
(Phase 3369), and `source` is the non-projection request whose resolved answer it reads:

- **`sum`, `distinct`, `difference`** name `node` — the `Chart` that draws `source`'s rows — and address columns
  as a `field` the chart names or a `series` by 0-based position in the order the chart draws them
  (`ChartSeries.derivedIn` when its `yFields` is empty). When `source` has `Complete = false`, `sum` still checks
  its column and present numeric cells and then answers `Cell.Null` (`NotResolved` in `Metric`) rather than a
  partial total. Their rules are **FUARAN181** (the node is not a chart bound to the source), **FUARAN182** (a
  column the chart does not declare) and **FUARAN183** (a number read off the chart's `xField`).
- **`pipeline`** is read through no chart (`PageProjection.Node = None`): it offers `source`'s rows under the
  fixed four-column input schema `(x: string, series: string, position: int, value: float)` regardless of what
  the data calls its series, runs one to `MaxSteps = 64` single-source relational `Transform` steps (`define`,
  `derive`, `distinct`, `filter`, `groupBy`, `limit`, `pivot`, `project`, `sort`, `unpivot`, `window`) under the
  tier's deterministic budget (`MaxRows = 50_000` unpivoted rows, `MaxRowSteps = 500_000`), and reads the result
  as `"table"` (`Row list`, empty `[]`), `"number"` (1×1 `float`, or `Cell.Null` when empty or when `source` has
  `Complete = false`, so a partial aggregate is never stated as a complete figure) or `"text"` (1×1 `string`, or
  `Cell.Null` when empty). Its step `$type`s join `DemandedPage.Verbs`, and its rules are **FUARAN220**
  (`source` is not a non-projection request in `requests`), **FUARAN221** (a step outside the admitted set) and
  **FUARAN222** (`steps` over 64).
- **`notes` and `complete`** are read through no chart (`PageProjection.Node = None`) and add nothing to
  `DemandedPage.Verbs`: `notes` projects `source`'s `Notes` verbatim as `"table"` (`{"note": <string>}` rows for
  `DataGrid`, `[]` when empty), `"text"` (newline-joined string for `TextSource.Bound` slots, `Cell.Null` when
  empty) or `"boolean"` (`not (List.isEmpty Notes)` for `Node.Visible`), and `complete` projects `Complete`
  (`not Complete` when `negate: true`) as a `bool` for `Node.Visible`. Their rule is **FUARAN225** (`source` is
  not a non-projection request in `requests`).

All seven rules live in `PreEmitValidate.projectionDefects`.

```fsharp
PageDocument.project        : (obj -> Result<Row list * string list, string>) -> Derivation.PipelineEvaluator
                              -> PageDocument -> BindingSources -> SourceOutcome list
PageDocument.reResolve      : (obj -> Result<Row list * string list, string>) -> Derivation.PipelineEvaluator
                              -> SourceResolver -> (string -> Schema -> string list)
                              -> PageDocument -> BindingSources -> ParameterChange list -> SourceOutcome list
PageDocument.reResolveAsync : (obj -> Result<Row list * string list, string>) -> Derivation.PipelineEvaluator
                              -> SourceResolverAsync -> (string -> Schema -> string list)
                              -> PageDocument -> BindingSources -> ParameterChange list -> Async<SourceOutcome list>
```

The host folds its initial request answers into `BindingSources` (`BindingSources.applyOutcomes`), hands `project`
the reading of a stored result and the pipeline evaluator (so `Fuaran.UI` core holds no evaluator dependency,
Phase 2539), and folds the projection outcomes into its sources with `BindingSources.applyOutcomes`. `reResolve`
and `reResolveAsync` ask the host again for the requests a parameter change reaches, atomically replacing rows,
marks, notes and completeness (or clearing `SourceAccounts` on `SourceRefusal`), and then recompute their
projections; a refused source refuses each of its projections by key, and an empty or incomplete scalar total
stores `Cell.Null` so any prior value is replaced and scalar slots read `NotResolved` absence. No host is asked
for a projection. The normative text is `WIRE_FORMAT.md` §32.10, and the decisions `docs/DECISIONS.md` D68, D111
and D113.

**The reading, evaluator and chart-mark adapters are published (Phase 3236, Phase 3368, Phase 3369)**, in
`Fuaran.UI.Renderer.Core`, so a host writes none of its own:

```fsharp
BindingResolver.resultRows              : obj -> Result<Row list * string list, string>
BindingResolver.pagePipelineEvaluator   : Derivation.PipelineEvaluator
BindingResolver.pagePipelineEvaluatorFor : BindingSources -> Derivation.PipelineEvaluator
BindingResolver.withSourceMarks         : BindingSources -> ChartSpec<'Msg> -> ChartSpec<'Msg>

PageDocument.project BindingResolver.resultRows BindingResolver.pagePipelineEvaluator doc sources
```

`resultRows` is the reading a chart takes of the same result, so a projection's `series` position names the
series the chart draws. A table's rows (`BindingResolver.TableRows`, Phase 2976 — `TableRows.OfTable` over a
table) state the schema's column order; any other sequence of rows states none, and its series are Ordinal. A
result that is not rows — no value, a table not read as rows, a scalar or text, a sequence with a member that is
not a row — is refused with the reason, and its projections are refused naming the source; it is never read as
empty. An empty sequence is rows: none. `pagePipelineEvaluator` and `pagePipelineEvaluatorFor` route through
`BindingResolver.IComputeEvaluator` (Phase 3359, D110): pre-wired synchronously on `.NET` and SSR, and supplied
in Fable browsers by awaiting `Fuaran.UI.Renderer.ComputeHost.preload ()` when `DemandedPage.Verbs` is non-empty
(or pre-registering synchronously via `ComputeHost.register` / `BindingResolver.withComputeEvaluator`), so pages
with no `pipeline` projection never load the evaluator chunk and `Fuaran.UI` and `Fuaran.UI.Renderer.Core` emit
zero static evaluator imports.

### The rules at apply (Phase 2552)

```fsharp
Apply.PageDocument.applyOps : TreeOp<obj> list -> PageDocument -> Result<PageDocument, PageApplyRefusal>  // Fuaran.UI.Ops
```

An op applied to a stored page's tree could still give a data-bearing node inline rows, point it at state or a
static value, or remove the node that named a request. `applyOps` applies the ops in order through `Apply.apply`
and, after every op, re-runs the page rules (`pageRuleDefects`) and the binding rule (`PageDocument.defects`) over
the result. The first op that breaks one refuses the whole call with the document unchanged:

- `RulesBroken (index, breaches)` — op `index` applied and the page it left breaks a rule; every breach, the
  page rules in walk order and then the binding rule, each a `PageRuleBreach` naming its `PageRule`
  (`PageSourceNotRequest` FUARAN166, `PageInlineRows` FUARAN167, `DanglingRequestKey`, `UnnamedRequest`).
- `OpRefused (index, error)` — the tree engine refused op `index`; the engine's own `ApplyError`.
- `PageInvalid breaches` — the page handed in already breaks a rule; nothing was applied.

`ErrorRender.renderPageBreach op breach` renders a breach as the §4d envelope, its code the rule's name and its
hint the repair naming the rule (`docs/ERROR_CODES.md`). The rules re-run are the page's own, not the whole
`validatePage` mode, whose ordinary walk judges more than a page rests on. Only tree ops pass through here, so
a node that names a request cannot be removed alone: remove it and its request together, as a page layer does
(`RemoveRequest`). A tree that is not a page goes through `Apply.apply` exactly as before. The normative text is
`WIRE_FORMAT.md` §32.9.

## Typing each source against its request

`QueryBinding.checkSources schemas tree` holds every query-bound reference to the resolved schema of the query
that sources it — a chart's axis and series to its `Source` request, a scalar sink to its own — so a host that
resolved each request once checks the whole page in one call. A reference whose request has no schema in the
map is not judged; an unresolved request is the host's refusal to render that source.

## Layers

A stored page is seen through layers: a platform default, a team's arrangement over it, an individual's over
that. `PageLayer` (in `Fuaran.UI.OpStream.Abstractions`) is a named op list with its principal; each op is a
tree op or one of three sidecar ops, `SetRequest`, `RemoveRequest` and `SetParameterDefault`.
`PageLayers.encode` / `decode` are the canonical codec (`{"kind":"pageLayers","version":1,"layers":[...]}`),
and `PageLayers.head` is a layer's `sha256:` address.

`PageDocument.foldLayers layers base` folds them in list order, platform before team before individual:

- **Conflicts are held, not applied.** A later layer's op that contradicts an earlier layer's act — moving a
  node or reordering a parent again, addressing a node an earlier layer removed, removing a request an earlier
  layer removed, or removing a request a node placed by the base or an earlier layer still names — does not
  apply, and is reported as a `LayerConflict` naming both layers and the node or key. The fold continues.
  Re-stating a value (a retitle, a request replaced, a default changed) is what a layer is for, not a conflict.
- **Every prefix is a page.** The base and each layer's result are held to the rules a page is signed under:
  the binding rule (`PageDocument.validate`) and the page rules (`PreEmitValidate.pageRuleDefects`). The first
  prefix that breaks one refuses the fold, naming the layer; so does a layer out of principal order, a layer
  named twice, and an op its own layer cannot apply (`FoldRefusal`).
- **Provenance records each layer's head** in `opsHeads` under its name; the rest is the base's.

`SetParameterDefault name value` sets the default of every `State` binding on `name` and every `Filter`
binding on `name`; a `Switch` reading the key through `stateKey` is written out in full. The fold is pure and
Fable-portable, and law 16 of `tests/fable-laws` folds every corpus vector on both pipelines. The normative
text is `WIRE_FORMAT.md` §36.

## Introspection (Phase 2554)

`Fuaran.UI.AiTools.Tools` exposes `fuaran.getPageDocument` (`PageDocumentToolName`, `pageDocumentDescription`,
`pageDocumentInputSchema`, typed `getPageDocument`, and JSON-argument `pageDocument`) over a mounted `PageDocument`:

- **Request map** (`requests`): each sidecar entry by key with its `kind`, canonical `payload`, and `dependsOn` list.
- **Parameter dependents** (`parameterDependents`): `PageDocument.parameterDependents doc` (parameter name to the request
  keys whose `dependsOn` names it).
- **Demanded document** (`demanded`): `DemandedPage.ofDocument doc` in its canonical JSON form.
- **Verification state** (`verification`): `PageVerificationState` (`Unverified`, `Verified(keyId, treeHash, requestsHash)`,
  or `Refused(code, detail)` via `verificationStateOf`).

The tool is default-deny by shape (`additionalProperties: false`, optional `include` filter over `requests`,
`parameterDependents`, `demanded`, `verification`) and never returns resolved query rows. In `BindingProbe`, a
`Fuaran.UI.SourceRefusal` stored in `BindingSources.QueryResults` surfaces as `BindingErrorCode.SourceRefusal` carrying
the source name and reason rather than `AccessorThrew`.

## Corpus

`page-document/page-document-vectors.json` in the specification repository is emitted by
`src/Fuaran.UI.Tests/PageDocumentTests.fs` (`FUARAN_REGEN=1`, with `FUARAN_WIRE_FIXTURES` naming the corpus)
and compared byte for byte on every run. Its `applyAccept` / `applyReject` vectors are op lists the page-aware
apply admits and refuses, computed through `Apply.PageDocument.applyOps`. Its `validate` vectors are pages the whole
validator mode passes, and its `project` vectors (Phase 3014) the projection page's values over resolved rows,
computed through `PageDocument.project`; its `rules` vectors include the projection rules.

`page-layers/page-layers-vectors.json` is emitted the same way by `src/Fuaran.UI.Tests/PageLayersTests.fs`:
folds that hold nothing, folds that hold conflicting ops, and refused folds.

`attestation/page-corpus.json` holds pages the .NET provider signed, beside the refusals any verifier must name
(no key, a foreign key, drift, a moved tree, a forged signature, an impostor key, a key on another curve). ECDSA
signatures are not deterministic and the signing key is discarded, so the file is checked semantically by the
same suite and re-signed under `FUARAN_REGEN=1` only when that check fails. The browser pipeline runs it too:
law 10 of `tests/fable-laws` verifies every vector through `UiWitness.ecdsaP256` on .NET and under Node's
WebCrypto, and the stage byte-compares the two runs' verdict lines. The file records that coverage in its own
`coverage` member; like the other two attestation corpus files it is read by name and sits outside the root
`manifest.json` (§26.7), so no other host is obliged to it until it adopts.
