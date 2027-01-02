module Fuaran.UI.JsonDecode.Tests.Fixtures

// Phase 1152 — `Action.Dispatch` carries the IDL's `inProcessOnly` marking, which
// the generator renders as `[<Obsolete(…, false)>]`: FS0044 at every mention, and
// an error under this repo's `TreatWarningsAsErrors`. File-scoped rather than
// per-declaration because the mentions sit INSIDE `testList` expressions, where a
// lexical directive cannot be placed — this is the tightest form the file can
// express. A suite is not an authoring surface: these uses exist to PIN the marked
// case's behaviour, which is the one use the marking is not addressed to.
#nowarn "44"

// ============================================================================
//  Round-trip fixture corpus.
//
//  Every fixture is a `Node<obj>` (storage-shape erasure target) so the
//  encoder-decoder round-trip stays type-compatible (`encodeNode` returns
//  a string regardless of 'Msg; `decodeNode` always returns `Node<obj>`).
//
//  Coverage gate. The fixtures here MUST cover every shipped NodeKind
//  case (and every Spec record under it). If a future phase ships a new
//  NodeKind / Spec, both this file and the round-trip suite update in
//  the same commit per the forward-coupling rule in JsonDecode.fs.
//  The current floor (5 NodeKind cases × N specs):
//   - Layout: Dashboard, Stack, Grid, SplitPanel, Tabs, Card, Stepper, SummaryList,
//     Disclosure
//   - Display: Heading, Markdown, Metric, Badge, Sparkline, Spacer, Callout,
//     Progress, Skeleton, LabelValueRow
//   - Input: Form (Text + Number + RangedNumber + Checkbox + Choice + TextArea
//     fields), Filters (TextFilter + ChoiceFilter), Button, FileUpload, Select
//   - Visualisation: Grid (one Text column), Chart (Line + xField + yFields),
//     Table (one header row + two body rows), Map (one MapMarker)
//   - Custom (single moduleId+componentId+props)
//   - Composite (Dashboard containing a Card containing a Metric — covers
//     the recursive Children path through layoutKindAppender)
// ============================================================================

#nowarn "3261"

open System
open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI
open Fuaran.UI.Ops.Types

// ─── The fixture registry (Phase 2066) ──────────────────────────────────────
//
// A fixture registers WHERE IT IS DECLARED: `[<NodeFixture "<description>">]` /
// `[<OpFixture "<id>">]` sits on the `let`, and `allNodes` / `allOps` at the
// foot of this file are derived from those attributes. Until Phase 2066 they
// were hand-kept list literals some 8,000 lines below the declarations, edited
// in step with them by hand — a fixture declared and not listed reached no
// corpus file and no test, and nothing said so.
//
// Order: declaration order (metadata order of the module's properties). The
// order carries no meaning downstream — the corpus manifest is written sorted by
// (kind, id) — but it is deterministic for one build, so two emits agree.

/// Registers the `Node<obj>` value it decorates as a node round-trip fixture.
/// `Label` is the corpus manifest's `description`.
[<AttributeUsage(AttributeTargets.Property ||| AttributeTargets.Field ||| AttributeTargets.Method)>]
type NodeFixtureAttribute(label: string) =
    inherit Attribute()
    member _.Label = label

/// Registers the `TreeOp<obj>` value it decorates as an op round-trip fixture.
/// `Label` is the fixture id and therefore the corpus filename.
[<AttributeUsage(AttributeTargets.Property ||| AttributeTargets.Field ||| AttributeTargets.Method)>]
type OpFixtureAttribute(label: string) =
    inherit Attribute()
    member _.Label = label

/// Every public value of this module carrying attribute `'A`, as `(label, value)`,
/// in declaration order. A decorated value of the wrong type is a defect in this
/// file, refused by name rather than skipped.
let private declared<'A, 'V when 'A :> Attribute> (label: 'A -> string) : (string * 'V) list =
    let moduleType =
        match typeof<NodeFixtureAttribute>.DeclaringType with
        | null -> failwith "Fixtures: the registry attribute has no declaring module"
        | t -> t

    moduleType.GetProperties(Reflection.BindingFlags.Public ||| Reflection.BindingFlags.Static)
    |> Array.sortBy _.MetadataToken
    |> Array.choose (fun p ->
        match Attribute.GetCustomAttribute(p, typeof<'A>) with
        | :? 'A as a ->
            match p.GetValue null with
            | :? 'V as v -> Some(label a, v)
            | null -> failwithf "Fixtures.%s carries %s but read back null" p.Name typeof<'A>.Name
            | other ->
                failwithf
                    "Fixtures.%s carries %s but is a %O, not a %s"
                    p.Name
                    typeof<'A>.Name
                    (other.GetType())
                    typeof<'V>.Name
        | _ -> None)
    |> List.ofArray

// ─── Shared default fragments ────────────────────────────────────────────

let private defaultStyle: SemanticStyle = Defaults.style

let private node (id: string) (kind: NodeKind<obj>) (accessibility: Accessibility option) : Node<obj> =
    // `State = None` / `Style = None` (Phase 692–694 swap): the pre-swap
    // required empty-state / default-style records were omitted by the encoder,
    // and omission is the `None` shape post-swap — byte-identical corpus.
    { Id = id
      Kind = kind
      State = None
      Style = None
      Accessibility = accessibility
      Motion = None
      Fallback = None
      ExtraAttributes = None
      KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
      Tooltip = None
      Visible = None }

/// Phase 695 — a sample child reused in two slots of one composite fixture needs
/// a distinct id in each: NodeIds are unique WITHIN a tree (`WIRE_FORMAT.md` §8),
/// and `PreEmitValidate` refuses a tree that repeats one. Sharing the node value
/// is still the point — only the identity varies.
let private withId (id: string) (n: Node<obj>) : Node<obj> = { n with Id = id }

// ─── Display fixtures ────────────────────────────────────────────────────

let private metricSpec: MetricSpec =
    { Defaults.metric with
        Label = TextSource.Literal "Revenue"
        Value = Binding.Static(Some 1234.5)
        Format = CellFormat.Currency("GBP", None, None)
        Trend = Some(Binding.Static(Some 0.07))
        TrendFormat = Some(CellFormat.Percent(Some 1, None))
        Icon = Some "trending-up"
        Subtext = Some(TextSource.Literal "vs last month") }

let private withBrandTone (n: Node<obj>) : Node<obj> =
    { n with
        Style =
            Some
                { defaultStyle with
                    Tone = ToneVariant.Brand } }

[<NodeFixture "Display/Metric">]
let metric: Node<obj> =
    node "metric-1" (NodeKind.Metric(metricSpec)) None |> withBrandTone

/// Phase 2490 — a figure carrying a locale: the designed `£412,380` a dashboard
/// shows, on the two numeric slots a dashboard uses most. A Metric's value and a
/// bound grid's revenue column each declare `Currency "GBP"` in `Explicit "en-GB"`,
/// so the `locale` member rides the wire beside `code`; the Metric's trend keeps a
/// locale-free `Percent`, pinning that the member is per figure and that its
/// absence is still the omitted form.
[<NodeFixture "Display/Metric + Visualisation/Grid (Phase 2490 — a figure carrying a locale: Currency GBP in en-GB on a Metric and a grid column)">]
let figureLocale: Node<obj> =
    let gbp = CellFormat.Currency("GBP", None, Some(LocaleSource.Explicit "en-GB"))

    let metricNode =
        node
            "figure-locale-metric"
            (NodeKind.Metric(
                { Defaults.metric with
                    Label = TextSource.Literal "Revenue"
                    Value = Binding.Static(Some 412380.0)
                    Format = gbp
                    Trend = Some(Binding.Static(Some 0.042))
                    TrendFormat = Some(CellFormat.Percent(Some 1, None)) }
            ))
            None

    let region: ColumnErased<obj> =
        { Defaults.columnErased with
            Label = "Region"
            Field = Some "region" }

    let revenue: ColumnErased<obj> =
        { Defaults.columnErased with
            Label = "Revenue"
            Field = Some "revenue"
            Kind = CellKindErased.Numeric
            Format = gbp }

    let gridNode =
        node
            "figure-locale-grid"
            (NodeKind.DataGrid(
                { Defaults.dataGrid with
                    Source =
                        Binding.Static(
                            Some(
                                Seq.ofList
                                    [ (Map.ofList [ "region", box "North"; "revenue", box 412380 ]: Row)
                                      Map.ofList [ "region", box "South"; "revenue", box 1250.5 ] ]
                            )
                        )
                    RowKeyField = Some "region"
                    Columns = [ region; revenue ] }
            ))
            None

    node
        "figure-locale-en-gb"
        (NodeKind.Box(
            { Defaults.box with
                Children = [ metricNode; gridNode ] }
        ))
        None

/// Phase 2499 — every figure case carries `decimals`, so a currency figure can set
/// its fraction digits: the designed `£412,380` in whole pounds. A Metric declares
/// `Currency "GBP"` at `decimals: 0` in `Explicit "en-GB"`; a bound grid's share
/// column is a located `Percent` at one place; a LabelValueRow is a located
/// `Number` at none; and a Fact's text is `Binding.Format` over `Format.Currency`
/// at `decimals: 0`, the text route's twin of the same member.
[<NodeFixture "Display/Metric + Visualisation/Grid + Display/LabelValueRow + Display/Fact (Phase 2499 — a figure setting its fraction digits: Currency GBP at 0 decimals, a Percent at 1 and a Number at 0, each in en-GB)">]
let figureDecimals: Node<obj> =
    let enGb = Some(LocaleSource.Explicit "en-GB")

    let metricNode =
        node
            "figure-decimals-metric"
            (NodeKind.Metric(
                { Defaults.metric with
                    Label = TextSource.Literal "Revenue"
                    Value = Binding.Static(Some 412380.0)
                    Format = CellFormat.Currency("GBP", Some 0, enGb) }
            ))
            None

    let region: ColumnErased<obj> =
        { Defaults.columnErased with
            Label = "Region"
            Field = Some "region" }

    let share: ColumnErased<obj> =
        { Defaults.columnErased with
            Label = "Share"
            Field = Some "share"
            Kind = CellKindErased.Numeric
            Format = CellFormat.Percent(Some 1, enGb) }

    let gridNode =
        node
            "figure-decimals-grid"
            (NodeKind.DataGrid(
                { Defaults.dataGrid with
                    Source =
                        Binding.Static(
                            Some(
                                Seq.ofList
                                    [ (Map.ofList [ "region", box "North"; "share", box 0.4125 ]: Row)
                                      Map.ofList [ "region", box "South"; "share", box 0.5875 ] ]
                            )
                        )
                    RowKeyField = Some "region"
                    Columns = [ region; share ] }
            ))
            None

    let ordersNode =
        node
            "figure-decimals-orders"
            (NodeKind.LabelValueRow(
                { Defaults.labelValueRow with
                    Label = TextSource.Literal "Orders"
                    Value = Binding.Static(Some 1234567.6)
                    Format = CellFormat.Number(Some 0, enGb) }
            ))
            None

    let factNode =
        node
            "figure-decimals-fact"
            (NodeKind.Fact(
                { Defaults.fact with
                    Label = TextSource.Literal "Revenue, year to date"
                    Value =
                        TextSource.Bound(
                            Binding.Format(
                                Binding.Static(Some 412380.0),
                                Format.Currency("GBP", Some 0),
                                LocaleSource.Explicit "en-GB"
                            )
                        ) }
            ))
            None

    node
        "figure-decimals-en-gb"
        (NodeKind.Box(
            { Defaults.box with
                Children = [ metricNode; gridNode; ordersNode; factNode ] }
        ))
        None

// ─── Numeric divergence-zone fixtures (Phase 117) ────────────────────────
//
// Every other float fixture in the corpus is a small plain-decimal value
// (1234.5, 0.42, 0.07) — exactly the int53 range where JS `String(n)` and
// .NET `Double.ToString("R")` happen to agree. These four push a float through
// the `Binding.Static` / Metric `source` path in the zone where the two
// formats diverge in LAYOUT (the shortest digits are shared; the spelling is
// not), so the cross-host conformance gate + the property fuzzer actually
// exercise the .NET-"R" numeric contract WIRE_FORMAT.md §2 rule 5 mandates:
//   - exp-pos:  1e21                  → "1E+21"                 (high-magnitude scientific)
//   - exp-neg:  1e-7                  → "1E-07"                 (small-magnitude scientific, padded exponent)
//   - 17sig:    0.1 + 0.2             → "0.30000000000000004"   (17 significant digits, fixed)
//   - bigint:   123456789012345680.0  → "1.2345678901234568E+17" (integer > 2^53; JS renders fixed, .NET scientific — the nastiest divergence)
let private metricFloat (id: string) (value: float) : Node<obj> =
    node
        id
        (NodeKind.Metric(
            { metricSpec with
                Value = Binding.Static(Some value)
                Trend = None
                TrendFormat = None }
        ))
        None
    |> withBrandTone

[<NodeFixture "Display/Metric (float divergence-zone — 1e21 scientific)">]
let metricFloatExpPos: Node<obj> = metricFloat "metric-float-exp-pos" 1e21

[<NodeFixture "Display/Metric (float divergence-zone — 1e-7 scientific)">]
let metricFloatExpNeg: Node<obj> = metricFloat "metric-float-exp-neg" 1e-7

[<NodeFixture "Display/Metric (float divergence-zone — 17 significant digits)">]
let metricFloat17Sig: Node<obj> =
    metricFloat "metric-float-17sig" 0.30000000000000004

[<NodeFixture "Display/Metric (float divergence-zone — integer > 2^53)">]
let metricFloatBigInt: Node<obj> =
    metricFloat "metric-float-bigint" 123456789012345680.0

/// §2 rule 5 — the exact boundary of the fixed-point window at a FLOAT slot.
/// `1e17` has base-10 exponent 17, one past the window that ends at 16, so it
/// canonicalises to `1E+17` and not to the seventeen digits an integer layout
/// would give it. Two hosts emitted the digits, because they had kept the token's
/// integer identity through a slot that declares a float.
///
/// Its neighbour `metric-float-bigint` sits in the same zone but at 18 significant
/// digits, so it never distinguished the two layouts from a rounding difference.
/// This one has a single-digit mantissa, which is also the layout case rule 5
/// spells out separately (no decimal point when the mantissa is one digit).
[<NodeFixture "Display/Metric (§2 rule 5 — 1e17, one past the fixed-point window)">]
let metricFloat1e17: Node<obj> = metricFloat "metric-float-1e17" 1e17

[<NodeFixture "Display/Heading">]
let heading: Node<obj> =
    node
        "heading-1"
        (NodeKind.Heading(
            { Defaults.heading with
                Level = 2
                Text = TextSource.Literal "Channel performance" }
        ))
        None

/// Phase 147 — a node carrying the new bounded `Role` / `Voice` style
/// vocabulary (non-default), exercising the optional-emit wire path: the
/// `role` / `voice` keys appear on the `style` object only because they
/// differ from `StyleRole.None` / `FontVoice.Default`.
[<NodeFixture "Display/Markdown (Phase 147 Role=Data + Voice=Display)">]
let styleRoleVoice: Node<obj> =
    { node
          "style-role-voice-1"
          (NodeKind.Markdown(
              { Defaults.markdown with
                  Text = TextSource.Literal "Q3 revenue" }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Role = StyleRole.Data
                    Voice = FontVoice.Display } }

[<NodeFixture "Display/Markdown">]
let markdown: Node<obj> =
    node
        "markdown-1"
        (NodeKind.Markdown(
            { Defaults.markdown with
                Text = TextSource.Literal "Updated hourly." }
        ))
        None

/// Phase 2536 — plain running text. The words carry every character Markdown or
/// HTML would read as syntax (`*`, `_`, `[`, `]`, `(`, `)`, `<`, `>`, `&`, a
/// backtick, a quote), so a host that parses or fails to escape them is caught by
/// the render byte-diff rather than passing on prose that happens to be inert.
[<NodeFixture "Display/Text">]
let plainText: Node<obj> =
    node
        "text-1"
        (NodeKind.Text(
            { Defaults.text with
                Text = TextSource.Literal "Revenue rose *4%* to [£412k](cite:rev) & <b>held</b> - `q3`, \"_net_\"." }
        ))
        None

/// Phase 2536 — one tag, two families, read by position (WIRE_FORMAT 11.4). A
/// `Form` whose field is the `Text` INPUT sits beside a `Text` NODE in one tree:
/// the field's `kind.$type` is read in `fields[]` as a `FormFieldKind`, the node's
/// at a node position as a `NodeKind`, so a host that resolves the tag by lookup
/// rather than by position cannot reproduce these bytes.
[<NodeFixture "Display/Text beside the Text form field">]
let textNodeBesideTextField: Node<obj> =
    let queryField: FormField<obj> =
        { Defaults.formField with
            Id = "query"
            Label = TextSource.Literal "Search"
            Kind = FormFieldKind.Text(Some(FieldValue.ofText (Binding.State("query", Some ""))), Option.None) }

    let searchForm: Node<obj> =
        node
            "search-form"
            (NodeKind.Form(
                { Defaults.form with
                    Fields = [ queryField ]
                    OnSubmit = Action.Chain []
                    SubmitLabel = TextSource.Literal "Search" }
            ))
            None

    let hint: Node<obj> =
        node
            "search-hint"
            (NodeKind.Text(
                { Defaults.text with
                    Text = TextSource.Literal "Search by name or ID." }
            ))
            None

    node
        "text-beside-text-field"
        (NodeKind.Box(
            { Defaults.box with
                Children = [ searchForm; hint ] }
        ))
        None

/// Phase 1472 — a `SemanticStyle` carrying `Direction` and NOTHING ELSE, so the
/// emitted `style` object is exactly `{"direction":"ltr"}`. One member is the
/// point: a fixture whose style also set a tone or a weight could decode with
/// `direction` silently dropped and still round-trip, and the vector would
/// prove nothing about the slot it was written for.
[<NodeFixture "Display/Markdown (Phase 1472 Direction=Ltr, the only style member)">]
let styleDirectionLtrRun: Node<obj> =
    { node
          "style-direction-ltr-1"
          (NodeKind.Markdown(
              { Defaults.markdown with
                  Text = TextSource.Literal "RR123456789IL" }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Direction = TextDirection.Ltr } }

/// Phase 3158 — orthogonal `Appearance` + `SurfaceRole` on `SemanticStyle`,
/// omitted when `Auto`; all remaining fields stay at default.
[<NodeFixture "Display/Markdown (Phase 3158 Appearance=Outline + Surface=Region)">]
let styleAppearanceSurface: Node<obj> =
    { node
          "style-appearance-surface-1"
          (NodeKind.Markdown(
              { Defaults.markdown with
                  Text = TextSource.Literal "Editorial summary." }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Appearance = Appearance.Outline
                    Surface = SurfaceRole.Region } }

/// Phase 3158 / fuaran#2876 clause 1 — link-style inline button via `Button`
/// + `Appearance.Plain` + `StyleWeight.Compact`, retaining native `<button>` semantics.
[<NodeFixture "Input/Button (Phase 3158 Plain + Compact link-style action button)">]
let buttonPlainCompact: Node<obj> =
    { node
          "button-plain-compact-1"
          (NodeKind.Button(
              { Defaults.button with
                  Label = TextSource.Literal "View methodology"
                  OnClick = Some(Action.Navigate(TextSource.Literal "/methodology", NavigateTarget.Self)) }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Appearance = Appearance.Plain
                    Weight = StyleWeight.Compact } }

/// Phase 3341 (D118) — compact secondary action menu and split-button on `ButtonSpec.Menu`:
/// covers a split primary+chevron `Button` (`OnClick = Some _` + `Menu` items carrying `icon`,
/// `disabled`, and `Critical` tone), an enabled pure action-menu `Button` (`OnClick = None`),
/// and a state-disabled pure action-menu `Button`.
[<NodeFixture "Input/Button (Phase 3341 — split primary+chevron button and pure action-menu button)">]
let buttonSplitMenu: Node<obj> =
    let splitRun: Node<obj> =
        { node
              "split-run"
              (NodeKind.Button(
                  { Defaults.button with
                      Label = TextSource.Literal "Run report"
                      Icon = Some "play"
                      OnClick = Some(Action.Notify("run", JStr "default"))
                      Menu =
                          [ { Defaults.buttonMenuItem with
                                Label = TextSource.Literal "Schedule daily"
                                Action = Action.Notify("run", JStr "daily")
                                Icon = Some "clock" }
                            { Defaults.buttonMenuItem with
                                Label = TextSource.Literal "Export snapshot"
                                Action = Action.Notify("export", JStr "csv")
                                Disabled = true }
                            { Defaults.buttonMenuItem with
                                Label = TextSource.Literal "Delete draft"
                                Action = Action.Notify("delete", JStr "draft")
                                Icon = Some "trash"
                                Tone = ToneVariant.Critical } ] }
              ))
              None with
            Style =
                Some
                    { defaultStyle with
                        Tone = ToneVariant.Brand
                        Appearance = Appearance.Solid } }

    let menuMore: Node<obj> =
        node
            "menu-more"
            (NodeKind.Button(
                { Defaults.button with
                    Label = TextSource.Literal "More actions"
                    OnClick = None
                    Menu =
                        [ { Defaults.buttonMenuItem with
                              Label = TextSource.Literal "Unlock actions"
                              Action = Action.SetState("menuLocked", Some(JBool false), None)
                              Icon = Some "unlock" }
                          { Defaults.buttonMenuItem with
                              Label = TextSource.Literal "Archive"
                              Action = Action.Notify("archive", JStr "archive")
                              Tone = ToneVariant.Subdued } ] }
            ))
            None

    let menuLocked: Node<obj> =
        node
            "menu-locked"
            (NodeKind.Button(
                { Defaults.button with
                    Label = TextSource.Literal "Locked actions"
                    OnClick = None
                    Disabled = Some(Binding.State("menuLocked", Some true))
                    Menu =
                        [ { Defaults.buttonMenuItem with
                              Label = TextSource.Literal "Reset"
                              Action = Action.Notify("reset", JStr "reset")
                              Tone = ToneVariant.Warning } ] }
            ))
            None

    node
        "button-split-menu-1"
        (NodeKind.Box(
            { Defaults.box with
                Children = [ splitRun; menuMore; menuLocked ] }
        ))
        None

[<NodeFixture "Display/Badge">]
let badge: Node<obj> =
    { node
          "badge-1"
          (NodeKind.Badge(
              { Defaults.badge with
                  Label = TextSource.Literal "Beta" }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Tone = ToneVariant.Info } }

[<NodeFixture "Display/Link">]
let link: Node<obj> =
    node
        "link-1"
        (NodeKind.Link(
            { Defaults.link with
                Href = Binding.Static(Some "/about")
                Label = TextSource.Literal "About us"
                Rel = Some "noopener"
                Target = Some "_blank" }
        ))
        None

[<NodeFixture "Display/Link (protected email — Phase 812 protection field)">]
let linkProtected: Node<obj> =
    // Phase 812 — the optional `protection` field ("email" on the wire),
    // omitted when absent so every pre-812 tree stays byte-identical.
    node
        "link-protected-1"
        (NodeKind.Link(
            { Defaults.link with
                Href = Binding.Static(Some "mailto:contact@example.com")
                Label = TextSource.Literal "Email us"
                Protection = Some LinkProtection.Email }
        ))
        None

[<NodeFixture "Display/Image (Avatar variant)">]
let image: Node<obj> =
    // Phase 287 — Avatar variant exercises the variant DU; Src round-trips a
    // Binding<string> (sanitised at render, not at wire).
    //
    // Phase 1077 — this fixture deliberately carries NONE of the three
    // presentation slots, and its committed bytes are unchanged by that phase.
    // That is the acceptance criterion made executable: a pre-phase document
    // still encodes and decodes to exactly what it did, and the proof is a
    // fixture nobody had to touch.
    //
    // Phase 1078 carries no `Caption` either, for the same reason and with the
    // same evidential weight: the bytes below were emitted before the field
    // existed and are unchanged by its arrival.
    node
        "image-1"
        (NodeKind.Image(
            { Defaults.image with
                Src = Binding.Static(Some "/avatar.png")
                Alt = TextSource.Literal "User avatar"
                Variant = ImageVariant.Avatar }
        ))
        None

[<NodeFixture "Display/Image (Phase 1077 — fit / aspectRatio / loading all off-default)">]
let imagePresentation: Node<obj> =
    // Phase 1077 — all three presentation slots at NON-default values, so the
    // fixture pins the emitted spellings (`fit` / `aspectRatio` / `loading`)
    // and their key order rather than only their absence. `Variant` is left at
    // `Default` on purpose: the presentation slots are orthogonal to the
    // variant, and a fixture that moved both at once could not tell a host
    // that conflated them from one that did not.
    node
        "image-presentation-1"
        (NodeKind.Image(
            { Defaults.image with
                Src = Binding.Static(Some "/hero.jpg")
                Alt = TextSource.Literal "The harbour at dawn"
                Fit = ImageFit.Cover
                AspectRatio = ImageAspect.SixteenNine
                Loading = ImageLoading.Lazy }
        ))
        None

[<NodeFixture "Display/Image (Phase 1078 — literal caption)">]
let imageCaption: Node<obj> =
    // Phase 1078 — the caption at its simplest: a `Literal`. Everything else on
    // the record is left where `image-1` has it, so the diff between the two
    // fixtures' bytes is exactly one key. A fixture that also moved the variant
    // or a presentation slot would round-trip just as well and would prove less,
    // because a host that conflated `caption` with something else could still
    // pass it.
    node
        "image-caption-1"
        (NodeKind.Image(
            { Defaults.image with
                Src = Binding.Static(Some "/harbour.jpg")
                Alt = TextSource.Literal "Fishing boats moored at first light"
                Caption = Some(TextSource.Literal "The harbour at dawn, 1908. Oil on canvas.") }
        ))
        None

[<NodeFixture "Display/Image (Phase 1078 — i18n caption with args)">]
let imageCaptionI18n: Node<obj> =
    // Phase 1078 — the caption as an `I18n` TextSource. This is the fixture
    // that makes "i18n-capable" a corpus fact rather than a design intention:
    // the slot is a `TextSource`, so every case of that DU rides it, and a host
    // that quietly narrowed the slot to a string (the obvious shortcut, since
    // captions read like strings) fails HERE rather than in a user's locale.
    // The arg bag is populated on purpose — an empty one would not distinguish
    // a host that dropped `args` from one that carried it.
    node
        "image-caption-i18n-1"
        (NodeKind.Image(
            { Defaults.image with
                Src = Binding.Static(Some "/harbour.jpg")
                Alt = TextSource.Literal "Fishing boats moored at first light"
                Caption =
                    Some(
                        TextSource.I18n(
                            "gallery.caption.harbour",
                            Map.ofList [ "year", Binding.Static(Some(JInt 1908)) ]
                        )
                    ) }
        ))
        None

/// Fuaran-UI Phase 1661 — a `TextSource.I18n` whose argument is a BINDING.
///
/// This is the vector the phase exists for, and the one the pre-1661 slot could
/// not hold at all: "{count} items left" taking its count from the same state
/// key the list beside it reads. The argument's wire form is its own `$type`
/// object, which is the half of the discriminate-by-inspection rule that
/// `image-caption-i18n-1` (a bare literal argument) cannot exercise.
///
/// `State` rather than `Query`, deliberately: a `Query` argument carries a
/// closure the wire cannot hold, so the fixture would be pinning a `"<closure>"`
/// sentinel rather than a reachable value.
[<NodeFixture "Display/Markdown (Phase 1661 — an i18n argument that is a binding)">]
let textI18nBoundArg: Node<obj> =
    node
        "text-i18n-bound-arg-1"
        (NodeKind.Markdown(
            { Defaults.markdown with
                Text = TextSource.I18n("cart.remaining", Map.ofList [ "count", Binding.State("cartCount", None) ]) }
        ))
        None

/// Fuaran-UI Phase 1661 — one argument bag carrying BOTH arms.
///
/// A mixed bag is not merely a third example: it is the only vector in which a
/// host that implemented the discriminator as a property of the BAG rather than
/// of each ARGUMENT fails. Such a host reads a bag as "all literal" or "all
/// bound" from whichever entry it inspected first, and both single-arm fixtures
/// above pass under either mistake.
[<NodeFixture "Display/Markdown (Phase 1661 — one i18n bag carrying both argument arms)">]
let textI18nMixedArgs: Node<obj> =
    node
        "text-i18n-mixed-args-1"
        (NodeKind.Markdown(
            { Defaults.markdown with
                Text =
                    TextSource.I18n(
                        "invoice.summary",
                        Map.ofList
                            [ "currency", Binding.Static(Some(JStr "GBP"))
                              "total", Binding.State("invoiceTotal", Some(JFloat 1250.5))
                              "year", Binding.Static(Some(JInt 2026)) ]
                    ) }
        ))
        None

[<NodeFixture "Display/Image (Phase 1080 — three-candidate srcSet, authored descending)">]
let imageSrcset: Node<obj> =
    // Phase 1080 — a three-candidate `srcSet`, authored DESCENDING by width.
    //
    // The order is the point of the fixture, not an accident of typing. The wire
    // preserves authored array order (a JSON array is ordered data; the canonical
    // encoder sorts object KEYS only), and the RENDERERS sort ascending when they
    // emit the `srcset` attribute. A fixture authored already-ascending would
    // round-trip identically whether the codec canonicalised order or left it
    // alone, and so could not tell the two designs apart. This one can: a codec
    // that sorted would fail the round-trip byte comparison here.
    //
    // Everything else is left where `image-caption-1` has it, so the byte
    // difference from that fixture is exactly the one slot.
    node
        "image-srcset-1"
        (NodeKind.Image(
            { Defaults.image with
                Src = Binding.Static(Some "/harbour.jpg")
                Alt = TextSource.Literal "Fishing boats moored at first light"
                SrcSet =
                    [ { Src = Binding.Static(Some "/harbour-1600.jpg")
                        Width = 1600 }
                      { Src = Binding.Static(Some "/harbour-800.jpg")
                        Width = 800 }
                      { Src = Binding.Static(Some "/harbour-400.jpg")
                        Width = 400 } ] }
        ))
        None

[<NodeFixture "Display/Image (Phase 1079 — expandable, the declaration alone)">]
let imageExpandable: Node<obj> =
    // Phase 1079 — `expandable` alone, everything else where `image-caption-1`
    // has it, so the byte difference from that fixture is exactly one key. The
    // fixture is deliberately MINIMAL: what it certifies is that a host reads
    // and re-emits one boolean, and a fixture that also carried a caption and a
    // candidate list would let a host that conflated the three still pass.
    //
    // The renderers' obligation is not certifiable here and is not meant to be
    // — the corpus pins BYTES. That an `expandable` image emits a working
    // `<a href>` is pinned by the SSR-parity corpus, and the split is
    // deliberate: a wire fixture that asserted markup would be asserting one
    // host's rendering as the contract.
    node
        "image-expandable-1"
        (NodeKind.Image(
            { Defaults.image with
                Src = Binding.Static(Some "/harbour.jpg")
                Alt = TextSource.Literal "Fishing boats moored at first light"
                Expandable = true }
        ))
        None

[<NodeFixture "Display/Image (Phase 1079 — expandable + caption + srcSet, the gallery thumbnail)">]
let imageExpandableFigure: Node<obj> =
    // Phase 1079 — the COMPOSITION fixture: `expandable` + `caption` + `srcSet`
    // on one node, which is the gallery thumbnail the whole ImageSpec cluster
    // was built to express. It exists because the three slots interact at
    // render time in a way no single-slot fixture states:
    //
    //   - the `srcSet` candidates are renditions of the THUMBNAIL, sized for
    //     the layout box, while the primary `src` behind the expansion is the
    //     FULL asset — so the candidate widths here are deliberately all
    //     smaller than a full-size image would be;
    //   - the caption sits OUTSIDE the link target, which is the nesting the
    //     renderers implement (`<figure>` wraps `<a>` wraps `<img>`).
    //
    // On the wire all three are independent keys and the fixture proves only
    // that they round-trip together. That is worth a fixture anyway: three
    // omit-at-default slots present at once is the case where a host that
    // built its encoder as a chain of `if`s gets the key ORDER wrong, and
    // canonical ordering is what the byte comparison catches.
    node
        "image-expandable-figure-1"
        (NodeKind.Image(
            { Defaults.image with
                Src = Binding.Static(Some "/harbour.jpg")
                Alt = TextSource.Literal "Fishing boats moored at first light"
                Fit = ImageFit.Cover
                AspectRatio = ImageAspect.FourThree
                Loading = ImageLoading.Lazy
                SrcSet =
                    [ { Src = Binding.Static(Some "/harbour-400.jpg")
                        Width = 400 }
                      { Src = Binding.Static(Some "/harbour-800.jpg")
                        Width = 800 } ]
                Expandable = true
                Caption = Some(TextSource.Literal "The harbour at dawn, 1908. Oil on canvas.") }
        ))
        None

// ─── Media (Phase 1076) ─────────────────────────────────────────────────────
//
// Four fixtures, and between them they pin every polarity this kind carries.
// The wire cannot express the RENDER obligations — that autoplay never emits
// without muted, that Audio has no autoplay pathway — so those live in the
// SSR-parity corpus and the spec's normative text. What the bytes pin is the
// omit rules, which is the half a second host gets wrong silently.

/// The minimum: a video with only the mandatory slots. `controls` is at its
/// TRUE default and `loop` at its false one, so NEITHER appears, and the case
/// payload is the bare `{"$type":"Video"}` because `autoplay` omits at false
/// and `poster` is absent. A host that inverted either polarity produces
/// different bytes for this one fixture and for no other.
[<NodeFixture "Display/Media (Phase 1076 — video at its minimum, both bool defaults omitted)">]
let mediaVideo: Node<obj> =
    node
        "media-video-1"
        (NodeKind.Media(
            { Defaults.media with
                Label = TextSource.Literal "Studio walkthrough"
                Src = Binding.Static(Some "/walkthrough.mp4") }
        ))
        None

/// The poster frame — the one video-only slot that is a URL. Everything else
/// sits where `media-video-1` has it, so the byte difference is exactly one
/// key, and that key is INSIDE the case object rather than beside it: a host
/// that hoisted the payload's members onto the spec would round-trip its own
/// emission perfectly and fail here.
[<NodeFixture "Display/Media (Phase 1076 — video with a poster frame in the case payload)">]
let mediaVideoPoster: Node<obj> =
    node
        "media-video-poster-1"
        (NodeKind.Media(
            { Defaults.media with
                Kind = MediaKind.Video(false, Some(Binding.Static(Some "/walkthrough-poster.jpg")))
                Label = TextSource.Literal "Studio walkthrough"
                Src = Binding.Static(Some "/walkthrough.mp4") }
        ))
        None

/// All three booleans OFF their defaults at once, which is the case where a
/// host that built its encoder as a chain of `if`s gets the key ORDER wrong.
/// It also pins the two polarities against each other: `controls` emits
/// because it is FALSE, `loop` and `autoplay` because they are TRUE.
[<NodeFixture "Display/Media (Phase 1076 — autoplay declared, both shared bools off-default)">]
let mediaVideoAutoplay: Node<obj> =
    node
        "media-video-autoplay-1"
        (NodeKind.Media(
            { Defaults.media with
                Controls = false
                Kind = MediaKind.Video(true, None)
                Label = TextSource.Literal "Ambient loop"
                Loop = true
                Src = Binding.Static(Some "/ambient.mp4") }
        ))
        None

/// The Audio variant. Its payload is the discriminator and nothing else, which
/// is the point of the variant shape rather than a poverty of it: there is no
/// autoplay key to omit here because the slot does not exist on this case.
[<NodeFixture "Display/Media (Phase 1076 — the Audio variant, whose payload is the discriminator alone)">]
let mediaAudio: Node<obj> =
    node
        "media-audio-1"
        (NodeKind.Media(
            { Defaults.media with
                Kind = MediaKind.Audio
                Label = TextSource.Literal "Curator's commentary"
                Src = Binding.Static(Some "/commentary.mp3") }
        ))
        None

// ─── Media text tracks (Phase 1110) ─────────────────────────────────────────
//
// Three more, and they pin the two things the four above could not: that a
// REPEATED structured slot on this record encodes in authored order with its
// own key order, and that an optional `TextSource` on the spec is absent by
// default. The RENDER obligations these fixtures exist to be measured against —
// authored track order, one default per kind, the transcript disclosure — are
// again not expressible in bytes and live in the SSR corpus and the spec.

/// One captions track, elected as the default. `default` is off its `false`
/// identity so the key appears, and every other slot of the entry is required,
/// so this one fixture pins the whole `TrackEntry` key order in a single line.
[<NodeFixture "Display/Media (Phase 1110 — one captions track, elected default)">]
let mediaVideoCaptions: Node<obj> =
    node
        "media-video-captions-1"
        (NodeKind.Media(
            { Defaults.media with
                Label = TextSource.Literal "Studio walkthrough"
                Src = Binding.Static(Some "/walkthrough.mp4")
                Tracks =
                    [ { Default = true
                        Kind = TrackKind.Captions
                        Label = TextSource.Literal "English captions"
                        Src = Binding.Static(Some "/walkthrough.en.vtt")
                        SrcLang = "en" } ] }
        ))
        None

/// Three tracks, authored in an order no sort would produce, with TWO captions
/// entries both electing themselves default. The wire carries the array exactly
/// as authored — a JSON array is ordered data and the canonical encoder sorts
/// object KEYS only — so this is the fixture that tells a host preserving the
/// authored order from one re-sorting it. `image-srcset-1` makes the opposite
/// point, and the pair is what makes each rule legible on its own.
///
/// The double default election is legal bytes: the decoder does not refuse it,
/// because a lenient host would render it anyway, and the render obligation
/// resolves it first-wins. A reject fixture here would have made the wire
/// stricter than every host that reads it.
[<NodeFixture "Display/Media (Phase 1110 — three tracks, authored order, two default elections)">]
let mediaVideoTracks2: Node<obj> =
    node
        "media-video-tracks-2"
        (NodeKind.Media(
            { Defaults.media with
                Label = TextSource.Literal "Harbour restoration, part two"
                Src = Binding.Static(Some "/restoration-2.mp4")
                Tracks =
                    [ { Default = false
                        Kind = TrackKind.Subtitles
                        Label = TextSource.Literal "Gàidhlig"
                        Src = Binding.Static(Some "/restoration-2.gd.vtt")
                        SrcLang = "gd" }
                      { Default = true
                        Kind = TrackKind.Captions
                        Label = TextSource.Literal "English captions"
                        Src = Binding.Static(Some "/restoration-2.en.vtt")
                        SrcLang = "en" }
                      { Default = true
                        Kind = TrackKind.Captions
                        Label = TextSource.Literal "English captions (verbose)"
                        Src = Binding.Static(Some "/restoration-2.en-verbose.vtt")
                        SrcLang = "en" } ] }
        ))
        None

/// The audio transcript floor. An `Audio` surface has no visual channel to hang
/// captions on, so a transcript IS its accessibility affordance — which is why
/// the slot sits on the spec rather than on the `Video` case. Every other media
/// fixture pins its omission at the same time.
[<NodeFixture "Display/Media (Phase 1110 — the audio transcript floor)">]
let mediaAudioTranscript: Node<obj> =
    node
        "media-audio-transcript-1"
        (NodeKind.Media(
            { Defaults.media with
                Kind = MediaKind.Audio
                Label = TextSource.Literal "Curator's commentary"
                Src = Binding.Static(Some "/commentary.mp3")
                Transcript =
                    Some(
                        TextSource.Literal
                            "The harbour was rebuilt twice: once after the storm of 1908, and again in 1953."
                    ) }
        ))
        None


// ─── Sandboxed third-party embed (Phase 1111) ───────────────────────────────
//
// Three, and between them they pin every omit polarity this record has. The
// RENDER obligations they exist to be measured against — the always-emitted
// empty `sandbox`, the declaration-order token set, the omitted `src` on a
// refused source — are again not expressible in bytes and live in the SSR
// corpus and the spec.

/// The minimum: the two required slots and nothing else. `aspectRatio` is at
/// its `Natural` identity and `permissions` is EMPTY, so neither appears — and
/// the empty permission list is TOTAL DENIAL, which makes the wire-cheapest
/// embed also the most locked-down one. A host that emitted `"permissions":[]`
/// produces different bytes for this fixture and for no other.
[<NodeFixture "Display/Embed (Phase 1111 — the minimum: no ratio, no permissions, total denial)">]
let embedMinimal: Node<obj> =
    node
        "embed-1"
        (NodeKind.Embed(
            { Defaults.embed with
                Src = Some(Binding.Static(Some "https://player.example/embed/harbour"))
                Title = TextSource.Literal "Harbour restoration, part two" }
        ))
        None

/// The declared aspect ratio — the one slot this kind shares with `Image`, and
/// it shares the ENUM as well as the polarity. That reuse is what this fixture
/// pins: a host that minted a parallel `EmbedAspect` with the same case names
/// round-trips its own emission perfectly and diverges from the schema, where
/// the slot `$ref`s `ImageAspect`.
[<NodeFixture "Display/Embed (Phase 1111 — a declared aspect ratio, sharing Image's enum)">]
let embedAspect: Node<obj> =
    node
        "embed-aspect-1"
        (NodeKind.Embed(
            { Defaults.embed with
                AspectRatio = ImageAspect.SixteenNine
                Src = Some(Binding.Static(Some "https://player.example/embed/harbour"))
                Title = TextSource.Literal "Harbour restoration, part two" }
        ))
        None

/// One declared permission. Deliberately `AllowFullscreen` rather than
/// `AllowScripts`: it is the case that does NOT ride the `sandbox` attribute,
/// so a host that mapped the whole enum onto sandbox tokens passes every other
/// fixture and fails its render obligation on this one. It is also the single
/// permission that raises no pre-emit warning, so the fixture is a document an
/// author can ship unaltered.
[<NodeFixture "Display/Embed (Phase 1111 — one permission, the one that rides `allow` not `sandbox`)">]
let embedPermissions: Node<obj> =
    node
        "embed-permissions-1"
        (NodeKind.Embed(
            { Defaults.embed with
                Permissions = [ EmbedPermission.AllowFullscreen ]
                Src = Some(Binding.Static(Some "https://player.example/embed/harbour"))
                Title = TextSource.Literal "Harbour restoration, part two" }
        ))
        None

/// Phase 3179 (D80) — inline-document `Embed` carrying literal `srcDoc` and
/// no `src`; strictly locked to `sandbox=""`.
[<NodeFixture "Display/Embed (Phase 3179 — inline srcDoc without external src)">]
let embedInline: Node<obj> =
    node
        "embed-inline-1"
        (NodeKind.Embed(
            { Defaults.embed with
                Src = None
                SrcDoc = Some "<p>Inline briefing</p>"
                Title = TextSource.Literal "Quarterly briefing" }
        ))
        None

/// Phase 3179 (D80) — inline-document `Embed` with an aspect ratio class.
[<NodeFixture "Display/Embed (Phase 3179 — inline srcDoc with SixteenNine aspect ratio)">]
let embedInlineAspect: Node<obj> =
    node
        "embed-inline-aspect-1"
        (NodeKind.Embed(
            { Defaults.embed with
                AspectRatio = ImageAspect.SixteenNine
                Src = None
                SrcDoc = Some "<h1>Report</h1><p>Ready.</p>"
                Title = TextSource.Literal "Embedded summary report" }
        ))
        None


// ─── Tree — recursive disclosure with tree semantics (Phase 1120) ─────────
//
// Three, and between them they pin the recursion, both omit polarities and both
// State keys. The BEHAVIOUR these exist to be measured against — the roving
// tabindex, the six key bindings, the two-press `Right` — is not expressible in
// bytes at all, which is the ordinary shape for a kind whose irreducibility is
// behavioural: the corpus pins the document, the render-obligation corpus and
// the spec pin what a host must DO with it.

/// A two-level hierarchy, and the shape most trees actually are: no State key
/// named at all, so nothing toggles and every row is shown.
///
/// It pins the leaf omission, which is the byte-level decision this record's
/// design turns on. `Cocoa` and `Yarn` carry no `children` key, because the
/// slot omits at the empty list — a host that emitted `"children":[]` on a leaf
/// produces different bytes for most of a real file listing.
[<NodeFixture "Display/Tree (Phase 1120 — two levels, no State key: static and fully expanded)">]
let treeStatic: Node<obj> =
    node
        "tree-1"
        (NodeKind.Tree(
            { Defaults.tree with
                Items =
                    [ { Defaults.treeItem with
                          Children =
                              [ { Defaults.treeItem with
                                    Id = "cocoa"
                                    Label = TextSource.Literal "Cocoa" }
                                { Defaults.treeItem with
                                    Id = "yarn"
                                    Label = TextSource.Literal "Yarn" } ]
                          Id = "goods"
                          Label = TextSource.Literal "Goods" }
                      { Defaults.treeItem with
                          Id = "ledger"
                          Label = TextSource.Literal "Ledger" } ] }
        ))
        None

/// The expansion affordance, which is a NAMED KEY and not a flag. Pins the
/// grid-behaviour cluster's governing ruling at the wire level: there is no
/// `expandable` member to omit here, because none exists — the key IS the
/// affordance, and a host looking for a boolean will not find one to read.
///
/// Three levels, so the recursion is exercised past the depth a single nesting
/// would prove, and one row carries an `icon` so the third optional slot is not
/// left unpinned by the family.
[<NodeFixture "Display/Tree (Phase 1120 — three levels, the expansion key named; the key IS the affordance)">]
let treeExpandedKeyed: Node<obj> =
    node
        "tree-expanded-1"
        (NodeKind.Tree(
            { Defaults.tree with
                ExpandedStateKey = Some "openRows"
                Items =
                    [ { Defaults.treeItem with
                          Children =
                              [ { Defaults.treeItem with
                                    Children =
                                        [ { Defaults.treeItem with
                                              Id = "manifest"
                                              Label = TextSource.Literal "Manifest" } ]
                                    Id = "1823"
                                    Label = TextSource.Literal "1823" } ]
                          Icon = Some "folder"
                          Id = "archive"
                          Label = TextSource.Literal "Archive" } ] }
        ))
        None

/// The selection affordance, alongside a handler. Both are declared, which is
/// the shape the renderer treats as TWO effects rather than a choice: the key is
/// written and the handler runs. `onSelect` rides as the `"<closure>"` sentinel,
/// so this fixture also pins that a decoded tree keeps a working selection
/// through the key alone — the behaviour a `Partial` survivability verdict
/// promises.
[<NodeFixture "Display/Tree (Phase 1120 — the selection key AND the handler, both declared)">]
let treeSelectionKeyed: Node<obj> =
    node
        "tree-selection-1"
        (NodeKind.Tree(
            { Defaults.tree with
                Items =
                    [ { Defaults.treeItem with
                          Id = "harbour"
                          Label = TextSource.Literal "Harbour" }
                      { Defaults.treeItem with
                          Id = "quay"
                          Label = TextSource.Literal "Quay" } ]
                OnSelect = Some(fun _ -> Action.Chain [])
                SelectionStateKey = Some "selectedRow" }
        ))
        None

[<NodeFixture "Display/List (ordered)">]
let listDisplay: Node<obj> =
    // Phase 287 — ordered list with two items.
    node
        "list-1"
        (NodeKind.List(
            { Defaults.list with
                Items = [ TextSource.Literal "First"; TextSource.Literal "Second" ]
                Ordered = true }
        ))
        None

[<NodeFixture "Display/Toast (Success tone, open)">]
let toast: Node<obj> =
    // Phase 289 — Success tone, open + dismissable. Open round-trips a
    // Binding<bool>.
    { node
          "toast-1"
          (NodeKind.Toast(
              { Defaults.toast with
                  Message = TextSource.Literal "Saved"
                  Open = Binding.Static(Some true) }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Tone = ToneVariant.Success } }

[<NodeFixture "Display/CodeBlock (fsharp, line numbers + highlights)">]
let codeBlock: Node<obj> =
    // Phase 290 — line numbers on, two highlight lines, copyable. Exercises the
    // int-array `highlightLines` field.
    node
        "code-1"
        (NodeKind.CodeBlock(
            { Defaults.codeBlock with
                Code = "let x = 1\nlet y = 2"
                Language = "fsharp"
                LineNumbers = true
                HighlightLines = [ 1; 2 ] }
        ))
        None

[<NodeFixture "Display/Math (block LaTeX)">]
let math: Node<obj> =
    // Phase 293 — block display LaTeX.
    node
        "math-1"
        (NodeKind.Math(
            { Defaults.math with
                Source = "x^2 + y^2 = z^2"
                Display = MathDisplay.Block }
        ))
        None

[<NodeFixture "Display/Sparkline">]
let sparkline: Node<obj> =
    node
        "spark-1"
        (NodeKind.Sparkline(
            { Defaults.sparkline with
                Source = Binding.Static(Some [ 1.0; 2.0; 3.0; 2.0; 4.0 ]) }
        ))
        None

let private bareDrawStyle: DrawStyle = Defaults.drawStyle

let private styledDraw (fill: string) (stroke: string) : DrawStyle =
    { bareDrawStyle with
        Fill = Some(Binding.Static(Some fill))
        Stroke = Some(Binding.Static(Some stroke))
        StrokeWidth = Some(Binding.Static(Some 1.5))
        Opacity = Some(Binding.Static(Some 0.9)) }

/// A `Label` text style exercising the Phase 528.1 fields (anchor / size /
/// weight / font-family) — pins them cross-host in the corpus.
let private labelTextStyle: DrawStyle =
    { bareDrawStyle with
        Fill = Some(Binding.Static(Some "#111111"))
        TextAnchor = Some TextAnchor.Middle
        FontSize = Some 14.0
        Emphasis = Some Emphasis.Loud
        FontFamily = Some "system-ui, sans-serif" }

/// Phase 3126 (D90) — `DrawStyle.strokeDash` and `DrawStyle.factId`: a dashed
/// line, and marks that name the facts they were drawn from, one of them in text
/// an emitter must escape.
[<NodeFixture "Display/Drawing (Phase 3126 — strokeDash and factId)">]
let drawingDashAndFact: Node<obj> =
    node
        "drawing-dash-and-fact"
        (NodeKind.Drawing(
            { Defaults.drawing with
                ViewBox =
                    { MinX = 0.0
                      MinY = 0.0
                      Width = 100.0
                      Height = 50.0 }
                Shapes =
                    [ Shape.Rectangle(
                          10.0,
                          10.0,
                          20.0,
                          30.0,
                          None,
                          { bareDrawStyle with
                              MarkId = Some "sales|Q1"
                              FactId = Some "fact-1" }
                      )
                      Shape.Rectangle(
                          40.0,
                          20.0,
                          20.0,
                          20.0,
                          None,
                          { bareDrawStyle with
                              MarkId = Some "sales|Q2"
                              FactId = Some "\"<a&b>'" }
                      )
                      Shape.Polyline(
                          [ { X = 20.0; Y = 10.0 }; { X = 50.0; Y = 20.0 } ],
                          { bareDrawStyle with
                              Stroke = Some(Binding.Static(Some "#102040"))
                              StrokeDash = Some [ 6.0; 2.5 ] }
                      ) ] }
        ))
        None

[<NodeFixture "Display/Drawing (all shapes + curve commands + styled bindings)">]
let drawing: Node<obj> =
    // Phase 524 — exercises Group nesting + every Shape case + all CurveCommand
    // variants + typed DrawStyle Bindings (Static colours/widths) + Title/Desc.
    node
        "drawing-1"
        (NodeKind.Drawing(
            { Defaults.drawing with
                ViewBox =
                    { MinX = 0.0
                      MinY = 0.0
                      Width = 200.0
                      Height = 100.0 }
                Shapes =
                    [ Shape.Rectangle(10.0, 10.0, 80.0, 40.0, Some 4.0, styledDraw "#3366cc" "#102040")
                      Shape.Line(0.0, 0.0, 200.0, 100.0, bareDrawStyle)
                      Shape.Polyline(
                          [ { X = 0.0; Y = 0.0 }; { X = 10.0; Y = 20.0 }; { X = 20.0; Y = 5.0 } ],
                          bareDrawStyle
                      )
                      Shape.Polygon(
                          [ { X = 100.0; Y = 10.0 }; { X = 120.0; Y = 30.0 }; { X = 90.0; Y = 40.0 } ],
                          styledDraw "#cc6633" "#402010"
                      )
                      Shape.Curve(
                          [ CurveCommand.MoveTo { X = 0.0; Y = 0.0 }
                            CurveCommand.LineTo { X = 10.0; Y = 10.0 }
                            CurveCommand.CubicTo({ X = 20.0; Y = 0.0 }, { X = 30.0; Y = 20.0 }, { X = 40.0; Y = 10.0 })
                            CurveCommand.QuadraticTo({ X = 50.0; Y = 0.0 }, { X = 60.0; Y = 10.0 })
                            CurveCommand.Close ],
                          bareDrawStyle
                      )
                      Shape.Circle(150.0, 50.0, 20.0, styledDraw "#33aa55" "#0a2010")
                      Shape.Ellipse(50.0, 80.0, 30.0, 15.0, bareDrawStyle)
                      Shape.Label(100.0, 90.0, TextSource.Literal "Revenue", labelTextStyle)
                      Shape.Group(
                          [ Shape.Circle(5.0, 5.0, 2.0, bareDrawStyle)
                            Shape.Line(0.0, 0.0, 10.0, 10.0, bareDrawStyle) ],
                          styledDraw "#999999" "#333333"
                      ) ]
                Style = styledDraw "#ffffff" "#000000"
                Title = Some(TextSource.Literal "Quarterly revenue chart")
                Description = Some(TextSource.Literal "A bar and line chart of revenue by quarter.") }
        ))
        None

[<NodeFixture "Display/Drawing (degenerate — empty)">]
let drawingMinimal: Node<obj> =
    // The degenerate drawing — empty shape list, all-default root style, no
    // title/description (the byte-minimal Drawing wire shape).
    node
        "drawing-empty"
        (NodeKind.Drawing(
            { Defaults.drawing with
                Style = bareDrawStyle }
        ))
        None

[<NodeFixture "Display/Drawing (Phase 3076 — full 2D surface manipulation: drag, pan, zoom, reset)">]
let drawingManipulation: Node<obj> =
    node
        "drawing-manipulation"
        (NodeKind.Drawing(
            { Defaults.drawing with
                ViewBox =
                    { MinX = 0.0
                      MinY = 0.0
                      Width = 100.0
                      Height = 68.0 }
                Shapes = [ Shape.Circle(50.0, 34.0, 12.0, styledDraw "#3366cc" "#102040") ]
                Style = bareDrawStyle
                Title = Some(TextSource.Literal "Interactive 2D surface")
                Manipulation =
                    Some
                        { X =
                            Some
                                { StateKey = "canvas.x"
                                  Initial = Some 0.0
                                  Min = None
                                  Max = None
                                  Sensitivity = Some 0.0314
                                  Step = Some 0.05 }
                          Y =
                            Some
                                { StateKey = "canvas.y"
                                  Initial = Some 0.4
                                  Min = Some -1.48
                                  Max = Some 1.48
                                  Sensitivity = Some -0.0314
                                  Step = Some 0.05 }
                          PanX =
                            Some
                                { StateKey = "canvas.panX"
                                  Initial = Some 0.0
                                  Min = Some -50.0
                                  Max = Some 50.0
                                  Sensitivity = None
                                  Step = None }
                          PanY =
                            Some
                                { StateKey = "canvas.panY"
                                  Initial = Some 0.0
                                  Min = Some -50.0
                                  Max = Some 50.0
                                  Sensitivity = None
                                  Step = None }
                          Zoom =
                            Some
                                { StateKey = "canvas.zoom"
                                  Initial = Some 1.0
                                  Min = Some 0.25
                                  Max = Some 4.0
                                  Sensitivity = None
                                  Step = None }
                          Reset = true } }
        ))
        None

[<NodeFixture "Display/Drawing (Phase 3076 — minimal single-axis manipulation omitting optional fields)">]
let drawingManipulationMinimal: Node<obj> =
    node
        "drawing-manipulation-minimal"
        (NodeKind.Drawing(
            { Defaults.drawing with
                Style = bareDrawStyle
                Manipulation =
                    Some
                        { Defaults.drawingManipulation with
                            X = Some(Defaults.drawingAxisBinding "canvas.x") } }
        ))
        None

[<NodeFixture "Display/Drawing (Phase 3077 — named 2D draggable handles with bounds, step and hitRadius)">]
let drawingHandles: Node<obj> =
    node
        "drawing-handles"
        (NodeKind.Drawing(
            { Defaults.drawing with
                ViewBox =
                    { MinX = 0.0
                      MinY = 0.0
                      Width = 100.0
                      Height = 64.0 }
                Shapes = [ Shape.Line(18.0, 20.0, 74.0, 44.0, styledDraw "#3366cc" "#102040") ]
                Style = bareDrawStyle
                Title = Some(TextSource.Literal "Draggable control points")
                Handles =
                    [ { Id = "pA"
                        Label = TextSource.Literal "Point A"
                        XStateKey = Some "pt.a.x"
                        YStateKey = Some "pt.a.y"
                        X = Some 18.0
                        Y = Some 20.0
                        XBounds = Some { Min = 4.0; Max = 96.0 }
                        YBounds = Some { Min = 4.0; Max = 60.0 }
                        Step = Some 1.0
                        HitRadius = Some 4.5
                        XScale = None
                        YScale = None }
                      { Id = "pB"
                        Label = TextSource.Bound(Binding.State("pt.b.label", Some "Point B"))
                        XStateKey = Some "pt.b.x"
                        YStateKey = Some "pt.b.y"
                        X = Some 74.0
                        Y = Some 44.0
                        XBounds = Some { Min = 4.0; Max = 96.0 }
                        YBounds = Some { Min = 4.0; Max = 60.0 }
                        Step = None
                        HitRadius = None
                        XScale = None
                        YScale = None } ] }
        ))
        None

/// Phase 3129 (D94) — handles that hold a value and not a place: a scale on each axis kind.
[<NodeFixture "Display/Drawing (Phase 3129 — handles on a scale: xScale and yScale)">]
let drawingHandlesOnAScale: Node<obj> =
    let on kind placeFrom placeTo valueFrom valueTo : DrawingScale =
        { Kind = kind
          PlaceFrom = placeFrom
          PlaceTo = placeTo
          ValueFrom = valueFrom
          ValueTo = valueTo }

    let along id label key place scale : DrawingHandle =
        { Defaults.drawingHandle id (TextSource.Literal label) with
            XStateKey = Some key
            Y = Some place
            XScale = Some scale }

    node
        "drawing-handles-scaled"
        (NodeKind.Drawing(
            { Defaults.drawing with
                ViewBox =
                    { MinX = 0.0
                      MinY = 0.0
                      Width = 120.0
                      Height = 80.0 }
                Shapes = [ Shape.Line(10.0, 10.0, 110.0, 10.0, styledDraw "#3366cc" "#102040") ]
                Style = bareDrawStyle
                Title = Some(TextSource.Literal "Values along a line")
                Handles =
                    [ { Defaults.drawingHandle "level" (TextSource.Literal "Level") with
                          YStateKey = Some "level"
                          X = Some 5.0
                          Y = Some 40.0
                          YBounds = Some { Min = 0.0; Max = 100.0 }
                          Step = Some 2.5
                          YScale = Some(on DrawingScaleKind.Linear 70.0 10.0 0.0 100.0) }
                      along "cost" "Cost" "cost" 20.0 (on DrawingScaleKind.Log10 10.0 110.0 1.0 10000.0)
                      along "gain" "Gain" "gain" 35.0 (on (DrawingScaleKind.SymLog 10.0) 10.0 110.0 -1000.0 1000.0)
                      along "launch" "Launch" "launch" 50.0 (on DrawingScaleKind.Day 10.0 110.0 20454.0 20819.0)
                      along
                          "cutover"
                          "Cut-over"
                          "cutover"
                          65.0
                          (on (DrawingScaleKind.Instant true) 10.0 110.0 1775030400000.0 1775116800000.0) ] }
        ))
        None

[<NodeFixture "Display/Drawing (Phase 3077 — 1D horizontal and vertical constrained handles)">]
let drawingHandles1d: Node<obj> =
    node
        "drawing-handles-1d"
        (NodeKind.Drawing(
            { Defaults.drawing with
                ViewBox =
                    { MinX = 0.0
                      MinY = 0.0
                      Width = 100.0
                      Height = 64.0 }
                Style = bareDrawStyle
                Handles =
                    [ { Defaults.drawingHandle "hx" (TextSource.Literal "Horizontal guide") with
                          XStateKey = Some "guide.x"
                          X = Some 25.0
                          Y = Some 32.0
                          XBounds = Some { Min = 10.0; Max = 90.0 } }
                      { Defaults.drawingHandle "hy" (TextSource.Literal "Vertical guide") with
                          YStateKey = Some "guide.y"
                          X = Some 50.0
                          Y = Some 16.0 } ] }
        ))
        None

[<NodeFixture "Display/Drawing (Phase 3077 — combined surface manipulation and draggable handles)">]
let drawingManipulationAndHandles: Node<obj> =
    node
        "drawing-manipulation-and-handles"
        (NodeKind.Drawing(
            { Defaults.drawing with
                ViewBox =
                    { MinX = 0.0
                      MinY = 0.0
                      Width = 100.0
                      Height = 68.0 }
                Shapes = [ Shape.Circle(50.0, 34.0, 10.0, styledDraw "#3366cc" "#102040") ]
                Style = bareDrawStyle
                Title = Some(TextSource.Literal "Surface with handles")
                Manipulation =
                    Some
                        { Defaults.drawingManipulation with
                            X = Some(Defaults.drawingAxisBinding "canvas.x")
                            Y = Some(Defaults.drawingAxisBinding "canvas.y")
                            Zoom = Some(Defaults.drawingAxisBinding "canvas.zoom")
                            Reset = true }
                Handles =
                    [ { Defaults.drawingHandle "focus" (TextSource.Literal "Focus point") with
                          XStateKey = Some "focus.x"
                          YStateKey = Some "focus.y"
                          X = Some 50.0
                          Y = Some 34.0
                          Step = Some 2.0 } ] }
        ))
        None

[<NodeFixture "Display/Drawing (Phase 877 — rotated Labels, incl. explicit 0 and 2-dp fraction)">]
let drawingRotatedLabels: Node<obj> =
    // Phase 877 — `Label` rotation. Pins the optional `rotation` field
    // cross-host over the three demands that motivated it, each with a
    // different sign / magnitude / anchor pairing, plus the cases where the
    // encoding is easy to get subtly wrong:
    //
    //   * a tilted category label      — -30°, Middle-anchored (the legibility
    //                                    default of the chart-style doctrine);
    //   * a vertical escalation        — -90°, End-anchored (the crowded case);
    //   * a rotated y-axis title       — +90° (opposite sign — pins that the
    //                                    convention is clockwise, not absolute);
    //   * a 2-dp fractional angle      — 12.34°, exercising the canonical
    //                                    rounding form on the wire (a whole
    //                                    number would let a host that truncates
    //                                    to integers pass by accident);
    //   * an explicit 0°               — PRESENT-and-zero is not the same wire
    //                                    shape as ABSENT, and a host that
    //                                    conflates them (omit-when-falsy) round-
    //                                    trips to different bytes. The whole
    //                                    "absent = byte-unchanged" guarantee
    //                                    rests on that distinction;
    //   * a negative fractional angle  — -0.5°, the sign × fraction combination.
    //
    // The unrotated label at the end keeps an omit-the-field shape in the same
    // fixture, so a host that emits `"rotation":null` fails here rather than
    // silently in some later chart.
    let rot (deg: float) (anchor: TextAnchor) : DrawStyle =
        { labelTextStyle with
            TextAnchor = Some anchor
            Rotation = Some deg }

    node
        "drawing-rotated-labels"
        (NodeKind.Drawing(
            { Defaults.drawing with
                ViewBox =
                    { MinX = 0.0
                      MinY = 0.0
                      Width = 200.0
                      Height = 120.0 }
                Shapes =
                    [ Shape.Label(30.0, 100.0, TextSource.Literal "Q1 2026", rot -30.0 TextAnchor.Middle)
                      Shape.Label(70.0, 100.0, TextSource.Literal "Q2 2026", rot -90.0 TextAnchor.End)
                      Shape.Label(8.0, 60.0, TextSource.Literal "Revenue", rot 90.0 TextAnchor.Middle)
                      Shape.Label(110.0, 100.0, TextSource.Literal "Fractional", rot 12.34 TextAnchor.Start)
                      Shape.Label(150.0, 100.0, TextSource.Literal "Explicit zero", rot 0.0 TextAnchor.Middle)
                      Shape.Label(180.0, 100.0, TextSource.Literal "Hairline", rot -0.5 TextAnchor.End)
                      Shape.Label(100.0, 20.0, TextSource.Literal "Upright", labelTextStyle) ]
                Style = bareDrawStyle
                Title = Some(TextSource.Literal "Rotated axis labels") }
        ))
        None

[<NodeFixture "Display/Drawing (Phase 883 — tipped shapes, incl. hostile text, Bound tip and explicit empty)">]
let drawingTippedShapes: Node<obj> =
    // Phase 883 — `DrawStyle.Tip`, the per-mark hover readout an emitter turns
    // into an SVG `<title>` CHILD of the shape's own element. This fixture pins
    // the field cross-host over the things that are easy to get subtly wrong:
    //
    //   * EVERY SHAPE, not just `Label`. Unlike the Phase 528.1 text cluster (and
    //     unlike `Rotation`, which would move geometry off `Label`), a tip is
    //     meaningful and inert on every shape — the marks a reader hovers are
    //     bars, wedges and points. Rectangle / Circle / Curve / Polyline / Group
    //     / Label all carry one here, so a host that wired the field into the
    //     Label arm alone fails on the second shape rather than silently in some
    //     later chart.
    //   * A LITERAL AND A BOUND tip. The slot is a full `TextSource`, so the
    //     canonical bare-string `Literal` form AND the tagged `Bound` envelope
    //     both have to survive; a host that special-cased "tip is a string"
    //     fails on the second.
    //   * THE MIDDLE-DOT SEPARATOR (U+00B7) in the chart lowering's own
    //     "Series · Category · value" shape — a non-ASCII character in a slot
    //     every host escapes and re-encodes.
    //   * HOSTILE TEXT. The tip is written into XML TEXT CONTENT and its source
    //     is a category string straight off an untrusted data feed, so the
    //     fixture carries a would-be script tag with all five escapable
    //     characters (`& < > " '`). This is a CODEC fixture, so what it pins is
    //     that the round-trip does not mangle those characters; the ESCAPING is
    //     the emitter's obligation and is tested in each host's renderer suite.
    //   * AN EXPLICITLY EMPTY tip. Present-and-empty is not the same wire shape
    //     as ABSENT, and `if (tip)` / `if tip:` is the natural — and wrong — test
    //     in the JavaScript and Python hosts. A host that omits it round-trips to
    //     different bytes, exactly as an omitted explicit `rotation: 0` would.
    //
    // The untipped shape at the end keeps an omit-the-field shape in the same
    // fixture, so a host that emits `"tip":null` fails here.
    let tipped (t: string) : DrawStyle =
        { bareDrawStyle with
            Fill = Some(Binding.Static(Some "#3366cc"))
            Tip = Some(TextSource.Literal t) }

    node
        "drawing-tipped-shapes"
        (NodeKind.Drawing(
            { Defaults.drawing with
                ViewBox =
                    { MinX = 0.0
                      MinY = 0.0
                      Width = 200.0
                      Height = 120.0 }
                Shapes =
                    [ Shape.Rectangle(10.0, 40.0, 30.0, 60.0, None, tipped "revenue · Q1 2026 · 1,234,567.89")
                      Shape.Circle(70.0, 60.0, 5.0, tipped "revenue · Q2 2026 · -0.5%")
                      Shape.Curve(
                          [ CurveCommand.MoveTo { X = 100.0; Y = 60.0 }
                            CurveCommand.LineTo { X = 130.0; Y = 60.0 }
                            CurveCommand.Close ],
                          tipped "share · Other · £42.00"
                      )
                      Shape.Polyline(
                          [ { X = 140.0; Y = 20.0 }; { X = 160.0; Y = 80.0 } ],
                          { bareDrawStyle with
                              Stroke = Some(Binding.Static(Some "#cc6633"))
                              // A SERIES-level mark names the series and nothing
                              // else: one element carries the whole line, so a
                              // single `<title>` cannot honestly report one point.
                              Tip = Some(TextSource.Literal "revenue") }
                      )
                      Shape.Group(
                          [ Shape.Circle(170.0, 100.0, 3.0, bareDrawStyle) ],
                          { bareDrawStyle with
                              Tip = Some(TextSource.Bound(Binding.Static(Some "resolved at render time"))) }
                      )
                      Shape.Label(
                          100.0,
                          110.0,
                          TextSource.Literal "Hover me",
                          { labelTextStyle with
                              Tip = Some(TextSource.Literal "<script>alert(\"xss\") & 'done'</script>") }
                      )
                      Shape.Ellipse(
                          30.0,
                          110.0,
                          6.0,
                          3.0,
                          { bareDrawStyle with
                              Tip = Some(TextSource.Literal "") }
                      )
                      Shape.Line(0.0, 0.0, 200.0, 0.0, bareDrawStyle) ]
                Style = bareDrawStyle
                Title = Some(TextSource.Literal "Tipped marks") }
        ))
        None


// ─── Non-finite sentinel fixtures (Phase 1063) ───────────────────────────
//
// `WIRE_FORMAT.md` §5 requires every host to EMIT the quoted `"NaN"` /
// `"Infinity"` / `"-Infinity"` sentinels for a non-finite number, and §7
// requires a decoder to ACCEPT them back **at a float slot**. Until Phase 1062
// that property held on some hosts and not others, so `decode → encode →
// decode` did not close on a document carrying a non-finite number and one
// host's canonical output was undecodable on another. §20's matrix note called
// it a round-trip hole; a Go fuzz leg then reached it unprompted within ~1,500
// generated inputs. These three fixtures are what stops it reopening silently.
//
// THREE fixtures, not one, and the reason is the per-slot-class measurement
// Phase 1062 took: the two lagging hosts each accepted the sentinels at SOME
// float slots and not others (Go's `floatStatic` accepted where its
// `expectNumber` refused), so "the host accepts sentinels" was never a
// well-formed claim. One fixture per distinct decoder path:
//
//   * a TYPED FLOAT SCALAR, including one inside a nested shape — the path most
//     hosts route through a single plain-number choke point serving ~35 slots;
//   * a float SEQUENCE ELEMENT — the same choke point on most hosts, a separate
//     one on some, and the case a scalar fixture cannot reach;
//   * a float behind a BINDING's `Static` ENVELOPE — the one class every host
//     already handled, kept precisely so a regression there is visible rather
//     than assumed impossible.
//
// These are ACCEPT cases. The counterexample policy's usual "land a reject
// fixture" does not apply: the defect was a conformant document being REFUSED,
// so the pin is that it decodes. The integer boundary is pinned separately by
// the corpus's two existing integer controls, which must keep refusing.

/// All three sentinels at typed float scalars (the `viewBox`), plus one at a
/// nested shape coordinate (`Circle.cx`). A host whose float guard sits at the
/// spec-record level but not inside `shapes` passes the first and fails the
/// second, which is why both are in one fixture.
[<NodeFixture "Display/Drawing (Phase 1063 — §5/§7 non-finite sentinels at typed float scalars and a nested shape coordinate)">]
let drawingNonfiniteSentinels: Node<obj> =
    node
        "drawing-nonfinite-sentinels"
        (NodeKind.Drawing(
            { Defaults.drawing with
                ViewBox =
                    { MinX = System.Double.NegativeInfinity
                      MinY = System.Double.NaN
                      Width = System.Double.PositiveInfinity
                      Height = 120.0 }
                Shapes = [ Shape.Circle(System.Double.NaN, 50.0, 20.0, bareDrawStyle) ]
                Style = bareDrawStyle
                Title = Some(TextSource.Literal "Non-finite sentinels at typed float slots") }
        ))
        None

/// A float SEQUENCE element. All three sentinels sit among finite neighbours,
/// so a host that special-cases a wholly-non-finite array — or that decides the
/// element type from the first element — is caught rather than flattered.
[<NodeFixture "Display/Sparkline (Phase 1063 — §5/§7 non-finite sentinels as float SEQUENCE elements)">]
let sparklineNonfiniteSentinel: Node<obj> =
    node
        "spark-nonfinite-sentinel"
        (NodeKind.Sparkline(
            { Defaults.sparkline with
                Source =
                    Binding.Static(
                        Some
                            [ 1.0
                              System.Double.NaN
                              3.0
                              System.Double.PositiveInfinity
                              System.Double.NegativeInfinity
                              5.0 ]
                    ) }
        ))
        None

/// A float behind a `Binding.Static` envelope, at two slots of one spec
/// (`value` and `trend`). The envelope path is the one class that was already
/// conformant on all five hosts when the hole was measured — pinned so that
/// stays a fact rather than an assumption.
[<NodeFixture "Display/Metric (Phase 1063 — §5/§7 non-finite sentinels behind a Binding.Static envelope)">]
let metricNonfiniteSentinel: Node<obj> =
    node
        "metric-nonfinite-sentinel"
        (NodeKind.Metric(
            { metricSpec with
                Value = Binding.Static(Some System.Double.PositiveInfinity)
                Trend = Some(Binding.Static(Some System.Double.NaN)) }
        ))
        None
    |> withBrandTone

[<NodeFixture "Display/Skeleton">]
let skeleton: Node<obj> =
    node "skel-1" (NodeKind.Skeleton({ Defaults.skeleton with Rows = 3 })) None

[<NodeFixture "Display/Callout">]
let callout: Node<obj> =
    { node
          "callout-1"
          (NodeKind.Callout(
              { Defaults.callout with
                  Heading = Some(TextSource.Literal "Heads up")
                  Body = TextSource.Literal "Live data is delayed."
                  Icon = Some "alert"
                  Dismissable = true }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Tone = ToneVariant.Warning } }

/// Phase 2538 (D104) — a dismissable Callout carrying an OnDismiss Action.
[<NodeFixture "Display/Callout (dismissable with onDismiss action)">]
let calloutOnDismiss: Node<obj> =
    { node
          "callout-on-dismiss-1"
          (NodeKind.Callout(
              { Defaults.callout with
                  Heading = Some(TextSource.Literal "Notice")
                  Body = TextSource.Literal "Export ready."
                  Dismissable = true
                  OnDismiss = Some(Action.Call("alerts.dismiss", Option.None, Option.None)) }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Tone = ToneVariant.Info } }

/// Phase 2538 (D104) — standalone Input Toggle in Switch appearance (default, omitted on wire).
[<NodeFixture "Input/Toggle (Switch appearance)">]
let toggleSwitch: Node<obj> =
    node
        "toggle-switch-1"
        (NodeKind.Toggle(
            { Defaults.toggle with
                Label = TextSource.Literal "Enable alerts"
                Value = Binding.State("alerts.enabled", Some true) }
        ))
        None

/// Phase 2538 (D104) — standalone Input Toggle in Checkbox appearance (emitted on wire).
[<NodeFixture "Input/Toggle (Checkbox appearance)">]
let toggleCheckbox: Node<obj> =
    node
        "toggle-checkbox-1"
        (NodeKind.Toggle(
            { Defaults.toggle with
                Label = TextSource.Literal "Include archived rows"
                Value = Binding.State("archive.include", Some false)
                Appearance = ToggleAppearance.Checkbox }
        ))
        None

/// Phase 2538 (D104) — positional tag sharing (§11.4 / D40): a Form carrying
/// FormFieldKind.Toggle beside a standalone NodeKind.Toggle in one tree.
[<NodeFixture "Input/Toggle beside the Toggle form field">]
let toggleNodeBesideToggleField: Node<obj> =
    let field: FormField<obj> =
        { Defaults.formField with
            Id = "notify"
            Label = TextSource.Literal "Email alerts"
            Kind = FormFieldKind.Toggle(Some(FieldValue.ofBool (Binding.State("notify", Some false))), Option.None) }

    let formNode: Node<obj> =
        node
            "prefs-form"
            (NodeKind.Form(
                { Defaults.form with
                    Fields = [ field ]
                    OnSubmit = Action.Chain []
                    SubmitLabel = TextSource.Literal "Save" }
            ))
            None

    let standalone: Node<obj> =
        node
            "compact-mode"
            (NodeKind.Toggle(
                { Defaults.toggle with
                    Label = TextSource.Literal "Compact mode"
                    Value = Binding.State("ui.compact", Some false)
                    Appearance = ToggleAppearance.Checkbox }
            ))
            None

    node
        "toggle-beside-toggle-field"
        (NodeKind.Box(
            { Defaults.box with
                Children = [ formNode; standalone ] }
        ))
        None

[<NodeFixture "Display/Progress">]
let progress: Node<obj> =
    { node
          "progress-1"
          (NodeKind.Progress(
              { Defaults.progress with
                  Fraction = Binding.Static(Some 0.42)
                  Label = Some(TextSource.Literal "Loading...") }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Tone = ToneVariant.Brand } }

[<NodeFixture "Display/LabelValueRow">]
let labelValueRow: Node<obj> =
    { node
          "lvr-1"
          (NodeKind.LabelValueRow(
              { Defaults.labelValueRow with
                  Label = TextSource.Literal "Total"
                  Value = Binding.Static(Some 42.0)
                  Format = CellFormat.Number(Some 2, None)
                  Help = Some(TextSource.Literal "Last 30 days") }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Emphasis = Emphasis.Loud } }

[<NodeFixture "Display/Fact">]
let fact: Node<obj> =
    // Exercises the full optional surface (tone / emphasis / help / icon) —
    // the minimal {label,value} form is pinned by the lenient fixture family.
    { node
          "fact-1"
          (NodeKind.Fact(
              { Defaults.fact with
                  Label = TextSource.Literal "Patient"
                  Value = TextSource.Literal "Alice Smith"
                  Icon = Some "user"
                  Help = Some(TextSource.Literal "Primary insured") }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Tone = ToneVariant.Brand
                    Emphasis = Emphasis.Loud } }

/// Phase 2535 — a cited figure: the reference names the Fact behind it. The value has the
/// shape of a content-addressed Fact id, 64 lowercase hex digits (WIRE_FORMAT.md §3.6.31).
[<NodeFixture "Display/Fact (Phase 2535 — a figure citing the Fact behind it)">]
let factReference: Node<obj> =
    node
        "fact-cited"
        (NodeKind.Fact(
            { Defaults.fact with
                Label = TextSource.Literal "Revenue"
                Value = TextSource.Literal "£412k"
                Reference = Some "9f04f29b27c86926a1c3e5d7b8f0a2c4e6d8f0a1b3c5d7e9f1a3b5c7d9e1f3a5" }
        ))
        None

/// Phase 2591 — a sentence citing one figure, whose label says what the number is for a screen
/// reader without being printed. The display text is the link's own (WIRE_FORMAT.md §3.6.32).
[<NodeFixture "Display/Markdown (Phase 2591 — a sentence citing one figure)">]
let markdownCitationOne: Node<obj> =
    node
        "markdown-citation-one"
        (NodeKind.Markdown(
            { Text = TextSource.Literal "Online.com took [23%](cite:share) of the category."
              Citations =
                [ { Name = "share"
                    Reference = "9f04f29b27c86926a1c3e5d7b8f0a2c4e6d8f0a1b3c5d7e9f1a3b5c7d9e1f3a5"
                    Label = Some(TextSource.Literal "Online share of category spend") } ] }
        ))
        None

/// Phase 2591 — a sentence citing several figures, in the three reference forms that occur.
[<NodeFixture "Display/Markdown (Phase 2591 — a sentence citing several figures)">]
let markdownCitationSeveral: Node<obj> =
    node
        "markdown-citation-several"
        (NodeKind.Markdown(
            { Text =
                TextSource.Literal
                    "Online.com took [23%](cite:share) from [£412k](cite:spend) placed by **[17](cite:brands)** brands, against a forecast of [about 20](cite:forecast)."
              Citations =
                [ { Name = "share"
                    Reference = "9f04f29b27c86926a1c3e5d7b8f0a2c4e6d8f0a1b3c5d7e9f1a3b5c7d9e1f3a5"
                    Label = Some(TextSource.Literal "Online share of category spend") }
                  { Name = "spend"
                    Reference = "fact:spend-q3"
                    Label = None }
                  { Name = "brands"
                    Reference = "fact:brands-q3"
                    Label = Some(TextSource.Literal "Brands placing") }
                  { Name = "forecast"
                    Reference = "fcst:brands-q4@2026-11-01"
                    Label = None } ] }
        ))
        None

/// Phase 2591 — a sentence citing nothing: the member is absent, and a `cite:` link in the
/// text is the dead link it has always been. The twin of `markdown-1` on the wire.
[<NodeFixture "Display/Markdown (Phase 2591 — a sentence citing nothing)">]
let markdownCitationNone: Node<obj> =
    node
        "markdown-citation-none"
        (NodeKind.Markdown(
            { Defaults.markdown with
                Text = TextSource.Literal "Online.com took [23%](cite:share) of the category." }
        ))
        None

/// Phase 819 — a duration Metric: the raw value counts MINUTES (80 → "1h
/// 20m" under Compact), and the trend slot carries the cell-vocabulary
/// RelativeTime parity case (a signed count of the unit).
[<NodeFixture "Display/Metric (Phase 819 — CellFormat.Duration value + cell RelativeTime trend)">]
let metricDuration: Node<obj> =
    node
        "metric-duration-1"
        (NodeKind.Metric(
            { Defaults.metric with
                Label = TextSource.Literal "Avg wait"
                Value = Binding.Static(Some 80.0)
                Format = CellFormat.Duration(DurationUnit.Minutes, DurationStyle.Compact)
                Trend = Some(Binding.Static(Some(-3.0)))
                TrendFormat = Some(CellFormat.RelativeTime RelativeTimeUnit.Minute)
                // Phase 867 - left at the default DELIBERATELY. A wait time is the
                // canonical `LowerIsBetter` quantity, so flipping it here would be
                // the natural edit - and it would move a pre-867 fixture's bytes,
                // which is the one thing the byte-unchanged assertion exists to
                // catch. The inverted case gets its OWN fixture below.
                TrendPolarity = TrendPolarity.HigherIsBetter }
        ))
        None

/// Phase 867 — the inverted-polarity metric: a falling wait time is an
/// IMPROVEMENT, and this is the only fixture in the corpus that says so. It
/// pins the one byte the slot exists to carry (`"trendPolarity":
/// "LowerIsBetter"`), so a host that decodes the field into nothing, or drops
/// it on re-encode, fails here rather than in a renderer nobody ran.
///
/// Its neighbour `metric-duration-1` is the same quantity WITHOUT the
/// declaration, deliberately: the pair is the whole demand — the same falling
/// number, read as an improvement under the declaration and as a regression
/// without it, with the numeric text identical in both.
[<NodeFixture "Display/Metric (Phase 867 — inverted trendPolarity: a falling wait time is an improvement)">]
let metricInvertedPolarity: Node<obj> =
    { node
          "metric-inverted-polarity"
          (NodeKind.Metric(
              { Defaults.metric with
                  Label = TextSource.Literal "Avg wait"
                  Value = Binding.Static(Some 80.0)
                  Format = CellFormat.Duration(DurationUnit.Minutes, DurationStyle.Compact)
                  Trend = Some(Binding.Static(Some(-0.0734)))
                  TrendFormat = Some(CellFormat.Percent(Some 2, None))
                  TrendPolarity = TrendPolarity.LowerIsBetter
                  // `tone` says the reading STANDS badly; the polarity says the
                  // quantity is IMPROVING. Both at once, on one node, is exactly
                  // the case a single `tone` slot could never express.
                  Subtext = Some(TextSource.Literal "still above target") }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Tone = ToneVariant.Warning } }

/// Phase 2472 — a figure compared against two periods at once, the trading-screen
/// shape: each comparison is its own trend line with its own label, glyph and
/// sentiment. No primary `trend` — the comparisons carry the whole story — and
/// both keep the default polarity, so `polarity` is absent and `format` present.
[<NodeFixture "Display/Metric (Phase 2472 — two comparisons, each its own trend line)">]
let metricTwoComparisons: Node<obj> =
    node
        "metric-two-comparisons"
        (NodeKind.Metric(
            { Defaults.metric with
                Label = TextSource.Literal "Orders yesterday"
                Value = Binding.Static(Some 1284.0)
                Format = CellFormat.Number(Some 0, None)
                Comparisons =
                    [ { Label = TextSource.Literal "vs same day last week"
                        Value = Binding.Static(Some 0.042)
                        Format = CellFormat.Percent(Some 1, None)
                        Polarity = TrendPolarity.HigherIsBetter }
                      { Label = TextSource.Literal "vs same day last year"
                        Value = Binding.Static(Some(-0.031))
                        Format = CellFormat.Percent(Some 1, None)
                        Polarity = TrendPolarity.HigherIsBetter } ] }
        ))
        None

/// Phase 2472 — the primary trend and one further comparison on an inverted
/// quantity: the comparison declares `polarity` (a falling wait time is an
/// improvement against last year too) and leaves `format` at its omitted
/// default, so this fixture pins the other half of the record's omission rules.
[<NodeFixture "Display/Metric (Phase 2472 — a trend plus an inverted-polarity comparison)">]
let metricComparisonInverted: Node<obj> =
    node
        "metric-comparison-inverted"
        (NodeKind.Metric(
            { Defaults.metric with
                Label = TextSource.Literal "Avg wait"
                Value = Binding.Static(Some 80.0)
                Trend = Some(Binding.Static(Some(-0.0734)))
                TrendFormat = Some(CellFormat.Percent(Some 2, None))
                TrendPolarity = TrendPolarity.LowerIsBetter
                Comparisons =
                    [ { Label = TextSource.Literal "minutes vs last year"
                        Value = Binding.Static(Some 12.0)
                        Format = CellFormat.None
                        Polarity = TrendPolarity.LowerIsBetter } ]
                Subtext = Some(TextSource.Literal "trend is vs last week") }
        ))
        None

/// Phase 821 — the standalone icon-only display kind, decorative form: no
/// label (renderers emit `aria-hidden="true"`), non-default `size` so the
/// optional key appears on the wire, default tone omitted.
[<NodeFixture "Display/Icon (Phase 821 — decorative, no label, Large)">]
let iconDecorative: Node<obj> =
    node
        "icon-1"
        (NodeKind.Icon(
            { Defaults.icon with
                Icon = "sparkles"
                Size = IconSize.Large
                Label = None }
        ))
        None

// ─── Layout fixtures ─────────────────────────────────────────────────────

[<NodeFixture "Layout/Dashboard (empty)">]
let dashboardEmpty: Node<obj> =
    node
        "dash-empty"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Auto
                Role = BoxRole.Section
                Children = [] }
        ))
        None

/// Phase 1472 — the motivating document, whole: a right-to-left container
/// holding prose in that direction and ONE value that reads the other way.
///
/// The reference number is not styled — it is DECLARED. Without the
/// declaration the bidirectional algorithm resolves the run from the
/// surrounding context and the reader reads its digits back in the wrong
/// order, which is a correctness failure rather than a presentational one
/// (WCAG 1.3.2, Meaningful Sequence). It is also a statement only this
/// document can make: a host is handed the string and cannot know that it is
/// an opaque identifier rather than more prose.
///
/// Every `style` here carries exactly one member, for the reason above.
[<NodeFixture "Layout/Box (Phase 1472 an Ltr value isolated inside Rtl prose)">]
let styleDirectionIsolatedValue: Node<obj> =
    { node
          "style-direction-isolated-1"
          (NodeKind.Box(
              { Defaults.box with
                  Children =
                      [ node
                            "style-direction-prose-1"
                            (NodeKind.Markdown(
                                { Defaults.markdown with
                                    Text = TextSource.Literal "מספר האסמכתא שלך הוא" }
                            ))
                            None
                        { node
                              "style-direction-reference-1"
                              (NodeKind.Badge(
                                  { Defaults.badge with
                                      Label = TextSource.Literal "RR123456789IL" }
                              ))
                              None with
                            Style =
                                Some
                                    { defaultStyle with
                                        Direction = TextDirection.Ltr } } ] }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Direction = TextDirection.Rtl } }

/// Phase 1473 — the motivating document for `keepTogether`: a totals block that
/// reads wrong when halved.
///
/// Exactly ONE new member is set, and that is the point. A fixture that also
/// declared `breakBefore` could decode with `keepTogether` silently dropped and
/// still round-trip, proving nothing about the slot it was written for. The
/// fact declared here is not available to the host any other way: a formatter
/// laying out pages sees three boxes, and nothing in the rendering says these
/// three lines are one thing.
[<NodeFixture "Layout/Box (Phase 1473 keepTogether, the only new member)">]
let boxKeepTogether: Node<obj> =
    node
        "box-keep-together-1"
        (NodeKind.Box(
            { Defaults.box with
                Role = BoxRole.Section
                Heading = Some(TextSource.Literal "Totals")
                Children =
                    [ node
                          "box-keep-together-net-1"
                          (NodeKind.Markdown(
                              { Defaults.markdown with
                                  Text = TextSource.Literal "Net 1,200.00" }
                          ))
                          None
                      node
                          "box-keep-together-vat-1"
                          (NodeKind.Markdown(
                              { Defaults.markdown with
                                  Text = TextSource.Literal "VAT 240.00" }
                          ))
                          None
                      node
                          "box-keep-together-gross-1"
                          (NodeKind.Markdown(
                              { Defaults.markdown with
                                  Text = TextSource.Literal "Gross 1,440.00" }
                          ))
                          None ]
                KeepTogether = true }
        ))
        None

/// Phase 1473 — `breakBefore`, alone, on its own vector for the same
/// one-member reason. A section that starts on a fresh page; nothing here names
/// the page, only the boundary before this subtree.
[<NodeFixture "Layout/Box (Phase 1473 breakBefore, the only new member)">]
let boxBreakBefore: Node<obj> =
    node
        "box-break-before-1"
        (NodeKind.Box(
            { Defaults.box with
                Children =
                    [ node
                          "box-break-before-body-1"
                          (NodeKind.Markdown(
                              { Defaults.markdown with
                                  Text = TextSource.Literal "Appendix A" }
                          ))
                          None ]
                BreakBefore = true }
        ))
        None

/// Phase 3179 (D80) — container-scoped `--fuaran-*` theme overrides on an
/// unheaded flex `Box`.
[<NodeFixture "Layout/Box (Phase 3179 container-scoped themeScope)">]
let boxThemeScope: Node<obj> =
    node
        "box-theme-scope-1"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Flex(Orientation.Vertical, false, Some 12)
                Children =
                    [ node
                          "box-theme-scope-child-1"
                          (NodeKind.Markdown(
                              { Defaults.markdown with
                                  Text = TextSource.Literal "Scoped container body" }
                          ))
                          None ]
                ThemeScope = Some(Map.ofList [ "--fuaran-color-primary", "#0f766e"; "--fuaran-surface-bg", "#f8fafc" ]) }
        ))
        None

/// Phase 3179 (D80) — headed `Box` carrying `ThemeScope` on the outer role
/// element so header and body share the scope.
[<NodeFixture "Layout/Box (Phase 3179 headed Box with themeScope)">]
let boxHeadedThemeScope: Node<obj> =
    node
        "box-headed-theme-scope-1"
        (NodeKind.Box(
            { Defaults.box with
                Role = BoxRole.Section
                Heading = Some(TextSource.Literal "Partner Brand Panel")
                Children =
                    [ node
                          "box-headed-theme-scope-child-1"
                          (NodeKind.Markdown(
                              { Defaults.markdown with
                                  Text = TextSource.Literal "Scoped headed body" }
                          ))
                          None ]
                ThemeScope = Some(Map.ofList [ "--fuaran-color-primary", "#7c3aed" ]) }
        ))
        None

/// Phase 3180 (D81) — focusable `Box` carrying bounded `KeyBindings`.
[<NodeFixture "Layout/Box (Phase 3180 bounded keyBindings)">]
let boxKeyBindings: Node<obj> =
    node
        "box-key-bindings-1"
        (NodeKind.Box(
            { Defaults.box with
                Role = BoxRole.Section
                Layout = BoxLayout.Flex(Orientation.Vertical, false, Some 8)
                Children = [ markdown ]
                KeyBindings =
                    [ { Key = BoxKey.ArrowUp
                        Action = Action.SetState("focus-idx", Some(JInt 0), None) }
                      { Key = BoxKey.Enter
                        Action = Action.Chain [] }
                      { Key = BoxKey.Escape
                        Action = Action.Notify("box-dismissed", JBool true) } ] }
        ))
        None

[<NodeFixture "Layout/Stack">]
let stack: Node<obj> =
    node
        "stack-1"
        (NodeKind.Box(
            { Defaults.box with
                Children = [ metric; markdown ] }
        ))
        None

[<NodeFixture "Layout/Grid">]
let gridLayout: Node<obj> =
    node
        "glayout-1"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Grid(12, None, None)
                Children = [ metric ] }
        ))
        None

// Irregular-grid round-trip fixture exercising
// the additive `TemplateColumns` escape. Three sibling fixtures cover
// the canonical CSS-grammar shapes the migration doc names: simple ratio
// `1fr 2fr`, fixed-plus-flex `100px repeat(3, minmax(30px, 1fr))`, and
// auto-fit `repeat(auto-fit, minmax(150px, 1fr))`.
[<NodeFixture "Layout/Grid (TemplateColumns 1fr 2fr ratio)">]
let gridLayoutTemplatedRatio: Node<obj> =
    node
        "glayout-tpl-ratio"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Grid(2, Some "1fr 2fr", None)
                Children = [ metric ] }
        ))
        None

[<NodeFixture "Layout/Grid (TemplateColumns 100px + repeat fixed-plus-flex)">]
let gridLayoutTemplatedFixedPlusFlex: Node<obj> =
    node
        "glayout-tpl-fixed"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Grid(4, Some "100px repeat(3, minmax(30px, 1fr))", None)
                Children = [ metric ] }
        ))
        None

[<NodeFixture "Layout/Grid (TemplateColumns auto-fit minmax)">]
let gridLayoutTemplatedAutoFit: Node<obj> =
    node
        "glayout-tpl-autofit"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Grid(1, Some "repeat(auto-fit, minmax(150px, 1fr))", None)
                Children = [ metric ] }
        ))
        None

// Phase 1082 — column-fill. Two children rather than the grid fixtures' one:
// masonry is a statement about how children DISTRIBUTE between columns, and a
// single-child container cannot exhibit it. The `Masonry` case carries `cols`
// and `gap` and no `templateColumns`, so these two fixtures are its complete
// field surface — the second exists because `gap` is omitted-when-None and
// would otherwise never appear on the wire, which is exactly the gap the IDL's
// own comment records against the `Flex` and `Grid` cases.
[<NodeFixture "Layout/Masonry (Phase 1082 — column-fill, three columns)">]
let masonryLayout: Node<obj> =
    node
        "masonry-1"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Masonry(3, None)
                Children = [ metric; markdown ] }
        ))
        None

[<NodeFixture "Layout/Masonry (Phase 1082 — explicit gap)">]
let masonryLayoutGap: Node<obj> =
    node
        "masonry-gap"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Masonry(4, Some 16)
                Children = [ metric; markdown ] }
        ))
        None

[<NodeFixture "Layout/SplitPanel">]
let splitPanel: Node<obj> =
    node
        "split-1"
        (NodeKind.SplitPanel(
            { Defaults.splitPanel with
                Weight = 0.6
                Children = [ metric; markdown ] }
        ))
        None

/// Phase 3342 (D119) — interactive resizable and collapsible `SplitPanel`
/// declaring `weightStateKey`, `collapsedStateKey`, `minWeight`, and `maxWeight`,
/// exercising WAI-ARIA `role="separator"`, collapse toggle, and clamping bounds.
[<NodeFixture "Layout/SplitPanel (Phase 3342 - interactive resizable and collapsible SplitPanel via weightStateKey, collapsedStateKey, minWeight, and maxWeight)">]
let splitPanelResizable1: Node<obj> =
    node
        "splitpanel-resizable-1"
        (NodeKind.SplitPanel(
            { Defaults.splitPanel with
                Weight = 0.35
                WeightStateKey = Some "workbench.splitWeight"
                CollapsedStateKey = Some "workbench.navCollapsed"
                MinWeight = Some 0.2
                MaxWeight = Some 0.8
                Children =
                    [ node
                          "split-nav"
                          (NodeKind.Box(
                              { Defaults.box with
                                  Heading = Some(TextSource.Literal "Explorer")
                                  Children =
                                      [ node
                                            "split-nav-text"
                                            (NodeKind.Text { Text = TextSource.Literal "Navigation pane" })
                                            None ] }
                          ))
                          None
                      node
                          "split-detail"
                          (NodeKind.Box(
                              { Defaults.box with
                                  Heading = Some(TextSource.Literal "Inspector")
                                  Children =
                                      [ node
                                            "split-detail-text"
                                            (NodeKind.Text { Text = TextSource.Literal "Detail pane" })
                                            None ] }
                          ))
                          None ] }
        ))
        None

[<NodeFixture "Layout/Tabs">]
let tabs: Node<obj> =
    node
        "tabs-1"
        (NodeKind.Tabs(
            { Defaults.tabs with
                Children = [ metric ]
                // `Some` (Phase 426) — keeps the `"onSelect":"<closure>"`
                // sentinel on the wire, so this fixture stays byte-identical
                // to the pre-426 corpus (the closure-authored shape).
                OnSelect = Some(fun _ -> Action.Chain []) }
        ))
        None

// Tabs with TabHeaders + TabTags + ActiveTag wire
// surface. Exercises the additive optional fields end-to-end. The two
// children are simple Markdown leaves; the headers carry mixed icon /
// disabled state to exercise the full TabHeader record.
[<NodeFixture "Layout/Tabs (explicit headers + tags + activeTag)">]
let tabsExplicitHeaders: Node<obj> =
    node
        "tabs-explicit-1"
        (NodeKind.Tabs(
            { Defaults.tabs with
                Children = [ markdown; sparkline ]
                // Non-zero ActiveIndex (Phase 126) — exercises the
                // now-carried selected-tab binding round-tripping a value
                // other than the default 0.
                ActiveIndex = Binding.Static(Some 1)
                OnSelect = Some(fun _ -> Action.Chain [])
                TabHeaders =
                    Some
                        [ { Defaults.tabHeader with
                              Label = TextSource.Literal "Overview"
                              Icon = Some "overview-glyph"
                              Disabled = Option.None }
                          { Defaults.tabHeader with
                              Label = TextSource.Literal "Detail"
                              Icon = Option.None
                              Disabled = Some(Binding.Static(Some false)) } ]
                TabTags = Some [ "overview"; "detail" ]
                ActiveTag = Some(Binding.Static(Some "overview")) }
        ))
        None

/// Phase 841 — the composite structural-wrap fixture.
///
/// The rule→fixture coverage matrix (`docs/tools/coverage-matrix.json`) found
/// `idiom:container-in-wrapper` exercised by ZERO fixtures in the whole corpus: no
/// tree anywhere puts a container INSIDE a wrapper, so the commonest screen shape
/// there is — a tabbed view whose panels are cards — had nothing an author could copy,
/// and every wrapper fixture held bare leaves.
///
/// It is deliberately dense rather than minimal: one tree absorbs three thinly-covered
/// classes so it can replace several sparse singles. Containers nested inside a `Tabs`
/// wrapper; an explicit `Grid` box layout beside a `Flex` one; and controls arriving
/// PRE-FILLED — a `Static` value on both the text and the choice field, which is the
/// shape a prompt naming a default asks for and which no existing wrapper fixture
/// shows. Every optional handler slot is omitted: this is the self-wiring emission
/// shape, not the closure-authored one.
[<NodeFixture "Layout/Tabs (composite — containers inside a wrapper, grid panel, pre-filled controls)">]
let compositeTabsPanels: Node<obj> =
    let nameField: FormField<obj> =
        { Defaults.formField with
            Id = "displayName"
            Label = TextSource.Literal "Display name"
            Kind = FormFieldKind.Text(Some(FieldValue.ofText (Binding.Static(Some "Ada Lovelace"))), Option.None)
            Required = true }

    let themeField: FormField<obj> =
        { Defaults.formField with
            Id = "theme"
            Label = TextSource.Literal "Theme"
            Kind =
                FormFieldKind.Choice(
                    Binding.Static(
                        Some
                            [ { Value = "light"
                                Label = TextSource.Literal "Light" }
                              { Value = "dark"
                                Label = TextSource.Literal "Dark" } ]
                    ),
                    Some(FieldValue.ofText (Binding.Static(Some "dark"))),
                    Option.None
                )
            Required = true }

    let preferencesForm: Node<obj> =
        node
            "preferences-form"
            (NodeKind.Form(
                { Defaults.form with
                    Fields = [ nameField; themeField ]
                    OnSubmit = Action.Call("/api/preferences", Option.None, Option.None)
                    SubmitLabel = TextSource.Literal "Save preferences" }
            ))
            None

    let overviewPanel: Node<obj> =
        node
            "overview-panel"
            (NodeKind.Box(
                { Defaults.box with
                    Layout = BoxLayout.Grid(2, Option.None, Some 16)
                    Role = BoxRole.Section
                    Heading = Some(TextSource.Literal "This month")
                    // Sparkline + Badge rather than the fat shared `metric`: this tree is
                    // meant to SUPERSEDE `tabs-explicit-1` as the pack's Tabs exemplar, so
                    // it has to carry that fixture's leaf vocabulary, and Metric is already
                    // exemplified several times over while Sparkline is exemplified once.
                    Children = [ sparkline; badge ] }
            ))
            None

    let settingsPanel: Node<obj> =
        node
            "settings-panel"
            (NodeKind.Box(
                { Defaults.box with
                    Layout = BoxLayout.Flex(Orientation.Vertical, false, Some 12)
                    Role = BoxRole.Section
                    Heading = Some(TextSource.Literal "Preferences")
                    Children = [ preferencesForm ] }
            ))
            None

    node
        "composite-tabs-panels"
        (NodeKind.Tabs(
            { Defaults.tabs with
                Children = [ overviewPanel; settingsPanel ]
                TabHeaders =
                    Some
                        [ { Defaults.tabHeader with
                              Label = TextSource.Literal "Overview"
                              Icon = Some "chart-glyph"
                              Disabled = Option.None }
                          { Defaults.tabHeader with
                              Label = TextSource.Literal "Settings"
                              Icon = Option.None
                              Disabled = Some(Binding.Static(Some false)) } ]
                TabTags = Some [ "overview"; "settings" ]
                ActiveTag = Some(Binding.Static(Some "overview")) }
        ))
        None

[<NodeFixture "Layout/Card">]
let card: Node<obj> =
    node
        "card-1"
        (NodeKind.Box(
            { Defaults.box with
                Role = BoxRole.Section
                Heading = Some(TextSource.Literal "Insights")
                Children = [ metric ] }
        ))
        None

[<NodeFixture "Layout/Stepper">]
let stepper: Node<obj> =
    node
        "step-1"
        (NodeKind.Stepper(
            { Defaults.stepper with
                ActiveStep = Binding.Static(Some 1)
                Children = [ markdown; withId "markdown-2" markdown ]
                // `Some` (Phase 692–694 swap) — the slot is optional now; Some
                // keeps the `"onSelect":"<closure>"` sentinel on the wire.
                OnSelect = Some(fun _ -> Action.Chain []) }
        ))
        None

/// Phase 2328 — `Stepper.onSelect` is OPTIONAL in the IDL: a stepper with no
/// select handler carries no `onSelect` member (fuaran#2298, #2315).
[<NodeFixture "Layout/Stepper (Phase 2328 — onSelect OMITTED)">]
let stepperNoSelect: Node<obj> =
    node
        "stepper-no-onselect"
        (NodeKind.Stepper(
            { Defaults.stepper with
                ActiveStep = Binding.Static(Some 1)
                Children = [ markdown; withId "markdown-2" markdown ]
                OnSelect = None }
        ))
        None

[<NodeFixture "Layout/SummaryList">]
let summaryList: Node<obj> =
    node
        "summary-1"
        (NodeKind.SummaryList(
            { Defaults.summaryList with
                Heading = Some(TextSource.Literal "Stats")
                Children = [ labelValueRow ] }
        ))
        None

[<NodeFixture "Layout/Disclosure">]
let disclosure: Node<obj> =
    // Typed accordion. Round-trips heading + Open binding +
    // DefaultOpen + Children — every encoder-side wire field. `OnToggle = None`
    // (Phase 426): the pre-426 encoder never emitted the handler, so the
    // handler-free shape keeps this fixture byte-identical (a `Some` closure
    // would now add the `"onToggle":"<closure>"` sentinel).
    node
        "discl-1"
        (NodeKind.Disclosure(
            { Defaults.disclosure with
                Heading = TextSource.Literal "Additional entitlements"
                Children = [ markdown ]
                DefaultOpen = true }
        ))
        None

[<NodeFixture "Layout/Modal (heading + child + onDismiss)">]
let modal: Node<obj> =
    // Phase 289 — overlay dialog. Heading (Some) + child + OnDismiss action +
    // Open binding all round-trip; OnDismiss is a wire-survivable Action
    // (Chain []), unlike the renderer-only closures (Tabs.OnSelect). `Some`
    // (Phase 426) keeps the encoded action on the wire, byte-identical.
    node
        "modal-1"
        (NodeKind.Modal(
            { Defaults.modal with
                Heading = Some(TextSource.Literal "Confirm")
                Children = [ markdown ]
                OnDismiss = Some(Action.Chain []) }
        ))
        None

/// Phase 1119 — the anchored popover: `modality` PRESENT (the non-default), an
/// `anchor` naming the control it opens from, and an `open` bound to state so a
/// host has something to toggle. This is the interactive shape.
///
/// The heading and the dismiss affordance are kept deliberately: a popover is a
/// dialog, not a tooltip, and a vector without them would leave the whole
/// `fuaran-popover-heading` / `-dismiss` half of the class family unexercised.
[<NodeFixture "Layout/Modal (Phase 1119 — Popover modality, anchored, state-bound open)">]
let popoverAnchored: Node<obj> =
    node
        "popover-anchored-1"
        (NodeKind.Modal(
            { Defaults.modal with
                Heading = Some(TextSource.Literal "Choose a colour")
                Children = [ markdown ]
                Open = Binding.State("swatchOpen", Some false)
                Modality = ModalityKind.Popover
                Anchor = Some "swatch" }
        ))
        None

/// Phase 1119 — the SSR-floor vector: a popover whose `open` is a STATIC true,
/// so a no-script host renders it. It is the executable form of the normative
/// statement in `WIRE_FORMAT.md` §3.6.11 — a statically-open popover renders in
/// flow at the position the node occupies, with no scrim and no `aria-modal` —
/// and it is why the `open` binding differs from the vector above rather than
/// being a second copy of it.
[<NodeFixture "Layout/Modal (Phase 1119 — Popover, statically open: the SSR floor)">]
let popoverOpen: Node<obj> =
    node
        "popover-open-1"
        (NodeKind.Modal(
            { Defaults.modal with
                Children = [ markdown ]
                Open = Binding.Static(Some true)
                Modality = ModalityKind.Popover
                Anchor = Some "help-trigger" }
        ))
        None

[<NodeFixture "Layout/ScrollArea (vertical, maxHeight)">]
let scrollArea: Node<obj> =
    // Phase 289 — vertical scroll container with a maxHeight bound present and
    // maxWidth absent (exercises the omit-when-None path).
    node
        "scroll-1"
        (NodeKind.ScrollArea(
            { Defaults.scrollArea with
                Children = [ markdown ]
                MaxHeight = Some 320 }
        ))
        None

/// Phase 3180 (D81) — `ScrollArea` declaratively following end of content.
[<NodeFixture "Layout/ScrollArea (Phase 3180 followEnd)">]
let scrollAreaFollowEnd: Node<obj> =
    node
        "scroll-follow-end-1"
        (NodeKind.ScrollArea(
            { Defaults.scrollArea with
                Children = [ markdown ]
                MaxHeight = Some 240
                FollowEnd = true }
        ))
        None

// ─── Input fixtures ──────────────────────────────────────────────────────

let private placeholderChain: Action<obj> = Action.Chain []

[<NodeFixture "Input/Form (all fields)">]
let formAllFields: Node<obj> =
    let textField: FormField<obj> =
        { Defaults.formField with
            Id = "name"
            Label = TextSource.Literal "Name"
            Kind =
                FormFieldKind.Text(
                    Some(FieldValue.ofText (Binding.Static(Some ""))),
                    Some(FieldChange.ofText (fun _ -> placeholderChain))
                )
            Required = true
            Help = Some(TextSource.Literal "Full legal name") }

    let numberField: FormField<obj> =
        { Defaults.formField with
            Id = "age"
            Label = TextSource.Literal "Age"
            Kind =
                FormFieldKind.Number(
                    Some(FieldValue.ofNumber (Binding.Static(Some 0.0))),
                    Some(FieldChange.ofNumber (fun _ -> placeholderChain))
                ) }

    let checkboxField: FormField<obj> =
        { Defaults.formField with
            Id = "agree"
            Label = TextSource.Literal "I agree"
            Kind =
                FormFieldKind.Checkbox(
                    Some(FieldValue.ofBool (Binding.Static(Some false))),
                    Some(FieldChange.ofBool (fun _ -> placeholderChain))
                )
            Required = true }

    let choiceField: FormField<obj> =
        { Defaults.formField with
            Id = "tier"
            Label = TextSource.Literal "Tier"
            Kind =
                FormFieldKind.Choice(
                    Binding.Static(
                        Some
                            [ { Value = "basic"
                                Label = TextSource.Literal "Basic" }
                              { Value = "pro"
                                Label = TextSource.Literal "Pro" } ]
                    ),
                    Some(FieldValue.ofText (Binding.Static(Some "basic"))),
                    Some(FieldChange.ofChoice (fun _ -> placeholderChain))
                ) }

    let textareaField: FormField<obj> =
        { Defaults.formField with
            Id = "notes"
            Label = TextSource.Literal "Notes"
            Kind =
                FormFieldKind.TextArea(
                    Some(FieldValue.ofText (Binding.Static(Some ""))),
                    Some(FieldChange.ofText (fun _ -> placeholderChain)),
                    5
                ) }

    node
        "form-1"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ textField; numberField; checkboxField; choiceField; textareaField ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Save"
                // Phase 130: bound form-level disabled-state (the
                // interactive-state class-fix); exercises the new optional
                // slot in the corpus round-trip.
                Disabled = Some(Binding.State("formBusy", Some false)) }
        ))
        None

/// Round-trip cover for the parallel-additive
/// `FormFieldKind.RangedNumber` case. Exercises every combination of
/// present/absent Min, Max, Step so the canonical-JSON encoder's
/// omit-when-None discipline and the decoder's optional-field branch
/// stay in lockstep.
[<NodeFixture "Input/Form (RangedNumber — all/min-only/no bounds)">]
let formRangedNumber: Node<obj> =
    let allBoundsField: FormField<obj> =
        { Defaults.formField with
            Id = "year"
            Label = TextSource.Literal "Year"
            Kind =
                FormFieldKind.RangedNumber(
                    Some(FieldValue.ofNumber (Binding.Static(Some 2024.0))),
                    Some(FieldChange.ofNumber (fun _ -> placeholderChain)),
                    Some 1979.0,
                    Some 2028.0,
                    Some 1.0
                )
            Required = true }

    let minOnlyField: FormField<obj> =
        { Defaults.formField with
            Id = "years"
            Label = TextSource.Literal "Years contributed"
            Kind =
                FormFieldKind.RangedNumber(
                    Some(FieldValue.ofNumber (Binding.Static(Some 10.0))),
                    Some(FieldChange.ofNumber (fun _ -> placeholderChain)),
                    Some 0.0,
                    None,
                    None
                ) }

    let noBoundsField: FormField<obj> =
        { Defaults.formField with
            Id = "amount"
            Label = TextSource.Literal "Amount"
            Kind =
                FormFieldKind.RangedNumber(
                    Some(FieldValue.ofNumber (Binding.Static(Some 100.0))),
                    Some(FieldChange.ofNumber (fun _ -> placeholderChain)),
                    None,
                    None,
                    None
                ) }

    node
        "form-ranged"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ allBoundsField; minOnlyField; noBoundsField ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

/// Phase 3180 (D81) — single-thumb `FormFieldKind.Slider` (stepped + unit, and minimal).
[<NodeFixture "Input/Form (Phase 3180 Slider — full and minimal)">]
let formSlider: Node<obj> =
    let steppedWithUnit: FormField<obj> =
        { Defaults.formField with
            Id = "gain"
            Label = TextSource.Literal "Gain"
            Kind =
                FormFieldKind.Slider(
                    100.0,
                    0.0,
                    Some(FieldChange.ofNumber (fun _ -> placeholderChain)),
                    Some 5.0,
                    Some "dB",
                    Some(FieldValue.ofNumber (Binding.Static(Some 25.0)))
                ) }

    let minimalSlider: FormField<obj> =
        { Defaults.formField with
            Id = "opacity"
            Label = TextSource.Literal "Opacity"
            Kind = FormFieldKind.Slider(1.0, 0.0, Option.None, Option.None, Option.None, Option.None) }

    node
        "form-slider"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ steppedWithUnit; minimalSlider ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Apply" }
        ))
        None

/// Phase 3180 (D81) — `Filters` bar with declarative `Slider` chip.
[<NodeFixture "Input/Filters (Phase 3180 Slider chip)">]
let filtersSlider: Node<obj> =
    let sliderChip: FilterSpec<obj> =
        { Defaults.filter with
            Name = "cutoff"
            Label = TextSource.Literal "Cutoff"
            Kind = FormFieldKind.Slider(200.0, 20.0, Option.None, Some 10.0, Some "Hz", Option.None) }

    node "filters-slider" (NodeKind.Filters { Items = [ sliderChip ] }) None

/// Phase 3364 (D108) — `Filters` bar with enabled and disabled filter chips (static & state-bound).
[<NodeFixture "Input/Filters (Phase 3364 disabled chips)">]
let filtersDisabledChip: Node<obj> =
    let enabledSearch: FilterSpec<obj> =
        { Defaults.filter with
            Name = "search"
            Label = TextSource.Literal "Search"
            Kind = FormFieldKind.Text(Option.None, Option.None) }

    let disabledChoice: FilterSpec<obj> =
        { Defaults.filter with
            Name = "comparison"
            Label = TextSource.Literal "Comparison"
            Kind =
                FormFieldKind.Choice(
                    Binding.Static(
                        Some
                            [ { Label = TextSource.Literal "Prior year"
                                Value = "py" }
                              { Label = TextSource.Literal "Budget"
                                Value = "budget" } ]
                    ),
                    Option.None,
                    Option.None
                )
            Disabled = Some(Binding.Static(Some true)) }

    let stateDisabledSegmented: FilterSpec<obj> =
        { Defaults.filter with
            Name = "region"
            Label = TextSource.Literal "Region"
            Kind =
                FormFieldKind.SegmentedChoice(
                    Binding.Static(
                        Some
                            [ { Label = TextSource.Literal "North"
                                Value = "north" }
                              { Label = TextSource.Literal "South"
                                Value = "south" } ]
                    ),
                    Option.None,
                    Option.None,
                    Orientation.Horizontal
                )
            Disabled = Some(Binding.State("regionLocked", Some true)) }

    let disabledRange: FilterSpec<obj> =
        { Defaults.filter with
            Name = "amount"
            Label = TextSource.Literal "Amount"
            Kind = FormFieldKind.Range(Option.None, Option.None, Option.None, Option.None, Option.None)
            Disabled = Some(Binding.Static(Some true)) }

    node
        "filters-disabled-chip"
        (NodeKind.Filters { Items = [ enabledSearch; disabledChoice; stateDisabledSegmented; disabledRange ] })
        None

/// Phase 3364 (D108) — `Form` with enabled and per-field disabled controls (static & state-bound).
[<NodeFixture "Input/Form (Phase 3364 disabled fields)">]
let formDisabledField: Node<obj> =
    let enabledName: FormField<obj> =
        { Defaults.formField with
            Id = "name"
            Label = TextSource.Literal "Name"
            Kind = FormFieldKind.Text(Some(FieldValue.ofText (Binding.Static(Some "Ada"))), Option.None)
            Required = true }

    let disabledEmail: FormField<obj> =
        { Defaults.formField with
            Id = "email"
            Label = TextSource.Literal "Email"
            Kind = FormFieldKind.Text(Some(FieldValue.ofText (Binding.Static(Some "ada@example.org"))), Option.None)
            Disabled = Some(Binding.Static(Some true)) }

    let stateDisabledRole: FormField<obj> =
        { Defaults.formField with
            Id = "role"
            Label = TextSource.Literal "Role"
            Kind =
                FormFieldKind.Choice(
                    Binding.Static(
                        Some
                            [ { Label = TextSource.Literal "Analyst"
                                Value = "analyst" }
                              { Label = TextSource.Literal "Admin"
                                Value = "admin" } ]
                    ),
                    Some(FieldValue.ofText (Binding.Static(Some "analyst"))),
                    Option.None
                )
            Disabled = Some(Binding.State("roleLocked", Some true)) }

    let disabledCombobox: FormField<obj> =
        { Defaults.formField with
            Id = "country"
            Label = TextSource.Literal "Country"
            Kind =
                FormFieldKind.Combobox(
                    false,
                    Option.None,
                    Binding.Static(
                        Some
                            [ { Label = TextSource.Literal "UK"
                                Value = "uk" } ]
                    ),
                    Some(FieldValue.ofText (Binding.Static(Some "uk")))
                )
            Disabled = Some(Binding.Static(Some true)) }

    node
        "form-disabled-field"
        (NodeKind.Form
            { Defaults.form with
                Fields = [ enabledName; disabledEmail; stateDisabledRole; disabledCombobox ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Save" })
        None

[<NodeFixture "Input/Filters (text + choice)">]
let filtersBoth: Node<obj> =
    // `Some` closures — the F#-authored shape, byte-identical to pre-Phase-423 (`"onChange":"<closure>"`).
    let textFilter: FilterSpec<obj> =
        { Defaults.filter with
            Name = "q"
            Label = TextSource.Literal "Search"
            Kind =
                FormFieldKind.Text(
                    Some(FieldValue.ofText (Binding.Static(Some ""))),
                    Some(FieldChange.ofText (fun _ -> placeholderChain))
                ) }

    let choiceFilter: FilterSpec<obj> =
        { Defaults.filter with
            Name = "tier"
            Label = TextSource.Literal "Tier"
            Kind =
                FormFieldKind.Choice(
                    Binding.Static(
                        Some
                            [ { Value = "all"
                                Label = TextSource.Literal "All" } ]
                    ),
                    Some(FieldValue.ofText (Binding.Static(Some "all"))),
                    Some(FieldChange.ofChoice (fun _ -> placeholderChain))
                ) }

    node "filters-1" (NodeKind.Filters { Items = [ textFilter; choiceFilter ] }) None

/// Declarative chips (Phase 423): every `FilterKind` case with `onChange = None` — the AI-authored
/// shape whose `onChange` field is omitted on the wire, `value` self-reads its own `$filters.<name>`,
/// and `RangeFilter` carries typed `{min,max}` bounds. Proves the omitted-onChange + typed-range wire.
[<NodeFixture "Input/Filters (declarative — omitted onChange + typed range bounds)">]
let filtersDeclarative: Node<obj> =
    let textFilter: FilterSpec<obj> =
        { Defaults.filter with
            Name = "q"
            Label = TextSource.Literal "Search"
            Kind = FormFieldKind.Text(Some(FieldValue.ofText (Binding.Filter("q", None))), None) }

    let choiceFilter: FilterSpec<obj> =
        { Defaults.filter with
            Name = "tier"
            Label = TextSource.Literal "Tier"
            Kind =
                FormFieldKind.Choice(
                    Binding.Static(
                        Some
                            [ { Value = "all"
                                Label = TextSource.Literal "All" } ]
                    ),
                    Some(FieldValue.ofText (Binding.Filter("tier", None))),
                    None
                ) }

    let rangeFilter: FilterSpec<obj> =
        { Defaults.filter with
            Name = "age"
            Label = TextSource.Literal "Age"
            Kind =
                FormFieldKind.Range(
                    Some(FieldValue.ofRange (Binding.Static(Some { Min = 0.0; Max = 100.0 }))),
                    None,
                    None,
                    None,
                    None
                ) }

    node "filters-declarative" (NodeKind.Filters { Items = [ textFilter; choiceFilter; rangeFilter ] }) None

/// Round-trip cover for the parallel-additive
/// `FormFieldKind.SegmentedChoice` + `FilterKind.SegmentedFilter` cases.
/// Exercises both orientations so the canonical-JSON encoder's
/// orientation field and the decoder's required-field branch stay in
/// lockstep.
[<NodeFixture "Input/Form (SegmentedChoice horizontal + vertical)">]
let formSegmentedChoice: Node<obj> =
    let opts: SelectOption list =
        [ { Value = "effective"
            Label = TextSource.Literal "Effective" }
          { Value = "marginal"
            Label = TextSource.Literal "Marginal" }
          { Value = "takeHome"
            Label = TextSource.Literal "Take-home" } ]

    let horizontalField: FormField<obj> =
        { Defaults.formField with
            Id = "metric"
            Label = TextSource.Literal "Metric"
            Kind =
                FormFieldKind.SegmentedChoice(
                    Binding.Static(Some opts),
                    Some(FieldValue.ofText (Binding.Static(Some "effective"))),
                    Some(FieldChange.ofChoice (fun _ -> placeholderChain)),
                    Orientation.Horizontal
                ) }

    let verticalField: FormField<obj> =
        { Defaults.formField with
            Id = "tier"
            Label = TextSource.Literal "Tier"
            Kind =
                FormFieldKind.SegmentedChoice(
                    Binding.Static(
                        Some
                            [ { Value = "low"
                                Label = TextSource.Literal "Low" }
                              { Value = "high"
                                Label = TextSource.Literal "High" } ]
                    ),
                    Some(FieldValue.ofText (Binding.Static None)),
                    Some(FieldChange.ofChoice (fun _ -> placeholderChain)),
                    Orientation.Vertical
                )
            Required = true }

    node
        "form-segmented"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ horizontalField; verticalField ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

/// Phase 1113 — `FormFieldKind.Combobox` with a STATIC option source and the
/// default (omitted) `allowFreeText`. The omission is the point of the vector:
/// the shortest combobox document is the CONSTRAINED one, so an emitter that
/// says nothing gets the searchable-select shape and has to ask for anything
/// looser.
[<NodeFixture "Input/Form (Phase 1113 — Combobox: static options, allowFreeText omitted)">]
let formComboboxStatic: Node<obj> =
    let opts: SelectOption list =
        [ { Value = "gbr"
            Label = TextSource.Literal "United Kingdom" }
          { Value = "fra"
            Label = TextSource.Literal "France" }
          { Value = "deu"
            Label = TextSource.Literal "Germany" } ]

    let field: FormField<obj> =
        { Defaults.formField with
            Id = "country"
            Label = TextSource.Literal "Country"
            Required = true
            Kind =
                FormFieldKind.Combobox(
                    false,
                    Some(FieldChange.ofChoice (fun _ -> placeholderChain)),
                    Binding.Static(Some opts),
                    Some(FieldValue.ofText (Binding.Static(Some "fra")))
                ) }

    node
        "form-combobox-static"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ field ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

/// Phase 1113 — the asynchronous suggestion source, which is the shape the
/// control exists for and the one that needed NO new coordination vocabulary: a
/// `Binding.Query` in the ordinary options slot. Declarative (no `onChange`) and
/// with the value slot OMITTED, so the field auto-binds `State("city", None)`
/// exactly as a `Choice` would.
[<NodeFixture "Input/Form (Phase 1113 — Combobox: Query-bound option source, declarative, auto-bound value)">]
let formComboboxQuery: Node<obj> =
    let field: FormField<obj> =
        { Defaults.formField with
            Id = "city"
            Label = TextSource.Literal "City"
            Kind =
                FormFieldKind.Combobox(
                    false,
                    None,
                    Binding.Query("cities", (fun (raw: obj) -> unbox raw), Some [ "country" ]),
                    None
                ) }

    node
        "form-combobox-query"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ field ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Search" }
        ))
        None

/// Phase 1113 — `allowFreeText = true`: the option list is a SUGGESTION and a
/// value outside it is admitted. Carries the value as free text that matches no
/// option, which is the state a constrained combobox can never be in.
[<NodeFixture "Input/Form (Phase 1113 — Combobox: allowFreeText, value outside the option set)">]
let formComboboxFreeText: Node<obj> =
    let field: FormField<obj> =
        { Defaults.formField with
            Id = "tag"
            Label = TextSource.Literal "Tag"
            Kind =
                FormFieldKind.Combobox(
                    true,
                    None,
                    Binding.Static(
                        Some
                            [ { Value = "urgent"
                                Label = TextSource.Literal "Urgent" }
                              { Value = "blocked"
                                Label = TextSource.Literal "Blocked" } ]
                    ),
                    Some(FieldValue.ofText (Binding.Static(Some "needs-a-second-look")))
                ) }

    node
        "form-combobox-freetext"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ field ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

/// Phase 1130 — `FormFieldKind.Rating` in its shortest spelling: `allowHalf`
/// omitted (whole-star entry), a static value on a position, and the required
/// `max` carrying the conventional five. The omission is the point of the
/// vector — the shortest rating document is the whole-star one, and halves are
/// what an emitter has to ask for.
[<NodeFixture "Input/Form (Phase 1130 — Rating: whole stars, allowHalf omitted, static value)">]
let formRating: Node<obj> =
    let field: FormField<obj> =
        { Defaults.formField with
            Id = "score"
            Label = TextSource.Literal "How was it?"
            Required = true
            Kind =
                FormFieldKind.Rating(
                    false,
                    5,
                    Some(FieldChange.ofNumber (fun _ -> placeholderChain)),
                    Some(FieldValue.ofNumber (Binding.Static(Some 4.0)))
                ) }

    node
        "form-rating"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ field ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

/// Phase 1130 — the two shapes the float value slot exists for, in one vector:
/// `allowHalf` admitting half-position ENTRY, and a `Query`-bound average that
/// lands between positions and is DISPLAYED as it is. Declarative (no
/// `onChange`) on the second field, whose value slot is omitted entirely — the
/// auto-bind, exactly as on every other control.
[<NodeFixture "Input/Form (Phase 1130 — Rating: allowHalf entry + a bound average on a ten-scale, value auto-bound)">]
let formRatingHalves: Node<obj> =
    let entered: FormField<obj> =
        { Defaults.formField with
            Id = "stars"
            Label = TextSource.Literal "Your rating"
            Kind = FormFieldKind.Rating(true, 5, None, Some(FieldValue.ofNumber (Binding.Static(Some 3.5)))) }

    let average: FormField<obj> =
        { Defaults.formField with
            Id = "average"
            Label = TextSource.Literal "Average rating"
            Kind = FormFieldKind.Rating(false, 10, None, None) }

    node
        "form-rating-halves"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ entered; average ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

/// Phase 1130 — `FormFieldKind.Color`. The value carries UPPER-CASE hex, which
/// is the vector's whole point: `#FFAA00` is a hex colour, the codec preserves
/// the author's bytes, and a host that normalised case would fail the byte
/// round-trip this corpus exists to pin.
[<NodeFixture "Input/Form (Phase 1130 — Color: upper-case hex, preserved not normalised)">]
let formColor: Node<obj> =
    let field: FormField<obj> =
        { Defaults.formField with
            Id = "brand"
            Label = TextSource.Literal "Brand colour"
            Kind =
                FormFieldKind.Color(
                    Some(FieldChange.ofText (fun _ -> placeholderChain)),
                    Some(FieldValue.ofText (Binding.Static(Some "#FFAA00")))
                ) }

    node
        "form-color"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ field ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

/// Phase 1130 — both controls as FILTER chips, declarative and auto-bound to
/// their own filter keys. The 0.2.0 unification means a chip carries the same
/// control as a field, and a corpus that covered only the field route would
/// leave half the vocabulary unpinned.
[<NodeFixture "Input/Filters (Phase 1130 — Rating + Color chips, declarative and auto-bound)">]
let filtersRatingColour: Node<obj> =
    node
        "filters-rating-colour"
        (NodeKind.Filters
            { Items =
                [ { Defaults.filter with
                      Name = "stars"
                      Label = TextSource.Literal "At least"
                      Kind =
                          FormFieldKind.Rating(
                              false,
                              5,
                              None,
                              Some(FieldValue.ofNumber (Binding.Filter("stars", None)))
                          ) }
                  { Defaults.filter with
                      Name = "swatch"
                      Label = TextSource.Literal "Colour"
                      Kind = FormFieldKind.Color(None, Some(FieldValue.ofText (Binding.Filter("swatch", None)))) } ] })
        None

/// Phase 1121 — `FormFieldKind.Tokens` in its SHORTEST spelling: `allowFreeText`
/// omitted (which is TRUE on this case, the opposite of `Combobox`'s polarity),
/// no suggestion source at all, and the value slot omitted entirely so the field
/// auto-binds. The omission is the whole point of the vector — `{"$type":
/// "Tokens"}` plus the field envelope is a complete, useful document, and a host
/// that read absence as `false` would refuse it as a control that admits nothing.
[<NodeFixture "Input/Form (Phase 1121 — Tokens: the shortest spelling, allowFreeText omitted (true), value auto-bound)">]
let formTokensFreeText: Node<obj> =
    let field: FormField<obj> =
        { Defaults.formField with
            Id = "labels"
            Label = TextSource.Literal "Labels"
            Kind = FormFieldKind.Tokens(true, None, None, None) }

    node
        "form-tokens-freetext"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ field ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

/// Phase 1121 — the CONSTRAINED shape, which is what an emitter has to ask for
/// on this case: `allowFreeText` present and `false`, over a STATIC suggestion
/// source, carrying a static token list in reader order. The order is the
/// vector's second job — `"deu"` before `"fra"` is not alphabetical, so a host
/// that sorted the list would fail the byte round-trip.
[<NodeFixture "Input/Form (Phase 1121 — Tokens: allowFreeText false over a static suggestion source, tokens in reader order)">]
let formTokensSuggested: Node<obj> =
    let field: FormField<obj> =
        { Defaults.formField with
            Id = "countries"
            Label = TextSource.Literal "Countries"
            Required = true
            Kind =
                FormFieldKind.Tokens(
                    false,
                    Some(FieldChange.ofTokens (fun _ -> placeholderChain)),
                    Some(
                        Binding.Static(
                            Some
                                [ { Label = TextSource.Literal "France"
                                    Value = "fra" }
                                  { Label = TextSource.Literal "Germany"
                                    Value = "deu" }
                                  { Label = TextSource.Literal "Spain"
                                    Value = "esp" } ]
                        )
                    ),
                    Some(FieldValue.ofTokens (Binding.Static(Some [ "deu"; "fra" ])))
                ) }

    node
        "form-tokens-suggested"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ field ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Search" }
        ))
        None

/// Phase 1121 — the `Query`-bound suggestion source: the asynchronous
/// suggestion feed, expressed with no coordination vocabulary at all, exactly as
/// `form-combobox-query` does it one case over. Declarative (no `onChange`) and
/// with `dependsOn` giving the feed its dependency edge; `allowFreeText` stays
/// omitted, so the field is open while its suggestions load — which is the state
/// a bound source spends its first frame in.
[<NodeFixture "Input/Form (Phase 1121 — Tokens: Query-bound suggestion source, declarative, value auto-bound)">]
let formTokensQuery: Node<obj> =
    let field: FormField<obj> =
        { Defaults.formField with
            Id = "skills"
            Label = TextSource.Literal "Skills"
            Kind =
                FormFieldKind.Tokens(
                    true,
                    None,
                    Some(Binding.Query("skills", (fun (raw: obj) -> unbox raw), Some [ "role" ])),
                    None
                ) }

    node
        "form-tokens-query"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ field ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

/// Phase 1121 — the control as a FILTER chip, declarative and auto-bound to its
/// own filter key. A chip carries the same control as a field since the 0.2.0
/// unification, and a corpus covering only the field route would leave half the
/// vocabulary unpinned.
[<NodeFixture "Input/Filters (Phase 1121 — Tokens chip, constrained and auto-bound)">]
let filtersTokens: Node<obj> =
    node
        "filters-tokens"
        (NodeKind.Filters
            { Items =
                [ { Defaults.filter with
                      Name = "labels"
                      Label = TextSource.Literal "Labels"
                      Kind =
                          FormFieldKind.Tokens(
                              false,
                              None,
                              Some(
                                  Binding.Static(
                                      Some
                                          [ { Label = TextSource.Literal "Urgent"
                                              Value = "urgent" }
                                            { Label = TextSource.Literal "Blocked"
                                              Value = "blocked" } ]
                                  )
                              ),
                              Some(FieldValue.ofTokens (Binding.Filter("labels", None)))
                          ) } ] })
        None

/// Phase 2755 — `FormFieldKind.Curve` in its SHORTEST spelling: the two required
/// scales, `method` omitted (`linear`), the value slot omitted so the field
/// auto-binds and is seeded with the straight line across its scales.
[<NodeFixture "Input/Form (Phase 2755 — Curve: the shortest spelling, method omitted (linear), value auto-bound)">]
let formCurve: Node<obj> =
    let field: FormField<obj> =
        { Defaults.formField with
            Id = "response"
            Label = TextSource.Literal "Response"
            Kind =
                FormFieldKind.Curve(
                    CurveMethod.Linear,
                    None,
                    None,
                    ({ Min = 0.0; Max = 100.0 }: RangePair),
                    ({ Min = 0.0; Max = 1.0 }: RangePair)
                ) }

    node
        "form-curve"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ field ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

/// Phase 2755 — a STATIC knot list under the monotone cubic, with a handler. The
/// knots mix whole and fractional coordinates, a negative domain end and a
/// knot at each end of the domain, so a host that rewrote a number, sorted the
/// list or dropped a knot at a scale's edge fails the byte round-trip.
[<NodeFixture "Input/Form (Phase 2755 — Curve: monotoneCubic over a static knot list, with a handler)">]
let formCurveStatic: Node<obj> =
    let field: FormField<obj> =
        { Defaults.formField with
            Id = "saturation"
            Label = TextSource.Literal "Saturation curve"
            Required = true
            Kind =
                FormFieldKind.Curve(
                    CurveMethod.MonotoneCubic,
                    Some(FieldChange.ofKnots (fun _ -> placeholderChain)),
                    Some(
                        FieldValue.ofKnots (
                            Binding.Static(Some [ (-10.0, 0.0); (0.0, 0.25); (12.5, 0.8); (50.0, 1.0) ])
                        )
                    ),
                    ({ Min = -10.0; Max = 50.0 }: RangePair),
                    ({ Min = 0.0; Max = 1.0 }: RangePair)
                ) }

    node
        "form-curve-static"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ field ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Apply" }
        ))
        None

/// Phase 2755 — the STEP method over a `State`-bound value: the declarative
/// shape a pipeline reads through a named knot parameter (`InterpolateParam`),
/// with the control writing the knots back to `$state.tiers`.
[<NodeFixture "Input/Form (Phase 2755 — Curve: step over a State-bound knot list, declarative)">]
let formCurveState: Node<obj> =
    let field: FormField<obj> =
        { Defaults.formField with
            Id = "tiers"
            Label = TextSource.Literal "Price tiers"
            Kind =
                FormFieldKind.Curve(
                    CurveMethod.Step,
                    None,
                    Some(FieldValue.ofKnots (Binding.State("tiers", None))),
                    ({ Min = 0.0; Max = 1000.0 }: RangePair),
                    ({ Min = 0.0; Max = 20.0 }: RangePair)
                ) }

    node
        "form-curve-state"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ field ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

/// Phase 2755 — the control as a FILTER chip, declarative and auto-bound to its
/// own filter key, as every control since the 0.2.0 unification.
[<NodeFixture "Input/Filters (Phase 2755 — Curve chip, linear, auto-bound)">]
let filtersCurve: Node<obj> =
    node
        "filters-curve"
        (NodeKind.Filters
            { Items =
                [ { Defaults.filter with
                      Name = "weighting"
                      Label = TextSource.Literal "Weighting"
                      Kind =
                          FormFieldKind.Curve(
                              CurveMethod.Linear,
                              None,
                              None,
                              ({ Min = 0.0; Max = 1.0 }: RangePair),
                              ({ Min = 0.0; Max = 2.0 }: RangePair)
                          ) } ] })
        None

/// Round-trip cover for `FilterKind.SegmentedFilter`. Parallel
/// to `filtersBoth`'s ChoiceFilter; uses Horizontal orientation.
[<NodeFixture "Input/Filters (SegmentedFilter horizontal)">]
let filtersSegmented: Node<obj> =
    let segmentedFilter: FilterSpec<obj> =
        { Defaults.filter with
            Name = "view"
            Label = TextSource.Literal "View"
            Kind =
                FormFieldKind.SegmentedChoice(
                    Binding.Static(
                        Some
                            [ { Value = "table"
                                Label = TextSource.Literal "Table" }
                              { Value = "chart"
                                Label = TextSource.Literal "Chart" } ]
                    ),
                    Some(FieldValue.ofText (Binding.Static(Some "table"))),
                    Some(FieldChange.ofChoice (fun _ -> placeholderChain)),
                    Orientation.Horizontal
                ) }

    node "filters-segmented" (NodeKind.Filters { Items = [ segmentedFilter ] }) None

/// Round-trip cover for the additive `FormFieldKind.DateTime` case (Phase 288).
/// Exercises all three variants (Date / Time / DateTime) and every
/// present/absent combination of the optional Min / Max / Step constraints so
/// the encoder's omit-when-None discipline and the decoder's optional-field
/// branch stay in lockstep. Values are ISO-8601 strings.
[<NodeFixture "Input/Form (Date — date/time/datetime variants + bounds)">]
let formDate: Node<obj> =
    let dateField: FormField<obj> =
        { Defaults.formField with
            Id = "checkIn"
            Label = TextSource.Literal "Check in"
            Kind =
                FormFieldKind.DateTime(
                    Some(FieldValue.ofText (Binding.Static(Some "2026-01-15"))),
                    Some(FieldChange.ofChoice (fun _ -> placeholderChain)),
                    DateTimeVariant.Date,
                    Some "2026-01-01",
                    Some "2026-12-31",
                    None
                )
            Required = true }

    let timeField: FormField<obj> =
        { Defaults.formField with
            Id = "alarm"
            Label = TextSource.Literal "Alarm"
            Kind =
                FormFieldKind.DateTime(
                    Some(FieldValue.ofText (Binding.Static(Some "08:30"))),
                    Some(FieldChange.ofChoice (fun _ -> placeholderChain)),
                    DateTimeVariant.Time,
                    None,
                    None,
                    Some 60.0
                ) }

    let dateTimeField: FormField<obj> =
        { Defaults.formField with
            Id = "meeting"
            Label = TextSource.Literal "Meeting"
            Kind =
                FormFieldKind.DateTime(
                    Some(FieldValue.ofText (Binding.Static(Some "2026-03-01T14:00"))),
                    Some(FieldChange.ofChoice (fun _ -> placeholderChain)),
                    DateTimeVariant.DateTime,
                    None,
                    None,
                    None
                ) }

    node
        "form-date"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ dateField; timeField; dateTimeField ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Book" }
        ))
        None

/// Round-trip cover for `FormFieldKind.DateTimeRange` (Phase 725) — the
/// single-control date range. Exercises all three variants and the
/// present/absent constraint combinations, plus the Phase 426 handler-free
/// shape, so the encoder's omit-when-None discipline and the decoder's
/// optional-field branch stay in lockstep. The Static pair rides as the bare
/// `{from, to}` object (the `Range` posture, no `Static` envelope).
[<NodeFixture "Input/Form (Phase 725 — DateRange: single-control date range, bare {from,to} pair + bounds)">]
let formDateRange: Node<obj> =
    let stayField: FormField<obj> =
        { Defaults.formField with
            Id = "stay"
            Label = TextSource.Literal "Stay"
            Kind =
                FormFieldKind.DateTimeRange(
                    Some(
                        FieldValue.ofDateRange (
                            Binding.Static(
                                Some
                                    { From = "2026-03-01"
                                      To = "2026-03-08" }
                            )
                        )
                    ),
                    Some(FieldChange.ofDateRange (fun _ -> placeholderChain)),
                    DateTimeVariant.Date,
                    Some "2026-01-01",
                    Some "2026-12-31",
                    None
                )
            Required = true }

    // Handler-free (Phase 426) — `onChange` is omitted on the wire and the
    // renderer writes the changed pair back to the value slot.
    let shiftField: FormField<obj> =
        { Defaults.formField with
            Id = "shift"
            Label = TextSource.Literal "Shift"
            Kind =
                FormFieldKind.DateTimeRange(
                    Some(FieldValue.ofDateRange (Binding.State("shift", Some { From = "08:00"; To = "17:00" }))),
                    None,
                    DateTimeVariant.Time,
                    None,
                    None,
                    Some 900.0
                ) }

    let windowField: FormField<obj> =
        { Defaults.formField with
            Id = "window"
            Label = TextSource.Literal "Window"
            Kind =
                FormFieldKind.DateTimeRange(
                    Some(
                        FieldValue.ofDateRange (
                            Binding.Static(
                                Some
                                    { From = "2026-03-01T09:00"
                                      To = "2026-03-01T17:00" }
                            )
                        )
                    ),
                    Some(FieldChange.ofDateRange (fun _ -> placeholderChain)),
                    DateTimeVariant.DateTime,
                    None,
                    None,
                    None
                ) }

    node
        "form-date-range"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ stayField; shiftField; windowField ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Book" }
        ))
        None

/// Filter-context cover for `FormFieldKind.DateTimeRange` (Phase 725). The chip's
/// `value` is the exact auto-binding (`Filter(name)`), so it is OMITTED on the
/// wire per the FilterSpec auto-bind rule — and the pair binds ONE filter
/// param, not two, which is the case's reason to exist.
[<NodeFixture "Input/Filters (Phase 725 — DateRange chip: one filter param carries the pair, value auto-bound)">]
let filtersDateRange: Node<obj> =
    let stayChip: FilterSpec<obj> =
        { Defaults.filter with
            Name = "stay"
            Label = TextSource.Literal "Stay"
            Kind =
                FormFieldKind.DateTimeRange(
                    Some(FieldValue.ofDateRange (Binding.Filter("stay", None))),
                    None,
                    DateTimeVariant.Date,
                    None,
                    None,
                    None
                ) }

    node "filters-date-range" (NodeKind.Filters { Items = [ stayChip ] }) None

[<NodeFixture "Input/Button">]
let button: Node<obj> =
    { node
          "btn-1"
          (NodeKind.Button(
              { Defaults.button with
                  Label = TextSource.Literal "Refresh"
                  OnClick = Some(placeholderChain)
                  Icon = Some "refresh"
                  // Phase 129: bound disabled-state — the canonical
                  // "disabled while a calc is in flight" shape.
                  Disabled = Some(Binding.State("loading", Some false)) }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Tone = ToneVariant.Brand
                    Appearance = Appearance.Solid } }

// Action.WriteToClipboard fixture for the round-trip suite.
// The canonical share-link copy-button shape: a button whose
// OnClick chains a clipboard write with a follow-on dispatch the model
// listens to. Confirms the encoder/decoder forward-coupling holds for
// the new DU case AND that Chain composes cleanly across renderer-
// native (WriteToClipboard) and renderer-substrate (Dispatch) cases.
[<NodeFixture "Input/Button (Action.WriteToClipboard chained with Dispatch)">]
let buttonClipboard: Node<obj> =
    node
        "btn-copy-link"
        (NodeKind.Button(
            { Defaults.button with
                Label = TextSource.Literal "Copy share link"
                OnClick =
                    Some(
                        Action.Chain
                            [ Action.WriteToClipboard(TextSource.Literal "https://example.com/share/abc123")
                              Action.Dispatch(box "ClipboardCopied") ]
                    ) }
        ))
        None

// Phase 1126 — the BOUND clipboard payload: the shape the widening exists for.
//
// This fixture is the whole new wire surface. `btn-copy-link` above is
// UNCHANGED and still canonical, because `TextSource.Literal` encodes as the
// bare JSON string (§3.6): a literal payload's bytes did not move when the slot
// widened from `string` to `TextSource`, which is why the change is
// source-breaking and wire-neutral. What a host has to learn is THIS — a `text`
// carrying a `$type`-tagged object, resolved at dispatch time rather than at
// decode time, so the reader copies the value they are looking at.
[<NodeFixture "Phase 1126 — Input/Button whose Action.WriteToClipboard carries a BOUND payload (a TextSource, not a bare string), resolved at dispatch time">]
let buttonClipboardBound: Node<obj> =
    node
        "btn-copy-bound"
        (NodeKind.Button(
            { Defaults.button with
                Label = TextSource.Literal "Copy the current share link"
                OnClick = Some(Action.WriteToClipboard(TextSource.Bound(Binding.State("shareUrl", None)))) }
        ))
        None

// Phase 1536 — the BOUND route: the shape the widening exists for.
//
// This is the wire spelling of "open the selected order". The route is
// `Bound(Selection(gridId, field = "id"))`, so it names the grid's current
// selection and resolves at DISPATCH time, through the same binding resolver
// the surrounding tree renders through. Every shipped `Navigate` fixture is
// UNCHANGED and still canonical, because `TextSource.Literal` encodes as the
// bare JSON string (§3.6): a literal route's bytes did not move when the slot
// widened, which is why the change is source-breaking and wire-neutral.
//
// The composition is named rather than stretched: `OnRowClick` stays a host
// closure, and a button carrying this action is how a tree says the same thing
// declaratively.
[<NodeFixture "Phase 1536 — Input/Button whose Action.Navigate carries a BOUND route (a TextSource over the grid's selection), resolved at dispatch time and gated on the resolved value">]
let actionNavigateBound: Node<obj> =
    node
        "action-navigate-bound"
        (NodeKind.Button(
            { Defaults.button with
                Label = TextSource.Literal "Open the selected order"
                OnClick =
                    Some(
                        Action.Navigate(
                            TextSource.Bound(Binding.Selection("orders-grid", (fun _ -> ""), None, Some "id")),
                            NavigateTarget.Self
                        )
                    ) }
        ))
        None

// Phase 1536 — the non-default TARGET, which is the only thing that puts a
// `target` member on the wire at all. `Self` is omitted, so this fixture and
// `btn-nav-1`-shaped documents together pin both halves of the omit-at-default
// rule: present when it means something, absent when it does not.
//
// The route is a literal here on purpose — the two new members are independent,
// and a fixture exercising both at once would not distinguish a host that
// implemented one from a host that implemented the other.
[<NodeFixture "Phase 1536 — Input/Button whose Action.Navigate names a Blank target (opened with noopener,noreferrer); `Self` is omitted, so this is the only shape that puts `target` on the wire">]
let actionNavigateTarget: Node<obj> =
    node
        "action-navigate-target"
        (NodeKind.Button(
            { Defaults.button with
                Label = TextSource.Literal "Read the documentation"
                OnClick = Some(Action.Navigate(TextSource.Literal "/docs/orders", NavigateTarget.Blank)) }
        ))
        None

// Phase 1537 — `Action.Confirm`, and the fixture is chosen for the shape the
// case exists for: a destructive act behind a question. The prompt is BOUND, so
// it names what the reader has selected rather than repeating a sentence the
// author typed — which is why the prompt is a `TextSource` at all — and the
// continuation is a `Call` into a state slot, an act with a consequence.
//
// There is NO `onCancel` here, deliberately: an absent cancel branch is how the
// language spells "nothing happens", and pairing that shape with the
// cancel-bearing fixture beside it pins both halves of the omit-when-absent
// rule, exactly as the `Navigate` target pair does.
[<NodeFixture "Phase 1537 — Input/Button whose Action.Confirm asks a BOUND question (naming the selected row) before a Call; no onCancel, which is how the language spells 'nothing happens'">]
let actionConfirm: Node<obj> =
    node
        "action-confirm"
        (NodeKind.Button(
            { Defaults.button with
                Label = TextSource.Literal "Delete"
                OnClick =
                    Some(
                        Action.Confirm(
                            TextSource.Bound(Binding.Selection("orders-grid", (fun _ -> ""), None, Some "reference")),
                            Action.Call("/orders/delete", None, Some(CallResultTarget.State "delete-result")),
                            None
                        )
                    ) }
        ))
        None

// Phase 1537 — the CANCEL branch, and a LITERAL prompt.
//
// The two members are exercised APART from the fixture above, on the Phase 1536
// rule: a fixture combining a bound prompt and a cancel branch would not
// distinguish a host that implemented one from a host that implemented the
// other. The cancel branch is a `SetState` rather than an empty chain, because
// "put the row back" is what a real cancel does and an empty chain would pin
// nothing about how a branch's contents encode.
//
// It also exercises the ONE structural fact this case adds to the union: the
// continuations are `Action`s, so the encoder recurses. `Chain` is the only
// other arm that does, and it recurses into a LIST — a host that special-cased
// `ops` and nothing else passes every `Chain` fixture and fails this one.
[<NodeFixture "Phase 1537 — Input/Button whose Action.Confirm carries a LITERAL prompt and both branches; the only fixture in which the recursive encoder descends into a named continuation rather than a Chain list">]
let actionConfirmCancel: Node<obj> =
    node
        "action-confirm-cancel"
        (NodeKind.Button(
            { Defaults.button with
                Label = TextSource.Literal "Discard changes"
                OnClick =
                    Some(
                        Action.Confirm(
                            TextSource.Literal "Discard your unsaved changes?",
                            Action.Chain
                                [ Action.SetState("draft", Some(JStr ""), None)
                                  Action.Notify("discarded", JStr "draft") ],
                            Some(Action.SetState("banner", Some(JStr "Your changes are still here."), None))
                        )
                    ) }
        ))
        None

// Phase 1537 — `Action.Focus`, the counterpart of an effect the server-driven
// tier has carried since Phase 152 with no `Action` to reach it.
//
// The chain is the shape a real document reaches for and is why the fixture is
// a chain rather than a bare `Focus`: "clear the search box, then put the caret
// back in it" is one gesture with an ordering, and an ordering is the thing a
// list-encoding host can get wrong.
//
// What the fixture cannot say, and what the specification says instead: nothing
// about scrolling, and nothing about selection. The wire carries a node id.
[<NodeFixture "Phase 1537 — Input/Button whose Action.Focus moves the caret to an addressed node, chained after the write that emptied it">]
let actionFocus: Node<obj> =
    node
        "action-focus"
        (NodeKind.Button(
            { Defaults.button with
                Label = TextSource.Literal "Clear search"
                OnClick =
                    Some(Action.Chain [ Action.SetState("search", Some(JStr ""), None); Action.Focus "search-field" ]) }
        ))
        None

// Phase 2107 — `Action.Require` and `Action.Choose`, the bounded core's guard and
// selection spelled with the core's own names.
//
// The guard is the arm no composition reaches, so its fixture is the shape that
// shows why: a CHAIN whose later members must not run unless the condition holds.
// `whenFalse` is absent here (the `Confirm.onCancel` omit-when-absent rule), so a
// host that always emits it fails this fixture.
[<NodeFixture "Phase 2107 — Input/Button whose Chain is guarded by Action.Require on a state flag, then an Action.Choose with no whenFalse and no exit">]
let actionRequire: Node<obj> =
    node
        "action-require"
        (NodeKind.Button(
            { Defaults.button with
                Label = TextSource.Literal "Submit order"
                OnClick =
                    Some(
                        Action.Chain
                            [ Action.Require(Binding.State("form.valid", None))
                              Action.Choose(
                                  Binding.State("order.express", Some(JBool false)),
                                  Action.SetState("shipping", Some(JStr "express"), None),
                                  None,
                                  None
                              )
                              Action.Call("/orders/submit", None, Some(CallResultTarget.State "submit-result")) ]
                    ) }
        ))
        None

// Phase 2107 — every member of `Choose`: both arms and the exit assertion. Kept
// apart from the fixture above on the Phase 1536 rule, so a host that encodes
// `whenFalse` and drops `exit` (or the reverse) fails one fixture by name. The
// arms are whole actions, so the encoder recurses into a named member here as it
// does for `Confirm`.
[<NodeFixture "Phase 2107 — Input/Button whose Action.Choose carries both arms and the optional exit assertion">]
let actionChoose: Node<obj> =
    node
        "action-choose"
        (NodeKind.Button(
            { Defaults.button with
                Label = TextSource.Literal "Toggle details"
                OnClick =
                    Some(
                        Action.Choose(
                            Binding.State("details.open", Some(JBool false)),
                            Action.SetState("details.open", Some(JBool false), None),
                            Some(Action.SetState("details.open", Some(JBool true), None)),
                            Some(Binding.State("details.open", None))
                        )
                    ) }
        ))
        None

// Phase 676 — the JSON-payload actions, with payloads worth testing.
//
// `Notify` / `SetState` / `AiTool` each carry a `JVal` of arbitrary JSON, and
// until now the corpus exercised them ONLY in the reject family (the null cases).
// Nothing pinned what a real payload's bytes look like, so a codec that got
// nesting, key order, escaping or float layout wrong would have passed.
//
// The payload is deliberately awkward, because that is the whole point of the
// fixture: nested object inside an array inside an object, keys authored OUT of
// order (rule 2 sorts them Ordinal on the way out), an empty object and an empty
// array (neither is absence), a whole-valued float and one needing scientific
// layout (rule 5), and strings carrying the two characters JSON must escape plus
// a control character and an astral-plane codepoint (rule 6).
[<NodeFixture "Input/Button (Notify / SetState / AiTool — JSON payloads)">]
let buttonJsonPayloads: Node<obj> =
    let awkward =
        JObj
            [ "zeta", JStr "last key authored first"
              "alpha", JInt 1
              "nested",
              JArr
                  [ JObj [ "b", JBool true; "a", JFloat 1e-7 ]
                    JArr [ JInt 0; JFloat 3.0 ]
                    JObj []
                    JArr [] ]
              "escapes", JStr "quote\" back\\slash  astral-\U0001F600"
              "float-whole", JFloat 2.0 ]

    { node
          "btn-json-payloads"
          (NodeKind.Button(
              { Defaults.button with
                  Label = TextSource.Literal "Fire the JSON-payload actions"
                  OnClick =
                      Some(
                          Action.Chain
                              [ Action.Notify("audit.channel", awkward)
                                Action.SetState("draft", Some(awkward), None)
                                Action.AiTool("summarise", awkward) ]
                      ) }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Tone = ToneVariant.Brand
                    Appearance = Appearance.Solid } }

// Action.ReadFileBody fixture for the round-trip suite (Phase 136). The
// canonical "read the selected workbook as base64, then dispatch it to the
// model" shape — placed on a Button.OnClick because OnSelect is a closure
// (its body never serialises). Confirms the encoder/decoder forward-coupling
// holds for the new DU case: only `fileRef` (the opaque id) + `encoding`
// cross the wire; the blob handle is absent and `onRead` is the closure
// sentinel.
[<NodeFixture "Input/Button (Action.ReadFileBody base64)">]
let buttonReadFile: Node<obj> =
    { node
          "btn-read-workbook"
          (NodeKind.Button(
              { Defaults.button with
                  Label = TextSource.Literal "Load workbook"
                  OnClick =
                      Some(
                          Action.ReadFileBody(
                              "workbook-upload:0",
                              None,
                              FileReadEncoding.Base64,
                              Some(fun _ -> box "WorkbookLoaded")
                          )
                      ) }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Tone = ToneVariant.Brand
                    Appearance = Appearance.Solid } }

/// `Action.Call` result targets (Phase 428): a closure-authored `Call` (the
/// `"onResult":"<closure>"` sentinel — previously only generator-covered, now
/// corpus-pinned), a declarative `Call … into State` with a `$state` reader,
/// and a declarative `Call … into Query` with a `Binding.Query` reader — the
/// AI-authorable fetch loop end-to-end on the wire.
[<NodeFixture "Layout/Stack (Phase 428 — Action.Call result targets: closure / into State / into Query)">]
let callInto: Node<obj> =
    let closureButton =
        node
            "btn-call-closure"
            (NodeKind.Button(
                { Defaults.button with
                    Label = TextSource.Literal "Refresh (closure)"
                    OnClick = Some(Action.Call("/api/refresh", Some(fun _ -> placeholderChain), None)) }
            ))
            None

    let intoStateButton =
        { node
              "btn-fetch-total"
              (NodeKind.Button(
                  { Defaults.button with
                      Label = TextSource.Literal "Fetch total"
                      OnClick = Some(Action.Call("/api/total", None, Some(CallResultTarget.State "total"))) }
              ))
              None with
            Style =
                Some
                    { defaultStyle with
                        Tone = ToneVariant.Brand
                        Appearance = Appearance.Solid } }

    let stateReader =
        node
            "total-metric"
            (NodeKind.Metric(
                { Fuaran.UI.Defaults.metric with
                    Label = TextSource.Literal "Total"
                    Value = Binding.State("total", Some 0.0) }
            ))
            None

    let intoQueryButton =
        { node
              "btn-fetch-orders"
              (NodeKind.Button(
                  { Defaults.button with
                      Label = TextSource.Literal "Fetch orders"
                      OnClick = Some(Action.Call("/api/orders", None, Some(CallResultTarget.Query "orders"))) }
              ))
              None with
            Style =
                Some
                    { defaultStyle with
                        Tone = ToneVariant.Brand
                        Appearance = Appearance.Solid } }

    let queryReader =
        node
            "orders-metric"
            (NodeKind.Metric(
                { Fuaran.UI.Defaults.metric with
                    Label = TextSource.Literal "Orders"
                    Value = Binding.Query("orders", (fun (raw: obj) -> unbox raw), None) }
            ))
            None

    node
        "call-into"
        (NodeKind.Box(
            { Defaults.box with
                Children = [ closureButton; intoStateButton; stateReader; intoQueryButton; queryReader ] }
        ))
        None

// Phase 283 — the Compute layer's invocable-capability seam. A Metric whose Source is a
// `Binding.Invoke` (a host-registered capability dispatched for a value), and a Button whose
// OnClick is an `Action.Invoke` (the effectful sibling). Both carry a capabilityId + scalar
// `(addr, value)` args; the body is never on the wire. Exercises the round-trip of the new
// Binding/Action cases under the canonical `$type` discipline.
[<NodeFixture "Display/Metric (Phase 283 — Binding.Invoke capability source)">]
let metricInvoke: Node<obj> =
    node
        "metric-invoke"
        (NodeKind.Metric(
            { metricSpec with
                Value =
                    Binding.Invoke(
                        "forecast.revenue",
                        [ { Addr = "horizon"; Value = "12" }; { Addr = "scenario"; Value = "base" } ]
                    )
                Trend = None
                TrendFormat = None }
        ))
        None
    |> withBrandTone

[<NodeFixture "Input/Button (Phase 283 — Action.Invoke capability effect)">]
let buttonInvoke: Node<obj> =
    { node
          "btn-invoke"
          (NodeKind.Button(
              { Defaults.button with
                  Label = TextSource.Literal "Run model"
                  // qualified — `Action.Invoke` alone resolves to `System.Action.Invoke`.
                  OnClick = Some(Fuaran.UI.Types.Action.Invoke("model.score", [ { Addr = "rows"; Value = "all" } ])) }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Tone = ToneVariant.Brand
                    Appearance = Appearance.Solid } }

[<NodeFixture "Input/FileUpload">]
let fileUpload: Node<obj> =
    node
        "upload-1"
        (NodeKind.FileUpload(
            { Defaults.fileUpload with
                Label = TextSource.Literal "Upload CSV"
                Accept = [ ".csv"; "text/csv" ]
                OnSelect = Some(fun _ -> placeholderChain)
                // Phase 130: bound disabled-state corpus coverage.
                Disabled = Some(Binding.State("uploadBusy", Some false)) }
        ))
        None

/// Phase 2328 — `FileUpload.onSelect` is OPTIONAL in the IDL: an upload with no
/// select handler carries no `onSelect` member (fuaran#2298, #2315).
[<NodeFixture "Input/FileUpload (Phase 2328 — onSelect OMITTED)">]
let fileUploadNoSelect: Node<obj> =
    node
        "upload-no-onselect"
        (NodeKind.FileUpload(
            { Defaults.fileUpload with
                Label = TextSource.Literal "Upload CSV"
                Accept = [ ".csv"; "text/csv" ]
                OnSelect = None }
        ))
        None

/// Phase 1115 — a drop-target upload. `dropTarget` is present and
/// `acceptPaste` is OMITTED, which is what makes this vector pin the polarity
/// rather than merely exercise the field: a host reading an absent `acceptPaste`
/// as "paste admitted" round-trips these bytes perfectly and is wrong about what
/// the document permits. `accept` is populated deliberately — the same filter the
/// picker applies has to apply to a drop, and a vector with no filter would say
/// nothing about that.
[<NodeFixture "Input/FileUpload (Phase 1115 — drop target; acceptPaste OMITTED)">]
let fileUploadDrop: Node<obj> =
    node
        "upload-drop-1"
        (NodeKind.FileUpload(
            { Defaults.fileUpload with
                Label = TextSource.Literal "Drop a spreadsheet"
                Accept = [ ".csv"; "text/csv" ]
                Multiple = true
                OnSelect = Some(fun _ -> placeholderChain)
                DropTarget = true }
        ))
        None

/// Phase 1115 — a paste-accepting upload, the mirror vector: `acceptPaste`
/// present, `dropTarget` omitted. Single-file and image-filtered, because
/// pasting a screenshot into an avatar field is the shape this route exists for
/// and it is the one that exercises the wildcard-MIME arm of the accept filter.
[<NodeFixture "Input/FileUpload (Phase 1115 — paste ingestion, image/* filtered; dropTarget OMITTED)">]
let fileUploadPaste: Node<obj> =
    node
        "upload-paste-1"
        (NodeKind.FileUpload(
            { Defaults.fileUpload with
                Label = TextSource.Literal "Paste an image"
                Accept = [ "image/*" ]
                OnSelect = Some(fun _ -> placeholderChain)
                AcceptPaste = true }
        ))
        None

/// Phase 1116 — a camera capture. `capture` is present and `accept` names the
/// media type that selects the device, which is the pairing the feature actually
/// requires: the keyword asks for a recording device, `accept` decides which one,
/// and a vector carrying only the keyword would say nothing about the half that
/// makes it work. `multiple` is left at its default, because a platform camera
/// hands back one capture at a time and a vector claiming otherwise would model a
/// control no host produces.
[<NodeFixture "Input/FileUpload (Phase 1116 — camera capture, image/* filtered)">]
let fileUploadCaptureCamera: Node<obj> =
    node
        "upload-capture-camera-1"
        (NodeKind.FileUpload(
            { Defaults.fileUpload with
                Label = TextSource.Literal "Photograph the receipt"
                Accept = [ "image/*" ]
                OnSelect = Some(fun _ -> placeholderChain)
                Capture = Some CaptureSource.Camera }
        ))
        None

/// Phase 1116 — a microphone capture, the mirror vector. It is not merely the
/// second enum case: it is what pins the SOURCE and the FILTER as two separate
/// members, since a host that read the device off `accept` alone would decode
/// both of these correctly and be wrong about what either document says. The
/// drop and paste routes are OMITTED here, so this vector also holds the polarity
/// of the two Phase 1115 flags alongside a declared capture.
[<NodeFixture "Input/FileUpload (Phase 1116 — microphone capture, audio/* filtered)">]
let fileUploadCaptureMicrophone: Node<obj> =
    node
        "upload-capture-microphone-1"
        (NodeKind.FileUpload(
            { Defaults.fileUpload with
                Label = TextSource.Literal "Record a voice note"
                Accept = [ "audio/*" ]
                OnSelect = Some(fun _ -> placeholderChain)
                Capture = Some CaptureSource.Microphone }
        ))
        None

/// Phase 1117 — the streaming upload: a `destination` naming the host-registered
/// sink slot the selected files are sent to.
///
/// The vector deliberately carries a LARGE-FILE shape rather than a token one —
/// `accept:["video/*"]` and `multiple:true` — because the member exists for the
/// case where reading the body into the message loop is the wrong answer, and a
/// vector modelling a small single upload would pin the bytes while saying
/// nothing about why they are there.
///
/// It is also deliberately carried WITHOUT `capture`, next to the two vectors
/// above that carry `capture` without a destination. The two members are
/// independent and a corpus that only ever paired them would leave a host free
/// to read either as implying the other.
[<NodeFixture "Input/FileUpload (Phase 1117 — streamed to a registered destination)">]
let fileUploadDestination: Node<obj> =
    node
        "upload-destination-1"
        (NodeKind.FileUpload(
            { Defaults.fileUpload with
                Label = TextSource.Literal "Upload your recordings"
                Accept = [ "video/*" ]
                Multiple = true
                OnSelect = Some(fun _ -> placeholderChain)
                Destination = Some "session-recordings" }
        ))
        None

/// Phase 1548 — a declared BYTE ceiling, on a single-file upload. `maxFiles` is
/// omitted, which is what makes this vector pin the two members as independent:
/// a host that read either as implying the other would round-trip these bytes
/// perfectly and be wrong about what the document permits.
///
/// Single-file deliberately, because a per-file ceiling is exactly what
/// `maxBytes` declares and a one-file selection is the shape where that is
/// unambiguous. The value is a real ceiling (5 MiB) rather than a token one —
/// a vector carrying `1` would pin the bytes while saying nothing about a
/// number a host has to hold.
[<NodeFixture "Input/FileUpload (Phase 1548 — a declared per-file byte ceiling; maxFiles OMITTED)">]
let fileUploadMaxBytes: Node<obj> =
    node
        "upload-max-bytes-1"
        (NodeKind.FileUpload(
            { Defaults.fileUpload with
                Label = TextSource.Literal "Attach a scan"
                Accept = [ "application/pdf" ]
                OnSelect = Some(fun _ -> placeholderChain)
                MaxBytes = Some 5242880 }
        ))
        None

/// Phase 1548 — a declared COUNT ceiling, the mirror vector: `maxFiles` present,
/// `maxBytes` omitted. `multiple` is `true`, because that is the only shape in
/// which a count ceiling says anything — a single-file upload admits one file by
/// construction — so a vector declaring it beside `multiple:false` would model a
/// control whose declaration is inert.
[<NodeFixture "Input/FileUpload (Phase 1548 — a declared selection-count ceiling on a multiple upload; maxBytes OMITTED)">]
let fileUploadMaxFiles: Node<obj> =
    node
        "upload-max-files-1"
        (NodeKind.FileUpload(
            { Defaults.fileUpload with
                Label = TextSource.Literal "Attach up to three photographs"
                Accept = [ "image/*" ]
                Multiple = true
                OnSelect = Some(fun _ -> placeholderChain)
                MaxFiles = Some 3 }
        ))
        None

[<NodeFixture "Input/Select">]
let select: Node<obj> =
    node
        "select-1"
        (NodeKind.Select(
            { Defaults.select with
                Label = TextSource.Literal "Region"
                Source =
                    Binding.Static(
                        Some
                            [ { Value = "uk"
                                Label = TextSource.Literal "UK" } ]
                    )
                Value = Some(Binding.Static(Some "uk"))
                // `Some` (Phase 426) — keeps `"onChange":"<closure>"` on the
                // wire, byte-identical to the pre-426 corpus.
                OnChange = Some(fun _ -> placeholderChain)
                Placeholder = Some(TextSource.Literal "Choose one")
                // Phase 130: bound disabled-state corpus coverage.
                Disabled = Some(Binding.State("selectBusy", Some false))
                // Phase 291: single-select — Multiple/Values/OnChangeMulti
                // omitted on the wire (the degenerate case stays byte-stable).
                Multiple = false }
        ))
        None

/// Phase 2571 — option groups, every option grouped (WIRE_FORMAT §3.6.30). Each
/// group's `values` is written in an order other than `source`'s, so the vector
/// pins that the wire keeps the authored order while a renderer draws a group's
/// options in `source` order.
[<NodeFixture "Input/Select (Phase 2571 — option groups, every option grouped)">]
let selectOptionGroups: Node<obj> =
    node
        "select-option-groups"
        (NodeKind.Select(
            { Defaults.select with
                Label = TextSource.Literal "Chart"
                Source =
                    Binding.Static(
                        Some
                            [ { Value = "revenue-trend"
                                Label = TextSource.Literal "Revenue" }
                              { Value = "orders-trend"
                                Label = TextSource.Literal "Orders" }
                              { Value = "region-breakdown"
                                Label = TextSource.Literal "By region" }
                              { Value = "channel-breakdown"
                                Label = TextSource.Literal "By channel" } ]
                    )
                Value = Some(Binding.Static(Some "revenue-trend"))
                Groups =
                    [ { Label = "Trend"
                        Values = [ "orders-trend"; "revenue-trend" ] }
                      { Label = "Breakdown"
                        Values = [ "region-breakdown"; "channel-breakdown" ] } ] }
        ))
        None

/// Phase 2571 — option groups with an ungrouped remainder: the options no group
/// names render after the groups, in `source` order (WIRE_FORMAT §3.6.30).
[<NodeFixture "Input/Select (Phase 2571 — option groups, an ungrouped remainder)">]
let selectOptionGroupsRemainder: Node<obj> =
    node
        "select-option-groups-remainder"
        (NodeKind.Select(
            { Defaults.select with
                Label = TextSource.Literal "Chart"
                Source =
                    Binding.Static(
                        Some
                            [ { Value = "summary"
                                Label = TextSource.Literal "Summary" }
                              { Value = "revenue-trend"
                                Label = TextSource.Literal "Revenue" }
                              { Value = "region-breakdown"
                                Label = TextSource.Literal "By region" }
                              { Value = "notes"
                                Label = TextSource.Literal "Notes" } ]
                    )
                Value = Some(Binding.State("chart", Some "summary"))
                Groups =
                    [ { Label = "Trend"
                        Values = [ "revenue-trend" ] }
                      { Label = "Breakdown"
                        Values = [ "region-breakdown" ] } ] }
        ))
        None

/// Phase 2811 — an option label is a `TextSource` (WIRE_FORMAT §5): a `Bound` and an
/// `I18n` label ride the option beside a literal one, each in its `$type` envelope,
/// while the literal stays the bare string.
[<NodeFixture "Input/Select (Phase 2811 — Bound and I18n option labels beside a literal)">]
let selectTextSourceLabels: Node<obj> =
    node
        "select-textsource-labels"
        (NodeKind.Select(
            { Defaults.select with
                Label = TextSource.Literal "Region"
                Source =
                    Binding.Static(
                        Some
                            [ { Value = "uk"
                                Label = TextSource.Literal "UK" }
                              { Value = "fr"
                                Label = TextSource.Bound(Binding.State("regionLabelFr", Some "France")) }
                              { Value = "de"
                                Label = TextSource.I18n("region.de", Map.empty) } ]
                    )
                Value = Some(Binding.Static(Some "uk")) }
        ))
        None

/// Round-trip cover for the Phase 291 multi-select `Select`. `Multiple = true`
/// + a `Values` `Binding<string list>` (non-empty Static → the `<opaque>`
/// sentinel, mirroring `Source`). `OnChangeMulti = None` (Phase 426): the
/// pre-426 encoder never emitted the multi handler, so the handler-free shape
/// keeps this fixture byte-identical (a `Some` closure would now add the
/// `"onChangeMulti":"<closure>"` sentinel — covered by `multiSelectClosure`).
[<NodeFixture "Input/Select (multi-select — list value)">]
let multiSelect: Node<obj> =
    node
        "multiselect-1"
        (NodeKind.Select(
            { Defaults.select with
                Label = TextSource.Literal "Tags"
                Source =
                    Binding.Static(
                        Some
                            [ { Value = "red"
                                Label = TextSource.Literal "Red" }
                              { Value = "green"
                                Label = TextSource.Literal "Green" } ]
                    )
                OnChange = Some(fun _ -> placeholderChain)
                Value = None
                Multiple = true
                Values = Some(Binding.Static(Some [ "red"; "green" ])) }
        ))
        None

/// Handler-free form (Phase 426 — the control write-back default): every
/// handler is `None` (omitted on the wire) and every value binding is directly
/// `Binding.State`, the shape an AI author emits — the renderer writes each
/// typed change back to the field's own `$state.<key>` slot with zero host
/// code. Proves the omitted-handler wire across Text / Number / Checkbox /
/// Choice.
[<NodeFixture "Input/Form (Phase 426 — handler-free write-back fields, State-bound)">]
let formDeclarative: Node<obj> =
    let textField: FormField<obj> =
        { Defaults.formField with
            Id = "profile-name"
            Label = TextSource.Literal "Name"
            Kind = FormFieldKind.Text(Some(FieldValue.ofText (Binding.State("profileName", Some ""))), Option.None)
            Required = true }

    let numberField: FormField<obj> =
        { Defaults.formField with
            Id = "profile-age"
            Label = TextSource.Literal "Age"
            Kind = FormFieldKind.Number(Some(FieldValue.ofNumber (Binding.State("profileAge", Some 0.0))), Option.None) }

    let checkboxField: FormField<obj> =
        { Defaults.formField with
            Id = "profile-agree"
            Label = TextSource.Literal "I agree"
            Kind =
                FormFieldKind.Checkbox(Some(FieldValue.ofBool (Binding.State("profileAgree", Some false))), Option.None)
            Required = true }

    let choiceField: FormField<obj> =
        { Defaults.formField with
            Id = "profile-tier"
            Label = TextSource.Literal "Tier"
            Kind =
                FormFieldKind.Choice(
                    Binding.Static(
                        Some
                            [ { Value = "basic"
                                Label = TextSource.Literal "Basic" }
                              { Value = "pro"
                                Label = TextSource.Literal "Pro" } ]
                    ),
                    Some(FieldValue.ofText (Binding.State("profileTier", None))),
                    Option.None
                ) }

    node
        "form-declarative"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ textField; numberField; checkboxField; choiceField ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

/// Phase 596 — the symmetric-auto-bind minimal form: every field's value IS
/// the exact auto-binding `State(field.Id, typed placeholder)`, so the
// Phase 767 — the CANONICAL empty state with a call to action, authored to
// settle a question rather than to add vocabulary.
//
// 020/c4 (MUST, x2) failed on "the parts read as a single unified empty-state
// element, not three disconnected pieces". The emissions put a `Callout` and a
// `Button` side by side inside a Card `Box`, and the judge was right about the
// render: a Callout carries its OWN chrome, so nesting one inside a Card gives a
// bordered region inside a bordered region with the button outside the inner
// border — two elements, visually.
//
// The fix is NOT a `Callout.actions` field or an `EmptyState` kind. `Box` with
// `role: "Card"` already carries `heading` + `children`, so ONE bordered region
// holding heading, prose and action is expressible today — which is exactly the
// vocabulary charter's §1.2 irreducibility gate ("a shape no combination of
// existing kinds, roles and variants can express"). This composition is that
// combination. A `Callout` is the right kind for a *banner* — a message with no
// action; it is the wrong kind for an actionable empty state.
[<NodeFixture "Layout/Box (Phase 767 — the canonical empty state with a CTA: one Card region, no nested Callout)">]
let emptyStateCard: Node<obj> =
    node
        "empty-state-card"
        (NodeKind.Box(
            { Defaults.box with
                Role = BoxRole.Section
                Heading = Some(TextSource.Literal "No saved searches yet")
                Children =
                    [ node
                          "empty-state-note"
                          (NodeKind.Markdown(
                              { Defaults.markdown with
                                  Text =
                                      TextSource.Literal
                                          "Searches you save will appear here so you can re-run them with one click." }
                          ))
                          None
                      { node
                            "empty-state-cta"
                            (NodeKind.Button(
                                { Defaults.button with
                                    Label = TextSource.Literal "Browse jobs"
                                    Icon = Some "search" }
                            ))
                            None with
                          Style =
                              Some
                                  { defaultStyle with
                                      Tone = ToneVariant.Brand
                                      Appearance = Appearance.Solid } } ] }
        ))
        None

// Phase 766 — the boolean TOGGLE affordance, beside a Checkbox so the corpus
// records the distinction the vocabulary now draws. Same data (a bool, the same
// write-back), different control and a11y contract: the toggle renders
// `role="switch"` + `aria-checked`, which a screen reader announces as on/off
// rather than checked.
//
// The demand: 017/c2 x3 + 043/c3 x3 across two unrelated tasks, every sighting
// substituting a `Select` or a `Checkbox` because no switch existed — the
// `contains`/Core#90 fingerprint. `NodeKind.Switch` is the state-bound
// CONDITIONAL and always was; the widget had no spelling until now.
[<NodeFixture "Input/Form (Phase 766 — the Toggle switch affordance beside a Checkbox)">]
let formToggle: Node<obj> =
    let toggleField: FormField<obj> =
        { Defaults.formField with
            Id = "irrigation-running"
            Label = TextSource.Literal "Irrigation"
            Kind =
                FormFieldKind.Toggle(
                    Some(
                        FieldValue.ofBool (
                            Binding.State("irrigation-running", Some Fuaran.UI.Defaults.ControlValueDefaults.checkbox)
                        )
                    ),
                    Option.None
                ) }

    // The contrast case: consent stays a Checkbox. Both in one fixture so the
    // corpus shows a reader WHEN each applies, not merely that both exist.
    let consentField: FormField<obj> =
        { Defaults.formField with
            Id = "accept-terms"
            Label = TextSource.Literal "I accept the terms"
            Kind =
                FormFieldKind.Checkbox(
                    Some(
                        FieldValue.ofBool (
                            Binding.State("accept-terms", Some Fuaran.UI.Defaults.ControlValueDefaults.checkbox)
                        )
                    ),
                    Option.None
                )
            Required = true }

    node
        "form-toggle"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ toggleField; consentField ]
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

/// Phase 864 — the declared constraint vocabulary, in the shape the charter's
/// §7 worked examples name. Four fields carry the four ways a rule can arrive:
/// a `format` alone, a `pattern` with a `message`, a length pair, and the
/// CROSS-FIELD predicate — a `compare` whose operand is `Binding.State` reading
/// the sibling field by its own id, which is the whole cross-field mechanism
/// (the Phase 596 auto-bind already stores every field's value under that key,
/// so no addressing vocabulary is minted).
///
/// The fifth field is the control that carries NO rule, and it is here on
/// purpose: `rule` is `Optional` rather than omit-default, so a field without
/// one must encode with no `rule` key at all — which is what makes every
/// pre-864 form fixture byte-unchanged.
[<NodeFixture "Input/Form (Phase 864 — declared field rules: format / pattern / length pair / cross-field compare)">]
let formFieldRules: Node<obj> =
    let emailField: FormField<obj> =
        { Defaults.formField with
            Id = "work-email"
            Label = TextSource.Literal "Work email"
            Kind =
                FormFieldKind.Text(
                    Some(
                        FieldValue.ofText (
                            Binding.State("work-email", Some Fuaran.UI.Defaults.ControlValueDefaults.text)
                        )
                    ),
                    Option.None
                )
            Required = true
            Rule =
                Some
                    { Compare = None
                      Format = Some TextFormat.Email
                      MaxLength = None
                      Message = None
                      MinLength = None
                      Pattern = None } }

    // `pattern` beside a `message`: the prose does not disappear when the rule
    // is declared, it moves inside the rule, where a host shows it AT the moment
    // the rule is unmet rather than permanently.
    let postcodeField: FormField<obj> =
        { Defaults.formField with
            Id = "postcode"
            Label = TextSource.Literal "Postcode"
            Kind =
                FormFieldKind.Text(
                    Some(
                        FieldValue.ofText (Binding.State("postcode", Some Fuaran.UI.Defaults.ControlValueDefaults.text))
                    ),
                    Option.None
                )
            Required = true
            Rule =
                Some
                    { Compare = None
                      Format = None
                      MaxLength = None
                      Message = Some(TextSource.Literal "Enter a UK postcode, e.g. EH1 1YZ")
                      MinLength = None
                      Pattern = Some "[A-Z]{1,2}[0-9][A-Z0-9]? ?[0-9][A-Z]{2}" } }

    let usernameField: FormField<obj> =
        { Defaults.formField with
            Id = "username"
            Label = TextSource.Literal "Username"
            Kind =
                FormFieldKind.Text(
                    Some(
                        FieldValue.ofText (Binding.State("username", Some Fuaran.UI.Defaults.ControlValueDefaults.text))
                    ),
                    Option.None
                )
            Required = true
            Rule =
                Some
                    { Compare = None
                      Format = None
                      MaxLength = Some 24
                      Message = None
                      MinLength = Some 3
                      Pattern = None } }

    let startDateField: FormField<obj> =
        { Defaults.formField with
            Id = "hire-start-date"
            Label = TextSource.Literal "Start date"
            Kind =
                FormFieldKind.DateTime(
                    Some(
                        FieldValue.ofText (
                            Binding.State("hire-start-date", Some Fuaran.UI.Defaults.ControlValueDefaults.dateTime)
                        )
                    ),
                    Option.None,
                    DateTimeVariant.Date,
                    None,
                    None,
                    None
                )
            Required = true }

    // The cross-field predicate, and the reason it needed almost no new
    // vocabulary. `gte` against `State("hire-start-date")` is the exact intent
    // the ×10 `stress-004/c3` sighting cluster restated as help text every time.
    let endDateField: FormField<obj> =
        { Defaults.formField with
            Id = "hire-end-date"
            Label = TextSource.Literal "End date"
            Kind =
                FormFieldKind.DateTime(
                    Some(
                        FieldValue.ofText (
                            Binding.State("hire-end-date", Some Fuaran.UI.Defaults.ControlValueDefaults.dateTime)
                        )
                    ),
                    Option.None,
                    DateTimeVariant.Date,
                    None,
                    None,
                    None
                )
            Required = true
            Rule =
                Some
                    { Compare =
                        Some
                            { Against = Binding.State("hire-start-date", Option.None)
                              Op = CompareOp.Gte }
                      Format = None
                      MaxLength = None
                      Message = Some(TextSource.Literal "End date must be on or after the start date")
                      MinLength = None
                      Pattern = None } }

    node
        "form-field-rules"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ emailField; postcodeField; usernameField; startDateField; endDateField ]
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

/// Phase 1692, carrying Phase 1691's deferred codec-host half. `enum-tokens.json`
/// publishes the wire token for every mapped enum case; 1691 measured whether the
/// corpus already exercised each of them in ITS OWN SLOT and found it did not.
/// Five emittable tokens had no round-trip vector anywhere — `TextFormat.Url`,
/// `TextFormat.Tel`, and `CompareOp` `Neq` / `Lt` / `Lte` — so a host could have
/// spelled any of the five wrongly and every cross-host gate would have stayed
/// green. (Independently re-measured before this fixture was written: `format`
/// carried only `email`, and `op` only `eq` / `gt` / `gte`, across all 549
/// fixtures.) This carries all five in one tree, because the alternative is five
/// near-identical forms and the token is the only thing that differs.
///
/// Every compare names a SIBLING FIELD's id, which is where a form field's value
/// lives, so nothing here trips FUARAN099 (a compare whose key no field owns) —
/// a fixture that raised a pre-emit defect would be teaching the shape it exists
/// to pin against.
[<NodeFixture "Input/Form (Phase 1692, carrying 1691 — the five mapped enum tokens with no round-trip vector anywhere in the corpus: TextFormat url / tel, CompareOp neq / lt / lte)">]
let formRuleTokens: Node<obj> =
    let plain (id: string) (label: string) : FormField<obj> =
        { Defaults.formField with
            Id = id
            Label = TextSource.Literal label
            Kind =
                FormFieldKind.Text(
                    Some(FieldValue.ofText (Binding.State(id, Some Fuaran.UI.Defaults.ControlValueDefaults.text))),
                    Option.None
                )
            Required = true }

    let withRule (id: string) (label: string) (rule: FieldRule) : FormField<obj> =
        { plain id label with Rule = Some rule }

    let noRule: FieldRule =
        { Compare = None
          Format = None
          MaxLength = None
          Message = None
          MinLength = None
          Pattern = None }

    let compare (against: string) (op: CompareOp) : FieldRule =
        { noRule with
            Compare =
                Some
                    { Against = Binding.State(against, Option.None)
                      Op = op } }

    node
        "form-rule-tokens"
        (NodeKind.Form(
            { Defaults.form with
                Fields =
                    [ withRule
                          "homepage"
                          "Homepage"
                          { noRule with
                              Format = Some TextFormat.Url }
                      withRule
                          "mobile"
                          "Mobile"
                          { noRule with
                              Format = Some TextFormat.Tel }
                      withRule
                          "secret"
                          "Secret"
                          { noRule with
                              Format = Some TextFormat.Password }
                      plain "code" "Access code"
                      withRule "confirm-code" "Confirm code" (compare "code" CompareOp.Neq)
                      plain "max-spend" "Ceiling"
                      withRule "min-spend" "Floor" (compare "max-spend" CompareOp.Lt)
                      withRule "target-spend" "Target" (compare "max-spend" CompareOp.Lte) ]
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

/// canonical bytes carry NO `value` key on any field (mirror of the
/// filters-declarative minimal chip). Pins the round-trip: decode
/// synthesises the same bindings back, encode omits them again.
[<NodeFixture "Input/Form (Phase 596 — symmetric auto-bind, omitted-value fields)">]
let formDeclarativeMinimal: Node<obj> =
    let textField: FormField<obj> =
        { Defaults.formField with
            Id = "guest-name"
            Label = TextSource.Literal "Name"
            Kind =
                FormFieldKind.Text(
                    Some(
                        FieldValue.ofText (
                            Binding.State("guest-name", Some Fuaran.UI.Defaults.ControlValueDefaults.text)
                        )
                    ),
                    Option.None
                )
            Required = true }

    let numberField: FormField<obj> =
        { Defaults.formField with
            Id = "party-size"
            Label = TextSource.Literal "Party size"
            Kind =
                FormFieldKind.Number(
                    Some(
                        FieldValue.ofNumber (
                            Binding.State("party-size", Some Fuaran.UI.Defaults.ControlValueDefaults.number)
                        )
                    ),
                    Option.None
                ) }

    let choiceField: FormField<obj> =
        { Defaults.formField with
            Id = "seating"
            Label = TextSource.Literal "Seating"
            Kind =
                FormFieldKind.Choice(
                    Binding.Static(
                        Some
                            [ { Value = "indoor"
                                Label = TextSource.Literal "Indoor" }
                              { Value = "terrace"
                                Label = TextSource.Literal "Terrace" } ]
                    ),
                    Some(FieldValue.ofText (Binding.State("seating", Fuaran.UI.Defaults.ControlValueDefaults.choice))),
                    Option.None
                ) }

    let dateField: FormField<obj> =
        { Defaults.formField with
            Id = "visit-date"
            Label = TextSource.Literal "Date"
            Kind =
                FormFieldKind.DateTime(
                    Some(
                        FieldValue.ofText (
                            Binding.State("visit-date", Some Fuaran.UI.Defaults.ControlValueDefaults.dateTime)
                        )
                    ),
                    Option.None,
                    DateTimeVariant.Date,
                    None,
                    None,
                    None
                )
            Required = true }

    node
        "form-declarative-minimal"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ textField; numberField; choiceField; dateField ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Book" }
        ))
        None

/// Phase 2811 — the three value-bearing field kinds no vector covered with an
/// absent value: `TextArea`, `RangedNumber` and `Range`, each with its value slot
/// and handler omitted, so the canonical bytes carry no `value` key and decode
/// takes the field's own auto-binding (Phase 596).
[<NodeFixture "Input/Form (Phase 2811 — TextArea, RangedNumber and Range with no value)">]
let formUnvaluedTextAreaAndRanges: Node<obj> =
    let textareaField: FormField<obj> =
        { Defaults.formField with
            Id = "remarks"
            Label = TextSource.Literal "Remarks"
            Kind = FormFieldKind.TextArea(Option.None, Option.None, 4) }

    let rangedField: FormField<obj> =
        { Defaults.formField with
            Id = "guests"
            Label = TextSource.Literal "Guests"
            Kind = FormFieldKind.RangedNumber(Option.None, Option.None, Some 1.0, Some 12.0, Some 1.0) }

    let rangeField: FormField<obj> =
        { Defaults.formField with
            Id = "budget"
            Label = TextSource.Literal "Budget"
            Kind = FormFieldKind.Range(Option.None, Option.None, Some 0.0, Some 500.0, Option.None) }

    node
        "form-unvalued-textarea-ranges"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ textareaField; rangedField; rangeField ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Send" }
        ))
        None

/// Handler-free interactive layouts + select (Phase 426): tabs whose
/// `ActiveIndex` is State-bound with `onSelect` omitted (a click writes the
/// index back), a dismissable modal whose `Open` is State-bound with
/// `onDismiss` omitted (dismiss writes `false`), a disclosure whose `Open` is
/// State-bound with `onToggle` omitted, and a single-select whose `Value` is
/// State-bound with `onChange` omitted — the full declarative-floor wire.
[<NodeFixture "Layout/Stack (Phase 426 — declarative tabs + modal + disclosure + select, handlers omitted)">]
let controlsDeclarative: Node<obj> =
    let tabsNode =
        node
            "decl-tabs"
            (NodeKind.Tabs(
                { Defaults.tabs with
                    Children = [ markdown ]
                    ActiveIndex = Binding.State("activePane", Some 0) }
            ))
            None

    let modalNode =
        node
            "decl-modal"
            (NodeKind.Modal(
                { Defaults.modal with
                    Open = Binding.State("modalOpen", Some false)
                    Heading = Some(TextSource.Literal "Confirm")
                    Children = [ withId "markdown-2" markdown ] }
            ))
            None

    let disclosureNode =
        node
            "decl-disclosure"
            (NodeKind.Disclosure(
                { Defaults.disclosure with
                    Heading = TextSource.Literal "Advanced"
                    Open = Binding.State("advancedOpen", Some false)
                    Children = [ withId "markdown-3" markdown ] }
            ))
            None

    let selectNode =
        node
            "decl-select"
            (NodeKind.Select(
                { Defaults.select with
                    Label = TextSource.Literal "Region"
                    Source =
                        Binding.Static(
                            Some
                                [ { Value = "uk"
                                    Label = TextSource.Literal "UK" } ]
                        )
                    Value = Some(Binding.State("region", None))
                    Placeholder = Some(TextSource.Literal "Choose one") }
            ))
            None

    node
        "controls-declarative"
        (NodeKind.Box(
            { Defaults.box with
                Children = [ tabsNode; modalNode; disclosureNode; selectNode ] }
        ))
        None

/// Closure-authored counterparts for the Phase 426 sentinel keys that were
/// previously never encoded: tabs with a tag-overlay `onSelectTag` closure, a
/// disclosure with an `onToggle` closure, and a multi-select with an
/// `onChangeMulti` closure — each now rides the wire as its own `"<closure>"`
/// sentinel and decodes to the inert `Some` placeholder.
[<NodeFixture "Layout/Stack (Phase 426 — closure-authored onSelectTag / onToggle / onChangeMulti sentinels)">]
let multiSelectClosure: Node<obj> =
    let tabsNode =
        node
            "closure-tabs"
            (NodeKind.Tabs(
                { Defaults.tabs with
                    Children = [ markdown; sparkline ]
                    OnSelect = Some(fun _ -> placeholderChain)
                    TabTags = Some [ "overview"; "detail" ]
                    ActiveTag = Some(Binding.Static(Some "overview"))
                    OnSelectTag = Some(fun _ -> placeholderChain) }
            ))
            None

    let disclosureNode =
        node
            "closure-disclosure"
            (NodeKind.Disclosure(
                { Defaults.disclosure with
                    Heading = TextSource.Literal "Advanced"
                    OnToggle = Some(fun _ -> placeholderChain)
                    Children = [ withId "markdown-2" markdown ] }
            ))
            None

    let multiNode =
        node
            "closure-multiselect"
            (NodeKind.Select(
                { Defaults.select with
                    Label = TextSource.Literal "Tags"
                    Source =
                        Binding.Static(
                            Some
                                [ { Value = "red"
                                    Label = TextSource.Literal "Red" } ]
                        )
                    OnChange = Some(fun _ -> placeholderChain)
                    Value = None
                    Multiple = true
                    Values = Some(Binding.Static(Some [ "red" ]))
                    OnChangeMulti = Some(fun _ -> placeholderChain) }
            ))
            None

    node
        "controls-closure"
        (NodeKind.Box(
            { Defaults.box with
                Children = [ tabsNode; disclosureNode; multiNode ] }
        ))
        None

// ─── Visualisation fixtures ──────────────────────────────────────────────

[<NodeFixture "Visualisation/Grid">]
let gridVis: Node<obj> =
    let col: ColumnErased<obj> =
        { Defaults.columnErased with
            Label = "Channel"
            Value = Some(fun _ -> CellValue.Empty) }

    node
        "grid-1"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source =
                    // fuaran#665 — typed rows: a Static rows payload IS wire-representable
                    // (int cells ride rule 5's integer form). Mirrors Fuaran-Core's
                    // authored `gridNode` sample byte-for-byte.
                    Binding.Static(
                        Some(
                            Seq.ofList
                                [ (Map.ofList [ "channel", box "Direct"; "revenue", box 1200 ]: Row)
                                  Map.ofList [ "channel", box "Referral"; "revenue", box 830 ] ]
                        )
                    )
                RowKey = Some(fun _ -> "<closure>")
                Columns = [ col ] }
        ))
        None

/// Phase 1473 — a grid declaring that its ROWS are not split across a page
/// boundary. One new member, for the reason `boxKeepTogether` states.
///
/// This is the half no wrapper reaches: a box around the grid keeps the whole
/// grid together, but nothing outside the grid knows where a row ends, so a
/// wrapped cell torn across the boundary can only be prevented from here.
[<NodeFixture "Visualisation/Grid (Phase 1473 keepRowsTogether, the only new member)">]
let gridKeepRowsTogether: Node<obj> =
    let col: ColumnErased<obj> =
        { Defaults.columnErased with
            Label = "Note"
            Field = Some "note" }

    node
        "grid-keep-rows-together-1"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = Binding.Query("notes", (fun _ -> Seq.empty), None)
                RowKeyField = Some "note"
                Columns = [ col ]
                KeepRowsTogether = true }
        ))
        None

/// Phase 1473 — a grid declaring that its column headers REPEAT at the top of
/// every page it continues onto. One new member again.
///
/// Irreducible for the same reason: the header is the grid's own row group, and
/// nothing outside the grid can name it. The projection is
/// `display: table-header-group`, which makes the repetition the paged
/// formatter's job — so it holds with no script at all.
[<NodeFixture "Visualisation/Grid (Phase 1473 repeatHeader, the only new member)">]
let gridRepeatHeader: Node<obj> =
    let col: ColumnErased<obj> =
        { Defaults.columnErased with
            Label = "Line"
            Field = Some "line" }

    node
        "grid-repeat-header-1"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = Binding.Query("lines", (fun _ -> Seq.empty), None)
                RowKeyField = Some "line"
                Columns = [ col ]
                RepeatHeader = true }
        ))
        None

/// Phase 1125 — the export affordance: a grid whose rows are the reader's to
/// take. Exactly ONE new member is set, for the reason the print-break fixtures
/// beside it record: a fixture that also declared a neighbour could decode with
/// `exportable` silently dropped and still round-trip, proving nothing about the
/// slot it was written for.
///
/// The document is a bound grid with two columns and a row key, because that is
/// the shape the declaration is FOR — a grid a reader sorts, pages and then
/// wants a copy of. The fact it declares is not available to a host any other
/// way: a host can offer *save this table* in its own chrome over data IT
/// served, and only the document knows that THIS grid's rows are the ones the
/// reader may take.
[<NodeFixture "Visualisation/Grid (Phase 1125 exportable, the only new member)">]
let gridExportable: Node<obj> =
    let reference: ColumnErased<obj> =
        { Defaults.columnErased with
            Label = "Reference"
            Field = Some "reference" }

    let amount: ColumnErased<obj> =
        { Defaults.columnErased with
            Label = "Amount"
            Field = Some "amount"
            Format = CellFormat.Currency("GBP", None, None)
            Kind = CellKindErased.Numeric }

    node
        "grid-exportable-1"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = Binding.Query("settlements", (fun _ -> Seq.empty), None)
                RowKeyField = Some "reference"
                Columns = [ reference; amount ]
                Exportable = true }
        ))
        None

/// Phase 2768 — the grid's `exportable`, admitted unchanged on a chart: the values
/// the chart plotted are the reader's to take. The only member this fixture adds
/// to an ordinary bar chart; omitted at `false`, so no other chart fixture moves.
[<NodeFixture "Visualisation/Chart (Phase 2768 exportable, the only new member)">]
let chartExportable: Node<obj> =
    node
        "chart-exportable-1"
        (NodeKind.Chart(
            { Defaults.chart with
                Kind = ChartKind.Bar
                Source = Binding.Query("takings", (fun _ -> Seq.empty), None)
                XField = "quarter"
                YFields = [ "revenue" ]
                Exportable = true }
        ))
        None

/// Phase 750 — `CellKindErased.TonedPill`, the wire-expressible conditional tone.
/// The whole point of the fixture is that EVERY part of it rides the wire: the rows
/// are embedded columnar data, the two display columns project row properties by
/// `field` (no `value` closure), and the status column's tone comes from a declared
/// value→tone map. Nothing here erases to a sentinel, so a decoded tree renders the
/// delayed rows visually distinguished with zero host code — which is exactly what a
/// hosted `Pill` cannot express.
///
/// Deliberately exercises both `default` postures in one document: the status column
/// declares `Subdued` for a value the map does not mention (emitted), the carrier
/// column leaves it at `ToneVariant.Default` (omitted-when-default, so the key is
/// absent). One fixture, both branches of the omit rule.
[<NodeFixture "Visualisation/Grid (Phase 750 — TonedPill: value-conditional cell tone declared as a value→tone map)">]
let gridTonedPill: Node<obj> =
    let source =
        Fuaran.Core.Embedded
            { Schema =
                [ Fuaran.Core.Field.create "id" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "carrier" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "status" Fuaran.Core.StringType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs
                      "id"
                      (Fuaran.Core.Vector.ofList [ "SHP-1001"; "SHP-1002"; "SHP-1003" ])
                      Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofStrs
                      "carrier"
                      (Fuaran.Core.Vector.ofList [ "Northwind"; "Meridian"; "Northwind" ])
                      Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofStrs
                      "status"
                      (Fuaran.Core.Vector.ofList [ "On time"; "Delayed"; "Cancelled" ])
                      Fuaran.Core.AllValid ] }

    let declarative (label: string) (field: string) (kind: CellKindErased<obj>) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field
            Kind = kind }

    node
        "grid-toned-pill"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = Binding.Transform(TransformSource.Data(source), [], None)
                RowKeyField = Some "id"
                Columns =
                    [ declarative "Shipment" "id" CellKindErased.Text
                      declarative
                          "Carrier"
                          "carrier"
                          (CellKindErased.TonedPill(
                              "carrier",
                              Map [ "Meridian", ToneVariant.Info ],
                              // Left at the identity default — the `default` key is OMITTED.
                              ToneVariant.Default
                          ))
                      declarative
                          "Status"
                          "status"
                          (CellKindErased.TonedPill(
                              "status",
                              Map
                                  [ "On time", ToneVariant.Success
                                    "Delayed", ToneVariant.Warning
                                    "Cancelled", ToneVariant.Critical ],
                              // Non-identity — the `default` key IS emitted.
                              ToneVariant.Subdued
                          )) ] }
        ))
        None

[<NodeFixture "Visualisation/Chart">]
let chart: Node<obj> =
    node
        "chart-1"
        (NodeKind.Chart(
            { Defaults.chart with
                Source =
                    // fuaran#665 — typed rows (see grid-1). Mirrors Fuaran-Core's
                    // authored `chartNode` sample byte-for-byte.
                    Binding.Static(
                        Some(
                            Seq.ofList
                                [ (Map.ofList [ "cost", box 420; "month", box "Jan"; "revenue", box 980 ]: Row)
                                  Map.ofList [ "cost", box 390; "month", box "Feb"; "revenue", box 1105 ] ]
                        )
                    )
                XField = "month"
                YFields = [ "revenue"; "cost" ]
                Title = Some(TextSource.Literal "Channel mix")
                // Absent (Phase 876) — the ordinary shape: no declared value
                // meaning, so the lowering's canonical default rendering applies.
                ValueFormat = None
                // Absent (Phase 878) — likewise the ordinary shape: both axis
                // titles fall back to their capitalised field names and no
                // subtitle draws. `chart-axis-titles` pins the present half.
                XTitle = None
                // Stacked = true (Phase 126) — exercises the now-carried
                // stacked-vs-grouped chart intent round-tripping.
                Stacked = true }
        ))
        None

/// Phase 876 — `valueFormat`: the value axis's declared number format, reusing
/// the existing `Format` vocabulary (no parallel formatting DU was minted). The
/// PRESENT half of the pair (`chart-1` pins the absent half).
[<NodeFixture "Visualisation/Chart (Phase 876 — valueFormat: the value axis's declared number format)">]
let chartValueFormat: Node<obj> =
    node
        "chart-value-format"
        (NodeKind.Chart(
            { Defaults.chart with
                Source =
                    Binding.Static(
                        Some(
                            Seq.ofList
                                [ (Map.ofList [ "month", box "Jan"; "revenue", box 12500000 ]: Row)
                                  Map.ofList [ "month", box "Feb"; "revenue", box 15200000 ] ]
                        )
                    )
                Kind = ChartKind.Bar
                XField = "month"
                YFields = [ "revenue" ]
                Title = Some(TextSource.Literal "Revenue")
                ValueFormat = Some(Format.Currency("GBP", None)) }
        ))
        None

/// Phase 878 — `xTitle` / `yTitle` / `subtitle`: the axis NAMES and the muted
/// line under the title. The PRESENT half of the pair (`chart-1` pins the
/// absent half, where both axes fall back to their capitalised field names).
/// The subtitle states the unit, which is also the shape that exercises the
/// dedupe rule: an explicit subtitle suppresses the lowering's own
/// display-unit slot.
[<NodeFixture "Visualisation/Chart (Phase 878 — xTitle/yTitle/subtitle: the axis names + the muted subtitle)">]
let chartAxisTitles: Node<obj> =
    node
        "chart-axis-titles"
        (NodeKind.Chart(
            { Defaults.chart with
                Source =
                    Binding.Static(
                        Some(
                            Seq.ofList
                                [ (Map.ofList [ "quarter", box "Q1"; "revenue", box 12500000 ]: Row)
                                  Map.ofList [ "quarter", box "Q2"; "revenue", box 15200000 ] ]
                        )
                    )
                Kind = ChartKind.Bar
                XField = "quarter"
                YFields = [ "revenue" ]
                Title = Some(TextSource.Literal "Revenue by quarter")
                ValueFormat = Some(Format.Currency("GBP", None))
                XTitle = Some(TextSource.Literal "Quarter")
                YTitle = Some(TextSource.Literal "Revenue")
                Subtitle = Some(TextSource.Literal "Millions of £") }
        ))
        None

/// Phase 880 — `legendPosition`: WHERE the legend sits. The PRESENT half of the
/// pair (every other chart fixture pins the absent half, which means "the host
/// style's default", not "no legend"). Two series, so the chart genuinely has a
/// legend to place, and `Bottom` is chosen deliberately over the default
/// `Right`: a fixture that names the value the style would have picked anyway
/// cannot show that the wire field was read at all.
[<NodeFixture "Visualisation/Chart (Phase 880 — legendPosition: the legend's declared edge)">]
let chartLegendPosition: Node<obj> =
    node
        "chart-legend-position"
        (NodeKind.Chart(
            { Defaults.chart with
                Source =
                    Binding.Static(
                        Some(
                            Seq.ofList
                                [ (Map.ofList [ "region", box "North"; "sales", box 80; "target", box 100 ]: Row)
                                  Map.ofList [ "region", box "South"; "sales", box 130; "target", box 110 ] ]
                        )
                    )
                Kind = ChartKind.Bar
                XField = "region"
                YFields = [ "sales"; "target" ]
                Title = Some(TextSource.Literal "Sales vs target")
                LegendPosition = Some ChartLegendPosition.Bottom }
        ))
        None

/// Phase 3126 (D90) — `series` and the members that read it: every slot of a
/// `ChartSeriesSpec` present once, the chart's own fact column and its right
/// axis' title and format.
[<NodeFixture "Visualisation/Chart (Phase 3126 — series stated one by one: mark, axis, stack, interval, role and fact)">]
let chartSeries: Node<obj> =
    node
        "chart-series"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("trading", (fun _ -> Seq.empty), None)
                Kind = ChartKind.Bar
                XField = "month"
                Series =
                    Some
                        [ { Defaults.chartSeries "home" with
                              Label = Some(TextSource.Literal "Home")
                              StackGroup = Some "sales" }
                          { Defaults.chartSeries "away" with
                              StackGroup = Some "sales"
                              FactField = Some "away_id" }
                          { Defaults.chartSeries "outlook" with
                              Kind = Some ChartSeriesKind.Area
                              Axis = Some ChartSeriesAxis.Primary
                              Role = Some ChartSeriesRole.Forecast }
                          { Defaults.chartSeries "margin" with
                              Kind = Some ChartSeriesKind.Line
                              Axis = Some ChartSeriesAxis.Secondary
                              Interval =
                                  Some
                                      { Low = "margin_low"
                                        High = "margin_high" }
                              Role = Some ChartSeriesRole.Comparison } ]
                Y2Title = Some(TextSource.Literal "Margin")
                Y2Format = Some(Format.Percent(Some 1))
                FactField = Some "id" }
        ))
        None

/// Phase 3126 (D90) — `normalized`: a chart's stacks as shares of 100%.
[<NodeFixture "Visualisation/Chart (Phase 3126 — normalized: stacks drawn as shares)">]
let chartNormalized: Node<obj> =
    node
        "chart-normalized"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("orders", (fun _ -> Seq.empty), None)
                Kind = ChartKind.Area
                XField = "month"
                YFields = [ "home"; "away" ]
                Stacked = true
                Normalized = true }
        ))
        None

/// Phase 3127 (D91) — a line chart over instants, its left axis fitted and its right
/// one logarithmic, smoothed, marked and named at its lines' ends.
[<NodeFixture "Visualisation/Chart (Phase 3127 — yScale, y2Scale, Instant, curve, markers and EndsWithSeries)">]
let chartScalesAndCurve: Node<obj> =
    node
        "chart-scales-and-curve"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("latency", (fun _ -> Seq.empty), None)
                Kind = ChartKind.Line
                XField = "at"
                XScale = Some ChartXScale.Instant
                Series =
                    Some
                        [ Defaults.chartSeries "p50"
                          { Defaults.chartSeries "requests" with
                              Axis = Some ChartSeriesAxis.Secondary } ]
                YScale = Some ChartYScale.FitData
                Y2Scale = Some ChartYScale.Log10
                Curve = Some CurveMethod.MonotoneCubic
                Markers = true
                LegendPosition = Some ChartLegendPosition.EndsWithSeries
                Annotations =
                    Some
                        [ ChartAnnotation.EventMarker(
                              ChartAnnotationX.Date "2026-03-01T09:45Z",
                              Some(TextSource.Literal "Deploy")
                          ) ] }
        ))
        None

/// Phase 3127 (D91) — `SymLog`, the one scale with a member of its own, and the curve
/// that is straight lines, said aloud.
[<NodeFixture "Visualisation/Chart (Phase 3127 — a symmetric logarithmic scale and its threshold, and a linear curve)">]
let chartSymLog: Node<obj> =
    node
        "chart-symlog"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("ledger", (fun _ -> Seq.empty), None)
                Kind = ChartKind.Line
                XField = "day"
                YFields = [ "balance" ]
                Curve = Some CurveMethod.Linear
                YScale = Some(ChartYScale.SymLog 0.5) }
        ))
        None

/// Phase 3127 (D91) — a `Donut`: the hole's share of the radius, and what its total
/// measures.
[<NodeFixture "Visualisation/Chart (Phase 3127 — Donut: innerRadius and centreLabel)">]
let chartDonut: Node<obj> =
    node
        "chart-donut"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("spend", (fun _ -> Seq.empty), None)
                Kind = ChartKind.Donut
                XField = "channel"
                YFields = [ "amount" ]
                InnerRadius = Some 0.7
                CentreLabel = Some(TextSource.Literal "Spend") }
        ))
        None

/// Phase 3127 (D91) — a `Histogram`: rows that are already bins, by their two bounds.
[<NodeFixture "Visualisation/Chart (Phase 3127 — Histogram: binEndField)">]
let chartHistogram: Node<obj> =
    node
        "chart-histogram"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("ages", (fun _ -> Seq.empty), None)
                Kind = ChartKind.Histogram
                XField = "from"
                BinEndField = Some "to"
                YFields = [ "people" ] }
        ))
        None

/// Phase 3128 (D92) — what a reader may do to a chart, and where it is held: the window
/// the axis is drawn over, the selection along it, and the navigator.
[<NodeFixture "Visualisation/Chart (Phase 3128 — viewportStateKey, brushStateKey and showNavigator)">]
let chartExploration: Node<obj> =
    node
        "chart-exploration"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("traffic", (fun _ -> Seq.empty), None)
                Kind = ChartKind.Line
                XField = "day"
                YFields = [ "sessions" ]
                XScale = Some ChartXScale.Temporal
                ViewportStateKey = Some "traffic.window"
                BrushStateKey = Some "traffic.selection"
                ShowNavigator = true }
        ))
        None

/// Phase 3129 (D94) — what a reader may drag on a chart: a line at a value, with a step, a
/// marker on the time axis, and one plotted value.
[<NodeFixture "Visualisation/Chart (Phase 3129 — handles: values a reader drags)">]
let chartHandles: Node<obj> =
    node
        "chart-handles"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("orders", (fun _ -> Seq.empty), None)
                Kind = ChartKind.Line
                XField = "day"
                YFields = [ "orders" ]
                XScale = Some ChartXScale.Temporal
                Handles =
                    [ { Fuaran.movableLine "Target" "orders.target" (0.0, 100.0) 40.0 with
                          Step = Some 5.0 }
                      Fuaran.movableMarker "Launch" "orders.launch" ("2026-01-01", "2026-03-31") "2026-02-01"
                      Fuaran.movablePoint "Expected in March" "orders.march" (0.0, 100.0) "orders" "2026-03-01" ] }
        ))
        None

/// Phase 3129 (D94) — a line across a numeric x axis.
[<NodeFixture "Visualisation/Chart (Phase 3129 — a handle on a numeric x axis)">]
let chartHandleAcross: Node<obj> =
    node
        "chart-handle-x"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("prices", (fun _ -> Seq.empty), None)
                Kind = ChartKind.Scatter
                XField = "price"
                YFields = [ "volume" ]
                Handles = [ Fuaran.movableLineX "Ceiling" "ceiling" (0.0, 60.0) 32.5 ] }
        ))
        None

/// Phase 3130 (D95) — a `BoxPlot`: five columns by position, its outliers and an axis
/// fitted to them.
[<NodeFixture "Visualisation/Chart (Phase 3130 — BoxPlot: outlierField)">]
let chartBoxPlot: Node<obj> =
    node
        "chart-box-plot"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("times", (fun _ -> Seq.empty), None)
                Kind = ChartKind.BoxPlot
                XField = "team"
                YFields = [ "low"; "q1"; "median"; "q3"; "high" ]
                OutlierField = Some "outlier"
                YScale = Some ChartYScale.FitData
                Orientation = Orientation.Horizontal }
        ))
        None

/// Phase 3130 (D95) — a `RangeBar` whose two ends are dates, which its value axis says.
[<NodeFixture "Visualisation/Chart (Phase 3130 — RangeBar: a Temporal value axis)">]
let chartRangeBar: Node<obj> =
    node
        "chart-range-bar"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("plan", (fun _ -> Seq.empty), None)
                Kind = ChartKind.RangeBar
                XField = "task"
                YFields = [ "start"; "end" ]
                YScale = Some ChartYScale.Temporal
                Orientation = Orientation.Horizontal }
        ))
        None

/// Phase 3130 (D95) — a `RangeBar` whose two ends are timestamps.
[<NodeFixture "Visualisation/Chart (Phase 3130 — RangeBar: an Instant value axis)">]
let chartRangeBarInstant: Node<obj> =
    node
        "chart-range-bar-instant"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("jobs", (fun _ -> Seq.empty), None)
                Kind = ChartKind.RangeBar
                XField = "job"
                YFields = [ "began"; "ended" ]
                YScale = Some ChartYScale.Instant }
        ))
        None

/// Phase 3130 (D95) — a `Treemap` in groups, its values written in its tiles.
[<NodeFixture "Visualisation/Chart (Phase 3130 — Treemap: groupField)">]
let chartTreemap: Node<obj> =
    node
        "chart-treemap"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("sales", (fun _ -> Seq.empty), None)
                Kind = ChartKind.Treemap
                XField = "product"
                YFields = [ "revenue" ]
                GroupField = Some "range"
                DataLabels = Some ChartDataLabels.Ends }
        ))
        None

/// Phase 3130 (D95) — a `Sankey`: its source is the x field, its target the first y field
/// and its value the second.
[<NodeFixture "Visualisation/Chart (Phase 3130 — Sankey: yFields are target and value)">]
let chartSankey: Node<obj> =
    node
        "chart-sankey"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("energy", (fun _ -> Seq.empty), None)
                Kind = ChartKind.Sankey
                XField = "from"
                YFields = [ "to"; "amount" ]
                FactField = Some "factId" }
        ))
        None

/// Phase 3131 (D96) — a `Choropleth`: two regions, one with a hole, a name and a place
/// for it, over a declared scale.
[<NodeFixture "Visualisation/Chart (Phase 3131 — Choropleth: regions)">]
let chartChoropleth: Node<obj> =
    node
        "chart-choropleth"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("rates", (fun _ -> Seq.empty), None)
                Kind = ChartKind.Choropleth
                XField = "ward"
                YFields = [ "rate" ]
                Scale = Some(ChartScale.Diverging(Some 0.0, None, None))
                Regions =
                    [ { Key = "N"
                        Label = Some(TextSource.Literal "North")
                        LabelAt = Some { X = 5.0; Y = 4.5 }
                        Outline = [ [ 0.0; 0.0; 10.0; 0.0; 10.0; 8.0; 0.0; 8.0 ] ] }
                      { Key = "S"
                        Label = None
                        LabelAt = None
                        Outline =
                          [ [ 0.0; 8.0; 10.0; 8.0; 10.0; 16.0; 0.0; 16.0 ]
                            [ 2.0; 10.0; 4.25; 10.0; 4.25; 12.0 ] ] } ] }
        ))
        None

/// Phase 2656 (D106) — a `Fan` chart comparing two mirrored share series about the vertical
/// diameter with a central hub label.
[<NodeFixture "Visualisation/Chart (Phase 2656 — Fan: mirrored share comparison)">]
let chartFan: Node<obj> =
    node
        "chart-fan"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("shares", (fun _ -> Seq.empty), None)
                Kind = ChartKind.Fan
                XField = "segment"
                YFields = [ "cohortA" ]
                Series2 = Some "cohortB"
                CentreLabel = Some(TextSource.Literal "Share") }
        ))
        None

/// Phase 2656 (D106) — a `NestedFunnel` over an explicit stage ladder under `Conversion` base
/// with a reference-entity comparison series.
[<NodeFixture "Visualisation/Chart (Phase 2656 — NestedFunnel: ordered stages and conversion base)">]
let chartNestedFunnel: Node<obj> =
    node
        "chart-nested-funnel"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("funnel", (fun _ -> Seq.empty), None)
                Kind = ChartKind.NestedFunnel
                XField = "stage"
                YFields = [ "primary" ]
                Series2 = Some "benchmark"
                Stages = Some [ "Aware"; "Consider"; "Trial"; "Repeat" ]
                FunnelBase = Some FunnelBase.Conversion }
        ))
        None

/// Phase 2656 (D106) — a `Dumbbell` paired comparison chart across categories.
[<NodeFixture "Visualisation/Chart (Phase 2656 — Dumbbell: paired gap comparison)">]
let chartDumbbell: Node<obj> =
    node
        "chart-dumbbell"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("gaps", (fun _ -> Seq.empty), None)
                Kind = ChartKind.Dumbbell
                XField = "attribute"
                YFields = [ "baseline" ]
                Series2 = Some "followup"
                Orientation = Orientation.Horizontal }
        ))
        None

/// Phase 2656 (D106) — a `Waterfall` additive bridge with `Start`, `Subtotal` and `Total` steps.
[<NodeFixture "Visualisation/Chart (Phase 2656 — Waterfall: additive step bridge)">]
let chartWaterfall: Node<obj> =
    node
        "chart-waterfall"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("bridge", (fun _ -> Seq.empty), None)
                Kind = ChartKind.Waterfall
                XField = "step"
                YFields = [ "amount" ]
                Steps =
                    Some
                        [ { Key = "Opening"
                            Kind = WaterfallStepKind.Start }
                          { Key = "Operating"
                            Kind = WaterfallStepKind.Subtotal }
                          { Key = "Closing"
                            Kind = WaterfallStepKind.Total } ] }
        ))
        None

/// Phase 2656 (D106) — a `Slope` two-period comparison chart with an explicit mover threshold.
[<NodeFixture "Visualisation/Chart (Phase 2656 — Slope: two-period entity movement)">]
let chartSlope: Node<obj> =
    node
        "chart-slope"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("periods", (fun _ -> Seq.empty), None)
                Kind = ChartKind.Slope
                XField = "entity"
                YFields = [ "period1" ]
                Series2 = Some "period2"
                MoverThreshold = Some 5.0 }
        ))
        None

/// Phase 2656 (D106) — a `CorrespondenceMap` two-dimensional association map with row and column
/// entity fields and explained inertia shares.
[<NodeFixture "Visualisation/Chart (Phase 2656 — CorrespondenceMap: row/column association plane)">]
let chartCorrespondenceMap: Node<obj> =
    node
        "chart-correspondence-map"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.Query("biplot", (fun _ -> Seq.empty), None)
                Kind = ChartKind.CorrespondenceMap
                XField = "dim1"
                YFields = [ "dim2" ]
                RowField = Some "rowEntity"
                ColumnField = Some "colEntity"
                Inertia = Some [ 0.62; 0.24 ]
                PathField = Some "ringOrder" }
        ))
        None

/// Phase 881 — `dataLabels`: whether the values are written onto the picture.
/// The PRESENT half of the pair; every other chart fixture pins the absent
/// half, which means `Off` — and `Off` is also the default, so an absent field
/// lowers to the pre-881 picture byte-for-byte. `Ends` is the only other value
/// there is: the vocabulary carries no all-points case, by design.
[<NodeFixture "Visualisation/Chart (Phase 881 — dataLabels: values written onto the picture)">]
let chartDataLabels: Node<obj> =
    node
        "chart-data-labels"
        (NodeKind.Chart(
            { Defaults.chart with
                Source =
                    Binding.Static(
                        Some(
                            Seq.ofList
                                [ (Map.ofList [ "quarter", box "Q1"; "revenue", box 120 ]: Row)
                                  Map.ofList [ "quarter", box "Q2"; "revenue", box 150 ] ]
                        )
                    )
                Kind = ChartKind.Bar
                XField = "quarter"
                YFields = [ "revenue" ]
                Title = Some(TextSource.Literal "Revenue by quarter")
                DataLabels = Some ChartDataLabels.Ends }
        ))
        None

/// Phase 882 — `xScale`: what the x column MEANS. The PRESENT half of the pair
/// (`Temporal`); every other chart fixture pins the absent half, which means
/// `Category` — also the default, so an absent field lowers to the pre-882
/// picture byte-for-byte. The x cells are canonical ISO-8601 dates, which is
/// what makes the declaration groundable: a `Temporal` axis over a non-date
/// column is a FUARAN097 refusal, not a silent coercion.
[<NodeFixture "Visualisation/Chart (Phase 882 — xScale: a temporal x-axis over ISO-8601 date cells)">]
let chartTemporalX: Node<obj> =
    node
        "chart-temporal-x"
        (NodeKind.Chart(
            { Defaults.chart with
                Source =
                    Binding.Static(
                        Some(
                            Seq.ofList
                                [ (Map.ofList [ "day", box "2026-01-05"; "sessions", box 1200 ]: Row)
                                  Map.ofList [ "day", box "2026-01-12"; "sessions", box 1450 ]
                                  Map.ofList [ "day", box "2026-01-19"; "sessions", box 1310 ]
                                  Map.ofList [ "day", box "2026-01-26"; "sessions", box 1580 ] ]
                        )
                    )
                XField = "day"
                YFields = [ "sessions" ]
                Title = Some(TextSource.Literal "Sessions by week")
                XScale = Some ChartXScale.Temporal }
        ))
        None

/// Phase 1490 (§4l) — the ANNOTATIONS slot: a chart carrying two reference
/// lines, one labelled and one bare.
///
/// Two, not one, because the corpus has to carry the list's own shape as well
/// as its member's: the mark id `annotation|reference|<n>` counts document order
/// within the case, and a one-element list can never show that it does. The
/// labelled one carries a `Literal`, which is the arm the goldens fit-gate; the
/// `Bound` and `I18n` arms are pinned on the lowering side (a
/// `-bound-label` golden), where what they prove — carried unresolved, and
/// admitted on PRESENCE because their glyphs are unknowable — is a lowering fact
/// rather than a codec one.
///
/// Every other chart fixture pins the ABSENT half, which omits the key entirely,
/// so every pre-1490 fixture is byte-unchanged.
[<NodeFixture "Visualisation/Chart (Phase 1490 — annotations: two data-addressed reference lines, one labelled)">]
let chartAnnotations: Node<obj> =
    node
        "chart-annotations"
        (NodeKind.Chart(
            { Defaults.chart with
                Source =
                    Binding.Static(
                        Some(
                            Seq.ofList
                                [ (Map.ofList [ "quarter", box "Q1"; "revenue", box 120 ]: Row)
                                  Map.ofList [ "quarter", box "Q2"; "revenue", box 150 ]
                                  Map.ofList [ "quarter", box "Q3"; "revenue", box 90 ]
                                  Map.ofList [ "quarter", box "Q4"; "revenue", box 175 ] ]
                        )
                    )
                Kind = ChartKind.Bar
                XField = "quarter"
                YFields = [ "revenue" ]
                Title = Some(TextSource.Literal "Revenue by quarter")
                Annotations =
                    Some
                        [ ChartAnnotation.ReferenceLine(140.0, Some(TextSource.Literal "Target"))
                          ChartAnnotation.ReferenceLine(0.0, None) ] }
        ))
        None

/// Phase 1491 (§4l) — the EVENT MARKER, in both x-address forms.
///
/// A SECOND fixture rather than two more members on `chartAnnotations` above,
/// because that one's bytes are what pins 1490's "absent omits" claim from the
/// other side: a corpus reader comparing the two commits sees one file added and
/// none rewritten, which is the property, stated in the only place a byte
/// comparison can read it.
///
/// The `Category` arm rides a BAND chart and the `Date` arm a TEMPORAL one,
/// because a chart cannot carry both: §4l rule 1 makes the pairing a mismatch
/// the validator refuses, so a single fixture holding both would be a document
/// the language does not admit. Two charts under one `Box` is the shape that
/// carries both codec arms without asserting an invalid tree.
[<NodeFixture "Visualisation/Chart (Phase 1491 — annotations: event markers in both x-address forms, category and date)">]
let chartAnnotationEvents: Node<obj> =
    node
        "chart-annotation-events"
        (NodeKind.Box
            { Defaults.box with
                Layout = BoxLayout.Auto
                Role = BoxRole.Section
                Children =
                    [ node
                          "events-band"
                          (NodeKind.Chart(
                              { Defaults.chart with
                                  Source =
                                      Binding.Static(
                                          Some(
                                              Seq.ofList
                                                  [ (Map.ofList [ "quarter", box "Q1"; "revenue", box 120 ]: Row)
                                                    Map.ofList [ "quarter", box "Q2"; "revenue", box 150 ]
                                                    Map.ofList [ "quarter", box "Q3"; "revenue", box 90 ]
                                                    Map.ofList [ "quarter", box "Q4"; "revenue", box 175 ] ]
                                          )
                                      )
                                  Kind = ChartKind.Bar
                                  XField = "quarter"
                                  YFields = [ "revenue" ]
                                  Title = Some(TextSource.Literal "Revenue by quarter")
                                  Annotations =
                                      Some
                                          [ ChartAnnotation.EventMarker(
                                                ChartAnnotationX.Category "Q3",
                                                Some(TextSource.Literal "Repricing")
                                            ) ] }
                          ))
                          None
                      node
                          "events-temporal"
                          (NodeKind.Chart(
                              { Defaults.chart with
                                  Source =
                                      Binding.Static(
                                          Some(
                                              Seq.ofList
                                                  [ (Map.ofList [ "day", box "2026-01-05"; "sessions", box 40 ]: Row)
                                                    Map.ofList [ "day", box "2026-02-05"; "sessions", box 65 ]
                                                    Map.ofList [ "day", box "2026-03-05"; "sessions", box 55 ] ]
                                          )
                                      )
                                  Kind = ChartKind.Line
                                  XField = "day"
                                  YFields = [ "sessions" ]
                                  XScale = Some ChartXScale.Temporal
                                  Title = Some(TextSource.Literal "Sessions by day")
                                  // The bare arm too: an event marker with no label
                                  // still draws its line, so the codec has to carry
                                  // the absence as an absence.
                                  Annotations =
                                      Some
                                          [ ChartAnnotation.EventMarker(
                                                ChartAnnotationX.Date "2026-02-14",
                                                Some(TextSource.Literal "Launch")
                                            )
                                            ChartAnnotation.EventMarker(ChartAnnotationX.Date "2026-03-01", None) ] }
                          ))
                          None ] })
        None

/// Phase 1492 (§4l) — the RANGE BAND, in all three of its addressing forms.
///
/// A THIRD fixture rather than more members on either above, on 1491's own
/// argument: a corpus reader comparing the three commits sees one file added
/// each time and none rewritten, which is the "absent omits" property stated
/// where a byte comparison can read it.
///
/// Three charts, because the three forms cannot share one. A VALUE pair and a
/// CATEGORY pair could in principle sit on one band-axis chart, but the third
/// needs a temporal axis and §4l rule 1 makes the pairing a mismatch — so
/// splitting by axis and keeping the value arm with the band one is the shape
/// that carries every codec arm without asserting a tree the language refuses.
///
/// The bare arm rides the value band: a band with no label still draws, so the
/// codec has to carry the absence as an absence.
[<NodeFixture "Visualisation/Chart (Phase 1492 — annotations: range bands in all three addressing forms, value / category / date)">]
let chartAnnotationBands: Node<obj> =
    node
        "chart-annotation-bands"
        (NodeKind.Box
            { Defaults.box with
                Layout = BoxLayout.Auto
                Role = BoxRole.Section
                Children =
                    [ node
                          "bands-value"
                          (NodeKind.Chart(
                              { Defaults.chart with
                                  Source =
                                      Binding.Static(
                                          Some(
                                              Seq.ofList
                                                  [ (Map.ofList [ "week", box "W1"; "latencyMs", box 180 ]: Row)
                                                    Map.ofList [ "week", box "W2"; "latencyMs", box 240 ]
                                                    Map.ofList [ "week", box "W3"; "latencyMs", box 210 ] ]
                                          )
                                      )
                                  Kind = ChartKind.Line
                                  XField = "week"
                                  YFields = [ "latencyMs" ]
                                  Title = Some(TextSource.Literal "p95 latency")
                                  Annotations =
                                      Some
                                          [ ChartAnnotation.RangeBand(
                                                ChartAnnotationRange.ValueRange(200.0, 260.0),
                                                Some(TextSource.Literal "Tolerance")
                                            )
                                            ChartAnnotation.RangeBand(ChartAnnotationRange.ValueRange(0.0, 100.0), None) ] }
                          ))
                          None
                      node
                          "bands-category"
                          (NodeKind.Chart(
                              { Defaults.chart with
                                  Source =
                                      Binding.Static(
                                          Some(
                                              Seq.ofList
                                                  [ (Map.ofList [ "quarter", box "Q1"; "revenue", box 120 ]: Row)
                                                    Map.ofList [ "quarter", box "Q2"; "revenue", box 150 ]
                                                    Map.ofList [ "quarter", box "Q3"; "revenue", box 90 ]
                                                    Map.ofList [ "quarter", box "Q4"; "revenue", box 175 ] ]
                                          )
                                      )
                                  Kind = ChartKind.Bar
                                  XField = "quarter"
                                  YFields = [ "revenue" ]
                                  Title = Some(TextSource.Literal "Revenue by quarter")
                                  Annotations =
                                      Some
                                          [ ChartAnnotation.RangeBand(
                                                ChartAnnotationRange.XRange(
                                                    ChartAnnotationX.Category "Q2",
                                                    ChartAnnotationX.Category "Q3"
                                                ),
                                                Some(TextSource.Literal "Freeze")
                                            ) ] }
                          ))
                          None
                      node
                          "bands-temporal"
                          (NodeKind.Chart(
                              { Defaults.chart with
                                  Source =
                                      Binding.Static(
                                          Some(
                                              Seq.ofList
                                                  [ (Map.ofList [ "day", box "2026-01-05"; "sessions", box 40 ]: Row)
                                                    Map.ofList [ "day", box "2026-02-05"; "sessions", box 65 ]
                                                    Map.ofList [ "day", box "2026-03-05"; "sessions", box 55 ] ]
                                          )
                                      )
                                  Kind = ChartKind.Line
                                  XField = "day"
                                  YFields = [ "sessions" ]
                                  XScale = Some ChartXScale.Temporal
                                  Title = Some(TextSource.Literal "Sessions by day")
                                  Annotations =
                                      Some
                                          [ ChartAnnotation.RangeBand(
                                                ChartAnnotationRange.XRange(
                                                    ChartAnnotationX.Date "2026-01-20",
                                                    ChartAnnotationX.Date "2026-02-20"
                                                ),
                                                Some(TextSource.Literal "Incident")
                                            ) ] }
                          ))
                          None ] })
        None

// ─── fuaran#665 — the Phase 663 editable-grid anchor (grid + chart on ONE state key) ──
//
// The corpus carried NO `editable: true` fixture at all, so the cross-host
// parity harness had nothing to certify the editable-grid write-back floor
// against. This pair is the canonical Phase 663 shape: `editable: true` over a
// DIRECT `Binding.State` rows source (the one write-back-capable shape), typed
// rows riding the wire in `defaultValue`, field-named Text/Numeric columns
// (closure-free — the declarative floor), and a Chart sourced on the SAME state
// key, so an edit committed by the grid re-renders the chart.

let private planRows: Row list =
    [ Map.ofList [ "month", box "Jan"; "revenue", box 980 ]
      Map.ofList [ "month", box "Feb"; "revenue", box 1105 ] ]

[<NodeFixture "Visualisation/Grid (Phase 663/665 — editable State-sourced grid, typed rows on the wire)">]
let gridEditableState: Node<obj> =
    let col (label: string) (field: string) (kind: CellKindErased<obj>) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field
            Kind = kind }

    node
        "grid-editable-state"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = Binding.State("planRows", Some(Seq.ofList planRows))
                RowKeyField = Some "month"
                Columns =
                    [ col "Month" "month" CellKindErased.Text
                      col "Revenue" "revenue" CellKindErased.Numeric ]
                Editable = true }
        ))
        None

[<NodeFixture "Visualisation/Chart (Phase 663/665 — chart on the editable grid's state key)">]
let chartStateRows: Node<obj> =
    node
        "chart-state-rows"
        (NodeKind.Chart(
            { Defaults.chart with
                Source = Binding.State("planRows", Some(Seq.ofList planRows))
                Kind = ChartKind.Bar
                XField = "month"
                YFields = [ "revenue" ] }
        ))
        None

// Phase 282 — the Compute layer. A DataGrid whose Source is a `Binding.Transform`: a declarative
// `Fuaran.Compute.DataFrame` pipeline (filter → groupBy → sort, with a null cell + a typed source)
// over an embedded columnar `DataSource`. Exercises the round-trip of the compute sub-tree through
// the shared `Canon` `$type` discipline (the codecs bridge to `Fuaran.Core.ColumnCodec` /
// `DataFrameCodec`).
[<NodeFixture "Visualisation/Grid (Phase 282 — Binding.Transform compute source)">]
let gridTransform: Node<obj> =
    let source =
        Fuaran.Core.Embedded
            { Schema =
                [ Fuaran.Core.Field.create "dept" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "amount" Fuaran.Core.IntType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs
                      "dept"
                      (Fuaran.Core.Vector.ofList [ "eng"; "eng"; "sales" ])
                      Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofInts
                      "amount"
                      (Fuaran.Core.Vector.ofList [ 100; 120; 0 ])
                      (Fuaran.Core.Validity.ofList [ true; true; false ]) ] }

    let pipeline: Fuaran.Compute.Transform list =
        [ Fuaran.Compute.Filter(
              Fuaran.Compute.Binary(
                  Fuaran.Compute.Gt,
                  Fuaran.Compute.Col "amount",
                  Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Int 0)
              )
          )
          Fuaran.Compute.GroupBy(
              [ "dept" ],
              [ ({ Name = "total"
                   Fn = Fuaran.Core.Sum
                   Of = "amount"
                   Weight = None }
                : Fuaran.Compute.Agg) ]
          )
          Fuaran.Compute.Sort [ Fuaran.Compute.Slot.Lit "total", Fuaran.Compute.Desc ] ]

    node
        "grid-transform"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = Binding.Transform(TransformSource.Data(source), pipeline, None)
                RowKey = Some(fun _ -> "<closure>") }
        ))
        None

/// Phase 424 — a parameterised `Binding.Transform`: the pipeline's `filter` step compares a `col`
/// against a `param` sourced from a `Binding.Filter` chip, so the grid is scoped by a live filter
/// with zero host code. Proves the `params` wire (omitted-when-empty elsewhere).
[<NodeFixture "Visualisation/Grid (Phase 424 — parameterised Binding.Transform, filter param from a chip)">]
let gridTransformParam: Node<obj> =
    let source =
        Fuaran.Core.Embedded
            { Schema =
                [ Fuaran.Core.Field.create "dept" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "amount" Fuaran.Core.IntType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs "dept" (Fuaran.Core.Vector.ofList [ "eng"; "sales" ]) Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofInts "amount" (Fuaran.Core.Vector.ofList [ 100; 90 ]) Fuaran.Core.AllValid ] }

    let pipeline: Fuaran.Compute.Transform list =
        [ Fuaran.Compute.Filter(
              Fuaran.Compute.Binary(Fuaran.Compute.Eq, Fuaran.Compute.Col "dept", Fuaran.Compute.ColExpr.Param "dept")
          ) ]

    node
        "grid-transform-param"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source =
                    Binding.Transform(
                        TransformSource.Data(source),
                        pipeline,
                        Some
                            [ { From = Binding.Filter("dept", None)
                                Name = "dept"
                                Field = None } ]
                    )
                RowKey = Some(fun _ -> "<closure>") }
        ))
        None

/// Phase 3255 (D93) — a date control, a chart's window and a grid on ONE key. The control
/// and the chart keep one pair there, and the grid's two parameters each take one end of
/// it by their `field`, a step an end, so a range with one end filters by that end.
[<NodeFixture "Visualisation/Grid (Phase 3255 — a DateTimeRange control, a chart window and a filtered grid over one key, params with `field`)">]
let dateRangeChartGridOneKey: Node<obj> =
    let load =
        Fuaran.Core.Embedded
            { Schema =
                [ Fuaran.Core.Field.create "day" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "visits" Fuaran.Core.IntType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs
                      "day"
                      (Fuaran.Core.Vector.ofList [ "2026-03-01"; "2026-03-02"; "2026-03-05"; "2026-03-09" ])
                      Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofInts "visits" (Fuaran.Core.Vector.ofList [ 40; 55; 31; 62 ]) Fuaran.Core.AllValid ] }

    let within (op: Fuaran.Compute.BinOp) (param: string) =
        Fuaran.Compute.Filter(Fuaran.Compute.Binary(op, Fuaran.Compute.Col "day", Fuaran.Compute.ColExpr.Param param))

    let endOf (name: string) (field: string) : TransformParam =
        { From = Binding.State("days", None)
          Name = name
          Field = Some field }

    let days: FormField<obj> =
        { Defaults.formField with
            Id = "days"
            Label = TextSource.Literal "Days"
            Kind =
                FormFieldKind.DateTimeRange(
                    Some(FieldValue.ofDateRange (Binding.State("days", None))),
                    None,
                    DateTimeVariant.Date,
                    None,
                    None,
                    None
                ) }

    node
        "date-range-chart-grid-one-key"
        (NodeKind.Box(
            { Defaults.box with
                Children =
                    [ node
                          "pick"
                          (NodeKind.Form(
                              { Defaults.form with
                                  Fields = [ days ]
                                  OnSubmit = placeholderChain
                                  SubmitLabel = TextSource.Literal "Apply" }
                          ))
                          None
                      node
                          "visits-chart"
                          (NodeKind.Chart(
                              { Defaults.chart with
                                  Kind = ChartKind.Line
                                  XField = "day"
                                  YFields = [ "visits" ]
                                  XScale = Some ChartXScale.Temporal
                                  ViewportStateKey = Some "days"
                                  Source = Binding.Transform(TransformSource.Data load, [], None) }
                          ))
                          None
                      node
                          "visits-grid"
                          (NodeKind.DataGrid(
                              { Defaults.dataGrid with
                                  Source =
                                      Binding.Transform(
                                          TransformSource.Data load,
                                          [ within Fuaran.Compute.Ge "since"; within Fuaran.Compute.Le "until" ],
                                          Some [ endOf "since" "from"; endOf "until" "to" ]
                                      )
                                  RowKey = Some(fun _ -> "<closure>") }
                          ))
                          None ] }
        ))
        None

/// Phase 1674 — the UNDECLARED param, the one shape no fixture could express.
///
/// `grid-transform-param` above declares `dept` in `params` and reads it in a
/// `filter` step: the ordinary, well-formed case, and every transform fixture in
/// the corpus is well-formed the same way. This one is deliberately not. The
/// pipeline's `filter` step names `ghost`, and `params` declares nothing at all
/// — so the name appears in NO entry rather than in an entry that has not
/// resolved.
///
/// That distinction is the whole fixture, and it is the one the hosts had
/// silently split on. The prune rule ("an unset filter is no constraint") keys
/// off the DECLARED-BUT-UNRESOLVED set, so a name that was never declared is not
/// in it: the step survives the prune and reaches Core's strict `UnboundParam`,
/// loudly. `fuaran-py` keyed it off the complement of the RESOLVED env instead,
/// which pruned the step and silently returned every row — the opposite verdict
/// from the same document. Phase 1654 normalised py to this reading with a
/// both-direction go-red probe; what it could not do was leave behind a document
/// that asks the question, because the corpus was another phase's write lane.
///
/// It is a ROUND-TRIP fixture rather than a reject one on purpose: nothing about
/// the bytes is wrong. The document decodes, re-encodes and is perfectly legal
/// wire — the divergence is in what a host DOES with it, which is why no decode
/// fixture could ever have caught it and why WIRE_FORMAT.md §3.3 now states
/// the reading normatively beside it.
[<NodeFixture "Visualisation/Grid (Phase 1674 — a filter step naming a param NO params entry declares)">]
let transformUndeclaredParam: Node<obj> =
    let source =
        Fuaran.Core.Embedded
            { Schema =
                [ Fuaran.Core.Field.create "dept" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "amount" Fuaran.Core.IntType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs "dept" (Fuaran.Core.Vector.ofList [ "eng"; "sales" ]) Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofInts "amount" (Fuaran.Core.Vector.ofList [ 100; 90 ]) Fuaran.Core.AllValid ] }

    let pipeline: Fuaran.Compute.Transform list =
        [ Fuaran.Compute.Filter(
              Fuaran.Compute.Binary(Fuaran.Compute.Eq, Fuaran.Compute.Col "dept", Fuaran.Compute.ColExpr.Param "ghost")
          ) ]

    node
        "grid-transform-undeclared-param"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = Binding.Transform(TransformSource.Data(source), pipeline, None)
                RowKey = Some(fun _ -> "<closure>") }
        ))
        None

/// Phase 2206 — a DataGrid over an embedded `Binding.Transform` source of timestamp columns, one per
/// `(name, unit, cells)` entry, with an empty pipeline: the shape every timestamp-unit vector below
/// shares. A `None` cell is absent. `Column.ofCells` reads the canonical instant text exactly as the
/// decoder does, so a cell the column's unit cannot hold fails the fixture at construction.
let private timestampGrid
    (id: string)
    (columns: (string * Fuaran.Core.TimeUnit * string option list) list)
    : Node<obj> =
    let column (name, unit, cells) =
        let cells =
            cells
            |> List.map (function
                | Some s -> Fuaran.Core.Timestamp s
                | None -> Fuaran.Core.Cell.Null)

        match Fuaran.Core.Column.ofCells name (Fuaran.Core.TimestampType unit) cells with
        | Ok c -> c
        | Error e -> failwithf "%s: column %s: %A" id name e

    let source =
        Fuaran.Core.Embedded
            { Schema =
                columns
                |> List.map (fun (name, unit, _) -> Fuaran.Core.Field.create name (Fuaran.Core.TimestampType unit))
              Columns = columns |> List.map column }

    node
        id
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = Binding.Transform(TransformSource.Data(source), [], None)
                RowKey = Some(fun _ -> "<closure>") }
        ))
        None

[<NodeFixture "Visualisation/Grid (Phase 2206 — a `timestamp` column: the 0000 and 9999 boundary instants at the unit's finest fraction, a whole-second instant whose all-zero fraction is written as no fraction, a fraction with interior zeros in its minimal text, and an absent cell; one instant has one canonical text, WIRE_FORMAT §3.6.25)">]
let gridTransformTimestampUnitS: Node<obj> =
    timestampGrid
        "grid-transform-timestamp-unit-s"
        [ "t",
          Fuaran.Core.TimeUnit.Seconds,
          [ Some "0000-01-01T00:00:00Z"
            Some "9999-12-31T23:59:59Z"
            Some "2025-07-08T18:40:00Z"
            Some "1969-12-31T23:59:59Z"
            None ] ]

[<NodeFixture "Visualisation/Grid (Phase 2206 — a `timestamp_ms` column: the 0000 and 9999 boundary instants at the unit's finest fraction, a whole-second instant whose all-zero fraction is written as no fraction, a fraction with interior zeros in its minimal text, and an absent cell; one instant has one canonical text, WIRE_FORMAT §3.6.25)">]
let gridTransformTimestampUnitMs: Node<obj> =
    timestampGrid
        "grid-transform-timestamp-unit-ms"
        [ "t",
          Fuaran.Core.TimeUnit.Milliseconds,
          [ Some "0000-01-01T00:00:00.001Z"
            Some "9999-12-31T23:59:59.999Z"
            Some "2025-07-08T18:40:00Z"
            Some "2025-07-08T18:40:00.05Z"
            None ] ]

[<NodeFixture "Visualisation/Grid (Phase 2206 — a `timestamp_us` column: the 0000 and 9999 boundary instants at the unit's finest fraction, a whole-second instant whose all-zero fraction is written as no fraction, a fraction with interior zeros in its minimal text, and an absent cell; one instant has one canonical text, WIRE_FORMAT §3.6.25)">]
let gridTransformTimestampUnitUs: Node<obj> =
    timestampGrid
        "grid-transform-timestamp-unit-us"
        [ "t",
          Fuaran.Core.TimeUnit.Microseconds,
          [ Some "0000-01-01T00:00:00.000001Z"
            Some "9999-12-31T23:59:59.999999Z"
            Some "2025-07-08T18:40:00Z"
            Some "2025-07-08T18:40:00.0005Z"
            None ] ]

[<NodeFixture "Visualisation/Grid (Phase 2206 — a `timestamp_ns` column: the 0000 and 9999 boundary instants at the unit's finest fraction, a whole-second instant whose all-zero fraction is written as no fraction, a fraction with interior zeros in its minimal text, and an absent cell; one instant has one canonical text, WIRE_FORMAT §3.6.25)">]
let gridTransformTimestampUnitNs: Node<obj> =
    timestampGrid
        "grid-transform-timestamp-unit-ns"
        [ "t",
          Fuaran.Core.TimeUnit.Nanoseconds,
          [ Some "0000-01-01T00:00:00.000000001Z"
            Some "9999-12-31T23:59:59.999999999Z"
            Some "2025-07-08T18:40:00Z"
            Some "2025-07-08T18:40:00.0000005Z"
            None ] ]

[<NodeFixture "Visualisation/Grid (Phase 2206 — a coarser unit widens into a finer one: whole-second and millisecond instants in a `timestamp_us` column, and instants of every coarser precision in a `timestamp_ns` column, each read and re-encoded as the same minimal text, WIRE_FORMAT §3.6.25)">]
let gridTransformTimestampWidening: Node<obj> =
    timestampGrid
        "grid-transform-timestamp-widening"
        [ "ms",
          Fuaran.Core.TimeUnit.Milliseconds,
          [ Some "2025-07-08T18:40:00Z"
            Some "2025-07-08T18:40:00.5Z"
            Some "2025-07-08T18:40:00.12Z"
            Some "2025-07-08T18:40:00.123Z"
            Some "2025-07-08T18:40:00Z"
            Some "2025-07-08T18:40:00.5Z"
            Some "2025-07-08T18:40:00.123Z" ]
          "us",
          Fuaran.Core.TimeUnit.Microseconds,
          [ Some "2025-07-08T18:40:00Z"
            Some "2025-07-08T18:40:00.5Z"
            Some "2025-07-08T18:40:00.123Z"
            Some "2025-07-08T18:40:00.1234Z"
            Some "2025-07-08T18:40:00.12345Z"
            Some "2025-07-08T18:40:00.123456Z"
            Some "2025-07-08T18:40:00.1Z" ]
          "ns",
          Fuaran.Core.TimeUnit.Nanoseconds,
          [ Some "2025-07-08T18:40:00Z"
            Some "2025-07-08T18:40:00.5Z"
            Some "2025-07-08T18:40:00.123Z"
            Some "2025-07-08T18:40:00.1234Z"
            Some "2025-07-08T18:40:00.123456Z"
            Some "2025-07-08T18:40:00.1234567Z"
            Some "2025-07-08T18:40:00.123456789Z" ] ]

/// Phase 2484 — an `int` column value is a signed 32-bit integer (WIRE_FORMAT §3.6.28): the two
/// boundary values round-trip, beside zero, a small negative and an absent cell. The values outside
/// the range are reject vectors (`reject-transform-int-*`); these are the ones inside it.
[<NodeFixture "Visualisation/Grid (Phase 2484 — an `int` column holds signed 32-bit integers: the boundary values 2147483647 and -2147483648 round-trip beside zero, a small negative and an absent cell, WIRE_FORMAT §3.6.28)">]
let gridTransformIntBounds: Node<obj> =
    let column =
        match
            Fuaran.Core.Column.ofCells
                "n"
                Fuaran.Core.IntType
                [ Fuaran.Core.Int 2147483647
                  Fuaran.Core.Int(-2147483648)
                  Fuaran.Core.Int 0
                  Fuaran.Core.Int(-1)
                  Fuaran.Core.Cell.Null ]
        with
        | Ok c -> c
        | Error e -> failwithf "grid-transform-int-bounds: column n: %A" e

    let source =
        Fuaran.Core.Embedded
            { Schema = [ Fuaran.Core.Field.create "n" Fuaran.Core.IntType ]
              Columns = [ column ] }

    node
        "grid-transform-int-bounds"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = Binding.Transform(TransformSource.Data(source), [], None)
                RowKey = Some(fun _ -> "<closure>") }
        ))
        None

/// Phase 610 — the multi-select chip idiom end to end: a `<select multiple>` whose `values` binding
/// IS `$filters.depts` (handler omitted, so its write-back stores the selection there) beside a
/// `DataGrid` whose `Transform` scopes rows with an `in`/`param` membership test over that same
/// name. The list param resolves by SUBSTITUTION (`InParam` -> `InList`), and an empty selection is
/// unbound, so deselecting everything shows the unfiltered table. Proves the list-valued `param`
/// wire (`{"$type":"in","expr":…,"param":…}`) at node level, where the literal `items` form and the
/// scalar `param` form were both already pinned.
[<NodeFixture "Layout/Box (Phase 610 — multi-select chip + DataGrid scoped by a list-valued in/param)">]
let multiselectChipListParam: Node<obj> =
    let source =
        Fuaran.Core.Embedded
            { Schema =
                [ Fuaran.Core.Field.create "dept" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "amount" Fuaran.Core.IntType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs
                      "dept"
                      (Fuaran.Core.Vector.ofList [ "eng"; "sales"; "ops" ])
                      Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofInts "amount" (Fuaran.Core.Vector.ofList [ 100; 90; 70 ]) Fuaran.Core.AllValid ] }

    let fieldCol (label: string) (field: string) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field }

    node
        "multiselect-chip-list-param"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Auto
                Role = BoxRole.Section
                Heading = Some(TextSource.Literal "Spend by department")
                Children =
                    [ node
                          "dept-chip"
                          (NodeKind.Select(
                              { Defaults.select with
                                  Label = TextSource.Literal "Departments"
                                  Source =
                                      Binding.Static(
                                          Some
                                              [ { Value = "eng"
                                                  Label = TextSource.Literal "Engineering" }
                                                { Value = "sales"
                                                  Label = TextSource.Literal "Sales" }
                                                { Value = "ops"
                                                  Label = TextSource.Literal "Operations" } ]
                                      )
                                  Value = None
                                  Multiple = true
                                  Values = Some(Binding.Filter("depts", None)) }
                          ))
                          None
                      node
                          "dept-grid"
                          (NodeKind.DataGrid(
                              { Defaults.dataGrid with
                                  Source =
                                      Binding.Transform(
                                          TransformSource.Data(source),
                                          [ Fuaran.Compute.Filter(
                                                Fuaran.Compute.InParam(Fuaran.Compute.Col "dept", "depts")
                                            ) ],
                                          Some
                                              [ { From = Binding.Filter("depts", None)
                                                  Name = "depts"
                                                  Field = None } ]
                                      )
                                  RowKeyField = Some "dept"
                                  Columns = [ fieldCol "Department" "dept"; fieldCol "Spend" "amount" ] }
                          ))
                          None ] }
        ))
        None

/// Phase 425 — a fully field-named `DataGrid`: columns carry `Field` (no closure), the spec carries
/// `RowKeyField`, and the source is a `Transform`. A decoded grid renders data + stable identity with
/// zero host code. Proves the `field` / `rowKeyField` wire (omitted-when-None elsewhere).
[<NodeFixture "Visualisation/Grid (Phase 425 — field-named columns + RowKeyField, closure-free)">]
let gridFieldNamed: Node<obj> =
    let source =
        Fuaran.Core.Embedded
            { Schema =
                [ Fuaran.Core.Field.create "dept" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "amount" Fuaran.Core.IntType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs "dept" (Fuaran.Core.Vector.ofList [ "eng" ]) Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofInts "amount" (Fuaran.Core.Vector.ofList [ 100 ]) Fuaran.Core.AllValid ] }

    let fieldCol (label: string) (field: string) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field }

    node
        "grid-field-named"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = Binding.Transform(TransformSource.Data(source), [], None)
                RowKeyField = Some "dept"
                Columns = [ fieldCol "Dept" "dept"; fieldCol "Amount" "amount" ] }
        ))
        None

// The MASTER-DETAIL-PRESELECTED composition: a grid beside a detail card whose
// slots bind `State` with a `defaultValue` — the selected-row id lives in state,
// pre-selected on load. The 2026-07-19 eval campaign's second judge-layer
// cluster (task 040 criterion c3): models INVENT grid selection properties
// (`defaultSelection`, `initialSelection`, `selectedRowKey` — none exist) or
// omit selection entirely; the passing emissions all used exactly this State
// idiom. Row-click wiring is host-side (`OnRowClick` is a closure); the
// declaratively-emittable half — the default + the detail binding — is what
// this fixture teaches.
[<NodeFixture "Layout/Box (master-detail — grid + detail card State-bound with a pre-selected defaultValue)">]
let masterDetailPreselected: Node<obj> =
    let source =
        Fuaran.Core.Embedded
            { Schema =
                [ Fuaran.Core.Field.create "id" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "priority" Fuaran.Core.StringType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs
                      "id"
                      (Fuaran.Core.Vector.ofList [ "TCK-2041"; "TCK-2042" ])
                      Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofStrs
                      "priority"
                      (Fuaran.Core.Vector.ofList [ "high"; "low" ])
                      Fuaran.Core.AllValid ] }

    let fieldCol (label: string) (field: string) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field }

    node
        "master-detail-preselected"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Auto
                Role = BoxRole.Section
                Children =
                    [ node
                          "ticket-grid"
                          (NodeKind.DataGrid(
                              { Defaults.dataGrid with
                                  Source = Binding.Transform(TransformSource.Data(source), [], None)
                                  RowKeyField = Some "id"
                                  Columns = [ fieldCol "Ticket" "id"; fieldCol "Priority" "priority" ] }
                          ))
                          None
                      node
                          "ticket-detail"
                          (NodeKind.Box(
                              { Defaults.box with
                                  Role = BoxRole.Section
                                  Heading = Some(TextSource.Literal "Ticket detail")
                                  Children =
                                      [ { node
                                              "detail-ticket"
                                              (NodeKind.Fact(
                                                  { Defaults.fact with
                                                      Label = TextSource.Literal "Selected ticket"
                                                      // 0.2.9 (Phase 629): the defaulted-Selection form —
                                                      // the composition models emit naturally, now
                                                      // expressible (was the State workaround pre-629).
                                                      // 0.2.10 (Phase 632): + `field` — the projected
                                                      // row-key stays scalar after a real click (the
                                                      // identity form yielded the whole row).
                                                      Value =
                                                          TextSource.Bound(
                                                              Binding.Selection(
                                                                  "ticket-grid",
                                                                  Binding.projectSelectionField<string> "id",
                                                                  Some "TCK-2041",
                                                                  Some "id"
                                                              )
                                                          ) }
                                              ))
                                              None with
                                            Style =
                                                Some
                                                    { defaultStyle with
                                                        Emphasis = Emphasis.Loud } } ] }
                          ))
                          None
                      // 2026-07-20 demand pin: `Selection` as a `Transform.params`
                      // source (the sol 040 r42 emission's composition) — the
                      // related-items grid filters the embedded rows by the
                      // ticket-grid's selection, defaulted. Wire-confirms the
                      // param `from` slot accepts any Binding, Selection included.
                      node
                          "related-grid"
                          (NodeKind.DataGrid(
                              { Defaults.dataGrid with
                                  Source =
                                      Binding.Transform(
                                          TransformSource.Data(source),
                                          [ Fuaran.Compute.Filter(
                                                Fuaran.Compute.Binary(
                                                    Fuaran.Compute.Eq,
                                                    Fuaran.Compute.Col "id",
                                                    Fuaran.Compute.ColExpr.Param "ticketId"
                                                )
                                            ) ],
                                          Some
                                              [ { From =
                                                    // 0.2.10 (Phase 632): `field` keeps the param SCALAR
                                                    // after a real click — the identity form handed the
                                                    // whole row to `objToCell` (a loud non-scalar error).
                                                    Binding.Selection(
                                                        "ticket-grid",
                                                        Binding.projectSelectionField<JVal> "id",
                                                        Some(JStr "TCK-2041"),
                                                        Some "id"
                                                    )
                                                  Name = "ticketId"
                                                  Field = None } ]
                                      )
                                  RowKeyField = Some "id"
                                  Columns = [ fieldCol "Ticket" "id"; fieldCol "Priority" "priority" ] }
                          ))
                          None ] }
        ))
        None

// The MULTI-FIELD twin of `masterDetailPreselected`. Every existing Selection
// fixture projects the SAME field (`id`) into every slot, so "one selection can
// feed N slots, each projecting a DIFFERENT column" is nowhere demonstrated —
// and that is exactly the shape models miss. The 2026-08-01 n=3 review found
// 032/c6 + 036/c8 (×6, two tasks) emitting a correct `Selection` + `defaultValue`
// for ONE slot and then HARD-CODING every sibling in the same detail card:
//   "selected-flight Fact is bound via Selection … with defaultValue UA451, but
//    crew names and route are static hard-coded values not driven by selection."
// `Binding.Selection(nodeId, accessor, defaultValue, field)` has carried `field`
// since 0.2.10 (Phase 632), so the composition was expressible the whole time —
// the models learned `defaultValue` (Phase 629) and never learned `field`. This
// fixture teaches the projection by showing three sibling Facts off ONE grid,
// each naming a different column.
[<NodeFixture "Layout/Box (master-detail — ONE selection feeding N slots, each projecting a DIFFERENT field)">]
let masterDetailMultiField: Node<obj> =
    let source =
        Fuaran.Core.Embedded
            { Schema =
                [ Fuaran.Core.Field.create "id" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "priority" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "assignee" Fuaran.Core.StringType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs
                      "id"
                      (Fuaran.Core.Vector.ofList [ "TCK-2041"; "TCK-2042" ])
                      Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofStrs
                      "priority"
                      (Fuaran.Core.Vector.ofList [ "high"; "low" ])
                      Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofStrs
                      "assignee"
                      (Fuaran.Core.Vector.ofList [ "R. Okafor"; "M. Lindqvist" ])
                      Fuaran.Core.AllValid ] }

    let fieldCol (label: string) (field: string) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field }

    // One slot of the detail card: a Fact projecting ONE named column off the
    // shared selection. The only thing that varies across the three is `field`.
    let projectedFact (nodeId: string) (label: string) (field: string) : Node<obj> =
        node
            nodeId
            (NodeKind.Fact(
                { Defaults.fact with
                    Label = TextSource.Literal label
                    Value =
                        TextSource.Bound(
                            Binding.Selection(
                                "ticket-grid",
                                Binding.projectSelectionField<string> field,
                                Some "TCK-2041",
                                Some field
                            )
                        ) }
            ))
            None

    node
        "master-detail-multi-field"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Auto
                Role = BoxRole.Section
                Children =
                    [ node
                          "ticket-grid"
                          (NodeKind.DataGrid(
                              { Defaults.dataGrid with
                                  Source = Binding.Transform(TransformSource.Data(source), [], None)
                                  RowKeyField = Some "id"
                                  Columns =
                                      [ fieldCol "Ticket" "id"
                                        fieldCol "Priority" "priority"
                                        fieldCol "Assignee" "assignee" ] }
                          ))
                          None
                      node
                          "ticket-detail"
                          (NodeKind.Box(
                              { Defaults.box with
                                  Role = BoxRole.Section
                                  Heading = Some(TextSource.Literal "Ticket detail")
                                  Children =
                                      [ projectedFact "detail-ticket" "Selected ticket" "id"
                                        projectedFact "detail-priority" "Priority" "priority"
                                        projectedFact "detail-assignee" "Assignee" "assignee"
                                        // A PROSE slot on the same selection. The 2026-08-02
                                        // flip-4 shakedown found models wiring the Facts
                                        // correctly and leaving the narration literal, so the
                                        // panel's numbers follow the click and its sentence
                                        // does not (036/c8, 5/6). `Callout.Body` is a
                                        // TextSource like any other — this is the SIMPLE
                                        // bound-body form; the only other bound body in the
                                        // corpus is the heavy Transform composition in
                                        // `scalar-transform-composition`, which is not a
                                        // shape a model reaches for to write one sentence.
                                        node
                                            "detail-note"
                                            (NodeKind.Callout(
                                                { Defaults.callout with
                                                    Heading = Some(TextSource.Literal "Assigned to")
                                                    Body =
                                                        TextSource.Bound(
                                                            Binding.Selection(
                                                                "ticket-grid",
                                                                Binding.projectSelectionField<string> "assignee",
                                                                Some "R. Okafor",
                                                                Some "assignee"
                                                            )
                                                        ) }
                                            ))
                                            None ] }
                          ))
                          None ] }
        ))
        None

// The NON-FIRST-ROW twin of `masterDetailPreselected`, and a deliberate
// near-clone of it: same composition, one different default. Every existing
// Selection fixture defaults to the FIRST row, which makes prune-vs-seed
// UNOBSERVABLE — a host that *prunes* an unbound-param filter (the "unset
// choice filter ⇒ no constraint" rule, WIRE_FORMAT §"Binding.Transform params")
// instead of *seeding* the param from `defaultValue` still shows row 1's data,
// because row 1 is what an unfiltered pipeline surfaces first. Defaulting to
// `TCK-2042` — index 1 of 3, neither first nor last, so a wrong-FIRST and a
// wrong-LAST are both caught — makes the two behaviours diverge visibly.
//
// The third column is per-row-DISTINCT (`note`) so the scalar leg diverges by
// VALUE, not merely by row count: a pruning host renders "Payment gateway
// timeout" where a seeding host renders "Search index stale". A count-only
// divergence can be mistaken for a fixture-shape difference; a wrong string
// cannot.
//
// Four nodes, three of them observing the SAME default through different
// machinery, so a host that gets one leg right and another wrong is caught:
//   - `ticket-grid`   — the master and the Selection's `nodeId` target. The
//                       control: unaffected by the default either way.
//   - `detail-ticket` — the plain-Selection SCALAR leg, no Transform at all.
//                       A pruning host has no filter to prune here, so this
//                       isolates `defaultValue` resolution itself (NotResolved
//                       when the default is ignored).
//   - `related-grid`  — the ROW-CONTEXT leg: Selection feeding a Transform
//                       param. 1 row when seeded, all 3 when pruned.
//   - `detail-note`   — the MASKING-KILLER: the exact `filter -> project ->
//                       limit 1` shape a first-row default hides, terminating
//                       in a scalar Callout body. This is the leg that reports
//                       a wrong VALUE rather than a wrong count.
[<NodeFixture "Layout/Box (master-detail — Selection defaultValue naming a NON-FIRST row: prune-vs-seed is observable)">]
let masterDetailPreselectedSecondRow: Node<obj> =
    let source =
        Fuaran.Core.Embedded
            { Schema =
                [ Fuaran.Core.Field.create "id" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "priority" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "note" Fuaran.Core.StringType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs
                      "id"
                      (Fuaran.Core.Vector.ofList [ "TCK-2041"; "TCK-2042"; "TCK-2043" ])
                      Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofStrs
                      "priority"
                      (Fuaran.Core.Vector.ofList [ "high"; "medium"; "low" ])
                      Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofStrs
                      "note"
                      (Fuaran.Core.Vector.ofList
                          [ "Payment gateway timeout"; "Search index stale"; "Avatar upload fails" ])
                      Fuaran.Core.AllValid ] }

    let fieldCol (label: string) (field: string) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field }

    /// The one `Transform.params` entry every non-control leg shares: the
    /// ticket-grid's selection, defaulted to the SECOND row, projected through
    /// `field` so the param stays scalar after a real click (Phase 632).
    let ticketIdParam: TransformParam =
        { From =
            Binding.Selection("ticket-grid", Binding.projectSelectionField<JVal> "id", Some(JStr "TCK-2042"), Some "id")
          Name = "ticketId"
          Field = None }

    let filterById =
        Fuaran.Compute.Filter(
            Fuaran.Compute.Binary(Fuaran.Compute.Eq, Fuaran.Compute.Col "id", Fuaran.Compute.ColExpr.Param "ticketId")
        )

    node
        "master-detail-preselected-second-row"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Auto
                Role = BoxRole.Section
                Children =
                    [ node
                          "ticket-grid"
                          (NodeKind.DataGrid(
                              { Defaults.dataGrid with
                                  Source = Binding.Transform(TransformSource.Data(source), [], None)
                                  RowKeyField = Some "id"
                                  Columns =
                                      [ fieldCol "Ticket" "id"
                                        fieldCol "Priority" "priority"
                                        fieldCol "Note" "note" ] }
                          ))
                          None
                      node
                          "ticket-detail"
                          (NodeKind.Box(
                              { Defaults.box with
                                  Role = BoxRole.Section
                                  Heading = Some(TextSource.Literal "Ticket detail")
                                  Children =
                                      [ { node
                                              "detail-ticket"
                                              (NodeKind.Fact(
                                                  { Defaults.fact with
                                                      Label = TextSource.Literal "Selected ticket"
                                                      Value =
                                                          TextSource.Bound(
                                                              Binding.Selection(
                                                                  "ticket-grid",
                                                                  Binding.projectSelectionField<string> "id",
                                                                  Some "TCK-2042",
                                                                  Some "id"
                                                              )
                                                          ) }
                                              ))
                                              None with
                                            Style =
                                                Some
                                                    { defaultStyle with
                                                        Emphasis = Emphasis.Loud } } ] }
                          ))
                          None
                      node
                          "related-grid"
                          (NodeKind.DataGrid(
                              { Defaults.dataGrid with
                                  Source =
                                      Binding.Transform(
                                          TransformSource.Data(source),
                                          [ filterById ],
                                          Some [ ticketIdParam ]
                                      )
                                  RowKeyField = Some "id"
                                  Columns =
                                      [ fieldCol "Ticket" "id"
                                        fieldCol "Priority" "priority"
                                        fieldCol "Note" "note" ] }
                          ))
                          None
                      { node
                            "detail-note"
                            (NodeKind.Callout(
                                { Defaults.callout with
                                    Heading = Some(TextSource.Literal "Ticket note")
                                    Body =
                                        TextSource.Bound(
                                            Binding.Transform(
                                                TransformSource.Data(source),
                                                [ filterById
                                                  Fuaran.Compute.Project [ "note", "note" ]
                                                  Fuaran.Compute.Limit(
                                                      Fuaran.Compute.Slot.Lit 1,
                                                      Fuaran.Compute.Slot.Lit 0
                                                  ) ],
                                                Some [ ticketIdParam ]
                                            )
                                        ) }
                            ))
                            None with
                          Style =
                              Some
                                  { defaultStyle with
                                      Tone = ToneVariant.Warning } } ] }
        ))
        None

// The SCALAR-TRANSFORM composition (0.2.10, Phase 632): Transform in SCALAR
// slots — the strongest 2026-07-20 demand cluster, emitted unprompted by the
// tier-a-040 sol r42 cell and scored 1.000 by the judge while the language
// refused the slot. Two canonical scalar terminals, one fixture:
//   - a Callout body derived from the SELECTED row (`Selection`-fed param →
//     `filter` → `project` one column → `limit` 1 — the r42 shape verbatim,
//     with the Phase-632 `field` projection keeping the param scalar
//     post-click);
//   - a Badge count over the same data (`filter` → `groupBy(keys: [],
//     aggs: [one count])` — the global-aggregate terminal; empty ⇒ 0).
// Phase 765 — the host-furnished instant, in BOTH the positions the demand
// evidence asked for:
//
//   - `today-fact`   — `Now` straight into a text slot ("the current date in a
//                      header", the pilot-5 row dispositioned "the strongest
//                      new capability demand"; models hardcoded a date and were
//                      judged PARTIAL because nothing else was expressible).
//   - `overdue-grid` — `Now` as a `Transform` PARAM feeding `dateDiffDays`, so
//                      "days overdue" is derived rather than baked. This is the
//                      leg that proves the composition: the verbs already
//                      shipped (Core's `DateDiffDays` reads the leading
//                      `YYYY-MM-DD`, so the ISO-8601 instant works unchanged) —
//                      only the operand was missing.
//
// No clock appears on the wire: `{"$type":"Now"}` has no fields. The host
// resolves it once per render into `BindingSources.Now`, which is what keeps a
// replayed op-stream reproducing its ORIGINAL render instead of drifting to
// replay-time "now".
[<NodeFixture "Binding/Now (Phase 765 — the host-furnished instant: a text slot + a Transform param feeding dateDiffDays)">]
let nowEnvironmentBinding: Node<obj> =
    let source =
        Fuaran.Core.Embedded
            { Schema =
                [ Fuaran.Core.Field.create "id" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "due" Fuaran.Core.StringType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs
                      "id"
                      (Fuaran.Core.Vector.ofList [ "INV-1001"; "INV-1002" ])
                      Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofStrs
                      "due"
                      (Fuaran.Core.Vector.ofList [ "2026-07-01"; "2026-07-28" ])
                      Fuaran.Core.AllValid ] }

    let fieldCol (label: string) (field: string) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field }

    node
        "now-environment-binding"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Auto
                Role = BoxRole.Section
                Children =
                    [ node
                          "today-fact"
                          (NodeKind.Fact(
                              { Defaults.fact with
                                  Label = TextSource.Literal "Today"
                                  Value = TextSource.Bound(Binding.Now((fun (o: obj) -> unbox<string> o), None)) }
                          ))
                          None
                      node
                          "overdue-grid"
                          (NodeKind.DataGrid(
                              { Defaults.dataGrid with
                                  Source =
                                      Binding.Transform(
                                          TransformSource.Data(source),
                                          // days overdue = dateDiffDays(today, due) — the
                                          // param is the ONLY new part; the verb is Core's.
                                          [ Fuaran.Compute.Derive(
                                                "daysOverdue",
                                                Fuaran.Compute.ApplyFn(
                                                    Fuaran.Compute.DateDiffDays,
                                                    [ Fuaran.Compute.ColExpr.Param "today"; Fuaran.Compute.Col "due" ]
                                                )
                                            ) ],
                                          Some
                                              [ { From = Binding.Now((fun (o: obj) -> JStr(unbox<string> o)), None)
                                                  Name = "today"
                                                  Field = None } ]
                                      )
                                  RowKeyField = Some "id"
                                  Columns =
                                      [ fieldCol "Invoice" "id"
                                        fieldCol "Due" "due"
                                        fieldCol "Days overdue" "daysOverdue" ] }
                          ))
                          None ] }
        ))
        None

// ─── Phase 1533 — the instant gains a declared GRAIN ──────────────────────
//
// `now-environment-binding` above pins the bare `{"$type":"Now"}` Phase 765
// shipped; this fixture pins what the wire carries when a document declares the
// RESOLUTION it wants. Three text slots at Minute / Hour / Day grain, plus the
// leg that motivated the field: a `Transform` param at DAY grain, which is the
// `YYYY-MM-DD` that Core's `DateDiffDays` reads — so "days overdue" no longer
// depends on an unspecified host-side truncation of a full ISO-8601 datetime.
//
// The `Second` grain is deliberately ABSENT from this fixture: it is the
// default, it is omitted on the wire, and its bytes are exactly
// `now-environment-binding`'s. A fixture for it would assert nothing that
// fixture does not already assert, and would invite a host to emit
// `"grain":"Second"` to make it pass.
[<NodeFixture "Binding/Now (Phase 1533 — the declared grain: minute/hour/day text slots + a Day-grain Transform param)">]
let nowGrain: Node<obj> =
    let source =
        Fuaran.Core.Embedded
            { Schema =
                [ Fuaran.Core.Field.create "id" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "due" Fuaran.Core.StringType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs "id" (Fuaran.Core.Vector.ofList [ "INV-2001" ]) Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofStrs "due" (Fuaran.Core.Vector.ofList [ "2026-07-01" ]) Fuaran.Core.AllValid ] }

    let fieldCol (label: string) (field: string) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field }

    let grainFact (id: string) (label: string) (grain: TimeGrain) : Node<obj> =
        node
            id
            (NodeKind.Fact(
                { Defaults.fact with
                    Label = TextSource.Literal label
                    Value = TextSource.Bound(Binding.Now((fun (o: obj) -> unbox<string> o), Some grain)) }
            ))
            None

    node
        "now-grain"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Auto
                Role = BoxRole.Section
                Children =
                    [ grainFact "asof-minute" "As of (minute)" TimeGrain.Minute
                      grainFact "asof-hour" "As of (hour)" TimeGrain.Hour
                      grainFact "asof-day" "Today" TimeGrain.Day
                      node
                          "overdue-grid-day-grain"
                          (NodeKind.DataGrid(
                              { Defaults.dataGrid with
                                  Source =
                                      Binding.Transform(
                                          TransformSource.Data(source),
                                          [ Fuaran.Compute.Derive(
                                                "daysOverdue",
                                                Fuaran.Compute.ApplyFn(
                                                    Fuaran.Compute.DateDiffDays,
                                                    [ Fuaran.Compute.ColExpr.Param "today"; Fuaran.Compute.Col "due" ]
                                                )
                                            ) ],
                                          Some
                                              [ { From =
                                                    Binding.Now(
                                                        (fun (o: obj) -> JStr(unbox<string> o)),
                                                        Some TimeGrain.Day
                                                    )
                                                  Name = "today"
                                                  Field = None } ]
                                      )
                                  RowKeyField = Some "id"
                                  Columns =
                                      [ fieldCol "Invoice" "id"
                                        fieldCol "Due" "due"
                                        fieldCol "Days overdue" "daysOverdue" ] }
                          ))
                          None ] }
        ))
        None

// ─── Phase 1533 — `Format.Since`, the instant-reading twin of RelativeTime ──
//
// `format-bindings` above carries `Format.RelativeTime`, whose numeric source
// is a signed COUNT of its unit — already computed by whoever produced it. This
// fixture carries the case whose source is an INSTANT in whole Unix-epoch
// seconds (`Format.DateTime`'s convention): the count is the delta the HOST takes
// against its own furnished instant, so a timestamp column can say "3 hours
// ago" with no Transform and no arithmetic on the wire.
//
// Both spellings of `unit` are pinned, because the difference between them is
// not a default: DECLARED fixes the unit, and ABSENT is the auto-selection
// request resolved from the fixed threshold ladder. Nothing about the SOURCE
// distinguishes them, so only a fixture can.
[<NodeFixture "Binding.Format (Phase 1533 — Since: the instant-reading twin of RelativeTime, declared unit and auto)">]
let formatSince: Node<obj> =
    let md (id: string) (b: Binding<string>) : Node<obj> =
        node
            id
            (NodeKind.Markdown(
                { Defaults.markdown with
                    Text = TextSource.Bound b }
            ))
            None

    node
        "format-since"
        (NodeKind.Box(
            { Defaults.box with
                Children =
                    [ md
                          "since-auto"
                          (Binding.Format(Binding.Static(Some 1700000000.0), Format.Since None, LocaleSource.Ambient))
                      md
                          "since-declared-hour"
                          (Binding.Format(
                              Binding.Static(Some 1700000000.0),
                              Format.Since(Some RelativeTimeUnit.Hour),
                              LocaleSource.Explicit "en-GB"
                          )) ] }
        ))
        None

// ─── Phase 1810 — `Format.DateTime` with a time of day: the `timeStyle` half ────
//
// `format-bindings` above pins the shape every pre-1810 document carries —
// `dateStyle` alone, byte-unchanged. This fixture pins the two shapes Phase
// 1810 admits beside it: BOTH styles (a date-time, each half at its own
// breadth) and `timeStyle` ALONE (a time of day — the display half of a
// `Time` form field's value, which no formatter could show back before this).
// The source is the same whole-Unix-epoch-seconds instant in every case; what
// differs is which portion of it the reader is shown. Neither style present is
// not pinned as an accept vector because it is not one: it decodes
// structurally and FUARAN155 refuses it.
[<NodeFixture "Binding.Format (Phase 1810 — Date with a time of day: dateStyle + timeStyle, and timeStyle alone)">]
let formatDateTime: Node<obj> =
    let md (id: string) (b: Binding<string>) : Node<obj> =
        node
            id
            (NodeKind.Markdown(
                { Defaults.markdown with
                    Text = TextSource.Bound b }
            ))
            None

    node
        "format-date-time"
        (NodeKind.Box(
            { Defaults.box with
                Children =
                    [ md
                          "fmt-date-time"
                          (Binding.Format(
                              Binding.Static(Some 1700000000.0),
                              Format.DateTime(Some DateStyle.Medium, Some TimeStyle.Short),
                              LocaleSource.Explicit "en-GB"
                          ))
                      md
                          "fmt-time-only"
                          (Binding.Format(
                              Binding.Static(Some 1700000000.0),
                              Format.DateTime(None, Some TimeStyle.Short),
                              LocaleSource.Ambient
                          ))
                      md
                          "fmt-time-full"
                          (Binding.Format(
                              Binding.Static(Some 1700000000.0),
                              // `Medium` rather than `Full` at the time half, on
                              // purpose: `Long` / `Full` time styles carry the ZONE
                              // NAME, and a render snapshot of one differs between
                              // a UTC runner and a GMT one.
                              Format.DateTime(Some DateStyle.Full, Some TimeStyle.Medium),
                              LocaleSource.Explicit "de-DE"
                          )) ] }
        ))
        None

// ─── Fuaran-UI Phase 1534 — `Binding.Expr`, scalar logic over bound values ──
//
// The intents the demand log records against the closure detour, each in the
// slot a document would actually put it in: string building (`061/c3,c4,c6` — a
// badge composed live from form fields), arithmetic (`044/c6` — a total over
// current selections), a boolean combination, and a presence test. Every
// operator here is already `ColExpr`'s — the case mints none — so what this
// fixture pins is the SLOT and the wire shape, not a new algebra.
//
// It carries NO params, deliberately: this is the constant-fold form, and
// keeping it apart from the params fixture below means a host that decodes the
// expression but never resolves a param fails exactly one of the two.
[<NodeFixture "Binding/Expr (Phase 1534 — scalar logic with no params: concat, arithmetic, AND/NOT, a null test)">]
let exprScalar: Node<obj> =
    let lit (s: string) =
        Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Str s)

    let md (id: string) (b: Binding<string>) : Node<obj> =
        node
            id
            (NodeKind.Markdown(
                { Defaults.markdown with
                    Text = TextSource.Bound b }
            ))
            None

    node
        "expr-scalar"
        (NodeKind.Box(
            { Defaults.box with
                Children =
                    [ md
                          "expr-concat"
                          (Binding.Expr(
                              Fuaran.Compute.ApplyFn(Fuaran.Compute.Concat, [ lit "Ada"; lit " "; lit "Lovelace" ]),
                              None
                          ))
                      node
                          "expr-arithmetic"
                          (NodeKind.Metric(
                              { Defaults.metric with
                                  Label = TextSource.Literal "Line total"
                                  Value =
                                      Binding.Expr(
                                          Fuaran.Compute.Binary(
                                              Fuaran.Compute.Mul,
                                              Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Float 12.5),
                                              Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Float 4.0)
                                          ),
                                          None
                                      ) }
                          ))
                          None
                      md
                          "expr-boolean"
                          (Binding.Expr(
                              Fuaran.Compute.Case(
                                  [ Fuaran.Compute.Binary(
                                        Fuaran.Compute.And,
                                        Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Cell.Bool true),
                                        Fuaran.Compute.Not(Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Cell.Bool false))
                                    ),
                                    lit "ready" ],
                                  lit "blocked"
                              ),
                              None
                          ))
                      md
                          "expr-null-test"
                          (Binding.Expr(
                              Fuaran.Compute.Case(
                                  [ Fuaran.Compute.IsNull(Fuaran.Compute.ColExpr.Lit Fuaran.Core.Cell.Null), lit "empty" ],
                                  lit "has a value"
                              ),
                              None
                          )) ] }
        ))
        None

// The PARAMS half — the same `params` shape `Binding.Transform` carries, over
// the binding sources a scalar expression reads in practice: a `State` key (a
// form field), a `Selection` field (the clicked row), a `Query` result, and a
// `Filter` chip. The `Now` param is deliberately here too, at a declared grain,
// so Phase 1533's grain and this case are pinned together in ONE document: an
// `Expr` that reads `now` reads it at the resolution the document declares, not
// at whatever the host's clock happens to carry.
//
// `InParam` is included because it is the one param kind that resolves by
// SUBSTITUTION rather than through the scalar environment, so a host that wires
// only the scalar path passes every other vector here and fails that one.
[<NodeFixture "Binding/Expr (Phase 1534 — params from State / Selection / Query / Filter / Now, including an InParam membership test)">]
let exprParamsStateSelection: Node<obj> =
    let lit (s: string) =
        Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Str s)

    let md (id: string) (b: Binding<string>) : Node<obj> =
        node
            id
            (NodeKind.Markdown(
                { Defaults.markdown with
                    Text = TextSource.Bound b }
            ))
            None

    node
        "expr-params-state-selection"
        (NodeKind.Box(
            { Defaults.box with
                Children =
                    [ md
                          "badge-preview"
                          (Binding.Expr(
                              Fuaran.Compute.ApplyFn(
                                  Fuaran.Compute.Concat,
                                  [ Fuaran.Compute.ColExpr.Param "firstName"
                                    lit " "
                                    Fuaran.Compute.ColExpr.Param "lastName"
                                    lit " - "
                                    Fuaran.Compute.ColExpr.Param "track" ]
                              ),
                              Some
                                  [ { From = Binding.State("form.firstName", None)
                                      Name = "firstName"
                                      Field = None }
                                    { From = Binding.State("form.lastName", None)
                                      Name = "lastName"
                                      Field = None }
                                    { From =
                                        Binding.Selection("tracks", (fun (o: obj) -> unbox<JVal> o), None, Some "name")
                                      Name = "track"
                                      Field = None } ]
                          ))
                      node
                          "order-total"
                          (NodeKind.Metric(
                              { Defaults.metric with
                                  Label = TextSource.Literal "Order total"
                                  Value =
                                      Binding.Expr(
                                          Fuaran.Compute.Binary(
                                              Fuaran.Compute.Mul,
                                              Fuaran.Compute.ColExpr.Param "unitPrice",
                                              Fuaran.Compute.ColExpr.Param "quantity"
                                          ),
                                          Some
                                              [ { From =
                                                    Binding.Query(
                                                        "catalogue.unitPrice",
                                                        (fun (o: obj) -> unbox<JVal> o),
                                                        None
                                                    )
                                                  Name = "unitPrice"
                                                  Field = None }
                                                { From = Binding.State("form.quantity", None)
                                                  Name = "quantity"
                                                  Field = None } ]
                                      ) }
                          ))
                          None
                      md
                          "asof-day"
                          (Binding.Expr(
                              Fuaran.Compute.ApplyFn(
                                  Fuaran.Compute.Concat,
                                  [ lit "As of "; Fuaran.Compute.ColExpr.Param "today" ]
                              ),
                              Some
                                  [ { From = Binding.Now((fun (o: obj) -> JStr(unbox<string> o)), Some TimeGrain.Day)
                                      Name = "today"
                                      Field = None } ]
                          ))
                      md
                          "membership"
                          (Binding.Expr(
                              Fuaran.Compute.Case(
                                  [ Fuaran.Compute.InParam(Fuaran.Compute.ColExpr.Param "status", "openStatuses"),
                                    lit "open" ],
                                  lit "closed"
                              ),
                              Some
                                  [ { From = Binding.State("row.status", None)
                                      Name = "status"
                                      Field = None }
                                    { From = Binding.Filter("statuses", None)
                                      Name = "openStatuses"
                                      Field = None } ]
                          )) ] }
        ))
        None

[<NodeFixture "Layout/Box (Phase 632 — Transform in scalar slots: selected-row Callout body + Badge count)">]
let scalarTransformComposition: Node<obj> =
    let source =
        Fuaran.Core.Embedded
            { Schema =
                [ Fuaran.Core.Field.create "id" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "alert" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "severity" Fuaran.Core.StringType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs
                      "id"
                      (Fuaran.Core.Vector.ofList [ "TCK-2041"; "TCK-2042"; "TCK-2043" ])
                      Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofStrs
                      "alert"
                      (Fuaran.Core.Vector.ofList
                          [ "TCK-2041 breaches SLA in 2 hours"
                            "TCK-2042 breaches SLA in 5 hours"
                            "TCK-2043 breaches SLA in 9 hours" ])
                      Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofStrs
                      "severity"
                      (Fuaran.Core.Vector.ofList [ "critical"; "high"; "critical" ])
                      Fuaran.Core.AllValid ] }

    node
        "scalar-transform-composition"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Auto
                Role = BoxRole.Section
                Children =
                    [ node
                          "scalar-ticket-grid"
                          (NodeKind.DataGrid(
                              { Defaults.dataGrid with
                                  Source = Binding.Transform(TransformSource.Data(source), [], None)
                                  RowKeyField = Some "id"
                                  Columns =
                                      [ { Defaults.columnErased with
                                            Label = "Ticket"
                                            Field = Some "id" }
                                        { Defaults.columnErased with
                                            Label = "Severity"
                                            Field = Some "severity" } ] }
                          ))
                          None
                      { node
                            "critical-count-badge"
                            (NodeKind.Badge(
                                { Defaults.badge with
                                    Label =
                                        TextSource.Bound(
                                            Binding.Transform(
                                                TransformSource.Data(source),
                                                [ Fuaran.Compute.Filter(
                                                      Fuaran.Compute.Binary(
                                                          Fuaran.Compute.Eq,
                                                          Fuaran.Compute.Col "severity",
                                                          Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Str "critical")
                                                      )
                                                  )
                                                  Fuaran.Compute.GroupBy(
                                                      [],
                                                      [ { Name = "n"
                                                          Fn = Fuaran.Core.AggFn.Count
                                                          Of = "id"
                                                          Weight = None } ]
                                                  ) ],
                                                None
                                            )
                                        ) }
                            ))
                            None with
                          Style =
                              Some
                                  { defaultStyle with
                                      Tone = ToneVariant.Critical } }
                      { node
                            "sla-warning"
                            (NodeKind.Callout(
                                { Defaults.callout with
                                    Heading = Some(TextSource.Literal "SLA breach imminent")
                                    Body =
                                        TextSource.Bound(
                                            Binding.Transform(
                                                TransformSource.Data(source),
                                                [ Fuaran.Compute.Filter(
                                                      Fuaran.Compute.Binary(
                                                          Fuaran.Compute.Eq,
                                                          Fuaran.Compute.Col "id",
                                                          Fuaran.Compute.ColExpr.Param "ticketId"
                                                      )
                                                  )
                                                  Fuaran.Compute.Project [ "alert", "alert" ]
                                                  Fuaran.Compute.Limit(
                                                      Fuaran.Compute.Slot.Lit 1,
                                                      Fuaran.Compute.Slot.Lit 0
                                                  ) ],
                                                Some
                                                    [ { From =
                                                          Binding.Selection(
                                                              "scalar-ticket-grid",
                                                              Binding.projectSelectionField<JVal> "id",
                                                              Some(JStr "TCK-2041"),
                                                              Some "id"
                                                          )
                                                        Name = "ticketId"
                                                        Field = None } ]
                                            )
                                        ) }
                            ))
                            None with
                          Style =
                              Some
                                  { defaultStyle with
                                      Tone = ToneVariant.Warning } } ] }
        ))
        None

// The FILTERABLE-STATIC composition: a Filters node whose named params drive
// Transform consumers over embedded data. The 2026-07-19 eval campaign found the
// judge-layer failure every model family repeats on this intent (task 035
// criterion c7): filters declared, consumers fed unwired static arrays. The
// wiring is `params` pulling the live filter values by name + pipeline steps
// applying them — declaring filters without it leaves consumers inert. This
// fixture is the canonical worked example the pack teaches the composition from.
[<NodeFixture "Layout/Box (filterable-static dashboard — Filters params wired through Transform to chart + grid)">]
let filterableStaticDashboard: Node<obj> =
    let source =
        Fuaran.Core.Embedded
            { Schema =
                [ Fuaran.Core.Field.create "region" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "genre" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "month" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "retention" Fuaran.Core.FloatType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs "region" (Fuaran.Core.Vector.ofList [ "emea"; "amer" ]) Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofStrs "genre" (Fuaran.Core.Vector.ofList [ "drama"; "docs" ]) Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofStrs "month" (Fuaran.Core.Vector.ofList [ "jan"; "jan" ]) Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofFloats
                      "retention"
                      (Fuaran.Core.Vector.ofList [ 0.62; 0.55 ])
                      Fuaran.Core.AllValid ] }

    // Both consumers share the same wiring; a fresh Binding per consumer.
    let filteredSource () =
        Binding.Transform(
            TransformSource.Data(source),
            [ Fuaran.Compute.Filter(
                  Fuaran.Compute.Binary(
                      Fuaran.Compute.Eq,
                      Fuaran.Compute.Col "region",
                      Fuaran.Compute.ColExpr.Param "region"
                  )
              )
              Fuaran.Compute.Filter(
                  Fuaran.Compute.Binary(
                      Fuaran.Compute.Eq,
                      Fuaran.Compute.Col "genre",
                      Fuaran.Compute.ColExpr.Param "genre"
                  )
              ) ],
            Some
                [ { From = Binding.Filter("region", None)
                    Name = "region"
                    Field = None }
                  { From = Binding.Filter("genre", None)
                    Name = "genre"
                    Field = None } ]
        )

    let choice (name: string) (label: string) (options: (string * string) list) : FilterSpec<obj> =
        { Defaults.filter with
            Name = name
            Label = TextSource.Literal label
            Kind =
                FormFieldKind.Choice(
                    Binding.Static(
                        Some
                            [ for value, optLabel in options ->
                                  { Value = value
                                    Label = TextSource.Literal optLabel } ]
                    ),
                    Some(FieldValue.ofText (Binding.Filter(name, None))),
                    None
                ) }

    let fieldCol (label: string) (field: string) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field }

    node
        "filterable-static-dashboard"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Auto
                Role = BoxRole.Section
                Heading = Some(TextSource.Literal "Content performance")
                Children =
                    [ node
                          "content-filters"
                          (NodeKind.Filters(
                              { Items =
                                  [ choice "region" "Region" [ "emea", "EMEA"; "amer", "Americas" ]
                                    choice "genre" "Genre" [ "drama", "Drama"; "docs", "Documentary" ] ] }
                          ))
                          None
                      node
                          "retention-chart"
                          (NodeKind.Chart(
                              { Defaults.chart with
                                  Source = filteredSource ()
                                  XField = "month"
                                  YFields = [ "retention" ]
                                  Title = Some(TextSource.Literal "Retention") }
                          ))
                          None
                      node
                          "episode-grid"
                          (NodeKind.DataGrid(
                              { Defaults.dataGrid with
                                  Source = filteredSource ()
                                  RowKeyField = Some "month"
                                  Columns = [ fieldCol "Month" "month"; fieldCol "Retention" "retention" ] }
                          ))
                          None ] }
        ))
        None

// ── Phase 1784 — the negative wiring pair ────────────────────────────────
//
// The corpus could not express ONE document shape, and it is the shape that
// matters: a `Filters` node IS present and declaring chips, and a consumer's
// declared edge names a chip it does NOT declare. Measured over all 230 node
// fixtures before this pair landed — eight carried a `Filters` node, six
// carried a declared filter edge, and exactly ONE carried both
// (`filterable-static-dashboard`), where every edge resolves. So every
// dangling reference in the corpus dangled only because a single-node fixture
// had nowhere to put a `Filters` sibling, and a host could pass the whole
// suite while treating an UNDECLARED chip exactly as it treats an UNSET one.
//
// The two documents differ in exactly one thing — whether the `Filters` node
// declares `genre` — so the pair isolates that variable and nothing else. The
// control resolves both of its edges; the negative resolves `region` and
// leaves `genre` grounded in nothing, which is a `DanglingFilterReference`
// (FUARAN075, an Error) on the reference host.
//
// They are ROUND-TRIP fixtures rather than reject ones for the same reason the
// transform twin (`grid-transform-undeclared-param`) is: nothing about the
// bytes is wrong. Both documents decode, re-encode and are perfectly legal
// wire. The divergence is in what a host DOES with them, and the sharp version
// of that is the one no decode fixture could reach — at RESOLUTION time the two
// documents are indistinguishable, because an undeclared chip and an unset chip
// both resolve to nothing and the lenient "unset ⇒ no constraint" prune drops
// the step either way. A resolver alone therefore returns the unfiltered set
// for both, silently. The pre-emit rule is the whole of the guard, which is why
// it is an Error and why these fixtures exist to make a host show it has one.

/// The shared feed for the Phase 1784 pair: two rows, one column per chip plus
/// a measure, so a scoped read is observably narrower than an unscoped one.
let private filterEdgeTable =
    Fuaran.Core.Embedded
        { Schema =
            [ Fuaran.Core.Field.create "region" Fuaran.Core.StringType
              Fuaran.Core.Field.create "genre" Fuaran.Core.StringType
              Fuaran.Core.Field.create "amount" Fuaran.Core.IntType ]
          Columns =
            [ Fuaran.Core.Column.ofStrs "region" (Fuaran.Core.Vector.ofList [ "emea"; "amer" ]) Fuaran.Core.AllValid
              Fuaran.Core.Column.ofStrs "genre" (Fuaran.Core.Vector.ofList [ "drama"; "docs" ]) Fuaran.Core.AllValid
              Fuaran.Core.Column.ofInts "amount" (Fuaran.Core.Vector.ofList [ 100; 90 ]) Fuaran.Core.AllValid ] }

/// A declarative chip (the 423 shape): it declares `name` and reads its own
/// `$filters.<name>` slot. A self-read is a DECLARATION rather than a
/// consumption, so it is the grid's param sources below that consume these.
let private filterEdgeChip (name: string) (label: string) (options: (string * string) list) : FilterSpec<obj> =
    { Defaults.filter with
        Name = name
        Label = TextSource.Literal label
        Kind =
            FormFieldKind.Choice(
                Binding.Static(
                    Some
                        [ for value, optLabel in options ->
                              { Value = value
                                Label = TextSource.Literal optLabel } ]
                ),
                Some(FieldValue.ofText (Binding.Filter(name, None))),
                None
            ) }

/// The consumer both documents share: a `Transform` whose pipeline filters on
/// two params, each sourced from a `Binding.Filter` of the same name. Both
/// params are referenced by the pipeline, so neither is FUARAN076's shape; what
/// varies between the two documents is only whether a chip declares the name.
let private filterEdgeSource () : Binding<Row seq> =
    Binding.Transform(
        TransformSource.Data(filterEdgeTable),
        [ Fuaran.Compute.Filter(
              Fuaran.Compute.Binary(
                  Fuaran.Compute.Eq,
                  Fuaran.Compute.Col "region",
                  Fuaran.Compute.ColExpr.Param "region"
              )
          )
          Fuaran.Compute.Filter(
              Fuaran.Compute.Binary(Fuaran.Compute.Eq, Fuaran.Compute.Col "genre", Fuaran.Compute.ColExpr.Param "genre")
          ) ],
        Some
            [ { From = Binding.Filter("region", None)
                Name = "region"
                Field = None }
              { From = Binding.Filter("genre", None)
                Name = "genre"
                Field = None } ]
    )

/// `declaredChips` is the ONLY thing that varies between the pair.
let private filterEdgeDoc (id: string) (declaredChips: FilterSpec<obj> list) : Node<obj> =
    let fieldCol (label: string) (field: string) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field }

    node
        id
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Auto
                Role = BoxRole.Section
                Heading = Some(TextSource.Literal "Catalogue")
                Children =
                    [ node "edge-chips" (NodeKind.Filters({ Items = declaredChips })) None
                      node
                          "scoped-grid"
                          (NodeKind.DataGrid(
                              { Defaults.dataGrid with
                                  Source = filterEdgeSource ()
                                  RowKeyField = Some "region"
                                  Columns = [ fieldCol "Region" "region"; fieldCol "Amount" "amount" ] }
                          ))
                          None ] }
        ))
        None

/// Phase 1784 — the CONTROL. Both declared edges name a chip the `Filters` node
/// declares, so the document is fully wired and the reference host's pre-emit
/// validator raises nothing.
[<NodeFixture "Layout/Box (Phase 1784 — the CONTROL of the negative wiring pair: a Filters node declaring both chips a Transform param source reads)">]
let filtersParamSourceDeclared: Node<obj> =
    filterEdgeDoc
        "filters-param-source-declared"
        [ filterEdgeChip "region" "Region" [ "emea", "EMEA"; "amer", "Americas" ]
          filterEdgeChip "genre" "Genre" [ "drama", "Drama"; "docs", "Documentary" ] ]

/// Phase 1784 — the NEGATIVE. Byte-for-byte the control minus the `genre` chip:
/// the `Filters` node is present and declares `region`, the grid reads `region`
/// (which resolves) and `genre` (which no chip declares). The undeclared name
/// must surface as the rule's finding and must NOT quietly resolve to an unset
/// chip's "no constraint".
[<NodeFixture "Layout/Box (Phase 1784 — a Transform param source naming a chip the PRESENT Filters node does not declare; the control is `filters-param-source-declared`)">]
let filtersParamSourceUndeclared: Node<obj> =
    filterEdgeDoc
        "filters-param-source-undeclared"
        [ filterEdgeChip "region" "Region" [ "emea", "EMEA"; "amer", "Americas" ] ]

// ── Phase 1800 — the SECOND arm of the same rule ────────────────────────────
//
// FUARAN075 has two arms: a `Transform` param whose source is a
// `Binding.Filter`, and a `Query`'s `dependsOn` list. Phase 1784 gave the first
// arm the pair above; the second arm had no negative fixture in ANY host, so a
// host could implement the param-source arm, pass every fixture the corpus
// carries, and still treat an undeclared `dependsOn` name as an unset one.
//
// The asymmetry is worse for this arm than for the other, because a `Query`'s
// predicate lives in the HOST closure: there is no pipeline to prune and no
// resolver behaviour to inspect at all. The tree hands the host a name and the
// host decides what to do with it; if no chip declares that name the host is
// being asked to scope on a slot nothing can ever write. Nothing downstream of
// the tree can notice — which is exactly why the guard has to be pre-emit.
//
// Deliberately the SAME shape as the 1784 pair (one `Filters` node, one
// consumer, one varying chip) so the two arms differ in the consumer and in
// nothing else.

/// `declaredChips` is the ONLY thing that varies between this pair too. The
/// consumer is a `Metric` whose value is a host `Query` declaring its filter
/// dependency edge on both chip names.
let private filterEdgeDependsOnDoc (id: string) (declaredChips: FilterSpec<obj> list) : Node<obj> =
    node
        id
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Auto
                Role = BoxRole.Section
                Heading = Some(TextSource.Literal "Catalogue")
                Children =
                    [ node "edge-chips" (NodeKind.Filters({ Items = declaredChips })) None
                      node
                          "scoped-metric"
                          (NodeKind.Metric(
                              { metricSpec with
                                  Value = Binding.Query("orders", (fun _ -> 0.0), Some [ "region"; "genre" ])
                                  Trend = None
                                  TrendFormat = None }
                          ))
                          None
                      |> withBrandTone ] }
        ))
        None

/// Phase 1800 — the CONTROL of the `dependsOn` pair. Both names the metric's
/// `Query` depends on are declared by the `Filters` node, so the document is
/// fully wired and the reference host's pre-emit validator raises nothing.
[<NodeFixture "Layout/Box (Phase 1800 — the CONTROL of the dependsOn pair: a Filters node declaring both chips a Query's dependsOn names)">]
let filtersDependsOnDeclared: Node<obj> =
    filterEdgeDependsOnDoc
        "filters-dependson-declared"
        [ filterEdgeChip "region" "Region" [ "emea", "EMEA"; "amer", "Americas" ]
          filterEdgeChip "genre" "Genre" [ "drama", "Drama"; "docs", "Documentary" ] ]

/// Phase 1800 — the NEGATIVE. The control minus the `genre` chip: the `Filters`
/// node is present and declares `region`, and the metric's `Query` declares a
/// dependency on `genre` that no chip grounds. One document, one finding.
[<NodeFixture "Layout/Box (Phase 1800 — a Query dependsOn naming a chip the PRESENT Filters node does not declare; the control is `filters-dependson-declared`)">]
let filtersDependsOnUndeclared: Node<obj> =
    filterEdgeDependsOnDoc
        "filters-dependson-undeclared"
        [ filterEdgeChip "region" "Region" [ "emea", "EMEA"; "amer", "Americas" ] ]

/// Phase 421 — a `Metric` whose `Source` is a host-computed `Query` that declares its filter
/// dependency edge (`dependsOn`). Proves the `dependsOn` wire (omitted-when-empty elsewhere) — the
/// tree owns the edge, the host closure owns the predicate.
[<NodeFixture "Display/Metric (Phase 421 — Binding.Query with a declared dependsOn filter edge)">]
let queryDependsOn: Node<obj> =
    node
        "query-dependson"
        (NodeKind.Metric(
            { metricSpec with
                Value = Binding.Query("orders", (fun _ -> 0.0), Some [ "status"; "region" ])
                Trend = None
                TrendFormat = None }
        ))
        None
    |> withBrandTone

[<NodeFixture "Visualisation/Grid (static-table mode — staticRows; absorbed the retired Table kind)">]
let table: Node<obj> =
    node
        "table-1"
        (
        // Phase 393 — the static read-only table is now the `StaticRows` mode of `DataGrid`.
        NodeKind.DataGrid
            { Defaults.dataGrid with
                Source = Binding.Static(Some Seq.empty)
                StaticRows =
                    Some
                        // Phase 801 — the sort-intent slots stay ABSENT here deliberately.
                        // `table-1.json` is the byte-identity anchor for the pre-801 wire:
                        // if this fixture's payload ever moves, the addition was not additive.
                        { Citations = []
                          DefaultSort = None
                          Headers = [ TextSource.Literal "Term"; TextSource.Literal "Definition" ]
                          RowAction = None
                          Rows =
                            [ [ TextSource.Literal "MVU"; TextSource.Literal "Model-View-Update" ]
                              [ TextSource.Literal "DSL"; TextSource.Literal "Domain-specific language" ] ]
                          Sortable = None } })
        None

/// Phase 801 — the same static table DECLARING sort intent: `sortable: true` plus a
/// `defaultSort` naming the second column descending. The round-trip leg proves both
/// optional slots survive canonical encode/decode in every host; sitting beside
/// `table-1` it also proves the two forms are distinguishable on the wire, which is
/// the whole point of modelling absence as absence.
[<NodeFixture "Visualisation/Grid (Phase 801 — static-table mode declaring sort intent: sortable + defaultSort)">]
let tableSortable: Node<obj> =
    node
        "table-sortable-1"
        (NodeKind.DataGrid
            { Defaults.dataGrid with
                Source = Binding.Static(Some Seq.empty)
                StaticRows =
                    Some
                        { Citations = []
                          DefaultSort =
                            Some
                                { Column = 1
                                  Direction = SortDirection.Desc }
                          Headers = [ TextSource.Literal "Region"; TextSource.Literal "Revenue" ]
                          RowAction = None
                          Rows =
                            [ [ TextSource.Literal "North"; TextSource.Literal "1200" ]
                              [ TextSource.Literal "South"; TextSource.Literal "980" ] ]
                          Sortable = Some true } })
        None

/// Phase 2549 (D105) — a static table carrying per-row `rowAction` buttons: one
/// `RowAction` (`label` + wire-serialisable `Action`) per row, rendered as the
/// trailing action column on every conformant host.
[<NodeFixture "Visualisation/Grid (Phase 2549 — static-table mode with per-row rowAction buttons)">]
let tableRowAction: Node<obj> =
    Fuaran.table
        "table-row-action"
        { Defaults.table<obj> with
            Headers = [ TextSource.Literal "Item"; TextSource.Literal "Qty" ]
            Rows =
                [ [ TextSource.Literal "Apples"; TextSource.Literal "4" ]
                  [ TextSource.Literal "Pears"; TextSource.Literal "7" ] ]
            RowAction =
                Some
                    [ { Label = TextSource.Literal "Inspect"
                        Action = Action.SetState("selectedItem", Some(JStr "apples"), None) }
                      { Label = TextSource.Literal "Inspect"
                        Action = Action.Print } ] }

/// Phase 2473 — a static table whose declared columns tone its change column by
/// sign. No new vocabulary: the `columns` a `DataGrid` always carries sit beside
/// `staticRows`, read positionally, and the second is a `TonedPill` mapping each
/// rise to `Success` and each fall to `Critical`. The round-trip leg proves every
/// host carries the pairing; the static render draws each change cell as the pill.
[<NodeFixture "Visualisation/Grid (Phase 2473 — static-table mode with a toned column: columns read positionally beside staticRows)">]
let tableTonedColumn: Node<obj> =
    // Built through the facade so the fixture is what `Fuaran.tableWithColumns`
    // encodes; the accessibility record stays absent like the other table fixtures.
    node
        "table-toned-column"
        (Fuaran.tableWithColumns
            "table-toned-column"
            [ TableColumn.text "segment"
              TableColumn.tonedPill
                  "change"
                  (Map.ofList [ "+4.1%", ToneVariant.Success; "-2.3%", ToneVariant.Critical ])
                  ToneVariant.Default ]
            { Defaults.table<obj> with
                Headers = [ TextSource.Literal "Segment"; TextSource.Literal "Change" ]
                Rows =
                    [ [ TextSource.Literal "Retail"; TextSource.Literal "+4.1%" ]
                      [ TextSource.Literal "Wholesale"; TextSource.Literal "-2.3%" ] ] })
            .Kind
        None

/// Phase 2592 — a report table with every figure cited, in the three reference forms that
/// occur, its first column a row header that cites nothing. The cell text stays in `rows`; a
/// citation only names a cell (WIRE_FORMAT.md §3.6.33).
[<NodeFixture "Visualisation/Grid (Phase 2592 — static table with every figure cited)">]
let tableCitationAll: Node<obj> =
    let cited (row: int) (column: int) (reference: string) (label: string option) : TableCitation =
        { Column = column
          Label = label |> Option.map TextSource.Literal
          Reference = reference
          Row = row }

    node
        "table-citation-all"
        (Fuaran.table
            "table-citation-all"
            { Defaults.table<obj> with
                Headers =
                    [ TextSource.Literal "Channel"
                      TextSource.Literal "Spend"
                      TextSource.Literal "Share"
                      TextSource.Literal "Brands" ]
                Rows =
                    [ [ TextSource.Literal "Online"
                        TextSource.Literal "£412k"
                        TextSource.Literal "23%"
                        TextSource.Literal "17" ]
                      [ TextSource.Literal "Retail"
                        TextSource.Literal "£1.2m"
                        TextSource.Literal "67%"
                        TextSource.Literal "41" ] ]
                Citations =
                    [ cited 0 1 "9f04f29b27c86926a1c3e5d7b8f0a2c4e6d8f0a1b3c5d7e9f1a3b5c7d9e1f3a5" (Some "Online spend")
                      cited 0 2 "fact:online-share" (Some "Online share of category spend")
                      cited 0 3 "fact:online-brands" None
                      cited 1 1 "fact:retail-spend" (Some "Retail spend")
                      cited 1 2 "fact:retail-share" None
                      cited 1 3 "fcst:retail-brands@2026-11-01" None ] })
            .Kind
        None

/// Phase 2592 — some cells cited, in a table declaring sort intent and a toned column, so a
/// cited pill keeps its pill and a cited cell keeps its place under a declared column.
[<NodeFixture "Visualisation/Grid (Phase 2592 — static table with some figures cited, beside a toned column and sort intent)">]
let tableCitationSome: Node<obj> =
    node
        "table-citation-some"
        (Fuaran.tableWithColumns
            "table-citation-some"
            [ TableColumn.text "segment"
              TableColumn.text "revenue"
              TableColumn.tonedPill
                  "change"
                  (Map.ofList [ "+4.1%", ToneVariant.Success; "-2.3%", ToneVariant.Critical ])
                  ToneVariant.Default ]
            { Defaults.table<obj> with
                Headers =
                    [ TextSource.Literal "Segment"
                      TextSource.Literal "Revenue"
                      TextSource.Literal "Change" ]
                Rows =
                    [ [ TextSource.Literal "Retail"
                        TextSource.Literal "1200"
                        TextSource.Literal "+4.1%" ]
                      [ TextSource.Literal "Wholesale"
                        TextSource.Literal "980"
                        TextSource.Literal "-2.3%" ] ]
                Sortable = Some true
                Citations =
                    [ { Column = 1
                        Label = Some(TextSource.Literal "Retail revenue")
                        Reference = "fact:retail-revenue"
                        Row = 0 }
                      { Column = 2
                        Label = Some(TextSource.Literal "Wholesale change")
                        Reference = "fact:wholesale-change"
                        Row = 1 } ] })
            .Kind
        None

/// Phase 2592 — the uncited twin of `table-citation-all`: the member is absent, and the table
/// is what it has always been on the wire and on the page.
[<NodeFixture "Visualisation/Grid (Phase 2592 — static table citing nothing)">]
let tableCitationNone: Node<obj> =
    node
        "table-citation-none"
        (Fuaran.table
            "table-citation-none"
            { Defaults.table<obj> with
                Headers =
                    [ TextSource.Literal "Channel"
                      TextSource.Literal "Spend"
                      TextSource.Literal "Share"
                      TextSource.Literal "Brands" ]
                Rows =
                    [ [ TextSource.Literal "Online"
                        TextSource.Literal "£412k"
                        TextSource.Literal "23%"
                        TextSource.Literal "17" ]
                      [ TextSource.Literal "Retail"
                        TextSource.Literal "£1.2m"
                        TextSource.Literal "67%"
                        TextSource.Literal "41" ] ] })
            .Kind
        None

/// Phase 2474 — the drill over a static table: a selectable table of countries
/// beside a detail pane bound to its selection, France selected by design. No new
/// vocabulary: `rowKeyField` names the declared column whose cell keys each row,
/// a row click publishes the row's record under the table's id (the Phase 427
/// default on the static leg), and the `Selection` projecting the key with a
/// `defaultValue` names the row selected before any click, which the renderers
/// seed so the server render marks it and the pane reads that row's cells.
[<NodeFixture "Visualisation/Grid (Phase 2474 — selectable static table with a SplitPanel detail pane bound to its selection)">]
let tableSelectableDetail: Node<obj> =
    let detail (id: string) (label: string) (field: string) (designed: string) : Node<obj> =
        node
            id
            (NodeKind.Fact(
                { Defaults.fact with
                    Label = TextSource.Literal label
                    Value =
                        TextSource.Bound(
                            Binding.Selection(
                                "countries",
                                Binding.projectSelectionField<string> field,
                                Some designed,
                                Some field
                            )
                        ) }
            ))
            None

    let table =
        Fuaran.selectableTable
            "countries"
            "country"
            [ TableColumn.text "country"
              TableColumn.text "gdp"
              TableColumn.text "growth" ]
            { Defaults.table<obj> with
                Headers =
                    [ TextSource.Literal "Country"
                      TextSource.Literal "GDP"
                      TextSource.Literal "Growth" ]
                Rows =
                    [ [ TextSource.Literal "Germany"
                        TextSource.Literal "4.5T"
                        TextSource.Literal "+0.2%" ]
                      [ TextSource.Literal "France"
                        TextSource.Literal "3.1T"
                        TextSource.Literal "+1.1%" ]
                      [ TextSource.Literal "Italy"
                        TextSource.Literal "2.3T"
                        TextSource.Literal "+0.7%" ] ] }

    node
        "table-selectable-detail"
        (NodeKind.SplitPanel(
            { Defaults.splitPanel with
                Weight = 0.6
                Children =
                    [ node "countries" table.Kind None
                      node
                          "country-detail"
                          (NodeKind.Box(
                              { Defaults.box with
                                  Role = BoxRole.Section
                                  Heading = Some(TextSource.Literal "Country detail")
                                  Children =
                                      [ detail "detail-country" "Country" "country" "France"
                                        detail "detail-gdp" "GDP" "gdp" "3.1T"
                                        detail "detail-growth" "Growth" "growth" "+1.1%" ] }
                          ))
                          None ] }
        ))
        None

[<NodeFixture "Visualisation/Map">]
let mapVis: Node<obj> =
    node
        "map-1"
        (NodeKind.Map(
            { Defaults.map with
                Source =
                    Binding.Static(
                        Some(
                            [ { Latitude = 51.5
                                Longitude = -0.12
                                Label = TextSource.Literal "London" } ]
                            : MapMarker list
                        )
                    )
                CentreLatitude = 51.5
                CentreLongitude = -0.12
                Zoom = 6 }
        ))
        None

/// Phase 2811 — a marker label is a `TextSource`, as an option label is: a `Bound`
/// and an `I18n` marker label beside a literal one.
[<NodeFixture "Visualisation/Map (Phase 2811 — Bound and I18n marker labels beside a literal)">]
let mapTextSourceLabels: Node<obj> =
    node
        "map-textsource-labels"
        (NodeKind.Map(
            { Defaults.map with
                Source =
                    Binding.Static(
                        Some(
                            [ { Latitude = 51.5
                                Longitude = -0.12
                                Label = TextSource.Literal "London" }
                              { Latitude = 48.86
                                Longitude = 2.35
                                Label = TextSource.Bound(Binding.State("markerLabelParis", Some "Paris")) }
                              { Latitude = 52.52
                                Longitude = 13.4
                                Label = TextSource.I18n("city.berlin", Map.empty) } ]
                            : MapMarker list
                        )
                    )
                CentreLatitude = 51.5
                CentreLongitude = 2.35
                Zoom = 4 }
        ))
        None

// ─── Custom + composite ─────────────────────────────────────────────────

/// §2 rule 2 — canonical key order is UTF-16 CODE-UNIT order, and this is the
/// only place the choice is observable.
///
/// Three orderings agree on every key up to U+FFFF, and code point and UTF-8 byte
/// agree everywhere; UTF-16 disagrees with both above the BMP, because a surrogate
/// pair begins at U+D800–U+DBFF and therefore sorts BELOW a key starting in
/// U+E000–U+FFFF that it sorts above under the other two. So the three keys here
/// canonicalise as `z` → U+1D11E → U+E000` under this rule and as
/// `z` → U+E000 → U+1D11E` under either of the others — different bytes,
/// different hash-chain and teleport digests, from one document.
///
/// A rule-12 payload position, because that is where a non-BMP key actually
/// arrives: spec-minted keys are ASCII by construction, so a corpus of them could
/// never have caught this.
[<NodeFixture "Custom (§2 rule 2 — astral vs BMP payload keys, the UTF-16-order discriminator)">]
let customNonAsciiKeys: Node<obj> =
    node
        "custom-nonascii-keys"
        (NodeKind.Custom(
            { ModuleId = "analytics"
              ComponentId = "trend-card"
              Props =
                Map.ofList
                    [ "z", JStr "ascii"
                      "\uD834\uDD1E", JStr "astral (U+1D11E, a surrogate pair)"
                      "\uE000", JStr "private use (U+E000, one code unit)" ]
              ContentHash = None
              ExposedNodeIds = None }
        ))
        None

[<NodeFixture "Custom">]
let custom: Node<obj> =
    node
        "custom-1"
        (NodeKind.Custom(
            { ModuleId = "analytics"
              ComponentId = "trend-card"
              Props = Map.empty
              ContentHash = None
              // `None` ≡ the old `[]` — the key stays off the wire.
              ExposedNodeIds = None }
        ))
        None

// Custom with the bounded-escape additive
// fields populated. Exercises the wire-shape lock: contentHash + exposed-
// NodeIds round-trip through canonical JSON without precision loss.
[<NodeFixture "Custom (bounded escape, StrictReplay hash + exposed-ids)">]
let customBounded: Node<obj> =
    node
        "custom-bounded-1"
        (NodeKind.Custom(
            { ModuleId = "deal-flow"
              ComponentId = "QualityRing"
              Props = Map.empty
              ContentHash =
                Some
                    { Algorithm = "SHA256"
                      Hash = "abc123def456"
                      Strictness = HashStrictness.StrictReplay }
              ExposedNodeIds = Some [ "quality-ring-segment-1"; "quality-ring-segment-2" ] }
        ))
        None

[<NodeFixture "Custom (bounded escape, AdvisoryWarning hash + no exposed-ids)">]
let customBoundedAdvisory: Node<obj> =
    node
        "custom-bounded-advisory"
        (NodeKind.Custom(
            { ModuleId = "deal-flow"
              ComponentId = "TrendCard"
              Props = Map.empty
              ContentHash =
                Some
                    { Algorithm = "SHA256"
                      Hash = "fedcba654321"
                      Strictness = HashStrictness.AdvisoryWarning }
              // `None` ≡ the old `[]` — the key stays off the wire.
              ExposedNodeIds = None }
        ))
        None

// ErrorBoundary fixture pinning the wire-form
// round-trip. The canonical-JSON encoder emits `{ "$type": "ErrorBoundary",
// "child": <node>, "fallback": <node> }`; the decoder reverses it back
// to `NodeKind.ErrorBoundary { Child = ...; Fallback = ... }`.
[<NodeFixture "ErrorBoundary (Markdown child + Callout fallback)">]
let errorBoundary: Node<obj> =
    node
        "boundary-1"
        (NodeKind.ErrorBoundary
            { Defaults.errorBoundary with
                Child =
                    node
                        "boundary-child"
                        (NodeKind.Markdown(
                            { Defaults.markdown with
                                Text = TextSource.Literal "Child body" }
                        ))
                        None
                Fallback =
                    { node
                          "boundary-fallback"
                          (NodeKind.Callout(
                              { Defaults.callout with
                                  Heading = Some(TextSource.Literal "Couldn't render")
                                  Body = TextSource.Literal "Fallback rendered" }
                          ))
                          None with
                        Style =
                            Some
                                { defaultStyle with
                                    Tone = ToneVariant.Warning } } })
        None

// Switch fixture (Phase 392) pinning the wire-form round-trip. The encoder
// emits `{ "$type":"Switch", "cases":[{"child":<node>,"match":<string>},…],
// "default":<node>, "stateKey":<string> }`; the decoder reverses it to
// `NodeKind.Switch { StateKey = …; Cases = …; Default = … }`. Two cases + a
// distinct default exercise the case-array round-trip and the fallback leg.
// Phase 768 — the Switch selector widened to any Binding: `on` takes a
// Selection, so the branch FOLLOWS THE CLICKED ROW with no writer at all.
//
// This is the 032/c6 shape done right. The failing emissions wired a Switch to
// a stateKey nothing emittable could write (SetState.value is a literal; a
// grid's onRowClick is a host closure) — the models had the right intent
// against a dead end. Moving the READ side is what closes it: the selector
// resolves the selected row's `status` field (defaulted pre-click per the
// Phase 629 law), and first-match-wins picks the branch.
//
// The State form keeps its compact `stateKey` spelling on the wire — this
// fixture is the `on` spelling's coverage; `switch-1` pins the compact form.
[<NodeFixture "Meta/Switch (Phase 768 — the selector widened: `on` takes a Selection, the branch follows the clicked row)">]
let switchOnSelection: Node<obj> =
    let source =
        Fuaran.Core.Embedded
            { Schema =
                [ Fuaran.Core.Field.create "id" Fuaran.Core.StringType
                  Fuaran.Core.Field.create "status" Fuaran.Core.StringType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs "id" (Fuaran.Core.Vector.ofList [ "WARD-A"; "WARD-B" ]) Fuaran.Core.AllValid
                  Fuaran.Core.Column.ofStrs
                      "status"
                      (Fuaran.Core.Vector.ofList [ "steady"; "critical" ])
                      Fuaran.Core.AllValid ] }

    let fieldCol (label: string) (field: string) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field }

    node
        "switch-on-selection"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Auto
                Role = BoxRole.Section
                Children =
                    [ node
                          "ward-grid"
                          (NodeKind.DataGrid(
                              { Defaults.dataGrid with
                                  Source = Binding.Transform(TransformSource.Data(source), [], None)
                                  RowKeyField = Some "id"
                                  Columns = [ fieldCol "Ward" "id"; fieldCol "Status" "status" ] }
                          ))
                          None
                      node
                          "ward-status-panel"
                          (NodeKind.Switch(
                              { Defaults.switch with
                                  On =
                                      Binding.Selection(
                                          "ward-grid",
                                          Binding.projectSelectionField<string> "status",
                                          Some "steady",
                                          Some "status"
                                      )
                                  Cases =
                                      [ { Match = Some "critical"
                                          When = None
                                          Child =
                                            { node
                                                  "ward-critical"
                                                  (NodeKind.Callout(
                                                      { Defaults.callout with
                                                          Heading = Some(TextSource.Literal "Ward at capacity")
                                                          Body =
                                                              TextSource.Literal
                                                                  "Escalate admissions to the on-call manager." }
                                                  ))
                                                  None with
                                                Style =
                                                    Some
                                                        { defaultStyle with
                                                            Tone = ToneVariant.Critical } } } ]
                                  Default =
                                      node
                                          "ward-steady"
                                          (NodeKind.Markdown(
                                              { Defaults.markdown with
                                                  Text = TextSource.Literal "Occupancy within normal range." }
                                          ))
                                          None }
                          ))
                          None ] }
        ))
        None

/// Phase 1122 — the motivating document for `autoAdvanceMs`: a carousel. Three
/// panels over one index key, advancing every five seconds.
///
/// Exactly ONE new member is set, and that is the point — the `switchBasic`
/// fixture beside it declares none, so the pair proves the omit-at-`None`
/// polarity in both directions: this one carries the key, that one comes back
/// byte-unchanged without it.
///
/// The fact declared here is not available to the host any other way. Every
/// other half of a carousel is already composable — the stage is a `Box`, the
/// panels are the cases, the position is the bound key, the arrows and dots are
/// ordinary controls writing that key — and nothing in any arrangement of those
/// says a timer exists.
///
/// Note what the fixture does NOT carry, because each absence is the charter's
/// ruling rather than an oversight: no gesture, no threshold, no pause policy,
/// no transition name, and no `motion` (which is host-only, §9, and could not
/// ride here even if the document declared one).
[<NodeFixture "Meta/Switch (Phase 1122 — an auto-advancing carousel: `autoAdvanceMs` over an index key)">]
let switchAutoAdvance: Node<obj> =
    node
        "switch-carousel-1"
        (NodeKind.Switch
            { Defaults.switch with
                On = Binding.State("slide", None)
                AutoAdvanceMs = Some 5000
                Cases =
                    [ { Match = Some "one"
                        When = None
                        Child =
                          node
                              "switch-carousel-panel-one"
                              (NodeKind.Markdown(
                                  { Defaults.markdown with
                                      Text = TextSource.Literal "Built for the long term" }
                              ))
                              None }
                      { Match = Some "two"
                        When = None
                        Child =
                          node
                              "switch-carousel-panel-two"
                              (NodeKind.Markdown(
                                  { Defaults.markdown with
                                      Text = TextSource.Literal "Typed all the way down" }
                              ))
                              None }
                      { Match = Some "three"
                        When = None
                        Child =
                          node
                              "switch-carousel-panel-three"
                              (NodeKind.Markdown(
                                  { Defaults.markdown with
                                      Text = TextSource.Literal "One wire, many hosts" }
                              ))
                              None } ]
                Default =
                    node
                        "switch-carousel-default"
                        (NodeKind.Markdown(
                            { Defaults.markdown with
                                Text = TextSource.Literal "Built for the long term" }
                        ))
                        None })
        None

/// Fuaran-UI Phase 1535 — the WIRE-NEUTRAL half of H-42, made checkable.
///
/// A `Switch` whose `on` is a `Binding.Transform` yielding exactly one cell: the
/// one wire spelling of "count > 3 ⇒ 'busy'". Before 1535 both F# renderers
/// resolved `on` through the generic `tryResolve`, whose `Transform` arm is
/// row-only — it evaluates to a `Row seq` and `unbox`es that at `string`, which
/// threw on .NET and silently rendered the rows array under Fable, so the switch
/// fell through to `Default` either way with nothing anywhere saying why.
///
/// The pipeline is the canonical scalar terminal the Phase-632 rule names: a
/// global `groupBy [] [count]`, then a `derive` folding the count into the branch
/// label, then a `project` to that one column. Nothing here is new vocabulary —
/// what the fixture pins is that an EXISTING document renders what its author
/// meant.
[<NodeFixture "Meta/Switch (Phase 1535 — a computed selector: a Transform yielding one cell, read through the scalar path)">]
let switchOnTransformScalar: Node<obj> =
    let source =
        Fuaran.Core.Embedded
            { Schema = [ Fuaran.Core.Field.create "id" Fuaran.Core.StringType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs "id" (Fuaran.Core.Vector.ofList [ "a"; "b"; "c"; "d" ]) Fuaran.Core.AllValid ] }

    node
        "switch-on-transform-scalar"
        (NodeKind.Switch
            { Defaults.switch with
                On =
                    Binding.Transform(
                        TransformSource.Data source,
                        [ Fuaran.Compute.GroupBy(
                              [],
                              [ { Name = "n"
                                  Fn = Fuaran.Core.AggFn.Count
                                  Of = "id"
                                  Weight = None } ]
                          )
                          Fuaran.Compute.Derive(
                              "label",
                              Fuaran.Compute.Case(
                                  [ Fuaran.Compute.Binary(
                                        Fuaran.Compute.Gt,
                                        Fuaran.Compute.Col "n",
                                        Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Int 3)
                                    ),
                                    Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Str "busy") ],
                                  Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Str "quiet")
                              )
                          )
                          Fuaran.Compute.Project [ "label", "label" ] ],
                        None
                    )
                Cases =
                    [ { Match = Some "busy"
                        When = None
                        Child =
                          node
                              "switch-scalar-busy"
                              (NodeKind.Markdown(
                                  { Defaults.markdown with
                                      Text = TextSource.Literal "Plenty of rows" }
                              ))
                              None }
                      { Match = Some "quiet"
                        When = None
                        Child =
                          node
                              "switch-scalar-quiet"
                              (NodeKind.Markdown(
                                  { Defaults.markdown with
                                      Text = TextSource.Literal "Not many rows" }
                              ))
                              None } ]
                Default =
                    node
                        "switch-scalar-default"
                        (NodeKind.Markdown(
                            { Defaults.markdown with
                                Text = TextSource.Literal "Could not tell" }
                        ))
                        None })
        None

/// Fuaran-UI Phase 1535 — the PREDICATE case.
///
/// `when` selects a branch by evaluating a `Binding<bool>` rather than by
/// comparing the switch's `on` selector against a literal, which is what makes
/// "show the badge when the grid has rows" authorable at all. First-match-wins is
/// unchanged and the two kinds of case interleave in ONE ordered list — the
/// fixture deliberately MIXES them, because a corpus carrying only the pure
/// predicate form would let a host that evaluates every predicate before any
/// match pass.
///
/// The first case's predicate is a bare `State` bool; the second is an `Expr`
/// over a State param (Phase 1534). Both spellings ride the same slot, which is
/// the point of routing `when` through the ordinary binding decoder rather than
/// giving it a vocabulary of its own.
[<NodeFixture "Meta/Switch (Phase 1535 — predicate cases: a State bool and an Expr, MIXED with a match case in one ordered list)">]
let switchPredicate: Node<obj> =
    node
        "switch-predicate"
        (NodeKind.Switch
            { Defaults.switch with
                On = Binding.State("view", None)
                Cases =
                    [ { Match = None
                        When = Some(Binding.State("cart.empty", None))
                        Child =
                          node
                              "switch-predicate-empty"
                              (NodeKind.Markdown(
                                  { Defaults.markdown with
                                      Text = TextSource.Literal "Your basket is empty" }
                              ))
                              None }
                      { Match = None
                        When =
                          Some(
                              Binding.Expr(
                                  Fuaran.Compute.Binary(
                                      Fuaran.Compute.Gt,
                                      Fuaran.Compute.ColExpr.Param "itemCount",
                                      Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Int 3)
                                  ),
                                  Some
                                      [ { From = Binding.State("cart.itemCount", None)
                                          Name = "itemCount"
                                          Field = None } ]
                              )
                          )
                        Child =
                          node
                              "switch-predicate-many"
                              (NodeKind.Markdown(
                                  { Defaults.markdown with
                                      Text = TextSource.Literal "Plenty in your basket" }
                              ))
                              None }
                      { Match = Some "summary"
                        When = None
                        Child =
                          node
                              "switch-predicate-summary"
                              (NodeKind.Markdown(
                                  { Defaults.markdown with
                                      Text = TextSource.Literal "Summary view" }
                              ))
                              None } ]
                Default =
                    node
                        "switch-predicate-default"
                        (NodeKind.Markdown(
                            { Defaults.markdown with
                                Text = TextSource.Literal "A few things in your basket" }
                        ))
                        None })
        None

/// Fuaran-UI Phase 1535 — a switch selected ENTIRELY by predicate, carrying no
/// selector at all.
///
/// This is the shape that makes `when` more than sugar: the branch is chosen by
/// evaluating bindings, so there is no state key for anything to write and
/// nothing for FUARAN103 to report as unwritable. The wire carries
/// `"stateKey":""` because the F# selector is a total `Binding` and the empty
/// State key is its canonical "no selector" spelling — which is exactly what
/// FUARAN083 reports on a MATCH switch and deliberately does not report here.
[<NodeFixture "Meta/Switch (Phase 1535 — selected entirely by predicate: no selector, nothing to write)">]
let switchPredicateOnly: Node<obj> =
    node
        "switch-predicate-only"
        (NodeKind.Switch
            { Defaults.switch with
                On = Binding.State("", None)
                Cases =
                    [ { Match = None
                        When = Some(Binding.State("form.valid", None))
                        Child =
                          node
                              "switch-predicate-only-ready"
                              (NodeKind.Markdown(
                                  { Defaults.markdown with
                                      Text = TextSource.Literal "Ready to send" }
                              ))
                              None } ]
                Default =
                    node
                        "switch-predicate-only-default"
                        (NodeKind.Markdown(
                            { Defaults.markdown with
                                Text = TextSource.Literal "Fill in the form to continue" }
                        ))
                        None })
        None

/// Fuaran-UI Phase 1535 — CONDITIONAL PRESENCE on the node envelope.
///
/// `visible` removes a node from the output on a resolved `false`: no element,
/// no placeholder, no `aria-hidden`, nothing in the layout and nothing in the
/// accessibility tree. It is deliberately NOT `accessibility.hidden`, which is
/// `aria-hidden` over a node that IS drawn — and the fixture carries BOTH on
/// sibling nodes, so a host that conflated them fails on the pair rather than on
/// an argument.
///
/// The three predicate spellings a host has to get right are each here: a bare
/// `State` bool (the ordinary case), an `Expr` over a param (the computed one),
/// and a `State` key with no writer anywhere in the tree — the last is the
/// UNRESOLVED case, and the rule it pins is that it RENDERS. A missing source
/// silently hiding content is the one failure a reader cannot see, cannot report
/// and cannot work around.
[<NodeFixture "Node envelope (Phase 1535 — visible: removal from flow, three predicate spellings, beside an aria-hidden sibling)">]
let nodeVisible: Node<obj> =
    let visibleNode (id: string) (text: string) (predicate: Binding<bool>) : Node<obj> =
        { node
              id
              (NodeKind.Markdown(
                  { Defaults.markdown with
                      Text = TextSource.Literal text }
              ))
              None with
            Visible = Some predicate }

    node
        "node-visible"
        (NodeKind.Box(
            { Defaults.box with
                Children =
                    [ visibleNode
                          "visible-state-flag"
                          "Shown while the flag is set"
                          (Binding.State("banner.shown", None))
                      visibleNode
                          "visible-computed"
                          "Shown once the basket has more than three things in it"
                          (Binding.Expr(
                              Fuaran.Compute.Binary(
                                  Fuaran.Compute.Gt,
                                  Fuaran.Compute.ColExpr.Param "itemCount",
                                  Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Int 3)
                              ),
                              Some
                                  [ { From = Binding.State("cart.itemCount", None)
                                      Name = "itemCount"
                                      Field = None } ]
                          ))
                      // The DEFAULT-VISIBLE spelling, and the reason it is spelled
                      // rather than assumed: `visible` is an ordinary `Binding<bool>`
                      // and follows the shared `Binding.State` rule, under which a
                      // key nothing has written resolves to the slot default —
                      // `false` for a bool, which HIDES. An author who means
                      // "visible unless something says otherwise" declares the
                      // default, exactly as `Modal.open` and `Disclosure.open`
                      // already require. FUARAN148 reports the shape that omits it.
                      visibleNode
                          "visible-until-dismissed"
                          "Shown until the reader dismisses it"
                          (Binding.State("banner.dismissed", Some true))
                      // GENUINELY unresolved: a query result the host has not
                      // furnished. The rule this pins is that the node RENDERS —
                      // absence of a verdict is not a `false`.
                      visibleNode
                          "visible-unresolved"
                          "Rendered, because nothing could say whether to hide it"
                          (Binding.Query("flags.betaEnabled", (fun (o: obj) -> unbox<bool> o), None))
                      // The CONTRAST, on a sibling rather than in prose: `hidden` is
                      // `aria-hidden` over a node that is drawn and occupies layout.
                      node
                          "aria-hidden-decoration"
                          (NodeKind.Markdown(
                              { Defaults.markdown with
                                  Text = TextSource.Literal "*" }
                          ))
                          (Some
                              { Defaults.Accessibility.empty with
                                  Hidden = Some(Binding.Static(Some true)) }) ] }
        ))
        None

[<NodeFixture "Switch (view state → details/summary cases + info default)">]
let switchBasic: Node<obj> =
    node
        "switch-1"
        (NodeKind.Switch
            { Defaults.switch with
                On = Binding.State("view", None)
                Cases =
                    [ { Match = Some "details"
                        When = None
                        Child =
                          node
                              "switch-details"
                              (NodeKind.Markdown(
                                  { Defaults.markdown with
                                      Text = TextSource.Literal "Details view" }
                              ))
                              None }
                      { Match = Some "summary"
                        When = None
                        Child =
                          node
                              "switch-summary"
                              (NodeKind.Markdown(
                                  { Defaults.markdown with
                                      Text = TextSource.Literal "Summary view" }
                              ))
                              None } ]
                Default =
                    node
                        "switch-default"
                        (NodeKind.Callout(
                            { Defaults.callout with
                                Heading = Some(TextSource.Literal "Pick a view")
                                Body = TextSource.Literal "No view selected" }
                        ))
                        None })
        None

// Fragment fixtures. `fragmentDecl` carries a labelled body
// (Markdown so the round-trip exercises a leaf inside the body too);
// `fragmentRef` carries only the target name (the body lives at the
// decl site, not duplicated on the wire).
[<NodeFixture "FragmentDecl (named template with Markdown body)">]
let fragmentDecl: Node<obj> =
    node
        "frag-decl-1"
        (NodeKind.FragmentDecl
            // `Holes` and `Effect` stay where `Defaults.fragmentDecl` has them —
            // the zero-holes / pure-deterministic shape, so both keys stay off
            // the wire.
            { Defaults.fragmentDecl with
                Name = "card-template"
                Body =
                    node
                        "frag-body"
                        (NodeKind.Markdown(
                            { Defaults.markdown with
                                Text = TextSource.Literal "Template body" }
                        ))
                        None })
        None

[<NodeFixture "FragmentRef (name-only wire shape)">]
let fragmentRef: Node<obj> =
    node
        "frag-ref-1"
        (NodeKind.FragmentRef
            { Defaults.fragmentRef with
                Name = "card-template"
                // `None` ≡ the old empty Map — the key stays off the wire.
                Args = None })
        None

// Parameterised-fragment fixtures (Phase 180). The decl exercises every hole
// shape (a defaulted value hole, a bounded value hole, a slot with a kind
// constraint, a bounded Repeat) plus a non-pure effect class; the ref binds a
// value scalar + a slot subtree. These are additive — the two fixed-body
// fixtures above stay byte-identical (zero holes / zero args ⇒ fields omitted).
[<NodeFixture "FragmentDecl (parameterised — value/slot/repeat holes + effect class)">]
let fragmentDeclParam: Node<obj> =
    node
        "frag-decl-param"
        (NodeKind.FragmentDecl
            { Defaults.fragmentDecl with
                Name = "stat-card"
                Body =
                    node
                        "param-body"
                        (NodeKind.Markdown(
                            { Defaults.markdown with
                                Text = TextSource.Literal "Parameterised body" }
                        ))
                        None
                Holes =
                    [ HoleDecl.Value("title", HoleValueSpace.StringLen(1, 40), Some(Scalar.Str "Untitled"))
                      HoleDecl.Value("count", HoleValueSpace.IntRange(0, 100), None)
                      HoleDecl.Slot("content", Some "Display")
                      HoleDecl.Repeat("rows", HoleValueSpace.IntRange(1, 12)) ]
                Effect =
                    { HostEffect = HostEffect.ReadsHost
                      Determinism = DeterminismSource.Clock } })
        None

[<NodeFixture "FragmentRef (parameterised — value + slot args)">]
let fragmentRefArgs: Node<obj> =
    node
        "frag-ref-args"
        (NodeKind.FragmentRef
            { Defaults.fragmentRef with
                Name = "stat-card"
                Args =
                    Some(
                        Map.ofList
                            [ "count", FragmentArg.Int 7
                              "content",
                              FragmentArg.SlotArg(
                                  node
                                      "slot-tree"
                                      (NodeKind.Markdown(
                                          { Defaults.markdown with
                                              Text = TextSource.Literal "Bound slot" }
                                      ))
                                      None
                              ) ]
                    ) })
        None

// Mount fixtures (Phase 265, §4o — the isolation/embedding boundary).
// `mountMinimal` is the default-deny, out-only, zero-input degenerate shape
// (empty capabilities → the explicit `[]` default-deny posture on the wire, no
// `inputs`, no `messageShape`); `mountFull` exercises a capability list, a
// declared TwoWay channel + message shape, and both a value + slot input
// (reusing the FragmentArg encoding). `onBubble` is a closure → the
// `"<closure>"` sentinel on the wire; the guest interior is a scope reference,
// never an inlined tree.
[<NodeFixture "Mount (§4o — out-only, default-deny, zero-input degenerate)">]
let mountMinimal: Node<obj> =
    node
        "mount-1"
        (NodeKind.Mount
            { ScopeId = "guest-sidebar"
              // `None` ≡ the old empty Map — the key stays off the wire.
              Inputs = None
              Channel =
                { Direction = ChannelDirection.OutOnly
                  MessageShape = None }
              // `Some` — keeps the `"onBubble":"<closure>"` sentinel on the wire.
              OnBubble = Some(fun _ -> Action.Chain [])
              Capabilities = [] })
        None

/// Phase 2328 — `onBubble` is OPTIONAL in the IDL, so a Mount with no bubble
/// handler carries no `onBubble` member at all. A host that always writes the
/// sentinel emits a second form for one meaning (fuaran#2298, #2315).
[<NodeFixture "Mount (§4o — onBubble OMITTED: no bubble handler declared)">]
let mountNoBubble: Node<obj> =
    node
        "mount-no-onbubble"
        (NodeKind.Mount
            { ScopeId = "guest-sidebar"
              Inputs = None
              Channel =
                { Direction = ChannelDirection.OutOnly
                  MessageShape = None }
              OnBubble = None
              Capabilities = [] })
        None

[<NodeFixture "Mount (§4o — capabilities + TwoWay message shape + value/slot inputs)">]
let mountFull: Node<obj> =
    node
        "mount-2"
        (NodeKind.Mount
            { ScopeId = "guest-metrics"
              Inputs =
                Some(
                    Map.ofList
                        [ "title", FragmentArg.Str "Metrics"
                          "seed",
                          FragmentArg.SlotArg(
                              node
                                  "seed-tree"
                                  (NodeKind.Markdown(
                                      { Defaults.markdown with
                                          Text = TextSource.Literal "Initial guest state" }
                                  ))
                                  None
                          ) ]
                )
              Channel =
                { Direction = ChannelDirection.TwoWay
                  MessageShape = Some "MetricsMsg" }
              OnBubble = Some(fun _ -> Action.Chain [])
              Capabilities = [ "notify"; "call:reports.*" ] })
        None

[<NodeFixture "Composite (Dashboard ⊃ Card ⊃ Metric + Stack)">]
let composite: Node<obj> =
    node
        "composite-root"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Auto
                Role = BoxRole.Section
                Children =
                    [ node
                          "composite-card"
                          (NodeKind.Box(
                              { Defaults.box with
                                  Role = BoxRole.Section
                                  Heading = Some(TextSource.Literal "Composite")
                                  Children = [ withId "metric-2" metric; labelValueRow ] }
                          ))
                          None
                      stack ] }
        ))
        None

// ─── TreeOp fixtures (10 cases) ─────────────────────────────────────────

[<OpFixture "EditNode">]
let opEditNode: TreeOp<obj> =
    TreeOp.EditNode(
        NodeId "metric-1",
        NodeKind.Markdown(
            { Defaults.markdown with
                Text = TextSource.Literal "Edited" }
        )
    )

[<OpFixture "UpdateProp">]
let opUpdateProp: TreeOp<obj> =
    TreeOp.UpdateProp(NodeId "metric-1", "Label", PropValue.Wire(JStr "Updated revenue"))

[<OpFixture "ReplaceBinding">]
let opReplaceBinding: TreeOp<obj> =
    TreeOp.ReplaceBinding(NodeId "metric-1", "Value", Binding.Static(Some(box 99.5)))

[<OpFixture "UpdateStyle">]
let opUpdateStyle: TreeOp<obj> =
    TreeOp.UpdateStyle(
        NodeId "metric-1",
        { Defaults.style with
            Tone = ToneVariant.Success
            Weight = StyleWeight.Spacious
            Emphasis = Emphasis.Loud }
    )

/// Phase 1472 — the `direction` slot on the SECOND decoder arm. `UpdateStyle`
/// reaches `SemanticStyle` through a path of its own in every host, so the
/// node-envelope vectors say nothing about it; the accept side is pinned here
/// beside the two op-arm rejects.
[<OpFixture "UpdateStyle (Phase 1472 Direction=Ltr, the only style member)">]
let opUpdateStyleDirection: TreeOp<obj> =
    TreeOp.UpdateStyle(
        NodeId "metric-1",
        { Defaults.style with
            Direction = TextDirection.Ltr }
    )

/// Phase 147 — an `UpdateStyle` op whose `SemanticStyle` carries a non-default
/// `Role` / `Voice`, exercising the optional-emit wire path at the op level.
[<OpFixture "UpdateStyle (Phase 147 Role=Eyebrow + Voice=Structural)">]
let opUpdateStyleRoleVoice: TreeOp<obj> =
    TreeOp.UpdateStyle(
        NodeId "metric-1",
        { Defaults.style with
            Role = StyleRole.Eyebrow
            Voice = FontVoice.Structural }
    )

/// Phase 3158 — `UpdateStyle` setting `Appearance` and `SurfaceRole`.
[<OpFixture "UpdateStyle (Phase 3158 appearance + surface)">]
let opUpdateStyleAppearanceSurface: TreeOp<obj> =
    TreeOp.UpdateStyle(
        NodeId "metric-1",
        { Defaults.style with
            Appearance = Appearance.Subtle
            Surface = SurfaceRole.Chrome }
    )

/// Phase 2291 — the field-level style edit: only the fields it sets are on the
/// wire, and every other style field of the target is left as it is.
[<OpFixture "PatchStyle">]
let opPatchStyle: TreeOp<obj> =
    TreeOp.PatchStyle(
        NodeId "metric-1",
        { StyleDelta.empty with
            Tone = Some ToneVariant.Success
            Voice = Some FontVoice.Display }
    )

/// Phase 2291 — a DEFAULT token in a patch is an edit, not an omission: setting
/// `tone` back to `Default` is written explicitly, which is the one place the
/// omitted-when-default rule (§3.6) does not apply.
[<OpFixture "PatchStyle (Phase 2291 tone=Default is an edit, not an omission)">]
let opPatchStyleDefaultToken: TreeOp<obj> =
    TreeOp.PatchStyle(
        NodeId "metric-1",
        { StyleDelta.empty with
            Tone = Some ToneVariant.Default }
    )

/// Phase 2302 — `direction: auto` on the patch arm. `auto` is the style record's
/// omitted default, so no node fixture can carry it; on `StyleDelta` the member is
/// optional rather than omit-default, so a patch back to `auto` is written and
/// this is the one document in the corpus that spells the token.
[<OpFixture "PatchStyle (Phase 2302 direction=auto)">]
let opPatchStyleDirectionAuto: TreeOp<obj> =
    TreeOp.PatchStyle(
        NodeId "metric-1",
        { StyleDelta.empty with
            Direction = Some TextDirection.Auto }
    )

/// Phase 2527 — the accessibility trait edit: the whole record, in the same
/// member order the node envelope's `accessibility` slot writes.
[<OpFixture "UpdateAccessibility">]
let opUpdateAccessibility: TreeOp<obj> =
    TreeOp.UpdateAccessibility(
        NodeId "metric-1",
        { Defaults.Accessibility.empty with
            Label = Some(Binding.Static(Some "Revenue, this quarter"))
            DescribedBy = Some "metric-1-help"
            Role = Some AriaRole.Status
            LiveRegion = Some LiveRegionKind.Polite }
    )

/// Phase 2527 — a record setting no field is on the wire as `{}`: the edit that
/// removes the trait, since the absent slot has no other spelling on this op.
[<OpFixture "UpdateAccessibility (Phase 2527 empty record removes the trait)">]
let opUpdateAccessibilityEmpty: TreeOp<obj> =
    TreeOp.UpdateAccessibility(NodeId "metric-1", Defaults.Accessibility.empty)

/// Phase 2527 — the tooltip trait edit. A literal hint is the bare string, the
/// canonical form the node envelope's `tooltip` slot writes.
[<OpFixture "UpdateTooltip">]
let opUpdateTooltip: TreeOp<obj> =
    TreeOp.UpdateTooltip(NodeId "metric-1", Some(TextSource.Literal "Updated nightly."))

/// Phase 2527 — a non-literal `TextSource` rides the same member.
[<OpFixture "UpdateTooltip (Phase 2527 i18n)">]
let opUpdateTooltipI18n: TreeOp<obj> =
    TreeOp.UpdateTooltip(NodeId "metric-1", Some(TextSource.I18n("metric.help", Map.empty)))

/// Phase 2527 — an absent `tooltip` member is the edit that clears the trait.
[<OpFixture "UpdateTooltip (Phase 2527 absent member clears the trait)">]
let opUpdateTooltipClear: TreeOp<obj> =
    TreeOp.UpdateTooltip(NodeId "metric-1", None)

/// Phase 2537 — streamed text delta appended to a `Text` or `Markdown` node.
[<OpFixture "AppendText">]
let opAppendText: TreeOp<obj> = TreeOp.AppendText(NodeId "reply-1", " world")

/// Phase 2537 — an empty delta is legal on the wire and a no-op on a valid target.
[<OpFixture "AppendText (Phase 2537 empty delta)">]
let opAppendTextEmpty: TreeOp<obj> = TreeOp.AppendText(NodeId "reply-1", "")

/// Phase 2537 — a delta carrying line breaks and Unicode text.
[<OpFixture "AppendText (Phase 2537 multiline unicode)">]
let opAppendTextUnicode: TreeOp<obj> =
    TreeOp.AppendText(NodeId "reply-1", "\n— café ✓")

/// Phase 2291 — every member at once, pinning the alphabetical member order
/// and `direction`'s lower-case token on this arm.
[<OpFixture "PatchStyle (Phase 2291 all six members)">]
let opPatchStyleAllMembers: TreeOp<obj> =
    TreeOp.PatchStyle(
        NodeId "metric-1",
        { StyleDelta.empty with
            Direction = Some TextDirection.Rtl
            Emphasis = Some Emphasis.Quiet
            Role = Some StyleRole.Caption
            Tone = Some ToneVariant.Info
            Voice = Some FontVoice.Structural
            Weight = Some StyleWeight.Compact }
    )

/// Phase 3158 — `PatchStyle` setting `appearance` and `surface`.
[<OpFixture "PatchStyle (Phase 3158 appearance + surface)">]
let opPatchStyleAppearanceSurface: TreeOp<obj> =
    TreeOp.PatchStyle(
        NodeId "metric-1",
        { StyleDelta.empty with
            Appearance = Some Appearance.Solid
            Surface = Some SurfaceRole.Overlay }
    )

/// Phase 3158 — setting `appearance` / `surface` back to `Auto` in a `PatchStyle`
/// is an explicit edit, not omitted.
[<OpFixture "PatchStyle (Phase 3158 appearance=Auto + surface=Auto)">]
let opPatchStyleAppearanceSurfaceAuto: TreeOp<obj> =
    TreeOp.PatchStyle(
        NodeId "metric-1",
        { StyleDelta.empty with
            Appearance = Some Appearance.Auto
            Surface = Some SurfaceRole.Auto }
    )

/// Phase 3158 — all eight `StyleDelta` members at once in alphabetical wire order.
[<OpFixture "PatchStyle (Phase 3158 all eight members)">]
let opPatchStyleAllEightMembers: TreeOp<obj> =
    TreeOp.PatchStyle(
        NodeId "metric-1",
        { Appearance = Some Appearance.Outline
          Direction = Some TextDirection.Rtl
          Emphasis = Some Emphasis.Quiet
          Role = Some StyleRole.Caption
          Surface = Some SurfaceRole.Region
          Tone = Some ToneVariant.Info
          Voice = Some FontVoice.Structural
          Weight = Some StyleWeight.Compact }
    )

[<OpFixture "UpdateState">]
let opUpdateState: TreeOp<obj> =
    TreeOp.UpdateState(
        NodeId "metric-1",
        { OnLoading = Some skeleton
          OnEmpty = None
          OnError = None }
    )

[<OpFixture "InsertChild">]
let opInsertChild: TreeOp<obj> = TreeOp.InsertChild(NodeId "dash-empty", metric)

[<OpFixture "RemoveNode">]
let opRemoveNode: TreeOp<obj> = TreeOp.RemoveNode(NodeId "metric-1")

[<OpFixture "MoveNode">]
let opMoveNode: TreeOp<obj> = TreeOp.MoveNode(NodeId "metric-1", NodeId "card-1")

[<OpFixture "ReorderChildren">]
let opReorderChildren: TreeOp<obj> =
    TreeOp.ReorderChildren(NodeId "stack-1", [ NodeId "markdown-1"; NodeId "metric-1" ])

[<OpFixture "Batch">]
let opBatch: TreeOp<obj> = TreeOp.Batch [ opUpdateStyle; opRemoveNode ]

// ─── Nested-path UpdateProp fixtures (Phase 364 — WIRE_FORMAT.md §3.4) ────
//
// Six primitive-valued round-trips + one OBJECT-valued round-trip + three
// canonical apply-rejects. The `value` payload is a structured JSON position
// (rule 12): an object-valued `UpdateProp.value` (a `$type` object such as a
// `TextSource`) round-trips byte-identically — the object-valued fixture
// pins exactly the class the pre-`PropValue` encoder collapsed to
// `"<opaque>"`. Targets (`grid-1` / `chart-1` / `form-1` / `tabs-1`) live in
// the apply-parity base tree, so each fixture's apply outcome is also pinned
// cross-pipeline by the Phase 192 golden — the three reject fixtures land
// there as ERR:PositionOutOfRange / ERR:FieldNotFound / ERR:PathInvalid.

[<OpFixture "UpdateProp-nested-column0-label">]
let opUpdatePropNestedColumn0Label: TreeOp<obj> =
    TreeOp.UpdateProp(NodeId "grid-1", "Columns[0].Label", PropValue.Wire(JStr "Channel name"))

[<OpFixture "UpdateProp-nested-column1-label">]
let opUpdatePropNestedColumn1Label: TreeOp<obj> =
    TreeOp.UpdateProp(NodeId "grid-1", "Columns[1].Label", PropValue.Wire(JStr "Spend (GBP)"))

[<OpFixture "UpdateProp-nested-yfield0">]
let opUpdatePropNestedYField0: TreeOp<obj> =
    TreeOp.UpdateProp(NodeId "chart-1", "YFields[0]", PropValue.Wire(JStr "sales"))

[<OpFixture "UpdateProp-nested-yfield1">]
let opUpdatePropNestedYField1: TreeOp<obj> =
    TreeOp.UpdateProp(NodeId "chart-1", "YFields[1]", PropValue.Wire(JStr "profit"))

[<OpFixture "UpdateProp-nested-field0-required">]
let opUpdatePropNestedField0Required: TreeOp<obj> =
    TreeOp.UpdateProp(NodeId "form-1", "Fields[0].Required", PropValue.Wire(JBool true))

[<OpFixture "UpdateProp-nested-field1-required">]
let opUpdatePropNestedField1Required: TreeOp<obj> =
    TreeOp.UpdateProp(NodeId "form-1", "Fields[1].Required", PropValue.Wire(JBool false))

/// Object-valued nested UpdateProp (rule 12): a `CellFormat` `$type` object
/// as the value — the class the pre-`PropValue` encoder collapsed to
/// `"<opaque>"` on re-encode. Byte-stable round-trip AND a clean apply
/// (grid-1's `Columns[0].Format` takes a `CellFormat`) are the pinned claims.
[<OpFixture "UpdateProp-nested-object-value">]
let opUpdatePropNestedObjectValue: TreeOp<obj> =
    TreeOp.UpdateProp(
        NodeId "grid-1",
        "Columns[0].Format",
        PropValue.Wire(JObj [ "$type", JStr "Currency"; "code", JStr "GBP" ])
    )

[<OpFixture "UpdateProp-nested-badindex">]
let opUpdatePropNestedBadIndex: TreeOp<obj> =
    TreeOp.UpdateProp(NodeId "grid-1", "Columns[9].Label", PropValue.Wire(JStr "Out of range"))

[<OpFixture "UpdateProp-nested-badfield">]
let opUpdatePropNestedBadField: TreeOp<obj> =
    TreeOp.UpdateProp(NodeId "grid-1", "Columns[0].Nope", PropValue.Wire(JStr "No such sub-field"))

[<OpFixture "UpdateProp-nested-malformed">]
let opUpdatePropNestedMalformed: TreeOp<obj> =
    TreeOp.UpdateProp(NodeId "grid-1", "Columns[x].Label", PropValue.Wire(JStr "Bad index literal"))

// ─── Binding.Local fixture ───────────────────────────────────
//
// Form whose single Text field is bound to a `Binding.Local` carrying:
//   - InitialFrom = State "salary" default 50000.0
//   - FlushOn = OnBlur
//   - OnCommit = a closure returning a placeholder Action.Chain []
//   - Format = Some <closure>
//   - Parse = <closure>
//
// The encoder writes Format / Parse / OnCommit as <closure> sentinels,
// the decoder rebuilds Format = None / Parse = placeholder-error / OnCommit
// returning the sentinel. The round-trip stays clean because re-encoding
// the decoded shape produces the same <closure> sentinel string in each
// slot.

[<NodeFixture "Input/Form (Local-bound text, OnBlur)">]
let formLocalText: Node<obj> =
    let localFloat: Binding<string> =
        Binding.Local(
            LocalFlushTrigger.OnBlur,
            (fun (s: string) -> s),
            Binding.State("salary", Some ""),
            Some(fun _ -> box (Action.Chain []: Action<obj>)),
            (fun (raw: string) -> Ok raw),
            None,
            None
        )

    let textField: FormField<obj> =
        { Defaults.formField with
            Id = "salary-input"
            Label = TextSource.Literal "Salary"
            Kind =
                FormFieldKind.Text(
                    (Some localFloat |> Option.map FieldValue.ofText),
                    Some(FieldChange.ofText (fun _ -> placeholderChain))
                ) }

    node
        "form-local-1"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ textField ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

// Form whose single Text field uses `Binding.Local` with FlushOn =
// OnDebounce 250 — exercises the payload-carrying flush trigger.
[<NodeFixture "Input/Form (Local-bound text, OnDebounce 250)">]
let formLocalDebounce: Node<obj> =
    let localDebounce: Binding<string> =
        Binding.Local(
            LocalFlushTrigger.OnDebounce 250,
            id,
            Binding.Static(Some "draft@example.com"),
            Some(fun _ -> box (Action.Chain []: Action<obj>)),
            (fun raw -> Ok raw),
            None,
            None
        )

    let textField: FormField<obj> =
        { Defaults.formField with
            Id = "email-input"
            Label = TextSource.Literal "Email"
            Kind =
                FormFieldKind.Text(
                    (Some localDebounce |> Option.map FieldValue.ofText),
                    Some(FieldChange.ofText (fun _ -> placeholderChain))
                )
            Required = true }

    node
        "form-local-debounce"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ textField ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

// Fuaran-UI Phase 1538 — the DECLARED local buffer: the same case with nothing
// host-only left in it. `codec` says how the buffered number is rendered and
// read back, `commitTo` says where the flush writes, and `onCommit` is absent
// (the two are mutually exclusive on the wire). Compare with the two fixtures
// above, whose three `"<closure>"` sentinels are the hole this closes: this one
// decodes on every host to a buffer that round-trips a value and commits it.
[<NodeFixture "Input/Form (Fuaran-UI Phase 1538 — a DECLARED Local: codec + commitTo, no closure)">]
let formLocalDeclared: Node<obj> =
    let localDeclared: Binding<float> =
        Binding.Local(
            LocalFlushTrigger.OnBlur,
            (fun (v: float) -> Fuaran.UI.HostPrelude.LocalCodec.numberText (Some 2) (box v)),
            Binding.State("order.unitPrice", Some 0.0),
            None,
            (fun (raw: string) ->
                match Fuaran.UI.HostPrelude.LocalCodec.tryNumberText raw with
                | Some f -> Ok f
                | None -> Error raw),
            Some(Format.Number(Some 2)),
            Some "order.unitPrice"
        )

    let priceField: FormField<obj> =
        { Defaults.formField with
            Id = "unit-price"
            Label = TextSource.Literal "Unit price"
            Kind = FormFieldKind.Number((Some localDeclared |> Option.map FieldValue.ofNumber), None) }

    node
        "form-local-declared"
        (NodeKind.Form(
            { Defaults.form with
                Fields = [ priceField ]
                OnSubmit = placeholderChain
                SubmitLabel = TextSource.Literal "Save" }
        ))
        None

// Phase 1647 — the registered op set carries an `Action`.
//
// This binding replaces `opUpdatePropCommitLocal`, which was dead AND false: it
// was referenced by nothing (never added to `allOps`, so it reached no fixture
// and no host), and its comment claimed to encode "a button whose OnClick =
// Action.CommitLocal, the Action surfacing via the canonical ButtonSpec.OnClick
// path" while the value beneath it was a bare `UpdateStyle` carrying a tone and
// no action at all. A fixture nobody runs cannot be wrong about the wire; a
// fixture nobody runs whose COMMENT is wrong about the wire teaches the next
// reader something untrue, which is worse.
//
// So: an `EditNode` whose replacement node is a Button carrying a real
// `Action.CommitLocal`, REGISTERED below. It closes a genuine gap — every op in
// `allOps` moved styles, props, bindings, state or tree shape, and none carried
// an Action, so the op codec's Action arm was pinned by node fixtures only and
// never across an op boundary on any host.
[<OpFixture "EditNode-action-commitlocal">]
let opEditNodeCommitLocal: TreeOp<obj> =
    TreeOp.EditNode(
        NodeId "btn-apply",
        NodeKind.Button(
            { Defaults.button with
                Label = TextSource.Literal "Apply"
                OnClick = Some(Action.CommitLocal "salary-input") }
        )
    )

// Binding.Format (Phase 102) — a Stack of Markdown nodes whose Text is a
// `TextSource.Bound(Binding.Format(...))`, exercising every Format case
// (Number / Currency / Percent / Date / RelativeTime) and both LocaleSource
// variants (Explicit + Ambient) across locales. The numeric source is a
// `Binding.Static` so the round-trip is fully faithful.
[<NodeFixture "Binding.Format (number/currency/percent/date/relativeTime across locales)">]
let formatBindings: Node<obj> =
    let md (id: string) (b: Binding<string>) : Node<obj> =
        node
            id
            (NodeKind.Markdown(
                { Defaults.markdown with
                    Text = TextSource.Bound b }
            ))
            None

    node
        "format-bindings"
        (NodeKind.Box(
            { Defaults.box with
                Children =
                    [ md
                          "fmt-number"
                          (Binding.Format(
                              Binding.Static(Some 1234.5),
                              Format.Number(Some 2),
                              LocaleSource.Explicit "en-US"
                          ))
                      md
                          "fmt-currency"
                          (Binding.Format(
                              Binding.Static(Some 1234.5),
                              Format.Currency("GBP", None),
                              LocaleSource.Explicit "en-GB"
                          ))
                      md
                          "fmt-percent"
                          (Binding.Format(Binding.Static(Some 0.42), Format.Percent None, LocaleSource.Ambient))
                      md
                          "fmt-date"
                          (Binding.Format(
                              Binding.Static(Some 1700000000.0),
                              Format.DateTime(Some DateStyle.Medium, None),
                              LocaleSource.Explicit "fr-FR"
                          ))
                      md
                          "fmt-relative"
                          (Binding.Format(
                              Binding.Static(Some(-3.0)),
                              Format.RelativeTime RelativeTimeUnit.Day,
                              LocaleSource.Explicit "en-US"
                          )) ] }
        ))
        None

// ─── Phase 818 — the reactive-derivation first cut ────────────────────────
//
// Four wire shapes, one rule (any read slot may take a Binding; subscription
// semantics; the Transform verbs stay the only computation vocabulary):
//   1. a LIVE State-sourced Transform — the Tier-D count badge done right
//      (the 815 snapshot upgraded: the source binding is preserved, its
//      carried defaultValue is the initial snapshot);
//   2. `SetState.valueFrom` — a derived state write (value XOR valueFrom);
//   3. `sortStateKey` — the data-bound grid-sort header affordance.
// (`Switch.on` shipped with Phase 768 — `switchOnSelection` above pins it.)

/// The Tier-D count badge, live: a Badge whose label derives from a
/// State-carried request log (initial rows in the binding's defaultValue), so
/// a `SetState("request-log", …)` re-derives the count.
[<NodeFixture "Display/Badge (Phase 818 — LIVE State-sourced Transform: the Tier-D count badge, preserved source + initial snapshot)">]
let badgeTransformLive: Node<obj> =
    let defaultRows =
        JArr
            [ JObj [ "medication", JStr "Amoxicillin"; "quantity", JInt 20 ]
              JObj [ "medication", JStr "Ibuprofen"; "quantity", JInt 50 ] ]

    let source: Binding<JVal> = Binding.State("request-log", Some defaultRows)

    let initial =
        match Fuaran.UI.HostPrelude.TransformLive.initialSource defaultRows with
        | Ok ds -> ds
        | Error e -> failwithf "badgeTransformLive initial snapshot failed: %A" e

    let pipeline =
        [ Fuaran.Compute.GroupBy(
              [],
              [ { Name = "n"
                  Fn = Fuaran.Core.AggFn.Count
                  Of = "medication"
                  Weight = None } ]
          ) ]

    { node
          "badge-transform-live"
          (NodeKind.Badge(
              { Defaults.badge with
                  Label = TextSource.Bound(Binding.Transform(TransformSource.Live(source, initial), pipeline, None)) }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Tone = ToneVariant.Info } }

/// Phase 1075 — the shared-data-source charter's §3.1 pair, on the wire: ONE
/// declared table, TWO readers.
///
/// A `DataGrid` bound to `$state.members` carries the rows on its own
/// `defaultValue`; a `Badge` beside it derives a `groupBy`/`count` over the
/// SAME key and carries no data of its own. Under the seeding rule the grid's
/// declaration seeds the slot and the badge counts the grid's rows — before it,
/// `defaultValue` was a per-reader fallback, the badge's live source started
/// from `TransformLive.emptySource`, and the pair rendered a derived value that
/// was silently wrong with nothing red anywhere.
///
/// **Why the badge's source carries NO `defaultValue` at all.** It spelled
/// `"defaultValue":[]` until the polyglot adoption completed, and the reason was
/// a host-parity one rather than a preference: the corpus is a shared gate, and
/// two of the polyglot hosts still refused the bare form when fuaran#1085 landed
/// the leniency on the reference hosts. Every host now accepts
/// `{"$type":"State","key":k}` as a live source over the empty initial snapshot,
/// so the corpus is respelled to the bare form — which is the spelling that says
/// what the badge means. The badge declares no data; the empty ARRAY is a
/// declaration of an empty table, and the empty-declaration rule should stay the
/// answer for a genuinely empty live collection rather than double as the
/// workaround for a source that declares nothing. Either spelling seeds nothing
/// — an unseeded slot already resolves to the empty table — so the pair reads
/// the same whichever order the two nodes appear in.
///
/// This fixture is also the pin for the empty-array leniency itself, which the
/// F# host has read this way since 0.23.1 and this corpus never carried: the
/// TypeScript host refused it until Phase 1075, so ONE document decoded on one
/// reference host and not the other.
[<NodeFixture "Visualisation/Grid + Display/Badge (Phase 1075 — the seeded shared source: one declared table, two readers)">]
let sharedSourceSeededPair: Node<obj> =
    let rows: Map<string, obj> seq =
        Seq.ofList
            [ (Map.ofList [ "team", Unchecked.nonNull (box "Ops") ]: Map<string, obj>)
              (Map.ofList [ "team", Unchecked.nonNull (box "Research") ]: Map<string, obj>) ]

    let grid =
        node
            "member-grid"
            (NodeKind.DataGrid(
                { Defaults.dataGrid with
                    Source = Binding.State("members", Some rows)
                    RowKeyField = Some "team"
                    Columns =
                        [ { Defaults.columnErased with
                              Label = "Team"
                              Field = Some "team" } ] }
            ))
            None

    let derivedSource: Binding<JVal> = Binding.State("members", None)

    let badge =
        { node
              "member-count"
              (NodeKind.Badge(
                  { Defaults.badge with
                      Label =
                          TextSource.Bound(
                              Binding.Transform(
                                  TransformSource.Live(derivedSource, Fuaran.UI.HostPrelude.TransformLive.emptySource),
                                  [ Fuaran.Compute.GroupBy(
                                        [],
                                        [ { Name = "n"
                                            Fn = Fuaran.Core.AggFn.Count
                                            Of = "team"
                                            Weight = None } ]
                                    ) ],
                                  None
                              )
                          ) }
              ))
              None with
            Style =
                Some
                    { defaultStyle with
                        Tone = ToneVariant.Info } }

    node
        "shared-source-seeded-pair"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Auto
                Role = BoxRole.Section
                Children = [ grid; badge ] }
        ))
        None

/// Phase 861 — sort on a DATA-BOUND grid: per-column `sortable` narrowing plus
/// a declared initial order, reusing the `defaultSort` record and field name the
/// `staticRows` path already carries (Phase 801). The middle column opts OUT —
/// the declaration "implied by omission" could not previously express.
[<NodeFixture "Visualisation/Grid (Phase 861 — bound-path sort: per-column sortable narrowing + a declared initial order)">]
let gridBoundSort: Node<obj> =
    let col (label: string) (field: string) (sortable: bool option) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field
            Sortable = sortable }

    node
        "grid-bound-sort"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                SortStateKey = Some "ledger-sort"
                DefaultSort =
                    Some
                        { Column = 1
                          Direction = SortDirection.Desc }
                Source = Binding.State("ledger", Some(Seq.ofList planRows))
                RowKeyField = Some "month"
                Columns =
                    [ col "Month" "month" None
                      col "Revenue" "revenue" None
                      col "Note" "note" (Some false) ] }
        ))
        None

/// Phase 1692, the sixth of Phase 1691's unexercised tokens. `SortDirection.Asc`
/// had no round-trip vector in `defaultSort.direction`: both grids that carry the
/// slot spell `desc`, and the four corpus occurrences of the string `asc` are a
/// Transform window's `orderBy[].dir`, which is a different slot on a different
/// type. So the whole of the enum's wire surface is a single token away from
/// unmeasured, and this is the other one.
///
/// Deliberately the same grid as `grid-bound-sort` with the direction flipped and
/// nothing else moved: a fixture pair that differs in one token is what makes the
/// token the subject.
[<NodeFixture "Visualisation/Grid (Phase 1692, carrying 1691 — the sixth mapped enum token with no round-trip vector: SortDirection asc in defaultSort.direction)">]
let gridSortAscending: Node<obj> =
    let col (label: string) (field: string) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field }

    node
        "grid-sort-ascending"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                SortStateKey = Some "ledger-sort"
                DefaultSort =
                    Some
                        { Column = 0
                          Direction = SortDirection.Asc }
                Source = Binding.State("ledger", Some(Seq.ofList planRows))
                RowKeyField = Some "month"
                Columns = [ col "Month" "month"; col "Revenue" "revenue" ] }
        ))
        None

/// Phase 863 — the grid's write side, declared: `editStateKey` names where an
/// edit commits, and the third column is explicitly read-only under a
/// grid-level `editable: true`. Both are declarations that previously had no
/// spelling — the destination was a closure erasing to `"<closure>"`, and
/// read-only-ness was implied by omission.
[<NodeFixture "Visualisation/Grid (Phase 863 — declared edit destination + per-column read-only narrowing)">]
let gridDeclaredEdit: Node<obj> =
    let col (label: string) (field: string) (editable: bool option) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field
            Editable = editable }

    node
        "grid-declared-edit"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                EditStateKey = Some "stock-adjustments"
                Source = Binding.Query("stock", (fun _ -> Seq.ofList planRows), None)
                RowKeyField = Some "month"
                Columns =
                    [ col "Month" "month" None
                      col "Revenue" "revenue" None
                      col "Note" "note" (Some false) ]
                Editable = true }
        ))
        None

/// Phase 2750 — the edit RECORD: `editOpKey` names the State key each committed
/// cell edit is written to as its `GridEdit` payload, beside the whole-rows write.
/// The grid edits into its OWN `State` source (the Phase 663 floor, no
/// `editStateKey`), the one shape a record is written for: the op addresses the
/// table that key holds. The record itself is a STATE value a gesture writes,
/// not a member of any node, so it is not in this fixture; `grid-edit/` pins it.
/// The twin without the member is every other editable grid in the corpus,
/// unchanged byte for byte.
[<NodeFixture "Visualisation/Grid (Phase 2750 — declared edit record: editOpKey beside the grid's own State source)">]
let gridEditRecord: Node<obj> =
    let col (label: string) (field: string) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field }

    node
        "grid-edit-record"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                EditOpKey = Some "plan.edits"
                Source = Binding.State("plan", Some(Seq.ofList planRows))
                RowKeyField = Some "month"
                Columns = [ col "Month" "month"; col "Revenue" "revenue" ]
                Editable = true }
        ))
        None

/// Phase 934 — declarative row reorder: `reorderable` (omit-when-false, as
/// `editable`) asks the renderer for its drag + keyboard row-move affordance,
/// and the moved rows commit as the WHOLE updated rows value to the same
/// destination an edit uses — `editStateKey` here, the Phase-663 State-source
/// floor otherwise. One collection, one destination; a reorder IS an edit of
/// the row order.
[<NodeFixture "Visualisation/Grid (Phase 934 — declarative row reorder: omit-when-false flag; edits and reorders share one destination)">]
let gridReorderable: Node<obj> =
    let col (label: string) (field: string) (kind: CellKindErased<obj>) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field
            Kind = kind }

    let sprintRows: Row list =
        [ Map.ofList [ "task", box "Design"; "rank", box 1 ]
          Map.ofList [ "task", box "Build"; "rank", box 2 ]
          Map.ofList [ "task", box "Verify"; "rank", box 3 ] ]

    node
        "grid-reorderable"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                EditStateKey = Some "sprint-order"
                Source = Binding.State("sprint-order", Some(Seq.ofList sprintRows))
                RowKeyField = Some "task"
                Columns =
                    [ col "Task" "task" CellKindErased.Text
                      col "Rank" "rank" CellKindErased.Numeric ]
                Reorderable = true }
        ))
        None

/// Phase 1123 — cross-container transfer: THE canonical corner, and the first
/// fixture in this corpus whose subject is a RELATION BETWEEN TWO NODES rather
/// than one node's declaration. A single grid could not carry it: `transferOutKey`
/// and `transferInKey` name one shared State key from the two sides, and a
/// document holding only one side declares a capability with no counterpart
/// (which is what FUARAN129 reports).
///
/// The board shape, deliberately: two columns each declaring BOTH ends of the key
/// `board`, so cards move in either direction, plus an `archive` column that
/// accepts and never releases — the one-way end that is the whole reason the pair
/// is two fields rather than one symmetric key. Every column names `rowKeyField`,
/// because the record a drop writes identifies the moved row and a closure erases
/// to `"<closure>"` on the wire.
///
/// The transfer record itself is NOT in this fixture and cannot be: it is a STATE
/// value a reader's gesture writes, not a member of any node. `WIRE_FORMAT.md`
/// §3.6.11 fixes its shape normatively, exactly as it fixes the sort descriptor's.
[<NodeFixture "Layout/Box (Phase 1123 — cross-container transfer: two two-way columns and a one-way archive on one shared key)">]
let gridTransferBoard: Node<obj> =
    let col (label: string) (field: string) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field }

    let cards (titles: string list) : Row list =
        titles |> List.map (fun t -> Map.ofList [ "card", box t ])

    let column (id: string) (key: string) (outKey: string option) (inKey: string option) (titles: string list) =
        node
            id
            (NodeKind.DataGrid(
                { Defaults.dataGrid with
                    Source = Binding.State(key, Some(Seq.ofList (cards titles)))
                    RowKeyField = Some "card"
                    Columns = [ col "Card" "card" ]
                    Reorderable = true
                    TransferInKey = inKey
                    TransferOutKey = outKey }
            ))
            None

    node
        "transfer-board"
        (NodeKind.Box
            { Defaults.box with
                Children =
                    [ column "todo" "board-todo" (Some "board") (Some "board") [ "Draft the brief"; "Size the work" ]
                      column "doing" "board-doing" (Some "board") (Some "board") [ "Write the walk" ]
                      // Accepts and never releases: a card filed here stays filed.
                      column "archive" "board-archive" None (Some "board") [] ]
                Heading = Some(TextSource.Literal "Sprint board")
                Layout = BoxLayout.Auto })
        None

/// Phase 862 — declarative pagination: `pageStateKey` names the State slot
/// carrying `{"page": N}` (1-based) and `pageSize` how many rows a page holds.
/// The pager that writes the key is renderer-owned, so the tree names the
/// behaviour and never a control — which is why there is no pager node here to
/// pair the grid with.
[<NodeFixture "Visualisation/Grid (Phase 862 — pageStateKey + pageSize: declarative pagination, renderer-owned pager)">]
let gridPaged: Node<obj> =
    let col (label: string) (field: string) (kind: CellKindErased<obj>) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field
            Kind = kind }

    node
        "grid-paged"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                PageSize = Some 20
                PageStateKey = Some "members-page"
                Source = Binding.State("members", Some(Seq.ofList planRows))
                RowKeyField = Some "month"
                Columns =
                    [ col "Month" "month" CellKindErased.Text
                      col "Revenue" "revenue" CellKindErased.Numeric ] }
        ))
        None

/// Phase 862 — paging and sorting compose on one grid: two behaviours, two
/// state keys, one rule. Present as a fixture because the pair is the shape the
/// charter's "one rule, three instances" claim is actually cashed in, and a
/// host that special-cased either would round-trip this one wrongly.
[<NodeFixture "Visualisation/Grid (Phase 862 — paging and sorting composed: two behaviours, two state keys, one rule)">]
let gridPagedSorted: Node<obj> =
    let col (label: string) (field: string) (kind: CellKindErased<obj>) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field
            Kind = kind }

    node
        "grid-paged-sorted"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                SortStateKey = Some "ledger-sort"
                PageSize = Some 10
                PageStateKey = Some "ledger-page"
                Source = Binding.State("ledger", Some(Seq.ofList planRows))
                RowKeyField = Some "month"
                Columns =
                    [ col "Month" "month" CellKindErased.Text
                      col "Revenue" "revenue" CellKindErased.Numeric ] }
        ))
        None

/// Phase 1892 — the row window, host-sliced: a `Query` whose `dependsOn` names
/// the `windowStateKey` returns the window itself, so the grid slices nothing,
/// and the total the host alone knows is DECLARED through `rowTotal` — here a
/// `Query` the host populates beside the rows. The canonical corner.
[<NodeFixture "Visualisation/Grid (Phase 1892 — windowStateKey + rowTotal: a host-windowed Query and the total it declares)">]
let gridWindowed: Node<obj> =
    let col (label: string) (field: string) (kind: CellKindErased<obj>) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field
            Kind = kind }

    node
        "grid-windowed"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = Binding.Query("orders", unbox, Some [ "orders-window" ])
                RowKeyField = Some "reference"
                Columns =
                    [ col "Reference" "reference" CellKindErased.Text
                      col "Amount" "amount" CellKindErased.Numeric ]
                WindowStateKey = Some "orders-window"
                RowTotal = Some(Binding.Query("orders.total", unbox, None)) }
        ))
        None

/// Phase 1892 — the row window, client-sliced under a sort: the grid holds its
/// whole set, sorts it, and presents the window of the SORTED rows the renderer
/// wrote to `ledger-window`. No `rowTotal` — a grid holding its set counts it.
[<NodeFixture "Visualisation/Grid (Phase 1892 — the client-sliced window under a sort: the window indexes the sorted rows)">]
let gridWindowedSorted: Node<obj> =
    let col (label: string) (field: string) (kind: CellKindErased<obj>) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field
            Kind = kind }

    node
        "grid-windowed-sorted"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                SortStateKey = Some "ledger-sort"
                DefaultSort =
                    Some
                        { Column = 1
                          Direction = SortDirection.Desc }
                Source = Binding.State("ledger", Some(Seq.ofList planRows))
                RowKeyField = Some "month"
                Columns =
                    [ col "Month" "month" CellKindErased.Text
                      col "Revenue" "revenue" CellKindErased.Numeric ]
                WindowStateKey = Some "ledger-window" }
        ))
        None

/// A derived state write: clicking the button writes the SELECTED row's `id`
/// field to the `chosen-id` state slot — `valueFrom` evaluated at dispatch
/// time, no closure, no literal.
[<NodeFixture "Input/Button (Phase 818 — SetState.valueFrom: a derived state write from the selected row's field)">]
let buttonSetStateValueFrom: Node<obj> =
    let selectedId: Binding<JVal> =
        Binding.Selection("orders-grid", Binding.projectSelectionField<JVal> "id", None, Some "id")

    node
        "button-setstate-valuefrom"
        (NodeKind.Button(
            { Defaults.button with
                Label = TextSource.Literal "Track this order"
                OnClick = Some(Action.SetState("chosen-id", None, Some selectedId)) }
        ))
        None

/// Phase 1124 — `Action.Print`, the vocabulary's first PAYLOAD-FREE action, and
/// the fixture exists as much for the SHAPE as for the case: `{"$type":"Print"}`
/// is the entire encoding, so this is the corpus's proof that a discriminator on
/// its own round-trips through every host with nothing else to carry.
///
/// The chain is deliberate rather than decorative. A bare `Print` would exercise
/// the case; a `Print` INSIDE a `Chain` exercises the thing a payload-free member
/// can plausibly break — an encoder that emits an object with no members, or a
/// decoder that requires one, fails differently in a list than alone, and "print
/// this invoice, then tell the host it was printed" is the shape a real document
/// reaches for.
///
/// What is NOT here, and cannot be: any statement about HOW to print. No page
/// size, no margin, no sheet range, no copies, no target subtree. The paged
/// medium is host chrome under the ratified `PrintLayout` charter row, and every
/// remaining parameter belongs to the dialogue the reader operates — which is
/// why the sibling reject vector refuses a member here rather than dropping one.
[<NodeFixture "Input/Button (Phase 1124 — Action.Print: the payload-free action, inside a Chain)">]
let buttonPrint: Node<obj> =
    node
        "button-print"
        (NodeKind.Button(
            { Defaults.button with
                Label = TextSource.Literal "Print this invoice"
                OnClick = Some(Action.Chain [ Action.Print; Action.Notify("printed", JStr "invoice") ]) }
        ))
        None

/// The data-bound grid-sort affordance: `sortStateKey` names the State slot
/// carrying `{column, direction}`; the runtime renders sortable headers
/// (field-named columns only) and sorts resolved rows by the descriptor.
[<NodeFixture "Visualisation/Grid (Phase 818 — sortStateKey: the data-bound grid-sort header affordance)">]
let gridSortStateKey: Node<obj> =
    let col (label: string) (field: string) (kind: CellKindErased<obj>) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field
            Kind = kind }

    node
        "grid-sort-state-key"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                SortStateKey = Some "inventory-sort"
                Source = Binding.State("inventory", Some(Seq.ofList planRows))
                RowKeyField = Some "month"
                Columns =
                    [ col "Month" "month" CellKindErased.Text
                      col "Revenue" "revenue" CellKindErased.Numeric ] }
        ))
        None

// ─── Accessibility-trait family (Phase 955) ─────────────────────────────
//
// The `accessibility` node slot (WIRE_FORMAT §3.1) had NO corpus fixture at
// all before this family: every `"role"` in the corpus was a `BoxSpec` role,
// so the trait's six slots were exercised nowhere and the wire-to-host leg of
// the ARIA projection was host-invented rather than corpus-certified. Three
// independent findings converged on the same hole — an entire projection slot
// (`hidden` → `aria-hidden`) was missing from two hosts with every conformance
// gate green, and both native surfaces were covered only by hand-built nodes.
//
// What the family pins, and why each piece is here rather than folded into a
// smaller set:
//
//  * **All six slots in one payload** (`a11y-wrapper-all-slots`) — slot
//    independence and canonical key order are only assertable when every slot
//    is present at once. `labelledBy` / `describedBy` name REAL sibling ids in
//    the same tree, so a host that resolves the reference has something to
//    resolve; a dangling id would certify the string and not the reference.
//  * **Both `Binding` forms of `label` and `hidden`** — `Static` here, `State`
//    on the state-bound wrapper. The two are the same slot and different
//    decode paths, and the defect that raised this family was precisely a host
//    reading one form only.
//  * **Both role classes** — a named lower-case role (`region` / `alert` /
//    `button`, which decode to closed `AriaRole` cases) and a deliberately
//    MIXED-CASE custom role (`doc-pageFooter`). The custom arm is verbatim
//    passthrough, so a host that lower-cases or folds it silently rewrites an
//    author's role — the exact fold bug that motivated naming this case.
//  * **All three `liveRegion` tokens** — `polite`, `off`, `assertive`.
//  * **Both placement shapes** — the trait on an ordinary wrapper kind (Box)
//    and on the semantic-element kinds (`Link`, `Button`, `Image`), because a
//    placement-sensitive consumer projects them differently and needs both.

// ─── Phase 1812 — `accessibility.speak` and the envelope `fallback` ─────────
//
// Two optional fields, one sweep (charter §2.1 field tier, both). `speak` is the
// node's SPOKEN rendering — a `TextSource` like `tooltip` — inert to every visual
// renderer and never a source for `aria-label`; the a11y contract's behaviour
// vector for this fixture lists the projection EXHAUSTIVELY without it, which is
// how a host that leaked it into the name is caught. `fallback` is the
// author-declared node a BEHIND reader renders in place of its placeholder; a
// CURRENT reader — every host that round-trips this fixture — decodes it,
// preserves it and never renders it. Its kind is deliberately NOT the kind it
// stands in for (FUARAN156), it carries no fallback of its own (FUARAN157), and
// its ids are unique across the whole document (§8.1).

/// `speak` beside a Static name: the name is what `aria-label` carries, the
/// speech line is what a voice surface reads, and the two are different text
/// on purpose so a host that projected the wrong one is caught by bytes.
[<NodeFixture "Accessibility (Phase 1812 — `speak`: the spoken rendering beside a Static name; inert to ARIA)">]
let a11ySpeak: Node<obj> =
    { node
          "a11y-speak"
          (NodeKind.Callout(
              { Defaults.callout with
                  Body = TextSource.Literal "All systems operational." }
          ))
          (Some
              { Defaults.Accessibility.empty with
                  Label = Some(Binding.Static(Some "Service status"))
                  LabelledBy = None
                  DescribedBy = None
                  Role = Some AriaRole.Status
                  Speak = Some(TextSource.Literal "Service status: all systems are operational as of the last check.")
                  LiveRegion = Some LiveRegionKind.Polite
                  Hidden = None }) with
        Style =
            Some
                { defaultStyle with
                    Tone = ToneVariant.Success } }

/// A `Chart` carrying an author-declared `fallback` — a `Box` of `Markdown` a
/// behind reader can always show — with a `speak` line on the fallback's own
/// envelope, so the two fields ride one vector. The fallback's `Bound` text
/// reads a State key, which is what the walk-conformance census pins as read by
/// analysis and NOT subscribed by a current reader.
[<NodeFixture "Node envelope (Phase 1812 — an author-declared `fallback` subtree, preserved by a current reader and never rendered by it; `speak` on the fallback's envelope)">]
let envelopeFallback: Node<obj> =
    let chart =
        { Defaults.chart<obj> with
            Kind = ChartKind.Line
            Source = Binding.Static(Some [])
            XField = "month"
            YFields = [ "revenue" ]
            Title = Some(TextSource.Literal "Revenue by month") }

    let alt =
        node
            "envelope-fallback-alt"
            (NodeKind.Box(
                { Defaults.box with
                    Children =
                        [ node
                              "envelope-fallback-alt-text"
                              (NodeKind.Markdown(
                                  { Defaults.markdown with
                                      Text = TextSource.Literal "Revenue by month: a chart would appear here." }
                              ))
                              None
                          node
                              "envelope-fallback-alt-total"
                              (NodeKind.Markdown(
                                  { Defaults.markdown with
                                      Text = TextSource.Bound(Binding.State("revenue.total", None)) }
                              ))
                              None ] }
            ))
            (Some
                { Defaults.Accessibility.empty with
                    Speak = Some(TextSource.Literal "Revenue by month, shown as a summary.") })

    { node "envelope-fallback" (NodeKind.Chart chart) None with
        Fallback = Some alt }

/// The maximal shape: every one of the six slots populated at once, on an
/// ordinary wrapper. `hidden` is an explicit `Static false` — distinct on the
/// wire from an omitted `hidden`, and a host that collapses the two loses the
/// author's explicit "this is NOT hidden".
[<NodeFixture "Accessibility (Phase 955 — all six trait slots at once on a wrapper; Static label, named role, polite)">]
let a11yWrapperAllSlots: Node<obj> =
    node
        "a11y-wrapper-all-slots"
        (NodeKind.Box(
            { Defaults.box with
                Children = [ withId "a11y-wrapper-heading" heading; withId "a11y-wrapper-note" markdown ] }
        ))
        (Some
            { Defaults.Accessibility.empty with
                Label = Some(Binding.Static(Some "Channel performance summary"))
                LabelledBy = Some "a11y-wrapper-heading"
                DescribedBy = Some "a11y-wrapper-note"
                Role = Some AriaRole.Region
                Speak = None
                LiveRegion = Some LiveRegionKind.Polite
                Hidden = Some(Binding.Static(Some false)) })

/// The bound shape: `label` and `hidden` as `State` bindings rather than
/// literals, plus the mixed-case custom role and the `off` live-region token.
/// A collapsed footer whose accessible name and hidden-ness both follow host
/// state is the ordinary reason these slots are bindings at all.
[<NodeFixture "Accessibility (Phase 955 — State-bound label + hidden, mixed-case custom role doc-pageFooter, off)">]
let a11yWrapperStateBound: Node<obj> =
    node
        "a11y-wrapper-state-bound"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Flex(Orientation.Horizontal, false, None)
                Children = [ withId "a11y-footer-note" markdown ] }
        ))
        (Some
            { Defaults.Accessibility.empty with
                Label = Some(Binding.State("footerLabel", Some "Site footer"))
                LabelledBy = None
                DescribedBy = None
                // Mixed case on purpose: `AriaRole.Custom` is verbatim
                // passthrough, so this fixture goes red on any host that folds
                // case anywhere along the wire-to-attribute path.
                Role = Some(AriaRole.Custom "doc-pageFooter")
                Speak = None
                LiveRegion = Some LiveRegionKind.Off
                Hidden = Some(Binding.State("footerCollapsed", Some false)) })

/// The announcement shape: a named role plus the `assertive` token, the
/// combination a host must project as `role="alert"` + `aria-live="assertive"`.
[<NodeFixture "Accessibility (Phase 955 — the announcement pair: role alert + liveRegion assertive)">]
let a11yAlertAssertive: Node<obj> =
    { node
          "a11y-alert-assertive"
          (NodeKind.Callout(
              { Defaults.callout with
                  Heading = Some(TextSource.Literal "Upload failed")
                  Body = TextSource.Literal "The file exceeded the size limit."
                  Icon = Some "alert"
                  Dismissable = true }
          ))
          (Some
              { Defaults.Accessibility.empty with
                  Label = None
                  LabelledBy = None
                  DescribedBy = None
                  Role = Some AriaRole.Alert
                  Speak = None
                  LiveRegion = Some LiveRegionKind.Assertive
                  Hidden = None }) with
        Style =
            Some
                { defaultStyle with
                    Tone = ToneVariant.Critical } }

/// Semantic element 1 of 3 — the accessible name OVERRIDING the visible text.
/// The canonical "Read more" link: the trait's `label` is what a screen reader
/// announces, and a host that renders the visible label into `aria-label` (or
/// drops the slot) is indistinguishable from a conformant one without this.
[<NodeFixture "Accessibility (Phase 955 — Link: the accessible name overriding the visible 'Read more' text)">]
let a11yLinkLabelled: Node<obj> =
    node
        "a11y-link-labelled"
        (NodeKind.Link(
            { Defaults.link with
                Href = Binding.Static(Some "/reports/2026-annual.pdf")
                Label = TextSource.Literal "Read more" }
        ))
        (Some
            { Defaults.Accessibility.empty with
                Label = Some(Binding.Static(Some "Read the 2026 annual report (PDF)"))
                LabelledBy = None
                DescribedBy = None
                Role = None
                Speak = None
                LiveRegion = None
                Hidden = None })

/// Semantic element 2 of 3 — an explicit named role on a kind that already has
/// a native one. Redundant by intent: the trait's `role` must win over whatever
/// element the host chose, and only a case where the two DISAGREE about which
/// wins would be observable, so pinning agreement is the honest first step.
[<NodeFixture "Accessibility (Phase 955 — Button: an explicit named role on a kind that already has a native one)">]
let a11yButtonNamed: Node<obj> =
    node
        "a11y-button-named"
        (NodeKind.Button(
            { Defaults.button with
                Label = TextSource.Literal "Refresh"
                OnClick = Some(placeholderChain)
                Icon = Some "refresh" }
        ))
        (Some
            { Defaults.Accessibility.empty with
                Label = Some(Binding.Static(Some "Refresh revenue figures"))
                LabelledBy = None
                DescribedBy = None
                Role = Some AriaRole.Button
                Speak = None
                LiveRegion = None
                Hidden = None })

/// Semantic element 3 of 3 — the decorative image: empty `alt` plus
/// `hidden: Static true`, the `aria-hidden` projection slot that was missing
/// from two hosts entirely. `Static true` is the second of the two `hidden`
/// binding forms this family pins (the State form is on the bound wrapper).
[<NodeFixture "Accessibility (Phase 955 — Image: the decorative shape, empty alt + hidden Static true)">]
let a11yImageDecorative: Node<obj> =
    node
        "a11y-image-decorative"
        (NodeKind.Image(
            { Defaults.image with
                Src = Binding.Static(Some "/img/section-divider.svg")
                Alt = TextSource.Literal "" }
        ))
        (Some
            { Defaults.Accessibility.empty with
                Label = None
                LabelledBy = None
                DescribedBy = None
                Role = None
                Speak = None
                LiveRegion = None
                Hidden = Some(Binding.Static(Some true)) })

/// Fuaran-UI Phase 1665 — the COMPUTED accessible name: `label` as a
/// `Binding.Transform` yielding exactly one cell.
///
/// The sibling of Phase 1535's `switch-on-transform-scalar`, at the slot 1535
/// left behind. `Accessibility.label` is an ordinary `Binding<string>`, so the
/// one wire spelling of "name this region after what is in it" is a scalar
/// pipeline — and every host resolved it through its GENERIC binding path,
/// whose `Transform` arm is row-shaped: the reference threw, Fable emitted the
/// rows array, and the other three fell through to no `aria-label` at all. A
/// region with no accessible name is not a cosmetic loss; it is the one trait
/// whose failure has no visible output, so nothing downstream reported it.
///
/// The pipeline is the canonical scalar terminal the Phase-632 rule names — a
/// global `groupBy [] [count]`, a `derive` folding the count into the name, a
/// `project` to that one column. No new wire vocabulary: what the fixture pins
/// is that an EXISTING document renders what its author meant. The rows are
/// EMBEDDED and the count is fixed, so the resolved name is the same on every
/// host with no seeded state anywhere — which is what lets one contract vector
/// state it for all five.
[<NodeFixture "Accessibility (Phase 1665 — a Transform-bound accessible name, read through the SCALAR path)">]
let a11yWrapperTransformLabel: Node<obj> =
    let source =
        Fuaran.Core.Embedded
            { Schema = [ Fuaran.Core.Field.create "severity" Fuaran.Core.StringType ]
              Columns =
                [ Fuaran.Core.Column.ofStrs
                      "severity"
                      (Fuaran.Core.Vector.ofList [ "high"; "high"; "low" ])
                      Fuaran.Core.AllValid ] }

    node
        "a11y-wrapper-transform-label"
        (NodeKind.Box(
            { Defaults.box with
                Children = [ withId "a11y-transform-note" markdown ] }
        ))
        (Some
            { Defaults.Accessibility.empty with
                Label =
                    Some(
                        Binding.Transform(
                            TransformSource.Data source,
                            [ Fuaran.Compute.GroupBy(
                                  [],
                                  [ { Name = "n"
                                      Fn = Fuaran.Core.AggFn.Count
                                      Of = "severity"
                                      Weight = None } ]
                              )
                              Fuaran.Compute.Derive(
                                  "label",
                                  Fuaran.Compute.Case(
                                      [ Fuaran.Compute.Binary(
                                            Fuaran.Compute.Gt,
                                            Fuaran.Compute.Col "n",
                                            Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Int 2)
                                        ),
                                        Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Str "3 open alerts") ],
                                      Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Str "No open alerts")
                                  )
                              )
                              Fuaran.Compute.Project [ "label", "label" ] ],
                            None
                        )
                    )
                LabelledBy = None
                DescribedBy = None
                Role = Some AriaRole.Region
                Speak = None
                LiveRegion = None
                Hidden = None })

// ─── Public collections ─────────────────────────────────────────────────

/// Phase 380 — the certified fragment library's wire fixtures: for every
/// fragment in `Fuaran.UI.Fragments.Stdlib.all`, its DECLARATION and one
/// representative APPLICATION.
///
/// Generated from the library rather than transcribed beside it, deliberately.
/// The library's promise is that every conformant host carries it identically,
/// and a hand-copied fixture makes that promise about a copy: a fragment whose
/// declaration changed would keep certifying against the new shape while the
/// corpus went on pinning the old one, and nothing would be red. Derived this
/// way, a change moves the fixture bytes in the same emit and the round-trip
/// gate is what notices.
///
/// These add no new wire vocabulary — they are ordinary `FragmentDecl` /
/// `FragmentRef` nodes over hole and argument shapes the `frag-decl-param` /
/// `frag-ref-args` pair already exercises in every host.
let stdlibFragments: (string * Node<obj>) list =
    let declared =
        Fuaran.UI.Fragments.Stdlib.all<obj>
        |> List.collect (fun f ->
            [ sprintf "FragmentDecl (stdlib '%s' — %s)" f.Name f.Summary, f.Decl
              sprintf "FragmentRef (stdlib '%s' — a representative application)" f.Name, f.Example ])

    // Phase 2471 — applications binding the holes each `Example` leaves at their
    // defaults, appended so the existing fixtures keep their bytes and order.
    let bound =
        Fuaran.UI.Fragments.Stdlib.boundExamples<obj>
        |> List.map (fun (name, what, node) -> sprintf "FragmentRef (stdlib '%s' — %s)" name what, node)

    declared @ bound

// ─── The node-level tooltip trait (Phase 1112) ──────────────────────────────
//
// Three, and between them they pin every placement decision the trait forces.
// The trait itself is one optional `TextSource` on the node envelope, so the
// BYTES are almost too simple to be worth a family — what is worth pinning is
// that the slot exists at the envelope, that it takes every `TextSource` arm,
// and that it composes with the `accessibility` trait beside it rather than
// competing with it.
//
// The RENDER obligations these exist to be measured against — `aria-describedby`
// on the element that takes focus, the hint as a CHILD of the hover target so it
// is hoverable, the wrapper focus stop where the body is not one — are not
// expressible in wire bytes and live in the SSR corpus and the spec.

/// A hint on an interactive kind whose a11y projection forwards: the
/// description rides the `<button>` itself, because that is the element the
/// keyboard lands on. `Literal`, the ordinary authored case.
[<NodeFixture "Tooltip (Phase 1112 — the trait on a forwarding interactive kind; the description rides the button)">]
let tooltipButton: Node<obj> =
    { node
          "tooltip-button-1"
          (NodeKind.Button(
              { Defaults.button with
                  Label = TextSource.Literal "Rebuild index"
                  OnClick = Some(Action.Notify("rebuild", Fuaran.Core.JObj [])) }
          ))
          None with
        Style =
            Some
                { defaultStyle with
                    Appearance = Appearance.Outline }
        Tooltip = Some(TextSource.Literal "Re-reads every document; takes about a minute on this corpus.") }

/// A hint on a DISPLAY kind, which forwards nothing — so the description and
/// the focus stop both land on the wrapper, and a host that only implemented
/// the forwarding arm renders a hint no keyboard can reach.
///
/// `I18n` deliberately: a hint is CONTENT, so it is translated like any other
/// content, and a host that modelled the slot as a bare string round-trips the
/// literal arm perfectly and drops this one.
[<NodeFixture "Tooltip (Phase 1112 — the trait on a display kind, I18n hint; description and focus stop on the wrapper)">]
let tooltipMetric: Node<obj> =
    { node
          "tooltip-metric-1"
          (NodeKind.Metric(
              { Defaults.metric with
                  Label = TextSource.Literal "Median latency"
                  Value = Binding.Static(Some 128.0)
                  TrendPolarity = TrendPolarity.LowerIsBetter }
          ))
          None with
        Tooltip = Some(TextSource.I18n("metric.latency.hint", Map.empty)) }

/// The headline case the trait was admitted for: an icon-only button.
///
/// Both slots are present and they say DIFFERENT things — `accessibility.label`
/// NAMES the control (its own text is empty, so without one it is announced as
/// nothing at all), and the tooltip DESCRIBES it. A host that mapped the hint
/// onto the accessible name passes every other fixture here and turns this one
/// into a control with two competing names and no description; a host that
/// dropped the name renders a button announced as "button".
///
/// It also pins the `aria-describedby` MERGE: `describedBy` names a real
/// sibling in the same tree, so the emitted attribute has to carry both ids in
/// a list rather than whichever the renderer applied last.
[<NodeFixture "Tooltip (Phase 1112 — the icon-only button: accessibility.label NAMES, tooltip DESCRIBES, describedBy merges)">]
let tooltipIconButton: Node<obj> =
    node
        "tooltip-icon-button-1"
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Flex(Orientation.Horizontal, false, None)
                Children =
                    [ { node
                            "tooltip-icon-button-control"
                            (NodeKind.Button(
                                { Defaults.button with
                                    Label = TextSource.Literal ""
                                    OnClick = Some(Action.Notify("export", Fuaran.Core.JObj []))
                                    Icon = Some "download" }
                            ))
                            (Some
                                { Defaults.Accessibility.empty with
                                    Label = Some(Binding.Static(Some "Download CSV"))
                                    LabelledBy = None
                                    DescribedBy = Some "tooltip-icon-button-note"
                                    Role = None
                                    Speak = None
                                    LiveRegion = None
                                    Hidden = None }) with
                          Style =
                              Some
                                  { defaultStyle with
                                      Tone = ToneVariant.Brand
                                      Appearance = Appearance.Plain }
                          Tooltip = Some(TextSource.Literal "Exports the rows currently shown, not the whole table.") }
                      withId "tooltip-icon-button-note" markdown ] }
        ))
        None

/// Phase 1656 — an ABSENT `State.defaultValue` at the five TYPED slots no
/// fixture reached, in one tree.
///
/// The posture §5 now states is that absence OMITS: a bare
/// `{"$type":"State","key":k}` re-encodes as itself, at every slot, and a host
/// that fills the gap with the slot's typed placeholder writes a declaration
/// the author never made. Three hosts agreed on that by luck rather than by
/// contract, because every bare-`State` occurrence in the corpus sat at a slot
/// whose placeholder happens to be the absent sentinel (`string`,
/// `string option`, an untyped `Expr` param) or at a BOOL one, where
/// `node-visible` and `switch-predicate` reached it late and only for `false`.
///
/// The five slots here are the ones that were left: `Float` and `Int`, where
/// the placeholder is `0` and emitting it fabricates a numeric declaration;
/// and the three COLLECTION slots — a row feed, an options source and a float
/// sequence — where the placeholder is the typed empty `[]`, which is not
/// nothing but a DECLARATION of emptiness the seeding lattice spends on its own
/// meaning (`Fuaran.UI.BindingWalk`'s `isEmptySeed`: a declared empty neither
/// wins the first-declaration race nor conflicts). A host re-emitting `[]` here
/// respells "I read this key and carry nothing of my own" as "the collection is
/// empty", and the two are different claims.
///
/// Deliberately one tree rather than five: the assertion is a POSTURE, and a
/// host that gets four slots right and one wrong should fail on the posture
/// rather than on a fixture whose slot happened to be the one nobody covered.
[<NodeFixture "Binding (Phase 1656 — an ABSENT State.defaultValue at Float / Int / rows / options / floatSeq: absence OMITS)">]
let stateAbsentDefault: Node<obj> =
    let col (label: string) (field: string) (kind: CellKindErased<obj>) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = label
            Field = Some field
            Kind = kind }

    // Float — the slot the Phase 1084 pin named. Its placeholder is `0`.
    let metricNode =
        node
            "absent-default-metric"
            (NodeKind.Metric(
                { Defaults.metric with
                    Label = TextSource.Literal "Revenue"
                    Value = Binding.State("revenue", None) }
            ))
            None

    // Int — the placeholder is `0` here too, and `activeIndex` is the one Int
    // slot the encoder omits at `Static(Some 0)`, so a host that fabricated the
    // placeholder AND kept the omit rule would drop the binding entirely.
    let tabsNode =
        node
            "absent-default-tabs"
            (NodeKind.Tabs(
                { Defaults.tabs with
                    Children = [ withId "absent-default-tab-body" markdown ]
                    ActiveIndex = Binding.State("pane.index", None) }
            ))
            None

    // `float seq` — placeholder `[]`.
    let sparklineNode =
        node
            "absent-default-sparkline"
            (NodeKind.Sparkline(
                { Defaults.sparkline with
                    Source = Binding.State("series", None) }
            ))
            None

    // `SelectOption list` — placeholder `[]`. `value` carries a DECLARED
    // default beside it, so the fixture also proves the two members of one
    // binding position are read independently.
    let selectNode =
        node
            "absent-default-select"
            (NodeKind.Select(
                { Defaults.select with
                    Label = TextSource.Literal "Region"
                    Source = Binding.State("regionOptions", None)
                    Value = Some(Binding.State("region", Some "uk")) }
            ))
            None

    // `Row seq` — placeholder `[]`, and the slot whose declared-empty spelling
    // the seeding lattice depends on.
    let gridNode =
        node
            "absent-default-grid"
            (NodeKind.DataGrid(
                { Defaults.dataGrid with
                    Source = Binding.State("planRows", None)
                    RowKeyField = Some "month"
                    Columns =
                        [ col "Month" "month" CellKindErased.Text
                          col "Revenue" "revenue" CellKindErased.Numeric ] }
            ))
            None

    node
        "state-absent-default"
        (NodeKind.Box(
            { Defaults.box with
                Children = [ metricNode; tabsNode; sparklineNode; selectNode; gridNode ] }
        ))
        None

// ── Phase 1889 — charts and grids checked against their data ────────────────
//
// One fixture per schema-grounding diagnostic (FUARAN086 / 087 / 097 / 114), a
// CONTROL that raises none, and an UNCHECKED document whose readers no rule can
// judge. Every one reads the same embedded table through the same pipeline — a
// `groupBy` that renames `amount` to `total` — so each negative differs from the
// control in the one reference it breaks. All are legal wire and round-trip
// byte-identically; what they pin is what a host's pre-emit validator DOES with
// them, and each host asserts that in its own suite.

let private bindingCheckSourceOf (last: int) : Fuaran.Core.DataSource =
    Fuaran.Core.Embedded
        { Schema =
            [ Fuaran.Core.Field.create "dept" Fuaran.Core.StringType
              Fuaran.Core.Field.create "amount" Fuaran.Core.IntType ]
          Columns =
            [ Fuaran.Core.Column.ofStrs
                  "dept"
                  (Fuaran.Core.Vector.ofList [ "eng"; "eng"; "sales" ])
                  Fuaran.Core.AllValid
              Fuaran.Core.Column.ofInts "amount" (Fuaran.Core.Vector.ofList [ 100; 120; last ]) Fuaran.Core.AllValid ] }

/// `groupBy dept, sum(amount) as total` — produces exactly `dept:string, total:int`.
let private bindingCheckPipeline: Fuaran.Compute.Transform list =
    [ Fuaran.Compute.GroupBy(
          [ "dept" ],
          [ ({ Name = "total"
               Fn = Fuaran.Core.Sum
               Of = "amount"
               Weight = None }
            : Fuaran.Compute.Agg) ]
      ) ]

let private bindingCheckFeedOf (last: int) : Binding<Row seq> =
    Binding.Transform(TransformSource.Data(bindingCheckSourceOf last), bindingCheckPipeline, None)

let private bindingCheckFeed: Binding<Row seq> = bindingCheckFeedOf 90

let private bindingCheckChart (id: string) (source: Binding<Row seq>) (x: string) (ys: string list) (temporal: bool) =
    node
        id
        (NodeKind.Chart(
            { Defaults.chart with
                Kind = ChartKind.Bar
                Source = source
                XField = x
                YFields = ys
                Title = Some(TextSource.Literal "Spend by department")
                XScale = (if temporal then Some ChartXScale.Temporal else None) }
        ))
        None

let private bindingCheckGrid (id: string) (source: Binding<Row seq>) (fields: string list) (rowKey: string option) =
    let col (field: string) : ColumnErased<obj> =
        { Defaults.columnErased with
            Label = field
            Field = Some field }

    node
        id
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = source
                RowKeyField = rowKey
                Columns = fields |> List.map col }
        ))
        None

let private bindingCheckBox (id: string) (children: Node<obj> list) : Node<obj> =
    node
        id
        (NodeKind.Box(
            { Defaults.box with
                Layout = BoxLayout.Auto
                Role = BoxRole.Section
                Children = children }
        ))
        None

/// Phase 1889 — the CONTROL: a chart and a grid reading only what the pipeline
/// produces. Both readers grade CHECKED and nothing is found.
[<NodeFixture "Visualisation/Chart+Grid (Phase 1889 - the CONTROL: a chart and a grid reading only what their groupBy pipeline produces; both grade checked)">]
let bindingCheckControl: Node<obj> =
    bindingCheckBox
        "binding-check-control"
        [ bindingCheckChart "spend-chart" bindingCheckFeed "dept" [ "total" ] false
          // A different table under the same pipeline: one inline table read twice
          // is FUARAN107's subject, not this fixture's.
          bindingCheckGrid "spend-grid" (bindingCheckFeedOf 95) [ "dept"; "total" ] (Some "dept") ]

/// Phase 1889 — FUARAN086: the chart plots `amount`, which the `groupBy` renamed
/// to `total`. The one finding is at `$.kind.yFields[0]`.
[<NodeFixture "Visualisation/Chart (Phase 1889 - FUARAN086: a yFields entry naming a column the groupBy renamed away)">]
let bindingCheckChartUngrounded: Node<obj> =
    bindingCheckChart "binding-check-chart-ungrounded" bindingCheckFeed "dept" [ "amount" ] false

/// Phase 1889 — FUARAN087: the chart plots `dept`, a string column, as a value
/// series. The one finding is at `$.kind.yFields[0]`.
[<NodeFixture "Visualisation/Chart (Phase 1889 - FUARAN087: a yFields entry naming a string column)">]
let bindingCheckChartNotNumeric: Node<obj> =
    bindingCheckChart "binding-check-chart-not-numeric" bindingCheckFeed "dept" [ "dept" ] false

/// Phase 1889 — FUARAN097: a temporal x-axis over `dept`, which is not a date.
/// The one finding is at `$.kind.xField`.
[<NodeFixture "Visualisation/Chart (Phase 1889 - FUARAN097: a temporal x-axis over a column that is not a date)">]
let bindingCheckChartTemporalNotDate: Node<obj> =
    bindingCheckChart "binding-check-chart-temporal-not-date" bindingCheckFeed "dept" [ "total" ] true

/// Phase 1889 — FUARAN114, both arms: a column `field` and the `rowKeyField`
/// naming `amount`, which the pipeline no longer produces. Nested one level so
/// the JSONPath passes through a container: the findings are at
/// `$.kind.children[0].kind.columns[1].field` and `…kind.rowKeyField`.
[<NodeFixture "Layout/Box (Phase 1889 - FUARAN114: a grid column field and rowKeyField naming a column the pipeline does not produce)">]
let bindingCheckGridUngrounded: Node<obj> =
    bindingCheckBox
        "binding-check-grid-ungrounded"
        [ bindingCheckGrid "spend-grid" bindingCheckFeed [ "dept"; "amount" ] (Some "amount") ]

/// Phase 1889 — the UNCHECKED document: every reference here is to a column no
/// source is known to produce, and nothing is refused. The chart reads a
/// Transform over a `Ref` (an open schema: this validator has no host to resolve
/// it); the grid reads a `Query` (no static schema at all). Both grade
/// UNCHECKED, and the grade says why.
[<NodeFixture "Layout/Box (Phase 1889 - UNCHECKED: a chart over a Transform of an undeclared Ref and a grid over a Query; nothing refused)">]
let bindingCheckUnchecked: Node<obj> =
    let refFeed: Binding<Row seq> =
        Binding.Transform(
            TransformSource.Data(Fuaran.Core.Ref "spend"),
            [ Fuaran.Compute.Filter(
                  Fuaran.Compute.Binary(
                      Fuaran.Compute.Gt,
                      Fuaran.Compute.Col "amount",
                      Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Int 0)
                  )
              ) ],
            None
        )

    bindingCheckBox
        "binding-check-unchecked"
        [ bindingCheckChart "spend-chart" refFeed "region" [ "revenue" ] false
          bindingCheckGrid "spend-grid" (Binding.Query("spend", unbox, None)) [ "region"; "revenue" ] (Some "region") ]

// ── Phase 1909 — grid column rules follow the cell kind ─────────────────────
//
// The same embedded table and `groupBy` as Phase 1889's binding-check fixtures
// (it produces exactly `dept:string, total:int`), so a finding here is about a
// column's CELL KIND and nothing else. An ACTION column (Button / ButtonGroup)
// draws its own label and never reads a field; a TonedPill cell's own `field` is
// a column reference. Each action cell carries an `onClick`, which crosses the
// wire as the `"<closure>"` sentinel — the shape an emitted action column takes,
// and one every codec host re-encodes byte-identically (a host whose `onClick`
// is required cannot represent its absence).

let private columnKindColumn (label: string) (field: string option) (kind: CellKindErased<obj>) : ColumnErased<obj> =
    { Defaults.columnErased with
        Label = label
        Field = field
        Kind = kind }

let private columnKindGrid (id: string) (columns: ColumnErased<obj> list) : Node<obj> =
    node
        id
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                SortStateKey = Some "spend-sort"
                Source = bindingCheckFeed
                RowKeyField = Some "dept"
                Columns = columns
                Exportable = true }
        ))
        None

let private columnKindButton: CellKindErased<obj> =
    CellKindErased.Button(TextSource.Literal "Open", Some(fun _ -> Action.Chain []), None, None, None, None)

let private columnKindButtonGroup: CellKindErased<obj> =
    CellKindErased.ButtonGroup
        [ { Defaults.buttonGroupItem with
              Label = TextSource.Literal "Approve"
              OnClick = Some(fun _ -> Action.Chain []) }
          { Defaults.buttonGroupItem with
              Label = TextSource.Literal "Reject"
              OnClick = Some(fun _ -> Action.Chain []) } ]

let private columnKindPill (field: string) : CellKindErased<obj> =
    CellKindErased.TonedPill(field, Map [ "eng", ToneVariant.Info; "sales", ToneVariant.Success ], ToneVariant.Default)

/// Phase 1909 — the CONTROL: a sortable, exportable grid with a Text and a
/// Numeric column, a TonedPill whose own field the pipeline produces, and a
/// Button and a ButtonGroup column that declare NO field. Clean outright — no
/// FUARAN077 on the field-less action columns — and graded checked.
[<NodeFixture "Visualisation/DataGrid (Phase 1909 - the CONTROL: field-less Button and ButtonGroup action columns and a grounded TonedPill; clean, graded checked)">]
let gridActionColumnClean: Node<obj> =
    columnKindGrid
        "grid-action-column-clean"
        [ columnKindColumn "Department" (Some "dept") CellKindErased.Text
          columnKindColumn "Total" (Some "total") CellKindErased.Numeric
          columnKindColumn "Team" (Some "dept") (columnKindPill "dept")
          columnKindColumn "Open" None columnKindButton
          columnKindColumn "Review" None columnKindButtonGroup ]

/// Phase 3363 (D107) — bound DataGrid with declarative row-varying action cells
/// (`whenField`, `whenEquals`, `disabledField`, `labelField`) on both `ButtonGroup`
/// and `Button` columns, exercising mixed active/archived/pending rows, disabled
/// pending state, dynamic label overrides with fallback, hidden `Button` cell, and
/// a zero-visible-buttons `ButtonGroup` row.
[<NodeFixture "Visualisation/DataGrid (Phase 3363 - row-varying Button and ButtonGroup action cells via whenField, whenEquals, disabledField, labelField)">]
let gridRowVaryingActions: Node<obj> =
    let table: Fuaran.Core.Table =
        { Schema =
            [ Fuaran.Core.Field.create "name" Fuaran.Core.ColumnType.StringType
              Fuaran.Core.Field.create "status" Fuaran.Core.ColumnType.StringType
              Fuaran.Core.Field.create "isPending" Fuaran.Core.ColumnType.BoolType
              Fuaran.Core.Field.create "canPromote" Fuaran.Core.ColumnType.BoolType
              Fuaran.Core.Field.create "archiveLabel" Fuaran.Core.ColumnType.StringType
              Fuaran.Core.Field.create "promoteLabel" Fuaran.Core.ColumnType.StringType ]
          Columns =
            [ Fuaran.Core.Column.ofStrs
                  "name"
                  (Fuaran.Core.Vector.ofList [ "Alpha"; "Beta"; "Gamma"; "Delta" ])
                  Fuaran.Core.AllValid
              Fuaran.Core.Column.ofStrs
                  "status"
                  (Fuaran.Core.Vector.ofList [ "active"; "active"; "archived"; "pending" ])
                  Fuaran.Core.AllValid
              Fuaran.Core.Column.ofBools
                  "isPending"
                  (Fuaran.Core.Vector.ofList [ false; true; false; false ])
                  Fuaran.Core.AllValid
              Fuaran.Core.Column.ofBools
                  "canPromote"
                  (Fuaran.Core.Vector.ofList [ true; false; false; false ])
                  Fuaran.Core.AllValid
              Fuaran.Core.Column.ofStrs
                  "archiveLabel"
                  (Fuaran.Core.Vector.ofList [ ""; "Archiving..."; ""; "" ])
                  Fuaran.Core.AllValid
              Fuaran.Core.Column.ofStrs
                  "promoteLabel"
                  (Fuaran.Core.Vector.ofList [ "Promote now"; ""; ""; "" ])
                  Fuaran.Core.AllValid ] }

    node
        "grid-row-varying-actions"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = Binding.Transform(TransformSource.Data(Fuaran.Core.Embedded table), [], None)
                RowKeyField = Some "name"
                Columns =
                    [ columnKindColumn "Name" (Some "name") CellKindErased.Text
                      columnKindColumn
                          "Status"
                          (Some "status")
                          (CellKindErased.TonedPill(
                              "status",
                              Map [ "active", ToneVariant.Success; "archived", ToneVariant.Info ],
                              ToneVariant.Default
                          ))
                      columnKindColumn
                          "Actions"
                          None
                          (CellKindErased.ButtonGroup
                              [ { Defaults.buttonGroupItem with
                                    Label = TextSource.Literal "Archive"
                                    OnClick = Some(fun _ -> Action.Chain [])
                                    WhenField = Some "status"
                                    WhenEquals = Some "active"
                                    DisabledField = Some "isPending"
                                    LabelField = Some "archiveLabel" }
                                { Defaults.buttonGroupItem with
                                    Label = TextSource.Literal "Restore"
                                    OnClick = Some(fun _ -> Action.Chain [])
                                    WhenField = Some "status"
                                    WhenEquals = Some "archived"
                                    DisabledField = Some "isPending" }
                                { Defaults.buttonGroupItem with
                                    Label = TextSource.Literal "Delete"
                                    OnClick = Some(fun _ -> Action.Chain [])
                                    WhenField = Some "status"
                                    WhenEquals = Some "archived"
                                    DisabledField = Some "isPending" } ])
                      columnKindColumn
                          "Promote"
                          None
                          (CellKindErased.Button(
                              TextSource.Literal "Promote",
                              Some(fun _ -> Action.Chain []),
                              Some "canPromote",
                              None,
                              Some "isPending",
                              Some "promoteLabel"
                          )) ] }
        ))
        None

/// Phase 3340 (D117) — hierarchical expandable multi-column `DataGrid` treegrid
/// (`parentKeyField` + `expandedStateKey`) over a 3-level account roll-up plus an
/// orphan row promoted cleanly to level 1, exercising WAI-ARIA `role="treegrid"`,
/// `aria-level`, `aria-expanded` on parent rows only, lead-column indentation
/// and toggle/spacer affordances, and the deterministic static-expanded SSR floor.
[<NodeFixture "Visualisation/DataGrid (Phase 3340 - hierarchical expandable multi-column treegrid via parentKeyField and expandedStateKey)">]
let datagridTreegrid1: Node<obj> =
    let table: Fuaran.Core.Table =
        { Schema =
            [ Fuaran.Core.Field.create "id" Fuaran.Core.ColumnType.StringType
              Fuaran.Core.Field.create "parentId" Fuaran.Core.ColumnType.StringType
              Fuaran.Core.Field.create "account" Fuaran.Core.ColumnType.StringType
              Fuaran.Core.Field.create "budget" Fuaran.Core.ColumnType.FloatType
              Fuaran.Core.Field.create "status" Fuaran.Core.ColumnType.StringType ]
          Columns =
            [ Fuaran.Core.Column.ofStrs
                  "id"
                  (Fuaran.Core.Vector.ofList [ "opex"; "eng"; "platform"; "ops"; "capex"; "orphan-adj" ])
                  Fuaran.Core.AllValid
              Fuaran.Core.Column.ofStrs
                  "parentId"
                  (Fuaran.Core.Vector.ofList [ ""; "opex"; "eng"; "opex"; ""; "legacy-root" ])
                  Fuaran.Core.AllValid
              Fuaran.Core.Column.ofStrs
                  "account"
                  (Fuaran.Core.Vector.ofList
                      [ "Operating Expenses"
                        "Engineering"
                        "Platform Infrastructure"
                        "Operations"
                        "Capital Expenditure"
                        "Unmapped Adjustment" ])
                  Fuaran.Core.AllValid
              Fuaran.Core.Column.ofFloats
                  "budget"
                  (Fuaran.Core.Vector.ofList [ 950000.0; 600000.0; 250000.0; 350000.0; 400000.0; 15000.0 ])
                  Fuaran.Core.AllValid
              Fuaran.Core.Column.ofStrs
                  "status"
                  (Fuaran.Core.Vector.ofList [ "on-track"; "on-track"; "review"; "on-track"; "on-track"; "review" ])
                  Fuaran.Core.AllValid ] }

    node
        "datagrid-treegrid-1"
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = Binding.Transform(TransformSource.Data(Fuaran.Core.Embedded table), [], None)
                RowKeyField = Some "id"
                ParentKeyField = Some "parentId"
                ExpandedStateKey = Some "accounts-expanded"
                Columns =
                    [ columnKindColumn "Account" (Some "account") CellKindErased.Text
                      { (columnKindColumn "Budget" (Some "budget") CellKindErased.Numeric) with
                          Format = CellFormat.Currency("USD", Some 0, None) }
                      columnKindColumn
                          "Status"
                          (Some "status")
                          (CellKindErased.TonedPill(
                              "status",
                              Map [ "on-track", ToneVariant.Success; "review", ToneVariant.Warning ],
                              ToneVariant.Default
                          )) ] }
        ))
        None

/// Phase 1909 — FUARAN163: the shape emitters were steered into — a Button
/// column carrying an invented `field: "action"`, which the pipeline does not
/// produce. The ONE finding is the "drop it" warning; FUARAN114 does not fire,
/// because nothing reads an action column's field.
[<NodeFixture "Visualisation/DataGrid (Phase 1909 - FUARAN163: a Button action column declaring a field; the only finding, no FUARAN114)">]
let gridActionColumnField: Node<obj> =
    columnKindGrid
        "grid-action-column-field"
        [ columnKindColumn "Department" (Some "dept") CellKindErased.Text
          columnKindColumn "Actions" (Some "action") columnKindButton ]

/// Phase 1909 — FUARAN114's TonedPill sub-case: the pill's OWN field names
/// `status`, which the closed walk proves the pipeline does not produce. The one
/// finding is at `$.kind.columns[1].kind.field`.
[<NodeFixture "Visualisation/DataGrid (Phase 1909 - FUARAN114 TonedPill sub-case: the pill's own field names a column the pipeline does not produce)">]
let gridTonedPillUngrounded: Node<obj> =
    columnKindGrid
        "grid-toned-pill-ungrounded"
        [ columnKindColumn "Department" (Some "dept") CellKindErased.Text
          columnKindColumn "Status" (Some "dept") (columnKindPill "status") ]


// ─── Constrained-emitter vectors (Phase 2451 — WIRE_FORMAT §11.4) ────────────
//
// What a constrained emitter writes is BYTES: a device compiles its panel in as a
// constant string of canonical JSON and emits it as its first frame, then emits
// small ops for the readings that change. So these vectors are authored as the
// bytes such an emitter writes, and decoded here only so the ordinary registry
// carries them: the reference encoder re-encodes each one into the corpus, and a
// vector that is not already canonical changes on that re-encode, which the
// round-trip leg of every codec host then reports. They are the `panel@1.1`
// revision's vectors, declared in `Corpus.emitterProfiles`; the `panel@1.0`
// revision's alias-shim vectors are the `lenient-2451-*` entries of
// `LenientFixtures.all`. Integers only, and inside the revision's declared subset:
// the emitter-acceptance leg (`SchemaConformanceTests`) checks both on the
// committed bytes.

let private emittedNode (bytes: string) : Node<obj> =
    match Fuaran.UI.Ops.JsonDecode.decodeNodeObj bytes with
    | Ok n -> n
    | Error e -> failwithf "emitter vector does not decode: %s at %s (%s)" e.Code e.Path e.Message

let private emittedOp (bytes: string) : TreeOp<obj> =
    match Fuaran.UI.Ops.JsonDecode.decodeOp bytes with
    | Ok op -> op
    | Error e -> failwithf "emitter frame does not decode: %s at %s (%s)" e.Code e.Path e.Message

/// The panel a constrained emitter writes as its first frame: a heading, one
/// reading, a status badge, a command button and a two-field schedule form.
[<Literal>]
let private emitterPanelBytes =
    """{"id":"emitter-panel","kind":{"$type":"Box","children":[{"id":"panel-title","kind":{"$type":"Heading","level":2,"text":"Cold room 3"}},{"id":"panel-temp","kind":{"$type":"Metric","label":"Temperature","value":{"$type":"Static","value":4}}},{"id":"panel-status","kind":{"$type":"Badge","label":"Cooling"},"style":{"tone":"Success"}},{"id":"panel-defrost","kind":{"$type":"Button","label":"Start defrost","onClick":{"$type":"Dispatch"}}},{"id":"panel-schedule","kind":{"$type":"Form","fields":[{"id":"minutes","kind":{"$type":"Number","value":{"$type":"Static","value":45}},"label":"Minutes","required":true},{"id":"start","kind":{"$type":"DateTime","value":{"$type":"Static","value":"06:00"},"variant":"Time"},"label":"Start at"}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Schedule"}}],"layout":{"$type":"Flex","direction":"Vertical"}}}"""

[<NodeFixture "Display/Divider (Phase 3159 — unlabelled horizontal)">]
let dividerBasic: Node<obj> =
    node
        "divider-1"
        (NodeKind.Divider
            { Defaults.divider with
                Label = None
                Orientation = Orientation.Horizontal })
        None

[<NodeFixture "Display/Divider (Phase 3159 — labelled vertical)">]
let dividerLabelled: Node<obj> =
    node
        "divider-labelled-1"
        (NodeKind.Divider
            { Defaults.divider with
                Label = Some(TextSource.Literal "OR")
                Orientation = Orientation.Vertical })
        None

[<NodeFixture "Layout/Box landmarks (Phase 3159 — all 7 semantic BoxRole cases)">]
let boxLandmarks: Node<obj> =
    let leaf (id: string) (text: string) =
        node
            id
            (NodeKind.Markdown
                { Defaults.markdown with
                    Text = TextSource.Literal text })
            None

    node
        "box-landmarks-1"
        (NodeKind.Box
            { Defaults.box with
                Role = BoxRole.Main
                Layout = BoxLayout.Flex(Orientation.Vertical, false, None)
                Children =
                    [ node
                          "box-landmarks-header"
                          (NodeKind.Box
                              { Defaults.box with
                                  Role = BoxRole.Header
                                  Children = [ leaf "lm-h-text" "Top bar" ] })
                          None
                      node
                          "box-landmarks-nav"
                          (NodeKind.Box
                              { Defaults.box with
                                  Role = BoxRole.Navigation
                                  Children = [ leaf "lm-n-text" "Nav links" ] })
                          None
                      node
                          "box-landmarks-section"
                          (NodeKind.Box
                              { Defaults.box with
                                  Role = BoxRole.Section
                                  Heading = Some(TextSource.Literal "Overview")
                                  Children = [ leaf "lm-s-text" "Primary content" ] })
                          None
                      node
                          "box-landmarks-aside"
                          (NodeKind.Box
                              { Defaults.box with
                                  Role = BoxRole.Aside
                                  Children = [ leaf "lm-a-text" "Sidebar" ] })
                          None
                      node
                          "box-landmarks-footer"
                          (NodeKind.Box
                              { Defaults.box with
                                  Role = BoxRole.Footer
                                  Children = [ leaf "lm-f-text" "Footnotes" ] })
                          None ] })
        None

[<NodeFixture "Emitter/panel@1.1 (Phase 2451 — the panel document a constrained emitter writes as its first frame: integers only, inside the declared subset)">]
let emitterPanel: Node<obj> = emittedNode emitterPanelBytes

[<OpFixture "Emitter-ReplaceRoot">]
let opEmitterReplaceRoot: TreeOp<obj> =
    emittedOp ("""{"$type":"ReplaceRoot","node":""" + emitterPanelBytes + "}")

[<OpFixture "Emitter-ReplaceBinding">]
let opEmitterReplaceBinding: TreeOp<obj> =
    emittedOp
        """{"$type":"ReplaceBinding","binding":{"$type":"Static","value":5},"slot":"Value","target":"panel-temp"}"""

[<OpFixture "Emitter-UpdateProp">]
let opEmitterUpdateProp: TreeOp<obj> =
    emittedOp """{"$type":"UpdateProp","path":"Label","target":"panel-status","value":"Defrosting"}"""

[<OpFixture "Emitter-InsertChild">]
let opEmitterInsertChild: TreeOp<obj> =
    emittedOp
        """{"$type":"InsertChild","child":{"id":"panel-alarm","kind":{"$type":"Callout","body":"Door open"},"style":{"tone":"Critical"}},"parentId":"emitter-panel"}"""

[<OpFixture "Emitter-RemoveNode">]
let opEmitterRemoveNode: TreeOp<obj> =
    emittedOp """{"$type":"RemoveNode","target":"panel-alarm"}"""

/// Every node fixture, read off the `[<NodeFixture>]` attributes on the declarations above
/// (Phase 2066): a fixture registers where it is declared, so adding one is one edit and this
/// registry cannot lag the declarations. `stdlibFragments` is its own list literal.
let allNodes: (string * Node<obj>) list =
    declared<NodeFixtureAttribute, Node<obj>> _.Label @ stdlibFragments

[<OpFixture "ReplaceRoot">]
let opReplaceRoot: TreeOp<obj> = TreeOp.ReplaceRoot composite

/// Every op fixture, read off the `[<OpFixture>]` attributes (Phase 2066). The label is the
/// fixture id and therefore the FILENAME: id-safe tokens only, on the
/// `UpdateProp-nested-badindex` pattern, never prose.
let allOps: (string * TreeOp<obj>) list =
    declared<OpFixtureAttribute, TreeOp<obj>> _.Label

// ─── §21 shape-limit payloads (wire STRINGS, not `Node` values) ──────────────
//
// The WIRE_FORMAT §21 limit fixtures are built as text for the reason
// `LimitTests.fs` states at its head: assembling a `MaxDepth`-deep tree as an F#
// value proves nothing about the decoder, and one level PAST the bound overflows
// the stack while BUILDING the input. They also carry corpus ids that are not
// their root node's id (`limit-node-depth-at-max` vs `n0`), which `allNodes`
// cannot express — there the id is derived from the node.
//
// They live here so `Corpus.emit` OWNS them. Before this they were authored
// straight into the corpus, and since the emitter rewrites the payload
// directories wholesale, EVERY regeneration deleted the five payloads and
// dropped their manifest rows — leaving fixtures the corpus carried and no host
// could reproduce, and a `--emit-corpus` that silently shrank the shared
// conformance surface. `Fixtures.storedNodes` + the four `RejectFixtures`
// entries beside it close that by construction; the byte-parity pin in
// `RoundTripTests` holds the generators to the committed bytes, so a drift fails
// loudly rather than rewriting the corpus on the next regen.

/// A canonical-wire `Box` chain exactly `boxes` nodes deep: `boxes - 1` wrapper
/// boxes `n0`…`n{boxes-2}` around an empty `leaf` box. Byte-identical to
/// `CanonicalJson.encodeNode` on this shape (Ordinal-sorted keys,
/// omit-when-default), so a within-limit chain is a genuinely decodable tree and
/// not merely something the decoder tolerates.
let boxChain (boxes: int) : string =
    let box (id: string) (children: string) =
        "{\"id\":\""
        + id
        + "\",\"kind\":{\"$type\":\"Box\",\"children\":["
        + children
        + "],\"layout\":{\"$type\":\"Flex\",\"direction\":\"Vertical\"}}}"

    let mutable acc = box "leaf" ""

    for i in boxes - 2 .. -1 .. 0 do
        acc <- box ("n" + string i) acc

    acc

/// Phase 2328 — a tree exactly `boxes` nodes deep whose deep path runs through a
/// node a KIND holds in a named arm rather than through an ordered child list.
/// The root is a `Box` holding one `Switch` (`arm = "switch-case"`, the deep
/// chain is its only case's child) or one `ErrorBoundary`
/// (`arm = "errorboundary-fallback"`, the deep chain is its fallback); the other
/// arm holds one Markdown leaf, and the chain below the arm is
/// `boxChain (boxes - 2)`, so the node depth is `boxes`. A §21 depth walk (and an
/// island walk) that descends only ordered child lists never sees the deep path
/// (fuaran#2297, the reference's kind-held reach). The root is a `Box` so the
/// tree is not a leaf: a leaf fixture is a building block other suites nest
/// inside a deeper synthetic tree, and this one is already at the bound.
///
/// Every id is prefixed by the arm's (`sw-` / `eb-`), so neither tree shares a
/// node id with `limit-node-depth-at-max` or with each other: a corpus pair or a
/// synthetic tree built from several fixtures must not read one fixture's nodes
/// as another's survivors.
let armDepthChain (arm: string) (boxes: int) : string =
    let prefixed (p: string) =
        (boxChain (boxes - 2))
            .Replace("\"id\":\"n", "\"id\":\"" + p + "-n")
            .Replace("\"id\":\"leaf\"", "\"id\":\"" + p + "-leaf\"")

    let other (p: string) =
        "{\"id\":\""
        + p
        + "-other\",\"kind\":{\"$type\":\"Markdown\",\"text\":\"Other arm\"}}"

    let root (p: string) (held: string) =
        "{\"id\":\""
        + p
        + "-root\",\"kind\":{\"$type\":\"Box\",\"children\":["
        + held
        + "],\"layout\":{\"$type\":\"Flex\",\"direction\":\"Vertical\"}}}"

    match arm with
    | "switch-case" ->
        root
            "sw"
            ("{\"id\":\"sw\",\"kind\":{\"$type\":\"Switch\",\"cases\":[{\"child\":"
             + prefixed "sw"
             + ",\"match\":\"a\"}],\"default\":"
             + other "sw"
             + ",\"stateKey\":\"view\"}}")
    | "errorboundary-fallback" ->
        root
            "eb"
            ("{\"id\":\"eb\",\"kind\":{\"$type\":\"ErrorBoundary\",\"child\":"
             + other "eb"
             + ",\"fallback\":"
             + prefixed "eb"
             + "}}")
    | unknown -> invalidArg (nameof arm) (sprintf "armDepthChain: no arm %s" unknown)

/// Phase 1120 — `rows` levels of nested `TreeItem`, inside ONE `Tree` node.
///
/// The point of the shape: it consumes exactly ONE level of node depth however
/// deep it goes, so the node bound cannot see it, and at 25 rows it is roughly
/// 50 levels of JSON — nowhere near the 256 syntactic bound either. It is
/// `TreeOp.Batch`'s situation exactly (§21.5's implementers' note), which is why
/// the item axis is counted on its own.
let treeItemChain (rows: int) : string =
    let mutable acc = """{"id":"leaf","label":"Leaf"}"""

    for i in rows - 2 .. -1 .. 0 do
        acc <- "{\"children\":[" + acc + "],\"id\":\"r" + string i + "\",\"label\":\"Row\"}"

    "{\"id\":\"t\",\"kind\":{\"$type\":\"Tree\",\"items\":[" + acc + "]}}"

/// Phase 3035 — `depth` nested Shape levels (`depth - 1` Group wrappers around a Circle leaf)
/// inside a canonical Drawing node (`Drawing` style/viewBox matching `drawing-1.json`).
let shapeGroupChain (depth: int) : string =
    let mutable acc = """{"$type":"Circle","cx":5,"cy":5,"r":2,"style":{}}"""

    for _ in 1 .. depth - 1 do
        acc <- "{\"$type\":\"Group\",\"children\":[" + acc + "],\"style\":{}}"

    "{\"id\":\"sg\",\"kind\":{\"$type\":\"Drawing\",\"shapes\":["
    + acc
    + "],\"style\":{},\"viewBox\":{\"height\":100,\"minX\":0,\"minY\":0,\"width\":200}}}"

/// Phase 3035 — `depth` nested Binding levels (`depth - 1` Local wrappers around Static("ok"))
/// inside a canonical Form.fields[0].Text value slot.
let bindingLocalChain (depth: int) : string =
    let mutable acc = """{"$type":"Static","value":"ok"}"""

    for _ in 1 .. depth - 1 do
        acc <-
            "{\"$type\":\"Local\",\"flushOn\":{\"$type\":\"OnBlur\"},\"format\":\"<closure>\",\"initialFrom\":"
            + acc
            + ",\"parse\":\"<closure>\"}"

    "{\"id\":\"lb\",\"kind\":{\"$type\":\"Form\",\"fields\":[{\"id\":\"f\",\"kind\":{\"$type\":\"Text\",\"value\":"
    + acc
    + "},\"label\":\"F\"}],\"onSubmit\":{\"$type\":\"Chain\",\"ops\":[]},\"submitLabel\":\"Save\"}}"

/// Fuaran-UI Phase 1662 — a canonical-wire `DataGrid` whose `Binding.Transform`
/// pipeline carries ONE step embedding an expression of exactly `nodes`
/// `ColExpr` nodes: a `coalesce` over `nodes - 1` copies of `leaf`.
///
/// `slot` is `"derive"` (member `expr`, plus a `name`) or `"filter"` (member
/// `pred`). `coalesce` rather than a nested chain deliberately: the shape is
/// WIDE, so a 513-node expression stays about four levels of JSON and the
/// vector isolates §21.8's node bound from §21.1's syntactic depth bound — a
/// past-the-bound vector that also breached max JSON depth would prove nothing
/// about which limit refused it.
///
/// Byte-identical to `CanonicalJson.encodeNode` on this shape (Ordinal-sorted
/// keys, omit-when-default), so the at-the-bound vector is a genuinely
/// decodable tree and not merely something the decoder tolerates.
/// `bindsParam` adds the `params` entry binding `p`, which the `param`-leafed
/// bypass vector needs so that the only thing wrong with it is its size.
let pipelineExprNode (nodeId: string) (slot: string) (leaf: string) (bindsParam: bool) (nodes: int) : string =
    let exprs = List.replicate (nodes - 1) leaf |> String.concat ","
    let expr = "{\"$type\":\"coalesce\",\"exprs\":[" + exprs + "]}"

    let step =
        if slot = "filter" then
            "{\"$type\":\"filter\",\"pred\":" + expr + "}"
        else
            "{\"$type\":\"derive\",\"expr\":" + expr + ",\"name\":\"d\"}"

    let paramsMember =
        if bindsParam then
            "\"params\":[{\"from\":{\"$type\":\"State\",\"key\":\"k\"},\"name\":\"p\"}],"
        else
            ""

    "{\"id\":\""
    + nodeId
    + "\",\"kind\":{\"$type\":\"DataGrid\",\"columns\":[],\"rowKeyField\":\"a\",\"source\":{\"$type\":\"Transform\","
    + paramsMember
    + "\"pipeline\":["
    + step
    + "],\"source\":{\"columns\":{\"a\":{\"validity\":[true],\"values\":[1]}},\"schema\":[{\"name\":\"a\",\"type\":\"int\"}]}}}}"

/// Phase 1662 — the repeated leaf of `pipelineExprNode`: a reference to the
/// source's only column, which is what a pipeline expression ordinarily reads.
let pipelineExprColLeaf = "{\"$type\":\"col\",\"name\":\"a\"}"

/// Phase 1662 — the repeated leaf of the BYPASS vector: a `param` reference, so
/// the wrapped expression is exactly the shape `Binding.Expr` refuses (an `Expr`
/// admits no `col`) and the vector is the bypass rather than a merely oversized
/// pipeline expression.
let pipelineExprParamLeaf = "{\"$type\":\"param\",\"name\":\"p\"}"

/// `batches` nested `TreeOp.Batch` ops around a single innermost `RemoveNode`,
/// so the document is `batches + 1` op levels deep and carries no nodes at all —
/// the op nesting axis on its own (§21.5).
let batchChain (batches: int) : string =
    let mutable acc = """{"$type":"RemoveNode","target":"x"}"""

    for _ in 1..batches do
        acc <- "{\"$type\":\"Batch\",\"ops\":[" + acc + "]}"

    acc

/// Node fixtures whose payload is a stored wire string rather than an encoded
/// `Node` value, keyed by an explicit corpus id. `(id, description, payload)` —
/// the description is the manifest row verbatim.
let storedNodes: (string * string * string) list =
    [ "limit-node-depth-at-max",
      "§21 max node depth — a tree at EXACTLY the limit (24 levels). Rule 1: every conformant host MUST decode this; refusing it is non-conformance, not conservatism",
      boxChain Fuaran.UI.WireLimits.MaxDepth
      "limit-tree-item-depth-at-max",
      "§21.5 the tree-item axis — a tree nesting rows at EXACTLY the limit (24 levels) inside ONE node. Rule 1: every conformant host MUST decode this. Its past-the-bound twin is `reject-limit-tree-item-depth`",
      treeItemChain Fuaran.UI.WireLimits.MaxDepth
      "limit-expr-nodes-pipeline-at-max",
      "§21.8 max expression nodes, on the PIPELINE surface — a `derive` step whose expression carries EXACTLY the limit (512 ColExpr nodes: one `coalesce` over 511 column references). Rule 1: every conformant host MUST decode this; its past-the-bound twins are `reject-limit-expr-nodes-derive` / `-filter` / `-transform-bypass`. Wide rather than deep on purpose, so the vector isolates the node bound from the syntactic-depth bound (Fuaran-UI Phase 1662)",
      pipelineExprNode
          "limit-expr-nodes-pipeline-at-max"
          "derive"
          pipelineExprColLeaf
          false
          Fuaran.UI.WireLimits.MaxExprNodes
      // Fuaran-UI Phase 1666 — §21.9's accept half. It is a stored payload for
      // the same reason as its neighbours (the corpus id is not the root node's
      // id), and it is the half that matters most here: a §7.1-shaped reading of
      // the slot would refuse this too, and rule 1 says refusing it is
      // non-conformance rather than caution.
      "limit-skeleton-rows-at-max",
      "§21.9 max skeleton rows — a Skeleton at EXACTLY the limit (10 000 rows). Rule 1: every conformant host MUST decode this. Its past-the-bound twin is `reject-limit-skeleton-rows`",
      sprintf """{"id":"s","kind":{"$type":"Skeleton","rows":%d}}""" Fuaran.UI.WireLimits.MaxSkeletonRows
      // Phase 2328 — the depth bound counted through a kind-held arm (fuaran#2297).
      "limit-node-depth-at-max-switch-case",
      "§21 max node depth through a Switch case — a tree at EXACTLY the limit (24 levels) whose deep path is the only case's child. Rule 1: every conformant host MUST decode this. Its past-the-bound twin is `reject-limit-node-depth-switch-case`",
      armDepthChain "switch-case" Fuaran.UI.WireLimits.MaxDepth
      "limit-node-depth-at-max-errorboundary-fallback",
      "§21 max node depth through an ErrorBoundary fallback — a tree at EXACTLY the limit (24 levels) whose deep path is the fallback. Rule 1: every conformant host MUST decode this. Its past-the-bound twin is `reject-limit-node-depth-errorboundary-fallback`",
      armDepthChain "errorboundary-fallback" Fuaran.UI.WireLimits.MaxDepth
      // Phase 2328 — prototype-safe wire keys (fuaran#1931): the names a
      // JavaScript object inherits, used as open-map keys, a state key, a row
      // field and plain text. A host that reads a wire map through an object's
      // prototype chain, or writes one onto it, decodes a different document.
      "proto-safe-keys",
      "Prototype-safe wire keys (fuaran#1931) — `__proto__`, `constructor` and `toString` as a TonedPill map's keys, a state key, a row field and its key field, and a column label. Every host must round-trip the document byte for byte: the keys are data, never members of the host's own object model",
      """{"id":"proto-safe-keys","kind":{"$type":"DataGrid","columns":[{"field":"constructor","kind":{"$type":"TonedPill","field":"constructor","map":{"__proto__":"Info","constructor":"Success","toString":"Warning"}},"label":"__proto__"}],"rowKeyField":"constructor","source":{"$type":"State","defaultValue":[{"constructor":"__proto__"}],"key":"__proto__"}}}"""
      // Phase 3035 — §21.5 / §21.12 nested Shape.Group and nested Binding boundaries at MaxDepth = 24.
      "limit-shape-group-depth-at-max",
      "§21.5 the shape-group axis — a Drawing nesting Shape.Group at EXACTLY the limit (24 levels). Rule 1: every conformant host MUST decode and SVG-render this. Its past-the-bound twin is `reject-limit-shape-group-depth`",
      shapeGroupChain Fuaran.UI.WireLimits.MaxDepth
      "limit-binding-depth-at-max",
      "§21.5 the binding-nesting axis — a Binding.Local chain at EXACTLY the limit (24 levels). Rule 1: every conformant host MUST decode and resolve this. Its past-the-bound twin is `reject-limit-binding-depth`",
      bindingLocalChain Fuaran.UI.WireLimits.MaxDepth ]
