# Fuaran.UI.Cli

The Fuaran generative-UI CLI as a **dotnet tool** — the F# front-end of the
Fuaran CLI (sibling to the npm `@fuaran-ui/cli`). Zero MCP config; works against
the real generation endpoint or the local mock.

```bash
dotnet tool install -g Fuaran.UI.Cli
fuaran generate "a metric strip showing revenue" --mock   # offline, no secret
fuaran validate tree.json                                  # canonical-schema check
fuaran verify figure.recipe.json                           # re-evaluate a recipe & check result + stamp
fuaran scaffold --target fsharp                            # F#/Fable integration boilerplate
fuaran design-system export --theme default --out ./ds     # the language as a design-system bundle
fuaran colour-designer compile --preset mineral-and-copper --emit-brand-css --out ./cd  # compile preset/recipe/brief
fuaran colour-designer verify --preset mineral-and-copper          # verify preset, --recipe, or --spec invariants
fuaran colour-designer preview --preset mineral-and-copper --out ./p # render @dsCard bundle + analytical preview screen
```

## Commands

- **`generate <prompt> [--tree <file>] [--mock [url]]`** — a prompt (optionally
  repairing `--tree`) → a canonical wire tree, via `Fuaran.UI.Client`. Against
  the real endpoint (env config) or the local mock (`--mock`, no secret).
- **`validate <file>`** — wire JSON → pass/fail + canonical decode diagnostics,
  via `Fuaran.UI.Ops`.
- **`verify <recipe.json> [--spec-hash <sha256:...>] [--tree <tree.json> [--node <id>]]`**
  (also `recipe verify ...`) — decodes a canonical `FuaranRecipeV1` export,
  re-evaluates its pipeline over its disclosed source rows with the reference
  evaluator (`Fuaran.UI.Recipe`), and checks that the resulting rows and
  provenance stamp match (exit `0`). Reports typed failures naming `source`,
  `pipeline`, `result`, `stamp`, `undisclosed-source`, or `invalid-format`
  (exit `1`; usage or missing-file errors exit `2`).
- **`scaffold --target fsharp`** — the F#/Fable integration boilerplate
  (turn-loop over the endpoint, rendered through `Fuaran.UI.Renderer`;
  server-proxied).
- **`design-system export --theme <manifest.json | default | dark | high-contrast>
  --out <dir> [--brand <css>] [--locale <bcp47>]`** — the language as a design-system bundle, via
  `Fuaran.UI.Design`: a preview card per IDL kind, stdlib fragment and theme
  scale, the theme as a DTCG manifest, and a `manifest.json` with the content
  hash. Colours are offered as roles, never values. `--locale` exports it for a
  reader's locale: the Fact card adds a figure formatted through `Binding.Format`
  under that locale, and an unknown tag is refused (exit 2). The bundle's checks run
  first and nothing is written when one fails; on success it prints the card
  count and the hash (exit 0). See `docs/DESIGN-SYSTEM-EXPORT.md`.
- **`colour-designer compile [--recipe <recipe.json|?studio=...> | --preset <id> | --brief <brief.json> | --seed-manifest <theme.json> | --default-brief] [--grammar <design-language.json|id>] [--emit-brand-css] [--out <dir>]`** —
  compiles a `DesignRecipe` (`--recipe`, or a `?studio=v1.<preset>.<delta>` URL fragment),
  a curated `ScientificModernism` preset (`--preset`: `mineral-and-copper`,
  `source-loch-and-paper`, `deep-water-and-citron`, `carbon-and-citron`,
  `oxide-and-slate`, `ultramarine`), a `ChromaticBrief`, or a locked-anchor v1
  `ThemeManifest` (`--seed-manifest`) against a pure-data `DesignLanguageSpec` JSON
  file or built-in grammar id (`scientific-modernism`, `fuaran-reference`; **zero `.dll` /
  `Assembly.LoadFrom` loading**, bounded by `WIRE_FORMAT §21.1` limits and refusing
  `--language-pack` or `.dll` inputs with exit `2`, and hostile recipes with exit `1`).
  Writes `theme-spec.json`, `resolved-theme.json`, `theme.manifest.json` (embedding
  `$extensions.fuaran.recipe` when compiling a recipe/preset), `theme.css`,
  `design-recipe.json`, `studio-fragment.txt`, and `fuaran-brand.css` when
  `--emit-brand-css` is passed (or streams `fuaran-brand.css` to stdout if `--out` is omitted).
- **`colour-designer verify (--spec <theme-spec.json> | --recipe <recipe.json|?studio=...> | --preset <id>) [--grammar <design-language.json|id>]`** —
  resolves a `ThemeSpecification`, `DesignRecipe`, or curated preset under `--grammar`,
  verifies contrast, Machado CVD, and chart invariants, and exits `0` when all hard
  invariants pass or `1` on domain/security refusals (`2` on malformed JSON / missing CLI args).
- **`colour-designer preview [--recipe <recipe.json|?studio=...> | --preset <id> | --brief <brief.json> | --seed-manifest <theme.json> | --spec <theme-spec.json> | --default-brief] [--grammar <design-language.json|id>] [--emit-brand-css] --out <dir> [--locale <bcp47>]`** —
  composes the compiled theme with `Fuaran.UI.Design.Bundle.build`, runs
  `Bundle.check`, and writes the `@dsCard` design-system bundle alongside
  `resolved-theme.json`, `theme.css`, `fuaran-brand.css` (with `--emit-brand-css`),
  recipe/manifest `$extensions.fuaran.recipe`, and `screens/analytical-preview.html`.

`generate` and `validate` behave **identically** to the npm `@fuaran-ui/cli`
(they share the wire substrate). The recipe bank and the multi-target scaffold
templates are single-sourced in the TS tier (to avoid drift); `recipe` and the
`ts` scaffold target point to `@fuaran-ui/cli` / the MCP.

## Secrets

`FUARAN_ENDPOINT` / `FUARAN_ACCESS_TOKEN` / `FUARAN_PROVIDER_KEY` are read from
the **environment only** — never a flag, never printed. `--mock` needs no secret.
The endpoint URL + paid access token are the commercial gate; this CLI is a thin,
OSS-safe client over the public surfaces.
