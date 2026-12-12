# Fuaran.UI.ThemeManifest

A machine-readable **theme token contract** the AI can *reason against* and the [`Fuaran.UI.StyleObserver`](https://www.nuget.org/packages/Fuaran.UI.StyleObserver) can *verify against*.

The W3C Design Tokens (DTCG) format carries token values + a free-form `$description` — and nothing else: no controlled role vocabulary, no constraints, no verification surface. `ThemeManifest` is **DTCG-compatible** (a vanilla DTCG file decodes cleanly — it is not NIH) **extended** with the two things DTCG lacks:

1. **Role → `ToneVariant` mapping** (`RoleBinding`) — so `Tone.Brand` is *known* to resolve to the manifest's brand token. The dual-field token shape (a quantified value + a semantic tag) borrows SpecifyUI's SPEC representation (`arXiv:2509.07334`).
2. **An invariant block** (`Invariant list`) — contrast floors, colour-usage budgets, motion voice — **soft-weighted** per Draco (`idl.uw.edu/draco`): each invariant carries a `Weight` so violations rank by importance rather than being equally fatal (weight *learning* is a later phase; the slot ships now).

The `UsageBudget` invariant formalises the established **60-30-10 rule** (`blog.logrocket.com/ux-design/60-30-10-rule`) as a per-token `targetPct ± tolerancePct`, rather than inventing a new metric — the check substrate the StyleObserver's area-weighted colour-distribution pass resolves against.

## Shape

```
ThemeManifest = { Meta; Tokens: ManifestToken list; Roles: RoleBinding list; Invariants: Invariant list }
```

- `ManifestToken` — DTCG `$type`/`$value`/`$description` round-trip + the SPEC `Role` tag (carried under `$extensions.fuaran.role`; additional `$extensions.fuaran` metadata keys such as `appearance`, `surface`, `state`, and `mode` are tolerated on decode within `WIRE_FORMAT §21.1` limits without altering `ManifestToken` or `InvariantKind`). `Name` is the dotted path flattened from the DTCG group tree (`"color.brand.base"`).
- `InvariantKind` — `ContrastFloor of role * minRatio` / `UsageBudget of token * targetPct * tolerancePct` / `MotionVoice of MotionBudget`. **Additive-only post-ship** (parallel to `StyleFlag` / `LayoutFlag`).
- `ThemeManifest.resolveRole : ToneVariant -> ThemeManifest -> ManifestToken option` — the lookup the StyleObserver consumes; `resolveNamedRole` is the named-role counterpart.

The manifest is a **host/theme artefact, not part of the `Node` tree** — it travels *alongside* the tree, never inside it, preserving the "semantic, not CSS" tree posture. Fable-portable, on `FSharp.Core` and `Fuaran.Core.Wire` only: `decode` reads through Core's portable JSON reader into Core's `JVal`, and `encode` writes through Core's cross-host canonical renderer (Ordinal-sorted keys, `\u00xx` control escapes, the canonical float layout), so the two run byte-identically under Fable and .NET with no `System.Text.Json` (Phase 2310).

### Parse limits

`decode` is bounded by the wire format's syntactic limits, [WIRE_FORMAT §21.1](https://github.com/fuaran-ui/fuaran-ui-specification/blob/main/WIRE_FORMAT.md#211-the-limits): JSON depth, string length, array and object size, and document bytes, at the values every conformant host reads a document under (the node bounds do not apply; a manifest has no nodes). A manifest is decoded on every host from the same string, so its bounds are the format's, not this package's (Phase 2653). A document past any of them is refused with an `Error` naming the bound and its value, before the part past it is read; it is never a stack overflow. `Decode.limits` and `Decode.readOptions` expose the values this host reads under.

A member `null` reads as the member's absence (its default); a bare or array-element `null` and a repeated member name are refused.

A JSON schema (`theme-manifest.schema.json`) and a neutral example theme (`example-theme.manifest.json`) ship in the package as the machine-readable contract + the canonical fixture.

## Adopting an existing theme (Phase 149)

You don't have to hand-author a manifest. The `Project` module ingests an app's *existing* token surface into a baseline manifest you then enrich with invariants:

- **`Project.projectFromFuaranToneVars css`** — the renderer's semantic `--fuaran-tone-{tone}-{bg,fg,border}` set. Role inference is **direct** (the contract is already semantic): each tone's `bg` slot is bound to its `ToneVariant`, so `resolveRole Tone.Brand` works with no hand-mapping.
- **`Project.projectFromCssCustomProperties css`** — a generic `:root` (plus an optional `:root[data-theme=dark]`) custom-property block. Bespoke var names carry no inferable role, so **roles are left unbound** for you to map. Light/dark pairs are preserved: the light value keeps the bare name, the dark counterpart is emitted as `{name}@dark`.
- **`Project.projectFromDtcg json`** — a DTCG / `tokens.json` file. Values (and any explicit `$extensions.fuaran.role` tags) round-trip losslessly; grouping is **not** mined for bindings (DTCG's "don't infer purpose from grouping" caveat), so nothing is over-claimed.
- **`Project.merge baseM over`** — layer an app override onto a shell token set with last-write-wins precedence matching the CSS cascade (e.g. a shell `--color-*` set + a rebound `--fuaran-tone-*` set).

**What you add by hand:** the projectors produce *tokens + inferable role bindings only*. A thin projected manifest (tokens, no invariants) already drives the contrast flags; **usage-budget enforcement and per-role contrast floors require you to add the `Invariant`s** (`ContrastFloor` / `UsageBudget` / `MotionVoice`) — opt-in by manifest richness.

## Emitting the host-styling bridge (Phase 165)

`ThemeBridge.emitCss manifest options` writes the bridge stylesheet that re-binds the `--fuaran-*` contract variables to your own tokens, with a coverage report of what mapped, what fell back to a reference default and which tokens went unused; `ThemeBridge.verify` checks the manifest's contrast floors against the same values. The emitter's private catalogue covers all 160 `Theme.toCssVariables` stems (idle tones, typography/spacing scales, breakpoints, 84 interaction-state stems, focus ring, tab bar, segmented control, and chart tokens) plus the two §1.4b `on-solid` hooks (`--fuaran-tone-brand-on-solid`, `--fuaran-tone-critical-on-solid`). Only the 47 v1 12.H stems are enumerated in `CoverageReport.Fallbacks` when unmapped; extended stems emit into `Mapped` or `Refused` when matched and stay silent in `Fallbacks` otherwise so existing 21-tone manifests produce byte-identical stylesheets and reports. See `docs/THEME-BRIDGE-GUIDE.md` in the repository for the walkthrough.

**Unsafe input is omitted or refused (Phase 3091, Phase 3103).** A token value written in literal mode must pass the stylesheet floor (`EmissionGrammar.isSafeStylesheetValue`, the rule the theme stylesheet reads), and a token name written in reference mode must be a custom-property name once normalised. One that fails is omitted, so the variable keeps its reference default, and is named in `CoverageReport.Refused` — the contract variable, the host token and the reason (`UnsafeValue` or `InvalidName`), never the value. The coverage renderings show it as a `refused` line in `toConsole` and a *Refused host tokens* table in `toMarkdown`. `ThemeBridge.verify` skips refused token values as well: contract stems fall back to their reference defaults (matching what the emitted sheet leaves in place), and unbound named roles whose token was refused resolve to `None` (`CheckStatus.Indeterminate`). A blank or unsafe `Scope` (including one containing `*/`, which would close the header comment early) emits nothing: `tryEmitCss` returns `Error BridgeError.UnsafeScope`, and `emitCss` raises `BridgeRefused`; an admitted `Scope` is named in the stylesheet's header comment.

Apache-2.0 licensed — see the repo [LICENSE](../../LICENSE).
