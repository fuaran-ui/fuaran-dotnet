namespace Fuaran.UI

open Fuaran.Core

// F# 10 nullness (FS3261) is scoped where it fires — at the obj-erasure
// boundary in `Column.erase` (lines 121-150) and `Fuaran.grid` (lines 257-271).
// Both turn typed accessors into obj-typed closures via `box` / `unbox<'T>`;
// the smart-ctor layer IS the type-erasure boundary, so nullness annotations
// there are noise. Typed surfaces (Types.fs, Defaults.fs) keep nullness on.

// ============================================================================
//  Fuaran — smart constructors (§4c lines 504–542, idioms lines 585–626)
//
//  Module layout (matches the §4c author surface):
//   - Components are under `Fuaran.X`         (`Fuaran.dashboard`, `Fuaran.metric`, ...)
//   - Cross-cutting helpers are top-level    (`binding.query`,  `Action.dispatch`,
//                                             `format.currency`, `Column.text`,
//                                             `Node.onLoading`)
//
//  Per-Defect (1)+(2): typed entry points box typed accessors into the
//  tree-level obj-erased shapes. Authors never see `obj`.
// ============================================================================

open Fuaran.UI.Types

// ─── Extra-attribute keys: the one rule ────────────────────────────────────

/// Which `ExtraAttributes` keys may reach the DOM. One definition, read by the
/// smart constructor (`Node.withExtraAttribute`), the build-time FUARAN060
/// check and the renderers' sanitization floor.
///
/// Phase 2042: there were three copies. The smart constructor and the
/// build-time check tested the `data-` / `aria-` prefix alone, and only the
/// renderer floor also checked the key's characters. So a key such as
/// `data-x onmouseover=alert(1)` passed at build time, was stored by the smart
/// constructor, and was then dropped by the renderer.
[<RequireQualifiedAccess>]
module ExtraAttributeKey =

    /// Only `[A-Za-z0-9-]`, and at least one character. A name holding anything
    /// else could end the attribute name at the emission site and open a second
    /// one. That is attribute-NAME injection, which escaping the value cannot
    /// stop.
    let isSafeName (name: string) : bool =
        // `IsNullOrEmpty` rather than `isNull`: the nullness model types `name`
        // non-null, but a Fable consumer can still pass `null` through JS interop.
        if System.String.IsNullOrEmpty name then
            false
        else
            name
            |> Seq.forall (fun ch ->
                (ch >= 'a' && ch <= 'z')
                || (ch >= 'A' && ch <= 'Z')
                || (ch >= '0' && ch <= '9')
                || ch = '-')

    /// Why `key` is refused, as a noun phrase for a message, or `None` when it
    /// is admissible. Judged on the TRIMMED key, so a caller that emits the key
    /// must trim it too.
    let refusal (key: string) : string option =
        let outsideAllowlist = Some "outside the data-* / aria-* allowlist"

        // Null (from JS interop) or whitespace only: nothing left once trimmed.
        if System.String.IsNullOrWhiteSpace key then
            outsideAllowlist
        else
            let trimmed = key.Trim()

            if trimmed.StartsWith("on", System.StringComparison.OrdinalIgnoreCase) then
                // Any `on*` event-handler attribute, whatever its case.
                Some "event-handler attribute (on*) — would inject inline script if reached the DOM"
            elif trimmed.Equals("style", System.StringComparison.OrdinalIgnoreCase) then
                // A raw CSS sink: legacy `expression()`, `url(javascript:...)`,
                // and content spoofing.
                Some "raw CSS sink — vector for content-spoofing and legacy expression() injection"
            elif not (isSafeName trimmed) then
                Some
                    "an attribute name with characters outside [A-Za-z0-9-] — would open a second attribute at the emission site"
            elif
                trimmed.StartsWith("data-", System.StringComparison.Ordinal)
                || trimmed.StartsWith("aria-", System.StringComparison.Ordinal)
            then
                None
            else
                outsideAllowlist

    /// The allowlist predicate: a `data-*` or `aria-*` key that is a safe
    /// attribute name and not an `on*` handler or `style`.
    let isAllowed (key: string) : bool = (refusal key).IsNone

// ─── Per-Node postfix-pipe modifiers ───────────────────────────────────────

module Node =
    // Since the swap the Node envelope carries `State` / `Style` as OPTIONS —
    // `None` is the canonical empty-state / default-style shape (the encoder
    // omits both). The helpers below materialise the default locally and apply
    // the change. A style setter NORMALISES back to `None` when the result is
    // the default record, so the wire stays byte-identical with the pre-swap
    // always-present-record behaviour. A state setter always adds a
    // placeholder, so its result is never the empty record.

    let private stateOf (node: Node<'Msg>) : StateBehaviour<'Msg> =
        node.State |> Option.defaultValue Defaults.stateBehaviour<'Msg>

    let private styleOf (node: Node<'Msg>) : SemanticStyle =
        node.Style |> Option.defaultValue Defaults.style

    let private normaliseStyle (s: SemanticStyle) : SemanticStyle option =
        // Enum-only record — structural equality is safe here.
        if s = Defaults.style then Option.None else Some s

    /// The node's id as the ops/API-boundary `NodeId` wrapper. The generated
    /// envelope carries `Id` as a bare `string`; wrap at the boundary where a
    /// `NodeId` value is needed (NodeMap keys, TreeOp args, stores).
    let nodeId (node: Node<'Msg>) : NodeId = NodeId node.Id

    let onLoading (placeholder: Node<'Msg>) (node: Node<'Msg>) : Node<'Msg> =
        { node with
            State =
                Some
                    { stateOf node with
                        OnLoading = Some placeholder } }

    let onEmpty (placeholder: Node<'Msg>) (node: Node<'Msg>) : Node<'Msg> =
        { node with
            State =
                Some
                    { stateOf node with
                        OnEmpty = Some placeholder } }

    let onError (render: ErrorPayload -> Node<'Msg>) (node: Node<'Msg>) : Node<'Msg> =
        { node with
            State =
                Some
                    { stateOf node with
                        OnError = Some render } }

    let withTone (tone: ToneVariant) (node: Node<'Msg>) : Node<'Msg> =
        { node with
            Style = normaliseStyle { styleOf node with Tone = tone } }

    let withWeight (weight: StyleWeight) (node: Node<'Msg>) : Node<'Msg> =
        { node with
            Style = normaliseStyle { styleOf node with Weight = weight } }

    let withEmphasis (emphasis: Emphasis) (node: Node<'Msg>) : Node<'Msg> =
        { node with
            Style =
                normaliseStyle
                    { styleOf node with
                        Emphasis = emphasis } }

    /// Tag the node with a semantic content role (Phase 147) — emits a
    /// `fuaran-role-{role}` class the host CSS owns. `StyleRole.None` clears
    /// the role (back to the byte-identical default). On a `Heading`,
    /// `StyleRole.Eyebrow` / `Caption` / `Lede` apply those heading treatments
    /// without changing the heading element.
    let withRole (role: StyleRole) (node: Node<'Msg>) : Node<'Msg> =
        { node with
            Style = normaliseStyle { styleOf node with Role = role } }

    /// Tag the node's font voice (Phase 147) — the display-vs-structural
    /// split. Emits a `fuaran-voice-{voice}` class; `FontVoice.Default`
    /// clears it.
    let withVoice (voice: FontVoice) (node: Node<'Msg>) : Node<'Msg> =
        { node with
            Style = normaliseStyle { styleOf node with Voice = voice } }

    /// Set the node's visual appearance treatment (`Appearance`). Non-`Auto`
    /// values emit a `fuaran-appearance-{appearance}` class; `Appearance.Auto`
    /// clears it back to the default.
    let withAppearance (appearance: Appearance) (node: Node<'Msg>) : Node<'Msg> =
        { node with
            Style =
                normaliseStyle
                    { styleOf node with
                        Appearance = appearance } }

    /// Set the node's hierarchical surface role (`SurfaceRole`). Non-`Auto`
    /// values emit a `fuaran-surface-{surface}` class; `SurfaceRole.Auto`
    /// clears it back to the default.
    let withSurface (surface: SurfaceRole) (node: Node<'Msg>) : Node<'Msg> =
        { node with
            Style = normaliseStyle { styleOf node with Surface = surface } }

    /// Declare the base direction of the value this node carries (Phase 1472)
    /// — `Ltr` or `Rtl` says the value reads that way WHATEVER surrounds it, and
    /// the renderer emits `dir` plus the isolating `fuaran-dir-{direction}`
    /// class so the surrounding bidirectional context cannot reorder it.
    /// `TextDirection.Auto` clears the declaration (back to the byte-identical
    /// default, where the direction is inferred from the value's own text).
    ///
    /// Reach for it when the value is an OPAQUE IDENTIFIER inside prose of the
    /// other direction — an account number, a reference code, a product SKU,
    /// a URL. Not for the page: nothing here names a document direction, a
    /// locale, or a layout side.
    let withDirection (direction: TextDirection) (node: Node<'Msg>) : Node<'Msg> =
        { node with
            Style =
                normaliseStyle
                    { styleOf node with
                        Direction = direction } }

    /// The node without the kept members under its envelope member `wireName`
    /// (WIRE_FORMAT §15.8): a builder that REPLACES a member's value takes the
    /// entries under the old value with it, and an authored value brings none,
    /// as the apply engine's write does. A node-valued member needs none of
    /// this: a child node holds its own.
    let private dropKeptUnder (wireName: string) (node: Node<'Msg>) : Node<'Msg> =
        if HostPrelude.KeptMembers.isEmpty node.KeptMembers then
            node
        else
            { node with
                KeptMembers = HostPrelude.KeptMembers.replaceUnder [ PathSegment.Key wireName ] [] node.KeptMembers }

    /// Replace the Node's `Accessibility` trait with the supplied
    /// value. Use `Some Defaults.Accessibility.empty` to start from an empty
    /// trait and override individual fields with record-with syntax. On a
    /// decoded node, the kept members under the old trait go with it.
    let withAccessibility (a11y: Accessibility option) (node: Node<'Msg>) : Node<'Msg> =
        { dropKeptUnder "accessibility" node with
            Accessibility = a11y }

    /// Attach the node-level tooltip trait (Phase 1112) — a supplementary hint
    /// ABOUT this node, revealed by the renderer's own hover / focus /
    /// long-press affordance and announced through `aria-describedby`.
    ///
    /// A hint DESCRIBES; it does not NAME. On a control whose own text is empty
    /// — an icon-only button is the case this was built for — set
    /// `withAccessibility` as well, or the element reaches a screen reader with
    /// a description and no name at all (FUARAN109 says so at validate time).
    ///
    /// An empty literal is a declared hint that hints nothing, and the renderers
    /// emit no hint element for one; FUARAN118 reports it rather than leaving
    /// the author with markup that silently did not appear.
    ///
    /// On a decoded node, the kept members under the old tooltip go with it.
    let withTooltip (text: TextSource) (node: Node<'Msg>) : Node<'Msg> =
        { dropKeptUnder "tooltip" node with
            Tooltip = Some text }

    /// Opt into one of the 8 canonical motion tokens for this
    /// node. `Motion.None` is allowed (emits the `fuaran-motion-none` no-op
    /// hook) so consumers can author CSS overrides keyed on it.
    let withMotion (motion: Motion) (node: Node<'Msg>) : Node<'Msg> = { node with Motion = Some motion }

    /// Consumer-side hatch for `data-*` / `aria-*`
    /// attributes (test hooks, analytics tags). Keys are validated by
    /// `ExtraAttributeKey.isAllowed`, the `data-*` / `aria-*` rule the
    /// renderer floor applies too. A non-conforming key (a null one from JS
    /// interop included) is dropped and a warning is written to stderr
    /// (consistent with the `DiagnosticRuntime` shape). Use record-with syntax to bypass the
    /// validator when populating from a wire payload you've already
    /// validated upstream.
    ///
    /// Intentionally separate from `Accessibility.Label` — that field is
    /// AI-authorable; this one is consumer-only (the §4d JSON wire shape
    /// omits `ExtraAttributes` on emit, so the AI never sees it).
    let withExtraAttribute (key: string) (value: string) (node: Node<'Msg>) : Node<'Msg> =
        // The one key rule (`ExtraAttributeKey`), the same one the renderer
        // floor applies, so a key stored here is a key that reaches the DOM.
        match ExtraAttributeKey.refusal key with
        | Some reason ->
            eprintfn "[Fuaran] Node.withExtraAttribute: rejected key '%s' — %s." key reason

            node
        | None ->
            let trimmedKey = key.Trim()

            let current =
                match node.ExtraAttributes with
                | Some m -> m
                | None -> Map.empty

            { node with
                Fallback = None
                ExtraAttributes = Some(Map.add trimmedKey value current) }

    /// The reserved `ExtraAttributes` key that marks a node as a hydration
    /// **island** (Phase 163). Render-time-only: `ExtraAttributes` is omitted
    /// from the §4d wire shape, so islands do not ride the wire (no
    /// forward-coupling). The server lifts this marker onto the island's
    /// boundary `<div data-fuaran-island="…">` wrapper (the hydration
    /// container); the client mounts `hydrateRoot` per island only.
    [<Literal>]
    let IslandAttributeKey = "data-fuaran-island"

    /// Mark a subtree as a hydration **island** (Phase 163). The server emits
    /// the page statically with a per-island boundary marker + a per-island
    /// hydrate payload; the client hydrates exactly the island subtrees,
    /// leaving everything outside an island as inert static HTML. A page with
    /// zero islands ships zero hydration script. Render-time-only (rides on
    /// the wire-omitted `ExtraAttributes`, so no wire-format change).
    let asIsland (islandId: string) (node: Node<'Msg>) : Node<'Msg> =
        withExtraAttribute IslandAttributeKey islandId node

    /// The island id a node carries (via `asIsland`), or `None`.
    let islandId (node: Node<'Msg>) : string option =
        node.ExtraAttributes |> Option.bind (Map.tryFind IslandAttributeKey)

    /// The node with its island marker removed — the inert inner content the
    /// island boundary wraps (server) and the client re-renders into the
    /// boundary (so the hydrated container's children are byte-identical to
    /// the server-rendered inner HTML — mismatch-free).
    let stripIsland (node: Node<'Msg>) : Node<'Msg> =
        match node.ExtraAttributes with
        | Some m when Map.containsKey IslandAttributeKey m ->
            let trimmed = Map.remove IslandAttributeKey m

            { node with
                Fallback = None
                ExtraAttributes = (if Map.isEmpty trimmed then None else Some trimmed) }
        | _ -> node

    /// Relabel a whole `Node<'a>` tree to `Node<'b>` (Phase 268): rewrites every
    /// `Action<'a>` slot across every `NodeKind` / spec by applying `f` to each
    /// dispatched message (and composing `f` through every action-returning
    /// closure), recursing through the whole tree. Pure + FSharp.Core-only; the
    /// exhaustive combinator lives in `NodeMap`. This is the erasure the typed
    /// `embed` convenience lowers through — `Node.mapMsg box` turns a typed
    /// child `Node<'sub>` into the `Node<obj>` a `Mount` guest requires. Prefer
    /// a structural map to an unsafe `box |> unbox<Node<obj>>` cast (which throws
    /// under .NET's reified generics).
    let mapMsg (f: 'a -> 'b) (node: Node<'a>) : Node<'b> = NodeMap.mapMsg f node

// ─── Typed binding entry points (§4c idioms lines 591–602) ────────────────

[<RequireQualifiedAccess>]
module binding =
    // Stage 1 of the 692-694 swap: these builders construct the GENERATED
    // `Binding<'T>` (Types.fs aliases it). Signatures are unchanged — the
    // shape deltas (option payloads, bare-string nodeId, record params) are
    // absorbed here, which is what keeps author code stable.

    let none<'T> : Binding<'T> = Binding.Static None

    let ``static`` (value: 'T) : Binding<'T> = Binding.Static(Some value)

    /// Per Defect (2) resolution: typed accessor `'result -> 'T` is boxed
    /// to `obj -> 'T` at the tree level. The author writes
    /// `binding.query "totalRevenue" _.amount` — `'result` is inferred from
    /// the schema-registered query result type at the typed-API surface.
    let query (name: string) (accessor: 'result -> 'T) : Binding<'T> =
        Binding.Query(name, (fun (o: obj) -> accessor (unbox<'result> o)), None)

    /// A host-computed query that declares its filter dependency edge (Phase 421). `dependsOn` names
    /// the filters that scope this consumer — the tree owns the edge (AI-authorable, validator-visible,
    /// op-stream-replayable), the accessor closure still owns the predicate. A filter-store change
    /// re-resolves the query. An empty list is "no edge" and stays off the wire (`None`).
    let queryDependsOn (name: string) (dependsOn: string list) (accessor: 'result -> 'T) : Binding<'T> =
        Binding.Query(
            name,
            (fun (o: obj) -> accessor (unbox<'result> o)),
            (if List.isEmpty dependsOn then None else Some dependsOn)
        )

    let filter (name: string) : Binding<'T> = Binding.Filter(name, None)

    /// The host-furnished current instant, as an ISO-8601 UTC string
    /// (`2026-08-02T06:59:24Z`) — Phase 765.
    ///
    /// The tree names "now"; it never *reads* a clock. The host resolves the
    /// instant once per render pass into `BindingSources.Now`, which is what
    /// keeps a tree a pure value and lets a replayed op-stream reproduce its
    /// original render rather than drifting to replay-time "now". A host that
    /// furnishes nothing leaves the slot `NotResolved`, so the node shows its
    /// placeholder instead of a plausible wrong date.
    ///
    /// The ISO-8601 form composes with `Fuaran.Core`'s `dateDiffDays`, which
    /// reads the leading `YYYY-MM-DD` — so "days overdue" is
    /// `dateDiffDays(col "due", now)` with no Core change.
    let now: Binding<string> = Binding.Now((fun (o: obj) -> unbox<string> o), None)

    /// `now` truncated to a declared grain (Phase 1533). The host truncates its
    /// furnished instant BEFORE the accessor sees it, so `nowAt TimeGrain.Day`
    /// is the `YYYY-MM-DD` that `Fuaran.Core`'s `dateDiffDays` accepts, and two
    /// hosts rendering the document within the same day agree.
    ///
    /// `TimeGrain.Second` is the default and encodes as the bare
    /// `{"$type":"Now"}` — `now` above and `nowAt TimeGrain.Second` are the same
    /// bytes.
    let nowAt (grain: TimeGrain) : Binding<string> =
        Binding.Now((fun (o: obj) -> unbox<string> o), (if grain = TimeGrain.Second then None else Some grain))

    /// `now` at an arbitrary slot type, for a `Transform` param or a
    /// `JVal`-typed position where the host value is projected by the caller.
    let nowAs (accessor: string -> 'T) : Binding<'T> =
        Binding.Now((fun (o: obj) -> accessor (unbox<string> o)), None)

    /// `nowAs` at a declared grain — the projection of [[nowAt]] onto an
    /// arbitrary slot type. The truncation happens host-side, so the accessor
    /// receives the ALREADY-truncated string.
    let nowAsAt (grain: TimeGrain) (accessor: string -> 'T) : Binding<'T> =
        Binding.Now(
            (fun (o: obj) -> accessor (unbox<string> o)),
            (if grain = TimeGrain.Second then None else Some grain)
        )

    let selection (nodeId: string) (accessor: 'row -> 'T) : Binding<'T> =
        Binding.Selection(nodeId, (fun (o: obj) -> accessor (unbox<'row> o)), None, None)

    /// A selection read with a default (Phase 629): yields `defaultValue`
    /// until the user first selects a row on `nodeId`.
    let selectionWithDefault (nodeId: string) (accessor: 'row -> 'T) (defaultValue: 'T) : Binding<'T> =
        Binding.Selection(nodeId, (fun (o: obj) -> accessor (unbox<'row> o)), Some defaultValue, None)

    /// A declarative row-field selection read (Phase 632): projects `field`
    /// off the clicked row — the wire-expressible twin of a typed accessor.
    /// `defaultValue` (the projected scalar, not a row) yields until the user
    /// first selects a row on `nodeId`.
    ///
    /// `inline` (Phase 2174): `Binding.projectSelectionField` reads `typeof<'T>`
    /// under Fable to coerce the cell, and Fable erases a non-inline function's
    /// generic parameter, so from a non-inline `selectionField` the target was
    /// `null`, the coercion never fired, and `fable --watch` reported "Cannot get
    /// type info of generic parameter T" here. Inlined, the caller's slot type
    /// reaches the projection.
    let inline selectionField (nodeId: string) (field: string) (defaultValue: 'T option) : Binding<'T> =
        Binding.Selection(nodeId, Binding.projectSelectionField<'T> field, defaultValue, Some field)

    let state (key: string) (defaultValue: 'T) : Binding<'T> = Binding.State(key, Some defaultValue)

    /// A state read whose slot carries NO default — resolves to nothing until
    /// the key is first written (the wire's `{"$type":"State","key":…}` form).
    let stateNoDefault (key: string) : Binding<'T> = Binding.State(key, None)

    let computed (f: BindingContext -> 'T) : Binding<'T> =
        Binding.Computed(fun (o: obj) -> f (unbox<BindingContext> o))

    /// Locale-aware formatted value (Phase 102). Wraps a numeric `source`
    /// binding and projects it to a localised display *string* via the
    /// renderer's `Intl` (Fable) / `System.Globalization` (.NET) formatter.
    /// `fmt` is the bounded semantic intent ([[Format]]); `locale` selects the
    /// BCP-47 locale ([[LocaleSource]]; `locale.ambient` defers to the host's
    /// 12.I locale source). Returns a `Binding<string>` — drop it into any
    /// `Binding<string>` slot (`TextSource.Bound`, `Accessibility.Label`, …).
    /// Build `fmt` with the `localeFormat` module; build `locale` with the
    /// `locale` module.
    let format (source: Binding<float>) (fmt: Format) (locale: LocaleSource) : Binding<string> =
        Binding.Format(source, fmt, locale)

    /// A declarative dataframe transform over a columnar source (Phase 282 / Wave 42 — the Compute
    /// layer). `source` is a `Fuaran.Core.DataSource` (embedded columns or a host-resolved `ref`);
    /// `pipeline` the full v1 verb set (`Fuaran.Compute.DataFrame.Transform list`). Produces the
    /// transformed rows as a `Binding<obj seq>` for a data-bearing node (`DataGrid` / `Chart` /
    /// `Table` / `Metric`); the `Fuaran.UI.Ops` evaluator runs it via the `Fuaran.Compute.DataFrame`
    /// reference evaluator. Authored idiomatically with the `Fuaran.Compute.DataFrame` algebra ctors.
    let transform (source: Fuaran.Core.DataSource) (pipeline: Fuaran.Compute.Transform list) : Binding<obj seq> =
        Binding.Transform(TransformSource.Data source, pipeline, None)

    /// A LIVE declarative dataframe transform (Phase 818 — the reactive-derivation first cut).
    /// `source` is a binding (typically `binding.state` carrying initial rows in its default; a
    /// `binding.selection` / `binding.query` also works) the runtime re-evaluates the pipeline
    /// against with subscription semantics — a `SetState` on the key re-derives every reader.
    /// The initial snapshot (what SSR / diagnostic evaluation reads) derives from the binding's
    /// carried default data via the Phase-815 normalisation (row-major rows transpose to
    /// columnar); a source with no carried table data starts from the empty table.
    let transformLive (source: Binding<JVal>) (pipeline: Fuaran.Compute.Transform list) : Binding<obj seq> =
        let initial =
            match source with
            | Binding.State(_, Some data)
            | Binding.Selection(_, _, Some data, _) ->
                match HostPrelude.TransformLive.initialSource data with
                | Ok ds -> ds
                | Error _ -> HostPrelude.TransformLive.emptySource
            | _ -> HostPrelude.TransformLive.emptySource

        Binding.Transform(TransformSource.Live(source, initial), pipeline, None)

    /// One parameter of a `Transform` or an `Expr`: the name its steps read, and where the
    /// value comes from.
    let param (name: string) (from: Binding<JVal>) : TransformParam =
        { From = from
          Name = name
          Field = None }

    /// A parameter that takes one member of its source's value (Phase 3255, D93), so a
    /// `DateTimeRange` control or a chart's selection, one pair under one key, filters by
    /// either end: `paramField "since" "from" (binding.state "days")`. Unset while the
    /// source is, or while the pair lacks that end, and its filter step is then skipped.
    let paramField (name: string) (field: string) (from: Binding<JVal>) : TransformParam =
        { From = from
          Name = name
          Field = Some field }

    /// `transformWith` over parameters built with `param` and `paramField`.
    let transformWithParams
        (source: Fuaran.Core.DataSource)
        (pipeline: Fuaran.Compute.Transform list)
        (parameters: TransformParam list)
        : Binding<obj seq> =
        Binding.Transform(
            TransformSource.Data source,
            pipeline,
            (if List.isEmpty parameters then None else Some parameters)
        )

    /// A parameterised declarative dataframe transform (Phase 424). `parameters` binds each
    /// `ColExpr.Param` name the pipeline references to a scalar `Binding<JVal>` source (author a
    /// `binding.filter`/`binding.state`/`binding.static`), so a `filter` step comparing a `col`
    /// against a `param` scopes the rows by a live filter/state value with zero host code. The
    /// filter→consumer edge is derived from `Transform.paramsOf` — never separately declared.
    /// (`Binding<JVal>` since the swap — the typed verbatim carrier for the obj-erased position, D3.)
    /// A parameter that takes one member of its source's value is `paramField`'s, given to
    /// `transformWithParams`.
    let transformWith
        (source: Fuaran.Core.DataSource)
        (pipeline: Fuaran.Compute.Transform list)
        (parameters: (string * Binding<JVal>) list)
        : Binding<obj seq> =
        parameters
        |> List.map (fun (name, fromB) -> param name fromB)
        |> transformWithParams source pipeline

    /// Invoke a host-registered compute capability for a value (Phase 283 — the Compute layer's
    /// hard-stuff seam). `capabilityId` references a `Fuaran.Core.Capability` in the host registry;
    /// `args` are scalar `(addr, value)` pairs validated against its `Signature` before dispatch.
    /// Resolves to a `Deferred<'T>` rendered through the node's `StateBehaviour` (`Pending` →
    /// `onLoading`, `Error` → `onError`). The body is host-provided, never on the wire.
    let invoke (capabilityId: string) (args: (string * string) list) : Binding<'T> =
        Binding.Invoke(capabilityId, args |> List.map (fun (addr, v) -> ({ Addr = addr; Value = v }: InvokeArg)))

    /// Component-scoped local buffer for controlled text/number
    /// inputs. `initialFrom` re-sync source (typically another binding like
    /// `binding.state` or `binding.query`); `flushOn` commit boundary
    /// (`OnBlur` is the Salary-style canonical shape); `onCommit` typed
    /// dispatch fired when the buffer flushes; `format` / `parse` the
    /// display-format hook + reverse-format pair (a `None` Format means
    /// the renderer uses `string<'T>` as the default; `Parse` is mandatory).
    ///
    /// `'T` is whatever the surrounding `FormFieldKind.Text` /
    /// `FormFieldKind.Number` binds (string / float / decimal at the typed
    /// surface — float at the wire); validator FUARAN044 rejects use
    /// against any other field shape.
    #nowarn "3261"

    let local
        (initialFrom: Binding<'T>)
        (flushOn: LocalFlushTrigger)
        (onCommit: 'T -> Action<'Msg>)
        (format: ('T -> string) option)
        (parse: string -> Result<'T, string>)
        : Binding<'T> =
        // Positional since the swap (flushOn, format, initialFrom, onCommit, parse).
        // `format` is a required slot on the generated case — a `None` here bakes
        // the renderer's old default (`string<'T>`) into the closure itself.
        // The Action<'Msg> obj-erasure is unchanged (the Defect (2) resolution):
        // the renderer recovers it by unboxing at dispatch time.
        Binding.Local(
            flushOn,
            (match format with
             | Some f -> f
             | None -> fun (v: 'T) -> HostPrelude.LocalCodec.identityFormat (box v)),
            initialFrom,
            Some(fun (t: 'T) -> box (onCommit t)),
            parse,
            None,
            None
        )

    /// The DECLARATIVE local buffer (Fuaran-UI Phase 1538) — the same case, said
    /// on the wire instead of in closures. `codec` renders the buffered value and
    /// parses the reader's text back; `commitTo` is the State key the flush writes.
    ///
    /// It is a second entry point rather than two more parameters on `local`
    /// because the two shapes are alternatives, not options: `local` takes an
    /// `onCommit` DISPATCH and host closures, and a host that has those does not
    /// need the wire to carry a codec — whereas a document that says everything
    /// declaratively has no closure to hand over. Passing `None` for a codec you
    /// are overriding anyway is a parameter that only ever means "not this one".
    ///
    /// Both slots are optional here for one honest reason: a `Local` may declare
    /// only a commit target (an ordinary text buffer that writes a state key), or
    /// only a codec (a numeric buffer whose commit a handler still owns). Declaring
    /// NEITHER is what FUARAN069 calls inert, and this builder does not stop you
    /// spelling it — the validator does, where the whole tree is in view.
    ///
    /// `parse` is still an argument, and it is not a contradiction: the closures
    /// never cross the wire, so this one serves the IN-PROCESS host only. A
    /// decoding host rebuilds `format` and `parse` from `codec` — or from the
    /// identity when no codec is declared — which is why an author who intends
    /// the document to travel should keep the two agreeing.
    let localDeclared
        (initialFrom: Binding<'T>)
        (flushOn: LocalFlushTrigger)
        (parse: string -> Result<'T, string>)
        (codec: Format option)
        (commitTo: string option)
        : Binding<'T> =
        Binding.Local(
            flushOn,
            (fun (v: 'T) -> HostPrelude.LocalCodec.identityFormat (box v)),
            initialFrom,
            // No host closure: the commit destination is `commitTo`, and a
            // sentinel-shaped `onCommit` beside it is exactly the pair the
            // decoder refuses.
            None,
            parse,
            codec,
            commitTo
        )

    #warnon "3261"

// ─── Typed action entry points (§4c lines 528, 530) ───────────────────────

[<RequireQualifiedAccess>]
module Action =
    /// The bounded NO-OP: an action that raises nothing (Phase 1646).
    ///
    /// `ButtonSpec.OnClick` and `FormSpec.OnSubmit` are REQUIRED, not optional,
    /// and that is deliberate — a control whose gesture is unstated is a control
    /// nobody can reason about. But a genuinely inert control does exist: one
    /// whose behaviour comes from a host enhancement over the rendered element
    /// rather than from the document, where the honest declaration is "this
    /// raises nothing". Until now the only spelling was `Action.Chain []`, which
    /// says the same thing while reading as an oversight.
    ///
    /// **This is a NAME, not a new case, and it is a name rather than a case on
    /// purpose.** An empty chain already IS the no-op on every host and in the
    /// corpus, so a wire case beside it would be the near-synonym pair the
    /// [vocabulary charter](../../docs/VOCABULARY.md) exists to forbid, and it
    /// would cost a codec arm on every conformant host to express what the
    /// format already expresses. Nothing on the wire moves: this encodes to the
    /// bytes `Action.Chain []` has always encoded to.
    let none<'Msg> : Action<'Msg> = Action.Chain []

    /// Dispatch a typed host message. **IN-PROCESS ONLY** — read this before
    /// putting one on a tree you intend to serialise.
    ///
    /// `'Msg` is a host closure. The canonical decoder replaces it with the
    /// `"<closure>"` sentinel — documented wire behaviour, not a defect — so a
    /// browser fed canonical wire JSON observes THAT an interaction happened and
    /// can never receive the message. The affordance still renders and still
    /// fires; it just does nothing. **Full Fable is the one tier where this
    /// survives, because there the tree is never serialised.**
    ///
    /// To reach a host across the wire, use the wire-representable actions:
    /// `Action.notify` (channel + JSON payload) or `Action.callIntoState` /
    /// `Action.callIntoQuery` (`Call` with an `into:` target — `onResult` is a
    /// closure and does not survive either). Typed dispatch is then obtained
    /// host-side by binding a handler table to the artifact's declared action
    /// holes, which is uniform across hosts and needs no per-language
    /// mechanism.
    ///
    /// Two shipped surfaces make the constraint checkable rather than
    /// remembered: `CanonicalJson.encodeNodeForTransport` REFUSES a tree
    /// carrying one, and `PreEmitValidate.validateForTransport` reports it as
    /// **FUARAN112**. Neither fires on the plain in-process paths, because
    /// there is nothing wrong with them.
    ///
    /// Phase 1152 — the generated `Action.Dispatch` case now carries the IDL's
    /// `inProcessOnly` annotation, so a caller who reaches for the CASE gets
    /// `FS0044` naming the same constraint. This helper is deliberately NOT
    /// marked: marking it is the phase's option 2, an estate-wide acceptance of
    /// warning-as-error at every correct in-process site, and it needs an
    /// operator's call rather than a session's. What a caller of `dispatch` gets
    /// instead is this doc comment, which the compiler shows on hover and which
    /// says more than a one-line attribute can.
    // The scope below is this one binding. It exists because the helper's whole
    // job is to construct the marked case; suppressing here does not suppress
    // anything at the call sites, which read the paragraph above.
    #nowarn "44"

    let dispatch (msg: 'Msg) : Action<'Msg> = Action.Dispatch msg

    #warnon "44"

    /// Per Defect (2) resolution: typed `'a -> 'Msg` is boxed to
    /// `obj -> 'Msg` at the tree level. The builder keeps the `ApiEndpoint`
    /// wrapper at the author surface; the generated case carries the bare
    /// endpoint string (stage 2 of the swap).
    let call (ApiEndpoint endpoint) (onResult: 'a -> 'Msg) : Action<'Msg> =
        Action.Call(endpoint, Some(fun (o: obj) -> onResult (unbox<'a> o)), None)

    /// Declarative fetch (Phase 428): call the endpoint and write the response
    /// to the reactive `$state.<key>` slot — every `Binding.State key` reader
    /// re-renders on completion. The closure-free shape an AI author emits.
    let callIntoState (ApiEndpoint endpoint) (key: string) : Action<'Msg> =
        Action.Call(endpoint, None, Some(CallResultTarget.State key))

    /// Declarative fetch (Phase 428): call the endpoint and write the response
    /// to the `queryResults` slot `<name>` — every `Binding.Query name` reader
    /// re-renders on completion (data-preserving on the decoded path per the
    /// Phase 421 identity accessor).
    let callIntoQuery (ApiEndpoint endpoint) (name: string) : Action<'Msg> =
        Action.Call(endpoint, None, Some(CallResultTarget.Query name))

    let notify (channel: string) (payload: JVal) : Action<'Msg> = Action.Notify(channel, payload)

    /// Navigate to a literal `route` in the current browsing context.
    ///
    /// Phase 1536 — `Action.Navigate` now carries a `TextSource` and a target,
    /// and this helper stays the SHORTEST spelling of the commonest intent: a
    /// route the author typed, opened here. `navigateTo` takes the general
    /// form. Neither the wire nor this signature moved — a literal route is
    /// still the bare JSON string.
    let navigate (route: string) : Action<'Msg> =
        Action.Navigate(TextSource.Literal route, NavigateTarget.Self)

    /// Phase 1536 — the general form: a route from any `TextSource` (a literal,
    /// a `Bound` value resolved at dispatch time, an `I18n` lookup) into the
    /// browsing context `target` names.
    ///
    /// `NavigateTarget.Blank` opens a fresh context with `noopener,noreferrer`;
    /// a bound route is resolved and only THEN egress-checked and gated, so the
    /// policy judges the destination rather than the template.
    let navigateTo (route: TextSource) (target: NavigateTarget) : Action<'Msg> = Action.Navigate(route, target)

    let setState (key: string) (value: JVal) : Action<'Msg> = Action.SetState(key, Some value, None)

    /// Phase 818 — write a DERIVED value to the State channel: `source` is a
    /// Binding evaluated at dispatch time inside the existing gate (value XOR
    /// valueFrom on the wire). Closes "set state from what the user
    /// clicked/typed" without closures — e.g.
    /// `action.setStateFrom "chosen-id" (binding.selectionField "grid" "id")`.
    let setStateFrom (key: string) (source: Binding<JVal>) : Action<'Msg> = Action.SetState(key, None, Some source)

    let aiTool (toolName: string) (args: JVal) : Action<'Msg> = Action.AiTool(toolName, args)

    let chain (actions: Action<'Msg> list) : Action<'Msg> = Action.Chain actions

    /// Read a previously-selected file's body (Phase 136). `file` is the
    /// opaque `FileRef` handed to the author on a `FileSelection`; `encoding`
    /// picks the byte→string projection; `onRead` maps the read body into a
    /// follow-on message. The renderer routes through
    /// `IFuaranRuntime.ReadFileBody` and dispatches `onRead body` when the
    /// read completes — no consumer-side `FileReader` interop.
    let readFileBody (file: FileRef) (encoding: FileReadEncoding) (onRead: string -> 'Msg) : Action<'Msg> =
        // The author-surface FileRef record splits at the generated seam:
        // the wire id + the host-only handle ride as separate slots.
        Action.ReadFileBody(file.Id, file.Handle, encoding, Some onRead)

    /// Invoke a host-registered compute capability as an effect (Phase 283 — the effectful sibling
    /// of `binding.invoke` / `action.call` / `action.aiTool`). `capabilityId` references a
    /// `Fuaran.Core.Capability`; `args` are scalar `(addr, value)` pairs validated against its
    /// `Signature` before dispatch. The body is host-registered, never on the wire.
    let invoke (capabilityId: string) (args: (string * string) list) : Action<'Msg> =
        Action.Invoke(capabilityId, args |> List.map (fun (addr, v) -> ({ Addr = addr; Value = v }: InvokeArg)))

// ─── Typed format entry points (§4c lines 513, 528) ───────────────────────

[<RequireQualifiedAccess>]
module format =
    let currency (code: string) : CellFormat = CellFormat.Currency(code, None, None)

    let percent (decimals: int option) : CellFormat = CellFormat.Percent(decimals, None)

    let number (decimals: int option) : CellFormat = CellFormat.Number(decimals, None)

    /// Phase 2490 — the figure in `locale`: a `number` / `currency` / `percent`
    /// renders through the locale formatter `binding.format` uses (grouped,
    /// symbol-led). Every other case carries no locale and is returned unchanged.
    let inLocale (locale: LocaleSource) (format: CellFormat) : CellFormat =
        match format with
        | CellFormat.Number(decimals, _) -> CellFormat.Number(decimals, Some locale)
        | CellFormat.Currency(code, decimals, _) -> CellFormat.Currency(code, decimals, Some locale)
        | CellFormat.Percent(decimals, _) -> CellFormat.Percent(decimals, Some locale)
        | other -> other

    /// Phase 2499 — the figure at `decimals` fraction digits: a `number` /
    /// `currency` / `percent` sets them on the locale-free projection and the
    /// locale formatter alike (`currency "GBP" |> withDecimals 0 |> inLocale …`
    /// reads `£412,380`). Every other case carries no `decimals` and is returned
    /// unchanged.
    let withDecimals (decimals: int) (format: CellFormat) : CellFormat =
        match format with
        | CellFormat.Number(_, locale) -> CellFormat.Number(Some decimals, locale)
        | CellFormat.Currency(code, _, locale) -> CellFormat.Currency(code, Some decimals, locale)
        | CellFormat.Percent(_, locale) -> CellFormat.Percent(Some decimals, locale)
        | other -> other

    let significantDigits (digits: int) : CellFormat = CellFormat.SignificantDigits digits

    /// Phase 1811 — `dateTime` (was `date`): the .NET format string renders a
    /// date, a time or both; the case and the ctor now say so.
    let dateTime (fmt: string) : CellFormat = CellFormat.DateTime fmt

// ─── Locale-aware Format / LocaleSource entry points (Phase 102) ───────────
//
// The bounded, semantic formatting intent + locale selector carried by
// `binding.format`. Distinct from the `format` module above (which builds
// `CellFormat` for grid columns / Metric display) — these build the locale-aware
// `Format` DU. No raw `Intl` option-bag escape (FGP 1).

[<RequireQualifiedAccess>]
module localeFormat =
    /// Plain localised number; `decimals` pins the fraction-digit count
    /// (`None` = locale default).
    let number (decimals: int option) : Format = Format.Number decimals

    /// Currency amount; `isoCode` is the ISO-4217 code (e.g. `"GBP"`). The
    /// validator (FUARAN061) rejects a blank code at build time.
    let currency (isoCode: string) : Format = Format.Currency(isoCode, None)

    /// Phase 2499 — a currency amount at `decimals` fraction digits, overriding
    /// the currency's own (`currencyDigits "GBP" 0` reads `£412,380`).
    let currencyDigits (isoCode: string) (decimals: int) : Format = Format.Currency(isoCode, Some decimals)

    /// Percentage of a ratio source (`0.42` → "42%"); `decimals` pins the
    /// fraction-digit count (`None` = locale default).
    let percent (decimals: int option) : Format = Format.Percent decimals

    /// Absolute date (source read as whole Unix-epoch seconds), at `dateStyle`
    /// breadth and with no time of day. The pre-1810 signature, kept on
    /// purpose: an author using it compiles unchanged — the source break of
    /// Phase 1810 lands only on a full literal of the `Format.DateTime` case.
    let date (dateStyle: DateStyle) : Format = Format.DateTime(Some dateStyle, None)

    /// Phase 1810 — an absolute date AND its time of day, each at its own
    /// breadth (`Intl.DateTimeFormat`'s `dateStyle` / `timeStyle` pair).
    let dateTime (dateStyle: DateStyle) (timeStyle: TimeStyle) : Format =
        Format.DateTime(Some dateStyle, Some timeStyle)

    /// Phase 1810 — a time of day ALONE: the display half of a `Time` form
    /// field's value. The source is still whole Unix-epoch seconds; only the
    /// time-of-day portion of that instant is rendered.
    let time (timeStyle: TimeStyle) : Format = Format.DateTime(None, Some timeStyle)

    /// Relative time (source read as a signed count of `unit` relative to now).
    let relativeTime (unit: RelativeTimeUnit) : Format = Format.RelativeTime unit

[<RequireQualifiedAccess>]
module locale =
    /// Defer to the host-supplied ambient locale (the 12.I locale source).
    let ambient: LocaleSource = LocaleSource.Ambient

    /// Pin an explicit BCP-47 locale tag (e.g. `"en-GB"`, `"fr-FR"`).
    let explicit (tag: string) : LocaleSource = LocaleSource.Explicit tag

// ─── FormFieldKind smart constructors ──────────────────────────────────────
//
// Phase 2055 — ONE constructor per control, with the change handler OPTIONAL.
// Each `<control>Control` member takes the typed value binding and named
// optional arguments, so authors call:
//
//   FormFieldKind.rangedNumberControl(
//       binding.state "year" 2024.0,
//       onChange = (SetYear >> Action.dispatch),
//       min = 1979.0,
//       max = 2028.0)
//
// and leave `onChange` out for the handler-free shape an AI author emits
// (Phase 426: the renderer writes the changed value back to the field's own
// `value` binding when that binding is directly `Binding.State` /
// `Binding.Filter`; any other shape is inert — FUARAN069 warns). Every case
// carries the one handler shape Phase 2177 decided — `onChange`, Checkbox and
// Toggle included. The member names carry a `Control` suffix because a member
// spelled like a union case or like a module function is unreachable: the case
// and the function win name resolution.
//
// The older curried helpers in the module below — the handler-bearing `x` and
// the handler-free `xDeclarative` — are kept, unchanged in signature, as
// one-line shims over these members.

// The members are type extensions, which F# admits only inside a module; the
// module is `AutoOpen`, so `open Fuaran.UI` brings them into scope.
[<AutoOpen>]
module FormFieldKindControls =

    type Generated.FormFieldKind<'Msg> with

        /// `Text` — a single-line string field.
        static member textControl(value: Binding<string>, ?onChange: string -> Action<'Msg>) : FormFieldKind<'Msg> =
            FormFieldKind.Text(Some(FieldValue.ofText value), Option.map FieldChange.ofText onChange)

        /// `Number` — an unconstrained numeric field (`rangedNumberControl` for min / max / step).
        static member numberControl(value: Binding<float>, ?onChange: float -> Action<'Msg>) : FormFieldKind<'Msg> =
            FormFieldKind.Number(Some(FieldValue.ofNumber value), Option.map FieldChange.ofNumber onChange)

        /// `Checkbox` — consent, opt-in and multi-select list items.
        static member checkboxControl(value: Binding<bool>, ?onChange: bool -> Action<'Msg>) : FormFieldKind<'Msg> =
            FormFieldKind.Checkbox(Some(FieldValue.ofBool value), Option.map FieldChange.ofBool onChange)

        /// `Toggle` — the on/off SWITCH affordance (Phase 766): the same boolean data
        /// and write-back as `checkboxControl`, rendered as `role="switch"`.
        static member toggleControl(value: Binding<bool>, ?onChange: bool -> Action<'Msg>) : FormFieldKind<'Msg> =
            FormFieldKind.Toggle(Some(FieldValue.ofBool value), Option.map FieldChange.ofBool onChange)

        /// `Choice` — one option of a list; a cleared choice reaches the handler as `None`.
        static member choiceControl
            (options: Binding<SelectOption list>, value: Binding<string>, ?onChange: string option -> Action<'Msg>)
            : FormFieldKind<'Msg> =
            FormFieldKind.Choice(options, Some(FieldValue.ofText value), Option.map FieldChange.ofChoice onChange)

        /// `TextArea` — a multi-line string field `rows` lines tall.
        static member textAreaControl
            (value: Binding<string>, rows: int, ?onChange: string -> Action<'Msg>)
            : FormFieldKind<'Msg> =
            FormFieldKind.TextArea(Some(FieldValue.ofText value), Option.map FieldChange.ofText onChange, rows)

        /// `RangedNumber` — a number with any of `min` / `max` / `step`.
        static member rangedNumberControl
            (value: Binding<float>, ?onChange: float -> Action<'Msg>, ?min: float, ?max: float, ?step: float)
            : FormFieldKind<'Msg> =
            FormFieldKind.RangedNumber(
                Some(FieldValue.ofNumber value),
                Option.map FieldChange.ofNumber onChange,
                min,
                max,
                step
            )

        /// `Slider` (Phase 3180, D81) — single-thumb slider over required finite
        /// bounds (`min < max`), optional positive `step`, and optional `unit`.
        static member sliderControl
            (
                value: Binding<float>,
                min: float,
                max: float,
                ?onChange: float -> Action<'Msg>,
                ?step: float,
                ?unit: string
            ) : FormFieldKind<'Msg> =
            FormFieldKind.Slider(
                max,
                min,
                Option.map FieldChange.ofNumber onChange,
                step,
                unit,
                Some(FieldValue.ofNumber value)
            )

        /// `SegmentedChoice` — `choiceControl`'s triple as a segmented row; pass
        /// `orientation = Orientation.Vertical` for the radio-list shape.
        static member segmentedChoiceControl
            (
                options: Binding<SelectOption list>,
                value: Binding<string>,
                ?onChange: string option -> Action<'Msg>,
                ?orientation: Orientation
            ) : FormFieldKind<'Msg> =
            FormFieldKind.SegmentedChoice(
                options,
                Some(FieldValue.ofText value),
                Option.map FieldChange.ofChoice onChange,
                defaultArg orientation Orientation.Horizontal
            )

        /// `Combobox` (Phase 1113) — typeahead over `options`; `allowFreeText`
        /// (default `false`) admits a value that is not one of them.
        static member comboboxControl
            (
                options: Binding<SelectOption list>,
                value: Binding<string>,
                ?onChange: string option -> Action<'Msg>,
                ?allowFreeText: bool
            ) : FormFieldKind<'Msg> =
            FormFieldKind.Combobox(
                defaultArg allowFreeText false,
                Option.map FieldChange.ofChoice onChange,
                options,
                Some(FieldValue.ofText value)
            )

        /// `Rating` (Phase 1130) — a score out of `max` (default `Defaults.ratingMax`);
        /// `allowHalf` (default `false`) admits half positions on entry.
        static member ratingControl
            (value: Binding<float>, ?onChange: float -> Action<'Msg>, ?max: int, ?allowHalf: bool)
            : FormFieldKind<'Msg> =
            FormFieldKind.Rating(
                defaultArg allowHalf false,
                defaultArg max Defaults.ratingMax,
                Option.map FieldChange.ofNumber onChange,
                Some(FieldValue.ofNumber value)
            )

        /// `Color` (Phase 1130) — the platform colour picker over a `#rrggbb` value.
        static member colorControl(value: Binding<string>, ?onChange: string -> Action<'Msg>) : FormFieldKind<'Msg> =
            FormFieldKind.Color(Option.map FieldChange.ofText onChange, Some(FieldValue.ofText value))

        /// `Tokens` (Phase 1121) — several values as removable chips. `allowFreeText`
        /// defaults to `true` here, unlike `comboboxControl`: a token box with
        /// nothing to suggest is the commonest shape.
        static member tokensControl
            (
                value: Binding<string list>,
                ?onChange: string list -> Action<'Msg>,
                ?suggestions: Binding<SelectOption list>,
                ?allowFreeText: bool
            ) : FormFieldKind<'Msg> =
            FormFieldKind.Tokens(
                defaultArg allowFreeText true,
                Option.map FieldChange.ofTokens onChange,
                suggestions,
                Some(FieldValue.ofTokens value)
            )

        /// `DateTime` (Phase 288 / 1811) — an ISO-8601 date, time or date-time per
        /// `variant`. The control is clearable; a cleared value reaches the handler
        /// as `""`.
        static member dateTimeControl
            (
                value: Binding<string>,
                variant: DateTimeVariant,
                ?onChange: string -> Action<'Msg>,
                ?min: string,
                ?max: string,
                ?step: float
            ) : FormFieldKind<'Msg> =
            FormFieldKind.DateTime(
                Some(FieldValue.ofText value),
                onChange
                |> Option.map (fun h -> FieldChange.ofChoice (fun v -> h (defaultArg v ""))),
                variant,
                min,
                max,
                step
            )

        /// `DateTimeRange` (Phase 725 / 1811) — the ordered `{From; To}` pair; `min` /
        /// `max` / `step` bound both ends.
        static member dateTimeRangeControl
            (
                value: Binding<DateTimeRangePair>,
                variant: DateTimeVariant,
                ?onChange: string * string -> Action<'Msg>,
                ?min: string,
                ?max: string,
                ?step: float
            ) : FormFieldKind<'Msg> =
            FormFieldKind.DateTimeRange(
                Some(FieldValue.ofDateRange value),
                Option.map FieldChange.ofDateRange onChange,
                variant,
                min,
                max,
                step
            )

[<RequireQualifiedAccess>]
module FormFieldKind =
    /// `RangedNumber` with `min` / `max` / `step` as positional options (`None`
    /// omits one). A shim over `FormFieldKind.rangedNumberControl`, which takes
    /// them — and the handler — as named optional arguments.
    let rangedNumber
        (value: Binding<float>)
        (onChange: float -> Action<'Msg>)
        (min: float option)
        (max: float option)
        (step: float option)
        : FormFieldKind<'Msg> =
        FormFieldKind.rangedNumberControl (value, onChange, ?min = min, ?max = max, ?step = step)

    /// `RangedNumber` shorthand for the common "stepped only"
    /// shape (e.g. a percentage field that allows any value but advances
    /// by 0.5 on the spinner). Equivalent to `rangedNumber value onChange
    /// ?step=step` — distinct name for grep-ability at the call site.
    let numberStepped (value: Binding<float>) (onChange: float -> Action<'Msg>) (step: float) : FormFieldKind<'Msg> =
        FormFieldKind.rangedNumberControl (value, onChange, step = step)

    /// `SegmentedChoice` with the same triple `Choice` takes plus
    /// an optional orientation defaulting to `Horizontal` (segmented row).
    /// Pass `Orientation.Vertical` for the radio-button-list shape. Author
    /// example:
    ///
    ///   FormFieldKind.segmentedChoice
    ///       (options = binding.static [ { Value = "low"; Label = TextSource.Literal "Low" }; ... ])
    ///       (value = binding.state "tier" None)
    ///       (onChange = SetTier >> Action.dispatch)
    ///       Orientation.Horizontal
    let segmentedChoice
        (options: Binding<SelectOption list>)
        (value: Binding<string>)
        (onChange: string option -> Action<'Msg>)
        (orientation: Orientation)
        : FormFieldKind<'Msg> =
        // "No selection" is `Binding.Static None` since the swap (the slot is
        // `Binding<string> option`; the old `Binding<string option>` payload
        // option moved into the generated Static payload).
        FormFieldKind.segmentedChoiceControl (options, value, onChange, orientation)

    /// `Combobox` (Phase 1113) — the typeahead / autocomplete control: the same
    /// triple `choice` takes plus the free-text admission, in `segmentedChoice`'s
    /// call shape (the discriminator last). A `Query`-bound `options` gives an
    /// asynchronous suggestion source with no coordination vocabulary of its own.
    ///
    /// `allowFreeText = false` means the entered value must be one of the
    /// options; `true` admits anything the reader types. Author example:
    ///
    ///   FormFieldKind.combobox
    ///       (options = binding.query "cities" "name")
    ///       (value = binding.state "city" None)
    ///       (onChange = SetCity >> Action.dispatch)
    ///       false
    let combobox
        (options: Binding<SelectOption list>)
        (value: Binding<string>)
        (onChange: string option -> Action<'Msg>)
        (allowFreeText: bool)
        : FormFieldKind<'Msg> =
        FormFieldKind.comboboxControl (options, value, onChange, allowFreeText)

    /// `Rating` (Phase 1130) — the subjective score on a small ordinal scale.
    /// `max` is the scale (5 is the conventional choice and the one
    /// `Defaults.ratingMax` carries); `allowHalf` admits half positions on
    /// ENTRY. The bound value is a `float` in both cases, because a DISPLAYED
    /// rating is routinely an average — 4.3 of 5 — and only entry is quantised.
    ///
    /// Reach for `rangedNumber` instead when the quantity is a measurement
    /// rather than a judgement: a rating is a score a person GIVES, a
    /// `RangedNumber` is a number they REPORT.
    ///
    ///   FormFieldKind.rating
    ///       (value = binding.state "score" 0.0)
    ///       (onChange = SetScore >> Action.dispatch)
    ///       5
    ///       false
    let rating
        (value: Binding<float>)
        (onChange: float -> Action<'Msg>)
        (max: int)
        (allowHalf: bool)
        : FormFieldKind<'Msg> =
        FormFieldKind.ratingControl (value, onChange, max = max, allowHalf = allowHalf)

    /// `Color` (Phase 1130) — the platform's own colour picker. The bound value
    /// is the canonical `#rrggbb` hex form, which is the one shape a native
    /// colour input can hold and therefore the one shape this slot admits:
    /// anything else is refused by the decoder, by FUARAN133 and by the
    /// server-side submission floor rather than quietly narrowed.
    ///
    ///   FormFieldKind.color
    ///       (value = binding.state "brand" "#ff8800")
    ///       (onChange = SetBrand >> Action.dispatch)
    let color (value: Binding<string>) (onChange: string -> Action<'Msg>) : FormFieldKind<'Msg> =
        FormFieldKind.colorControl (value, onChange)

    /// `Tokens` (Phase 1121) — the multi-token input: several values
    /// accumulated as removable chips, over a set that may be open, searchable,
    /// asynchronous, or absent entirely. Recipients, labels, skills.
    ///
    /// **Which of the three to reach for.** `Select` with `multiple` is a CLOSED
    /// set small enough for a reader to scan; `combobox` picks ONE value from a
    /// searchable set; this takes SEVERAL. The mistake worth naming is a
    /// combobox per item — that is not a smaller version of this control, it is
    /// a different one, and it has no gesture for removing the third entry.
    ///
    /// `suggestions` is an ordinary option-list binding, so a `Query`-bound
    /// source IS the asynchronous suggestion feed. `allowFreeText` admits
    /// tokens that are not on it — and it defaults to TRUE here, unlike
    /// `combobox`, because a token box with nothing to suggest is the commonest
    /// shape rather than a degenerate one. Passing `false` with no suggestions
    /// at all is refused: the field could admit nothing.
    ///
    ///   FormFieldKind.tokens
    ///       (value = binding.state "labels" [ "urgent" ])
    ///       (onChange = SetLabels >> Action.dispatch)
    ///       (Some(Binding.Static(Some knownLabels)))
    ///       true
    let tokens
        (value: Binding<string list>)
        (onChange: string list -> Action<'Msg>)
        (suggestions: Binding<SelectOption list> option)
        (allowFreeText: bool)
        : FormFieldKind<'Msg> =
        FormFieldKind.tokensControl (value, onChange, ?suggestions = suggestions, allowFreeText = allowFreeText)

    /// `DateTime` field (Phase 288; renamed from `date` by Phase 1811) — a
    /// date, a time of day or a date-time per `variant`, with the optional
    /// ISO-8601 `min` / `max` + numeric `step` (seconds) constraints as named
    /// options. `variant` selects the native control (defaults are layered by
    /// the caller). The bound value is an ISO-8601 string. Author example:
    ///
    ///   FormFieldKind.dateTime
    ///       (value = binding.state "checkIn" "")
    ///       (onChange = SetCheckIn >> Action.dispatch)
    ///       DateTimeVariant.Date
    ///       (min = Some "2026-01-01")
    ///       None None
    let dateTime
        (value: Binding<string>)
        (onChange: string -> Action<'Msg>)
        (variant: DateTimeVariant)
        (min: string option)
        (max: string option)
        (step: float option)
        : FormFieldKind<'Msg> =
        // The generated Date handler receives `string option` (a clearable
        // control); `dateTimeControl` keeps the plain-string signature and
        // maps a cleared value to "".
        FormFieldKind.dateTimeControl (value, variant, onChange, ?min = min, ?max = max, ?step = step)

    /// Single-control date-time range (Phase 725; renamed from `dateRange` by
    /// Phase 1811) — the pair-valued sibling of `dateTime`. `value` is a `Binding<DateTimeRangePair>` carrying the ordered
    /// `{From; To}` ISO-8601 pair (the generated record IS the wire object,
    /// exactly as `RangePair` is for `Range`); `variant` selects the native
    /// control for both ends; `min` / `max` (ISO strings) + `step` (seconds)
    /// bound BOTH ends. Author example:
    ///
    ///   FormFieldKind.dateTimeRange
    ///       (value = binding.state "stay" { From = ""; To = "" })
    ///       (onChange = SetStay >> Action.dispatch)
    ///       DateTimeVariant.Date
    ///       (Some "2026-01-01")
    ///       None None
    let dateTimeRange
        (value: Binding<DateTimeRangePair>)
        (onChange: string * string -> Action<'Msg>)
        (variant: DateTimeVariant)
        (min: string option)
        (max: string option)
        (step: float option)
        : FormFieldKind<'Msg> =
        FormFieldKind.dateTimeRangeControl (value, variant, onChange, ?min = min, ?max = max, ?step = step)

    // ── Handler-free (declarative) ctors — Phase 426, the control write-back
    //    default. Each emits `onChange = None`, the shape an AI author uses: the
    //    renderer writes the changed value back to the field's own `value`
    //    binding when that binding is directly `Binding.State` / `Binding.Filter`
    //    (any other shape is inert — FUARAN069 warns). Each is a one-line shim
    //    over the `<control>Control` member with `onChange` left out (Phase
    //    2055). Mirrors the retired Phase 423
    //    `FilterKind.*Declarative` family.

    /// Handler-free `Text` — the renderer writes the typed string to the
    /// `value` binding's own State/Filter slot on change.
    let textDeclarative (value: Binding<string>) : FormFieldKind<'Msg> = FormFieldKind.textControl (value)

    /// Handler-free `Number` — writes the typed float back to the value slot.
    let numberDeclarative (value: Binding<float>) : FormFieldKind<'Msg> = FormFieldKind.numberControl (value)

    /// Handler-free `Checkbox` — writes the toggled bool back to the value slot.
    let checkboxDeclarative (value: Binding<bool>) : FormFieldKind<'Msg> = FormFieldKind.checkboxControl (value)

    /// Handler-free `Toggle` — the on/off SWITCH affordance (Phase 766). Same
    /// boolean data and write-back as `checkbox`; what differs is the rendered
    /// control and its a11y contract (`role="switch"` + `aria-checked`, which a
    /// screen reader announces as on/off rather than checked).
    ///
    /// Reach for it when the prompt says switch / toggle / on-off / start-stop;
    /// reach for `checkbox` for consent, opt-in and multi-select list items.
    let toggleDeclarative (value: Binding<bool>) : FormFieldKind<'Msg> = FormFieldKind.toggleControl (value)

    /// Handler-free `Choice` — writes the chosen option (string option) back to
    /// the value slot; a cleared choice clears the slot.
    let choiceDeclarative (options: Binding<SelectOption list>) (value: Binding<string>) : FormFieldKind<'Msg> =
        FormFieldKind.choiceControl (options, value)

    /// Handler-free `TextArea` — writes the typed string back to the value slot.
    let textAreaDeclarative (value: Binding<string>) (rows: int) : FormFieldKind<'Msg> =
        FormFieldKind.textAreaControl (value, rows)

    /// Handler-free `RangedNumber` — writes the typed float back to the value slot.
    let rangedNumberDeclarative
        (value: Binding<float>)
        (min: float option)
        (max: float option)
        (step: float option)
        : FormFieldKind<'Msg> =
        FormFieldKind.rangedNumberControl (value, ?min = min, ?max = max, ?step = step)

    /// `Slider` (Phase 3180, D81) — single-thumb slider over finite bounds
    /// (`min < max`) with optional `step` and display `unit`.
    let slider
        (value: Binding<float>)
        (onChange: float -> Action<'Msg>)
        (min: float)
        (max: float)
        (step: float option)
        (unit: string option)
        : FormFieldKind<'Msg> =
        FormFieldKind.sliderControl (value, min, max, onChange, ?step = step, ?unit = unit)

    /// Handler-free `Slider` (Phase 3180, D81) — writes the typed float back to
    /// the value slot.
    let sliderDeclarative
        (value: Binding<float>)
        (min: float)
        (max: float)
        (step: float option)
        (unit: string option)
        : FormFieldKind<'Msg> =
        FormFieldKind.sliderControl (value, min, max, ?step = step, ?unit = unit)

    /// Handler-free `SegmentedChoice` — writes the chosen option back to the value slot.
    let segmentedChoiceDeclarative
        (options: Binding<SelectOption list>)
        (value: Binding<string>)
        (orientation: Orientation)
        : FormFieldKind<'Msg> =
        FormFieldKind.segmentedChoiceControl (options, value, orientation = orientation)

    /// Handler-free `Combobox` (Phase 1113) — writes the chosen or typed value
    /// back to the value slot; a cleared entry clears the slot.
    let comboboxDeclarative
        (options: Binding<SelectOption list>)
        (value: Binding<string>)
        (allowFreeText: bool)
        : FormFieldKind<'Msg> =
        FormFieldKind.comboboxControl (options, value, allowFreeText = allowFreeText)

    /// Handler-free `Rating` (Phase 1130) — writes the chosen score back to the
    /// value slot.
    let ratingDeclarative (value: Binding<float>) (max: int) (allowHalf: bool) : FormFieldKind<'Msg> =
        FormFieldKind.ratingControl (value, max = max, allowHalf = allowHalf)

    /// Handler-free `Color` (Phase 1130) — writes the picked `#rrggbb` back to
    /// the value slot.
    let colorDeclarative (value: Binding<string>) : FormFieldKind<'Msg> = FormFieldKind.colorControl (value)

    /// Handler-free `Tokens` (Phase 1121) — writes the WHOLE token list back to
    /// the value slot on every add and every remove. That is what keeps the
    /// reader's own chip order on a decoded tree with no host code: the slot is
    /// rewritten, never appended to.
    let tokensDeclarative
        (value: Binding<string list>)
        (suggestions: Binding<SelectOption list> option)
        (allowFreeText: bool)
        : FormFieldKind<'Msg> =
        FormFieldKind.tokensControl (value, ?suggestions = suggestions, allowFreeText = allowFreeText)

    /// Handler-free `DateTime` — writes the ISO-8601 string back to the value slot.
    let dateTimeDeclarative
        (value: Binding<string>)
        (variant: DateTimeVariant)
        (min: string option)
        (max: string option)
        (step: float option)
        : FormFieldKind<'Msg> =
        FormFieldKind.dateTimeControl (value, variant, ?min = min, ?max = max, ?step = step)

    /// Handler-free `DateTimeRange` — writes the changed `(from, to)` ISO-8601
    /// pair back to the value slot.
    let dateTimeRangeDeclarative
        (value: Binding<DateTimeRangePair>)
        (variant: DateTimeVariant)
        (min: string option)
        (max: string option)
        (step: float option)
        : FormFieldKind<'Msg> =
        FormFieldKind.dateTimeRangeControl (value, variant, ?min = min, ?max = max, ?step = step)

/// Smart-ctors for filter strips. Closure-bearing ctors (`Some onChange`) preserve the
/// F#-authored dispatch behaviour byte-for-byte; the closure-free ctors (Phase 423) emit
/// `onChange = None`, the shape an AI author uses — the renderer's reactive FilterStore then
/// writes `$filters.<name>` on change with zero host code. Pair a closure-free ctor with a
/// `Binding.Filter` self-read on the `value` to close the loop.
///
/// Pipeable modifiers for `FormField<'Msg>` records (Phase 3364, D108).
module Field =

    /// Mark an individual form field as conditionally or unconditionally disabled.
    /// Narrowing-only inside a disabled `Form`: effective disabled is `form.Disabled || field.Disabled`.
    let withDisabled (disabled: Binding<bool>) (field: FormField<'Msg>) : FormField<'Msg> =
        { field with Disabled = Some disabled }

/// Pipeable modifiers for `FilterSpec<'Msg>` chips (Phase 3364, D108).
module Filter =

    /// Mark an individual filter chip as conditionally or unconditionally disabled.
    let withDisabled (disabled: Binding<bool>) (filter: FilterSpec<'Msg>) : FilterSpec<'Msg> =
        { filter with Disabled = Some disabled }

/// 0.2.0 filters-unification: filter chips carry ordinary `FormFieldKind`
/// controls. These helpers build the closure-free (declarative) shapes an AI
/// author emits — the renderer writes `$filters.<name>` itself. The old
/// `FilterKind` family and its helpers are retired (pre-launch clean break).
[<RequireQualifiedAccess>]
module FilterField =
    /// Text chip bound to its own filter key.
    let text (name: string) : FormFieldKind<'Msg> =
        FormFieldKind.Text(Some(Binding.Filter(name, None)), None)

    /// Dropdown choice chip bound to its own filter key.
    let choice (name: string) (options: Binding<SelectOption list>) : FormFieldKind<'Msg> =
        FormFieldKind.Choice(options, Some(Binding.Filter(name, None)), None)

    /// Segmented choice chip bound to its own filter key.
    let segmented
        (name: string)
        (options: Binding<SelectOption list>)
        (orientation: Orientation)
        : FormFieldKind<'Msg> =
        FormFieldKind.SegmentedChoice(options, Some(Binding.Filter(name, None)), None, orientation)

    /// Typeahead chip bound to its own filter key (Phase 1113) — the searchable
    /// form of `choice`, for a filter over a set too large to scan.
    let combobox (name: string) (options: Binding<SelectOption list>) (allowFreeText: bool) : FormFieldKind<'Msg> =
        FormFieldKind.Combobox(allowFreeText, None, options, Some(Binding.Filter(name, None)))

    /// Rating chip bound to its own filter key (Phase 1130) — "show me
    /// everything rated at least this".
    let rating (name: string) (max: int) (allowHalf: bool) : FormFieldKind<'Msg> =
        FormFieldKind.Rating(allowHalf, max, None, Some(Binding.Filter(name, None)))

    /// Colour chip bound to its own filter key (Phase 1130).
    let color (name: string) : FormFieldKind<'Msg> =
        FormFieldKind.Color(None, Some(Binding.Filter(name, None)))

    /// Token chip bound to its own filter key (Phase 1121) — "show me anything
    /// carrying any of these labels". The filter slot holds the whole list, so
    /// one filter key carries the whole multi-token selection.
    let tokens
        (name: string)
        (suggestions: Binding<SelectOption list> option)
        (allowFreeText: bool)
        : FormFieldKind<'Msg> =
        FormFieldKind.Tokens(allowFreeText, None, suggestions, Some(Binding.Filter(name, None)))

    /// Dual-thumb range chip bound to its own filter key.
    let range (name: string) : FormFieldKind<'Msg> =
        FormFieldKind.Range(Some(Binding.Filter(name, None)), None, None, None, None)

    /// Date-time-range chip bound to its own filter key (Phase 725; renamed
    /// from `dateRange` by Phase 1811). ONE filter param carries the whole
    /// `(from, to)` pair — the reason the case exists.
    let dateTimeRange (name: string) (variant: DateTimeVariant) : FormFieldKind<'Msg> =
        FormFieldKind.DateTimeRange(Some(Binding.Filter(name, None)), None, variant, None, None, None)

    /// Single-thumb slider chip bound to its own filter key (Phase 3180, D81).
    let slider
        (name: string)
        (min: float)
        (max: float)
        (step: float option)
        (unit: string option)
        : FormFieldKind<'Msg> =
        FormFieldKind.Slider(max, min, None, step, unit, Some(Binding.Filter(name, None)))

// ─── Column helpers (§4c lines 523–529) ───────────────────────────────────

module Column =
    /// Lower a typed `Column<'Msg>` into the tree-level `ColumnErased<'Msg>`.
    /// Since fuaran#665 the accessors are already `Row`-typed on both sides, so
    /// this is a shape adaptation (required → optional-override slots), not a
    /// row erasure — the unbox ceremony is gone.
    let erase (col: Column<'Msg>) : ColumnErased<'Msg> =
        { Label = col.Label
          // Phase 425 — the typed closure is the override (`Some`); a field-named erased column
          // (`Field = Some …`, `Value = None`) is produced on the decoded path.
          Value = Some col.Value
          Field = None
          // Phase 861 / 863, surfaced on the typed facade by Phase 873 — both
          // narrowing flags pass through. They are declarations, not closures,
          // so the erasure has nothing to do to them.
          Sortable = col.Sortable
          Editable = col.Editable
          Format = col.Format
          Kind =
            match col.Kind with
            | CellKind.Text -> CellKindErased.Text
            | CellKind.Numeric -> CellKindErased.Numeric
            | CellKind.Date -> CellKindErased.Date
            | CellKind.Editable f -> CellKindErased.Editable(Some f)
            | CellKind.Checkbox(get, onToggle) -> CellKindErased.Checkbox(get, Some onToggle)
            | CellKind.Button(label, onClick) -> CellKindErased.Button(label, Some onClick, None, None, None, None)
            | CellKind.ButtonGroup btns ->
                CellKindErased.ButtonGroup(
                    btns
                    |> List.map (fun (l, f) ->
                        { Label = l
                          OnClick = Some f
                          WhenField = None
                          WhenEquals = None
                          DisabledField = None
                          LabelField = None })
                )
            | CellKind.RowButton b ->
                CellKindErased.Button(b.Label, b.OnClick, b.WhenField, b.WhenEquals, b.DisabledField, b.LabelField)
            | CellKind.RowButtonGroup btns -> CellKindErased.ButtonGroup btns
            | CellKind.Link(href, label) -> CellKindErased.Link(href, label)
            | CellKind.Pill(label, tone) -> CellKindErased.Pill(label, tone)
            | CellKind.TonedPill(field, toneMap, defaultTone) -> CellKindErased.TonedPill(field, toneMap, defaultTone)
            | CellKind.Progress(fraction, label) -> CellKindErased.Progress(fraction, label)
            | CellKind.Custom render -> CellKindErased.Custom render
          Width = col.Width }

    let text (label: string) (value: Row -> string) : Column<'Msg> =
        { Defaults.column<'Msg> with
            Label = label
            Value = (fun r -> CellValue.Text(value r))
            Kind = CellKind.Text }

    let numeric (label: string) (value: Row -> float) : Column<'Msg> =
        { Defaults.column<'Msg> with
            Label = label
            Value = (fun r -> CellValue.Numeric(value r))
            Kind = CellKind.Numeric }

    let date (label: string) (value: Row -> System.DateTimeOffset) : Column<'Msg> =
        { Defaults.column<'Msg> with
            Label = label
            Value = (fun r -> CellValue.Date(value r))
            Kind = CellKind.Date }

    let bool (label: string) (value: Row -> bool) : Column<'Msg> =
        { Defaults.column<'Msg> with
            Label = label
            Value = (fun r -> CellValue.Bool(value r))
            Kind = CellKind.Text }

    /// Postfix pipe: convert a non-interactive Column into an Editable one.
    let editable (onEdit: Row -> CellValue -> Action<'Msg>) (col: Column<'Msg>) : Column<'Msg> =
        { col with
            Kind = CellKind.Editable(fun (r, v) -> onEdit r v) }

    /// Project a `CellValue` into the `TextSource` the Pill cell renders as its
    /// label. Mirrors the renderer's default (formatless) `CellValue` → string
    /// mapping so a `withPill` column reads the same label the source column did.
    let private cellValueToText (cv: CellValue) : TextSource =
        match cv with
        | CellValue.Text s -> TextSource.Literal s
        | CellValue.Numeric n -> TextSource.Literal(string n)
        | CellValue.Bool b -> TextSource.Literal(if b then "true" else "false")
        | CellValue.Date d -> TextSource.Literal(d.ToString("yyyy-MM-dd"))
        | CellValue.Decimal s -> TextSource.Literal s
        | CellValue.Empty -> TextSource.Literal ""

    /// Postfix pipe: render a column's value as a tone-bearing pill. Reuses the
    /// column's existing value accessor for the pill label (projected to text)
    /// and the supplied function for the per-row `ToneVariant`. The renderer
    /// already ships the `CellKind.Pill` cell — this is the author-surface entry
    /// point so grids reach the pill idiom without dropping to `CellKindErased`.
    ///
    /// Example:
    ///   Column.text "Status" (_.Status) |> Column.withPill statusTone
    let withPill (tone: Row -> ToneVariant) (col: Column<'Msg>) : Column<'Msg> =
        { col with
            Kind = CellKind.Pill((fun r -> cellValueToText (col.Value r)), tone) }

    /// Postfix pipe: render a column's value as a tone-bearing pill whose tone comes
    /// from a DECLARED value→tone map rather than a host closure (Phase 750). Unlike
    /// [[withPill]] this survives the wire intact — the pill's label and tone key are
    /// both the named row property, so a decoded grid renders the distinction with
    /// zero host code, and an AI author can emit it.
    ///
    /// `defaultTone` covers a value the map does not mention; pass
    /// `ToneVariant.Default` for "leave the rest plain" (it is then omitted on the
    /// wire).
    ///
    /// Example:
    ///   Column.text "Status" (_.Status)
    ///   |> Column.withTonedPill "status" (Map [ "Delayed", ToneVariant.Warning ]) ToneVariant.Default
    let withTonedPill
        (field: string)
        (toneMap: Map<string, ToneVariant>)
        (defaultTone: ToneVariant)
        (col: Column<'Msg>)
        : Column<'Msg> =
        { col with
            Kind = CellKind.TonedPill(field, toneMap, defaultTone) }

    let withFormat (format: CellFormat) (col: Column<'Msg>) : Column<'Msg> = { col with Format = format }

    let withWidth (width: ColumnWidth) (col: Column<'Msg>) : Column<'Msg> = { col with Width = width }

    /// Phase 3363 — a single row-varying action button column. Action columns carry
    /// no data `field` (`FUARAN163`).
    let rowButton (label: string) (button: RowButton<'Msg>) : Column<'Msg> =
        { Defaults.column<'Msg> with
            Label = label
            Kind = CellKind.RowButton button }

    /// Phase 3363 — a row-varying action button-group column. Action columns carry
    /// no data `field` (`FUARAN163`).
    let rowButtons (label: string) (buttons: RowButton<'Msg> list) : Column<'Msg> =
        { Defaults.column<'Msg> with
            Label = label
            Kind = CellKind.RowButtonGroup buttons }

/// Phase 3363 — smart constructors for declarative row-varying `DataGrid` action buttons
/// (`ButtonGroupItem<'Msg>` / `RowButton<'Msg>`).
[<RequireQualifiedAccess>]
module RowButton =
    /// Create a row button with a literal label and click handler.
    let create (label: string) (onClick: Row -> Action<'Msg>) : RowButton<'Msg> =
        { Defaults.buttonGroupItem<'Msg> with
            Label = TextSource.Literal label
            OnClick = Some onClick }

    /// Create a row button with a `TextSource` label and optional click handler.
    let createText (label: TextSource) (onClick: (Row -> Action<'Msg>) option) : RowButton<'Msg> =
        { Defaults.buttonGroupItem<'Msg> with
            Label = label
            OnClick = onClick }

    /// Create a declarative wire-pure row button with no click closure.
    let declarative (label: TextSource) : RowButton<'Msg> =
        { Defaults.buttonGroupItem<'Msg> with
            Label = label }

    /// Show this button only on rows where `row[field]` is boolean `true`.
    let whenTrue (field: string) (button: RowButton<'Msg>) : RowButton<'Msg> =
        { button with
            WhenField = Some field
            WhenEquals = None }

    /// Show this button only on rows where `row[field]` is non-empty and its scalar string equals `expected`.
    let whenEquals (field: string) (expected: string) (button: RowButton<'Msg>) : RowButton<'Msg> =
        { button with
            WhenField = Some field
            WhenEquals = Some expected }

    /// Disable this button (native HTML `disabled` + click suppression) when `row[field]` is boolean `true`.
    let disabledBy (field: string) (button: RowButton<'Msg>) : RowButton<'Msg> =
        { button with
            DisabledField = Some field }

    /// Override this button's label when `row[field]` is a non-empty string.
    let labelBy (field: string) (button: RowButton<'Msg>) : RowButton<'Msg> = { button with LabelField = Some field }

// ─── Static-table columns (Phase 2473) ──────────────────────────────────────

/// The columns of a static read-only table (`Fuaran.tableWithColumns`). A static
/// cell is authored text, so these columns carry no accessor and no format: each
/// names its `field` (the key its cells answer to in the row record) and how its
/// cells draw. They are tree-level `ColumnErased` values, so a table built with
/// them encodes and decodes as it renders.
module TableColumn =
    let private ofKind (field: string) (kind: CellKindErased<'Msg>) : ColumnErased<'Msg> =
        { Label = field
          Field = Some field
          Value = None
          Sortable = None
          Editable = None
          Format = CellFormat.None
          Kind = kind
          Width = ColumnWidth.Auto }

    /// A column whose cells are plain text — the shape every cell had before
    /// columns were declared. Declare it to give a toned column's pill a field to
    /// key on, or to keep positions aligned ahead of a toned column.
    let text (field: string) : ColumnErased<'Msg> = ofKind field CellKindErased.Text

    /// A column whose cells draw as toned pills: each cell keeps its own text and
    /// takes the tone `toneMap` gives its value, `defaultTone` otherwise. A static
    /// table's values are literals, so the map can name every one of them — a
    /// change column maps each rise to `Success` and each fall to `Critical`.
    let tonedPill (field: string) (toneMap: Map<string, ToneVariant>) (defaultTone: ToneVariant) : ColumnErased<'Msg> =
        ofKind field (CellKindErased.TonedPill(field, toneMap, defaultTone))

// ─── Grid column rules that follow the cell kind (Phase 1909) ───────────────

/// What a tree-level grid column's CELL KIND says about its `field`. One home
/// for the rule, read by the pre-emit validator, the first-party and AG-Grid
/// renderer legs, and the row sorter alike, so no two of them can disagree
/// about which columns sort and export.
[<RequireQualifiedAccess>]
module GridColumn =
    /// An ACTION column: its cell kind is `Button` or `ButtonGroup`. Such a cell
    /// draws a fixed label and hands the whole row to its handler, so it never
    /// displays the column's `field` — the operator ruling (2026-09-28) is that
    /// an action column carries no `field` at all. A pre-existing tree that
    /// still declares one keeps rendering; sort and export ignore it.
    let isAction (col: ColumnErased<'Msg>) : bool =
        match col.Kind with
        | CellKindErased.Button _
        | CellKindErased.ButtonGroup _ -> true
        | _ -> false

    /// The field the column's DATA is read through — what sort and export key
    /// off. `None` on an action column whatever it declares, and on a column
    /// that declares no field.
    let dataField (col: ColumnErased<'Msg>) : string option =
        if isAction col then None else col.Field

// ─── Drawing style helpers (Phase 877) ───────────────────────────────────────

/// Authoring helpers over `DrawStyle`. The record-with idiom
/// (`{ Defaults.drawStyle with … }`) stays the general surface; these exist for
/// the fields that carry a *discipline* a bare record update would let an author
/// skip.
[<RequireQualifiedAccess>]
module drawStyle =
    /// Round-half-up to 2 dp — the same deterministic rule the chart lowering
    /// applies to coordinates, restated here so the language tier does not
    /// depend on `Fuaran.UI.Charts`. Avoids banker's rounding and
    /// platform float-print divergence, so every host reads the same bytes.
    let private r2 (x: float) : float = floor (x * 100.0 + 0.5) / 100.0

    /// Phase 877 — rotate a `Label`'s text by `degrees` CLOCKWISE about the
    /// label's own anchor point, applying the canonical 2-dp rounding.
    ///
    /// Rounding is an AUTHORING discipline, not a codec rule: the wire carries
    /// the value as authored and no host re-rounds on decode, so byte-parity
    /// across the five conformant hosts needs no shared rounding implementation.
    /// Rotating through this constructor is what keeps an emitted angle from
    /// carrying float noise (`29.999999999999996`) that would differ per host's
    /// shortest-round-trip printer.
    ///
    /// A non-finite angle is dropped rather than encoded — NaN / ±∞ have no
    /// canonical wire form here, and an unrotated label is the honest fallback.
    ///
    ///   Defaults.drawStyle |> drawStyle.rotate -30.0
    let rotate (degrees: float) (style: DrawStyle) : DrawStyle =
        if System.Double.IsNaN degrees || System.Double.IsInfinity degrees then
            { style with Rotation = None }
        else
            { style with
                Rotation = Some(r2 degrees) }

    /// Clear any rotation — the upright default. Encodes nothing (rule 4).
    let upright (style: DrawStyle) : DrawStyle = { style with Rotation = None }

    /// Phase 883 — give a shape a hover-readable value: the renderer emits it
    /// as an SVG `&lt;title&gt;` child of the shape's own element, which is both
    /// the native browser tooltip and the element's accessible name. No script,
    /// so it works in a static SSR page and under a screen reader alike.
    ///
    /// Applies to EVERY shape, not just `Label` — a tip is for the marks a
    /// reader hovers (a bar, a wedge, a point). An EMPTY tip is dropped rather
    /// than encoded: an empty `&lt;title&gt;` suppresses the tooltip AND
    /// overrides the accessible name with nothing, which is strictly worse than
    /// having no title at all.
    ///
    ///   Defaults.drawStyle |> drawStyle.tip "Revenue · Q1 · 1,234"
    let tip (text: string) (style: DrawStyle) : DrawStyle =
        if System.String.IsNullOrEmpty text then
            { style with Tip = None }
        else
            { style with
                Tip = Some(TextSource.Literal text) }

    /// The `TextSource` form of `tip`, for a bound or i18n readout.
    let tipFrom (text: TextSource) (style: DrawStyle) : DrawStyle = { style with Tip = Some text }

    /// Clear any tip — the untipped default. Encodes nothing (rule 4), so the
    /// shape keeps its self-closing element.
    let untipped (style: DrawStyle) : DrawStyle = { style with Tip = None }

// ─── Components — the `Fuaran.X` author surface ──────────────────────────────

module Fact =
    /// Phase 2535 — the reference naming the Fact a `Fact` node's figure cites:
    /// `Fuaran.fact "id" "Revenue" "£412k" |> Fact.withReference factId`. Opaque to the language
    /// (WIRE_FORMAT.md §3.6.31). Any other kind is a programming error, not a figure to leave
    /// uncited in silence.
    let withReference (reference: string) (node: Node<'Msg>) : Node<'Msg> =
        match node.Kind with
        | NodeKind.Fact spec ->
            { node with
                Kind = NodeKind.Fact { spec with Reference = Some reference } }
        | other -> invalidArg (nameof node) $"Fact.withReference needs a Fact node, not {Kind.name other}"

module Markdown =
    /// Phase 2591 — a figure a `Markdown` text cites, placed by a `cite:<name>` link:
    /// `Fuaran.markdown "m" "Revenue was [£412k](cite:rev)." |> Markdown.withCitation "rev" factId None`.
    /// The label says what the figure is, for a screen reader. Any other kind is a
    /// programming error, as for `Fact.withReference`.
    let withCitation (name: string) (reference: string) (label: string option) (node: Node<'Msg>) : Node<'Msg> =
        match node.Kind with
        | NodeKind.Markdown spec ->
            let citation: MarkdownCitation =
                { Name = name
                  Reference = reference
                  Label = label |> Option.map TextSource.Literal }

            { node with
                Kind =
                    NodeKind.Markdown
                        { spec with
                            Citations = spec.Citations @ [ citation ] } }
        | other -> invalidArg (nameof node) $"Markdown.withCitation needs a Markdown node, not {Kind.name other}"

module Table =
    /// Phase 2592 — what decode refuses of a table's citations, refused where the table is
    /// built: a coordinate naming no cell, or two citations for one cell. A bad citation
    /// otherwise reaches no reader in-process and is a decode refusal on the wire.
    let requireCitations (rows: TextSource list list) (citations: TableCitation list) : unit =
        for c in citations do
            let inRange =
                c.Row >= 0
                && c.Row < List.length rows
                && c.Column >= 0
                && c.Column < List.length (List.item c.Row rows)

            if not inRange then
                invalidArg (nameof citations) $"a table citation names no cell: row {c.Row}, column {c.Column}"

        match
            citations
            |> List.countBy (fun c -> c.Row, c.Column)
            |> List.tryFind (fun (_, n) -> n > 1)
        with
        | Some((row, column), _) ->
            invalidArg (nameof citations) $"two table citations name one cell: row {row}, column {column}"
        | None -> ()

    /// Phase 2549 (D105) — what decode refuses of a static table's `rowAction`:
    /// when present, it carries exactly one `RowAction` per row in `rows`.
    let requireRowActions (rows: TextSource list list) (rowAction: RowAction<'Msg> list option) : unit =
        match rowAction with
        | None -> ()
        | Some actions ->
            if List.length actions <> List.length rows then
                invalidArg
                    (nameof rowAction)
                    $"a static table's rowAction list must have one entry per row (got {List.length actions} for {List.length rows} rows)"

    /// Phase 2592 — a static table's cell cites its figure:
    /// `Fuaran.table "t" spec |> Table.withCitation 0 1 factId (Some "Q3 revenue")`. Row and
    /// column are zero-based into its rows, and the cell's text stays as the rows hold it. The
    /// label says what the figure is, for a screen reader, and is never printed. Anything but a
    /// static table, or a coordinate naming no cell, is a programming error.
    let withCitation
        (row: int)
        (column: int)
        (reference: string)
        (label: string option)
        (node: Node<'Msg>)
        : Node<'Msg> =
        match node.Kind with
        | NodeKind.DataGrid({ StaticRows = Some sr } as grid) ->
            let citation: TableCitation =
                { Column = column
                  Label = label |> Option.map TextSource.Literal
                  Reference = reference
                  Row = row }

            let citations = sr.Citations @ [ citation ]
            requireCitations sr.Rows citations

            { node with
                Kind =
                    NodeKind.DataGrid
                        { grid with
                            StaticRows = Some { sr with Citations = citations } } }
        | other -> invalidArg (nameof node) $"Table.withCitation needs a static table, not {Kind.name other}"

/// Phase 3341 (D118) — smart constructors and modifiers for `ButtonMenuItem<'Msg>`
/// and `ButtonSpec.Menu`.
[<RequireQualifiedAccess>]
module ButtonMenuItem =
    /// Create a menu item with a literal label and an `Action` routed through `CanDispatch`.
    let create (label: string) (action: Action<'Msg>) : ButtonMenuItem<'Msg> =
        { Defaults.buttonMenuItem<'Msg> with
            Label = TextSource.Literal label
            Action = action }

    /// Create a menu item with a `TextSource` label and an `Action` routed through `CanDispatch`.
    let createText (label: TextSource) (action: Action<'Msg>) : ButtonMenuItem<'Msg> =
        { Defaults.buttonMenuItem<'Msg> with
            Label = label
            Action = action }

    /// Attach a leading icon identifier to this menu item.
    let withIcon (icon: string) (item: ButtonMenuItem<'Msg>) : ButtonMenuItem<'Msg> = { item with Icon = Some icon }

    /// Set whether this individual menu item is disabled (`disabled` + `aria-disabled="true"`).
    let withDisabled (disabled: bool) (item: ButtonMenuItem<'Msg>) : ButtonMenuItem<'Msg> =
        { item with Disabled = disabled }

    /// Set the semantic `ToneVariant` of this menu item (e.g. `ToneVariant.Critical`).
    let withTone (tone: ToneVariant) (item: ButtonMenuItem<'Msg>) : ButtonMenuItem<'Msg> = { item with Tone = tone }

/// Phase 3341 (D118) — composable modifiers for `NodeKind.Button`.
[<RequireQualifiedAccess>]
module Button =
    /// Attach a bounded secondary action `menu` to a `Button` node (`OnClick` preserved for split-button mode).
    let withMenu (items: ButtonMenuItem<'Msg> list) (node: Node<'Msg>) : Node<'Msg> =
        match node.Kind with
        | NodeKind.Button spec ->
            { node with
                Kind = NodeKind.Button { spec with Menu = items } }
        | _ -> node

module Fuaran =
    let private buildNode (id: string) (kind: NodeKind<'Msg>) (accessibility: Accessibility option) : Node<'Msg> =
        // `State = None` / `Style = None` since the swap — the canonical
        // empty-state / default-style envelope (the encoder omits both, exactly
        // as it omitted the old always-present empty/default records).
        { Id = id
          Kind = kind
          State = Option.None
          Style = Option.None
          Accessibility = accessibility
          Motion = Defaults.Motion.none
          Fallback = None
          ExtraAttributes = Option.None
          KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
          Tooltip = Option.None
          Visible = Option.None }

    // ─── Layout ─────────────────────────────────────────────────────────

    /// The unified container smart-ctor (Phase 390). `Stack` / `GridLayout` /
    /// `Dashboard` / `Card` are `Box`-emitting convenience surfaces over this.
    let box (id: string) (spec: BoxSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.Box(spec)) Defaults.Accessibility.none

    /// Phase 2055 — the one `Box` builder every convenience surface below
    /// lowers through. It starts from `Defaults.box`, so a new `BoxSpec` field
    /// is defaulted in `Defaults` and nowhere here. A convenience surface sets
    /// no print break (Phase 1473): an author who wants one builds the `Box`
    /// directly, or sets the field with record-with syntax.
    let private boxed
        (id: string)
        (layout: BoxLayout)
        (role: BoxRole)
        (heading: TextSource option)
        (children: Node<'Msg> list)
        (accessibility: Accessibility option)
        : Node<'Msg> =
        buildNode
            id
            (NodeKind.Box(
                { Defaults.box with
                    Layout = layout
                    Role = role
                    Heading = heading
                    Children = children }
            ))
            accessibility

    // The retired-kind convenience records are obsolete (Phase 2055); the
    // constructors that take them are not, and name the type in their own
    // signatures, so the warning is scoped off for exactly them.
    #nowarn "44"

    let dashboard (id: string) (spec: DashboardSpec<'Msg>) : Node<'Msg> =
        boxed id BoxLayout.Auto BoxRole.Section Option.None spec.Children Defaults.Accessibility.dashboard

    /// A semantic `<section>` container (`BoxRole.Section`, `BoxLayout.Auto`), leaving
    /// `Style` at `Auto` (`SurfaceRole.Auto`, `Appearance.Auto`).
    let section (id: string) (children: Node<'Msg> list) : Node<'Msg> =
        boxed id BoxLayout.Auto BoxRole.Section Option.None children Defaults.Accessibility.none

    let stack (id: string) (spec: StackSpec<'Msg>) : Node<'Msg> =
        boxed
            id
            (BoxLayout.Flex(spec.Orientation, spec.Wrap, Option.None))
            BoxRole.Group
            Option.None
            spec.Children
            Defaults.Accessibility.none

    let gridLayout (id: string) (spec: GridLayoutSpec<'Msg>) : Node<'Msg> =
        boxed
            id
            (BoxLayout.Grid(spec.Cols, spec.TemplateColumns, Option.None))
            BoxRole.Group
            Option.None
            spec.Children
            Defaults.Accessibility.none

    /// Irregular-grid smart-ctor. Pre-populates the
    /// additive `GridLayoutSpec.TemplateColumns` with the supplied verbatim
    /// `grid-template-columns` string; the renderer short-circuits the
    /// `Cols`-based `repeat(N, 1fr)` emission when the field is `Some`.
    /// Use when the typed `Cols: int` shape can't express the required
    /// sizing function (irregular `1fr 2fr`, fixed-plus-flex
    /// `100px repeat(5, 1fr)`, content-driven `min-content max-content`,
    /// auto-fit `repeat(auto-fit, minmax(150px, 1fr))`). The plain
    /// `Fuaran.gridLayout` shape is unchanged for callers who don't need
    /// the escape.
    let gridLayoutTemplated (id: string) (templateColumns: string) (spec: GridLayoutSpec<'Msg>) : Node<'Msg> =
        gridLayout
            id
            { spec with
                TemplateColumns = Some templateColumns }

    /// Column-fill smart-ctor (Phase 1082) — the masonry hang. Children flow
    /// DOWN each column in turn instead of across each row, so children of
    /// unequal height pack without the whitespace a row-aligned grid leaves
    /// beneath its shorter cells. Use it for a picture wall of mixed
    /// portraits and landscapes; use `Fuaran.gridLayout` when the children are
    /// similarly proportioned or must be read in sequence (multi-column fill
    /// puts document order down each column, not across the page).
    let masonryLayout (id: string) (spec: MasonryLayoutSpec<'Msg>) : Node<'Msg> =
        boxed
            id
            (BoxLayout.Masonry(spec.Cols, Option.None))
            BoxRole.Group
            Option.None
            spec.Children
            Defaults.Accessibility.none

    let splitPanel (id: string) (spec: SplitPanelSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.SplitPanel(spec)) Defaults.Accessibility.none

    /// Phase 3342 (D119) — smart constructor for an interactive resizable and/or
    /// collapsible `SplitPanel` bound to `weightStateKey` and/or `collapsedStateKey`
    /// with optional `[minWeight, maxWeight]` bounds in `[0.05, 0.95]`.
    let splitPanelInteractive
        (id: string)
        (weight: float)
        (weightStateKey: string option)
        (collapsedStateKey: string option)
        (minWeight: float option)
        (maxWeight: float option)
        (children: Node<'Msg> list)
        : Node<'Msg> =
        splitPanel
            id
            { Children = children
              Weight = weight
              WeightStateKey = weightStateKey
              CollapsedStateKey = collapsedStateKey
              MinWeight = minWeight
              MaxWeight = maxWeight }

    let tabs (id: string) (spec: TabsSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.Tabs(spec)) Defaults.Accessibility.tabs

    /// Tabs smart-ctor for the typed-tag overlay entry
    /// point. Requires both `TabHeaders` and `TabTags` to be populated — the
    /// "I'm using the typed overlay" contract. The plain `Fuaran.tabs`
    /// remains for the existing integer-only authoring shape. Defects in the
    /// header/tag/child length triple surface as FUARAN047 / FUARAN048 at
    /// validation time; tag/binding-without-tags surfaces as FUARAN049.
    let tabsTagged (id: string) (spec: TabsSpec<'Msg>) : Node<'Msg> =
        match spec.TabHeaders, spec.TabTags with
        | Some _, Some _ -> buildNode id (NodeKind.Tabs(spec)) Defaults.Accessibility.tabs
        | _ ->
            failwith
                "Fuaran.tabsTagged requires both TabHeaders and TabTags to be populated; use Fuaran.tabs for the integer-indexed shape."

    let card (id: string) (spec: CardSpec<'Msg>) : Node<'Msg> =
        boxed
            id
            (BoxLayout.Flex(Orientation.Vertical, false, Option.None))
            BoxRole.Section
            spec.Heading
            spec.Children
            Defaults.Accessibility.card
        |> Node.withSurface SurfaceRole.Region
        |> Node.withAppearance Appearance.Outline

    #warnon "44"

    let stepper (id: string) (spec: StepperSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.Stepper(spec)) Defaults.Accessibility.none

    /// Feliz-parity additive: single-card-of-rows
    /// layout — typically wraps `Fuaran.labelValueRow` children. See
    /// `NodeKind.SummaryList` for when to reach for this instead of `Card`.
    let summaryList (id: string) (spec: SummaryListSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.SummaryList(spec)) Defaults.Accessibility.summaryList

    /// Typed accordion / collapsible layout.
    /// Renders as HTML-native `<details>` / `<summary>` with `aria-expanded`
    /// wired from the `Open` binding. Choose `Disclosure` over `Card` when
    /// the section's open/closed state is part of the user's interaction
    /// model (advanced settings, "Additional X" sub-form, FAQ entries);
    /// choose `Card` when the content is always visible.
    let disclosure (id: string) (spec: DisclosureSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.Disclosure(spec)) Defaults.Accessibility.disclosure

    /// Out-of-flow overlay dialog (Phase 289). Carries an `Open` binding, an
    /// optional heading, a `Dismissable` flag, an `OnDismiss` action, and a
    /// child subtree. Renders inline (no portal), positioned + z-indexed by
    /// CSS, with `role="dialog"` + `aria-modal` — SSR and CSR emit identical
    /// structure (no hydration mismatch). See the render-fidelity contract in
    /// docs/SSR.md.
    let modal (id: string) (spec: ModalSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.Modal(spec)) Defaults.Accessibility.modal

    /// Overflow / scroll container (Phase 289). `Orientation` selects the
    /// scroll axis; optional `MaxHeight` / `MaxWidth` (pixels) bound the
    /// viewport. Overflow + scrollbar render identically SSR↔CSR (pinned by
    /// the SSR-parity corpus).
    let scrollArea (id: string) (spec: ScrollAreaSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.ScrollArea(spec)) Defaults.Accessibility.scrollArea

    // ─── Display ────────────────────────────────────────────────────────

    let metric (id: string) (spec: MetricSpec) : Node<'Msg> =
        buildNode id (NodeKind.Metric(spec)) Defaults.Accessibility.metric

    /// Feliz-parity additive: typed heading
    /// constructor. Pair with `Node.withRole StyleRole.Eyebrow` / `Caption` /
    /// `Lede` for eyebrow / caption / lead shapes; the `<h{Level}>` tag is
    /// preserved across roles for screen-reader semantics.
    let heading (id: string) (spec: HeadingSpec) : Node<'Msg> =
        buildNode id (NodeKind.Heading(spec)) Defaults.Accessibility.none

    /// Feliz-parity additive: single-row
    /// label-left / value-right primitive. Consumed by `Fuaran.summaryList`
    /// children, but can stand alone (renderer treats it like a Metric for
    /// the resolution / state-slot dispatch — `OnLoading` / `OnError`
    /// honoured).
    let labelValueRow (id: string) (spec: LabelValueRowSpec) : Node<'Msg> =
        buildNode id (NodeKind.LabelValueRow(spec)) Defaults.Accessibility.none

    /// A labeled TEXT fact tile — the complementary kind to the numeric
    /// `Metric` / `LabelValueRow`. Positional 80% case:
    /// `Fuaran.fact "id" "Patient" "Alice Smith"`; compose with
    /// `Node.withTone` / `Node.withEmphasis` or `factSpec` for icon / help /
    /// reference.
    let fact (id: string) (label: string) (value: string) : Node<'Msg> =
        buildNode
            id
            (NodeKind.Fact(
                { Defaults.fact with
                    Label = TextSource.Literal label
                    Value = TextSource.Literal value }
            ))
            Defaults.Accessibility.none

    /// Record-form `Fact` (icon / help / reference); compose with
    /// `Node.withTone` / `Node.withEmphasis`.
    let factSpec (id: string) (spec: FactSpec) : Node<'Msg> =
        buildNode id (NodeKind.Fact(spec)) Defaults.Accessibility.none

    /// Crawlable hyperlink (Phase 139). Two-tier API per §4c: positional
    /// `Fuaran.link "id" "https://…" "Label"` for the static-href 80% case;
    /// the full record form via the `linkSpec` twin for bound hrefs / `rel` /
    /// `target` / `download`. Renders a real `<a href>` (SEO-crawlable,
    /// works with JavaScript disabled), distinct from `Fuaran.button` +
    /// `Action.Navigate` (the SPA client-routing gesture).
    let link (id: string) (href: string) (label: string) : Node<'Msg> =
        buildNode
            id
            (NodeKind.Link(
                { Defaults.link with
                    Href = Binding.Static(Some href)
                    Label = TextSource.Literal label }
            ))
            Defaults.Accessibility.none

    let linkSpec (id: string) (spec: LinkSpec) : Node<'Msg> =
        buildNode id (NodeKind.Link(spec)) Defaults.Accessibility.none

    /// Protected email link (Phase 812). A `mailto:` Link whose
    /// address the renderers must not emit in plaintext: SSR entity-encodes the
    /// href and label character-by-character (works without JavaScript, absent
    /// from the raw page source); CSR renders the real href post-hydration —
    /// the decoded DOM is identical. Positional 80% case:
    /// `Fuaran.emailLink "id" "user@example.com" "user@example.com"`; the full
    /// record form via `linkSpec` with `Protection = Some LinkProtection.Email`.
    let emailLink (id: string) (address: string) (label: string) : Node<'Msg> =
        buildNode
            id
            (NodeKind.Link(
                { Defaults.link with
                    Href = Binding.Static(Some("mailto:" + address))
                    Label = TextSource.Literal label
                    Protection = Some LinkProtection.Email }
            ))
            Defaults.Accessibility.none

    /// Standalone image (Phase 287). Two-tier API: positional
    /// `Fuaran.image "id" "https://…" "alt text"` for the static-src 80% case;
    /// the full record form via the `imageSpec` twin for bound srcs / Avatar
    /// variant. `src` is sanitised at render time; `alt` is the accessibility
    /// floor.
    let image (id: string) (src: string) (alt: string) : Node<'Msg> =
        buildNode
            id
            (NodeKind.Image(
                { Defaults.image with
                    Src = Binding.Static(Some src)
                    Alt = TextSource.Literal alt }
            ))
            Defaults.Accessibility.none

    let imageSpec (id: string) (spec: ImageSpec) : Node<'Msg> =
        buildNode id (NodeKind.Image(spec)) Defaults.Accessibility.none

    /// Media playback surface (Phase 1076). Positional
    /// `Fuaran.video "id" "/clip.mp4" "Studio walkthrough"` and
    /// `Fuaran.audio "id" "/talk.mp3" "Curator's commentary"` build the two
    /// variants with a transport, no loop, no autoplay and no poster; the
    /// `mediaSpec` twin takes the full record.
    ///
    /// The label is a REQUIRED positional argument on both, not an optional
    /// tail: it is the accessible name, there is no decorative case for a
    /// transport, and a smart constructor that let it be omitted would make the
    /// easiest thing to write the thing FUARAN108 refuses.
    let video (id: string) (src: string) (label: string) : Node<'Msg> =
        buildNode
            id
            (NodeKind.Media(
                { Defaults.media with
                    Src = Binding.Static(Some src)
                    Label = TextSource.Literal label
                    Kind = MediaKind.Video(false, Option.None) }
            ))
            Defaults.Accessibility.none

    let audio (id: string) (src: string) (label: string) : Node<'Msg> =
        buildNode
            id
            (NodeKind.Media(
                { Defaults.media with
                    Src = Binding.Static(Some src)
                    Label = TextSource.Literal label
                    Kind = MediaKind.Audio }
            ))
            Defaults.Accessibility.none

    let mediaSpec (id: string) (spec: MediaSpec) : Node<'Msg> =
        buildNode id (NodeKind.Media(spec)) Defaults.Accessibility.none

    /// Sandboxed third-party embed (Phase 1111). Positional
    /// `Fuaran.embed "id" "https://player.example/v/abc" "Studio walkthrough"`
    /// builds a frame with NO permissions granted and no reserved box; the
    /// `embedSpec` twin takes the full record.
    ///
    /// The title is a REQUIRED positional argument for `video`'s reason one kind
    /// over: it is the frame's accessible name, there is no decorative embed,
    /// and a constructor that let it be omitted would make the easiest thing to
    /// write the thing FUARAN115 refuses. Permissions are deliberately NOT a
    /// positional argument — the shortest call is the fully-sandboxed one, and a
    /// relaxation is something a caller reaches for `embedSpec` to state.
    let embed (id: string) (src: string) (title: string) : Node<'Msg> =
        buildNode
            id
            (NodeKind.Embed(
                { Defaults.embed with
                    Src = Option.Some(Binding.Static(Some src))
                    SrcDoc = Option.None
                    Title = TextSource.Literal title }
            ))
            Defaults.Accessibility.none

    /// Phase 3179 (D80) — an inline-HTML sandboxed embed (`<iframe sandbox="" srcdoc="...">`).
    /// Always fully sandboxed (`Permissions = []`); inline documents carry no external fetch URL.
    let embedHtml (id: string) (srcDoc: string) (title: string) : Node<'Msg> =
        buildNode
            id
            (NodeKind.Embed(
                { Defaults.embed with
                    Src = Option.None
                    SrcDoc = Option.Some srcDoc
                    Title = TextSource.Literal title }
            ))
            Defaults.Accessibility.none

    let embedSpec (id: string) (spec: EmbedSpec) : Node<'Msg> =
        buildNode id (NodeKind.Embed(spec)) Defaults.Accessibility.none

    /// Phase 3179 (D80) — attach container-scoped `--fuaran-*` CSS custom-property
    /// overrides onto a `Box` container; leaves non-`Box` nodes unchanged.
    /// An empty list clears any existing `ThemeScope`.
    let withThemeScope (overrides: (string * string) list) (node: Node<'Msg>) : Node<'Msg> =
        match node.Kind with
        | NodeKind.Box spec ->
            let scope =
                if List.isEmpty overrides then
                    None
                else
                    Some(Map.ofList overrides)

            { node with
                Kind = NodeKind.Box { spec with ThemeScope = scope } }
        | _ -> node

    /// Phase 3180 (D81) — attach bounded keyboard bindings (`KeyBinding list`)
    /// onto a focusable `Box` container; leaves non-`Box` nodes unchanged.
    let withKeyBindings (bindings: KeyBinding<'Msg> list) (node: Node<'Msg>) : Node<'Msg> =
        match node.Kind with
        | NodeKind.Box spec ->
            { node with
                Kind = NodeKind.Box { spec with KeyBindings = bindings } }
        | _ -> node

    /// Structured item list (Phase 287). Positional
    /// `Fuaran.list "id" [ "First"; "Second" ]` builds an unordered list of
    /// `Literal` items; the `listSpec` twin takes the full record (ordered
    /// lists, bound item text).
    let list (id: string) (items: string list) : Node<'Msg> =
        buildNode
            id
            (NodeKind.List(
                { Defaults.list with
                    Items = items |> List.map TextSource.Literal }
            ))
            Defaults.Accessibility.none

    let listSpec (id: string) (spec: ListSpec) : Node<'Msg> =
        buildNode id (NodeKind.List(spec)) Defaults.Accessibility.none

    /// Phase 1120 — a hierarchy the reader walks with one focus. `treeItem` is
    /// the row builder; `tree` takes the roots and names neither State key, so
    /// it renders a STATIC fully-expanded hierarchy — which is the honest
    /// reading of a document that asked for no toggle. `treeSpec` is the twin
    /// that takes the full record, and it is what a caller reaches for to name
    /// `expandedStateKey` / `selectionStateKey`: those keys ARE the
    /// affordances, so turning a tree interactive is naming one, never setting
    /// a flag.
    let treeItem (itemId: string) (label: string) (children: TreeItem list) : TreeItem =
        { Defaults.treeItem with
            Children = children
            Id = itemId
            Label = TextSource.Literal label }

    let tree (id: string) (items: TreeItem list) : Node<'Msg> =
        buildNode id (NodeKind.Tree({ Defaults.tree with Items = items })) Defaults.Accessibility.none

    let treeSpec (id: string) (spec: TreeSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.Tree(spec)) Defaults.Accessibility.none

    /// A horizontal divider rule (`NodeKind.Divider` with default `DividerSpec`).
    let divider (id: string) : Node<'Msg> =
        buildNode id (NodeKind.Divider(Defaults.divider)) Defaults.Accessibility.none

    /// A divider rule (`NodeKind.Divider`) built from an explicit `DividerSpec`.
    let dividerSpec (id: string) (spec: DividerSpec) : Node<'Msg> =
        buildNode id (NodeKind.Divider(spec)) Defaults.Accessibility.none

    /// Transient notification surface (Phase 289). The declarative, in-tree,
    /// SSR-rendered counterpart to `Action.Notify`. Renders inline (no portal)
    /// with `role="status"` + `aria-live` — see the overlay render-fidelity
    /// contract in docs/SSR.md.
    let toast (id: string) (spec: ToastSpec) : Node<'Msg> =
        buildNode id (NodeKind.Toast(spec)) Defaults.Accessibility.toast

    /// First-class code display (Phase 290). Positional
    /// `Fuaran.codeBlock "id" "fsharp" "let x = 1"` for the language+code 80%
    /// case; the `codeBlockSpec` twin takes the full record (line numbers,
    /// highlight ranges, copy toggle). Renders a deterministic `<pre><code>`
    /// (HTML-escaped, no markdown library); highlighting is client-only.
    let codeBlock (id: string) (language: string) (code: string) : Node<'Msg> =
        buildNode
            id
            (NodeKind.CodeBlock(
                { Defaults.codeBlock with
                    Language = language
                    Code = code }
            ))
            Defaults.Accessibility.none

    let codeBlockSpec (id: string) (spec: CodeBlockSpec) : Node<'Msg> =
        buildNode id (NodeKind.CodeBlock(spec)) Defaults.Accessibility.none

    /// LaTeX math (Phase 293). `Fuaran.math "id" "x^2 + y^2 = z^2"` is a block
    /// equation; the `mathSpec` twin takes the full record (inline mode). The
    /// parity render is the deterministic escaped-source fallback; KaTeX is a
    /// client-only post-hydration enhancement.
    let math (id: string) (source: string) : Node<'Msg> =
        buildNode id (NodeKind.Math({ Defaults.math with Source = source })) Defaults.Accessibility.none

    let mathSpec (id: string) (spec: MathSpec) : Node<'Msg> =
        buildNode id (NodeKind.Math(spec)) Defaults.Accessibility.none

    /// Bounded, typed vector-graphics primitive (Phase 524) — the shared render
    /// target charts lower to and the substrate for maps/diagrams. Positional
    /// `Fuaran.drawing "id" viewBox shapes` for the 80% case (root style +
    /// title/desc default); the full record form via the `drawingSpec` twin.
    /// The closed `Shape` DU (`Group` / `Rectangle` / `Line` / `Polyline` /
    /// `Polygon` / `Curve` / `Circle` / `Ellipse` / `Label`) carries no raw SVG
    /// — the opposite of `custom`.
    let drawing (id: string) (viewBox: ViewBox) (shapes: Shape list) : Node<'Msg> =
        buildNode
            id
            (NodeKind.Drawing(
                { Defaults.drawing with
                    ViewBox = viewBox
                    Shapes = shapes }
            ))
            Defaults.Accessibility.none

    let drawingSpec (id: string) (spec: DrawingSpec) : Node<'Msg> =
        buildNode id (NodeKind.Drawing(spec)) Defaults.Accessibility.none

    /// Phase 3076 — construct a `DrawingAxisBinding` targeting `stateKey` with
    /// all optional fields at their defaults; refine with record update syntax.
    let drawingAxis (stateKey: string) : DrawingAxisBinding = Defaults.drawingAxisBinding stateKey

    /// Phase 3076 — attach declarative 2D surface manipulation to a `Drawing`
    /// node; leaves any other node kind unchanged.
    let withManipulation (manipulation: DrawingManipulation) (node: Node<'Msg>) : Node<'Msg> =
        match node.Kind with
        | NodeKind.Drawing spec ->
            { node with
                Kind =
                    NodeKind.Drawing
                        { spec with
                            Manipulation = Some manipulation } }
        | _ -> node

    /// Phase 3077 — construct a `DrawingHandle` with `id` and literal `label`,
    /// binding `xStateKey` and/or `yStateKey` (at least one must be `Some`).
    let drawingHandle
        (id: string)
        (label: string)
        (xStateKey: string option)
        (yStateKey: string option)
        : DrawingHandle =
        { Defaults.drawingHandle id (TextSource.Literal label) with
            XStateKey = xStateKey
            YStateKey = yStateKey }

    /// Phase 3131 (D96) — a region of a `Choropleth` map, by the key a row names it by and
    /// its rings, each `x, y, x, y` with y running down. A ring inside another is a hole.
    let region (key: string) (outline: float list list) : ChartRegion =
        { Key = key
          Outline = outline
          Label = None
          LabelAt = None }

    /// Phase 3131 (D96) — a region's name as a reader is told it, written on the map with
    /// its middle at a point, where it fits there.
    let regionLabel (label: string) (x: float, y: float) (region: ChartRegion) : ChartRegion =
        { region with
            Label = Some(TextSource.Literal label)
            LabelAt = Some { X = x; Y = y } }

    /// Phase 2656 (D106) — one step-role declaration on a `Waterfall` chart (`ChartSpec.Steps`),
    /// associating the step's `xField` key with `Start`, `Delta`, `Subtotal`, or `Total`.
    let waterfallStep (key: string) (kind: WaterfallStepKind) : WaterfallStep = { Key = key; Kind = kind }

    /// Phase 3129 (D94) — a line across a chart that a reader may drag between `min` and
    /// `max`, resting at `value`; the number is held under `stateKey`.
    let movableLine (label: string) (stateKey: string) (min: float, max: float) (value: float) : ChartHandle =
        { Label = TextSource.Literal label
          Moves = ChartHandleMove.ReferenceLine(max, min, value)
          StateKey = stateKey
          Step = None }

    /// Phase 3129 (D94) — as `movableLine`, on a numeric x axis.
    let movableLineX (label: string) (stateKey: string) (min: float, max: float) (value: float) : ChartHandle =
        { Label = TextSource.Literal label
          Moves = ChartHandleMove.ReferenceLineX(max, min, value)
          StateKey = stateKey
          Step = None }

    /// Phase 3129 (D94) — a marker a reader may drag between two dates or instants,
    /// resting `at` one; the date is held under `stateKey` as text.
    let movableMarker (label: string) (stateKey: string) (min: string, max: string) (at: string) : ChartHandle =
        { Label = TextSource.Literal label
          Moves = ChartHandleMove.EventMarker(at, max, min)
          StateKey = stateKey
          Step = None }

    /// Phase 3129 (D94) — one plotted value a reader may drag between `min` and `max`: the
    /// bar's cap, the line's knot or the point of `series` at the x cell `x`.
    let movablePoint
        (label: string)
        (stateKey: string)
        (min: float, max: float)
        (series: string)
        (x: string)
        : ChartHandle =
        { Label = TextSource.Literal label
          Moves = ChartHandleMove.Point(max, min, series, x)
          StateKey = stateKey
          Step = None }

    /// Phase 3077 — attach declarative 2D draggable handles to a `Drawing`
    /// node; leaves any other node kind unchanged.
    let withHandles (handles: DrawingHandle list) (node: Node<'Msg>) : Node<'Msg> =
        match node.Kind with
        | NodeKind.Drawing spec ->
            { node with
                Kind = NodeKind.Drawing { spec with Handles = handles } }
        | _ -> node

    /// Two-tier API per §4c: positional text for the 80% case
    /// (`Fuaran.markdown "id" "body"`), full record form via the `markdownSpec`
    /// twin (`Fuaran.markdownSpec "id" { Defaults.markdown with Text = ... }`).
    let markdown (id: string) (body: string) : Node<'Msg> =
        buildNode
            id
            (NodeKind.Markdown(
                { Defaults.markdown with
                    Text = TextSource.Literal body }
            ))
            Defaults.Accessibility.none

    let markdownSpec (id: string) (spec: MarkdownSpec) : Node<'Msg> =
        buildNode id (NodeKind.Markdown(spec)) Defaults.Accessibility.none

    /// Phase 2536 — running text exactly as written: escaped into one inline container,
    /// never parsed, so `*`, `_`, `<` and `[` read literally and no escape helper is
    /// needed (`Fuaran.text "id" "Revenue rose 4%"`). Reach for `markdown` only when the
    /// text carries formatting; `textSpec` is the record-form twin.
    let text (id: string) (body: string) : Node<'Msg> =
        buildNode
            id
            (NodeKind.Text(
                { Defaults.text with
                    Text = TextSource.Literal body }
            ))
            Defaults.Accessibility.none

    let textSpec (id: string) (spec: TextSpec) : Node<'Msg> =
        buildNode id (NodeKind.Text(spec)) Defaults.Accessibility.none

    let callout (id: string) (spec: CalloutSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.Callout(spec)) Defaults.Accessibility.callout

    let progress (id: string) (spec: ProgressSpec) : Node<'Msg> =
        buildNode id (NodeKind.Progress(spec)) Defaults.Accessibility.progress

    /// `Badge` and `Sparkline` had no smart constructor while every other
    /// `NodeKind` did — a §11 step-6 omission, which left callers building them
    /// from bare `Node` records and so re-deciding the envelope
    /// (`State` / `Style` / `Motion` / `Accessibility`) by hand each time. Both
    /// take the shape every sibling display kind takes, with
    /// `Defaults.Accessibility.none` for the same reason `markdown` / `skeleton`
    /// / `icon` do: neither kind carries an a11y contract of its own beyond what
    /// the renderer emits.
    let badge (id: string) (spec: BadgeSpec) : Node<'Msg> =
        buildNode id (NodeKind.Badge(spec)) Defaults.Accessibility.none

    let sparkline (id: string) (spec: SparklineSpec) : Node<'Msg> =
        buildNode id (NodeKind.Sparkline(spec)) Defaults.Accessibility.none

    let skeleton (id: string) (rows: int) : Node<'Msg> =
        buildNode id (NodeKind.Skeleton({ Defaults.skeleton with Rows = rows })) Defaults.Accessibility.none

    /// Phase 821 — the standalone icon-only display kind, decorative form
    /// (`Label = None` → `aria-hidden`). Full record form via `iconSpec`.
    let icon (id: string) (name: string) : Node<'Msg> =
        buildNode id (NodeKind.Icon({ Defaults.icon with Icon = name })) Defaults.Accessibility.none

    let iconSpec (id: string) (spec: IconSpec) : Node<'Msg> =
        buildNode id (NodeKind.Icon(spec)) Defaults.Accessibility.none

    // ─── Input ──────────────────────────────────────────────────────────

    let button (id: string) (spec: ButtonSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.Button(spec)) Defaults.Accessibility.button

    /// Phase 3341 (D118) — pure secondary action-menu button (`OnClick = None`,
    /// `Menu = items`). Renders a single menu-trigger button opening `items`.
    let menuButton (id: string) (label: string) (items: ButtonMenuItem<'Msg> list) : Node<'Msg> =
        button
            id
            { Defaults.button<'Msg> with
                Label = TextSource.Literal label
                OnClick = Option.None
                Menu = items }

    /// Phase 3341 (D118) — split primary-plus-chevron button (`OnClick = Some onClick`,
    /// `Menu = items`). Renders the primary action button paired with a chevron trigger.
    let splitButton
        (id: string)
        (label: string)
        (onClick: Action<'Msg>)
        (items: ButtonMenuItem<'Msg> list)
        : Node<'Msg> =
        button
            id
            { Defaults.button<'Msg> with
                Label = TextSource.Literal label
                OnClick = Some onClick
                Menu = items }

    /// Phase 2538 (D104) — standalone boolean toggle outside a `Form` or
    /// `Filters`. Defaults to `ToggleAppearance.Switch` (`role="switch"`).
    let toggle (id: string) (spec: ToggleSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.Toggle(spec)) Defaults.Accessibility.none

    /// Phase 2538 (D104) — standalone checkbox outside a `Form` or `Filters`
    /// (`NodeKind.Toggle` with `Appearance = ToggleAppearance.Checkbox`, native
    /// checkbox role).
    let checkbox (id: string) (spec: ToggleSpec<'Msg>) : Node<'Msg> =
        buildNode
            id
            (NodeKind.Toggle(
                { spec with
                    Appearance = ToggleAppearance.Checkbox }
            ))
            Defaults.Accessibility.none

    /// Ergonomic `Primary` button constructor (Phase 3160, D79): sets
    /// `Tone = ToneVariant.Brand` and `Appearance = Appearance.Solid` on
    /// `Node.Style`.
    let primaryButton (id: string) (spec: ButtonSpec<'Msg>) : Node<'Msg> =
        button id spec
        |> Node.withTone ToneVariant.Brand
        |> Node.withAppearance Appearance.Solid

    /// Ergonomic `Secondary` button constructor (Phase 3160, D79): sets
    /// `Appearance = Appearance.Outline` on `Node.Style`.
    let secondaryButton (id: string) (spec: ButtonSpec<'Msg>) : Node<'Msg> =
        button id spec |> Node.withAppearance Appearance.Outline

    /// Ergonomic `Tertiary` button constructor (Phase 3160, D79): sets
    /// `Tone = ToneVariant.Brand` and `Appearance = Appearance.Plain` on
    /// `Node.Style`.
    let tertiaryButton (id: string) (spec: ButtonSpec<'Msg>) : Node<'Msg> =
        button id spec
        |> Node.withTone ToneVariant.Brand
        |> Node.withAppearance Appearance.Plain

    /// Ergonomic `Destructive` button constructor (Phase 3160, D79): sets
    /// `Tone = ToneVariant.Critical` and `Appearance = Appearance.Solid` on
    /// `Node.Style`.
    let destructiveButton (id: string) (spec: ButtonSpec<'Msg>) : Node<'Msg> =
        button id spec
        |> Node.withTone ToneVariant.Critical
        |> Node.withAppearance Appearance.Solid

    /// A `Select`. Phase 1962 — the constructor enforces the single/multi
    /// `value` rule the record type cannot state: a multi-select
    /// (`Multiple = true`) carries `Values` and NO `Value`, so a `Value`
    /// handed to it is dropped; a single-select always carries `Value`, so an
    /// absent one becomes the empty `Static` ("no selection"). Either way the
    /// node encodes to the canonical wire (WIRE_FORMAT §3.2, Phase 291).
    let select (id: string) (spec: SelectSpec<'Msg>) : Node<'Msg> =
        let spec =
            match spec.Multiple, spec.Value with
            | true, Some _ -> { spec with Value = None }
            | true, None -> spec
            | _, None ->
                { spec with
                    Value = Some(Binding.Static None) }
            | _, Some _ -> spec

        buildNode id (NodeKind.Select(spec)) Defaults.Accessibility.select

    /// Multi-select (Phase 291). Sets `Multiple = true` and wires the
    /// list-valued selection (`Values` / `OnChangeMulti`); the single-value
    /// `Value` is absent (Phase 1962 — a multi-select carries `values` and no
    /// `value` on the wire) and `OnChange` is left at its default.
    /// Renders a `<select multiple>`. Author passes the option `Source`, the
    /// selected-`Values` binding, and an `onChange` over the value list.
    let multiSelect
        (id: string)
        (label: TextSource)
        (source: Binding<SelectOption list>)
        (values: Binding<string list>)
        (onChange: string list -> Action<'Msg>)
        : Node<'Msg> =
        buildNode
            id
            (NodeKind.Select(
                { Defaults.select with
                    Label = label
                    Source = source
                    Value = None
                    Multiple = true
                    Values = Some values
                    OnChangeMulti = Some onChange }
            ))
            Defaults.Accessibility.select

    let form (id: string) (spec: FormSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.Form(spec)) Defaults.Accessibility.form

    let filters (id: string) (specs: FilterSpec<'Msg> list) : Node<'Msg> =
        // The generated case carries a `FiltersSpec` record — the public
        // list-taking signature is unchanged; the list is wrapped here.
        buildNode id (NodeKind.Filters({ Items = specs })) Defaults.Accessibility.none

    let fileUpload (id: string) (spec: FileUploadSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.FileUpload(spec)) Defaults.Accessibility.fileUpload

    // ─── Visualisation ──────────────────────────────────────────────────

    let chart (id: string) (spec: ChartSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.Chart(spec)) Defaults.Accessibility.chart

    /// Phase 393 — a static read-only table. Lowers into the `StaticRows` mode of
    /// `NodeKind.DataGrid` (one tabular kind); the renderer emits semantic `<table>`
    /// markup from the `TextSource` cells. `OnRowClick` on the retired `TableSpec`
    /// was host-only and is not carried (the mode is non-interactive).
    ///
    /// Phase 801 — `spec.Sortable` / `spec.DefaultSort` ride through to the
    /// `StaticRows` payload verbatim. Both `None` (the `Defaults.table` shape)
    /// emits the pre-801 wire byte-for-byte.
    let table (id: string) (spec: TableSpec<'Msg>) : Node<'Msg> =
        Table.requireCitations spec.Rows spec.Citations
        Table.requireRowActions spec.Rows spec.RowAction

        // `StaticRows` cells are `TextSource` (stage 4b closed the transient
        // string-narrowing at the IDL seam) — `Bound` / `I18n` cells ride
        // through unchanged, exactly as the retired hand shape carried them.
        let staticGrid: GridSpec<'Msg> =
            { Defaults.dataGrid with
                // Phase 1647 — `Some []`, not `None`. A static table holds its rows
                // in `StaticRows`, so its grid SOURCE carries nothing either way;
                // but the two spell that differently on the wire —
                // `{"$type":"Static"}` against `{"$type":"Static","value":[]}` —
                // and the corpus (`nodes/table-1.json`) and `@fuaran-ui/ops` both
                // say the second. This constructor said the first, so a table
                // authored through the F# facade did not encode like the corpus's
                // own table, and Phase 286's cross-host tour found the divergence
                // live at 0.70.0 rather than any test finding it: the fixture is
                // hand-built from the record and never went through here.
                //
                // The ENCODER was never wrong — it faithfully encoded two
                // different values. What was wrong is which value the facade
                // built. `Some []` is the empty collection; `None` is the absent
                // one, and absent is not what a static table's source is.
                Source = Binding.Static(Some [])
                // Every other slot is the seed's: a static table holds its rows in
                // the tree, so it has no key, no sort / page / edit / window state,
                // no transfer pair (Phase 1123), no print break (Phase 1473), no
                // export (Phase 1125) and no total (Phase 1892).
                StaticRows =
                    Some
                        { Citations = spec.Citations
                          DefaultSort = spec.DefaultSort
                          Headers = spec.Headers
                          RowAction = spec.RowAction
                          Rows = spec.Rows
                          Sortable = spec.Sortable } }

        buildNode id (NodeKind.DataGrid(staticGrid)) Defaults.Accessibility.table

    /// Phase 2473 — a static read-only table whose `columns` say how its cells
    /// render. The columns are POSITIONAL: `columns[j]` describes every row's cell
    /// `j`, and a static row reads as the record of each column's `field` to its
    /// cell's text. Build them with [[TableColumn.text]] and
    /// [[TableColumn.tonedPill]]; a toned column draws each cell as a pill in the
    /// tone its value maps to, with the cell's own text, so the distinction is a
    /// class plus text and never colour alone. The wire is the existing
    /// `DataGrid` carrying `columns` beside `staticRows`; `table id spec` is
    /// `tableWithColumns id [] spec`.
    let tableWithColumns (id: string) (columns: ColumnErased<'Msg> list) (spec: TableSpec<'Msg>) : Node<'Msg> =
        let node = table id spec

        match node.Kind with
        | NodeKind.DataGrid grid ->
            { node with
                Kind = NodeKind.DataGrid { grid with Columns = columns } }
        | _ -> node

    /// Phase 2474 — a static table whose rows can be SELECTED: `rowKeyField`
    /// names the declared column whose cell is each row's key. A row click then
    /// publishes the row — the record of each column's `field` to its cell's
    /// text — under `id`, so a `Binding.Selection` on `id` with a `field` reads
    /// that cell of the selected row: the master-detail drill over a table whose
    /// rows are literals. A `Selection` projecting `rowKeyField` with a
    /// `defaultValue` names the row selected before any click, and the server
    /// render marks it. The wire is the existing `DataGrid` carrying `columns`,
    /// `rowKeyField` and `staticRows`.
    let selectableTable
        (id: string)
        (rowKeyField: string)
        (columns: ColumnErased<'Msg> list)
        (spec: TableSpec<'Msg>)
        : Node<'Msg> =
        let node = tableWithColumns id columns spec

        match node.Kind with
        | NodeKind.DataGrid grid ->
            { node with
                Kind =
                    NodeKind.DataGrid
                        { grid with
                            RowKeyField = Some rowKeyField } }
        | _ -> node

    /// Phase 801 — the sort-intent shorthand over [[table]]: a static read-only
    /// table that declares it invites column sorting, with an optional initial
    /// order. `sortableTable id headers rows None` is the commonest shape; pass
    /// `Some { Column = 2; Direction = SortDirection.Desc }` to declare the table
    /// arrives sorted by its third column, descending.
    ///
    /// The declaration is intent, not behaviour: a host with no sorting
    /// affordance renders exactly the authored order, and the table is complete
    /// and readable without one.
    let sortableTable
        (id: string)
        (headers: TextSource list)
        (rows: TextSource list list)
        (defaultSort: DefaultSort option)
        : Node<'Msg> =
        table
            id
            { Defaults.table<'Msg> with
                Headers = headers
                Rows = rows
                Sortable = Some true
                DefaultSort = defaultSort }

    let map (id: string) (spec: MapSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.Map(spec)) Defaults.Accessibility.map

    /// Take a typed `GridSpecOf<'row,'Msg>` and the REQUIRED `toRow` projection
    /// (fuaran#665, operator decision 2026-07-31): every `'row` the source
    /// yields is projected to the wire-expressible `Row` at this boundary, so a
    /// Static/State rows payload survives canonical encoding instead of
    /// collapsing to `"<opaque>"`. `toRow` is deliberately not defaultable —
    /// the only candidate defaults silently produce empty rows or throw, and an
    /// optional obligation is how the erasure went invisible in the first
    /// place. A call site whose rows are already `Row`-shaped passes `id`.
    let grid (id: string) (toRow: 'row -> Row) (spec: GridSpecOf<'row, 'Msg>) : Node<'Msg> =
        let erased: GridSpec<'Msg> =
            { Source =
                match spec.Source with
                | Binding.Static rows -> Binding.Static(rows |> Option.map (Seq.map toRow))
                | Binding.Query(name, acc, dependsOn) ->
                    Binding.Query(name, (fun o -> acc o |> Seq.map toRow), dependsOn)
                | Binding.Filter(name, _) -> Binding.Filter(name, None)
                | Binding.Selection(nodeId, acc, dv, fld) ->
                    Binding.Selection(nodeId, (fun o -> acc o |> Seq.map toRow), dv |> Option.map (Seq.map toRow), fld)
                | Binding.State(key, dv) -> Binding.State(key, dv |> Option.map (Seq.map toRow))
                | Binding.Computed f -> Binding.Computed(fun ctx -> f ctx |> Seq.map toRow)
                // Phase 765 — `Now` yields the host-furnished instant, a scalar.
                // It is meaningless as a grid's row source, but the DU is
                // parameterised on 'T so the typechecker permits it here; map
                // the accessor through `toRow` for uniformity and let resolution
                // surface the cast, exactly as `I18n` does below.
                | Binding.Now(acc, grain) -> Binding.Now((fun ctx -> acc ctx |> Seq.map toRow), grain)
                // `Binding.I18n` is semantically for `Binding<string>`
                // bindings, but the DU is parameterised on 'T so the typechecker
                // allows it on a grid's `Binding<'row seq>` Source. Pass through —
                // resolution will throw at the cast site, surfacing the
                // mis-use loudly rather than producing an empty grid silently.
                | Binding.I18n(key, args) -> Binding.I18n(key, args)
                // `Binding.Local` is semantically for `FormFieldKind.Text`
                // / `FormFieldKind.Number` only — validator FUARAN044 rejects it
                // outside those Kinds. The DU permits it on a grid's `Binding<'row
                // seq>` Source at the type level; resolution falls through to the
                // InitialFrom binding, surfacing the mis-use as the underlying
                // source rather than swallowing it silently.
                | Binding.Local _ -> Binding.Static None
                // `Binding.Format` is semantically for `Binding<string>`
                // (the formatter returns a string). The DU is parameterised on
                // 'T so it type-checks on a grid's `Binding<'row seq>` Source;
                // pass through — resolution throws at the cast site,
                // surfacing the mis-use loudly (same posture as `Binding.I18n`).
                | Binding.Format(source, fmt, locale) -> Binding.Format(source, fmt, locale)
                // `Binding.Transform` produces `Row seq` rows directly (the Core
                // evaluator's `Map<string,obj>` output IS the `Row` shape); it is
                // 'T-agnostic, so re-wrap unchanged — `toRow` has nothing to do here.
                | Binding.Transform(source, pipeline, parameters) -> Binding.Transform(source, pipeline, parameters)
                // Fuaran-UI Phase 1534 — `Binding.Expr` yields ONE CELL, never
                // rows, so it is as meaningless on a grid's row source as `Now`
                // is above and is handled the same way: the DU is parameterised
                // on 'T, so re-wrap unchanged and let resolution surface the
                // cast loudly rather than silently rendering an empty grid.
                | Binding.Expr(expr, parameters) -> Binding.Expr(expr, parameters)
                // `Binding.Invoke` is 'T-agnostic (the resolved value is a host-produced `Deferred`);
                // re-wrap unchanged.
                | Binding.Invoke(capabilityId, args) -> Binding.Invoke(capabilityId, args)
              // The accessors are `Row`-typed on both sides since fuaran#665 —
              // no unbox wrapper survives.
              RowKey = Some spec.RowKey
              // Phase 1646 — `RowKeyField` has a typed-facade slot now, so it
              // passes through instead of being pinned off. `RowKey` above is
              // the closure OVERRIDE and is still always supplied; this is the
              // declarative floor beside it, and it is what FUARAN130 asks a
              // transferring grid to name.
              RowKeyField = spec.RowKeyField
              // Phases 861 / 862 / 863 (surfaced on the typed facade by Phase
              // 873): the declarative grid-behaviour slots pass through
              // unchanged. They are wire DECLARATIONS, not closures, so unlike
              // `Source` they need no `toRow` projection.
              SortStateKey = spec.SortStateKey
              PageSize = spec.PageSize
              PageStateKey = spec.PageStateKey
              DefaultSort = spec.DefaultSort
              EditStateKey = spec.EditStateKey
              EditOpKey = spec.EditOpKey
              // Phase 934's `reorderable` gained its typed-facade slot in Phase
              // 1646 — the §11-step-6 follow-up that shipped with 934 — so it
              // passes through rather than being pinned off.
              Reorderable = spec.Reorderable
              // Phase 1123 — the transfer pair has typed-facade slots too.
              TransferInKey = spec.TransferInKey
              TransferOutKey = spec.TransferOutKey
              // Phase 1473 — the print-break declarations DO have typed-facade
              // slots, so they pass through rather than being pinned off.
              KeepRowsTogether = spec.KeepRowsTogether
              RepeatHeader = spec.RepeatHeader
              // Phase 1125 — so does the export declaration.
              Exportable = spec.Exportable
              // Phase 1892 — and the row window with its declared total.
              WindowStateKey = spec.WindowStateKey
              RowTotal = spec.RowTotal
              ParentKeyField = spec.ParentKeyField
              ExpandedStateKey = spec.ExpandedStateKey
              Columns = spec.Columns |> List.map Column.erase
              OnRowClick = spec.OnRowClick
              Editable = spec.Editable
              StaticRows = None }

        buildNode id (NodeKind.DataGrid(erased)) Defaults.Accessibility.grid

    // ─── Custom — bounded escape ─────────────────────────────────────────
    //
    // Parity smart-ctor for the existing `NodeKind.Custom` escape hatch.
    // Authors who construct `NodeKind.Custom` directly stay supported;
    // `Fuaran.custom` is the recommended shape because it (a) routes
    // through the same `buildNode` defaults every other kind uses,
    // (b) keeps `contentHash` + `exposedNodeIds` explicit at the call
    // site (instead of buried in a positional 5-tuple), and (c) gives
    // the validator a stable lexical pattern to walk for the FUARAN053
    // / FUARAN054 / FUARAN055 rules.
    //
    // Cultural-posture: Custom is the language's last-resort escape.
    // Reach for `Fuaran.metric` / `Fuaran.card` / etc. first; reach for
    // `Fuaran.custom` only when the typed surface genuinely doesn't
    // reach. See `docs/AI_AUTHORING_GUIDE.md` § "Custom — the last-
    // resort bounded escape".
    let custom
        (id: string)
        (moduleId: string)
        (componentId: string)
        (props: Map<string, JVal>)
        (contentHash: ContentHash option)
        (exposedNodeIds: NodeId list)
        : Node<'Msg> =
        // The generated case carries a `CustomSpec` record; the public
        // signature is unchanged. `ExposedNodeIds` is `string list option`
        // since the swap — `[]` maps to `None` (the wire-omitted shape) and
        // the `NodeId` wrappers unwrap at this boundary.
        buildNode
            id
            (NodeKind.Custom(
                { ModuleId = moduleId
                  ComponentId = componentId
                  Props = props
                  ContentHash = contentHash
                  ExposedNodeIds =
                    match exposedNodeIds with
                    | [] -> Option.None
                    | ids -> Some(ids |> List.map (fun (NodeId s) -> s)) }
            ))
            Defaults.Accessibility.none

    // ─── ErrorBoundary — render-time graceful-degradation ───────────────
    //
    // AI-emittable shape for "render this fallback if the child subtree
    // throws during render". Pairs with the per-node render guard in
    // Render.fs: the guard is the always-on floor (one broken leaf renders
    // a fallback placeholder instead of blanking the page); the boundary
    // is the explicit, author-chosen wrapper. Author signals "I expect
    // this subtree may fail under some inputs" by wrapping it in
    // `Fuaran.errorBoundary`; the renderer routes through the fallback on
    // any throw inside the child subtree and emits a render-failure
    // telemetry event so the orchestrator learns its emission was
    // malformed and can self-correct.
    let errorBoundary (id: string) (spec: ErrorBoundarySpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.ErrorBoundary spec) Defaults.Accessibility.none

    // ─── Switch — state-bound conditional child (Phase 392) ─────────────
    //
    // Renders one of several child subtrees based on a reactive StateStore
    // key. `StateKey` names the key; `Cases` is an ordered list of
    // `(matchValue, child)` pairs; `Default` renders when no case matches.
    // The renderer resolves the state value's string form, renders the first
    // case whose `matchValue` equals it (first-match-wins), else `Default`.
    // State transitions arrive as ordinary typed `Action.SetState` actions
    // through the default-deny policy gate (FGP 3 — no new dispatch path); the
    // client re-renders the matching case on change, the server/SSR renders the
    // initial match. The kernel-power piece for conditional regions / wizard
    // panes / empty-state alternatives / mode toggles — compose over `Switch`
    // rather than proposing a new kind (see `docs/VOCABULARY.md` §1.2). See
    // `NodeKind.Switch` in `Types.fs`.
    let switch (id: string) (spec: SwitchSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.Switch spec) Defaults.Accessibility.none

    // ─── Fragment — reusable subtree primitive ──────────────────────────
    //
    // `fragmentDecl` declares a named reusable body that renders nothing
    // at the decl site — the body becomes visible only when a matching
    // `fragmentRef` expands it. `fragmentRef` expands the named decl
    // with interior `data-fuaran-node-id` values namespaced by the
    // ref's own id (`<refId>.<innerId>`) so multiple refs to the same
    // fragment produce DOM-unique addressable ids. See
    // `NodeKind.FragmentDecl` / `FragmentRef` in `Types.fs` for the
    // scoping + cycle-resolution rules; see `cookbook/` "Reusable
    // subtree" recipe (forthcoming) for canonical authoring shapes.
    let fragmentDecl (id: string) (spec: FragmentDeclSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.FragmentDecl spec) Defaults.Accessibility.none

    let fragmentRef (id: string) (name: string) : Node<'Msg> =
        // `Name` is a bare string on the generated spec; `Args = None` is the
        // name-only degenerate ref (≡ the old empty map, omitted on the wire).
        buildNode
            id
            (NodeKind.FragmentRef
                { Defaults.fragmentRef with
                    Name = name })
            Defaults.Accessibility.none

    // ─── Mount — isolation/embedding boundary (Phase 265, §4o) ──────────
    //
    // `mount` embeds an isolated guest subtree at this point: the guest
    // carries its own message space, scoped state + runtime, op-stream, and a
    // per-mount default-deny capability gate (iframe-like composition). The
    // guest's `'GuestMsg` lives *behind* the mount (resolved by the host
    // orchestration tier), reaching the host as an `Action<obj>` via
    // `MountSpec.OnBubble`. The guest's own render tree is produced host-side
    // by the guest loader from the scope — it is not carried in the spec. See
    // §4o + `NodeKind.Mount` in `Types.fs`. For the same-process case where a
    // guest and host share a typed `'Msg` family, prefer a typed `embed`
    // convenience (which lowers to a `Mount` via `Node.mapMsg`, Phase 268) over
    // a hand-built `Mount`. `guestOutChannel` builds the default OutOnly
    // channel; `MountSpec.Capabilities = []` is the default-deny posture.
    let mount (id: string) (spec: MountSpec<'Msg>) : Node<'Msg> =
        buildNode id (NodeKind.Mount spec) Defaults.Accessibility.none

    /// A default out-only guest channel (safe for untrusted guests) with no
    /// declared message shape. Compose with `{ guestOutChannel with … }` for a
    /// named shape or `TwoWay` direction.
    let guestOutChannel: GuestChannel =
        { Direction = ChannelDirection.OutOnly
          MessageShape = Option.None }
