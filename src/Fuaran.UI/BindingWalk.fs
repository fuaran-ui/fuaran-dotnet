module Fuaran.UI.BindingWalk

// ============================================================================
//  Cross-tree binding collection for validation (Phase 427; the shared walk
//  Phases 421 / 424 / 425 deferred).
//
//  `PreEmitValidate` needs tree-wide facts the per-node checks can't see: which
//  filters / state keys / selections / queries the tree READS (wherever a
//  `Binding<'T>` or `TextSource` appears, in any spec slot), and which filters
//  the tree DECLARES (Filters-node chips). This module is that single walk —
//  a validation-oriented projection of every binding usage, tagged with the
//  reading node's id.
//
//  THE ONE WALK (Phase 2069). The renderer's reactive subscriptions are a
//  projection of this walk's uses (`renderFacts`, `reactiveKeysOf`), so a new
//  binding-bearing field on any spec — or a new `NodeKind` / `Binding` /
//  `TextSource` case — extends this walk once and reaches validation and
//  subscription together.
//
//  Fable-compatible — no reflection, no server-only API; pattern-matching
//  only (the walk reads key/name strings off each binding, staying generic
//  over `'T` with no type-erasure hazard).
// ============================================================================

open Fuaran.UI.Types
open Fuaran.Core

/// One observed binding usage — the validation-oriented projection of a
/// `Binding<'T>` read. `Query` carries its `dependsOn` filter names so the
/// consumption-union checks (decorative filter / dangling dependency) can be
/// derived without a second walk. A `Transform` param whose source is a
/// `Binding.Filter` surfaces as `TransformParamFilter` (a declared edge the
/// dangling check must verify against the declared chips), distinct from a
/// plain `Filter` value read (a display read a host may legitimately feed
/// without a chip). `TransformParam` records each declared param name with
/// whether the pipeline's `paramsOf` derivation actually references it.
/// Phase 1615 — one `Binding.Transform` SITE: everything about a reader's
/// recompute that the tree already says, gathered where the walk sees it
/// rather than re-derived by each consumer that needs it.
///
/// Three consumers used to re-derive this by hand — the renderer's live path
/// (which rebuilds the site key from the source binding and the pipeline), the
/// schema-grounding rules FUARAN086 / FUARAN114 (which re-match the reader's
/// own `source` slot to reach `SchemaWalk`), and any diagnostic that wants to
/// say WHICH live sources a tree holds. Phase 1179's outcome recorded the walk
/// as deliberately untouched, on the ground that
/// `BindingUse.TransformStateSource(key, hasDefault)` carries no pipeline and
/// so "a refresh site cannot be identified statically". This record is that
/// deferral discharged; the existing case stays exactly as it is.
type TransformSiteFacts =
    {
        /// The identity a session-held `ILiveTransformStore` keeps this
        /// reader's primed state under — `BindingWalk.liveSiteKey` over the
        /// site's own two halves.
        ///
        /// `None` in the two cases where the walk cannot know it, and the
        /// distinction is deliberate rather than an omission:
        ///
        ///  - a `TransformSource.Data` source is not a live site at all —
        ///    nothing re-evaluates it on a state write, so nothing keys it
        ///    HERE (the renderer keys its evaluation itself, by `dataSiteKey`
        ///    over the pipeline closed over its params — Phase 1761);
        ///  - a Transform declaring `params` evaluates an EFFECTIVE pipeline
        ///    (list params substituted, unbound filters pruned) that is a
        ///    render-time fact, so a key derived from the pipeline as carried
        ///    would name a site the store never sees. The walk declines rather
        ///    than guesses, exactly as `SchemaKnowledge` declines an open
        ///    schema.
        SiteKey: string option
        /// True when the source is `TransformSource.Live` — a slot something
        /// writes and this reader re-evaluates.
        ///
        /// It is carried rather than inferred from `SiteKey.IsSome`, because
        /// that inference is WRONG: a parameterised live source declines its
        /// key (see above) and would read as a `Data` one. The schema-grounding
        /// rules switch on this, and a `Data` source read as live — or the
        /// reverse — is a rule firing on a tree it was never meant to see.
        IsLive: bool
        /// The state key a LIVE source reads, when its channel is
        /// `Binding.State`. `None` for every other channel (`Query`,
        /// `Selection`, …) and for a `Data` source.
        StateKey: string option
        /// The `DataSource` the pipeline runs over — the `Data` arm's own
        /// source, or the `Live` arm's decode-time initial snapshot.
        Source: Fuaran.Core.DataSource
        /// The pipeline as the tree carries it.
        Pipeline: Fuaran.Compute.Transform list
        /// The reader's SLOT, when the reading node's own arm named it —
        /// `Some "source"` on a grid / chart / map row feed. `None` on every
        /// other binding-bearing slot, and on a Transform nested inside
        /// another binding (a `Format`'s source, a `Local`'s `initialFrom`):
        /// such a site is real and is enumerated, but it is not the SLOT's
        /// site, and a rule asking "what does this grid's source produce" must
        /// not be answered about a binding one level in.
        Slot: string option
        /// The row-identity column the READING NODE declares — a grid's
        /// `rowKeyField`, which is the column whose value identifies a row and
        /// therefore exactly what `LiveTransformStore.Evaluate`'s
        /// `identityColumn` argument wants. `None` on every reader that
        /// declares none; the store's own default is "none declared", which is
        /// correct on every site and restricting on none.
        IdentityColumn: string option
        /// Fuaran-UI Phase 1761 — the CHANNEL a live source reads, as the uses
        /// `usesOfBinding` reports for it, where a use can name it: `[State k]`
        /// for a `Binding.State` source, `[Query(name, dependsOn)]` for a
        /// query, `[Filter name]`, `[Selection id]`, and the same through a
        /// wrapping `Format`. EMPTY for a `Data` source and for a live source
        /// that reads through something no use names — a `Local`'s buffer, a
        /// nested `Transform`, a `Computed` closure, `Now`, an `Invoke`, a
        /// `Static` — which a consumer must therefore treat as unnamed.
        ///
        /// Carried HERE and not added to `Uses`: widening `Uses` would move the
        /// consumption-union rules' verdicts (the Phase 865 reasoning), while a
        /// consumer asking "which channel does this reader re-evaluate on" —
        /// the binding graph — needs the answer for every channel, not only the
        /// state one `StateKey` names.
        SourceUses: BindingUse list
        /// Fuaran-UI Phase 2069 — every use a live source reads THROUGH, where
        /// `SourceUses` stops at what names a channel. A `Local`'s `initialFrom`,
        /// a nested `Transform`, an `I18n`'s args: a write to any of them moves
        /// the source, so the reactive projection subscribes them, while a
        /// consumer naming the channel must not read them as the channel. EMPTY
        /// for a `Data` source and for a `Binding.State` source, whose read
        /// `TransformStateSource` already carries.
        SourceReads: BindingUse list
    }

and [<RequireQualifiedAccess>] BindingUse =
    | State of key: string
    | Filter of name: string
    | Selection of targetNodeId: string
    | Query of name: string * dependsOn: string list
    | TransformParamFilter of name: string
    | TransformParam of name: string * referenced: bool
    /// A `Binding.Computed` read (Phase 932). The closure is handed the WHOLE
    /// `BindingContext.State` bag, so WHICH keys it reads is unknowable
    /// statically. Recorded as a usage rather than dropped, so a rule reasoning
    /// from the ABSENCE of a read can tell "nothing reads this key" apart from
    /// "this tree cannot be analysed" — the difference between a finding and a
    /// false accusation.
    | Computed
    /// Phase 865 — a `Binding.Transform` whose SOURCE slot
    /// (`TransformSource.Live`) is a `Binding.State`, carrying the key and
    /// whether THAT slot declares its own `defaultValue`. FUARAN105's subject.
    ///
    /// **It IS a `State` read, and it reaches both projections.** Phase 865
    /// recorded it as its own case and deliberately withheld it from
    /// `StateKeyFacts.Reads` and `TreeBindingFacts.Uses`, on the ground that
    /// folding it in would NARROW FUARAN098 (a shipped Warning) on trees that
    /// fire it today — a behaviour change outside the remit of adding a
    /// Warning. That deferral is now discharged, because the narrowing was
    /// MEASURED rather than assumed, and because the walk was contradicting the
    /// renderer beside it:
    ///
    ///  - `Render.keysOfBinding`'s `TransformSource.Live` arm has SUBSCRIBED
    ///    this slot since Phase 818 — a `SetState` on the source key
    ///    re-evaluates the pipeline and re-renders every reader — so a rule
    ///    saying "nothing in the tree reads this key" was denying an edge the
    ///    renderer honours. That is precisely the asymmetry the Phase 936
    ///    walk-conformance census exists to catch, and it went undetected only
    ///    because no census row carried a Transform. One does now.
    ///  - The narrowing measured empty. Over all 157 corpus node fixtures the
    ///    fold changed ONE fixture's read set (`badge-transform-live`, which
    ///    fires nothing) and TWO fixtures' usage lists, and left every defect —
    ///    of every code — byte-identical.
    ///
    /// The distinct case is KEPT rather than collapsed into `State`, because
    /// FUARAN105 needs the `hasDefault` bit and needs to know the read came
    /// from a Transform's source slot specifically.
    ///
    /// Reaching `Uses` moves no verdict either: every consumer of `Uses`
    /// (FUARAN070–076, `AffordanceInertness.bindingFindings`) matches specific
    /// cases and drops the rest, so the consumption-union rules cannot see this
    /// one. What it does reach is `StructuralQuery`'s `BoundTo` index, where a
    /// Transform's source reader is now findable on the State channel — the
    /// answer that arm always said was the honest one.
    | TransformStateSource of key: string * hasDefault: bool
    /// Phase 1075 — a `Binding.State` carrying a PRESENT `defaultValue`: the
    /// declaring reader, and under the seeding rule the thing that puts a value
    /// under `$state.<key>` for every other reader in the tree.
    ///
    /// Carries the value TWICE, on purpose. `value` is the boxed default
    /// exactly as the declaring reader would have resolved it — the renderers
    /// seed the store with THAT, so a grid's `Row seq` stays a `Row seq` and no
    /// reader's `unbox` changes meaning. `fingerprint` is a COMPARISON form:
    /// two readers may spell one table row-major and columnar and mean the same
    /// thing, so FUARAN106 must not read a re-encoding as a disagreement. See
    /// `seedFingerprint`.
    ///
    /// Emitted BESIDE `State key`, never instead of it: a declaring reader is
    /// still a reader, and nothing about the read projection moves.
    /// Filtered OUT of `TreeBindingFacts.Uses` — unlike
    /// `TransformStateSource`, which now reaches it, and for a reason that
    /// does not carry here: a seed declaration rides beside the `State` read
    /// it belongs to, so admitting it would record the same reader against the
    /// same name twice.
    | StateSeed of key: string * value: objnull * fingerprint: objnull
    /// Phase 2474 — a `Binding.Selection` carrying BOTH a `field` and a PRESENT
    /// `defaultValue`: the reader that names which row of `targetNodeId` is
    /// selected before anything has been clicked, when `field` is that node's
    /// row key. The renderers lay it under `Selections` for a STATIC table, whose
    /// rows are in the tree, so the designed selection is a selection of that
    /// row (`StateSeeds.apply`); a bound grid's rows arrive at run time and the
    /// Phase 629 default posture stands for it.
    ///
    /// Emitted BESIDE `Selection targetNodeId`, never instead of it, and
    /// filtered OUT of `Uses` on the `StateSeed` reasoning: a declaring reader is
    /// still a reader, and admitting the fact would record it twice.
    | SelectionSeed of targetNodeId: string * field: string * value: objnull
    /// Phase 1075 — an INLINE table carried in the tree, normalised to the
    /// canonical columnar `Table` whatever slot spelled it (a grid/chart
    /// `source` row array, a Transform's `Data` embedded table, a Transform's
    /// live `State` source's carried default). `seedKey` names the state key
    /// that carries it when the slot is a `Binding.State` — the discriminator
    /// FUARAN107 uses to tell "two copies" from "one shared name".
    ///
    /// Also filtered out of `Uses`.
    | InlineTable of table: Fuaran.Core.Table * seedKey: string option
    /// Phase 1615 — a `Binding.Transform` site, carrying the pipeline the
    /// existing `TransformStateSource` case does not. See
    /// [[TransformSiteFacts]] for what it holds and what it declines to guess.
    ///
    /// Emitted BESIDE `TransformStateSource`, never instead of it: that case is
    /// FUARAN105's subject and its `hasDefault` bit decides that rule's
    /// verdict, so nothing about it moves. This one is the SITE, which is a
    /// different fact about the same slot — and it fires on a `Data` source
    /// too, where `TransformStateSource` cannot, because the enumeration the
    /// schema-grounding rules consume has to cover both arms or it is not the
    /// enumeration.
    ///
    /// Filtered OUT of `TreeBindingFacts.Uses`, on the `StateSeed` /
    /// `InlineTable` reasoning: `Uses` records CONSUMPTION EDGES, one per
    /// binding read, and every consumer of it (FUARAN070–076,
    /// `AffordanceInertness.bindingFindings`) matches specific cases and drops
    /// the rest. A site is a fact about a slot, not a second edge beside the
    /// read the same slot already contributes, and admitting it would record
    /// one reader against one channel twice.
    | TransformSite of site: TransformSiteFacts
    /// Phase 1810 — a `Binding.Format` whose `Format.DateTime` declares NEITHER
    /// `dateStyle` nor `timeStyle`. FUARAN155's subject. Both halves of the
    /// style pair became optional so a time of day could be displayed alone;
    /// the shape with neither is structurally legal on the wire (it decodes)
    /// and semantically empty (nothing says what portion of the instant the
    /// reader is shown), so it is refused at validation rather than at decode.
    ///
    /// Recorded on `Uses` because the walk already reaches every `Format`
    /// slot on the way to its source, and every consumer of `Uses` matches
    /// specific cases and drops the rest — the `TransformStateSource`
    /// reasoning — so no shipped verdict moves. It carries no payload: the
    /// reader's id, which `NodeBindingUse` supplies, is the whole finding.
    | UnstyledDateFormat

/// One observed usage tagged with the id of the node whose spec reads it.
type NodeBindingUse = { Reader: string; Use: BindingUse }

/// Phase 1615 — one `Binding.Transform` site, tagged with the id of the node
/// whose spec carries it.
type TransformSiteDecl =
    { Reader: string
      Site: TransformSiteFacts }

/// Phase 1075 — one `Binding.State` declaration that seeds its slot.
type StateSeedDecl =
    {
        /// The id of the node whose spec carries the declaring binding.
        Reader: string
        /// The state key seeded.
        Key: string
        /// The boxed default, as the declaring reader resolves it — what the
        /// renderers put in the store.
        Value: objnull
        /// The comparison form (see `BindingUse.StateSeed`).
        Fingerprint: objnull
    }

/// Phase 2474 — one `Binding.Selection` declaring a designed selection (see
/// `BindingUse.SelectionSeed`).
type SelectionSeedDecl =
    {
        /// The id of the node whose spec carries the declaring binding.
        Reader: string
        /// The node whose selection is declared.
        Target: string
        /// The row field the binding projects.
        Field: string
        /// The boxed default — the value of `Field` on the selected row.
        Value: objnull
    }

/// Phase 1075 — one inline table carried in the tree, normalised.
type InlineTableDecl =
    { Reader: string
      SeedKey: string option
      Table: Fuaran.Core.Table }

/// One observed wire-survivable `Action.Call` (Phase 428), collected from the
/// wire-survivable Action slots (`Button.OnClick` / `Form.OnSubmit` /
/// `Modal.OnDismiss`, recursing `Chain`). Closure-held actions are invisible
/// by construction — the walk sees what the wire sees.
type CallUse =
    { Reader: string
      Endpoint: string
      HasOnResult: bool
      Into: CallResultTarget option }

/// One observed CLOSURE-CARRYING action slot (Phase 577) — an `Action` case
/// holding host code that does not survive a serialisation round trip.
///
/// **What actually happens to it, stated precisely, because it is worse than
/// "it becomes a sentinel".** The canonical encoder emits the case's
/// discriminator and DROPS the payload entirely — a `Dispatch` encodes as
/// `{"$type":"Dispatch"}`, with no field where the message was. `"<closure>"`
/// is the DECODER's reconstruction (WIRE_FORMAT §4). So the emitted bytes carry
/// no trace of the loss: nothing downstream of the encoder can tell a
/// `Dispatch` that lost a message from one that never had a payload.
///
/// **Three slots, and the enumeration is the point.** `Action.Dispatch.msg`
/// carries the host's typed message; `Action.Call.onResult` and
/// `Action.ReadFileBody.onRead` carry continuations. Those are the whole of the
/// `Action` DU's closure surface, and every one of them decodes to an inert
/// placeholder (`SlotCapability.decoderPlaceholderSlots`), so a tree carrying
/// one loses the behaviour rather than degrading it.
///
/// **What this deliberately does NOT record.** The other decoder-placeholder
/// slots — a `FormFieldKind.onChange`, a `TabsSpec.onSelect`, a
/// `DisclosureSpec.onToggle` — erase too, but the renderers' write-back default
/// reconstructs the behaviour from the control's own writable binding, so their
/// loss is recoverable and flagging them would report a shape the language
/// sanctions. `Binding.Computed.fn` is likewise out of scope: it is
/// FUARAN084's subject already. This is the residue neither covers.
///
/// `Slot` is spelled with the same `Type.slot` names `SlotCapability` uses, so
/// one vocabulary names these slots across the estate.
type ClosureUse = { Reader: string; Slot: string }

/// Fuaran-UI Phase 1761 — one reader whose state access cannot be seen, and
/// why. See `StateKeyFacts.OpaqueReaders`.
[<RequireQualifiedAccess>]
type OpaqueReaderAt =
    /// A `Binding.Computed` held by this reader's spec: its closure is handed
    /// the whole state bag.
    | Computed of reader: string
    /// A `NodeKind.Custom` node: its registered host renderer may read any key.
    | Custom of nodeId: string

/// The State-channel projection **FUARAN098** runs on (Phase 932) — which keys
/// the tree WRITES with `Action.SetState`, and which it can be shown to READ.
///
/// **What counts as a READ, enumerated rather than assumed.** The rule reasons
/// from the ABSENCE of a read, so an under-broad definition does not merely miss
/// findings — it manufactures false ones, which is how a Warning-severity rule
/// gets suppressed and stops protecting anything. The nine surfaces:
///
///  1. `Binding.State(k, _)` in ANY binding-bearing slot, recursing exactly as
///     `usesOfBinding` does — through `Local.initialFrom`, `Format.source`,
///     `I18n` args, and a `Transform`'s `params[].From`. This is the obvious
///     case and by volume the overwhelming majority.
///  2. A `Switch`'s branch SELECTOR, `SwitchSpec.On` — a `Binding` since
///     Phase 768, not the `StateKey: string` several stale comments still
///     describe. A button writing the key a `Switch` selects on is the canonical
///     honest affordance, so missing this surface alone would false-warn on the
///     single most idiomatic shape in the language.
///  3. A `DataGrid`'s `SortStateKey` and `PageStateKey` — plain STRINGS, not
///     bindings, and genuinely read (`BindingResolver.readSortSlot` /
///     `readPageDescriptor`). `EditStateKey` is deliberately NOT here: it is a
///     write DESTINATION with no reader anywhere in the renderer, so counting it
///     would mask real defects.
///  4. A `FormField` whose `FormFieldKind` value slot is `None` — the Phase 694
///     auto-bind reads `Binding.State(field.Id, _)` with nothing in the tree to
///     see. Already covered by `usesOfFormFieldKind`'s implicit-use argument.
///  5. An `Action.SetState`'s own `valueFrom` binding: a write whose value
///     derives from another key READS that key.
///  6. A `StateBehaviour` subtree — `OnEmpty` / `OnLoading` are wire-encoded
///     child nodes that render in place of the body and may read anything.
///  7. A `FragmentArg.SlotArg` subtree passed through `FragmentRef.Args` or
///     `Mount.Inputs`.
///  8. `Accessibility.Label` / `Hidden`, `Drawing`'s `DrawStyle` colour
///     bindings and `Shape.Label` text — ordinary binding slots, listed because
///     the two tree walks in this estate have each historically missed one of
///     them while covering the other.
///  9. A `Binding.Transform`'s live SOURCE slot,
///     `TransformSource.Live(Binding.State(k, _), _)` — recorded as
///     `BindingUse.TransformStateSource` and withheld from this set by Phase
///     865, folded in once the narrowing was measured. The renderer has
///     subscribed the slot since Phase 818, so withholding it let FUARAN098
///     report a write as invisible that the reactive walk beside it honours.
///     Both source shapes count: whether the slot carries its own default
///     decides FUARAN105's verdict, never whether the key is read.
///
/// Where a surface could not be decided, it is counted AS A READ: over-counting
/// costs a missed finding, under-counting costs a false accusation, and only one
/// of those kills the rule. `Mount.Inputs` is the live instance — a guest renders
/// in an isolated `StateStore.forScope`, so its INTERIOR reads no host key, but a
/// `SlotArg` handed to it is host-authored and its scope at render time is not
/// settled by the type. It is counted.
type StateKeyFacts =
    {
        /// Every `Action.SetState` reachable from a wire-survivable action slot
        /// (`Button.OnClick` / `Form.OnSubmit` / `Modal.OnDismiss`, recursing
        /// `Chain`), as (writing node id, key). Closure-held handlers are
        /// invisible by construction — the walk sees what the wire sees.
        Writes: (string * string) list
        /// Every state key the tree can be SHOWN to read, per the eight surfaces
        /// above.
        Reads: Set<string>
        /// True when the tree holds a reader whose state access cannot be seen —
        /// a `Binding.Computed` closure (handed the whole state bag) or a
        /// `NodeKind.Custom` node (whose registered host renderer may read
        /// anything). Under either, the absence of a read PROVES nothing, so
        /// FUARAN098 stands down for the whole tree rather than guessing.
        OpaqueReader: bool
        /// Fuaran-UI Phase 1761 — WHERE each opaque read behind `OpaqueReader`
        /// sits, in walk order, one entry per (kind, node). The flag says the
        /// absence of a read proves nothing; this says which readers make it so,
        /// which is what a consumer needs to answer "what does this write make
        /// stale" with the opaque readers located instead of every node dirty.
        ///
        /// Complete by construction: every assignment of the flag records its
        /// reader here in the same fold, so on facts this walk built the flag is
        /// set exactly when the list is non-empty. A `Binding.Computed` is
        /// recorded wherever the state fold sees it — including a
        /// `StateBehaviour` branch or `SlotArg` tree kept out of `Uses` — so the
        /// list can name a reader `Uses` does not.
        OpaqueReaders: OpaqueReaderAt list
        /// Every state key the tree can be shown to WRITE, from EVERY write
        /// surface — not only `Action.SetState`. Held BESIDE `Writes` rather
        /// than replacing it: `Writes` is the (writer, key) list FUARAN098
        /// iterates, and widening it would newly fire a shipped Warning on
        /// trees that pass today. The surfaces counted here:
        ///
        ///  1. `Action.SetState`'s key, reachable from a wire-survivable slot.
        ///  2. `Action.Call`'s `into: State <key>` result target.
        ///  3. A control's WRITE-BACK slot bound to `Binding.State(k, _)` —
        ///     `Select.value` / `.values`, `Tabs.activeIndex` / `.activeTag`,
        ///     `Disclosure.open`, `Modal.open`, and every `FormField` value
        ///     slot. The renderer writes these back when no handler is
        ///     supplied. The list is the state half of the ONE closed list of
        ///     write-back positions; see `noteWriteBackOf`, which is where it
        ///     is derived and where the evidence for each position is named.
        ///     Fuaran-UI Phase 1801 removed `Stepper.activeStep` and
        ///     `Toast.open` from it: the reference renderer writes neither, so
        ///     their presence here was a claim that a key had a writer when
        ///     nothing in the tree could be shown to write it.
        ///  4. A `FormField` whose value slot is `None` — the Phase 694
        ///     auto-bind writes back to `State(field.Id)`.
        ///  5. A `DataGrid`'s `sortStateKey` / `pageStateKey` / `editStateKey`
        ///     — plain STRINGS the renderer writes with no `Binding` to see,
        ///     and an editable grid whose `source` is a direct `Binding.State`
        ///     (the Phase 663 commit destination).
        ///  6. A `Switch` whose `autoAdvanceMs` can actually advance (Phase
        ///     1122, taught here by Phase 1646) — the timer writes the switch's
        ///     own index key, so a carousel with no other writer is grounded.
        WriteKeys: Set<string>
        /// True when the tree holds a writer whose DESTINATION cannot be seen —
        /// the write-side twin of `OpaqueReader`, and the reason FUARAN103 can
        /// afford to be a finding at all. A closure produces an arbitrary
        /// `Action` at dispatch time, so it may write any key: a control's
        /// `onChange` / `onToggle` / `onSelect` / `onDismiss` handler, a
        /// grid's closure-bearing cell kinds, a `Binding.Local`'s `onCommit`,
        /// an `Action.Call`'s `onResult`, and the host-crossing actions
        /// (`Dispatch` / `Invoke` / `AiTool` / `CommitLocal` / `ReadFileBody`).
        /// So are a `NodeKind.Custom` node's registered renderer and a `Mount`
        /// guest. Under any of them the absence of a write proves nothing.
        OpaqueWriter: bool
        /// Every `NodeKind.Switch` whose branch SELECTOR (`SwitchSpec.On`, a
        /// `Binding` since Phase 768) reads a state key, as (switch node id,
        /// key). Collected explicitly rather than recovered from `Uses`: a
        /// Switch node's accessibility slots are State-bindable too, so a
        /// reader-tagged `State` use on a Switch does not identify the
        /// selector, and the rule that reasons about it must not guess.
        SwitchSelectors: (string * string) list
        /// Phase 865 — every `Binding.Transform` in the tree whose source slot
        /// is a **default-less** `Binding.State`, as (reading node id, key).
        /// FUARAN105's subjects.
        ///
        /// A source that DOES carry a `defaultValue` is not recorded: the
        /// decoder derives the Transform's initial snapshot table from that
        /// carried default, so the pipeline runs over real rows rather than
        /// `TransformLive.emptySource`, and the silent zero cannot arise. A
        /// SIBLING reader's default is deliberately NOT a rescuer — under the
        /// shipped resolver semantics `Binding.State`'s `defaultValue` is a
        /// per-reader fallback, not a slot seed, so it never reaches this
        /// Transform. That reading is the one the deferral of the seeding rule
        /// requires; see `PreEmitDefect.TransformSourceInert`.
        TransformInertSources: (string * string) list
        /// Fuaran-UI Phase 1535 — every node whose `visible` predicate is a
        /// **default-less** `Binding.State`, as (node id, key). FUARAN148's
        /// subjects.
        ///
        /// The Phase-865 shape on a new slot, and the same reasoning: the shared
        /// `Binding.State` rule resolves an unwritten default-less key to the
        /// slot default, which at `bool` is `false` — so such a predicate HIDES
        /// the node the moment nothing writes the key. A source carrying a
        /// `defaultValue` is not recorded: declaring `true` is exactly how an
        /// author says "visible unless something says otherwise", and declaring
        /// `false` is a deliberate start-hidden.
        VisibleStateSources: (string * string) list
        /// Phase 1075 — every `Binding.State` in the tree carrying a present
        /// `defaultValue`, in walk order. Under the seeding rule the FIRST
        /// declaration of a key seeds the slot; the rest are either agreements
        /// (identical fingerprint — harmless) or conflicts (FUARAN106).
        ///
        /// Host-reserved keys are NOT filtered here: the walk reports what the
        /// tree says, and refusing a tree-originated write to a host slot
        /// (Phase 782) is the SEEDING pass's job, where the refusal belongs
        /// beside every other one. A rule that wants the filtered set applies
        /// `StateKeyPolicy.isReserved` itself, as `stateSeeds` does.
        Seeds: StateSeedDecl list
        /// Phase 1075 — every inline table the tree carries, normalised to the
        /// canonical columnar shape. FUARAN107's subjects.
        InlineTables: InlineTableDecl list
        /// Phase 1615 — per STATE KEY, the LIVE `Binding.Transform` sites that
        /// read it, with the pipeline each of them will recompute.
        ///
        /// This is the question a host asks and could not previously have
        /// answered without mirroring the walk: *when something writes
        /// `$state.k`, which readers re-evaluate, and what do they run?* It is
        /// the read projection's own shape — `Reads` says a key is read,
        /// `TransformInertSources` says a Transform reads it without a
        /// default, and this says which sites those are and what they compute.
        ///
        /// A pure projection of [[TreeBindingFacts.TransformSites]] — the
        /// live-with-a-state-key subset, grouped — derived once where the
        /// walk assembles its facts, so the two can never disagree. Sites in
        /// walk order within each key.
        ///
        /// A live site over any OTHER channel (a `Query`, a `Selection`) is
        /// absent here and present in `TransformSites`: it recomputes on that
        /// channel, not on a state write, and folding it under a key it does
        /// not read would be a false edge.
        LiveTransformSites: Map<string, TransformSiteDecl list>
    }

/// The tree-wide facts `PreEmitValidate`'s cross-tree checks run on.
type TreeBindingFacts =
    {
        /// Every binding usage in the tree, reader-tagged.
        Uses: NodeBindingUse list
        /// Every declared filter chip: (owning Filters-node id, `FilterSpec.Name`).
        DeclaredFilters: (string * string) list
        /// Every wire-survivable `Action.Call` in the tree, reader-tagged (Phase 428).
        Calls: CallUse list
        /// Every closure-carrying action slot in the tree, reader-tagged
        /// (Phase 577). The subject of **FUARAN112** and of
        /// `CanonicalJson.encodeNodeForTransport`'s refusal — see `ClosureUse`
        /// for what the three slots are and what is deliberately not in them.
        Closures: ClosureUse list
        /// Every node id in the tree, mapped to whether the node is a
        /// selection PRODUCER — a `Visualisation` kind (the grid's Phase 427
        /// default row-click write; charts/tables/maps via host closures).
        Nodes: Map<string, bool>
        /// The State-channel read/write projection FUARAN098 runs on (Phase 932).
        /// Held BESIDE `Uses` rather than folded into it: `Uses` records one
        /// entry per binding usage (a consumption edge, reader-tagged), while
        /// this is a per-KEY projection over surfaces that are not bindings at
        /// all — a grid's `sortStateKey` string, an absent form-field value
        /// slot, a subtree walked for state facts alone. Neither is derivable
        /// from the other.
        ///
        /// The two sets are no longer allowed to drift SILENTLY, which is the
        /// part that changed. `TransformStateSource` sat in neither, on the
        /// ground that admitting it would move shipped rules' verdicts; the
        /// blast radius was measured (no defect of any code changed, on any of
        /// the 157 corpus node fixtures) and it now reaches both. A future
        /// surface that belongs in one and not the other says so in its own
        /// case's doc comment, with the measurement.
        StateKeys: StateKeyFacts
        /// Phase 1615 — every `Binding.Transform` site in the tree, live or
        /// not, reader-tagged and in walk order.
        ///
        /// The ONE enumeration of "where does this tree transform data, over
        /// what, running what". `Uses` cannot serve it (a site is not a
        /// consumption edge — see `BindingUse.TransformSite`), and
        /// `StateKeys.TransformInertSources` answers a narrower question about
        /// a subset. The schema-grounding rules FUARAN086 / FUARAN114 read
        /// their `(source, pipeline)` pair off this list rather than
        /// re-matching the reader's own `source` slot, which is what makes the
        /// derivation one implementation rather than three.
        TransformSites: TransformSiteDecl list
        /// Phase 2474 — every designed-selection declaration, in walk order
        /// (see `BindingUse.SelectionSeed`).
        SelectionSeeds: SelectionSeedDecl list
    }

/// `TreeBindingFacts`, plus the write DIRECTION on a channel that record does
/// not carry (Phase 1785).
///
/// **Why a record BESIDE `TreeBindingFacts` rather than a field on it.** That
/// record is published — it is in `v0.83.0` and `v0.84.0` — and a field added to
/// a published F# record breaks every full-literal construction of it (FS0764),
/// whatever the intent. This one has never shipped, so it grows freely, and the
/// published record is reached through it unchanged. `collect` still returns
/// exactly what it always returned; `collectFacts` is the same single walk
/// returning both halves, so the two can never enumerate different positions.
///
/// It is a composite rather than a second walk for the reason the wiring
/// projection's own header gives: a second walk of the spec vocabulary is
/// precisely the drift the walk exists to prevent.
type TreeFacts =
    {
        /// The published facts, byte-for-byte what `collect` returns.
        Bindings: TreeBindingFacts
        /// Every write-back position that commits to the FILTER store, as
        /// (writing node id, filter name), in walk order.
        ///
        /// The closed list of positions is derived in `collect` from the
        /// reference host's own write-back path; see `noteWriteBackOf` there,
        /// which states the list once, names the renderer call site that is the
        /// evidence for each position, and says which two the vocabulary offers
        /// that are on neither channel.
        ///
        /// A `Filters` chip's own value slot is NOT here: the renderer writes a
        /// chip's DECLARED `FilterSpec.Name`, not whatever its value slot binds,
        /// so a chip declaring `alpha` while reading `beta` writes `alpha`. That
        /// destination is `TreeBindingFacts.DeclaredFilters` and recording it
        /// again here would both duplicate it and, on the cross-reading shape,
        /// name the wrong filter.
        FilterWrites: (string * string) list
    }

/// Binding usages read by a single binding, recursing into a `Local` binding's
/// re-sync source, `I18n` `{arg}` sub-bindings, a `Format` binding's numeric
/// source, and a parameterised `Transform`'s param sources — the same
/// recursion contract as the renderer's reactive walk.
/// Phase 1075 — normalise a boxed seed value to the form FUARAN106 compares.
///
/// Two readers may spell ONE table two ways — a grid's `source` is a row-major
/// array of row objects, a Transform's live `State` source carries the same
/// data as canonical columnar — and a conflict rule that read a re-encoding as
/// a disagreement would raise an Error on the most idiomatic shape the pack
/// teaches. So a tabular seed normalises through the SAME transpose + columnar
/// decode the decode-time snapshot uses (`TransformLive.initialSource`), and
/// everything else is compared as it stands.
///
/// A non-tabular value falls back to the value itself: a scalar seed
/// (`"Ada"`, `3.0`, `false`) compares structurally in both hosts, and a `JVal`
/// that is not a table compares as the `JVal` DU it is.
let private seedFingerprint (v: objnull) : objnull =
    match v with
    | :? JVal as jv ->
        match HostPrelude.TransformLive.initialSource jv with
        | Ok(Fuaran.Core.Embedded t) -> box t
        | _ -> box jv
    | other -> other

/// Phase 1075 — the EMPTY table, which is what a seed must not be.
///
/// `defaultValue: []` is the identity of the seeding lattice, not a claim about
/// content: an unseeded slot already resolves to `TransformLive.emptySource`,
/// so an empty declaration adds nothing an absent one does not already say.
/// Two consequences, and BOTH are load-bearing rather than tidy.
///
/// It must not WIN the first-declaration race, or a badge spelling
/// `{"$type":"State","key":"members","defaultValue":[]}` — today the only way
/// to say "I read this slot and carry nothing" in a Transform's source slot —
/// would seed the slot empty whenever it appeared before the grid that carries
/// the rows, and the charter's §5 order-independence would be false.
///
/// And it must not CONFLICT, or that same pair would raise FUARAN106 against
/// the grid beside it — an Error on the document the seeding rule exists to
/// make work.
let private emptyTable: Fuaran.Core.Table = { Schema = []; Columns = [] }

let isEmptySeed (fingerprint: objnull) : bool =
    match fingerprint with
    | :? Fuaran.Core.Table as t -> t = emptyTable
    | _ -> false

/// Phase 1075 — normalise a ROW-MAJOR feed (a grid / chart `source`) to the
/// canonical columnar `Table`, through the same path a live Transform source
/// takes. `None` when the rows do not decode as a table (a ragged row set —
/// Core's schema inference is deliberately loud rather than patching), and when a cell
/// is one the row codec refuses (Phase 1960): such a feed has no wire, so no table.
let private tableOfRows (rows: Map<string, obj> seq) : Fuaran.Core.Table option =
    match Fuaran.UI.RowCodec.tryEncodeRows rows with
    | Error _ -> None
    | Ok wire ->
        match HostPrelude.TransformLive.initialSource wire with
        | Ok(Fuaran.Core.Embedded t) -> Some t
        | Ok(Fuaran.Core.Ref _)
        | Error _ -> None

// ─── the live-Transform SITE key (Phase 1586) ────────────────────────────────

/// The CHANNEL a binding reads — the part of its identity that survives
/// everything about how it is spelled. Total over the whole `Binding` DU and
/// touches no closure payload: `Query`'s accessor, `Selection`'s accessor,
/// `Computed`'s function and `Local`'s parse/format triple are all skipped,
/// because a closure has no stable value to read and reading one would make the
/// key depend on which allocation the tree happened to carry.
///
/// Cases that carry no channel of their own answer with their case tag alone.
/// That is not a defect: see [[liveSiteKey]] on why a shared answer costs
/// recomputation and never correctness.
let rec private siteChannelOf<'T> (binding: Binding<'T>) : string =
    match binding with
    | Binding.State(key, _) -> "state:" + key
    | Binding.Query(name, _, _) -> "query:" + name
    | Binding.Filter(name, _) -> "filter:" + name
    | Binding.Selection(nodeId, _, _, field) -> "selection:" + nodeId + "/" + defaultArg field ""
    | Binding.I18n(key, _) -> "i18n:" + key
    | Binding.Invoke(capabilityId, _) -> "invoke:" + capabilityId
    | Binding.Format(source, _, _) -> "format(" + siteChannelOf source + ")"
    | Binding.Local(_, _, initialFrom, _, _, _, commitTo) ->
        "local:" + defaultArg commitTo "" + "(" + siteChannelOf initialFrom + ")"
    | Binding.Transform(_, pipeline, _) -> "transform/" + string (List.length pipeline)
    | Binding.Expr _ -> "expr"
    | Binding.Now _ -> "now"
    | Binding.Computed _ -> "computed"
    | Binding.Static _ -> "static"

/// Phase 1586 — the SITE key of one live-`Transform` reader: the identity a
/// session-held [[ILiveTransformStore]] keeps that reader's primed state under.
///
/// It is derived from the reader's own two halves — the channel its source
/// binding reads, and the EFFECTIVE pipeline it evaluates (the one that will
/// actually run: list params substituted, unbound filters pruned). Two grids
/// over one state key running different pipelines are two sites, which is the
/// discrimination the store's contract asks for; one grid keeps its key across
/// every edit to that key, which is the stability that makes the store worth
/// consulting at all.
///
/// **A shared key costs recomputation and never correctness**, and that is what
/// licenses a derivation this cheap. `Fuaran.Core`'s incremental seam states its
/// guarantee over the source it is handed — the refreshed table equals a full
/// evaluation over that source, for every delta and every prior state — and it
/// re-primes rather than reusing caches whenever the pipeline, the environment,
/// the identity scheme or the source schema has moved. So two readers that
/// landed on one key get right answers and pay full price; they do not get each
/// other's data.
///
/// The pipeline enters the key through its STRUCTURAL HASH and its length. That
/// form is stable within a process, which is the whole requirement: the key
/// addresses an in-memory store held for the life of a session, and it is never
/// written down, compared across hosts, or carried on any wire.
///
/// Fuaran-UI Phase 1761 — it was the pipeline's structural STRING, and that had
/// two costs. The list's own `ToString` prints its first three elements and then
/// `...`, so every pipeline sharing a three-step prefix shared a key: two charts
/// filtering the same table by the same chips and grouping it differently
/// collided, and each re-primed on every render because the other had just
/// replaced it. And the string is built by reflection-driven formatting, which
/// measured 2.75 ms for a two-step pipeline against 1.72 ms to EVALUATE that
/// pipeline over 2,000 rows — a key dearer than the work it saves. The
/// structural hash reads every step and costs about a microsecond. It can still
/// collide, rarely; that remains a shared key, which remains a recomputation.
let private pipelineKey (pipeline: Fuaran.Compute.Transform list) : string =
    string (List.length pipeline) + "#" + string (hash pipeline)

let liveSiteKey (source: Binding<JVal>) (pipeline: Fuaran.Compute.Transform list) : string =
    Fuaran.Core.Hash.sha256Hex (siteChannelOf source + "\n--\n" + pipelineKey pipeline)

/// Fuaran-UI Phase 1761 — the SITE key of one `TransformSource.Data` reader:
/// the store identity the renderer's `Data` arm keeps an evaluation under.
///
/// The pipeline it is handed is the EFFECTIVE one closed over its environment
/// — list params substituted, unbound filters pruned, and every bound scalar
/// param substituted as a literal — so the key names the evaluation the store
/// actually sees, parameter values included. A write to a param the pipeline
/// does not read leaves that pipeline, and therefore this key, unchanged; a
/// write to one it reads moves the key. That is the whole reuse rule, and it is
/// why the walk's own `TransformSiteFacts.SiteKey` still declines for a
/// parameterised site: the walk does not hold the environment, the renderer
/// does.
///
/// The table half is its SHAPE — the schema and the row count — rather than its
/// content: hashing every cell on every render would spend on the key what the
/// store saves on the evaluation. Two sites whose embedded tables share a shape
/// and whose effective pipelines are equal therefore share a key, and the store
/// then compares the source it holds with the one it is handed and evaluates in
/// full where they differ — a recomputation, never another site's rows. The
/// `data:` prefix is one no live channel's rendering begins with, so a data site
/// never shares a live site's key.
let dataSiteKey (source: Fuaran.Core.Table) (pipeline: Fuaran.Compute.Transform list) : string =
    Fuaran.Core.Hash.sha256Hex (
        "data:"
        + string (hash source.Schema)
        + "/"
        + string (Fuaran.Core.Table.rowCount source)
        + "\n--\n"
        + pipelineKey pipeline
    )

let rec private usesOfBindingIn<'T> (referencedOnly: bool) (binding: Binding<'T>) : BindingUse list =
    match binding with
    // Phase 1075 — a PRESENT default is a seed declaration as well as a read.
    | Binding.State(key, Some d) ->
        let boxed = box d

        [ BindingUse.State key
          BindingUse.StateSeed(key, boxed, seedFingerprint boxed) ]
    | Binding.State(key, _) -> [ BindingUse.State key ]
    | Binding.Filter(name, _) -> [ BindingUse.Filter name ]
    // Phase 2474 — a projecting reader with a PRESENT default also declares
    // the designed selection (see `BindingUse.SelectionSeed`).
    | Binding.Selection(nodeId, _, Some d, Some field) ->
        [ BindingUse.Selection nodeId; BindingUse.SelectionSeed(nodeId, field, box d) ]
    | Binding.Selection(nodeId, _, _, _) -> [ BindingUse.Selection nodeId ]
    | Binding.Query(name, _, dependsOn) -> [ BindingUse.Query(name, defaultArg dependsOn []) ]
    // Phase 765 — `Now` reads no node, state key, filter or query: the host
    // furnishes it once per render pass. It participates in no reactive edge,
    // so it contributes no usage (the `Computed` posture below).
    | Binding.Now _ -> []
    | Binding.Local(_, _, initialFrom, _, _, _, _) -> usesOfBindingIn referencedOnly initialFrom
    | Binding.I18n(_, Some args) ->
        args
        |> Map.toList
        |> List.collect (fun (_, ab) -> usesOfBindingIn<JVal> referencedOnly ab)
    | Binding.I18n(_, None) -> []
    // Phase 1810 — a `Format.DateTime` with neither style declared is recorded
    // beside the source's own uses (see `BindingUse.UnstyledDateFormat`).
    | Binding.Format(source, Format.DateTime(None, None), _) ->
        BindingUse.UnstyledDateFormat :: usesOfBindingIn referencedOnly source
    | Binding.Format(source, _, _) -> usesOfBindingIn referencedOnly source
    | Binding.Transform(source, pipeline, parameters) ->
        // The pure `Transform.paramsOf` derivation (fuaran-core#77) names every
        // param the pipeline actually references — a declared `params` entry
        // outside it is dead weight (FUARAN076).
        let referenced = Fuaran.Compute.Transform.paramsOf pipeline |> Set.ofList

        // Phase 865 — the SOURCE slot, recorded as its own case rather than as a
        // `State` read (see `BindingUse.TransformStateSource`). A `Data` source
        // is columnar/`ref` and names no state key; a `Live` source over any
        // other binding shape is not FUARAN105's subject.
        // Phase 1075 — the same slot, read twice more. A live `State` source
        // carrying a default is a SEED declaration like any other
        // `Binding.State` (charter §4: the declaring reader is any
        // `Binding.State` with a present `defaultValue`), and the table it
        // carries — or the `Data` arm's embedded table — is an INLINE TABLE
        // FUARAN107 compares against every other copy in the tree.
        //
        // It still does NOT emit `BindingUse.State key`: 865's reasoning is
        // unchanged by seeding, because widening `Reads` narrows FUARAN098 on
        // trees that fire it today, which is a different phase's work.
        let sourceUse =
            match source with
            | TransformSource.Live(Binding.State(key, defaultValue), initial) ->
                let seed =
                    match defaultValue with
                    | Some dv ->
                        let boxed = box dv
                        [ BindingUse.StateSeed(key, boxed, seedFingerprint boxed) ]
                    | None -> []

                let inline_ =
                    match defaultValue, initial with
                    | Some _, Fuaran.Core.Embedded t -> [ BindingUse.InlineTable(t, Some key) ]
                    | _ -> []

                BindingUse.TransformStateSource(key, defaultValue.IsSome) :: (seed @ inline_)
            | TransformSource.Data(Fuaran.Core.Embedded t) -> [ BindingUse.InlineTable(t, None) ]
            | TransformSource.Live _
            | TransformSource.Data _ -> []

        // Phase 1615 — the SITE, emitted FIRST and unconditionally, on both
        // arms. Head position is load-bearing rather than cosmetic: a reading
        // node's own arm tags the site with its slot and its row identity by
        // rewriting the FIRST `TransformSite` its slot's uses carry (see
        // `tagSourceSite`), and that is sound only because this arm puts the
        // slot's OWN site there, ahead of any nested one a param source might
        // contribute.
        let site =
            let liveHalves =
                match source with
                | TransformSource.Live(b, initial) ->
                    let stateKey =
                        match b with
                        | Binding.State(key, _) -> Some key
                        | _ -> None

                    // A parameterised pipeline's effective form is decided at
                    // render time, so the key is declined rather than guessed
                    // — see `TransformSiteFacts.SiteKey`.
                    let siteKey =
                        match parameters with
                        | None
                        | Some [] -> Some(liveSiteKey b pipeline)
                        | Some _ -> None

                    // Phase 2069 — what the source reads through, for the
                    // reactive projection (see `SourceReads`).
                    let sourceReads =
                        match b with
                        | Binding.State _ -> []
                        | _ -> usesOfBindingIn referencedOnly b

                    // Phase 1761 — the channel the source reads, where a use
                    // can name it (see `sourceChannelUses`).
                    siteKey, stateKey, initial, true, sourceChannelUses b, sourceReads
                | TransformSource.Data ds -> None, None, ds, false, [], []

            let siteKey, stateKey, dataSource, isLive, sourceUses, sourceReads = liveHalves

            BindingUse.TransformSite
                { SiteKey = siteKey
                  IsLive = isLive
                  StateKey = stateKey
                  Source = dataSource
                  Pipeline = pipeline
                  Slot = None
                  IdentityColumn = None
                  SourceUses = sourceUses
                  SourceReads = sourceReads }

        // The site heads the list (above); after it the uses follow document
        // order, `params` before `source` (Phase 2381).
        site :: (paramUses referencedOnly referenced parameters @ sourceUse)
    // Fuaran-UI Phase 1534 — the scalar expression. It has no source slot at
    // all, so its whole reactive edge IS its params: the same
    // `TransformParam` / `TransformParamFilter` uses `Transform` emits, over
    // `ColExpr.paramsOf` in place of `Transform.paramsOf`. Reusing those two
    // uses rather than minting parallel `Expr*` ones is deliberate — every
    // dangling-param / unconsumed-filter rule already switches on them, so the
    // checks reach an `Expr` with no rule edited, and a rule that ever needs to
    // tell the two apart can read the param's own binding.
    | Binding.Expr(expr, parameters) ->
        paramUses referencedOnly (Fuaran.Compute.ColExpr.paramsOf expr |> Set.ofList) parameters
    // Phase 932 — `Computed` reads the whole state bag through a closure, so it
    // is an OPAQUE read, not an absent one. See `BindingUse.Computed`.
    | Binding.Computed _ -> [ BindingUse.Computed ]
    | Binding.Invoke _
    | Binding.Static _ -> []

/// Fuaran-UI Phase 1761 — the uses that NAME the channel a live Transform
/// source reads (`TransformSiteFacts.SourceUses`). A direct channel read — a
/// `State`, `Query`, `Filter` or `Selection` — is named by its own uses, and a
/// `Format` over one by its source's. A source that reads through something no
/// use names — a `Local`'s buffer, a nested `Transform`, a `Computed` closure,
/// `Now`, an `Invoke`, a `Static` — answers empty and stays unnamed, rather
/// than half-named by whatever inputs it also happens to read.
/// The uses of a Transform's or Expr's declared `params`: each one's
/// `TransformParam` marker, then what its `From` reads. Under `referencedOnly`
/// (Fuaran-UI Phase 2530, the reader projection) a param the pipeline does not
/// reference contributes its marker and its declarations (a seed, an inline
/// table), never a read: its value cannot move the output, so a write to it
/// re-renders nothing, while a seed it declares still seeds the store.
and private paramUses
    (referencedOnly: bool)
    (referenced: Set<string>)
    (parameters: TransformParam list option)
    : BindingUse list =
    defaultArg parameters []
    |> List.collect (fun (p: TransformParam) ->
        let isReferenced = Set.contains p.Name referenced

        let sourceUses =
            usesOfBindingIn referencedOnly p.From
            |> List.choose (function
                | BindingUse.StateSeed _
                | BindingUse.SelectionSeed _
                | BindingUse.InlineTable _ as declaration -> Some declaration
                | _ when referencedOnly && not isReferenced -> None
                // A param's Filter source is the DECLARED filter→consumer
                // edge (the 424 construct) — distinct from a plain value
                // read for the dangling / consumption checks.
                | BindingUse.Filter filterName -> Some(BindingUse.TransformParamFilter filterName)
                | other -> Some other)

        BindingUse.TransformParam(p.Name, isReferenced) :: sourceUses)

and private sourceChannelUses<'T> (binding: Binding<'T>) : BindingUse list =
    match binding with
    | Binding.State _
    | Binding.Query _
    | Binding.Filter _
    | Binding.Selection _ -> usesOfBindingIn false binding
    | Binding.Format(inner, _, _) -> sourceChannelUses inner
    | _ -> []

/// The binding usages `binding` reads, its declared Transform params included.
let usesOfBinding<'T> (binding: Binding<'T>) : BindingUse list = usesOfBindingIn false binding

/// Binding usages read by a `TextSource`. `Literal` carries none; `Bound`
/// defers to its binding; `TextSource.I18n` defers to its ARGUMENTS.
///
/// Fuaran-UI Phase 1661 — that last arm used to return the empty list, correctly,
/// because the args were `JVal` literals. They are `Binding<JVal>` now, exactly as
/// `Binding.I18n`'s are, so this delegates the same way that case's arm does; a
/// caption whose count comes from a state key is a READER of that key, and an
/// enumeration that missed it would under-report the tree's state reads to every
/// consumer of this walk.
let private usesOfTextIn (referencedOnly: bool) (text: TextSource) : BindingUse list =
    match text with
    | TextSource.Bound b -> usesOfBindingIn referencedOnly b
    | TextSource.I18n(_, args) ->
        args
        |> Map.toList
        |> List.collect (fun (_, ab) -> usesOfBindingIn<JVal> referencedOnly ab)
    | TextSource.Literal _ -> []

/// Binding usages read by a `TextSource` (see `usesOfTextIn`).
let usesOfText (text: TextSource) : BindingUse list = usesOfTextIn false text

let private usesOfTextOpt (referencedOnly: bool) (text: TextSource option) : BindingUse list =
    match text with
    | Some t -> usesOfTextIn referencedOnly t
    | None -> []

/// Phase 2811 — an option's label is a `TextSource` (WIRE_FORMAT §5), so a
/// `Static` option list carries the reads of its labels: a `Bound` label over a
/// `State` binding is a reader of that key and, with a default, declares it
/// (§24.4 rule 1). The rest of the payload stays data and is not walked.
let private optionLabelUses (referencedOnly: bool) (options: Binding<SelectOption list>) : BindingUse list =
    match options with
    | Binding.Static(Some opts) -> opts |> List.collect (fun o -> usesOfTextIn referencedOnly o.Label)
    | _ -> []

/// Phase 2811 — a marker's label is a `TextSource`, as an option's is.
let private markerLabelUses (referencedOnly: bool) (markers: Binding<MapMarker list>) : BindingUse list =
    match markers with
    | Binding.Static(Some ms) -> ms |> List.collect (fun m -> usesOfTextIn referencedOnly m.Label)
    | _ -> []

/// Phase 1075 — binding usages of a ROW-FEED slot (a grid's / chart's
/// `source`), which the generic walk cannot fully normalise.
///
/// Two things happen here that `usesOfBinding` structurally cannot. The seed
/// FINGERPRINT is re-derived from the typed rows: the generic walk boxes a
/// `Row seq` and has no portable way to recognise it, so a grid seeding
/// `members` row-major and a Transform seeding it columnar would read as a
/// disagreement. And a row array — whether it rides a `State` default or a
/// `Static` value — IS an inline table, so it is recorded as one.
///
/// The seed VALUE is untouched: the store must receive the `Row seq` the grid
/// itself resolves, not a re-encoding of it.
let private rowFeedUses (referencedOnly: bool) (binding: Binding<Map<string, obj> seq>) : BindingUse list =
    let table =
        match binding with
        | Binding.State(_, Some rows)
        | Binding.Static(Some rows) -> tableOfRows rows
        | _ -> None

    let normalised =
        usesOfBindingIn referencedOnly binding
        |> List.map (fun u ->
            match u, table with
            | BindingUse.StateSeed(k, v, _), Some t -> BindingUse.StateSeed(k, v, box t)
            | _ -> u)

    let inline_ =
        match binding, table with
        | Binding.State(key, Some _), Some t -> [ BindingUse.InlineTable(t, Some key) ]
        | Binding.Static(Some _), Some t -> [ BindingUse.InlineTable(t, None) ]
        | _ -> []

    normalised @ inline_

/// Phase 1615 — name the SLOT and the row identity on a site the reading node
/// knows more about than the binding does.
///
/// `usesOfBinding` sees a binding and nothing else, so the two facts a
/// consumer most needs — *which slot is this the source of* and *what column
/// identifies a row here* — are invisible to it. They are properties of the
/// READER, so the reader's own arm supplies them, and only for a slot it can
/// name.
///
/// It tags the FIRST `TransformSite` in the slot's uses, and it tags one only
/// when the slot's binding is ITSELF a `Binding.Transform`. Both restrictions
/// are load-bearing:
///
///  - the `Transform` arm of `usesOfBinding` emits the slot's own site in HEAD
///    position, ahead of the source's seeds and of every param source's uses,
///    so the first is the slot's and never a nested one;
///  - a Transform reached THROUGH another binding (a `Format`'s source, a
///    `Local`'s `initialFrom`) is a real site and stays enumerated, but it is
///    not the slot's site — and the schema-grounding rules that read the tag
///    match the reader's `source` slot directly today, so tagging a nested one
///    would silently widen a shipped Error.
let private tagSourceSite
    (slot: string)
    (identityColumn: string option)
    (source: Binding<'T>)
    (found: BindingUse list)
    : BindingUse list =
    match source with
    | Binding.Transform _ ->
        let rec tag (rest: BindingUse list) =
            match rest with
            | BindingUse.TransformSite site :: tl ->
                BindingUse.TransformSite
                    { site with
                        Slot = Some slot
                        IdentityColumn = identityColumn }
                :: tl
            | head :: tl -> head :: tag tl
            | [] -> []

        tag found
    | _ -> found

let private usesOfBindingOpt (referencedOnly: bool) (binding: Binding<'T> option) : BindingUse list =
    match binding with
    | Some b -> usesOfBindingIn referencedOnly b
    | None -> []

let private usesOfFormFieldKind<'Msg>
    (referencedOnly: bool)
    (implicitUse: BindingUse option)
    (kind: FormFieldKind<'Msg>)
    : BindingUse list =
    // Value slots are `option` since the swap (Phase 596 auto-bind — absence
    // is legal wire); constraints ride flat (min/max/step) rather than as the
    // retired constraint records.
    //
    // Phase 694 — a `None` value slot IS a read: the renderer substitutes the
    // context's auto-binding at render time (decode no longer synthesises it
    // into the tree), so the walker contributes `implicitUse` for absence —
    // `State(field id)` in a form, `Filter(name)` on a chip — keeping the
    // wiring lint and resume analysis semantically identical to the old
    // decode-synthesised shape.
    let usesOfValueSlot (v: Binding<JVal> option) : BindingUse list =
        match v with
        | Some b -> usesOfBindingIn referencedOnly b
        | None -> Option.toList implicitUse

    // The OPTION sources are the only per-case reads left: Choice, Combobox and
    // SegmentedChoice carry a required `options` binding (Phase 1113 — a
    // Query-bound suggestion source is a real read and is walked as one), and
    // Tokens an OPTIONAL `suggestions` one (Phase 1121 — an absent source
    // contributes no read; the implicit-use substitution is for the VALUE slot,
    // which is the only slot the renderer auto-binds). The value slot itself is
    // the generated projection (Phase 2177), so a new field kind is read here
    // without an arm.
    let optionSources =
        match kind with
        | FormFieldKind.Choice(opts, _, _)
        | FormFieldKind.Combobox(_, _, opts, _)
        | FormFieldKind.SegmentedChoice(opts, _, _, _) ->
            usesOfBindingIn referencedOnly opts @ optionLabelUses referencedOnly opts
        | FormFieldKind.Tokens(_, _, Some suggestions, _) ->
            usesOfBindingIn referencedOnly suggestions
            @ optionLabelUses referencedOnly suggestions
        | _ -> []

    optionSources @ usesOfValueSlot (Generated.FormFieldKind.value kind)

// Phase 1152 — `Action.Dispatch` is marked in-process-only by the IDL
// annotation, which renders as `[<Obsolete(…, false)>]`: FS0044 at every
// mention, and an error here under `TreatWarningsAsErrors`. Scoped off across
// the three action walks below and reopened immediately after them, so a
// genuine deprecation used inside `collect` (the 560-line walk further down) is
// still seen. All three are EXHAUSTIVE analyses of the union — two of them say
// so in their own doc comments — and the marking is addressed to code that puts
// a `Dispatch` on a tree it means to serialise. `closuresOfAction` in
// particular exists to REPORT this very case, which is how FUARAN112 and the
// transport encoder's refusal find it.
#nowarn "44"

/// The `Action.Call` ONE action value carries, not counting the actions nested
/// in it (Phase 428). Non-Call arms carry no fetch. Exhaustive, so a new arm is
/// classified here; the nesting is `callsOfAction`'s.
let private callsAt<'Msg> (readerId: string) (action: Action<'Msg>) : CallUse list =
    match action with
    | Action.Call(endpoint, onResult, into) ->
        [ { Reader = readerId
            Endpoint = endpoint
            HasOnResult = onResult.IsSome
            Into = into } ]
    // The two recursive arms carry no endpoint of their own; their nested
    // actions are reached by `callsOfAction`'s fold. A `Call` inside a
    // confirmation's continuation is a fetch this tree can reach (Phase 1537).
    | Action.Chain _
    | Action.Confirm _
    // Phase 2107 — control arms; their nested actions are the fold's.
    | Action.Choose _
    | Action.Require _
    | Action.Dispatch _
    | Action.Notify _
    | Action.Navigate _
    | Action.SetState _
    | Action.AiTool _
    | Action.CommitLocal _
    | Action.WriteToClipboard _
    | Action.ReadFileBody _
    // Phase 1124 — payload-free; no endpoint, so no fetch.
    | Action.Print
    // Phase 1537 — a node id, and no endpoint.
    | Action.Focus _
    | Action.Invoke _ -> []

/// The `Action.Call`s reachable from a wire-survivable action value and every
/// action nested in it (Phase 428). Phase 2039 — the nesting is the generated
/// `Action.fold`, in preorder, so no recursive arm can be forgotten.
let callsOfAction<'Msg> (readerId: string) (action: Action<'Msg>) : CallUse list =
    Generated.Action.fold (fun found a -> found @ callsAt readerId a) [] action

/// Closure-carrying slots held by ONE action value, not counting the actions
/// nested in it — the sibling of `callsAt` (Phase 577). Exhaustive by
/// construction: no wildcard, so a new `Action` case must be classified here
/// rather than silently escaping the transport refusal and FUARAN112.
let private closuresAt<'Msg> (readerId: string) (action: Action<'Msg>) : ClosureUse list =
    match action with
    | Action.Dispatch _ ->
        [ { Reader = readerId
            Slot = "Action.Dispatch.msg" } ]
    | Action.Call(_, onResult, _) ->
        if onResult.IsSome then
            [ { Reader = readerId
                Slot = "Action.Call.onResult" } ]
        else
            []
    | Action.ReadFileBody(_, _, _, onRead) ->
        if onRead.IsSome then
            [ { Reader = readerId
                Slot = "Action.ReadFileBody.onRead" } ]
        else
            []
    // The two recursive arms hold no closure themselves — a `Confirm`'s prompt
    // is a `TextSource` and its branches are values. Their nested actions are
    // reached by `closuresOfAction`'s fold, which is load-bearing: `Dispatch`
    // inside a continuation is the FUARAN112 case (Phase 1537).
    | Action.Chain _
    | Action.Confirm _
    // Phase 2107 — a condition is a binding, and the arms are values.
    | Action.Choose _
    | Action.Require _ -> []
    // The closure-free arms. `Invoke` reaches a host capability by ID with
    // wire-encoded args, and `AiTool` by tool name — neither holds host code.
    | Action.Notify _
    | Action.Navigate _
    | Action.SetState _
    | Action.AiTool _
    | Action.CommitLocal _
    | Action.WriteToClipboard _
    // Phase 1124 — payload-free; there is no slot at all, so no closure.
    | Action.Print
    // Phase 1537 — a node id, and no closure.
    | Action.Focus _
    | Action.Invoke _ -> []

/// Closure-carrying slots held by an ACTION value and every action nested in
/// it — the sibling of `callsOfAction` (Phase 577). Phase 2039 — the nesting is
/// the generated `Action.fold`.
let closuresOfAction<'Msg> (readerId: string) (action: Action<'Msg>) : ClosureUse list =
    Generated.Action.fold (fun found a -> found @ closuresAt readerId a) [] action

/// Binding usages carried by ONE action value, not counting the actions nested
/// in it — the sibling of `callsAt`, and the arm of the walk that was missing.
/// `usesOfAction` below adds the nesting.
///
/// FOUR action slots are binding-bearing: `SetState`'s `valueFrom` (Phase
/// 818), `WriteToClipboard`'s `text`, `Navigate`'s `route` and `Confirm`'s
/// `prompt` — the last three because a `TextSource` may be `Bound` (Phases
/// 1126, 1536 and 1537). Every other arm
/// carries strings, a `JVal` literal, an `InvokeArg` pair of strings, or a
/// closure the wire cannot see, so this still reads as a few arms and a long
/// tail of empties — which is exactly why it is written as an EXHAUSTIVE match
/// over the DU rather than one case and a wildcard. Its whole job is to be the
/// place the compiler stops a new binding-bearing action arm, the way
/// `callsOfAction` beside it does for a new fetch-bearing one.
///
/// The exhaustive match did stop 1536 here; it could not stop 1126, which
/// WIDENED an existing arm rather than adding one, so the clipboard's `text`
/// went uncounted from that release until this one. That is corrected in the
/// same change and named rather than quietly folded in: a walk that counted one
/// widened `TextSource` slot and not the other would be worse than one that
/// counted neither, because the omission would then look deliberate.
///
/// A `valueFrom` read is a DISPATCH-TIME read: it resolves when the gesture
/// fires, not at render, which is why the reactive walk deliberately does not
/// subscribe it (the recorded asymmetry in the Phase 936 census). Analysis
/// counts it regardless — the tree does read that key/filter/query, and a
/// consumption rule reasoning from its absence would be reasoning from a
/// surface it simply never looked at.
let private usesAt<'Msg> (action: Action<'Msg>) : BindingUse list =
    match action with
    | Action.SetState(_, _, Some valueFrom) -> usesOfBinding valueFrom
    | Action.SetState(_, _, None) -> []
    // Its members are reached by `usesOfAction`'s fold.
    | Action.Chain _ -> []
    // Phases 1126 / 1536 — a `TextSource` payload may be `Bound`, and both of
    // these resolve at DISPATCH time exactly as `valueFrom` does. The same
    // asymmetry the doc block above records therefore applies: the reactive
    // walk does not subscribe them, and analysis counts them regardless,
    // because the tree does read that key.
    | Action.WriteToClipboard text -> usesOfText text
    | Action.Navigate(route, _) -> usesOfText route
    // Phase 1537 — a FOURTH binding-bearing slot (the prompt's `TextSource`,
    // which may be `Bound`, so the question can name what the reader selected),
    // plus the two continuations, which `usesOfAction`'s fold reaches exactly
    // as it reaches `Chain`'s members. Both resolve at DISPATCH time, so the
    // recorded asymmetry above applies to them unchanged.
    | Action.Confirm(prompt, _, _) -> usesOfText prompt
    // Phase 2107 — the condition (and a `Choose`'s exit assertion) resolve at
    // DISPATCH time, exactly as `valueFrom` does; the arms are the fold's.
    | Action.Choose(condition, _, _, exit) ->
        usesOfBinding condition
        @ (exit |> Option.map usesOfBinding |> Option.defaultValue [])
    | Action.Require condition -> usesOfBinding condition
    | Action.Call _
    | Action.Dispatch _
    | Action.Notify _
    | Action.AiTool _
    | Action.CommitLocal _
    | Action.ReadFileBody _
    // Phase 1124 — payload-free; nothing to read a binding from.
    | Action.Print
    // Phase 1537 — a node id the author wrote, never a binding.
    | Action.Focus _
    | Action.Invoke _ -> []

/// Binding usages carried by an ACTION value and every action nested in it.
/// Phase 2039 — the nesting is the generated `Action.fold`, in preorder.
let usesOfAction<'Msg> (action: Action<'Msg>) : BindingUse list =
    Generated.Action.fold (fun found a -> found @ usesAt a) [] action

#warnon "44"

/// The State key a WRITE-BACK slot commits to, and whether committing also runs
/// host code that may write elsewhere. A slot holding any other binding shape
/// gives the renderer's write-back default nowhere to write — the FUARAN069
/// inert-control condition — so it contributes no write. A `Local` buffers and
/// commits to whatever it re-syncs FROM, so its destination is `initialFrom`'s;
/// its `onCommit` hook is host code layered on top of that.
///
/// Fuaran-UI Phase 1538 — a `commitTo` DECLARES the destination, so it wins over
/// the re-sync source's. That is what narrows FUARAN069's `Local` exemption to
/// what it always meant: a buffer is not inert when it carries a closure, a
/// declared commit key, OR a writable re-sync source — and one carrying none of
/// the three warns, because it buffers a value and then has nowhere to put it.
let rec writeBackTargetOf<'T> (binding: Binding<'T>) : string option * bool =
    match binding with
    | Binding.State(key, _) -> Some key, false
    | Binding.Local(_, _, initialFrom, onCommit, _, _, commitTo) ->
        let key, opaque = writeBackTargetOf initialFrom

        let destination =
            match commitTo with
            | Some _ -> commitTo
            | None -> key

        destination, opaque || onCommit.IsSome
    | _ -> None, false

/// The FILTER name a write-back slot commits to — `writeBackTargetOf`'s twin on
/// the other store (Phase 1785).
///
/// **It mirrors the reference write-back path arm for arm, and that is the whole
/// derivation.** `Fuaran.UI.Renderer`'s `writeBackTo` writes on exactly two
/// binding shapes: `Binding.State(key, _)` to the state store, and
/// `Binding.Filter(name, _)` to the filter store; every other shape is a no-op,
/// which is the FUARAN069 inert-control condition. `writeBackTargetOf` answers
/// the first arm and said nothing about the second, so a control driving a
/// filter — a `Select` whose `values` binds `Binding.Filter` — was recorded by
/// this walk as a READ alone and projected as an ungrounded consumer.
///
/// Two deliberate asymmetries with `writeBackTargetOf`, each read off the
/// renderer rather than chosen:
///
///  * **A `Binding.Local` contributes nothing.** `writeBackTo` never receives one
///    (its `_` arm would drop it); a buffer's commit is flushed by `commitLocalTo`,
///    which CONSTRUCTS a `Binding.State` and so can only ever reach the state
///    store. There is no path by which a buffer commits to a filter.
///  * **The default is not consulted.** `writeBackTo` matches
///    `Binding.Filter(name, _)`, so a slot carrying a default writes exactly as
///    one without does.
///
/// Fuaran-UI Phase 1801 — that second asymmetry used to be an asymmetry with
/// `isWriteBackTarget` as well, which admitted `Binding.Filter(_, None)` alone
/// and so called a DEFAULTED filter slot inert: FUARAN069 reported as unwired a
/// control the reference host writes on every change. The two answers can no
/// longer be held apart, because the predicate below is DERIVED from this
/// function rather than restating its arm.
let filterWriteTargetOf<'T> (binding: Binding<'T>) : string option =
    match binding with
    | Binding.Filter(name, _) -> Some name
    | _ -> None

/// THE predicate for "the Phase 426 control write-back default has somewhere to
/// write" — FUARAN069's inert-control condition, and the same question the client
/// renderer and the SSR renderer each ask before choosing their markup.
///
/// **One definition, here, and that is the point of the function existing**
/// (Phase 1667). It stood as three byte-identical private copies — in
/// `PreEmitValidate.fs`, `Fuaran.UI.Renderer/Render.fs` and
/// `Fuaran.UI.Renderer.Server/Render.fs` — each carrying a comment asserting they
/// must stay one predicate, which is the weakest possible form of that guarantee:
/// three copies agree until one of them is edited. It lives in this module
/// because this is where `writeBackTargetOf` already answers the harder half of
/// the same question, and because `Fuaran.UI` is upstream of both renderers and of
/// the validator.
///
/// **Fuaran-UI Phase 1801 — it is DERIVED rather than restated, and that is the
/// whole of "the walk and the rule agree by construction".** The closed list of
/// write-back DESTINATIONS is the two functions above — `writeBackTargetOf` on
/// the state store, `filterWriteTargetOf` on the filter store — each mirrored
/// arm-for-arm off the reference renderer's `writeBackTo`. This predicate is
/// their union, so there is no third enumeration of the vocabulary left to drift
/// from them. Phase 1667 made three copies into one definition; this makes that
/// one definition a derivation, which is the difference between two answers that
/// agree and two answers that cannot differ.
///
/// It moved exactly ONE answer on the way: `Binding.Filter(name, Some default)`,
/// which the previous `Binding.Filter(_, None)` arm called inert while
/// `writeBackTo`'s `Binding.Filter(name, _)` arm writes it on every change. That
/// was a false FUARAN069, a rating control given the non-interactive ARIA role,
/// and an SSR picture where an adjustable control belonged.
///
/// The `opaque` half is `writeBackTargetOf`'s, carried through unchanged: a
/// `Binding.Local` is live when its commit pipeline has a destination — an
/// `onCommit` closure, a declared `commitTo`, or a writable re-sync source — and
/// one carrying none of the three buffers a value and then has nowhere to put it,
/// which is what Phase 1538 corrected.
let isWriteBackTarget<'T> (binding: Binding<'T>) : bool =
    let stateDestination, opaque = writeBackTargetOf binding

    stateDestination.IsSome || opaque || (filterWriteTargetOf binding).IsSome

/// The write-side facts of one `FormFieldKind`'s value slot.
type FormFieldWrite =
    {
        /// The State key an explicit value binding commits to.
        Target: string option
        /// True when the value slot is ABSENT, so the Phase 694 auto-bind
        /// decides the destination from the field's own id (in a form) or the
        /// FilterStore (on a chip) — a distinction only the caller can make.
        SlotAbsent: bool
        /// True when a change handler, or a `Local`'s `onCommit`, may write
        /// somewhere this walk cannot see.
        Opaque: bool
    }

/// `writeBackTargetOf` over a `FormFieldKind`'s value slot, plus its handler.
/// Phase 2177 — both read through the generated projections
/// (`Generated.FormFieldKind.value` / `.onChange`), which reach every case, so a
/// new field kind is counted here with no arm to forget.
let formFieldWriteFacts<'Msg> (kind: FormFieldKind<'Msg>) : FormFieldWrite =
    let hasHandler = (Generated.FormFieldKind.onChange kind).IsSome

    match Generated.FormFieldKind.value kind with
    | Some b ->
        let target, opaque = writeBackTargetOf b

        { Target = target
          SlotAbsent = false
          Opaque = opaque || hasHandler }
    | None ->
        { Target = None
          SlotAbsent = true
          Opaque = hasHandler }

/// `filterWriteTargetOf` over a `FormFieldKind`'s value slot (Phase 1785) — the
/// filter-channel twin of `formFieldWriteFacts`, and a sibling rather than a
/// field on `FormFieldWrite` because that record is published.
///
/// Phase 2177 — the value slot is the generated projection, one type on every
/// case, so this and `formFieldWriteFacts` read the same slot through the same
/// accessor rather than through two copies of a fifteen-arm match.
///
/// A HANDLER is not consulted, and the difference from `formFieldWriteFacts` is
/// the point: that function reports opacity, because a closure may write
/// anywhere. Here the question is which filter this slot commits to, and a
/// present handler means the closure wins and no store is touched at all —
/// `fieldChange` dispatches and returns. The caller that needs "a handler may
/// have written something unseen" already has `FormFieldWrite.Opaque`.
let formFieldFilterWrite<'Msg> (kind: FormFieldKind<'Msg>) : string option =
    Generated.FormFieldKind.value kind |> Option.bind filterWriteTargetOf

// Phase 1152 — see the note above `callsOfAction`. The inner `recordStateAction`
// walk classifies `Action.Dispatch` as an opaque writer, so it names the marked
// case. The directive sits on the WHOLE declaration rather than on that inner
// walk because a `#nowarn` inside a function body, while the compiler accepts
// it, is not parseable by Fantomas — and an unformattable file fails the gate.
#nowarn "44"

/// Fuaran-UI Phase 2069 — the keys a rendered surface subscribes, one set per
/// channel. A projection of the walk's uses: a key is here because a binding the
/// render resolves reads it, so the subscription and the analysis cannot name
/// different slots.
type ReactiveKeys =
    { State: Set<string>
      Filter: Set<string>
      Selection: Set<string>
      Query: Set<string> }

/// Fuaran-UI Phase 2069 — what a renderer needs from a tree before its first
/// binding resolves, from ONE walk: the seeds, the fragment declarations and the
/// reactive keys. `Fragments` is in walk order, not the registry's canonical
/// order, which only a repeated name can tell apart
/// (`FragmentExpansion.registryOf`).
type RenderFacts<'Msg> =
    { StateSeeds: Map<string, obj>
      SelectionSeeds: Map<string * string, obj>
      Fragments: (string * Node<'Msg>) list
      Keys: ReactiveKeys }

/// The four accumulators behind `ReactiveKeys`.
type private KeySink =
    { StateKeys: System.Collections.Generic.HashSet<string>
      FilterKeys: System.Collections.Generic.HashSet<string>
      SelectionKeys: System.Collections.Generic.HashSet<string>
      QueryKeys: System.Collections.Generic.HashSet<string> }

let private newKeySink () : KeySink =
    { StateKeys = System.Collections.Generic.HashSet<string>()
      FilterKeys = System.Collections.Generic.HashSet<string>()
      SelectionKeys = System.Collections.Generic.HashSet<string>()
      QueryKeys = System.Collections.Generic.HashSet<string>() }

/// Fold one use into the channel it subscribes. A `Query` subscribes its own
/// slot and the filters that scope it; every use that is not a read of a
/// reactive channel subscribes nothing.
let rec private noteReactiveUse (sink: KeySink) (u: BindingUse) : unit =
    match u with
    | BindingUse.State k
    | BindingUse.TransformStateSource(k, _) -> sink.StateKeys.Add k |> ignore
    | BindingUse.Filter name
    | BindingUse.TransformParamFilter name -> sink.FilterKeys.Add name |> ignore
    | BindingUse.Selection target -> sink.SelectionKeys.Add target |> ignore
    | BindingUse.Query(name, dependsOn) ->
        sink.QueryKeys.Add name |> ignore

        for filter in dependsOn do
            sink.FilterKeys.Add filter |> ignore
    | BindingUse.TransformSite site ->
        for read in site.SourceReads do
            noteReactiveUse sink read
    | BindingUse.TransformParam _
    | BindingUse.Computed
    | BindingUse.StateSeed _
    | BindingUse.SelectionSeed _
    | BindingUse.InlineTable _
    | BindingUse.UnstyledDateFormat -> ()

let private sealKeys (sink: KeySink) : ReactiveKeys =
    { State = Set.ofSeq sink.StateKeys
      Filter = Set.ofSeq sink.FilterKeys
      Selection = Set.ofSeq sink.SelectionKeys
      Query = Set.ofSeq sink.QueryKeys }

/// The reactive keys a list of uses opens: the projection `renderFacts` folds
/// while it walks, for a caller holding one binding's uses.
let reactiveKeysOf (uses: BindingUse list) : ReactiveKeys =
    let sink = newKeySink ()

    for u in uses do
        noteReactiveUse sink u

    sealKeys sink

/// The seed map over declarations in walk order; see `stateSeedsOf` for the
/// rules.
let private stateSeedMap (decls: StateSeedDecl list) : Map<string, obj> =
    decls
    |> List.fold
        (fun acc (d: StateSeedDecl) ->
            match d.Value with
            // A null seed carries nothing — an absent value cannot be the value
            // before anything else has said anything.
            | null -> acc
            // Nor can an EMPTY table: it is the value an unseeded slot already
            // has, so declaring it says nothing, and letting it win the
            // first-declaration race would make document order matter (see
            // `isEmptySeed`).
            | _ when isEmptySeed d.Fingerprint -> acc
            | value ->
                // Phase 1550 — `isReserved`, not the prefix alone: a key the
                // host declared by name is one a tree cannot write, so a
                // tree-declared seed must not fill it either. Seeding is a
                // tree-originated population of the slot by another route.
                if Fuaran.UI.StateKeyPolicy.isReserved d.Key || Map.containsKey d.Key acc then
                    acc
                else
                    Map.add d.Key value acc)
        Map.empty

/// The designed selections over declarations in walk order; see
/// `selectionSeedsOf` for the rules.
let private selectionSeedMap (decls: SelectionSeedDecl list) : Map<string * string, obj> =
    decls
    |> List.fold
        (fun acc (d: SelectionSeedDecl) ->
            match d.Value with
            | null -> acc
            | _ when Map.containsKey (d.Target, d.Field) acc -> acc
            | value -> Map.add (d.Target, d.Field) value acc)
        Map.empty

/// Fuaran-UI Phase 2530 — one node a reactive render puts behind its own
/// subscription boundary, and the keys that boundary subscribes.
///
/// `Keys` are what the node READS, which is narrower than what it declares: a
/// Transform or Expr param its pipeline does not reference reads nothing (its
/// value cannot move the output). `Opaque` is a node that may read any key — a
/// `Computed` binding or a registered `Custom` renderer — and subscribes to every
/// key the surface reads. A read inside a subtree the render does not reach on
/// its own (a slot argument, an envelope `fallback`) is attributed to the nearest
/// ancestor the walk renders. A `FragmentRef`'s entry carries every key its
/// fragment's body reads, through the references nested in it, because the
/// expansion the renderer draws is a copy of the body, never the body itself.
type ReaderEntry<'Msg> =
    { Node: Node<'Msg>
      Keys: ReactiveKeys
      Opaque: bool }

/// The reads one rendered node (or one fragment body) accumulates, its key sink
/// made on the first read.
type private ReaderSink =
    { mutable Sink: KeySink option
      mutable Opaque: bool }

let private emptyKeys: ReactiveKeys =
    { State = Set.empty
      Filter = Set.empty
      Selection = Set.empty
      Query = Set.empty }

let private isEmptyKeys (k: ReactiveKeys) : bool =
    k.State.IsEmpty && k.Filter.IsEmpty && k.Selection.IsEmpty && k.Query.IsEmpty

/// The union of two key sets, channel by channel.
let unionKeys (a: ReactiveKeys) (b: ReactiveKeys) : ReactiveKeys =
    { State = Set.union a.State b.State
      Filter = Set.union a.Filter b.Filter
      Selection = Set.union a.Selection b.Selection
      Query = Set.union a.Query b.Query }

/// Fact object -> the node object that held it when the walk recorded it, by
/// reference: a fact names its node by id, and two nodes sharing an id are two
/// occurrences, so only the holder says which of them the fact is about. Kept
/// only by `collectHeld`, for each fact a cross-tree rule of the pre-emit
/// validator judges (every element of `Uses`, `DeclaredFilters`, `Calls`,
/// `Closures`, `StateKeys.Writes`, `SwitchSelectors`, `TransformInertSources`,
/// `VisibleStateSources`, `Seeds` and `InlineTables`).
type internal FactHolders = System.Collections.Generic.Dictionary<obj, obj>

/// Collect the tree-wide binding facts for `node` (see `TreeBindingFacts`) AND
/// the filter-channel write direction beside them (see `TreeFacts`), in ONE
/// walk, descending through layout children, error-boundary subtrees, and
/// fragment-decl bodies (`FragmentRef` carries no body; a `Mount` guest is an
/// opaque isolation boundary — both contribute their own node id only).
///
/// `collect` is this function's `Bindings` half and is the entry point every
/// shipped rule still uses; prefer this one where the write direction is wanted,
/// so the two halves come from the same walk rather than from two.
///
/// **Two passes, one slot enumeration (Phase 2069).** `analysis` is the whole
/// walk `collectFacts` publishes. With it off this is the pass a renderer runs on
/// every render of a tree built fresh, so it keeps only what `RenderFacts` needs:
/// no node index, no write projection, no action reads, no row normalisation for
/// a table that seeds nothing. `inUses` then means "this subtree renders here":
/// the envelope `fallback` and slot arguments are outside it, as they are outside
/// `NodeChildren.Reach.fragmentScope`, so they declare no fragment and open no
/// subscription, while their seeds still count.
///
/// **The reader projection (Phase 2530).** With `readers` on (never with
/// `analysis`) the same walk also attributes every read to the node that renders
/// it (see `ReaderEntry`), and every slot is read under `referencedOnly`, so the
/// keys — the surface's and each reader's — are what the tree READS.
let private walkTree<'Msg>
    (analysis: bool)
    (readers: bool)
    (holders: FactHolders option)
    (root: Node<'Msg>)
    : TreeFacts * RenderFacts<'Msg> * ReaderEntry<'Msg> list =
    let referencedOnly = readers

    // The node being walked, and `hold`, which records it as the holder of a
    // fact the walk has just recorded (see `FactHolders`).
    let holding: obj ref = ref (root :> obj)

    let hold (fact: 'Fact) =
        match holders, box fact with
        | None, _
        | _, null -> ()
        | Some h, key -> h[key] <- holding.Value

    let uses = ResizeArray<NodeBindingUse>()
    let declaredFilters = ResizeArray<string * string>()
    let calls = ResizeArray<CallUse>()
    let closures = ResizeArray<ClosureUse>()
    let nodes = System.Collections.Generic.Dictionary<string, bool>()

    // Phase 2069 — every `FragmentDecl` inside the fragment scope
    // (`NodeChildren.Reach.fragmentScope`), in walk order, so a renderer's
    // context builder reads its registry off this walk instead of running
    // `FragmentExpansion.collectFragments` as a second one. The envelope
    // `fallback` and a slot argument are outside the scope, as the registry
    // walk has always had it (`FragmentRegistryFixture`); the counter says how
    // many of those positions the walk is currently under.
    let fragmentDecls = ResizeArray<string * Node<'Msg>>()
    let mutable outsideFragmentScope = 0

    // ── The Phase 932 State-channel projection (see `StateKeyFacts`) ──
    let stateReads = System.Collections.Generic.HashSet<string>()
    let stateWrites = ResizeArray<string * string>()
    let mutable opaqueReader = false
    // Phase 1761 — where each opaque read sits (see `StateKeyFacts.OpaqueReaders`).
    // Recorded beside every assignment of the flag, so the two cannot disagree.
    let opaqueReaders = ResizeArray<OpaqueReaderAt>()
    let mutable opaqueReadersSeen: Set<OpaqueReaderAt> = Set.empty

    let noteOpaqueReader (at: OpaqueReaderAt) =
        opaqueReader <- true

        if not (Set.contains at opaqueReadersSeen) then
            opaqueReadersSeen <- Set.add at opaqueReadersSeen
            opaqueReaders.Add at

    // ── The Phase 1785 filter-channel write direction (see `TreeFacts`) ──
    let filterWrites = ResizeArray<string * string>()

    // ── The write-side projection FUARAN103 runs on ──
    let stateWriteKeys = System.Collections.Generic.HashSet<string>()
    let switchSelectors = ResizeArray<string * string>()
    let mutable opaqueWriter = false

    // ── The Phase 865 read-side projection FUARAN105 runs on ──
    let transformInertSources = ResizeArray<string * string>()

    // ── The Phase 1535 projection FUARAN148 runs on ──
    let visibleStateSources = ResizeArray<string * string>()

    // ── The Phase 1075 seeding projection (the resolver's seed map, FUARAN106,
    //    FUARAN107) ──
    let seeds = ResizeArray<StateSeedDecl>()
    let selectionSeeds = ResizeArray<SelectionSeedDecl>()
    let inlineTables = ResizeArray<InlineTableDecl>()
    // Phase 1615 — every `Binding.Transform` site, in walk order.
    let transformSites = ResizeArray<TransformSiteDecl>()

    // ── The Phase 2069 render pass (see `RenderFacts`) ──
    let reactiveKeys = newKeySink ()

    // Phase 2530 — the reader projection, kept only under `readers`: a sink per
    // rendered node in walk order, the stack of rendered nodes a read is
    // attributed to, and per fragment name the reads of its body and the
    // fragments its body references.
    let readerFrames = ResizeArray<Node<'Msg> * ReaderSink>()
    let readerStack = ResizeArray<ReaderSink>()
    let fragmentStack = ResizeArray<string>()
    // The sinks every read beneath them also reaches: an `ErrorBoundary`'s, for
    // its child, since its catch is synchronous and no boundary is placed inside.
    let absorbing = ResizeArray<ReaderSink>()
    let fragmentSinks = System.Collections.Generic.Dictionary<string, ReaderSink>()

    let fragmentEdges =
        System.Collections.Generic.Dictionary<string, ResizeArray<string>>()

    let fragmentRefs = ResizeArray<Node<'Msg> * string>()

    let newReaderSink () : ReaderSink = { Sink = None; Opaque = false }

    let fragmentSink (name: string) : ReaderSink =
        match fragmentSinks.TryGetValue name with
        | true, sink -> sink
        | _ ->
            let sink = newReaderSink ()
            fragmentSinks[name] <- sink
            sink

    let intoReader (u: BindingUse) (target: ReaderSink) =
        match u with
        | BindingUse.Computed -> target.Opaque <- true
        | _ ->
            let sink =
                match target.Sink with
                | Some sink -> sink
                | None ->
                    let sink = newKeySink ()
                    target.Sink <- Some sink
                    sink

            noteReactiveUse sink u

    let noteReader (u: BindingUse) =
        intoReader u readerStack[readerStack.Count - 1]

        for name in fragmentStack do
            intoReader u (fragmentSink name)

        for sink in absorbing do
            intoReader u sink

    let fragments = ResizeArray<string * Node<'Msg>>()

    /// An EMPTY table is not a copy of anything. `TransformLive.emptySource` is
    /// what a live source with no data decodes to and what `[]` normalises to,
    /// so recording it would make every pair of empty sources in one tree read
    /// as duplicated data.
    let isNonEmptyTable (t: Fuaran.Core.Table) =
        not (List.isEmpty t.Columns) || not (List.isEmpty t.Schema)

    /// A closure produces an arbitrary `Action` at dispatch time, so it may
    /// write any key. Seeing one stands the write-side rule down for the whole
    /// tree — over-counting an opaque writer costs a missed finding, and the
    /// alternative costs a false accusation of a tree that is perfectly correct.
    let noteOpaqueIf (present: bool) =
        if present then
            opaqueWriter <- true

    /// Fold one `writeBackTargetOf` result into the write projection.
    let addStateWrite (writer: string) (key: string) =
        let fact = writer, key
        stateWrites.Add fact
        hold fact
        stateWriteKeys.Add key |> ignore

    let noteWriteBack (writer: string) (target: string option, opaque: bool) =
        target |> Option.iter (addStateWrite writer)
        noteOpaqueIf opaque

    /// Phase 1785 — ONE write-back position, folded into BOTH channels.
    ///
    /// **The single call is the anti-drift property, not a convenience.** The
    /// state half and the filter half are two questions about the same slot, and
    /// a position that answered one without the other is exactly the defect this
    /// phase closes; asking them at one call site makes it impossible for the two
    /// enumerations to diverge as the vocabulary grows.
    ///
    /// **THE CLOSED LIST OF WRITE-BACK POSITIONS, stated once, here.**
    ///
    /// The membership rule is a measurement, not a taste: a position is on the
    /// list iff the reference host's write-back path — `writeBackTo` in
    /// `Fuaran.UI.Renderer`, reached directly or through `fieldChange` /
    /// `pairFieldChange` — can be shown to write it in response to a USER ACT
    /// when the slot's handler is omitted. The evidence per position is the
    /// call site in that renderer, named here so a later reader checks the list
    /// against the host rather than against this comment:
    ///
    ///  * `Disclosure.open` — the header toggle's `| None -> writeBackTo ctx
    ///    spec.Open`.
    ///  * `Modal.open` — the backdrop / close gesture's `dismiss ()`, whose
    ///    handler-free arm is `writeBackTo ctx spec.Open (Some(box false))`.
    ///  * `Tabs.activeIndex` — a tab click's `| None -> writeBackTo ctx
    ///    spec.ActiveIndex`.
    ///  * `Tabs.activeTag` — the same click's tag arm, `writeBackTo ctx
    ///    tagBinding`.
    ///  * `Select.value` and `Select.values` — the choice handlers' `| None ->
    ///    writeBackTo ctx spec.Value` / `... values`.
    ///  * every `Form` field's value slot — `fieldChange`, whose handler-free
    ///    arm IS `writeBackTo`, reached by every `FormFieldKind`.
    ///  * an editable `DataGrid`'s `source` commit destination — the row-edit
    ///    and transfer paths' `WriteRows = fun destination rows -> writeBackTo
    ///    ctx destination ...`.
    ///
    /// **`Stepper.activeStep` and `Toast.open` are NOT on it, on either
    /// channel** (Phase 1785 for the filter half, Fuaran-UI Phase 1801 for the
    /// state half). The renderer RESOLVES a stepper's `ActiveStep` to mark the
    /// active step and its step-header click runs `OnSelect` or nothing; a
    /// `Toast`'s dismiss button carries no handler at all, so its `Open` decides
    /// the `hidden` attribute and is written by nothing. Neither reaches
    /// `writeBackTo` on any path. A position that cannot be shown writing on the
    /// reference host is not on this list — and 1785 applying that rule to one
    /// channel while the other went on asserting the opposite is exactly the
    /// two-ideas-of-one-thing this phase closes.
    let noteWriteBackOf (writer: string) (binding: Binding<'T>) =
        if analysis then
            noteWriteBack writer (writeBackTargetOf binding)

            filterWriteTargetOf binding
            |> Option.iter (fun name -> filterWrites.Add(writer, name))

    /// A `FormFieldKind`'s value slot is a write-back DESTINATION.
    /// `implicitKey` is what the Phase 694 auto-bind writes when the slot is
    /// ABSENT: the field's own id inside a form, and NOTHING on a filter chip,
    /// whose channel is the FilterStore rather than the State store.
    ///
    /// Phase 1785 — `writer` is the node holding the field, and `onChip` says
    /// whether this is a `Filters` chip's slot rather than a `Form` field's. A
    /// chip contributes NO filter write here: the renderer writes the chip's
    /// declared `FilterSpec.Name`, not whatever its value slot binds, so on the
    /// cross-reading shape (declare `alpha`, read `beta`) reading the slot would
    /// name the wrong filter. That destination is already `DeclaredFilters`.
    let recordFormFieldWrites (writer: string) (onChip: bool) (implicitKey: string option) (kind: FormFieldKind<'Msg>) =
        if analysis then
            let facts = formFieldWriteFacts kind
            noteWriteBack writer (facts.Target, facts.Opaque)

            if not onChip then
                formFieldFilterWrite kind
                |> Option.iter (fun name -> filterWrites.Add(writer, name))

            if facts.SlotAbsent then
                implicitKey |> Option.iter (addStateWrite writer)

    /// Fold usages into the STATE projection only. Every read surface reaches
    /// this, including the ones deliberately kept out of `Uses`. `readerId` is
    /// the node whose spec holds the binding — carried because FUARAN105 names
    /// the reading node, and this is the one fold every read surface reaches.
    let recordStateOf (readerId: string) (found: BindingUse list) =
        for u in found do
            match u with
            | BindingUse.State k -> stateReads.Add k |> ignore
            | BindingUse.Computed -> noteOpaqueReader (OpaqueReaderAt.Computed readerId)
            // A Transform's live `State` source IS a read of that key, and the
            // fold belongs here rather than in `Uses` — see
            // `BindingUse.TransformStateSource`.
            //
            // Phase 865 additionally records the DEFAULT-LESS source as
            // FUARAN105's subject; a source carrying its own default is what
            // makes the initial snapshot real, so it is a read and nothing
            // more.
            | BindingUse.TransformStateSource(key, hasDefault) ->
                stateReads.Add key |> ignore

                if not hasDefault then
                    let fact = readerId, key
                    transformInertSources.Add fact
                    hold fact
            // Phase 1075 — the seeding projection. Every read surface reaches
            // this fold, which is what makes the seed map slot-complete rather
            // than complete only where `Uses` happens to be.
            | BindingUse.StateSeed(key, value, fingerprint) ->
                let fact =
                    { Reader = readerId
                      Key = key
                      Value = value
                      Fingerprint = fingerprint }

                seeds.Add fact
                hold fact
            | BindingUse.SelectionSeed(target, field, value) ->
                selectionSeeds.Add
                    { Reader = readerId
                      Target = target
                      Field = field
                      Value = value }
            | BindingUse.InlineTable(table, seedKey) ->
                if isNonEmptyTable table then
                    let fact =
                        { Reader = readerId
                          SeedKey = seedKey
                          Table = table }

                    inlineTables.Add fact
                    hold fact
            // Phase 1615 — the site projection. It folds HERE, beside the
            // seeding one and for the same reason: every read surface reaches
            // `recordStateOf`, including the ones deliberately kept out of
            // `Uses`, so the enumeration is slot-complete rather than complete
            // only where `Uses` happens to be.
            | BindingUse.TransformSite site -> transformSites.Add { Reader = readerId; Site = site }
            | _ -> ()

    // `inUses` is false while walking a subtree that contributes STATE facts but
    // must not widen `Uses` / `Calls` / `Nodes` — a `StateBehaviour` branch or a
    // `SlotArg` argument tree. Those subtrees were never walked here before, so
    // feeding them into the consumption-union checks would change five shipped
    // rules' verdicts as a side-effect of adding a Warning.
    let recordForRender (inUses: bool) (readerId: string) (found: BindingUse list) =
        for u in found do
            match u with
            | BindingUse.StateSeed(key, value, fingerprint) ->
                let fact =
                    { Reader = readerId
                      Key = key
                      Value = value
                      Fingerprint = fingerprint }

                seeds.Add fact
                hold fact
            | BindingUse.SelectionSeed(target, field, value) ->
                selectionSeeds.Add
                    { Reader = readerId
                      Target = target
                      Field = field
                      Value = value }
            | _ ->
                if inUses then
                    noteReactiveUse reactiveKeys u

                if readers then
                    noteReader u

    let record (inUses: bool) (readerId: string) (found: BindingUse list) =
        if analysis then
            recordStateOf readerId found
        else
            recordForRender inUses readerId found

        if analysis && inUses then
            for u in found do
                match u with
                // Phase 1075 — the same posture for the two seeding cases. A
                // declaring reader still contributes its `State key` read to
                // `Uses`; the declaration itself is a fact about the SLOT, not
                // a consumption edge, and widening `Uses` would move five
                // shipped Error-severity rules' verdicts as a side effect.
                | BindingUse.StateSeed _
                | BindingUse.SelectionSeed _
                | BindingUse.InlineTable _
                // Phase 1615 — the same posture, for the reason recorded on
                // `BindingUse.TransformSite`: a site is a fact about a slot,
                // not a second consumption edge beside the read that slot
                // already contributes.
                | BindingUse.TransformSite _ -> ()
                | _ ->
                    let fact = { Reader = readerId; Use = u }
                    uses.Add fact
                    hold fact

    /// Every `SetState` reachable from a wire-survivable action slot: the WRITE
    /// side. The `valueFrom` READ is collected by `usesOfAction` in
    /// `recordCalls` — through `record`, so it reaches `Uses` as well as the
    /// state projection — and must NOT be folded a second time here: `seeds`,
    /// `inlineTables` and `transformInertSources` are lists, so a doubled fold
    /// would report FUARAN105/106/107 twice on one slot.
    // ONE action's own write, not counting the actions nested in it;
    // `recordStateAction` below adds the nesting.
    let recordStateAt (readerId: string) (action: Action<'Msg>) =
        match action with
        | Action.SetState(key, _, _) -> addStateWrite readerId key
        // The two recursive arms write nothing themselves. A `SetState` inside
        // a continuation is a write this slot performs on the reader's yes
        // (Phase 1537), which is why the fold must reach it: FUARAN105/106/107
        // reason from the keys written.
        | Action.Chain _
        | Action.Confirm _
        // Phase 2107 — the control arms write nothing; their arms are the fold's.
        | Action.Choose _
        | Action.Require _ -> ()
        // A declared result target names its destination; an `onResult` closure
        // does not, and may write anything at all.
        | Action.Call(_, onResult, into) ->
            match into with
            | Some(CallResultTarget.State key) -> stateWriteKeys.Add key |> ignore
            | _ -> ()

            noteOpaqueIf onResult.IsSome
        // The host-crossing arms. Each hands control to code the tree cannot
        // see, which may write the store directly.
        | Action.Dispatch _
        | Action.Invoke _
        | Action.AiTool _
        | Action.CommitLocal _
        | Action.ReadFileBody _ -> opaqueWriter <- true
        | Action.Navigate _
        | Action.Notify _
        // Phase 1124 — opens the reader's print dialogue and returns nothing;
        // it reaches no host code, so it is NOT an opaque writer.
        | Action.Print
        // Phase 1537 — moves focus inside the document already rendered; it
        // reaches no host code and writes no state.
        | Action.Focus _
        | Action.WriteToClipboard _ -> ()

    // Phase 2039 — every action nested in `action`, through the generated
    // `Action.fold`, in preorder.
    let recordStateAction (readerId: string) (action: Action<'Msg>) =
        Generated.Action.fold (fun () a -> recordStateAt readerId a) () action

    // Phase 2069 — an action slot is a DISPATCH-TIME read: it resolves when the
    // action fires, so the surface's keys subscribe nothing here. The reader
    // projection (Phase 2530) still attributes its reads to the node.
    let recordCalls (inUses: bool) (readerId: string) (action: Action<'Msg>) =
        if analysis then
            recordStateAction readerId action
            record inUses readerId (usesOfAction action)

            if inUses then
                for c in callsOfAction readerId action do
                    calls.Add c
                    hold c

                for c in closuresOfAction readerId action do
                    closures.Add c
                    hold c
        // Phase 2530 — a dispatch-time read still makes its node a READER: the
        // handler resolves against the context its node was last rendered under,
        // so a reactive render re-renders the node when a key its action reads
        // moves, and the handler it holds resolves the current value.
        elif readers then
            for u in usesOfAction action do
                noteReader u

    /// A state key a renderer reads off a plain string slot, with no `Binding`
    /// for the uses to carry.
    let noteStateRead (inUses: bool) (key: string) =
        if analysis then
            stateReads.Add key |> ignore
        else
            if inUses then
                reactiveKeys.StateKeys.Add key |> ignore

            if readers then
                noteReader (BindingUse.State key)

    /// A row feed's uses. Normalising rows to a table is for the seed comparison
    /// and the inline-table rule, so the render pass skips it where the feed
    /// seeds nothing.
    let rowFeed (binding: Binding<Map<string, obj> seq>) =
        match binding with
        | Binding.Static _ when not analysis -> []
        | _ -> rowFeedUses referencedOnly binding

    // Phase 2054 — the slot readers below fold each slot's usages straight into
    // the accumulators, one `record` per slot, in document order (Phase 2381,
    // see `walkNode`). Recording `a` then `b` leaves every accumulator exactly as
    // recording `a @ b` did — `record` appends per accumulator, in order, and no
    // two slots of one node interleave within one accumulator — so the walk
    // builds no per-node list of usages to concatenate and then fold.
    let recordText (inUses: bool) (readerId: string) (text: TextSource) =
        record inUses readerId (usesOfTextIn referencedOnly text)

    let recordTextOpt (inUses: bool) (readerId: string) (text: TextSource option) =
        match text with
        | Some t -> recordText inUses readerId t
        | None -> ()

    let recordBinding (inUses: bool) (readerId: string) (binding: Binding<'T>) =
        record inUses readerId (usesOfBindingIn referencedOnly binding)

    let recordBindingOpt (inUses: bool) (readerId: string) (binding: Binding<'T> option) =
        match binding with
        | Some b -> recordBinding inUses readerId b
        | None -> ()

    // Phase 2530 — under `readers`, a node the render reaches on its own opens
    // a frame its reads (and those of every subtree it holds that the render
    // does not reach on its own) are attributed to.
    let rec walk (inUses: bool) (n: Node<'Msg>) =
        let held = holding.Value
        holding.Value <- n :> obj

        if readers && inUses then
            let sink = newReaderSink ()
            readerFrames.Add(n, sink)
            readerStack.Add sink
            walkNode inUses n
            readerStack.RemoveAt(readerStack.Count - 1)
        else
            walkNode inUses n

        holding.Value <- held

    and walkNode (inUses: bool) (n: Node<'Msg>) =
        let readerId = n.Id

        if analysis && inUses then
            nodes[readerId] <-
                match Kind.category n.Kind with
                | NodeCategory.Visualisation -> true
                | _ -> false

        if not analysis && inUses then
            match n.Kind with
            | NodeKind.FragmentDecl spec -> fragments.Add(spec.Name, spec.Body)
            | _ -> ()

        // Phase 2381 — EVERY member is recorded in the canonical document's
        // member order (WIRE_FORMAT §27.8.2: members sorted by name), here and in
        // each kind arm below: on the node `accessibility`, `fallback`, `kind`,
        // `state`, `tooltip`, `visible`; inside a kind or a record, its members
        // by name, a list's items in index order. So every list this walk returns
        // is in document order, and "the first declaration" of a repetition (the
        // seed that takes effect, the copy a later one repeats) is the
        // document's first. `WalkConformanceTests` pins it against the canonical
        // bytes.
        match n.Accessibility with
        | Some a ->
            recordBindingOpt inUses readerId a.Hidden
            recordBindingOpt inUses readerId a.Label
        | None -> ()

        // Phase 1812 — the author-declared `fallback` is a wire-encoded node a
        // BEHIND reader renders in place of this one (WIRE_FORMAT §3.1). Its
        // readers are real to analysis — a dangling reference inside it is a
        // defect the behind reader meets first — so the walk descends. The
        // reactive walk (`Render.collectKeys`) deliberately does NOT: a current
        // reader never renders the fallback, and the census in
        // `WalkConformanceTests` records the asymmetry with its reason.
        match n.Fallback with
        | Some fallback -> walk (analysis && inUses) fallback
        | None -> ()

        // Phase 692 — one exhaustive match over the flat vocabulary, where this
        // was four nested ones under the category envelope. Every arm records
        // the bindings it reads, then walks the nodes it holds; only the
        // container kinds hold any.
        match n.Kind with
        // ── Layout ──
        | NodeKind.Box s ->
            walkAll inUses s.Children
            recordTextOpt inUses readerId s.Heading

            for kb in s.KeyBindings do
                recordCalls inUses readerId kb.Action
        | NodeKind.SplitPanel s ->
            // Phase 3342 (D119) — interactive split-panel state keys: read for
            // initial/live pane weight and collapse state, written by client
            // pointer drag, keyboard separator stepping, and collapse toggle.
            s.WeightStateKey |> Option.iter (noteStateRead inUses)
            s.CollapsedStateKey |> Option.iter (noteStateRead inUses)

            if analysis then
                s.WeightStateKey |> Option.iter (addStateWrite readerId)
                s.CollapsedStateKey |> Option.iter (addStateWrite readerId)

            walkAll inUses s.Children
        | NodeKind.SummaryList s ->
            walkAll inUses s.Children
            recordTextOpt inUses readerId s.Heading
        | NodeKind.Stepper s ->
            // Phase 1801 — NOT a write-back position, on EITHER channel.
            // The reference renderer resolves `ActiveStep` to mark the
            // active step, and a step-header click runs `OnSelect` or
            // nothing at all; it never reaches `writeBackTo`. Phase 1785
            // took the filter half off this list on exactly that evidence
            // and left the state half, which went on asserting the same
            // untrue thing on the other channel. A present `OnSelect` is
            // still an opaque writer — that is a claim about the CLOSURE,
            // which may write anything, not about this slot.
            noteOpaqueIf s.OnSelect.IsSome
            recordBinding inUses readerId s.ActiveStep

            walkAll inUses s.Children
        | NodeKind.Disclosure s ->
            walkAll inUses s.Children
            recordText inUses readerId s.Heading
            noteOpaqueIf s.OnToggle.IsSome
            noteWriteBackOf readerId s.Open
            recordBinding inUses readerId s.Open
        | NodeKind.Tabs s ->
            noteWriteBackOf readerId s.ActiveIndex
            recordBinding inUses readerId s.ActiveIndex
            s.ActiveTag |> Option.iter (noteWriteBackOf readerId)
            recordBindingOpt inUses readerId s.ActiveTag
            walkAll inUses s.Children
            noteOpaqueIf (s.OnSelect.IsSome || s.OnSelectTag.IsSome)

            match s.TabHeaders with
            | Some headers ->
                for h in headers do
                    recordBindingOpt inUses readerId h.Disabled
                    recordText inUses readerId h.Label
            | None -> ()
        | NodeKind.Modal s ->
            walkAll inUses s.Children
            recordTextOpt inUses readerId s.Heading
            // Modal's OnDismiss is the wire-survivable Action slot (Phase 428).
            s.OnDismiss |> Option.iter (recordCalls inUses readerId)
            // A dismissable modal's close gesture writes its own `open` slot.
            noteWriteBackOf readerId s.Open
            recordBinding inUses readerId s.Open
        | NodeKind.ScrollArea s -> walkAll inUses s.Children
        // ── Display ──
        | NodeKind.Heading h -> recordText inUses readerId h.Text
        | NodeKind.Text t -> recordText inUses readerId t.Text
        | NodeKind.Markdown m ->
            for c in m.Citations do
                c.Label |> Option.iter (recordText inUses readerId)

            recordText inUses readerId m.Text
        | NodeKind.Metric k ->
            // Phase 2472 - each further comparison reads a label and a value.
            for c in k.Comparisons do
                recordText inUses readerId c.Label
                recordBinding inUses readerId c.Value

            recordText inUses readerId k.Label
            recordTextOpt inUses readerId k.Subtext
            recordBindingOpt inUses readerId k.Trend
            recordBinding inUses readerId k.Value
        | NodeKind.Badge b -> recordText inUses readerId b.Label
        | NodeKind.Sparkline s -> recordBinding inUses readerId s.Source
        | NodeKind.Callout c ->
            recordText inUses readerId c.Body
            recordTextOpt inUses readerId c.Heading
            c.OnDismiss |> Option.iter (recordCalls inUses readerId)
        | NodeKind.Progress p ->
            recordTextOpt inUses readerId p.Caveat
            recordBinding inUses readerId p.Fraction
            recordTextOpt inUses readerId p.Label
        | NodeKind.Skeleton _ -> ()
        | NodeKind.Icon _ -> ()
        | NodeKind.LabelValueRow r ->
            recordTextOpt inUses readerId r.Help
            recordText inUses readerId r.Label
            recordBinding inUses readerId r.Value
        | NodeKind.Fact fa ->
            recordTextOpt inUses readerId fa.Help
            recordText inUses readerId fa.Label
            recordText inUses readerId fa.Value
        | NodeKind.Link l ->
            recordBinding inUses readerId l.Href
            recordText inUses readerId l.Label
        // Phase 1079 — `Caption` (Phase 1078) and every `SrcSet` candidate's
        // `Src` (Phase 1080) join `Src`/`Alt` here, and the omission they
        // close is the one this walk exists to prevent. Both slots hold
        // ordinary bindings over the same sources `Src` and `Alt` use, so a
        // caption bound to a State key, or a candidate resolved from a
        // query, was invisible to every analysis that runs on this walk:
        // unknown-key detection, write-back inference, the dependency
        // report. Neither slot arm was written; each new field simply landed
        // green, which is exactly the residue `WalkConformanceTests`'s own
        // header predicted for a new FIELD on an existing spec. The census
        // rows added with this fix are what make reverting either line red.
        | NodeKind.Image i ->
            recordText inUses readerId i.Alt
            recordTextOpt inUses readerId i.Caption
            recordBinding inUses readerId i.Src

            for e in i.SrcSet do
                recordBinding inUses readerId e.Src
        // Phase 1076 — three reactive slots, and the third is the one a
        // walk written from the record's field list would miss: `Poster`
        // lives inside the `MediaKind.Video` case payload, not on the spec.
        // A poster resolved from a query is as much a dependency as the
        // primary `Src`, so the case is matched rather than the slot
        // ignored; `Audio` genuinely contributes nothing beyond the shared
        // pair.
        | NodeKind.Media m ->
            match m.Kind with
            | MediaKind.Video(_, poster) -> recordBindingOpt inUses readerId poster
            | MediaKind.Audio -> ()

            recordText inUses readerId m.Label
            recordBinding inUses readerId m.Src

            // Phase 2069 — the slots the deleted reactive walk alone collected
            // (Phase 1110): a track's `Src` and `Label`, and the transcript.
            for t in m.Tracks do
                recordText inUses readerId t.Label
                recordBinding inUses readerId t.Src

            recordTextOpt inUses readerId m.Transcript
        // Phase 1111 — two reactive slots, both on the spec: the document
        // URL and the frame's accessible name. `Permissions` and
        // `AspectRatio` are closed enums, never bindings.
        | NodeKind.Embed e ->
            e.Src |> Option.iter (recordBinding inUses readerId)
            recordText inUses readerId e.Title
        | NodeKind.List l ->
            for item in l.Items do
                recordText inUses readerId item
        // Phase 1120 — a tree's bindings are its rows' labels, and the
        // recursion is over `TreeItem` rather than over `Node`, so nothing
        // below a `Tree` is a node to walk.
        | NodeKind.Tree t ->
            noteOpaqueIf t.OnSelect.IsSome
            // Phase 2069 — plain STRINGS the renderer reads, the grid's
            // `sortStateKey` shape: a row toggle writes one and a selection the
            // other, and the tree re-reads both (Phase 1120).
            t.ExpandedStateKey |> Option.iter (noteStateRead inUses)

            // An item's `children` precede its `label` in the document.
            let rec labels (items: TreeItem list) =
                for i in items do
                    labels i.Children
                    recordText inUses readerId i.Label

            labels t.Items
            t.SelectionStateKey |> Option.iter (noteStateRead inUses)
        | NodeKind.Toast t ->
            // Phase 1801 — NOT a write-back position, on EITHER channel; see
            // the `Stepper` arm above for the shape of the argument. A
            // `Toast`'s dismiss button carries no handler in the reference
            // renderer at all, so `Open` is READ to decide the `hidden`
            // attribute and written by nothing.
            recordText inUses readerId t.Message
            recordBinding inUses readerId t.Open
        | NodeKind.CodeBlock _ -> ()
        | NodeKind.Math _ -> ()
        | NodeKind.Drawing d ->
            // Phase 524 — geometry is static; the reactive slots are the
            // DrawStyle colour bindings + Label text, walked recursively
            // through Group nesting.
            let style (st: DrawStyle) =
                recordBindingOpt inUses readerId st.Fill
                recordBindingOpt inUses readerId st.Opacity
                recordBindingOpt inUses readerId st.Stroke
                recordBindingOpt inUses readerId st.StrokeWidth

            let rec shape (sh: Shape) =
                match sh with
                | Shape.Group(children, st) ->
                    children |> List.iter shape
                    style st
                | Shape.Rectangle(_, _, _, _, _, st) -> style st
                | Shape.Line(_, _, _, _, st) -> style st
                | Shape.Polyline(_, st) -> style st
                | Shape.Polygon(_, st) -> style st
                | Shape.Curve(_, st) -> style st
                | Shape.Circle(_, _, _, st) -> style st
                | Shape.Ellipse(_, _, _, _, st) -> style st
                | Shape.Label(_, _, label, st) ->
                    style st
                    recordText inUses readerId label

            recordTextOpt inUses readerId d.Description
            d.Shapes |> List.iter shape
            style d.Style
            recordTextOpt inUses readerId d.Title

            // Phase 3076 — `DrawingSpec.Manipulation` binds plain state-key
            // strings that the interactive renderer reads as gesture baselines
            // and writes via `Action.SetState` (mirroring DataGrid's
            // `sortStateKey` / `pageStateKey` / `windowStateKey`).
            match d.Manipulation with
            | Some m ->
                let visitAxis (axis: DrawingAxisBinding option) =
                    match axis with
                    | Some b when not (System.String.IsNullOrWhiteSpace b.StateKey) ->
                        noteStateRead inUses b.StateKey

                        if analysis then
                            addStateWrite readerId b.StateKey
                    | _ -> ()

                visitAxis m.X
                visitAxis m.Y
                visitAxis m.PanX
                visitAxis m.PanY
                visitAxis m.Zoom
            | None -> ()

            // Phase 3077 — `DrawingSpec.Handles` binds `xStateKey` / `yStateKey`
            // (read as coordinates and written via `Action.SetState`) and a
            // `TextSource` accessible `label`.
            let visitHandleKey (keyOpt: string option) =
                match keyOpt with
                | Some k when not (System.String.IsNullOrWhiteSpace k) ->
                    noteStateRead inUses k

                    if analysis then
                        addStateWrite readerId k
                | _ -> ()

            for h in d.Handles do
                recordText inUses readerId h.Label
                visitHandleKey h.XStateKey
                visitHandleKey h.YStateKey
        | NodeKind.Divider d -> recordTextOpt inUses readerId d.Label
        // ── Input ──
        | NodeKind.Button b ->
            recordBindingOpt inUses readerId b.Disabled
            recordText inUses readerId b.Label
            // OnClick and Menu items are wire-survivable Action slots (Phases 428 / 3341).
            b.OnClick |> Option.iter (recordCalls inUses readerId)
            recordTextOpt inUses readerId b.Tooltip

            for item in b.Menu do
                recordText inUses readerId item.Label
                recordCalls inUses readerId item.Action
        | NodeKind.Toggle t ->
            recordBindingOpt inUses readerId t.Disabled
            recordText inUses readerId t.Label
            noteOpaqueIf t.OnChange.IsSome
            noteWriteBackOf readerId t.Value
            recordBinding inUses readerId t.Value
        | NodeKind.FileUpload fu ->
            recordBindingOpt inUses readerId fu.Disabled
            recordText inUses readerId fu.Label
            noteOpaqueIf fu.OnSelect.IsSome
        | NodeKind.Select s ->
            recordBindingOpt inUses readerId s.Disabled
            recordText inUses readerId s.Label
            noteOpaqueIf (s.OnChange.IsSome || s.OnChangeMulti.IsSome)
            recordTextOpt inUses readerId s.Placeholder
            recordBinding inUses readerId s.Source
            record inUses readerId (optionLabelUses referencedOnly s.Source)
            s.Value |> Option.iter (noteWriteBackOf readerId)
            recordBindingOpt inUses readerId s.Value
            s.Values |> Option.iter (noteWriteBackOf readerId)
            recordBindingOpt inUses readerId s.Values
        | NodeKind.Form f ->
            recordBindingOpt inUses readerId f.Disabled

            for field in f.Fields do
                recordTextOpt inUses readerId field.Help
                recordBindingOpt inUses readerId field.Disabled
                recordFormFieldWrites readerId false (Some field.Id) field.Kind
                record inUses readerId (usesOfFormFieldKind referencedOnly (Some(BindingUse.State field.Id)) field.Kind)
                recordText inUses readerId field.Label

            // OnSubmit is a wire-survivable Action slot (Phase 428).
            recordCalls inUses readerId f.OnSubmit
            recordText inUses readerId f.SubmitLabel
        | NodeKind.Filters spec ->
            if analysis && inUses then
                for fs in spec.Items do
                    let fact = readerId, fs.Name
                    declaredFilters.Add fact
                    hold fact

            for fs in spec.Items do
                // No implicit key: an absent value slot on a chip
                // auto-binds to the FILTER store, not the State store.
                recordBindingOpt inUses readerId fs.Disabled
                recordFormFieldWrites readerId true None fs.Kind
                record inUses readerId (usesOfFormFieldKind referencedOnly (Some(BindingUse.Filter fs.Name)) fs.Kind)
                recordText inUses readerId fs.Label
        // ── Visualisation ──
        | NodeKind.DataGrid g ->
            // Phase 932 — `sortStateKey` / `pageStateKey` are plain STRINGS the
            // renderer READS (`readSortSlot` / `readPageDescriptor`), so they are
            // state reads with no `Binding` for the walk to see. `editStateKey` is
            // a write DESTINATION with no reader anywhere in the renderer, and
            // counting it would mask the very defect this rule looks for.
            g.SortStateKey |> Option.iter (noteStateRead inUses)
            g.PageStateKey |> Option.iter (noteStateRead inUses)
            // Phase 1892 — the window descriptor is the same shape of slot: a
            // string the renderer READS (`readWindowDescriptor`) and WRITES as
            // the viewport moves.
            g.WindowStateKey |> Option.iter (noteStateRead inUses)
            // Phase 3340 (D117) — treegrid disclosure state key: read for open
            // parent keys and written by client chevron / ArrowRight / ArrowLeft.
            g.ExpandedStateKey |> Option.iter (noteStateRead inUses)

            if analysis then
                // The write side of the same slots: a header click writes
                // the sort descriptor, the pager writes the page descriptor,
                // the treegrid toggle writes the expanded row keys, and
                // an edited cell commits to `editStateKey` — or, absent one, back
                // to a directly-State-bound `source` (Phase 663).
                g.SortStateKey |> Option.iter (addStateWrite readerId)
                g.PageStateKey |> Option.iter (addStateWrite readerId)
                g.WindowStateKey |> Option.iter (addStateWrite readerId)
                g.ExpandedStateKey |> Option.iter (addStateWrite readerId)
                g.EditStateKey |> Option.iter (fun k -> stateWriteKeys.Add k |> ignore)

                if g.Editable && g.EditStateKey.IsNone then
                    noteWriteBackOf readerId g.Source

                // A row-click handler is a closure over the row: an arbitrary
                // action per row, so an arbitrary write.
                noteOpaqueIf g.OnRowClick.IsSome

                // A closure-bearing cell produces an arbitrary `Action` per row,
                // so it may write any key. The value-only cell kinds cannot.
                for col in g.Columns do
                    match col.Kind with
                    | CellKindErased.Editable onEdit -> noteOpaqueIf onEdit.IsSome
                    | CellKindErased.Checkbox(_, onToggle) -> noteOpaqueIf onToggle.IsSome
                    | CellKindErased.Button(_, onClick, _, _, _, _) -> noteOpaqueIf onClick.IsSome
                    | CellKindErased.ButtonGroup _
                    | CellKindErased.Custom _ -> opaqueWriter <- true
                    | CellKindErased.Text
                    | CellKindErased.Numeric
                    | CellKindErased.Date
                    | CellKindErased.Link _
                    | CellKindErased.Pill _
                    | CellKindErased.TonedPill _
                    | CellKindErased.Progress _ -> ()

            // Phase 393 — a static read-only grid carries its cells as `TextSource`
            // in `StaticRows`; a data-bound grid carries a `Source` binding.
            // Phase 1615 — the grid's `rowKeyField` IS the row-identity
            // column: the column whose value identifies a row, which is
            // exactly what a live-Transform store's `identityColumn`
            // wants and what nothing in a rendered tree previously said.
            // Phase 1892 — the declared total is a scalar binding the
            // renderer resolves, so it is a read like any other.
            recordBindingOpt inUses readerId g.RowTotal
            record inUses readerId (tagSourceSite "source" g.RowKeyField g.Source (rowFeed g.Source))

            match g.StaticRows with
            | Some sr ->
                for c in sr.Citations do
                    c.Label |> Option.iter (recordText inUses readerId)

                for header in sr.Headers do
                    recordText inUses readerId header

                sr.RowAction
                |> Option.iter (fun actions ->
                    for ra in actions do
                        recordText inUses readerId ra.Label
                        recordCalls inUses readerId ra.Action)

                for row in sr.Rows do
                    for cell in row do
                        recordText inUses readerId cell
            | None -> ()
        // Phase 1615 — a chart and a map declare no row identity, so the
        // slot is named and the identity column is honestly absent.
        | NodeKind.Chart c ->
            record inUses readerId (tagSourceSite "source" None c.Source (rowFeed c.Source))
            recordTextOpt inUses readerId c.Title

            // Phase 3128 (D92, D93) — the window and the selection are read back to draw
            // them and written as the reader makes them, each one value at its key.
            // Phase 3129 (D94) — and so is the value each handle moves.
            for h in c.Handles do
                recordText inUses readerId h.Label

            for key in
                List.choose id [ c.ViewportStateKey; c.BrushStateKey ]
                @ (c.Handles |> List.map _.StateKey) do
                noteStateRead inUses key

                if analysis then
                    addStateWrite readerId key
        | NodeKind.Map m ->
            record inUses readerId (tagSourceSite "source" None m.Source (usesOfBindingIn referencedOnly m.Source))
            record inUses readerId (markerLabelUses referencedOnly m.Source)
        // ── Structural ──
        | NodeKind.ErrorBoundary spec ->
            if readers then
                absorbing.Add readerStack[readerStack.Count - 1]

            walk inUses spec.Child

            if readers then
                absorbing.RemoveAt(absorbing.Count - 1)

            walk inUses spec.Fallback
        // Phase 932 — the branch SELECTOR is a BINDING since Phase 768; the comment
        // that stood here still described the `StateKey: string` field that change
        // retired. Its state reads are collected (a button writing the key a Switch
        // selects on is the canonical HONEST affordance, so missing this surface
        // alone would false-warn on the most idiomatic shape in the language).
        //
        // Tidy-Up follow-on — 932 routed this to `recordStateOf`, i.e. into the
        // state projection but deliberately NOT into `Uses`, because widening `Uses`
        // is a behaviour change outside an additive Warning rule's remit. It now
        // goes through `record` into BOTH: 768 made `On` any `Binding`, so a
        // `Binding.Selection` selector is a Selection READ and a dangling one is
        // FUARAN070's own case. Measured before landing — the full suite stays
        // green, and reverting this line reddens exactly the Switch-selector probe
        // in `PreEmitValidateTests`. The case children + default are walked so
        // their own bindings are captured.
        | NodeKind.Switch spec ->
            // Document order: each case's `child`, then its `when`; the
            // `default`; the selector `on`.
            //
            // Fuaran-UI Phase 1535 — a PREDICATE case's `when` binding is a
            // read on exactly the same footing as the selector: it decides
            // which branch renders, so a state key only a `when` reads is
            // read.
            for c in spec.Cases do
                walk inUses c.Child
                recordBindingOpt inUses readerId c.When

            walk inUses spec.Default
            recordBinding inUses readerId spec.On

            // The selector, recorded EXPLICITLY for FUARAN103: a Switch's
            // accessibility slots are State-bindable too, so a reader-tagged
            // State use on this node does not identify the branch selector.
            //
            // Fuaran-UI Phase 1535 — and recorded ONLY when some case
            // actually consults it. A switch whose cases are all predicates
            // never reads `on` at all, so "nothing writes the key this
            // switch selects on" is not a defect there: it is a selector
            // that is simply unused, and FUARAN103 reasons from the absence
            // of a write to conclude one branch renders forever. That
            // conclusion is false when the branch is chosen by predicate.
            // The rule fires on a MIXED switch, which does still consult
            // `on`.
            let consultsSelector = spec.Cases |> List.exists (fun c -> c.Match.IsSome)

            match spec.On with
            | Binding.State(key, _) when consultsSelector ->
                let fact = readerId, key
                switchSelectors.Add fact
                hold fact
            | _ -> ()

            // Phase 1122's `autoAdvanceMs` IS a writer of the switch's own
            // index key, and Phase 1646 teaches the write projection so
            // (fuaran#1474, finding 2). A LIVE auto-advance ticks and writes
            // the next branch's key, exactly as a dot control's `SetState`
            // would — so a timer-only carousel, which is the whole point of
            // the feature, was reported by FUARAN103 as a switch nothing can
            // write, and could not cross the pre-emit gate at all. The
            // orchestration bank had to carry two dot controls purely to
            // ground the key.
            //
            // The condition is FUARAN128's, deliberately and not
            // coincidentally: that rule reports a declared interval that
            // CANNOT advance, and it can advance exactly when the selector is
            // a state key and there are at least two cases to advance
            // between. Any looser and this would ground a key the renderer
            // never writes — turning FUARAN103 off for a dead declaration
            // FUARAN128 is separately reporting, which is the one shape a
            // writer projection must not invent.
            match spec.AutoAdvanceMs, spec.On with
            | Some _, Binding.State(key, _) when List.length spec.Cases >= 2 ->
                if analysis then
                    addStateWrite readerId key
            | _ -> ()
        | NodeKind.FragmentDecl spec ->
            if outsideFragmentScope = 0 then
                fragmentDecls.Add(spec.Name, spec.Body)

            if readers then
                fragmentStack.Add spec.Name

            walk inUses spec.Body

            if readers then
                fragmentStack.RemoveAt(fragmentStack.Count - 1)
        // Custom props are JVal literals, not bindings; a FragmentRef carries
        // no body; a Mount guest owns its own scoped stores.
        | NodeKind.Custom _ ->
            // Phase 932 — a REGISTERED custom renderer is host code that may read
            // any state key, so the tree can no longer be shown to read nothing.
            // It may equally WRITE any key, which is the same argument on the
            // other channel.
            noteOpaqueReader (OpaqueReaderAt.Custom readerId)
            opaqueWriter <- true

            if readers then
                noteReader BindingUse.Computed
        | NodeKind.FragmentRef spec ->
            if readers then
                fragmentRefs.Add(n, spec.Name)

                for enclosing in fragmentStack do
                    match fragmentEdges.TryGetValue enclosing with
                    | true, edges -> edges.Add spec.Name
                    | _ -> fragmentEdges[enclosing] <- ResizeArray [ spec.Name ]

            spec.Args |> Option.iter walkSlotArgs
        | NodeKind.Mount spec ->
            // A guest's INTERIOR reads no host key (it renders under an isolated
            // `StateStore.forScope`), but a `SlotArg` handed to it is host-authored
            // and its render-time scope is not settled by the type. Counted as a
            // read: over-counting costs a missed finding, under-counting costs a
            // false accusation. The same holds on the write channel — a guest
            // is another tree entirely, and this walk never sees its body.
            opaqueWriter <- true
            spec.Inputs |> Option.iter walkSlotArgs

        // A `StateBehaviour` branch is a wire-encoded child node rendered in
        // place of the body — a real reader the walk never descended into.
        // Walked after the kind and before the tooltip (Phase 2381, document
        // order).
        match n.State with
        | Some sb ->
            match sb.OnEmpty with
            | Some branch -> walk inUses branch
            | None -> ()

            match sb.OnLoading with
            | Some branch -> walk inUses branch
            | None -> ()
        | None -> ()

        // Phase 1112 — the node-level tooltip trait. A `TextSource.Bound` hint
        // is a real binding read: the renderer resolves it against the same
        // sources every other bound text is resolved against, so leaving it out
        // of the walk would make a state key that ONLY a tooltip reads look
        // unread — and the unwired-producer diagnostics quantify over exactly
        // that.
        record inUses readerId (usesOfTextOpt referencedOnly n.Tooltip)

        // Fuaran-UI Phase 1535 — the node-level `visible` predicate, for the same
        // reason the tooltip is walked: the renderer resolves it against the same
        // sources, so a state key that ONLY a visibility predicate reads would
        // otherwise look unread. It is recorded as a READ and never as a write —
        // deciding whether a node appears writes nothing.
        record inUses readerId (usesOfBindingOpt referencedOnly n.Visible)

        match n.Visible with
        | Some(Binding.State(key, None)) ->
            let fact = readerId, key
            visibleStateSources.Add fact
            hold fact
        | _ -> ()

    and walkAll (inUses: bool) (children: Node<'Msg> list) =
        for child in children do
            walk inUses child

    and walkSlotArgs (args: Map<string, FragmentArg<'Msg>>) =
        for KeyValue(_, arg) in args do
            match arg with
            | FragmentArg.SlotArg tree -> walk analysis tree
            | _ -> ()

    walk true root

    // Phase 2530 — the entries: every rendered node that reads, then every
    // fragment reference whose body (through its own references) reads.
    let readerEntries =
        if not readers then
            []
        else
            let sealSinks (sinks: ReaderSink seq) : ReactiveKeys * bool =
                sinks
                |> Seq.fold
                    (fun (keys, opaque) (s: ReaderSink) ->
                        let own =
                            match s.Sink with
                            | Some sink -> sealKeys sink
                            | None -> emptyKeys

                        unionKeys keys own, opaque || s.Opaque)
                    (emptyKeys, false)

            let entryOf (node: Node<'Msg>) (sinks: ReaderSink seq) : ReaderEntry<'Msg> option =
                let keys, opaque = sealSinks sinks

                if opaque || not (isEmptyKeys keys) then
                    Some
                        { Node = node
                          Keys = keys
                          Opaque = opaque }
                else
                    None

            // The fragments a reference reaches: its own, and every one a body on
            // the way references. A cycle is visited once (FUARAN058 refuses it).
            let reachable (name: string) : ReaderSink list =
                let seen = System.Collections.Generic.HashSet<string>()
                let pending = System.Collections.Generic.Stack<string>()
                pending.Push name

                while pending.Count > 0 do
                    let next = pending.Pop()

                    if seen.Add next then
                        match fragmentEdges.TryGetValue next with
                        | true, edges ->
                            for e in edges do
                                pending.Push e
                        | _ -> ()

                [ for f in seen do
                      match fragmentSinks.TryGetValue f with
                      | true, sink -> sink
                      | _ -> () ]

            [ for node, sink in readerFrames do
                  match entryOf node [ sink ] with
                  | Some entry -> entry
                  | None -> ()
              for node, name in fragmentRefs do
                  match entryOf node (reachable name) with
                  | Some entry -> entry
                  | None -> () ]

    let allTransformSites = List.ofSeq transformSites

    // Phase 1615 — the per-state-key projection, derived HERE and only here so
    // it cannot disagree with the list it projects. `List.groupBy` preserves
    // walk order inside each group, which is the order every other list on
    // these facts is in.
    let liveTransformSitesByKey =
        allTransformSites
        |> List.choose (fun (d: TransformSiteDecl) -> d.Site.StateKey |> Option.map (fun k -> k, d))
        |> List.groupBy fst
        |> List.map (fun (k, ds) -> k, ds |> List.map snd)
        |> Map.ofList

    let treeFacts =
        { Bindings =
            { Uses = List.ofSeq uses
              DeclaredFilters = List.ofSeq declaredFilters
              Calls = List.ofSeq calls
              Closures = List.ofSeq closures
              Nodes = nodes |> Seq.fold (fun acc (KeyValue(k, v)) -> Map.add k v acc) Map.empty
              StateKeys =
                { Writes = List.ofSeq stateWrites
                  Reads = Set.ofSeq stateReads
                  OpaqueReader = opaqueReader
                  OpaqueReaders = List.ofSeq opaqueReaders
                  WriteKeys = Set.ofSeq stateWriteKeys
                  OpaqueWriter = opaqueWriter
                  SwitchSelectors = List.ofSeq switchSelectors
                  TransformInertSources = List.ofSeq transformInertSources
                  VisibleStateSources = List.ofSeq visibleStateSources
                  Seeds = List.ofSeq seeds
                  InlineTables = List.ofSeq inlineTables
                  LiveTransformSites = liveTransformSitesByKey }
              TransformSites = allTransformSites
              SelectionSeeds = List.ofSeq selectionSeeds }
          FilterWrites = List.ofSeq filterWrites }

    treeFacts,
    { StateSeeds = stateSeedMap (List.ofSeq seeds)
      SelectionSeeds = selectionSeedMap (List.ofSeq selectionSeeds)
      Fragments = List.ofSeq fragments
      Keys = sealKeys reactiveKeys },
    readerEntries

/// The whole walk (see `walkTree`).
let collectFacts<'Msg> (root: Node<'Msg>) : TreeFacts =
    let facts, _, _ = walkTree true false None root
    facts

/// `collect`, and beside it the node object that holds each fact the cross-tree
/// rules judge (see `FactHolders`), for a caller that must say WHICH occurrence
/// of a repeated id raised a finding.
let internal collectHeld<'Msg> (root: Node<'Msg>) : TreeBindingFacts * FactHolders =
    let holders = FactHolders(HashIdentity.Reference)
    let facts, _, _ = walkTree true false (Some holders) root
    facts.Bindings, holders

/// Fuaran-UI Phase 2069 — the render pass: one walk for a tree's seeds, fragments
/// and reactive keys, cheap enough to run per render of a tree rebuilt per
/// dispatch.
let renderFacts<'Msg> (root: Node<'Msg>) : RenderFacts<'Msg> =
    let _, facts, _ = walkTree false false None root
    facts

/// Fuaran-UI Phase 2530 — the render pass with the reader projection beside it,
/// from the same one walk: `renderFacts`, with every slot read for what it READS
/// (so `Keys` drops a key only an unreferenced Transform param names), and the
/// nodes a reactive render puts behind their own boundaries (see `ReaderEntry`).
let reactiveRenderFacts<'Msg> (root: Node<'Msg>) : RenderFacts<'Msg> * ReaderEntry<'Msg> list =
    let _, facts, readers = walkTree false true None root
    facts, readers

/// Fuaran-UI Phase 2530 — the key-to-reader map on one channel, by node id: for
/// each key `channel` names, the ids of the entries that read it. A node id that
/// appears twice in a tree is one reader here; the renderer keys its boundaries
/// by node identity, so the two stay two there.
let readerMap<'Msg>
    (channel: ReactiveKeys -> Set<string>)
    (entries: ReaderEntry<'Msg> list)
    : Map<string, Set<string>> =
    entries
    |> List.fold
        (fun acc (e: ReaderEntry<'Msg>) ->
            channel e.Keys
            |> Set.fold
                (fun acc key ->
                    let readers = Map.tryFind key acc |> Option.defaultValue Set.empty
                    Map.add key (Set.add e.Node.Id readers) acc)
                acc)
        Map.empty

/// The tree-wide binding facts for `node` (see `TreeBindingFacts`) — the
/// `Bindings` half of `collectFacts`, unchanged, and what every shipped rule
/// reads. A caller that also wants the write direction calls `collectFacts`, so
/// both halves come from one walk.
let collect<'Msg> (root: Node<'Msg>) : TreeBindingFacts = (collectFacts root).Bindings

/// Phase 1075 — the SEED MAP for a tree: the value each `$state.<key>` slot
/// carries before anything else has said anything.
///
/// The rules, all four from the charter's §4, are here and nowhere else so the
/// two reference renderers cannot drift on them:
///
///  - **The declaring reader is any `Binding.State` with a present
///    `defaultValue`.** There is no separate declaration site — that is the
///    whole economy of the rule.
///  - **First declaration in walk order wins.** Two declarations of one key are
///    a defect (FUARAN106, Error) but the renderer must still be deterministic
///    and must not depend on which host walked the tree; first-wins is the
///    charter's §3.4(1) alternative, taken BESIDE the refusal rather than
///    instead of it.
///  - **A host-reserved key (Phase 782) is never seeded.** A seed is a
///    tree-originated write, and the wire must not gain a way around a
///    deliberate floor.
///  - **The seed is the FLOOR, not an override.** The caller merges a
///    host-furnished value and any written value OVER this map — see the
///    renderers' `StateSeeds.apply`.
///
/// Phase 2474 — over facts a caller already collected, so a pass that wants both
/// seed maps walks the tree once; `stateSeeds root` is this over `collect root`.
let stateSeedsOf (facts: TreeBindingFacts) : Map<string, obj> = stateSeedMap facts.StateKeys.Seeds

/// The seed map for `root` (see `stateSeedsOf`).
let stateSeeds<'Msg> (root: Node<'Msg>) : Map<string, obj> = stateSeedsOf (collect root)

/// Phase 2474 — the designed selections a tree's facts declare: for each
/// (selected node, projected field), the value the FIRST declaring reader in
/// walk order names. A null default names nothing and is skipped. Which of
/// these is a selection, and of which row, is the renderers' question
/// (`StateSeeds.apply`): only a static table whose `rowKeyField` is the field
/// has its rows in the tree to answer it.
let selectionSeedsOf (facts: TreeBindingFacts) : Map<string * string, obj> = selectionSeedMap facts.SelectionSeeds

/// The designed selections `root` declares (see `selectionSeedsOf`).
let selectionSeeds<'Msg> (root: Node<'Msg>) : Map<string * string, obj> = selectionSeedsOf (collect root)

#warnon "44"
