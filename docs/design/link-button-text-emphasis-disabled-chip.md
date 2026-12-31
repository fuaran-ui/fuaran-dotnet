# A link-style button, emphasis in running text, and a disabled chip — the design and its ruling

**Status:** design for Phase 2876, **ruled 2026-12-31** (section 4). Clause 1 is closed as **already met** by shipped vocabulary (Phase 3158) with a worked example; Clause 2 is ruled **not wanted** on `NodeKind.Text` with worked examples of the existing alternatives; Clause 3 is ruled **wanted** on `FilterSpec` and `FormField` and filed across all five certifying hosts as **Phase 3364**. This document changes no wire member, specification rule, or corpus vector.

---

## 1. Clause 1 — A link-style / inline action button

### 1.1 Premise check against the current vocabulary

At the time Phase 2876 was filed (2026-11-28), every `NodeKind.Button` rendered with boxed chrome and block-level vertical spacing, causing inline section toggles and secondary disclosure triggers (such as *"Show attempts"*) to sit proud of adjacent text and read visually as primary call-to-action buttons.

**Premise verdict at HEAD: ALREADY MET (Phase 3158).**

Phase 3158 added `SemanticStyle.Appearance` (`Auto | Plain | Subtle | Outline | Solid`, omitting on the wire at `Auto`) alongside `StyleWeight.Compact`, and wired explicit inline-button rules into `fuaran-reference.css` across all five hosts (`fuaran-reference.css:773-783`):

```css
.fuaran-kind-button.fuaran-appearance-plain.fuaran-weight-compact {
  display: inline-block;
  margin-bottom: 0;
  vertical-align: baseline;
}

.fuaran-kind-button.fuaran-appearance-plain.fuaran-weight-compact > .fuaran-button {
  display: inline;
  padding: 0;
}
```

Combined with `.fuaran-appearance-plain` (which drops background fill and border ring), a `Button` styled with `Appearance.Plain` and `StyleWeight.Compact` aligns on the text baseline with zero box chrome and zero wire-vocabulary additions.

### 1.2 Accessibility reading

Because the node remains `NodeKind.Button` (`<button type="button" class="fuaran-button">`), assistive technologies continue to announce it as a **button** (never as a navigation link), `Space` and `Enter` both activate it natively without custom `keydown` shims, `disabled` (`ButtonSpec.Disabled`) removes it from activation natively, and `:focus-visible` retains its keyboard focus indicator. No `<a>` element without an `href` is ever emitted.

### 1.3 Worked example (closing Clause 1)

**Typed F# authoring:**

```fsharp
let showAttemptsToggle =
    Fuaran.button "show-attempts" (TextSource.Literal "Show attempts") (Action.SetState("showAttempts", StateValue.Bool true))
    |> Node.withStyle
        { Defaults.style with
            Appearance = Appearance.Plain
            Tone = ToneVariant.Info
            Weight = StyleWeight.Compact }
```

**Canonical wire JSON:**

```json
{
  "id": "show-attempts",
  "kind": {
    "$type": "Button",
    "label": "Show attempts",
    "onClick": {
      "$type": "SetState",
      "key": "showAttempts",
      "value": true
    }
  },
  "style": {
    "appearance": "Plain",
    "tone": "info",
    "weight": "compact"
  }
}
```

---

## 2. Clause 2 — Word-level emphasis inside running text

### 2.1 Premise check against the current vocabulary

- **`NodeKind.Text` (Phase 2536 / D40):** Renders one resolved `TextSource` as HTML-escaped literal characters inside `<span class="fuaran-text">…</span>` with **no parser**, enabling constant-time `TreeOp.AppendText` streaming (`DomPatch.AppendText`, Phase 2537) and zero-escape emission by language models. `Node.Style.Emphasis` (`Normal | Strong | Subtle | Muted`) styles the entire `Text` node, not a substring within it.
- **`NodeKind.Markdown`:** Parses CommonMark/GFM inline emphasis (`*word*` -> `<em>word</em>`, `**word**` -> `<strong>word</strong>`, `` `token` `` -> `<code>token</code>`, plus inline `[figure](cite:name)` citations from Phase 2591) byte-identically across all five conformant hosts (`markdown/corpus.json`), wrapped in `<div class="fuaran-markdown"><p>…</p></div>`.

### 2.2 Options evaluated

| Option | Wire shape & host cost | Older-host degradation | Accessibility reading |
|---|---|---|---|
| **Option 2A (Recommended): Keep `Text` unparsed; use `Markdown` for prose emphasis or sibling `Text` nodes in a horizontal `Box` for bound tokens** | **Zero wire or host cost.** Preserves `VOCABULARY.md` Running-Text Charter (*"words with no formatting are a `Text` node; words with formatting are `Markdown`"*). | Every conformant host already renders both identically today. | `Markdown` emits native `<em>` / `<strong>` inside one `<p>`, so screen readers read one continuous sentence with semantic stress. Sibling `Text` nodes inside a flow `Box` read in document order with per-node `Emphasis`. |
| **Option 2B: `MarkdownSpec.inline: bool` (omit at `false`)** | §2.1 optional boolean on `MarkdownSpec`; single-paragraph output emits `<span class="fuaran-markdown fuaran-markdown-inline">` without `<p>`. Costs IDL + corpus + 5 hosts' Markdown wrappers + CSS. | Older hosts ignore `inline: true` (§2 rule 2) and render block `<div class="fuaran-markdown"><p>…</p></div>` (layout shift, no content loss). | Native `<em>` / `<strong>` inside `<span>`; continuous accessible sentence. |
| **Option 2C: `TextSpec.runs: TextRun list` inline-span AST** | New `TextRun` record (`{ text: TextSource; emphasis?: Emphasis; voice?: FontVoice }`) across IDL, corpus, `AppendText` op semantics, and 5 hosts. Re-introduces the inline-child `Prose` AST explicitly rejected in Phase 2591 (`VOCABULARY.md` Citation cluster) and raises `Text` ↔ `Markdown` emission confusion. | If added as a sibling field to required `text`, older hosts drop `runs`; if replacing `text`, breaks wire compatibility. | Adjacent `<span>` runs carry text in accessibility tree, though visual-only CSS weight without `<strong>`/`<em>` conveys less structural stress than `Markdown`. |

### 2.3 Worked examples of the existing alternatives (closing Clause 2)

**1. Prose sentence stressing words — use `NodeKind.Markdown`:**

```fsharp
let noticeLine =
    Fuaran.markdown "limit-note" (TextSource.Literal "Exports include **verified** rows only; *draft* rows stay local.")
```

```json
{
  "id": "limit-note",
  "kind": {
    "$type": "Markdown",
    "text": "Exports include **verified** rows only; *draft* rows stay local."
  }
}
```

**2. Inline label + stressed bound value without a Markdown parse — compose sibling `Text` nodes in a horizontal `Box`:**

```fsharp
let statusInline =
    Fuaran.row
        "status-inline"
        [ Fuaran.text "status-prefix" (TextSource.Literal "Active environment: ")
          Fuaran.text "status-env" (TextSource.Bound(Binding.State("envName", Some "staging")))
          |> Node.withStyle { Defaults.style with Emphasis = Emphasis.Strong } ]
```

---

## 3. Clause 3 — A disabled filter chip

### 3.1 Premise check against the current vocabulary

**Premise verdict at HEAD: GENUINE GAP CONFIRMED.**

Across `src/Fuaran.UI.Idl/Vocabulary.fs`, standalone interactive controls and tab items uniformly expose an optional reactive `disabled: Binding<bool>` slot:

- `ButtonSpec`: `opt "disabled" (bindingOf TBool)`
- `SelectSpec`: `opt "disabled" (bindingOf TBool)`
- `ToggleSpec` (Phase 2538): `opt "disabled" (bindingOf TBool)`
- `FileUploadSpec`: `opt "disabled" (bindingOf TBool)`
- `FormSpec` (whole form): `opt "disabled" (bindingOf TBool)`
- `TabHeader`: `opt "disabled" (TUnion("Binding", [ TBool ]))`

By contrast, `FilterSpec` (`{ kind: FormFieldKind; label: TextSource; name: string }`, rendered as a chip inside `NodeKind.Filters`) has **no `disabled` field**, and individual `FormField` (`{ id; kind; label; required; help; rule; affordance }`) likewise has no per-field `disabled` slot (only whole-form `FormSpec.disabled`). When a filter chip is inapplicable under the current view mode (for example, a *"Region"* or *"Comparison period"* chip while a global toggle disables regional breakdown, or while a query is loading), an author has no way to keep the chip visible in place and mark it unavailable.

### 3.2 Options evaluated

| Option | Wire shape & host cost | Older-host degradation | Accessibility reading |
|---|---|---|---|
| **Option 3A (Recommended): Append `opt "disabled" (bindingOf TBool)` to both `FilterSpec` and `FormField`** | Appends one §2.1 optional `Binding<bool>` field to `FilterSpec` and `FormField` (the two records that wrap `FormFieldKind`), omitted at `None` so all existing documents stay 100% byte-identical. Touches IDL, `BindingWalk`, `ElementPlan`, `ServerDriven/Inbound.fs`, CSS (`.fuaran-filter-disabled`, `.fuaran-field-disabled`), corpus, and 5 hosts' codecs & renderers in one §11 change set. | Older decoders ignore unknown optional `disabled` (§2 rule 2) and render the chip/field enabled — no crash or layout break. | Emits native `disabled` on `<input>`, `<select>`, `<textarea>`, and range/curve sub-controls (plus `aria-disabled="true"` on composite wrappers), so screen readers announce the chip/field as **unavailable / dimmed** and browsers exclude it from mutation and tab activation. |
| **Option 3B: Append `opt "disabled" (bindingOf TBool)` to `FilterSpec` only** | Same 5-host §11 ceremony, leaving `FormField` asymmetric despite sharing `FormFieldKind` floor helpers in `ElementPlan.fs`. | Same §2 rule 2 ignore. | Native `disabled` on filter chips only; individual form fields remain whole-form-only. |
| **Option 3C: Decline (hide via `Switch` or break out of `Filters` into `Box` + standalone controls)** | Zero wire cost, but hiding chips causes toolbar layout jump and breaking out of `Filters` loses `Binding.Filter` auto-binding and `.fuaran-filters` chip chrome. | N/A | Hidden controls disappear without telling screen-reader users that the filter exists in an unavailable state. |

### 3.3 Proposed wire shape and host contract (Option 3A — Phase 3364)

```json
{
  "id": "trade-filters",
  "kind": {
    "$type": "Filters",
    "items": [
      {
        "disabled": {
          "$type": "State",
          "default": false,
          "key": "compareLocked"
        },
        "kind": {
          "$type": "Choice",
          "options": {
            "$type": "Static",
            "value": [
              { "label": "Prior year", "value": "py" },
              { "label": "Budget", "value": "budget" }
            ]
          }
        },
        "label": "Comparison",
        "name": "comparisonBasis"
      }
    ]
  }
}
```

- **Effective disabled rule:** For `FilterSpec`, `isDisabled = resolveBool item.Disabled = Some true`. For `FormField`, `isDisabled = (resolveBool form.Disabled = Some true) || (resolveBool field.Disabled = Some true)` (narrowing-only: a field cannot re-enable itself inside a disabled `Form`).
- **Write-gate enforcement:** Both client event handlers and `Fuaran.UI.ServerDriven` inbound `filter-change` / `form-input` handlers ignore or refuse mutations targeting a disabled `FilterSpec` or `FormField`.
- **`BindingWalk`:** Traverses `FilterSpec.Disabled` and `FormField.Disabled` so dependency tracking, dead-binding checks, and state seeding account for the binding.

---

## 4. The rulings

**Ruled 2026-12-31 by the operator ("Do as recommended"):**

1. **Link-style / inline button (`2876` Clause 1) — CLOSED AS ALREADY MET (no new wire member):** Satisfied by `NodeKind.Button` with `SemanticStyle.Appearance = Appearance.Plain` and `StyleWeight.Compact` (shipped in Phase 3158), preserving native `<button type="button">` accessibility; worked example recorded in §1.3.
2. **Word-level emphasis in running text (`2876` Clause 2) — NOT WANTED on `NodeKind.Text`:** `NodeKind.Text` remains parser-free and single-run per Phase 2536; authors use `NodeKind.Markdown` (`*…*` / `**…**`) for emphasized prose sentences or compose sibling `Text` runs in a horizontal `Box` for bound tokens (§2.3).
3. **Disabled filter chip (`2876` Clause 3) — WANTED (Option 3A):** Add optional `disabled: Binding<bool> option` (`opt "disabled" (bindingOf TBool)`) to `FilterSpec` and `FormField` across all five certifying hosts and the conformance corpus; filed on the roadmap as **Phase 3364**.
