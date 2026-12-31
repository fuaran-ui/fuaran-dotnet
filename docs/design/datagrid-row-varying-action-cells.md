# Row-varying `DataGrid` action cells — the design and its ruling

**Status:** design for Phase 2861, **ruled 2026-12-31** (section 6: Option A approved). The implementation across the IDL, the conformance corpus, and all five certifying hosts is filed as **Phase 3363**. This document adds no wire member, specification rule, or corpus vector.

---

## 1. What the vocabulary and hosts have today

### 1.1 `DataGrid` cell kinds

`CellKind<'Msg>` (`src/Fuaran.UI/Types.fs`) and its wire-erased twin `CellKindErased<'Msg>` (`src/Fuaran.UI.Idl/Vocabulary.fs`) partition grid cells into three tiers:

1. **Passive formatted cells** (`Text`, `Numeric`, `Date`): read `row[column.Field]` (or `column.Value row` in process) through `column.Format`.
2. **Closure-projected cells** (`Editable`, `Checkbox`, `Button`, `ButtonGroup`, `Link`, `Pill`, `Progress`, `Custom`): carry host functions over the row (`Map<string, obj>`). On the wire every closure erases to the `"<closure>"` sentinel (`WIRE_FORMAT.md` §10), so a decoded tree knows a handler slot was populated in the emitting host, not what function it held.
3. **Declarative data-driven cells** (`TonedPill` — Phase 750): `{ field: string; map: Map<string, ToneVariant>; default?: ToneVariant }`. Row-type-free data with zero closures: every conformant host resolves `row[field]`, maps the scalar to a `ToneVariant`, and emits byte-identical HTML across client and server renderers.

Today the two action-bearing cell cases are fixed across every row in the grid:

- `CellKindErased.Button`: `{ label: TextSource; onClick?: Row -> Action<'Msg> }`
- `CellKindErased.ButtonGroup`: `{ buttons: ButtonGroupItem<'Msg> list }` where `ButtonGroupItem` is `{ label: TextSource; onClick?: Row -> Action<'Msg> }`

In `ElementPlan.VisPlan.boundGrid` (`src/Fuaran.UI.Renderer.Core/ElementPlan.fs`), `Fuaran.UI.Renderer/Render.fs`, TypeScript (`packages/renderer/src/rowCells.ts` and `packages/renderer-server/src/render.ts`), Python (`src/fuaran_ui/renderer/grid.py`), Go (`renderer/render.go`), and Rust (`src/render/server.rs`), every row renders the exact same button list, with the exact same resolved `label`, unconditionally enabled (`<button class="fuaran-grid-cell-button">…</button>`).

Note that `StaticRows.rowAction` (Phase 2549 / D105) solves a different surface: a **static** table whose literal rows are embedded in the tree carries one `RowAction` (`{ action: Action; label: TextSource }`) per authored row. A **bound** `DataGrid` (`source: Binding<Row seq>`) receives its rows dynamically from `State`, `Query`, or `Transform` at render time, so its columns cannot enumerate per-row literals in the tree; the rule must be stated on the column definition and evaluated against each resolved row.

### 1.2 Why `Box`-row fallbacks are insufficient

When an action column must vary per record — for example, showing **Archive** on active rows, **Restore** and **Delete** on archived rows, and disabling a row's actions while a mutation for that record is in flight — authors currently abandon `DataGrid` and build vertical `Box` stacks of row `Box`es. That workaround pays two costs:

- **Semantics and accessibility:** `Box` rows lose `<table>` column width reconciliation across rows, header-cell association (`<th scope="col">`), sort/page/window affordances, and grid keyboard navigation.
- **Render budget:** on a 200-row table with one action per row, a `DataGrid` with a button column builds and renders in **1,479.7 µs** (and `134.1 µs` SSR / `7.15 ms` full browser render with layout on the reference 200-row table surface), compared with **4,471.8 µs** (`11.225 ms` full browser render, `2,006` DOM elements) for `Box` rows with `Text` cells — a **3.0×** render penalty on every dispatch.

### 1.3 How row predicates and row-varying properties are expressed elsewhere in the vocabulary

Surveying the existing vocabulary identifies three mechanisms already in production:

| Existing mechanism | Where used today | Survives JSON wire? | Per-row cost across 5 hosts |
|---|---|---|---|
| **Named row-field lookup** (+ optional literal match / map) | `CellKindErased.TonedPill` (`field`, `map`, `default`), `DataGrid.rowKeyField`, `ChartSpec` (`xField`, `yField`, `colorField`, `sizeField`) | **Yes (100%)** | `O(1)` map lookup; zero expression parser or evaluator |
| **Vectorised pipeline derivation (`ColExpr`)** | `Binding.Transform` (`PipelineStep.Filter`, `PipelineStep.Derive` with `TransformParam` reading `$state` / `$filter`) | **Yes (100%)** | Evaluated once per column batch in `Transform`, producing ordinary boolean/string row fields |
| **Host row closures (`Row -> T`)** | `CellKind.Checkbox` (`get`), `CellKind.Link` (`hrefFn`, `labelFn`), `CellKind.Pill` (`labelFn`, `toneFn`) | **No** (`"<closure>"` sentinel) | In-process host call only; opaque to SSR wire trees and non-.NET/TS hosts |

Crucially, `Binding.Transform` and named row-field lookup **compose**: any multi-column or parameter-dependent predicate (such as `isPending := Col "id" = Param "pendingTeamId"`, where `pendingTeamId` binds to `Binding.State("pendingTeamId", "")`) can already be derived onto each row by `Binding.Transform` (or by an MVU host's row projection) without duplicating an expression interpreter inside every host's `DataGrid` cell renderer.

---

## 2. Options considered

### Option A (Proposed) — Declarative row-field predicates on `ButtonGroupItem` and `CellKindErased.Button`

Extend `ButtonGroupItem` and `CellKindErased.Button` with four optional wire-survivable row-field members (all omitted on the wire when `None`):

- `whenField: string option` — row field governing visibility.
- `whenEquals: string option` — optional expected string value paired with `whenField`. When `whenField = Some f` and `whenEquals = Some v`, the button renders iff `row[f]` (formatted as an unquoted scalar string: string verbatim, integer/float canonical text, boolean `"true"`/`"false"`; null/missing never matches) equals `v` under ordinal comparison. When `whenField = Some f` and `whenEquals = None`, the button renders iff `row[f]` is boolean `true`. (`whenEquals = Some _` with `whenField = None` is refused at decode and pre-emit validation.)
- `disabledField: string option` — when `Some f` and `row[f]` is boolean `true`, the button renders with native HTML `disabled` and suppresses click dispatch.
- `labelField: string option` — when `Some f` and `row[f]` resolves to a non-empty string, that string overrides the static `label: TextSource` for that row; null, missing, or `""` falls back to `label`.

### Option B — Hybrid declarative row-field members plus closure accessors (`visibleFn`, `disabledFn`, `labelFn`)

Add Option A's four declarative wire fields **plus** three host-closure slots (`visibleFn?: Row -> bool`, `disabledFn?: Row -> bool`, `labelFn?: Row -> TextSource`), mirroring the coexistence of `Pill` and `TonedPill`.

- *Why rejected in favour of Option A:* Unlike `Pill` (which predated `TonedPill` and had to be kept for backward compatibility), no closure-based `visibleFn` or `disabledFn` exists today. Introducing closure twins alongside declarative fields creates two ways to spell the same table, and any table authored with `visibleFn` silently renders **every** button enabled on SSR wire projections, op-stream replays, and inspection tools because `"<closure>"` erases the predicate. In F# and TypeScript MVU hosts, a thin typed helper over row projection gives ergonomic authoring while still emitting pure wire-survivable row fields.

### Option C — Embedded `ColExpr` predicates per button (`visibleWhen?: ColExpr`, `disabledWhen?: ColExpr`, `labelExpr?: ColExpr`)

Embed `Fuaran.Core.Query.ColExpr` ASTs directly on `ButtonGroupItem` and evaluate them per row × button inside every renderer.

- *Why rejected:* Forces every host's client and server renderer (`.NET`, TypeScript, Python, Go, Rust — plus Swift/Kotlin projections) to call a scalar `ColExpr` evaluator with parameter resolution inside the inner cell-rendering loop, coupling `Fuaran.UI.Renderer.Server` and lightweight SSR hosts to the full compute expression algebra for something `Binding.Transform` (`PipelineStep.Derive`) already computes once in columnar form.

### Option D — Decline (keep `DataGrid` action cells uniform)

Leave `CellKind.Button` and `CellKind.ButtonGroup` unchanged; require `Box` rows whenever actions vary by record.

- *Why rejected:* Leaves a measured 3× render regression and an accessibility/alignment loss on every administrative entity grid with lifecycle-dependent row actions.

### Summary comparison

| Criterion | Option A (Row-field predicates) | Option B (Hybrid fields + closures) | Option C (Per-cell `ColExpr`) | Option D (Decline) |
|---|---|---|---|---|
| Wire-survivable & 5-host SSR byte-identical | **Yes** | Partial (closures erase) | Yes | N/A |
| Per-cell runtime cost | **`O(1)` field lookup** | `O(1)` | Expression AST eval per cell × button | `3×` slower `Box` tree |
| New concepts in wire schema | **0** (`TonedPill` field idiom) | 3 new closure sentinels | Couples grid schema to `ColExpr` | 0 |
| Existing `DataGrid` fixtures unchanged | **100% byte-identical** | 100% byte-identical | 100% byte-identical | 100% |

---

## 3. Proposed specification and semantics (Option A)

### 3.1 IDL and wire representation

In `src/Fuaran.UI.Idl/Vocabulary.fs`:

```fsharp
// ButtonGroupItem
Fields =
  [ req "label" (TUnion("TextSource", []))
    opt "onClick" (handlerOf "Map<string, obj>" "unknown")
    opt "whenField" TStr
    opt "whenEquals" TStr
    opt "disabledField" TStr
    opt "labelField" TStr ]

// CellKindErased.Button
Fields =
  [ req "label" (TUnion("TextSource", []))
    opt "onClick" (handlerOf "Map<string, obj>" "unknown")
    opt "whenField" TStr
    opt "whenEquals" TStr
    opt "disabledField" TStr
    opt "labelField" TStr ]
```

Canonical JSON example of a three-action lifecycle column:

```json
{
  "$type": "ButtonGroup",
  "buttons": [
    {
      "disabledField": "isPending",
      "label": "Archive",
      "labelField": "archiveLabel",
      "onClick": "<closure>",
      "whenEquals": "active",
      "whenField": "status"
    },
    {
      "disabledField": "isPending",
      "label": "Restore",
      "onClick": "<closure>",
      "whenEquals": "archived",
      "whenField": "status"
    },
    {
      "disabledField": "isPending",
      "label": "Delete",
      "onClick": "<closure>",
      "whenEquals": "archived",
      "whenField": "status"
    }
  ]
}
```

### 3.2 Validation, rendering, accessibility, and degradation rules

1. **Decode and validator invariants:**
   - Any of `whenField`, `disabledField`, or `labelField` set to `""` (empty or whitespace-only) is refused (`WRONG_TYPE` / validator code).
   - `whenEquals` present when `whenField` is absent is refused (`WRONG_TYPE` / validator code). (`whenEquals = Some ""` *with* `whenField = Some f` is permitted and matches an empty string cell value.)
2. **Row evaluation (`GridModel` across all five hosts):**
   - **Visibility:** If `whenField = None`, visible. If `whenField = Some f` and `whenEquals = None`, visible iff `row[f]` is boolean `true` (missing, `null`, `false`, numbers, or `"true"` strings are not boolean `true` — strict typed boolean, matching `Checkbox`). If `whenField = Some f` and `whenEquals = Some expected`, visible iff `row[f]` is non-null and its canonical scalar string (`string` -> verbatim; `bool` -> `"true"`/`"false"`; finite `int`/`float` -> invariant string) equals `expected` (ordinal).
   - **Disabled state:** Disabled iff `disabledField = Some f` and `row[f]` is boolean `true`.
   - **Label:** If `labelField = Some f` and `row[f]` is a non-empty `string`, emit that string (HTML-escaped); otherwise emit the resolved `label: TextSource`.
3. **DOM structure, reconciliation, and accessibility:**
   - A hidden `CellKindErased.Button` emits an empty `<td class="fuaran-grid-cell"></td>` (preserving table cell count and column alignment).
   - In `CellKindErased.ButtonGroup`, hidden buttons are omitted from `<span class="fuaran-grid-cell-button-group">…</span>`; visible buttons keep their **declared 0-based `buttonIndex`** as their React/Fable reconciliation key so toggling `status` never cross-mounts focus or event handlers between distinct actions. If zero buttons are visible for a row, `<span class="fuaran-grid-cell-button-group"></span>` renders empty inside `<td class="fuaran-grid-cell">`.
   - A disabled button emits the native boolean `disabled` attribute (`<button class="fuaran-grid-cell-button" disabled>`) — never a `div` or colour-only class — so assistive technologies announce the button as unavailable, browser focus order skips it per platform conventions, and client `onClick` handlers guard `if not isDisabled` before calling `runAction`.
4. **What an older host does with it:**
   - Under `WIRE_FORMAT.md` §2 rule 2, an older decoder that predates `whenField`, `whenEquals`, `disabledField`, and `labelField` ignores the unknown optional members and renders the declared `label` buttons enabled on every row — a loud visual superset rather than a crash, silent data loss, or broken table layout.

---

## 4. What each certifying host must change (Phase 3363)

| Host / Repository | Required changes in Phase 3363 |
|---|---|
| **`fuaran-dotnet`** | `Vocabulary.fs` + `idl.json` + `Generated.fs` + F* `proofs/Vocabulary*.fst`; typed `RowButton<'Row, 'Msg>` / `CellKind` builders in `Types.fs`, `Defaults.fs`, `Fuaran.fs`, C#, and VB; shared `GridModel.evalRowButton` in `Fuaran.UI.Renderer.Core`; client (`Fuaran.UI.Renderer/Render.fs`) and SSR (`Fuaran.UI.Renderer.Server/Render.fs`); `VOCABULARY.md`, `DECISIONS.md`, `STABILITY.md`, authoring packs, and `Renderer.Web` bundle sync. |
| **`wire-format-fixtures`** | Regenerated `idl.json` and `schema.json`; `WIRE_FORMAT.md` DataGrid `CellKind` specification; `nodes/` round-trip fixtures (`grid-row-varying-actions.json`); `reject/` vectors (`whenEquals` without `whenField`, empty field names); `render-fidelity.json` bound-grid parity case; `manifest.json` and `copies.json`. |
| **`fuaran-ts`** | Regenerated `packages/schema/src/generated.ts`; `packages/ops/src/{decode,encode}.ts`; client cell renderer (`packages/renderer/src/rowCells.ts` & `Renderer.tsx`) and SSR renderer (`packages/renderer-server/src/render.ts`); corpus snapshot sync and parity tests. |
| **`fuaran-py`** | Regenerated `src/fuaran_ui/schema/generated.py` + `types.py`/`decode.py`/`encode.py`; SSR grid cell projection in `src/fuaran_ui/renderer/{grid,render}.py`; corpus snapshot sync. |
| **`fuaran-go`** | Regenerated `wire/idl/idl_gen.go` + `wire/{decode,encode}.go`; SSR grid cell projection in `renderer/render.go`; conformance-residue verification. |
| **`fuaran-rs`** | Regenerated `src/wire/generated.rs` + `src/wire/{decode,encode}.rs`; SSR grid cell projection in `src/render/server.rs`; conformance and `wasm32` verification. |

---

## 5. Second binding — active and archived teams tables

### 5.1 Unified lifecycle table (declarative `Binding.Transform` + `ButtonGroup`)

A single teams `DataGrid` showing active and archived teams together, deriving `isPending` reactively from `State("pendingTeamId")` via `Binding.Transform` so zero closures are required for visibility, pending disablement, or in-flight label text:

```fsharp
let teamsPipeline =
    [ PipelineStep.Derive(
          "isPending",
          ColExpr.Eq(ColExpr.Col "id", ColExpr.Param "pendingTeamId")
      )
      PipelineStep.Derive(
          "archiveLabel",
          ColExpr.If(
              ColExpr.Col "isPending",
              ColExpr.Lit(Scalar.String "Archiving…"),
              ColExpr.Lit(Scalar.String "Archive")
          )
      ) ]

let teamsGrid =
    Fuaran.dataGrid
        "teams-grid"
        (Binding.Transform(
            Binding.Query("teams", None),
            teamsPipeline,
            [ { Name = "pendingTeamId"
                From = Binding.State("pendingTeamId", Some(JStr ""))
                Field = None } ]
        ))
        [ Column.text ("name", "Team")
          Column.tonedPill (
              "status",
              "Status",
              Map.ofList [ "active", ToneVariant.Success; "archived", ToneVariant.Muted ],
              ToneVariant.Default
          )
          Column.rowButtons (
              "actions",
              "Actions",
              [ RowButton.create ("Archive", fun row -> Action.Dispatch(ArchiveTeam(Row.str "id" row)))
                |> RowButton.whenEquals ("status", "active")
                |> RowButton.disabledBy "isPending"
                |> RowButton.labelBy "archiveLabel"

                RowButton.create ("Restore", fun row -> Action.Dispatch(RestoreTeam(Row.str "id" row)))
                |> RowButton.whenEquals ("status", "archived")
                |> RowButton.disabledBy "isPending"

                RowButton.create ("Delete", fun row -> Action.Dispatch(DeleteTeam(Row.str "id" row)))
                |> RowButton.whenEquals ("status", "archived")
                |> RowButton.disabledBy "isPending" ]
          ) ]
```

### 5.2 Split active-teams and archived-teams tables

When an application renders two separate `DataGrid`s (an **Active teams** table above an **Archived teams** disclosure), the same primitive handles per-row pending disablement and per-row guard predicates (such as preventing archival of the default team via `canArchive: bool`) without falling back to `Box` rows:

```fsharp
let activeTeamsGrid =
    Fuaran.dataGrid
        "active-teams-grid"
        activeTeamsSource
        [ Column.text ("name", "Team")
          Column.numeric ("memberCount", "Members")
          Column.rowButton (
              "archive",
              "",
              RowButton.create ("Archive", fun row -> Action.Dispatch(ArchiveTeam(Row.str "id" row)))
              |> RowButton.whenTrue "canArchive"
              |> RowButton.disabledBy "isPending"
              |> RowButton.labelBy "archiveLabel"
          ) ]

let archivedTeamsGrid =
    Fuaran.dataGrid
        "archived-teams-grid"
        archivedTeamsSource
        [ Column.text ("name", "Team")
          Column.date ("archivedAt", "Archived")
          Column.rowButtons (
              "actions",
              "",
              [ RowButton.create ("Restore", fun row -> Action.Dispatch(RestoreTeam(Row.str "id" row)))
                |> RowButton.disabledBy "isPending"
                RowButton.create ("Delete", fun row -> Action.Dispatch(DeleteTeam(Row.str "id" row)))
                |> RowButton.disabledBy "isPending" ]
          ) ]
```

---

## 6. The ruling

**Ruled 2026-12-31 by the operator ("Do as recommended"):**

- **Approved: Option A** — additive declarative row-field members (`whenField`, `whenEquals`, `disabledField`, `labelField`) on `ButtonGroupItem` and `CellKindErased.Button`, evaluated identically across all five conformant hosts without closures or per-cell expression AST evaluation.
- **Implementation carrier:** filed on the roadmap as **Phase 3363**, covering the IDL, charter and decision records, conformance corpus vectors, `render-fidelity.json`, and all five certifying hosts in one change set.
