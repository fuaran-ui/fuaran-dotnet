# What a server-driven frame costs

Phase 2526. A reading of the bytes and patches one write costs on the wire, taken before the lowering
changed, and the decision it supported. The figures are UTF-8 bytes of the SSE frame a session pushes
(`FrameWire.encodeSse`), through the real server renderer. They are deterministic, so the reading is a test:
`LoweringTests.fs`, "Phase 2526 - the frame-cost reading", prints every number below and asserts the shape of
each row. Run it with:

```powershell
dotnet run --project src/Fuaran.UI.ServerDriven.Tests -- --filter "Phase 2526 - the frame-cost reading"
```

## The tree

24 sites under one dashboard. A site is a card with a heading of its own, holding a `Heading` label, a bar
chart of 12 points and a static table of 50 rows by 4 columns. First paint is 478,894 bytes, and a frame with
no patches costs 62.

The phase asked for "the 24-site tree Phase 1762 uses". Phase 1762 has not shipped and holds no such tree. The
nearest thing, Phase 1761's cost reading, is a list of row-feed bindings with no tree around them, so the tree
above is written for this reading, on the same dashboard shape. It lives beside the reading.

## The floor

Every write below is one edit to site 7. The floor column is what the Phase 152 lowering shipped: one
`ReplaceFragment` per content op. It was read off the unmodified lowering first. Before the sites became cards
the same harness read 351, 22,186 and 20,893 bytes for label, style and row from the lowering itself, and the
floor the test now computes gives those same figures on that tree.

| Write | Ops | Patches | Frame bytes |
|---|---|---|---|
| Label: a leaf `Heading`'s text | `UpdateProp` | 1 `ReplaceFragment` | 351 |
| Style: the site card's text direction | `PatchStyle` | 1 `ReplaceFragment` | 22,277 |
| Row: one cell of the site's table | `EditNode`, `UpdateState` | 2 `ReplaceFragment` | 20,893 |
| Card heading: the site card's own heading | `UpdateProp` | 1 `ReplaceFragment` | 22,256 |

## Decision: go

`ReplaceFragment` is where the bytes go. It is every byte of every frame above except the 62 the envelope
costs, so the phase went ahead. The reading also says three things the phase did not assume.

**The floor is cheap on a leaf.** A label is 351 bytes, because the diff had already localised it. Granular
lowering takes that to 133, a real saving per write and a small one in the absolute.

**The row write paid for its re-render twice.** The diff spells a floor edit as `EditNode` then `UpdateState`,
even when no state moved. The two lowered to two `ReplaceFragment`s of one node, each about 10 KB, and the
second overwrote the first. That doubling was the largest avoidable cost in the reading.

**A write to a container costs its subtree.** The style and card-heading rows re-render the whole site. Neither
is a prop the body of the node shows, so neither is in the map below. See "What stays on the floor".

## After (Phase 2526, then Phase 3063)

At Phase 2526, only body-addressed leaf props lowered granularly; style and container-heading writes kept the
`ReplaceFragment` floor (`22,277` and `22,256` bytes then; `33,110` and `33,089` bytes on the current dual-layout
chart renderer, where first paint is `722,113` bytes and an empty frame remains `62` bytes).

Phase 3063 adds four `DomPatch` cases (`SetWrapperAttr`, `RemoveWrapperAttr`, `SetSlotText`, and `RemoveRange`) so
wrapper style edits, container headings (`Box` / `Card`, `SummaryList`, `Disclosure`), and contiguous child removals
lower without fragment rendering:

| Write | Patches | Frame bytes (Phase 3063) | Phase 2526 | Current `ReplaceFragment` / `RemoveNode` floor |
|---|---|---:|---:|---:|
| Label (`Heading` text) | 1 `SetText` | 133 | 133 | 351 (`1 ReplaceFragment`) |
| Style (site card `Direction = Rtl`) | 2 `SetWrapperAttr` (`class`, `dir`) | 312 | 22,277 | 33,110 (`1 ReplaceFragment`) |
| Row (one cell of 50×4 table) | 1 `ReplaceFragment` | 10,477 | 10,477 | 20,893 (`2 ReplaceFragment`) |
| Card heading (site card `Heading`) | 1 `SetSlotText` (`slot = "heading"`) | 142 | 22,256 | 33,089 (`1 ReplaceFragment`) |
| Remove 12 contiguous sites (`4..15`) | 1 `RemoveRange` (`start = 4, count = 12`) | 123 | 547 | 547 (`12 RemoveNode`) |
| Clear all 24 sites (`0..23`) | 1 `RemoveRange` (`start = 0, count = 24`) | 123 | 1,035 | 1,035 (`24 RemoveNode`) |

Style edits on the 24-site card drop from `33,110` bytes (`22,277` at Phase 2526) to `312` bytes (`106.1×` smaller),
and card-heading edits drop from `33,089` bytes (`22,256` at Phase 2526) to `142` bytes (`233.0×` smaller).
`SERVER_DRIVEN.md`, "What a content write lowers to", documents every lowering arm and soundness guard.

## The premise that did not hold at Phase 2526

Phase 2526 took it that `SetText` and `SetAttr` worked and only lacked an emitter. They had never been emitted
for a node. A node's `data-fuaran-node-id` sits on its wrapper `<div>`, and the text and attributes a prop moves
sit on the body element inside it, so the shim's `e.textContent = …` on the wrapper would have erased the
heading and its tooltip hint, and a `SetAttr` would have landed on the wrapper. The shim lands a
node-addressed `SetText` / `SetAttr` / `RemoveAttr` on the wrapper's first element child (`bodyOf`), while
`SetWrapperAttr` / `RemoveWrapperAttr` address the wrapper itself and `SetSlotText` (`slot = "heading"`) addresses
the leading `<header>` or `<summary>` inside a headed container's body. A form field is addressed by its own
marker and stays its own target.

## What stays on the floor

- Structural container-heading transitions (`None <-> Some _` on `Box` or `SummaryList`), which add or remove the
  `<header>` element (and `.fuaran-card-body` on `Box`), and bound/i18n container headings.
- Style edits on nodes carrying a hydration island boundary (`data-fuaran-island`), a host-bound/i18n tooltip, or an
  unmapped display kind whose body reads the changed `Tone` / `Emphasis` field (`Metric`, `Callout`, `Progress`,
  `Toast`, `Fact`, `LabelValueRow`).
- Node-level `Accessibility` and `Tooltip` trait edits (`UpdateAccessibility`, `UpdateTooltip`).
- A row. The table is re-rendered once; there is no row-level patch.
- A bound text, a link's `Href`, and anything else whose value needs the host's sources or egress policy.

The falsifier for this decision is the table: a change that moved the floor's bytes out of `ReplaceFragment`, or
a tree whose writes are mostly unmapped display subtrees with large frames, would reopen it.
