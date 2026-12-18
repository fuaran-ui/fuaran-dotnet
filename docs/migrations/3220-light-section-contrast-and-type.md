# Phase 3220 migration – contrast and type in light sections, and `Studio.view`'s id prefix

**Version:** 0.122.0 (draft slot opened after v0.121.0).
**Scope:** the reference stylesheets (`fuaran-reference-skin.css`, generated into `fuaran-reference.css` and every tier
copy), `Fuaran.UI` (`Defaults.tones`, `Defaults.tabBar`), `Fuaran.UI.ColourDesigner` (`FuaranReference`, `Studio`),
`Fuaran.UI.ThemeManifest` (the reference defaults), the TypeScript renderer's `defaultTheme`, and the embedded browser
renderer that carries it.
**Stability impact:** additive. No signature is removed or changed; `Studio.viewWithIdPrefix` is new. The reference
look changes in the five ways below, each a correction.

## 1. Text in a Solid section, aside or card reads on the fill

A Section or Aside box whose node declares the Solid appearance (a card is a Section on a Region surface) is filled
with its tone's solid colour, and the wrapper's ink is the tone's on-solid colour. Its content did not follow: the
Markdown, the card heading and a nested outlined button kept the page's dark ink, and a nested metric kept its white
box, so in the light reference look all of them read 1:1 against the fill.

Inside such a landmark the sheet now re-binds the neutral tokens:

| Token | Inside a Solid Section or Aside |
|---|---|
| `--fuaran-tone-default-fg`, `--fuaran-tone-subdued-fg`, `--fuaran-surface-ink`, `--fuaran-surface-secondary-ink`, `--fuaran-surface-muted-ink` | `currentColor`: the wrapper's on-solid ink |
| `--fuaran-tone-default-bg`, `--fuaran-tone-subdued-bg`, `--fuaran-surface-bg` | `transparent` |

So text takes the on-solid ink, and a nested neutral box (a metric, an input, a neutral badge, a default callout) sits
on the fill with its border instead of cutting a light hole in it. A nested node with a tone of its own (a success
badge, a brand button) keeps that tone's pair. In the dark reference look nothing that passed before falls below
4.5:1.

**What a host does:** nothing. A host that re-inked Solid sections itself can drop that rule; one that wants a light box
inside a Solid section gives that box a surface or tone of its own.

## 2. The subdued pair reaches 4.5:1 in light

`--fuaran-tone-subdued-fg` moves from `#6b7280` to `#636b79`, and so do `--fuaran-surface-secondary-ink` and
`--fuaran-surface-muted-ink`, which the reference design language defines as the same grey (its compiler takes both
from the subdued ink). The change is made in `Defaults.tones` and `Defaults.theme.Surfaces`, the `:root` block, every
`var(--fuaran-tone-subdued-fg, …)` and `var(--fuaran-surface-secondary-ink, …)` fallback, `Defaults.tabBar`'s tab text
fallback, the colour designer's reference grammar and the TypeScript `defaultTheme`. On the subdued tint (`#f3f4f6`)
the ink reads 4.88:1, up from 4.39:1; on white 5.37:1, up from 4.83:1. The subdued solid fill stays `#6b7280` (white on
it is 4.83:1), and so does the disabled ink. Dark is unchanged.

**What a host does:** nothing, unless it pinned the old value in a test or set its own theme from a copy of the
defaults, in which case it takes the new value.

## 3. A code block's code uses the theme's monospace stack

The `<code>` inside a code block took the browser's generic `monospace`, because the browser's own rule for `code`
wins over the stack inherited from the `<pre>`. `.fuaran-codeblock-code` now names
`var(--fuaran-font-mono, ui-monospace, "SF Mono", Menlo, Consolas, monospace)`, as do the custom-kind placeholder's
property and defect lines, which named a bare `monospace`. The size is unchanged.

## 4. A callout draws a declared appearance once

A callout paints its own box: its tone's tint and a start stripe. A declared appearance was painted on its wrapper as
well, so an outlined callout drew a frame around a tinted box, and a Solid one a filled frame around a light box. The
callout joins the sheet's one-painter list: its wrapper draws no appearance, and the callout box draws it.

| Appearance | The callout box |
|---|---|
| Auto, Subtle | its tone's tint and start stripe, as before |
| Plain | no tint; the stripe stays |
| Outline | no tint; a 1px frame in the tone's outline border, the start stripe kept |
| Solid | filled, stripe and all, with the tone's solid colour, in its on-solid ink |

**What a host does:** nothing.

## 5. The `.fuaran-card` weight and emphasis rules are gone

`.fuaran-weight-compact > .fuaran-card`, `.fuaran-weight-spacious > .fuaran-card`, `.fuaran-emphasis-quiet >
.fuaran-card` and `.fuaran-emphasis-loud > .fuaran-card` are removed from the selector lists they sat in. No renderer
in any host emits the class `fuaran-card` (only `fuaran-card-heading`), so they matched nothing; the callout and metric
members of the same rules stay.

**What a host does:** nothing, unless it hand-writes `class="fuaran-card"` directly inside a weight or emphasis class
and relied on those paddings or border colours; it then declares them itself.

## 6. Since 0.121.0: a section inside a painted or separating wrapper draws no box of its own

Recorded here because 0.121.0's notes did not say it. The automatic Section and Aside treatment (the frame, rule or
fill set by `--fuaran-section-auto-*` and `--fuaran-aside-auto-rule-start`) applies only when the node's wrapper carries
no `fuaran-appearance-*` class and no separating surface: Region, Sunken, Chrome or Overlay. A Section inside a wrapper
with a declared appearance, or on a Sunken surface, draws no box of its own: the wrapper's appearance or surface is
the one frame. A host that relied on an inner section frame inside such a wrapper restores it by giving that section
an appearance or a Region surface of its own.

## 7. `Studio.viewWithIdPrefix`

`Studio.view` gives every node and form field a fixed id (`studio-root`, `studio-tabs`, …), so two Studio views on one
page shared every id. `Studio.viewWithIdPrefix (idPrefix: string) (model: StudioModel)` renders the same tree with
`idPrefix` in front of every id. `view` is `viewWithIdPrefix ""`, so its ids are unchanged.

```fsharp
let page (left: StudioModel) (right: StudioModel) =
    Fuaran.box "compare" { Defaults.box with Children = [ Studio.viewWithIdPrefix "left-" left
                                                          Studio.viewWithIdPrefix "right-" right ] }
```
