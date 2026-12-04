# Which members `UpdateProp` reaches — the design and its ruling

**Status:** design for Phase 2948, **ruled 2026-12-03** (section 6). The implementation, on every host, is
Phase 2949, whose table is section 7. Section 9 rules the members typed by the reference host's message type
(Phase 2968, ruled 2026-12-04). This document changes no host and no corpus vector; the ruled
sentences are in `WIRE_FORMAT.md` section 3.4, *Which members `UpdateProp` reaches*.

The question has two parts:

1. Which top-level members of a kind an `UpdateProp` reaches, on every host.
2. Whether `UpdateProp` may write a binding-typed member, now that `ReplaceBinding` reaches every one
   of them (Phase 2942).

## 1. What the specification says today

`idl.json` describes the op as one that "sets one field of the addressed node's spec, addressed by a dotted
path". Section 3.4 gives the path grammar and says the segments resolve "through per-kind typed traversal (no
reflection – each kind's dispatch table declares its nested legs)". It then lists the nested legs (`Columns[i].Label`,
`TabHeaders[i].Disabled`, …) in a table. Its error mapping says that a path that is "grammatically valid but no
typed-traversal leg" is refused with `PathNotSupportedYet`, with "the kind's supported top-level fields" in the hint.

That is all the text says. It never states which top-level fields have a leg. So each host's table is its own,
and the text cannot say which one is right.

On binding-typed fields, section 3.4 says that "A kind's `ReplaceBinding` slots are exactly its binding-typed
fields", 27 in all (Phase 2942). It says nothing about `UpdateProp` at those fields.

## 2. The measurement

**The table below was re-measured for this phase (2026-12-03 to 2026-12-04), not re-read.** The first
measurement, taken for Phase 2942, was made on another machine, and its probe was not available here. The
probe was therefore rebuilt from the phase records and each host's own apply-family runner, and run on these
trees:

| Host | Tree |
|---|---|
| corpus (`wire-format-fixtures`) | `be6610e` |
| reference (F#, `fuaran-dotnet`) | `0146d0fb` |
| TypeScript (`fuaran-ts`) | `eb07454` |
| Python (`fuaran-py`) | `2e4b0a8` |
| Go (`fuaran-go`) | `0ef91cf` |
| Rust (`fuaran-rs`) | `c2a8553` (with `fuaran-core-rs` `eb763c9`, `fuaran-program-rs` `3c78ad0`) |

**Method.** The probe takes every declared top-level member of every kind in `idl.json`: 237 members across
44 kinds. For each kind it uses the smallest `nodes/` fixture of that kind as the tree. For each member it writes
one `UpdateProp`, with `path` set to the member's PascalCase field name, in up to two value variants:

- **A:** the member's value as the corpus spells it somewhere. For a binding-typed member it is a `State`
  binding object, and for a node position it is a `Text` node.
- **B:** a bare value of the member's type. For a binding-typed member it is a bare value of the binding's
  type argument.

That gives 414 cases. Each host decodes the tree and the op with its own decoders, applies the op with its own
apply engine and re-encodes the result, exactly as its `apply/` family runner does. A member is **reached** on a
host when a variant applies, or when the host refuses it with a code that shows it found the member
(`KindMismatch`, `LimitExceeded`). It is **not reached** when every variant is refused with `FieldNotFound`,
`PathNotSupportedYet` or `PathInvalid`, or when the op does not decode.

Each run also includes these checks:

- A `ReplaceBinding` companion for each binding-typed case (52 cases), so that the two ops' results can be
  compared tree for tree.
- The `DataGrid` nested legs the text lists.
- A second complete run, which produced byte-identical results.

**Result.** The hosts reach 122 (reference), 70 (Python) and 60 (TypeScript, Go, Rust) members. The sets are
nested:

- TypeScript, Go and Rust reach the same 60 members. These are the members that all five hosts reach.
- Python reaches those 60, plus 10 members of `Image` and `Media`.
- The reference host reaches Python's 70, plus 52 more.

So the hosts disagree at 62 members, and no host reaches a member the reference host does not. No host reaches
any of the 26 closure-typed members or node positions. The 26 are 14 closures and 12 nodes or node lists.

**What moved since the first measurement.** Nothing in reach. The per-host counts recorded in the Phase 2948
and 2949 records (reference 122, Python 70, TypeScript, Go and Rust 60) are reproduced exactly. The records' "they
differ at 109" is not reproduced, and the records do not say how it was counted. Two counts can be made today:

- Measured by reach, the hosts differ at **62** members.
- Measured by outcome (applied, or the exact refusal code), they differ at **127**.

The difference is that the hosts split between `FieldNotFound` and `PathNotSupportedYet` for a member none of
them reaches. That split is Phase 2950's question. Phases 2943, 2945, 2947 and 2954 landed in between, but each
changed `ReplaceBinding` or decoding, not `UpdateProp`'s reach.

**Binding-typed members.** All five hosts write **seven** binding-typed members by `UpdateProp`, not six. The
seventh is `LabelValueRow.Value`, beside `Metric.Value`, `Metric.Trend`, `Progress.Fraction`, `Link.Href`,
`Disclosure.Open` and `Stepper.ActiveStep`. No host writes any of the other 20 by `UpdateProp`. At the seven,
`UpdateProp` takes either a binding object or a bare value, and a bare value is stored as `Static`. On all five
hosts, the result is byte for byte the tree that `ReplaceBinding` produces with the same binding (14 of 14
comparisons per host). There is one exception: the reference host refuses `ReplaceBinding` at
`Stepper.ActiveStep` with a `Static` integer (section 8, finding 1).

**The nested legs.** On all five hosts, `Columns[i].Label` and `Columns[i].Format` apply and
`Columns[i].Field` is refused with `FieldNotFound`. `RowKeyField` applies on the reference host only. The text
files it as a nested path, but it is a top-level member of `DataGrid`.

**Where the op is spelled today.** Across the corpus, `UpdateProp` paths name `Label`, `Level`, `Text`, `Rows`,
`Value`, `Tone`, `Variant`, `Rel`, `Trend`, `Target`, `Download`, `Icon` and the nested legs. In the diff
producers, the reference host's diff writes a changed binding-typed member as `ReplaceBinding`. The Python diff
writes a granular `UpdateProp` for every member in its own field table, so the seven binding members are
included (`diff/goldens.json`, the `divergent` section).

## 3. The five-host table by kind

The hosts' sets are nested, so one band per member gives every host's verdict:

- **All five:** every host reaches the member.
- **Python + reference:** the reference and Python hosts reach it; the TypeScript, Go and Rust hosts do not.
- **Reference only:** only the reference host reaches it.
- **None:** no host reaches it.

The **Excluded** column lists the closure-typed members, the node positions and the three members whose value
can carry a node (`Switch.Cases`, `FragmentRef.Args`, `Mount.Inputs`); no host reaches any of them. A
superscript ᵇ marks a binding-typed member.

| Kind | Decl. | Excluded (closure / node) | All five | Python + reference | Reference only | None |
|---|---|---|---|---|---|---|
| Badge | 2 | - | Label, Variant | - | - | - |
| Box | 6 | Children | Heading | - | KeepTogether, BreakBefore | Layout, Role |
| Button | 7 | Tooltip | - | - | Label, Variant, Icon | OnClick, Disabledᵇ, Affordance |
| Callout | 5 | - | Body, Dismissable, Tone, Heading, Icon | - | - | - |
| Chart | 21 | OnPointClick | - | - | Kind, Stacked, XField, YFields, Title | Sourceᵇ, ValueFormat, XTitle, YTitle, Subtitle, LegendPosition, DataLabels, XScale, Annotations, Scale, WithheldField, Interval, SizeField, SortBy, PathField |
| CodeBlock | 5 | - | - | - | Code, Copyable, HighlightLines, Language, LineNumbers | - |
| Custom | 5 | - | - | - | - | ModuleId, ComponentId, Props, ContentHash, ExposedNodeIds |
| DataGrid | 21 | RowKey, OnRowClick | - | - | Editable, RowKeyField, Reorderable, KeepRowsTogether, RepeatHeader, Exportable | Columns, SortStateKey, PageSize, PageStateKey, DefaultSort, EditStateKey, EditOpKey, TransferInKey, TransferOutKey, WindowStateKey, RowTotalᵇ, Sourceᵇ, StaticRows |
| Disclosure | 5 | Children, OnToggle | DefaultOpen, Heading, Openᵇ | - | - | - |
| Drawing | 5 | - | - | - | - | Description, Shapes, Style, Title, ViewBox |
| Embed | 4 | - | - | - | Title | AspectRatio, Permissions, Srcᵇ |
| ErrorBoundary | 2 | Child, Fallback | - | - | - | - |
| Fact | 7 | - | Emphasis, Help, Icon, Label, Tone, Value, Reference | - | - | - |
| FileUpload | 11 | OnSelect | - | - | Accept, Label, Multiple, AcceptPaste, DropTarget, Capture, Destination, MaxBytes, MaxFiles | Disabledᵇ |
| Filters | 1 | - | - | - | - | Items |
| Form | 4 | - | - | - | SubmitLabel | Fields, OnSubmit, Disabledᵇ |
| FragmentDecl | 4 | Body | Name | - | - | Holes, Effect |
| FragmentRef | 2 | Args | Name | - | - | - |
| Heading | 3 | - | Level, Text, Variant | - | - | - |
| Icon | 4 | - | Icon, Size, Tone, Label | - | - | - |
| Image | 9 | - | - | Alt, Variant, Fit, AspectRatio, Loading, Expandable, Caption | - | Srcᵇ, SrcSet |
| LabelValueRow | 5 | - | Emphasis, Format, Label, Valueᵇ, Help | - | - | - |
| Link | 6 | - | Hrefᵇ, Label, Download, Rel, Target | - | - | Protection |
| List | 2 | - | - | - | Items, Ordered | - |
| Map | 5 | OnMarkerClick | - | - | CentreLatitude, CentreLongitude, Zoom | Sourceᵇ |
| Markdown | 2 | - | Text | - | - | Citations |
| Math | 2 | - | - | - | Source, Display | - |
| Media | 7 | - | - | Controls, Label, Loop | Transcript | Kind, Srcᵇ, Tracks |
| Metric | 12 | - | Label, Valueᵇ, Format, Tone, Weight, Emphasis, Trendᵇ, TrendFormat, TrendPolarity, Icon, Subtext | - | - | Comparisons |
| Modal | 7 | Children | - | - | Dismissable, Heading, Modality, Anchor | OnDismiss, Openᵇ |
| Mount | 5 | Inputs, OnBubble | - | - | - | Capabilities, Channel, ScopeId |
| Progress | 5 | - | Fractionᵇ, Indeterminate, Tone, Label, Caveat | - | - | - |
| ScrollArea | 4 | Children | - | - | Orientation, MaxHeight, MaxWidth | - |
| Select | 11 | OnChange, OnChangeMulti | - | - | Label, Placeholder | Sourceᵇ, Valueᵇ, Disabledᵇ, Multiple, Valuesᵇ, Affordance, Groups |
| Skeleton | 1 | - | Rows | - | - | - |
| Sparkline | 1 | - | - | - | - | Sourceᵇ |
| SplitPanel | 2 | Children | Weight | - | - | - |
| Stepper | 3 | Children, OnSelect | ActiveStepᵇ | - | - | - |
| SummaryList | 2 | Children | Heading | - | - | - |
| Switch | 5 | Cases, Default | - | - | - | AutoAdvanceMs, Onᵇ, StateKey |
| Tabs | 8 | Children, OnSelect, OnSelectTag | Orientation | - | - | ActiveIndexᵇ, TabHeaders, TabTags, ActiveTagᵇ |
| Text | 1 | - | Text | - | - | - |
| Toast | 4 | - | - | - | Dismissable, Message, Tone | Openᵇ |
| Tree | 4 | OnSelect | - | - | - | ExpandedStateKey, Items, SelectionStateKey |
| **Total** | **237** | **29** | **60** | **10** | **52** | **86** |

## 4. The options

Each option is costed in the same terms:

- what each host gains (a member that is refused today and applies under the option) or loses (a member that
  applies today and is refused under it);
- what a stored op stream meets;
- whether `UpdateProp` writes a binding-typed member;
- the sentences section 3.4 would need.

The members a host reaches today are always inside the 208 of options 1 and 1′, so a gain never reopens a member
another host refuses for a reason.

| Option | Members | Reference | TypeScript | Python | Go | Rust | Lost by any host |
|---|---|---|---|---|---|---|---|
| 1. Every declared member that is not a closure or a node position | 211 | +89 | +151 | +141 | +151 | +151 | none |
| 1′. Option 1, with a member that can hold a node counted as a node position | **208** | **+86** | **+148** | **+138** | **+148** | **+148** | **none** |
| 2. A per-kind list the text enumerates (the reference host's table) | 122 | 0 | +62 | +52 | +62 | +62 | none |
| 3. The floor all five share today | 60 | −62 | 0 | −10 | 0 | 0 | 72 member-hosts |
| 4. (considered) Members of a scalar type, plus the binding-typed ones | 171 | +53 −4 | +114 −3 | +104 −3 | +114 −3 | +114 −3 | 16 member-hosts |

### Option 1: every declared field that is not a closure or a node position (211)

**Reach.** The member set is a rule on the schema. A host can derive it from `idl.json`, and a vector can be
written per member mechanically. A member that a later revision declares is reached on the day it is declared,
and the text does not change. Each host gains 89 to 151 members, and no host loses one.

**Stored streams.** Nothing that applies on any host today is refused. A stream that stopped on the TypeScript,
Go, Rust or Python host at a member only the reference host reached now applies there, as it did on the
reference host. This is the only behaviour change, and it is from refused to applied.

**Binding-typed members.** These are declared fields, so all 27 are reached. The seven written today keep
applying, and the other 20 gain `UpdateProp` as a second spelling of `ReplaceBinding`. To keep one meaning, the
text must say that `UpdateProp` at a binding-typed member *is* `ReplaceBinding` at that slot. If it does not,
the rules for multi-select `Value`, for `On` over `stateKey` and for an unreadable `Static` value would need a
second statement.

**The weakness.** A node position counts only the members whose top-level type is a node or a list of nodes.
Three members carry nodes inside a record or a map: `Switch.Cases` (each case holds a node), `FragmentRef.Args`
and `Mount.Inputs` (a `FragmentArg` can hold a node; section 3.4's DAG text already walks them). Under option 1,
an `UpdateProp` at one of them installs nodes. It then needs the id-uniqueness and node-count checks that only
the structural ops and `EditNode` carry today, and its concurrency footprint would have to read the nodes it
adds.

**Drafted sentences.** These are the same as option 1′ below, without its second "node" clause.

### Option 1′: the same rule, with a member that can hold a node counted as a node position (208)

This is option 1 with the weakness closed. The three members above join the excluded set, so `UpdateProp` never
adds, removes or replaces a node: nodes enter and leave a tree by the structural ops and `EditNode` only. No
host reaches any of the three today, so the change costs no host anything against option 1. Each host's gain is
three fewer.

**Binding-typed members.** These are as option 1: all 27 are reached, and each applies as `ReplaceBinding` at
that slot. All seven members written today keep applying, with the result they have today: section 2 measured
it equal to `ReplaceBinding`'s on every host.

**Drafted sentences** (the ones the ruling commits):

> #### Which members `UpdateProp` reaches (Phase 2948)
>
> **A top-level `path` reaches every member the addressed node's kind declares** (`idl.json`, the kind's
> `fields`), named by its PascalCase field name, **except a closure-typed member and a member that holds a
> node.** A closure-typed member (type `fn`: `OnRowClick`, `RowKey`, `OnSelect`, …) has no wire value an op
> could carry (§4). A member that holds a node is one whose type is a node or a list of nodes (`Children`,
> `Child`, `Fallback`, `Body`, `Default`), or one whose value can carry a node (`Switch.cases`,
> `FragmentRef.args`, `Mount.inputs`). A node enters and leaves a tree only by `EditNode`, `ReplaceRoot` and the
> structural ops, so `UpdateProp` never adds, removes or replaces one. The member's value is read by its own
> decode rule (above), whatever its type, so a list, record, union or map member takes its whole wire value.
> The rule is stated on the schema and not as a list. It admits 208 of the 237 members `idl.json` declares,
> and a member a later revision declares is reached as soon as it is declared. Any other top-level path is
> refused and the tree is unchanged: an undeclared name, a closure-typed member, or a member that holds a node.
> The codes are those of the error mapping below (*`UpdateProp.path` grammar*).
>
> **A binding-typed member is reached, and applies as `ReplaceBinding` at that slot.** At each of the 27
> binding-typed members, the op's `value` is read as the decoder reads that member: a binding object, or a bare
> value, which it reads as `Static` (the lenient shape table, §3.6). The result is exactly that of a
> `ReplaceBinding` naming the member as its slot, with that binding. Every rule of *`ReplaceBinding` reaches
> every binding-typed field* therefore holds, including the multi-select `Value`, `On` over a switch spelled
> with `stateKey`, and the `Static` value the slot cannot read. The two ops are two spellings of one edit, and a
> stream may carry either.

It also needs one sentence in the path grammar, after "each kind's dispatch table declares its nested legs":
"Which top-level members a path may name is the rule of *Which members `UpdateProp` reaches* above; the
dispatch table adds only the nested legs below."

### Option 2: a per-kind list the text enumerates (122)

**Reach.** Section 3.4 would carry a table of the top-level members each kind admits. Only one list loses no
host anything: the reference host's 122, since every other host's set is inside it. The TypeScript, Go and
Rust hosts gain 62 each, and the Python host gains 52.

**Stored streams.** These are as option 1: nothing that applies today is refused.

**Binding-typed members.** The list names exactly the seven written today. The other 20 stay `ReplaceBinding`
only, for no reason the text could state. For example, `Progress.Fraction` would be writable and
`Sparkline.Source` would not.

**The weakness.** The list has no principle behind it. It records which legs one host happened to write:
`Box.KeepTogether` is in and `Box.Layout` is out, and `Chart.Title` is in while `Chart.XTitle` is out. Every new
kind or member then needs its own entry in the text before any host may give it a leg. Otherwise a host adds the
leg first and the text copies it, which is how the five tables drifted apart, and that drift is what this phase
exists to remove.

**Drafted sentences:**

> **A top-level `path` reaches exactly the members the table below names for the addressed node's kind**, each
> by its PascalCase field name, and any other top-level path is refused with the tree unchanged. *(a 44-row
> table of the reference host's 122 members)* At the binding-typed members it names (`Metric.Value`,
> `Metric.Trend`, `LabelValueRow.Value`, `Progress.Fraction`, `Link.Href`, `Disclosure.Open`,
> `Stepper.ActiveStep`), `UpdateProp` applies as `ReplaceBinding` at that slot. Every other binding-typed field
> is written by `ReplaceBinding` only.

### Option 3: the floor all five share today (60), the rest refused everywhere

**Reach.** This is the cheapest option in host changes: only the reference and Python hosts change, and they
only remove legs.

**Stored streams.** This option breaks them. A stream that applies today on the reference host at any of its 62
extra members, or on the Python host at its 10, is refused there. Examples are `Chart.Title`, `CodeBlock.Code`,
`DataGrid.RowKeyField`, `Image.Alt`, `Modal.Heading` and `Toast.Message`. A consumer replaying a stored history
stops at the first one. The streams most likely to hold such ops are AI-authored ones and the Python diff
producer's granular output, which uses `Image.Alt` among others.

**Binding-typed members.** The floor includes the same seven, so the binding answer is the same arbitrary seven
as option 2.

**The weakness.** This is a list with no principle and a breaking cost. Its only merit is that it is small.

**Drafted sentences:** these are as option 2, with the 60-member table, plus one sentence that names the 72
member-hosts it removes and the stability record each changed host carries.

### Option 4 (considered, not proposed): a member of a scalar type

The rule would be that `UpdateProp` writes primitives, enums, `TextSource` and lists of primitives, and that
`ReplaceBinding` writes the binding-typed members. It loses `Metric.Format`, `Metric.TrendFormat` and
`LabelValueRow.Format` (`CellFormat`) on every host, and `List.Items` on the reference host. Those are members
in today's floor, so stored streams break. It also leaves record- and union-typed members (`Box.Layout`,
`Chart.Interval`) unwritable without an `EditNode`. So it fails the stored-stream test, and it is not proposed.

### Should `UpdateProp` write a binding-typed member at all?

Every option above keeps the seven members that all hosts write today. The alternative is that `UpdateProp`
never writes a binding-typed member and `ReplaceBinding` is the only op that does. That makes the seven refused
on all five hosts, so every stored stream that uses them breaks. The Python diff already emits such ops, and
an AI author's natural spelling of "set the metric to 42" is `UpdateProp Value 42`. Keeping a hand-made
exception for the seven would be a host-history exception in the text.

The answer that keeps every stream applying and needs no exception is "yes, and it means `ReplaceBinding`".
Section 2 measured that this is already what all five hosts do at the seven. The one gap is the reference host's
`ReplaceBinding` refusal of a well-typed integer or list `Static` (section 8, finding 1), which is a defect of
that op, not of this reading.

## 5. Recommendation

The recommendation is **option 1′**: `UpdateProp` reaches every declared member except a closure-typed member
and a member that holds a node. At a binding-typed member it applies as `ReplaceBinding` at that slot. Four
reasons, in the order the language contract weighs them:

1. **One rule every host can state and test.** The rule is a predicate over `idl.json`, not a list. A host can
   derive its table from `idl.json`. The corpus can pin a
   vector per member mechanically, and a reviewer can check a host against one sentence.
2. **Stored op streams keep applying.** No host loses a member. Every op that applies anywhere today still
   applies there, and every op the other hosts refused at a member the reference host reached now applies
   everywhere. That is the only kind of change a replayed history can meet.
3. **No host-specific exception.** The seven binding-typed members are not special-cased. They follow from the
   same rule as the other 20. Their meaning is borrowed whole from `ReplaceBinding`, so the binding rules are
   stated once.
4. **Durable as the schema grows.** A member a later revision declares is reached on the day it is declared,
   with no text to amend and no host to follow. The two exclusions are principled: a closure has no wire value,
   and a node changes the tree's structure, which belongs to the structural ops.

**What it costs.** It is the largest implementation of the options: 148 members on each of the TypeScript, Go
and Rust hosts, 138 on Python and 86 on the reference host. Phase 2949's own stop decides whether that is one
phase or a split by kind. The cost is paid once, and it buys the absence of any further reach question. The
cheaper options buy a list that the next kind reopens.

**Why 1′ and not 1.** No host reaches any of the three node-carrying members today, so excluding them costs
nothing. Admitting them would make `UpdateProp` a structural op in disguise, which would need its own
id-uniqueness, node-count and footprint rules.

## 6. The ruling

Ruled: option 1′ — `UpdateProp` reaches every declared member of the addressed node's kind except a closure-typed member and a member that holds a node (208 of 237 today), and at each of the 27 binding-typed members it applies as `ReplaceBinding` at that slot. Ruled under the operator's standing autonomous approval of 2026-12-03 (driver drv-t2-2948); the operator may overturn it before Phase 2949 is taken.

The ruled sentences are committed to `WIRE_FORMAT.md` section 3.4. They are option 1′'s drafted sentences
(section 4), plus the one-line pointer in the path grammar. No vector and no host changed in this phase.

## 7. Ruled table for Phase 2949

Per kind, the table gives:

- the number of members `UpdateProp` reaches under the ruling;
- what each host gains;
- the members all five refuse.

**No host loses a member.** Every member a host reaches today is inside the ruled set. The TypeScript, Go and
Rust columns are one column because those three hosts' tables are identical today. A superscript ᵇ marks a
binding-typed member: it is gained as an `UpdateProp` that applies as `ReplaceBinding` at that slot.

| Kind | Reached (ruled) | Reference gains | Python gains | TypeScript, Go and Rust gain | Refused by all five |
|---|---|---|---|---|---|
| Badge | 2 | - | - | - | - |
| Box | 5 | Layout, Role | Layout, Role, KeepTogether, BreakBefore | Layout, Role, KeepTogether, BreakBefore | Children |
| Button | 6 | OnClick, Disabledᵇ, Affordance | Label, OnClick, Variant, Icon, Disabledᵇ, Affordance | Label, OnClick, Variant, Icon, Disabledᵇ, Affordance | Tooltip |
| Callout | 5 | - | - | - | - |
| Chart | 20 | Sourceᵇ, ValueFormat, XTitle, YTitle, Subtitle, LegendPosition, DataLabels, XScale, Annotations, Scale, WithheldField, Interval, SizeField, SortBy, PathField | Kind, Sourceᵇ, Stacked, XField, YFields, Title, ValueFormat, XTitle, YTitle, Subtitle, LegendPosition, DataLabels, XScale, Annotations, Scale, WithheldField, Interval, SizeField, SortBy, PathField | Kind, Sourceᵇ, Stacked, XField, YFields, Title, ValueFormat, XTitle, YTitle, Subtitle, LegendPosition, DataLabels, XScale, Annotations, Scale, WithheldField, Interval, SizeField, SortBy, PathField | OnPointClick |
| CodeBlock | 5 | - | Code, Copyable, HighlightLines, Language, LineNumbers | Code, Copyable, HighlightLines, Language, LineNumbers | - |
| Custom | 5 | ModuleId, ComponentId, Props, ContentHash, ExposedNodeIds | ModuleId, ComponentId, Props, ContentHash, ExposedNodeIds | ModuleId, ComponentId, Props, ContentHash, ExposedNodeIds | - |
| DataGrid | 19 | Columns, SortStateKey, PageSize, PageStateKey, DefaultSort, EditStateKey, EditOpKey, TransferInKey, TransferOutKey, WindowStateKey, RowTotalᵇ, Sourceᵇ, StaticRows | Columns, Editable, RowKeyField, SortStateKey, PageSize, PageStateKey, DefaultSort, EditStateKey, EditOpKey, Reorderable, TransferInKey, TransferOutKey, KeepRowsTogether, RepeatHeader, Exportable, WindowStateKey, RowTotalᵇ, Sourceᵇ, StaticRows | Columns, Editable, RowKeyField, SortStateKey, PageSize, PageStateKey, DefaultSort, EditStateKey, EditOpKey, Reorderable, TransferInKey, TransferOutKey, KeepRowsTogether, RepeatHeader, Exportable, WindowStateKey, RowTotalᵇ, Sourceᵇ, StaticRows | RowKey, OnRowClick |
| Disclosure | 3 | - | - | - | Children, OnToggle |
| Drawing | 5 | Description, Shapes, Style, Title, ViewBox | Description, Shapes, Style, Title, ViewBox | Description, Shapes, Style, Title, ViewBox | - |
| Embed | 4 | AspectRatio, Permissions, Srcᵇ | AspectRatio, Permissions, Srcᵇ, Title | AspectRatio, Permissions, Srcᵇ, Title | - |
| ErrorBoundary | 0 | - | - | - | Child, Fallback |
| Fact | 7 | - | - | - | - |
| FileUpload | 10 | Disabledᵇ | Accept, Label, Multiple, Disabledᵇ, AcceptPaste, DropTarget, Capture, Destination, MaxBytes, MaxFiles | Accept, Label, Multiple, Disabledᵇ, AcceptPaste, DropTarget, Capture, Destination, MaxBytes, MaxFiles | OnSelect |
| Filters | 1 | Items | Items | Items | - |
| Form | 4 | Fields, OnSubmit, Disabledᵇ | Fields, OnSubmit, SubmitLabel, Disabledᵇ | Fields, OnSubmit, SubmitLabel, Disabledᵇ | - |
| FragmentDecl | 3 | Holes, Effect | Holes, Effect | Holes, Effect | Body |
| FragmentRef | 1 | - | - | - | Args |
| Heading | 3 | - | - | - | - |
| Icon | 4 | - | - | - | - |
| Image | 9 | Srcᵇ, SrcSet | Srcᵇ, SrcSet | Alt, Srcᵇ, Variant, Fit, AspectRatio, Loading, SrcSet, Expandable, Caption | - |
| LabelValueRow | 5 | - | - | - | - |
| Link | 6 | Protection | Protection | Protection | - |
| List | 2 | - | Items, Ordered | Items, Ordered | - |
| Map | 4 | Sourceᵇ | CentreLatitude, CentreLongitude, Sourceᵇ, Zoom | CentreLatitude, CentreLongitude, Sourceᵇ, Zoom | OnMarkerClick |
| Markdown | 2 | Citations | Citations | Citations | - |
| Math | 2 | - | Source, Display | Source, Display | - |
| Media | 7 | Kind, Srcᵇ, Tracks | Kind, Srcᵇ, Tracks, Transcript | Controls, Kind, Label, Loop, Srcᵇ, Tracks, Transcript | - |
| Metric | 12 | Comparisons | Comparisons | Comparisons | - |
| Modal | 6 | OnDismiss, Openᵇ | Dismissable, OnDismiss, Openᵇ, Heading, Modality, Anchor | Dismissable, OnDismiss, Openᵇ, Heading, Modality, Anchor | Children |
| Mount | 3 | Capabilities, Channel, ScopeId | Capabilities, Channel, ScopeId | Capabilities, Channel, ScopeId | Inputs, OnBubble |
| Progress | 5 | - | - | - | - |
| ScrollArea | 3 | - | Orientation, MaxHeight, MaxWidth | Orientation, MaxHeight, MaxWidth | Children |
| Select | 9 | Sourceᵇ, Valueᵇ, Disabledᵇ, Multiple, Valuesᵇ, Affordance, Groups | Label, Sourceᵇ, Valueᵇ, Placeholder, Disabledᵇ, Multiple, Valuesᵇ, Affordance, Groups | Label, Sourceᵇ, Valueᵇ, Placeholder, Disabledᵇ, Multiple, Valuesᵇ, Affordance, Groups | OnChange, OnChangeMulti |
| Skeleton | 1 | - | - | - | - |
| Sparkline | 1 | Sourceᵇ | Sourceᵇ | Sourceᵇ | - |
| SplitPanel | 1 | - | - | - | Children |
| Stepper | 1 | - | - | - | Children, OnSelect |
| SummaryList | 1 | - | - | - | Children |
| Switch | 3 | AutoAdvanceMs, Onᵇ, StateKey | AutoAdvanceMs, Onᵇ, StateKey | AutoAdvanceMs, Onᵇ, StateKey | Cases, Default |
| Tabs | 5 | ActiveIndexᵇ, TabHeaders, TabTags, ActiveTagᵇ | ActiveIndexᵇ, TabHeaders, TabTags, ActiveTagᵇ | ActiveIndexᵇ, TabHeaders, TabTags, ActiveTagᵇ | Children, OnSelect, OnSelectTag |
| Text | 1 | - | - | - | - |
| Toast | 4 | Openᵇ | Dismissable, Message, Openᵇ, Tone | Dismissable, Message, Openᵇ, Tone | - |
| Tree | 3 | ExpandedStateKey, Items, SelectionStateKey | ExpandedStateKey, Items, SelectionStateKey | ExpandedStateKey, Items, SelectionStateKey | OnSelect |
| **Total** | **208** | **86** | **138** | **148 each** | **29** |

## 8. What Phase 2949 meets, and findings outside this phase

These were measured by the probe. Each one is either inside Phase 2949's files or named for the phase that
owns it. None was fixed here.

1. **The reference host's `ReplaceBinding` refuses a well-typed `Static` integer or list.** The other four hosts
   apply these. The reference host refuses them with `KindMismatch` when the op is decoded by
   `JsonDecode.decodeOp` and applied by `Apply.apply`, which is the path its `apply/` runner uses:
   - `{"$type":"Static","value":2}` at `Stepper.ActiveStep`, `DataGrid.RowTotal` and `Tabs.ActiveIndex`
     ("Unable to cast … `System.Double` to … `System.Int32`");
   - a list `Static` at `Sparkline.Source`, `Select.Values`, `Select.Source` and `Map.Source`.

   No corpus vector accepts such a value, so nothing pins it. Under the ruling, `UpdateProp` at those members
   applies as `ReplaceBinding`. So the reference host's `UpdateProp Stepper.ActiveStep 2`, which applies today,
   must keep agreeing with its `ReplaceBinding`. `Apply.fs` is in Phase 2949's files.
2. **The Go host refuses a `Static` envelope at a plain-value member.** `UpdateProp Progress.Indeterminate
   {"$type":"Static","value":false}` is refused there with `KindMismatch`. The other four hosts unwrap the
   envelope, as the lenient shape table of §3.6 reads that member at decode. This is a question about how the
   value is read, not about reach. Read with the §3.6 table, the ruled sentence ("read by its own decode rule")
   sides with the four.
3. **`DataGrid.RowKeyField` is filed in the nested-leg table** although it is a top-level member. Under the
   ruling it is reached as a top-level member, so the row is redundant. Phase 2949 owns `WIRE_FORMAT.md` and can
   drop the row with its vectors. `Columns[i].Field` is reached by no host (each answers `FieldNotFound`), as
   Phase 2949 records.
4. **`Select.Value` was measured on a multi-select.** The probe's `Select` tree is the smallest `Select`
   fixture, which is a multi-select. There `Value` is refused by the `ReplaceBinding` rule (Phase 2954), and
   under the ruling it stays refused. Phase 2949's vectors for `Select.Value` need a single-select tree.
5. **The refusal codes split.** At a member no host reaches, the hosts split between `FieldNotFound` and
   `PathNotSupportedYet`, and a closure value is refused at decode on three hosts and at apply on two. Those are
   Phases 2950 and 2951. The ruled text names no code: it says "refused" and points to the error mapping.

## 9. The members typed by the message type (Phase 2968)

Section 6 reaches six members whose type the reference host makes generic in its message type `'Msg`:
`Button.OnClick`, `Form.OnSubmit` and `Modal.OnDismiss` (`Action<'Msg>`), `DataGrid.Columns`
(`ColumnErased<'Msg> list`), `Form.Fields` (`FormField<'Msg> list`) and `Filters.Items` (`FilterSpec<'Msg> list`).
The other four hosts hold untyped wire trees and write all six. The reference host holds two kinds of tree: a
wire-decoded tree (`'Msg = obj`, what its decoder produces) and a typed tree (an application's own `'Msg`, holding
in-process messages and closures). The ruled sentence names no exception, so this section rules what an `UpdateProp`
at one of the six does to each.

### 9.1 What was measured

The probe re-ran the six corpus vectors and nine more values on the same trees, on all five hosts, and on the
reference host on both kinds of tree (the typed tree holding an in-process `Dispatch` at each action member):

- **Before this phase the reference host wrote none of the six**, on either tree: every case was refused with
  `PathNotSupportedYet`, and the in-process value was left as it was.
- **The other four hosts write all six and agree byte for byte**, including the values that hold an in-process
  message (a `Dispatch`, a `Call` with `onResult`, a `Chain` holding a `Dispatch`) and the handler placeholders in a
  column, a form field and a filter. A wrongly shaped value is `KindMismatch` on all four.
- **Only an action can hold a message in its decoded form.** The node decoder reads each handler of a column cell,
  form field or filter as presence only, to an inert closure returning `Chain []`, and a `Custom` cell to a
  placeholder node. So the three lists' decoded forms hold no message, and they mean the same at any `'Msg`. An
  action is decoded whole except at three positions, `Dispatch`, `Call.onResult` and `ReadFileBody.onRead`, which
  hold the in-process message as the `"<closure>"` placeholder; they are reachable through `Chain`, `Confirm` and
  `Choose`.

So the question narrows to one case: an action whose decoded form holds the placeholder, written into a typed tree
whose message type cannot hold it.

### 9.2 The options

**Option 1: written on a wire-decoded tree, refused on a typed tree with a named code.**

- *Cost.* The typed tree, which is the reference host's authoring surface, loses all six to `UpdateProp`, even where
  the value means the same on every tree (a `Navigate`, an empty column list). One op stream applies to a document's
  wire-decoded tree and not to its typed tree. The engine has to tell the two trees apart at run time; under Fable,
  which erases generics, it cannot, so the Fable build would have to give both trees one answer. No new code can
  name the refusal, because `ApplyError`'s codes are a public closed union; it would reuse `PathNotSupportedYet`.
- *Gain.* A short statement about typed trees.

**Option 2: written on both trees; the wire action's decoded form replaces the in-process value where the member's
type admits it, and is refused otherwise.**

- *Cost.* On a typed tree a wire write replaces in-process handlers with inert ones (a column's `onEdit`, a field's
  `onChange`), because that is what the wire value says. A caller who wants to keep them passes the typed value in
  process (`PropValue.Native`, written as it is), or edits one item through the nested legs of section 3.4. The
  decoders of the four member types become generic in the message type, so one rule reads the value at the tree's
  type; they are private, and no public type moves. Under Fable the two trees are one runtime type, so the
  placeholder is written there, as a cast-guarded binding payload is (Phase 191). The typed-tree refusal is
  `KindMismatch`: the value's decoded form is not a value of the member's type on that tree, which is that code's
  meaning.
- *Gain.* No host loses a member, and the reference host reaches all six on every tree for every value that means
  the same on every tree. The refusal falls only on an action holding a message, and only on a typed tree, where the
  message could not be held in any case. The corpus pins the wire half on all five hosts.

**Option 3: excluded from reach on every host, by amending the ruled sentence.**

- *Cost.* The TypeScript, Python, Go and Rust hosts lose six members they write today, and a stored stream that
  applies there stops applying. Phase 2948's principle (section 5, reason 2) forbids that unless ruled. The amended
  sentence would carry an exception that exists because of one host's type system, in a specification that is
  otherwise host-neutral.
- *Gain.* No typed-tree question to answer.

### 9.3 The ruling

Option 2, because it is the only one under which no host loses anything: the four hosts keep the six, the reference
host gains them on both its trees, and the one refusal it keeps is of a message its typed tree could not hold by any
route.

**Ruled (Phase 2968): a member typed by the reference host's message type is reached on every tree, and a typed tree refuses only a message the wire cannot carry.** Six reached members have a type the reference host makes generic in its message type: `Button.OnClick`, `Form.OnSubmit` and `Modal.OnDismiss` (an `Action`), and `DataGrid.Columns`, `Form.Fields` and `Filters.Items` (lists whose cells and controls carry handlers). An `UpdateProp` at one of them reads its value by the member's own decode rule, as at any member, and writes the decoded form. A handler in a column, a form field or a filter is read as present and inert, so the three lists' decoded forms hold no message and are written on every tree. An action can hold one: a `Dispatch`, a `Call`'s `onResult` and a `ReadFileBody`'s `onRead` hold an in-process message, which the wire carries only as the `"<closure>"` placeholder. A wire tree holds the placeholder as written. A tree typed by a message type that cannot hold the placeholder refuses such an action with `KindMismatch` and is unchanged; an action that holds no message is written there, replacing the one it held. Ruled under the operator's standing autonomous approval of 2026-12-03 (driver drv-t2-2968); the operator may overturn it, for option 1 (a typed tree refuses all six) or option 3 (no host reaches them).

The ruled paragraph is committed to `WIRE_FORMAT.md` section 3.4, under *Which members `UpdateProp` reaches*, and to
`docs/DECISIONS.md` as D57, in the same words.

### 9.4 What landed with it

- The generated table (`UpdatePropReach.fs`, from `WireShapes.fs`) writes the six, through new internal readers in
  `JsonDecode.Coerce`: the action reader (`decodeActionAs`) is the node decoder's own rule, generic in the message
  type and told what a message position becomes on the tree; the three list readers are the node decoder's
  column, form-field and filter rules, generic in the message type. `Apply.fs`'s hand arms for the six go.
- The corpus gains three vectors at the six whose value holds a message or a handler (a `Dispatch` at
  `Button.OnClick`, a `Call`'s `onResult` at `Form.OnSubmit`, an `Editable` cell's `onEdit` in `DataGrid.Columns`),
  the agreement of all five hosts; and the reference host's `proposed` list loses the six ids. The typed-tree
  behaviour is pinned by host tests in `OpsApplyTests.fs`.
- After this phase the reference host reaches every member of the ruled table except the binding-typed members,
  which are Phase 2966's.

## Appendix: the probe

The probe is kept with the phase's records, outside this repository, as one script and its parts. It is
re-runnable on any five host trees. It consists of:

- a case generator over `idl.json` and `nodes/`;
- one runner per host, each calling that host's own decode, apply and encode exactly as its `apply/` runner
  does;
- a fold into the per-member table, the by-kind bands above and the ruled table;
- the `ReplaceBinding` comparison;
- the nested-leg check.

Two full runs on the trees in section 2 produced byte-identical results.
