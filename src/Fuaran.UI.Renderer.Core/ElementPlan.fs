module Fuaran.UI.Renderer.ElementPlan

open Fuaran.UI
open Fuaran.UI.Types

// ============================================================================
//  ElementPlan — what a node renders as, computed once for both renderers
//  (Phase 2108).
//
//  The client renderer (Feliz, React) and the server renderer (Feliz.ViewEngine,
//  an HTML string) used to be two hand-synchronised copies of one per-kind
//  match, coupled only by parity tests. A PLAN is the element tree a kind
//  renders — tag, attributes in emission order, inline style declarations,
//  content — as plain data, computed here from the node and its resolved
//  values, and emitted twice: once by each renderer's `Emit` module. The two
//  element libraries share the shape this needs (an element is a tag plus a
//  property list; a property is an attribute, the children, or the text), so
//  one plan is emittable by both.
//
//  `'E` is the EMITTER's own element type. Whatever a renderer has already
//  rendered for itself — a nested node, a kind body, a state slot — rides into
//  a plan as `Plan.Host`, so this module never names either element library.
//
//  What a plan does NOT carry, by design:
//    * event handlers — attachment is the client emitter's act; the server
//      renders every affordance inert (no runtime to dispatch to);
//    * hydration markers, render-failure telemetry, the tooltip dismissal
//      listener, depth tracking and the CSP collector — each renderer's own
//      concern, kept in its `Render.fs`.
//
//  FSharp.Core only and Fable-portable, like the rest of this project.
// ============================================================================

/// One property of a planned element, in emission order.
[<RequireQualifiedAccess>]
type Prop =
    /// An HTML attribute, spelled as it lands in the document (`class`, not
    /// `className`; `aria-label`, `data-*`, `tabindex`).
    | Attr of name: string * value: string
    /// Inline style declarations in CANONICAL CSS spelling (kebab-case keys,
    /// the `Csp.Declarations` values). The client emitter camel-cases the keys
    /// for React's style object; the server writes them verbatim.
    | Style of declarations: (string * string) list
    /// A boolean attribute that is present (Phase 2278): `disabled`, `hidden`,
    /// `open`. Each emitter writes it in its element library's own boolean
    /// spelling, which is what keeps the served HTML byte-identical to the
    /// pre-plan emission and gives React a real boolean (an empty string is a
    /// FALSE boolean to React, so `hidden=""` written as a plain attribute was
    /// dropped on the client).
    | Flag of name: string
    /// A named point where the CLIENT attaches behaviour (Phase 2278). The plan
    /// names the point and the item it belongs to (`"tab-select"`, `"3"`); the
    /// client emitter asks the arm's resolver closure for the handler
    /// properties, so the plan carries no handler type. The server emitter
    /// writes nothing for it: every affordance it serves is inert.
    | Behaviour of point: string * key: string
    /// A control's current value (Phase 2290). The client writes React's
    /// controlled `value`; the server writes what the document can show — the
    /// `value` attribute on an input, the escaped text content of a
    /// `<textarea>`, and nothing on a `<select>`, whose selection rides its
    /// options (`Selected`), because HTML ignores a `value` attribute on both.
    | Value of string
    /// A multi-select's current values: React's controlled `value` array on
    /// the client; nothing on the server, where the options carry `Selected`.
    | Values of string list
    /// A checkable control's state: React's controlled `checked` on the
    /// client; on the server the `checked` attribute in `served` spelling,
    /// only when on.
    | Checked of on: bool * served: string
    /// An `<option>` that is chosen: `selected="selected"` on the server;
    /// nothing on the client, where the `<select>`'s `Value` decides.
    | Selected

/// What a planned element contains.
[<RequireQualifiedAccess>]
type Content<'E> =
    /// No children at all.
    | Empty
    /// A single escaped text child.
    | Text of string
    /// Child plans, in document order.
    | Children of Plan<'E> list
    /// Pre-built markup from a shared Core builder (Markdown, DrawingSvg,
    /// MathMl, CodeHighlight). The client emitter passes it through Trusted
    /// Types; the server writes it raw.
    | InnerHtml of string

/// A planned element tree.
and [<RequireQualifiedAccess>] Plan<'E> =
    | Element of ElementSpec<'E>
    /// A bare text node.
    | TextNode of string
    /// Nothing at all (the empty element).
    | Nothing
    /// An element the emitting renderer has already built for itself.
    | Host of 'E

/// One planned element.
and ElementSpec<'E> =
    {
        Tag: string
        Props: Prop list
        /// The reconciliation key a repeated child carries. React reads it; it is
        /// not a DOM attribute, so the server emitter drops it.
        Key: string option
        Content: Content<'E>
    }

[<RequireQualifiedAccess>]
module Plan =

    /// An element with no key.
    let element (tag: string) (props: Prop list) (content: Content<'E>) : Plan<'E> =
        Plan.Element
            { Tag = tag
              Props = props
              Key = None
              Content = content }

    /// An element carrying only a class and a text child — the commonest leaf.
    let classText (tag: string) (className: string) (text: string) : Plan<'E> =
        element tag [ Prop.Attr("class", className) ] (Content.Text text)

    /// An element carrying only a class and child plans.
    let classChildren (tag: string) (className: string) (children: Plan<'E> list) : Plan<'E> =
        element tag [ Prop.Attr("class", className) ] (Content.Children children)

    /// Attribute pairs as plan properties.
    let attrs (pairs: (string * string) list) : Prop list = pairs |> List.map Prop.Attr

    /// `Some x` → the plan `f x`; `None` → nothing.
    let ofOption (f: 'a -> Plan<'E>) (value: 'a option) : Plan<'E> =
        match value with
        | Some v -> f v
        | None -> Plan.Nothing

/// The tags an HTML serialiser writes as void elements (no closing tag). The
/// server emitter routes these through its void-element constructor, which is
/// the set its element library's own `Html.*` members use.
let voidTags: Set<string> =
    Set.ofList
        [ "base"
          "br"
          "col"
          "hr"
          "img"
          "input"
          "link"
          "meta"
          "param"
          "source"
          "track"
          "wbr" ]

/// `foo-bar-baz` → `fooBarBaz`: a canonical CSS property name in the spelling
/// React's style object requires. Custom properties (`--x`) pass unchanged.
let private camelCased (property: string) : string =
    if property.StartsWith "--" then
        property
    else
        let parts = property.Split '-'

        parts
        |> Array.mapi (fun i part ->
            if i = 0 || part.Length = 0 then
                part
            else
                string (System.Char.ToUpperInvariant part.[0]) + part.Substring 1)
        |> String.concat ""

// Phase 2548 — the client asks for the same few property names on every render of
// every styled element, so it keeps each answer. Browser-only: the client is its one
// caller and is single-threaded. Bounded by a clear at the bound, as the client's
// markup prop cache is: a stream of distinct custom properties is the case it is for.
#if FABLE_COMPILER
let private camelCaseCache = System.Collections.Generic.Dictionary<string, string>()

[<Literal>]
let private CamelCaseCacheBound = 1024
#endif

let camelCaseProperty (property: string) : string =
#if FABLE_COMPILER
    match camelCaseCache.TryGetValue property with
    | true, spelled -> spelled
    | _ ->
        if camelCaseCache.Count >= CamelCaseCacheBound then
            camelCaseCache.Clear()

        let spelled = camelCased property
        camelCaseCache[property] <- spelled
        spelled
#else
    camelCased property
#endif

// ─── Continuous-value style sites (Phase 1545, shared since Phase 2108) ──────

/// The class suffix and the inline declarations one continuous-value site
/// emits, under the render's CSP posture. `declarations` are the canonical
/// pairs from `Csp.Declarations`. Under `Permissive` they are the element's
/// inline style and the suffix is empty; under `Strict` there is no inline
/// style, the suffix names the generated class, and the declarations are
/// registered in `collector` when the renderer holds one (the server, which
/// writes the stylesheet; the client only has to NAME the rule the server
/// wrote).
let styleSite
    (csp: Csp.CspMode)
    (collector: Csp.StyleCollector option)
    (nodeId: string)
    (slot: string)
    (declarations: (string * string) list)
    : string * Prop list =
    if List.isEmpty declarations then
        "", []
    elif Csp.isStrict csp then
        let className = Csp.generatedClass nodeId slot declarations

        match collector with
        | Some c -> c.Register(className, declarations)
        | None -> ()

        " " + className, []
    else
        "", [ Prop.Style declarations ]

// ─── The per-node wrapper (Stage 1) ────────────────────────────────────────

/// Where a node's wrapper-level attributes go, decided once for both
/// renderers.
type WrapperRouting =
    {
        /// The wrapper's class string (kind/style class, motion, tooltip hook).
        ClassName: string
        /// Attributes the wrapper carries after `id` / `data-fuaran-node-id` /
        /// `class`, in emission order.
        WrapperAttrs: (string * string) list
        /// Attributes forwarded onto the kind body's own semantic element
        /// (Phase 951); `[]` for every kind that does not take them.
        SemanticAttrs: (string * string) list
        /// The resolved, non-blank tooltip hint, when the node declares one.
        TooltipText: string option
    }

[<RequireQualifiedAccess>]
module NodePlan =

    /// The node's `ExtraAttributes` that may reach the document: the
    /// `data-*` / `aria-*` allowlist (`Sanitize.sanitizeExtraAttributes`),
    /// key-sorted, and — defence in depth (Phase 788) — only names an HTML
    /// serialiser can write (`Sanitize.isSafeAttributeName`). An attribute NAME
    /// is written verbatim by the server's element library, which escapes values
    /// only; the client's React drops such a name itself, so applying the filter
    /// on both tiers changes nothing the client emitted.
    let extraAttributePairs (node: Node<'Msg>) : (string * string) list =
        match node.ExtraAttributes with
        | Some attrs ->
            attrs
            |> Sanitize.sanitizeExtraAttributes
            |> Map.toList
            |> List.filter (fun (k, _) -> Sanitize.isSafeAttributeName k)
        | None -> []

    /// Route the node's wrapper-level attributes.
    ///
    /// - Phase 1112: an EMPTY resolved tooltip emits nothing at all.
    /// - Phase 1114 / 1472: the bidi isolation is wrapper-side and FIRST.
    /// - Phase 951: a kind whose body IS the node's semantic element takes the
    ///   a11y attributes plus the `aria-*` half of the extras; the wrapper keeps
    ///   the `data-*` half. Every other kind: bidi, a11y, extras on the wrapper.
    /// - Phase 1112: the hint's `aria-describedby` rides the described element,
    ///   and where that is the wrapper it also gets the focus stop.
    let route (sources: BindingResolver.BindingSources) (node: Node<'Msg>) : WrapperRouting =
        let style = node.Style |> Option.defaultValue Defaults.style
        let baseClassName = Theme.nodeClassName node.Kind style

        let tooltipText =
            node.Tooltip
            |> Option.map (BindingResolver.resolveTextSource sources)
            |> Option.filter (fun t -> t.Trim() <> "")

        let className =
            Css.nodeWrapper baseClassName (node.Motion |> Option.map Theme.motionVar) tooltipText.IsSome

        let a11y = Accessibility.accessibilityAttributes sources node.Accessibility
        let extras = extraAttributePairs node
        let bidi = Accessibility.bidiAttributes node.Kind style

        let wrapperAttrs0, semanticAttrs0 =
            if Accessibility.forwardsToSemanticElement node.Kind then
                let dataExtras, ariaExtras = Accessibility.partitionExtraAttributes extras
                bidi @ dataExtras, a11y @ ariaExtras
            else
                bidi @ a11y @ extras, []

        // Phase 2517 — a node that DECLARES an affordance carries its operable
        // surface (WIRE_FORMAT §31.8) on the element an agent operates: the
        // semantic element where the kind forwards to one, else the wrapper. An
        // attribute the author already set wins; a node declaring nothing gets
        // nothing, so every pre-2517 document renders byte-for-byte as before.
        let wrapperAttrs0, semanticAttrs0 =
            match Fuaran.UI.Operability.Operability.nodeAnnotations node with
            | [] -> wrapperAttrs0, semanticAttrs0
            | annotations ->
                let target, other =
                    if Accessibility.forwardsToSemanticElement node.Kind then
                        semanticAttrs0, wrapperAttrs0
                    else
                        wrapperAttrs0, semanticAttrs0

                let taken = (target @ other) |> List.map fst |> Set.ofList

                let stamped =
                    target @ (annotations |> List.filter (fun (k, _) -> not (taken.Contains k)))

                if Accessibility.forwardsToSemanticElement node.Kind then
                    wrapperAttrs0, stamped
                else
                    stamped, semanticAttrs0

        let wrapperAttrs, semanticAttrs =
            match tooltipText with
            | None -> wrapperAttrs0, semanticAttrs0
            | Some _ ->
                let hintId = Accessibility.tooltipHintId node.Id

                if Accessibility.tooltipRidesSemanticElement node.Kind then
                    wrapperAttrs0, Accessibility.withTooltipDescribedBy hintId semanticAttrs0
                else
                    (Accessibility.withTooltipDescribedBy hintId wrapperAttrs0)
                    @ [ "tabindex", "0" ],
                    semanticAttrs0

        { ClassName = className
          WrapperAttrs = wrapperAttrs
          SemanticAttrs = semanticAttrs
          TooltipText = tooltipText }

    /// The per-node wrapper: `id`, `data-fuaran-node-id` (the addressable-element
    /// marker the layout observer scans for), the class, the routed attributes,
    /// then the body and — when the node has a hint — the hint element as the
    /// body's sibling, which is what keeps it hoverable (WCAG 1.4.13) and reads
    /// thing-then-description.
    let wrapper (nodeId: string) (routing: WrapperRouting) (body: Plan<'E>) : Plan<'E> =
        let hint =
            match routing.TooltipText with
            | None -> []
            | Some t ->
                [ Plan.element
                      "span"
                      [ Prop.Attr("id", Accessibility.tooltipHintId nodeId)
                        Prop.Attr("class", Css.Class.Tooltip)
                        Prop.Attr("role", "tooltip") ]
                      (Content.Text t) ]

        Plan.element
            "div"
            ([ Prop.Attr("id", nodeId)
               Prop.Attr("data-fuaran-node-id", nodeId)
               Prop.Attr("class", routing.ClassName) ]
             @ Plan.attrs routing.WrapperAttrs)
            (Content.Children(body :: hint))

    /// The render guard's fallback element (Phase 2041): its text from
    /// `RenderParity`, so a node that fails on both tiers emits the same markup
    /// on both. `correlationId` is the FAILURE's id — the per-node guard's own
    /// (`RenderParity.renderFailureCorrelationId nodeId kindName`), or, for an
    /// `ErrorBoundary` whose fallback failed too, the PRIMARY failure's, so the
    /// placeholder joins the two reports.
    let renderFailure (nodeId: string) (kindName: string) (errorMessage: string) (correlationId: string) : Plan<'E> =
        Plan.element
            "div"
            [ Prop.Attr("class", Css.Class.NodeFallback)
              Prop.Attr("data-fuaran-render-failed", "true")
              Prop.Attr("data-fuaran-render-correlation", correlationId) ]
            (Content.Text(RenderParity.renderFailureText nodeId kindName errorMessage))

    /// The marker emitted in place of a subtree nested past
    /// `WireLimits.MaxDepth` (Phase 781).
    let depthExceeded (nodeId: string) : Plan<'E> =
        Plan.element
            "div"
            [ Prop.Attr("id", nodeId)
              Prop.Attr("data-fuaran-node-id", nodeId)
              Prop.Attr("data-fuaran-depth-exceeded", string WireLimits.MaxDepth)
              Prop.Attr("class", Css.Class.DepthExceeded)
              Prop.Attr("role", "note") ]
            (Content.Children [ Plan.TextNode RenderParity.depthExceededText ])

// ─── The leaf display kinds (Stage 2) ──────────────────────────────────────

/// The identity of one member of a repeated-children arm: a usable declared key
/// wins; anything else is the position, marked so it can never collide with a
/// real key. The empty string and the `"<closure>"` constant a decoded `RowKey`
/// projects are refused as identities — under the second every row would
/// answer one key, which is worse than positional reconciliation.
let reconciliationKey (declared: string option) (index: int) : string =
    match declared with
    | Some key when key <> "" && key <> "<closure>" -> key
    | _ -> "#" + string index

[<RequireQualifiedAccess>]
module DisplayPlan =

    /// The uniform icon hook: ONE empty placement element whose glyph NAME
    /// rides `data-icon` (never text content — the reference CSS ships no
    /// glyphs, and a host maps the name itself), `aria-hidden` because every
    /// icon-bearing spec pairs the icon with a visible label.
    let iconHook (kindClass: string) (name: string) : Plan<'E> =
        Plan.element
            "span"
            [ Prop.Attr("class", Css.iconPlacement kindClass)
              Prop.Attr("data-icon", name)
              Prop.Attr("aria-hidden", "true") ]
            Content.Empty

    /// The node a value-bearing kind renders INSTEAD of its body: the
    /// `OnLoading` slot while the value has not resolved, the `OnError` slot
    /// (with a deterministic correlation id) when it errored. `None` renders
    /// the body. One rule for both tiers — the server used to honour only
    /// `OnLoading` (Phase 2108 parity fix (d)).
    let stateSlot
        (nodeId: string)
        (state: StateBehaviour<'Msg>)
        (resolution: BindingResolver.Resolution<'T>)
        : Node<'Msg> option =
        match resolution, state.OnLoading, state.OnError with
        | BindingResolver.NotResolved, Some loading, _ -> Some loading
        | BindingResolver.Errored msg, _, Some onError ->
            Some(
                onError
                    { Kind = ErrorKind.BindingResolution
                      Message = msg
                      CorrelationId = Ids.deterministicCorrelationId nodeId }
            )
        | _ -> None

    /// A scalar's display text: the formatted value, the em-dash while it has
    /// not resolved, and the loud error / missing-translation sentinels. An
    /// `Ambient` figure locale reads `ambientLocale` (Phase 2490).
    let scalarText
        (ambientLocale: string)
        (format: CellFormat)
        (resolution: BindingResolver.Resolution<float>)
        : string =
        match resolution with
        | BindingResolver.Resolved value -> Formatting.formatNumberIn ambientLocale format value
        | BindingResolver.NotResolved -> "—"
        | BindingResolver.Errored msg -> sprintf "(error: %s)" msg
        | BindingResolver.I18nUnresolved key -> sprintf "[i18n:%s]" key

    let heading (sources: BindingResolver.BindingSources) (style: SemanticStyle) (spec: HeadingSpec) : Plan<'E> =
        // HTML heading levels are 1..6; anything outside that range falls to h6.
        let tag =
            match spec.Level with
            | 1
            | 2
            | 3
            | 4
            | 5 -> "h" + string spec.Level
            | _ -> "h6"

        Plan.classText
            tag
            (Css.heading (Css.headingVariant style.Role))
            (BindingResolver.resolveTextSource sources spec.Text)

    /// Phase 292 / 1032 / 3349 — one deterministic GFM renderer, its link and
    /// image destinations under the render's egress policy, optionally
    /// stabilising an incomplete streaming tail when `streamOpen` is true.
    let markdownWithStreaming
        (egress: Sanitize.EgressPolicy)
        (streamOpen: bool)
        (sources: BindingResolver.BindingSources)
        (spec: MarkdownSpec)
        : Plan<'E> =
        let rawText = BindingResolver.resolveTextSource sources spec.Text
        let effectiveText = Markdown.stabiliseStreamingTail rawText streamOpen

        Plan.element
            "div"
            [ Prop.Attr("class", Css.Class.Markdown) ]
            (Content.InnerHtml(
                Markdown.toHtmlCited
                    egress
                    (spec.Citations
                     |> List.map (fun c ->
                         { Markdown.Citation.Name = c.Name
                           Markdown.Citation.Reference = c.Reference
                           Markdown.Citation.Label = c.Label |> Option.map (BindingResolver.resolveTextSource sources) }))
                    effectiveText
            ))

    /// Phase 292 / 1032 — one deterministic GFM renderer, its link and image
    /// destinations under the render's egress policy (`streamOpen = false`).
    let markdown
        (egress: Sanitize.EgressPolicy)
        (sources: BindingResolver.BindingSources)
        (spec: MarkdownSpec)
        : Plan<'E> =
        markdownWithStreaming egress false sources spec

    /// Phase 2536 — running text with no parse: the resolved words, escaped into one
    /// inline `<span>` (the `CodeBlock` precedent). The node wrapper carries the kind
    /// class, so the span needs none.
    let text (sources: BindingResolver.BindingSources) (spec: TextSpec) : Plan<'E> =
        Plan.element "span" [] (Content.Text(BindingResolver.resolveTextSource sources spec.Text))

    let badge (sources: BindingResolver.BindingSources) (style: SemanticStyle) (spec: BadgeSpec) : Plan<'E> =
        Plan.classText
            "span"
            (Css.badge (Css.badgeVariant style.Tone))
            (BindingResolver.resolveTextSource sources spec.Label)

    /// A skeleton's rows are interchangeable placeholders with no identity
    /// beyond their position, so the index IS the key.
    let skeletonWith (rows: int) (truncated: bool) : Plan<'E> =
        let rowPlans =
            [ for i in 1..rows ->
                  Plan.Element
                      { Tag = "div"
                        Props = [ Prop.Attr("class", Css.Class.SkeletonRow) ]
                        Key = Some(reconciliationKey None i)
                        Content = Content.Empty } ]

        Plan.element
            "div"
            ([ Prop.Attr("class", Css.Class.Skeleton) ]
             @ (if truncated then
                    [ Prop.Attr("data-fuaran-skeleton-truncated", "true") ]
                else
                    []))
            (Content.Children rowPlans)

    let skeleton (spec: SkeletonSpec) : Plan<'E> = skeletonWith spec.Rows false

    /// Phase 821 — the standalone icon. Decorative (`Label = None`) is
    /// `aria-hidden`; labelled is `role="img"` + `aria-label`.
    let icon (style: SemanticStyle) (spec: IconSpec) : Plan<'E> =
        Plan.element
            "span"
            ([ Prop.Attr("class", Css.icon (Theme.iconSizeClass spec.Size) (Theme.toneVar style.Tone))
               Prop.Attr("data-icon", spec.Icon) ]
             @ (match spec.Label with
                | Some label -> [ Prop.Attr("role", "img"); Prop.Attr("aria-label", label) ]
                | None -> [ Prop.Attr("aria-hidden", "true") ]))
            Content.Empty

    /// A `Metric`. `field` is the bound field its value was read from
    /// (`BindingResolver.resolveScalarWithField`, Phase 2209): where it states a
    /// unit, the resolved figure carries it, and where it states metadata it
    /// names an empty caption (WIRE_FORMAT §3.6.27).
    let metric
        (sources: BindingResolver.BindingSources)
        (resolution: BindingResolver.Resolution<float>)
        (field: Fuaran.Core.Field option)
        (style: SemanticStyle)
        (spec: MetricSpec)
        : Plan<'E> =
        let text = BindingResolver.resolveTextSource sources

        // Phase 867 — the trend element carries a SENTIMENT (sign and declared
        // polarity), not a constant; `tone` colours the tile alone. Phase 2472 —
        // the same line serves every further comparison, whose label follows
        // the figure ("▲ +4.0% vs last year"); the primary trend has none.
        let trendLine polarity format (label: string option) (binding: Binding<float>) =
            match BindingResolver.tryResolveScalarFloat sources binding with
            | Some t ->
                let sentiment, glyph = Theme.trendSentiment polarity t

                let figure =
                    match label with
                    | Some l -> Formatting.formatNumberIn sources.Locale format t + " " + l
                    | None -> Formatting.formatNumberIn sources.Locale format t

                Plan.classChildren
                    "div"
                    (Css.metricTrend sentiment)
                    [ Plan.element
                          "span"
                          [ Prop.Attr("class", Css.Class.MetricTrendGlyph)
                            Prop.Attr("role", "img")
                            Prop.Attr("aria-label", sentiment) ]
                          (Content.Text glyph)
                      Plan.TextNode figure ]
            | None -> Plan.classText "div" Css.Class.MetricTrend ""

        let trend =
            spec.Trend
            |> Plan.ofOption (
                trendLine spec.TrendPolarity (spec.TrendFormat |> Option.defaultValue CellFormat.None) None
            )

        let comparisons =
            spec.Comparisons
            |> List.map (fun c -> trendLine c.Polarity c.Format (Some(text c.Label)) c.Value)

        let head =
            [ spec.Icon |> Plan.ofOption (iconHook Css.Class.MetricIcon)
              Plan.classText "div" Css.Class.MetricLabel (BindingResolver.FieldDisplay.caption field (text spec.Label))
              Plan.classText
                  "div"
                  Css.Class.MetricValue
                  (match resolution with
                   // Only a READ value carries the unit: the em-dash and the
                   // sentinels say no value was read.
                   | BindingResolver.Resolved _ ->
                       scalarText sources.Locale spec.Format resolution
                       |> BindingResolver.FieldDisplay.withUnit (
                           BindingResolver.FieldDisplay.valueUnit spec.Format field
                       )
                   | _ -> scalarText sources.Locale spec.Format resolution)
              trend ]

        let subtext =
            spec.Subtext
            |> Plan.ofOption (fun s -> Plan.classText "div" Css.Class.MetricSubtext (text s))

        Plan.classChildren "div" (Css.metric (Theme.toneVar style.Tone)) (head @ comparisons @ [ subtext ])

    /// Phase 2535 — the attribute a cited figure carries: `data-fact` holding the reference
    /// (WIRE_FORMAT.md §3.6.31). Nothing when the figure cites nothing. Every citing element
    /// stamps through this, so a reference reads the same wherever it is drawn. The value goes
    /// through the attribute encoder like every other string attribute on this plan.
    let citationProps (reference: string option) : Prop list =
        reference |> Option.map (fun r -> Prop.Attr("data-fact", r)) |> Option.toList

    /// A labelled TEXT fact tile — Metric's chrome for a TextSource value.
    let fact (sources: BindingResolver.BindingSources) (style: SemanticStyle) (spec: FactSpec) : Plan<'E> =
        let text = BindingResolver.resolveTextSource sources

        Plan.element
            "div"
            (Prop.Attr("class", Css.fact (Theme.toneVar style.Tone) (Css.factEmphasis (style.Emphasis = Emphasis.Loud)))
             :: citationProps spec.Reference)
            (Content.Children
                [ Plan.classText "div" Css.Class.FactLabel (text spec.Label)
                  Plan.classChildren
                      "div"
                      Css.Class.FactValue
                      [ spec.Icon |> Plan.ofOption (iconHook Css.Class.FactIcon)
                        Plan.element "span" [] (Content.Text(text spec.Value)) ]
                  spec.Help
                  |> Plan.ofOption (fun h -> Plan.classText "div" Css.Class.FactHelp (text h)) ])

    /// Phase 2538 (D104): when `Dismissable = true` and `OnDismiss = Some _`,
    /// the dismiss button carries `Attach.CalloutDismiss` so the client renderer
    /// dispatches `OnDismiss` through the runtime's gate; when `OnDismiss = None`,
    /// the markup stays byte-identical to the inert pre-2538 dismiss button.
    let callout (sources: BindingResolver.BindingSources) (style: SemanticStyle) (spec: CalloutSpec<'Msg>) : Plan<'E> =
        let text = BindingResolver.resolveTextSource sources

        Plan.classChildren
            "div"
            (Css.callout (Theme.toneVar style.Tone))
            [ spec.Icon |> Plan.ofOption (iconHook Css.Class.CalloutIcon)
              spec.Heading
              |> Plan.ofOption (fun h -> Plan.classText "div" Css.Class.CalloutHeading (text h))
              Plan.classText "div" Css.Class.CalloutBody (text spec.Body)
              if spec.Dismissable then
                  Plan.element
                      "button"
                      [ Prop.Attr("class", "fuaran-callout-dismiss")
                        Prop.Attr("aria-label", "Dismiss")
                        if spec.OnDismiss.IsSome then
                            Prop.Behaviour("callout-dismiss", "") ]
                      (Content.Text "×")
              else
                  Plan.Nothing ]

    /// The fill's width is a continuous-value style site (Phase 1545), placed
    /// by `styleSite` under the render's CSP posture. The caveat is parity fix
    /// (b): the server omitted it.
    let progress
        (sources: BindingResolver.BindingSources)
        (styleSite: string -> (string * string) list -> string * Prop list)
        (resolution: BindingResolver.Resolution<float>)
        (style: SemanticStyle)
        (spec: ProgressSpec)
        : Plan<'E> =
        let text = BindingResolver.resolveTextSource sources

        let fraction =
            match resolution with
            | BindingResolver.Resolved value -> value
            | _ -> 0.0

        let fillClass, fillProps =
            styleSite "progress-fill" (Csp.Declarations.progressFill fraction)

        Plan.classChildren
            "div"
            (Css.progress (Theme.toneVar style.Tone) (Css.progressIndeterminate spec.Indeterminate))
            [ spec.Label
              |> Plan.ofOption (fun l -> Plan.classText "div" Css.Class.ProgressLabel (text l))
              Plan.classChildren
                  "div"
                  Css.Class.ProgressBar
                  [ Plan.element
                        "div"
                        (Prop.Attr("class", Css.Class.ProgressFill + fillClass) :: fillProps)
                        Content.Empty ]
              spec.Caveat
              |> Plan.ofOption (fun c -> Plan.classText "div" "fuaran-progress-caveat" (text c)) ]

    /// Phase 1098 — the shared `Sparkline -> Drawing` lowering, emitted through
    /// the same `DrawingSvg` builder; an unresolved or empty series keeps the
    /// em-dash element. `lowered` is the caller's lowering of the resolved
    /// series (the lowering lives in a package that depends on this one).
    let sparkline (sources: BindingResolver.BindingSources) (lowered: DrawingSpec option) : Plan<'E> =
        match lowered with
        | Some drawing ->
            Plan.element
                "div"
                [ Prop.Attr("class", Css.Class.Sparkline) ]
                (Content.InnerHtml(DrawingSvg.render sources (BindingResolver.resolveTextSource sources) drawing))
        | None -> Plan.classText "div" Css.Class.SparklineEmpty "—"

    /// Phase 525 — first-party inline SVG from the canonical Core builder.
    let drawing (sources: BindingResolver.BindingSources) (spec: DrawingSpec) : Plan<'E> =
        Plan.element
            "div"
            []
            (Content.InnerHtml(DrawingSvg.render sources (BindingResolver.resolveTextSource sources) spec))

    /// Label left, value right. The label block with its optional help is
    /// parity fix (c): the server emitted a flat label and no help.
    let labelValueRow
        (sources: BindingResolver.BindingSources)
        (resolution: BindingResolver.Resolution<float>)
        (style: SemanticStyle)
        (spec: LabelValueRowSpec)
        : Plan<'E> =
        let text = BindingResolver.resolveTextSource sources

        Plan.classChildren
            "div"
            (Css.labelValueRow (Css.labelValueRowEmphasis (style.Emphasis = Emphasis.Loud)))
            [ Plan.classChildren
                  "div"
                  "fuaran-label-value-row-label-block"
                  [ Plan.classText "span" Css.Class.LabelValueRowLabel (text spec.Label)
                    spec.Help
                    |> Plan.ofOption (fun h -> Plan.classText "span" "fuaran-label-value-row-help" (text h)) ]
              Plan.classText "span" Css.Class.LabelValueRowValue (scalarText sources.Locale spec.Format resolution) ]

    /// Phase 287 — `<ol>` / `<ul>` of literal items in document order, so the
    /// position is the identity.
    let list (sources: BindingResolver.BindingSources) (spec: ListSpec) : Plan<'E> =
        let items =
            spec.Items
            |> List.mapi (fun i item ->
                Plan.Element
                    { Tag = "li"
                      Props = [ Prop.Attr("class", Css.Class.ListItem) ]
                      Key = Some(reconciliationKey None i)
                      Content = Content.Text(BindingResolver.resolveTextSource sources item) })

        if spec.Ordered then
            Plan.classChildren "ol" Css.Class.ListOrdered items
        else
            Plan.classChildren "ul" Css.Class.ListUnordered items

    /// Phase 289 — ALWAYS in the DOM (no portal); closed is the `hidden`
    /// attribute; `role="status"` + `aria-live="polite"` announce politely.
    let toast (sources: BindingResolver.BindingSources) (style: SemanticStyle) (spec: ToastSpec) : Plan<'E> =
        let isOpen =
            BindingResolver.tryResolve sources spec.Open |> Option.defaultValue false

        Plan.element
            "div"
            ([ Prop.Attr("class", Css.toast (Theme.toneVar style.Tone))
               Prop.Attr("role", "status")
               Prop.Attr("aria-live", "polite") ]
             @ (if isOpen then [] else [ Prop.Attr("hidden", "") ]))
            (Content.Children
                [ Plan.classText "span" Css.Class.ToastMessage (BindingResolver.resolveTextSource sources spec.Message)
                  if spec.Dismissable then
                      Plan.element
                          "button"
                          [ Prop.Attr("class", Css.Class.ToastDismiss)
                            Prop.Attr("type", "button")
                            Prop.Attr("aria-label", "Dismiss") ]
                          (Content.Text "×")
                  else
                      Plan.Nothing ])

    /// Phase 290 / 1854 — a deterministic `<pre><code>`; a language with a
    /// grammar gets the class-only highlighting tier, marked so a richer
    /// client-only highlighter can skip it.
    let codeBlock (spec: CodeBlockSpec) : Plan<'E> =
        let containerClass =
            if spec.LineNumbers then
                Css.Class.CodeblockNumbered
            else
                Css.Class.Codeblock

        let code =
            match CodeHighlight.highlight spec.Language spec.Code with
            | Some markup ->
                Plan.element
                    "code"
                    [ Prop.Attr("class", Css.codeBlockCode spec.Language)
                      Prop.Attr("data-highlighted", CodeHighlight.TierMarker) ]
                    (Content.InnerHtml markup)
            | None -> Plan.classText "code" (Css.codeBlockCode spec.Language) spec.Code

        Plan.element
            "div"
            ([ Prop.Attr("class", containerClass)
               Prop.Attr("data-language", spec.Language) ]
             @ (match spec.HighlightLines with
                | [] -> []
                | lines -> [ Prop.Attr("data-highlight-lines", String.concat "," (lines |> List.map string)) ]))
            (Content.Children
                [ if spec.Copyable then
                      Plan.element
                          "button"
                          [ Prop.Attr("class", Css.Class.CodeblockCopy)
                            Prop.Attr("type", "button")
                            Prop.Attr("aria-label", "Copy") ]
                          (Content.Text "Copy")
                  else
                      Plan.Nothing
                  Plan.classChildren "pre" Css.Class.CodeblockPre [ code ] ])

    /// Phase 658 — native MathML for the closed subset, the escaped source
    /// span otherwise; KaTeX upgrades either shape client-only, outside parity.
    let math (spec: MathSpec) : Plan<'E> =
        let displayStr, isBlock =
            match spec.Display with
            | MathDisplay.Block -> "block", true
            | MathDisplay.Inline -> "inline", false

        Plan.element
            (if isBlock then "div" else "span")
            [ Prop.Attr("class", Css.mathContainer isBlock)
              Prop.Attr("data-math-display", displayStr)
              Prop.Attr("data-fuaran-math-src", spec.Source) ]
            (match MathMl.translate spec.Source spec.Display with
             | Some markup -> Content.InnerHtml markup
             | None -> Content.Children [ Plan.classText "span" Css.Class.MathSource spec.Source ])

    /// Phase 3159 — leaf separator rule (`<hr>` or `role="separator"`), promoted
    /// out of `BoxRole.Separator`. Unlabelled horizontal rules emit `<hr>`; vertical
    /// or labelled dividers emit `<div role="separator">` with `.fuaran-divider*`.
    let divider (sources: BindingResolver.BindingSources) (spec: DividerSpec) : Plan<'E> =
        let isVertical = spec.Orientation = Orientation.Vertical

        match spec.Label with
        | None when not isVertical ->
            Plan.element
                "hr"
                [ Prop.Attr("class", Css.Class.Divider + " " + Css.Class.DividerHorizontal) ]
                Content.Empty
        | None ->
            Plan.element
                "div"
                [ Prop.Attr("class", Css.Class.Divider + " " + Css.Class.DividerVertical)
                  Prop.Attr("role", "separator")
                  Prop.Attr("aria-orientation", "vertical") ]
                Content.Empty
        | Some label ->
            let dirClass = if isVertical then " " + Css.Class.DividerVertical else ""

            Plan.element
                "div"
                ([ Prop.Attr("class", Css.Class.Divider + " " + Css.Class.DividerLabelled + dirClass)
                   Prop.Attr("role", "separator") ]
                 @ (if isVertical then
                        [ Prop.Attr("aria-orientation", "vertical") ]
                    else
                        []))
                (Content.Children
                    [ Plan.classText "span" Css.Class.DividerLabel (BindingResolver.resolveTextSource sources label) ])

// ─── Container kinds (Phase 2278) ──────────────────────────────────────────

/// What a container kind's plan needs from the emitting renderer: the
/// resolved sources, the CSP posture with the renderer's style collector (the
/// server's; the client only names the rule the server wrote), the node id the
/// kind's ids and style classes derive from, and how to render a CHILD node —
/// the walk, which is each renderer's own (depth, error-boundary suspension,
/// fragment expansion), arriving as `Plan.Host`.
type PlanContext<'Msg, 'E> =
    {
        Sources: BindingResolver.BindingSources
        Csp: Csp.CspMode
        Collector: Csp.StyleCollector option
        /// The render's egress policy, for the URL-bearing kinds.
        Egress: Sanitize.EgressPolicy
        NodeId: string
        Child: Node<'Msg> -> Plan<'E>
    }

/// Phase 2749 — the derivation affordance: a disclosure beside a pipeline-bound
/// value that lists how it was computed (`Derivation.trace`, through the
/// resolver's own sources). Host chrome under `RenderPolicy.DerivationTrace`,
/// planned once so both renderers emit the same markup and a policy-on
/// document hydrates without a mismatch.
///
/// A native `<details>` / `<summary>` disclosure: the summary is in the tab
/// order, opens with Enter or Space, and is labelled by its own text, with no
/// script and no state key. `PopoverSurface` was considered and not used: it is
/// the surface of a `Modal` whose open state is a wire state key, and this
/// affordance has no wire presence at all.
[<RequireQualifiedAccess>]
module DerivationPlan =

    /// A cell as the table shows it; a null cell is blank.
    let private cellText (cell: Fuaran.Core.Cell) : string =
        match BindingResolver.cellToText cell with
        | Ok text -> text
        | Error _ -> ""

    /// The columns a stage names, with their types, and the walk's reason when
    /// its column set is open.
    let private schemaText (schema: Fuaran.Compute.SchemaKnowledge) : string =
        let columns =
            match Fuaran.Compute.SchemaWalk.columns schema with
            | [] -> "no columns"
            | cols ->
                cols
                |> List.map (fun c ->
                    match c.Type with
                    | Some t -> c.Name + ": " + Fuaran.Core.ColumnType.tag t
                    | None -> c.Name)
                |> String.concat ", "

        match Fuaran.Compute.SchemaWalk.reason schema with
        | None -> "Columns: " + columns
        | Some reason -> "Columns: at least " + columns + " (open: " + reason + ")"

    let private tablePlans (table: Fuaran.UI.Derivation.StageTable) : Plan<'E> list =
        let names = Fuaran.Core.Table.columnNames table.Rows

        let columns =
            names |> List.choose (fun n -> Fuaran.Core.Table.tryColumn n table.Rows)

        let shown = Fuaran.Core.Table.rowCount table.Rows

        let count =
            if shown < table.RowCount then
                sprintf "%d rows; the first %d shown" table.RowCount shown
            elif table.RowCount = 1 then
                "1 row"
            else
                sprintf "%d rows" table.RowCount

        let header =
            Plan.element
                "tr"
                []
                (Content.Children(
                    names
                    |> List.map (fun n -> Plan.element "th" [ Prop.Attr("scope", "col") ] (Content.Text n))
                ))

        let body =
            [ for i in 0 .. shown - 1 ->
                  Plan.element
                      "tr"
                      []
                      (Content.Children(
                          columns
                          |> List.map (fun col ->
                              Plan.element "td" [] (Content.Text(cellText (Fuaran.Core.Column.cell i col))))
                      )) ]

        [ Plan.classText "div" "fuaran-derivation-rows" count
          Plan.classChildren
              "table"
              "fuaran-derivation-table"
              [ Plan.element "thead" [] (Content.Children [ header ])
                Plan.element "tbody" [] (Content.Children body) ] ]

    let private stagePlans (stage: Fuaran.UI.Derivation.DerivationStage) : Plan<'E> list =
        Plan.classText "div" "fuaran-derivation-schema" (schemaText stage.Schema)
        :: (match stage.Table with
            | None -> []
            | Some(Ok table) -> tablePlans table
            | Some(Error refusal) -> [ Plan.classText "div" "fuaran-derivation-refusal" refusal ])

    let private stepPlan (step: Fuaran.UI.Derivation.DerivationStep) : Plan<'E> =
        let wire =
            Plan.classText
                "code"
                "fuaran-derivation-wire"
                (Fuaran.Core.Canonical.write Fuaran.Core.Rendering.CrossHost step.Wire)

        match step.Status with
        | Fuaran.UI.Derivation.StepStatus.Applied ->
            Plan.classChildren
                "li"
                "fuaran-derivation-step"
                (Plan.classText "span" "fuaran-derivation-verb" step.Verb
                 :: wire
                 :: stagePlans step.Output)
        | Fuaran.UI.Derivation.StepStatus.Pruned unbound ->
            Plan.classChildren
                "li"
                "fuaran-derivation-step fuaran-derivation-step-pruned"
                [ Plan.classText "span" "fuaran-derivation-verb" step.Verb
                  wire
                  Plan.classText
                      "div"
                      "fuaran-derivation-pruned"
                      ("Not run: no value is bound for "
                       + String.concat ", " unbound
                       + ", so this filter is no constraint") ]

    /// The disclosure for a trace, or for the reason it could not be taken.
    let affordance
        (traced: Result<Fuaran.UI.Derivation.DerivationTrace, Fuaran.UI.Derivation.DerivationRefusal>)
        : Plan<'E> =
        let panel =
            match traced with
            | Ok trace ->
                [ Plan.classChildren
                      "div"
                      "fuaran-derivation-input"
                      (Plan.classText "span" "fuaran-derivation-verb" "input" :: stagePlans trace.Input)
                  Plan.classChildren "ol" "fuaran-derivation-steps" (trace.Steps |> List.map stepPlan) ]
            | Error refusal ->
                [ Plan.classText
                      "div"
                      "fuaran-derivation-refusal"
                      (Fuaran.UI.Derivation.DerivationRefusal.describe refusal) ]

        Plan.classChildren
            "details"
            "fuaran-derivation"
            [ Plan.classText "summary" "fuaran-derivation-toggle" "How this was computed"
              Plan.element
                  "div"
                  (Plan.attrs
                      [ "class", "fuaran-derivation-panel"
                        "role", "group"
                        "aria-label", "Derivation" ])
                  (Content.Children panel) ]

    /// The affordance `binding` offers under `policy`: `None` when the policy is
    /// `Off` or the binding carries no pipeline. A pipeline whose sources did
    /// not resolve offers the disclosure with the reason, which is the question
    /// a reader of an empty or errored value is asking.
    let forBinding
        (policy: RenderPolicy)
        (sources: BindingResolver.BindingSources)
        (binding: Binding<'T>)
        : Plan<'E> option =
        match policy.DerivationTrace with
        | DerivationTracePolicy.Off -> None
        | DerivationTracePolicy.Show rowLimit ->
            match BindingResolver.derivationTrace (Some rowLimit) sources binding with
            | Error(Fuaran.UI.Derivation.DerivationRefusal.NoPipeline _) -> None
            | traced -> Some(affordance traced)

    /// `inner` with the affordance after it in one host element, or `inner`
    /// itself, untouched, when there is none.
    let around (affordance: Plan<'E> option) (inner: Plan<'E>) : Plan<'E> =
        match affordance with
        | None -> inner
        | Some disclosure -> Plan.classChildren "div" "fuaran-derivation-host" [ inner; disclosure ]

/// Phase 2751 — the marks of a live refresh: what the refresh's row delta named,
/// for that one refresh, under `RenderPolicy.RefreshMarking`. Host chrome
/// planned once for both renderers, as the derivation affordance is.
///
/// A reporting site renders inside a host element carrying a polite live region
/// (`role="status"`) whether or not this refresh marked anything, so the region
/// exists before its text changes, which is when assistive technology reads
/// it. The mark is never colour alone: the stylesheet outlines a marked cell
/// and value, and the region says what changed in words.
[<RequireQualifiedAccess>]
module RefreshPlan =

    /// The marks `binding`'s site reports under `policy`: the outer `None` when
    /// the policy is `Off` or the binding reads no reporting site (see
    /// `BindingResolver.refreshMarks`).
    let forBinding
        (policy: RenderPolicy)
        (sources: BindingResolver.BindingSources)
        (binding: Binding<'T>)
        : BindingResolver.RefreshMarks option option =
        match policy.RefreshMarking with
        | RefreshMarkingPolicy.Off -> None
        | RefreshMarkingPolicy.Mark -> BindingResolver.refreshMarks sources binding

    /// The live region: always present on a reporting site, empty when the
    /// refresh marked nothing.
    let private status (text: string) : Plan<'E> =
        Plan.element
            "span"
            (Plan.attrs [ "class", "fuaran-refresh-status"; "role", "status"; "aria-live", "polite" ])
            (if text = "" then Content.Empty else Content.Text text)

    /// Whether a scalar value moved: its one-cell result's row or column is
    /// marked.
    let moved (marks: BindingResolver.RefreshMarks option) : bool =
        marks
        |> Option.exists (fun m -> Set.contains 0 m.Rows || not (Set.isEmpty m.Columns))

    /// A `Metric`'s plan inside the refresh host, or `inner` itself, untouched,
    /// when the site does not report.
    let aroundMetric (site: BindingResolver.RefreshMarks option option) (inner: Plan<'E>) : Plan<'E> =
        match site with
        | None -> inner
        | Some marks ->
            if moved marks then
                Plan.classChildren "div" "fuaran-refresh-host fuaran-refresh-moved" [ inner; status "Value updated" ]
            else
                Plan.classChildren "div" "fuaran-refresh-host" [ inner; status "" ]

    /// A grid's element inside the refresh host, with the region saying what
    /// the delta named, or `inner` itself when the site does not report.
    let aroundGrid (site: BindingResolver.RefreshMarks option option) (inner: Plan<'E>) : Plan<'E> =
        match site with
        | None -> inner
        | Some marks ->
            Plan.classChildren
                "div"
                "fuaran-refresh-host"
                [ inner
                  status (
                      marks
                      |> Option.map BindingResolver.RefreshMarks.describe
                      |> Option.defaultValue ""
                  ) ]

    /// The class a marked grid cell adds to its own.
    [<Literal>]
    let ChangedCellClass = "fuaran-refresh-changed"

    /// Whether a grid cell is marked: `row` is one of the RESOLVED rows (in the
    /// order the refresh produced them, before any sort or page), matched by
    /// reference, and `field` the cell's bound field. With no marks, nothing is.
    let cellMarker (marks: BindingResolver.RefreshMarks option) (resolved: 'R list) : 'R -> string option -> bool =
        match marks with
        | None -> fun _ _ -> false
        | Some m ->
            let rows =
                resolved
                |> List.indexed
                |> List.choose (fun (i, r) -> if Set.contains i m.Rows then Some(box r) else None)

            fun row field ->
                let r = box row

                List.exists (fun marked -> obj.ReferenceEquals(marked, r)) rows
                || (match field with
                    | Some f -> Set.contains f m.Columns
                    | None -> false)

/// The behaviour attachment points the planned kinds declare. The client's
/// resolver closures match on these names; a test pins which kind declares
/// which, so a handler cannot be dropped silently.
[<RequireQualifiedAccess>]
module Attach =
    /// A tab button was activated; key = the tab index.
    [<Literal>]
    let TabSelect = "tab-select"

    /// A key went down on the tab bar (roving focus); key = "".
    [<Literal>]
    let TabsKeyDown = "tabs-keydown"

    /// A `<details>` toggled; key = "".
    [<Literal>]
    let DisclosureToggle = "disclosure-toggle"

    /// A step number was activated; key = the step index.
    [<Literal>]
    let StepSelect = "step-select"

    /// The dismiss button of a modal / popover; key = "".
    [<Literal>]
    let ModalDismiss = "modal-dismiss"

    /// A click on a dismissable modal's overlay; key = "".
    [<Literal>]
    let ModalOverlay = "modal-overlay"

    /// A form was submitted; key = "" (Phase 2290).
    [<Literal>]
    let FormSubmit = "form-submit"

    /// A key went down on a tree row; key = the item id (Phase 2290).
    [<Literal>]
    let TreeKeyDown = "tree-keydown"

    /// A tree row's label was clicked; key = the item id (Phase 2290).
    [<Literal>]
    let TreeLabelClick = "tree-label-click"

    /// A click inside a lowered chart, delegated to its marks; key = ""
    /// (Phase 2290).
    [<Literal>]
    let ChartPointClick = "chart-point-click"

    /// A button was activated; key = "" (Phase 2290).
    [<Literal>]
    let ButtonClick = "button-click"

    /// The dismiss button of a dismissable callout carrying `OnDismiss` was
    /// activated; key = "" (Phase 2538).
    [<Literal>]
    let CalloutDismiss = "callout-dismiss"

    /// A standalone `Toggle` input changed; key = "" (Phase 2538).
    [<Literal>]
    let ToggleChange = "toggle-change"

    /// A `Select`'s choice changed; key = "" (Phase 2290).
    [<Literal>]
    let SelectChange = "select-change"

    /// A form-field or filter control changed; key = "", or "min" / "max"
    /// for the two ends of a range (Phase 2290).
    [<Literal>]
    let FieldChange = "field-change"

    /// A segmented option was activated; key = its value (Phase 2290).
    [<Literal>]
    let SegmentSelect = "segment-select"

    /// A key went down on a segmented radiogroup; key = "" (Phase 2290).
    [<Literal>]
    let SegmentKeyDown = "segment-keydown"

    /// A vertical segmented radio changed; key = its value (Phase 2290).
    [<Literal>]
    let SegmentRadio = "segment-radio"

    /// Files were chosen in an upload; key = "" (Phase 2290).
    [<Literal>]
    let FileSelect = "file-select"

    /// A grid's export button was activated; key = "" (Phase 2290).
    [<Literal>]
    let GridExport = "grid-export"

    /// A selectable static table's row was clicked; key = the row index
    /// (Phase 2474).
    [<Literal>]
    let GridRowSelect = "grid-row-select"

    /// A static table row's trailing action button was clicked; key = the row
    /// index (Phase 2549, D105).
    [<Literal>]
    let StaticRowAction = "static-row-action"

    /// A map marker was clicked; key = its index (Phase 2290).
    [<Literal>]
    let MarkerClick = "marker-click"

    /// A bounded key went down on a focusable `Box`; key = "" (Phase 3180).
    [<Literal>]
    let BoxKeyDown = "box-keydown"

    /// A scroll container that declaratively pins scrolling to the end as new content appends; key = "" (Phase 3180).
    [<Literal>]
    let ScrollFollowEnd = "scroll-follow-end"

    /// Every attachment point a plan declares, in document order, with its
    /// key — what the attachment-point pins compare.
    let rec points (p: Plan<'E>) : (string * string) list =
        match p with
        | Plan.Element spec ->
            (spec.Props
             |> List.choose (function
                 | Prop.Behaviour(point, key) -> Some(point, key)
                 | _ -> None))
            @ (match spec.Content with
               | Content.Children cs -> cs |> List.collect points
               | _ -> [])
        | _ -> []

/// Wire token spelling for a closed `BoxKey` (Phase 3180, D81).
let boxKeyToken (key: BoxKey) : string =
    match key with
    | BoxKey.ArrowUp -> "ArrowUp"
    | BoxKey.ArrowDown -> "ArrowDown"
    | BoxKey.ArrowLeft -> "ArrowLeft"
    | BoxKey.ArrowRight -> "ArrowRight"
    | BoxKey.Enter -> "Enter"
    | BoxKey.Escape -> "Escape"
    | BoxKey.Home -> "Home"
    | BoxKey.End -> "End"

/// One tab of a `Tabs` set, resolved.
type ResolvedTab =
    { Label: string
      Icon: string option
      Disabled: bool }

/// A `Tabs` node resolved once for both tiers: its headers, the active index
/// and child, and the orientation. The client's keyboard model reads it too.
type TabsModel<'Msg> =
    { Tabs: ResolvedTab list
      ActiveIndex: int
      ActiveChild: Node<'Msg> option
      Vertical: bool }

[<RequireQualifiedAccess>]
module TabsModel =

    let ofSpec (sources: BindingResolver.BindingSources) (spec: TabsSpec<'Msg>) : TabsModel<'Msg> =
        // A child without a declared header is labelled by its heading if any,
        // else by its id.
        let labelFromChild (child: Node<'Msg>) : string =
            match child.Kind with
            | NodeKind.Box { Heading = Some h } -> BindingResolver.resolveTextSource sources h
            | _ -> child.Id

        let tabs =
            match spec.TabHeaders with
            | Some headers ->
                headers
                |> List.map (fun h ->
                    { Label = BindingResolver.resolveTextSource sources h.Label
                      Icon = h.Icon
                      Disabled =
                        h.Disabled
                        |> Option.bind (BindingResolver.tryResolve sources)
                        |> Option.defaultValue false })
            | None ->
                spec.Children
                |> List.map (fun child ->
                    { Label = labelFromChild child
                      Icon = None
                      Disabled = false })

        // An `ActiveTag` that resolves to a declared tag wins over `ActiveIndex`;
        // the index is clamped to the children.
        let resolvedFromTag =
            match spec.TabTags, spec.ActiveTag with
            | Some tags, Some tagBinding ->
                BindingResolver.tryResolveScalarText sources tagBinding
                |> Option.bind (fun tag -> tags |> List.tryFindIndex ((=) tag))
            | _ -> None

        let activeIndex =
            resolvedFromTag
            |> Option.orElseWith (fun () -> BindingResolver.tryResolve sources spec.ActiveIndex)
            |> Option.defaultValue 0
            |> max 0
            |> min (max 0 (spec.Children.Length - 1))

        { Tabs = tabs
          ActiveIndex = activeIndex
          ActiveChild =
            spec.Children
            |> List.tryItem activeIndex
            |> Option.orElseWith (fun () -> spec.Children |> List.tryHead)
          Vertical = spec.Orientation = Orientation.Vertical }

    /// The next enabled tab from `start` in direction `dir` (±1), wrapping;
    /// `start` itself when every other tab is disabled.
    let nextEnabled (model: TabsModel<'Msg>) (start: int) (dir: int) : int =
        let n = model.Tabs.Length

        if n = 0 then
            0
        else
            let rec loop (visited: int) (idx: int) =
                if visited >= n then
                    start
                else
                    let candidate = ((idx + dir) % n + n) % n

                    if model.Tabs[candidate].Disabled then
                        loop (visited + 1) candidate
                    else
                        candidate

            loop 0 start

    /// The tab a key on the tab bar moves to (WAI-ARIA tabs pattern): the
    /// orientation's arrows, Home / End, and Enter / Space re-selecting the
    /// active tab. `None` — the key is not the tab bar's.
    let keyTarget (model: TabsModel<'Msg>) (key: string) : int option =
        let prevKey = if model.Vertical then "ArrowUp" else "ArrowLeft"
        let nextKey = if model.Vertical then "ArrowDown" else "ArrowRight"

        if key = prevKey then
            Some(nextEnabled model model.ActiveIndex -1)
        elif key = nextKey then
            Some(nextEnabled model model.ActiveIndex 1)
        elif key = "Home" then
            Some(
                model.Tabs
                |> List.tryFindIndex (fun t -> not t.Disabled)
                |> Option.defaultValue 0
            )
        elif key = "End" then
            model.Tabs
            |> List.mapi (fun i t -> i, t)
            |> List.rev
            |> List.tryFind (fun (_, t) -> not t.Disabled)
            |> Option.map fst
            |> Option.defaultValue (max 0 (model.Tabs.Length - 1))
            |> Some
        elif key = "Enter" || key = " " then
            Some model.ActiveIndex
        else
            None

[<RequireQualifiedAccess>]
module LayoutPlan =

    let private children (pc: PlanContext<'Msg, 'E>) (nodes: Node<'Msg> list) : Content<'E> =
        Content.Children(nodes |> List.map pc.Child)

    /// A container div: class (plus the style site's class), the site's
    /// inline props, extra attributes, then the children. The slot comes
    /// first, where the strict-CSP slot inventory scan reads it.
    let private styled
        (pc: PlanContext<'Msg, 'E>)
        (slot: string)
        (className: string)
        (declarations: (string * string) list)
        (extra: Prop list)
        (nodes: Node<'Msg> list)
        : Plan<'E> =
        let siteClass, styleProps =
            styleSite pc.Csp pc.Collector pc.NodeId slot declarations

        Plan.element "div" ([ Prop.Attr("class", className + siteClass) ] @ styleProps @ extra) (children pc nodes)

    /// Phase 390 / Phase 3159 (D78) — orthogonal landmark container. Every
    /// `BoxRole` emits its semantic landmark element and `.fuaran-box-{role}` class,
    /// AND honours every `BoxLayout` (`Auto | Flex | Grid | Masonry`). Headed boxes
    /// emit `<header class="fuaran-card-heading">` + `<div class="fuaran-card-body ...">`.
    let box (pc: PlanContext<'Msg, 'E>) (spec: BoxSpec<'Msg>) : Plan<'E> =
        let brk = Theme.printBreakClasses spec.KeepTogether spec.BreakBefore
        let roleTag, roleClass = Css.boxRoleTagAndClass spec.Role
        let themeDecls, themeRefusalAttrs = Sanitize.sanitizeThemeScope spec.ThemeScope
        let themeRefusalProps = Plan.attrs themeRefusalAttrs

        let themeSiteClass, themeStyleProps =
            styleSite pc.Csp pc.Collector pc.NodeId "theme" (Csp.Declarations.themeScope themeDecls)

        let keyBindingsProps =
            if List.isEmpty spec.KeyBindings then
                []
            else
                let keyNames =
                    spec.KeyBindings |> List.map (fun kb -> boxKeyToken kb.Key) |> String.concat ","

                [ Prop.Attr("tabindex", "0")
                  Prop.Attr("data-fuaran-key-bindings", keyNames)
                  Prop.Behaviour(Attach.BoxKeyDown, "") ]

        let layoutSiteClass, layoutStyleProps, layoutClass, extra =
            match spec.Layout with
            | BoxLayout.Auto -> "", [], Css.Class.LayoutDashboard, []
            | BoxLayout.Grid(cols, gridTemplateColumns, gridGap) ->
                let declared =
                    match gridTemplateColumns with
                    | Some custom -> custom
                    | None -> sprintf "repeat(%d, 1fr)" cols

                let templateColumns, refusalAttrs =
                    Sanitize.sanitizeCssValueForSlot "grid-template-columns" declared

                let sc, sp =
                    styleSite pc.Csp pc.Collector pc.NodeId "grid" (Csp.Declarations.grid templateColumns gridGap)

                sc, sp, Css.Class.LayoutGrid + Css.gridFact gridTemplateColumns.IsSome cols, Plan.attrs refusalAttrs
            | BoxLayout.Masonry(cols, masonryGap) ->
                let sc, sp =
                    styleSite pc.Csp pc.Collector pc.NodeId "masonry" (Csp.Declarations.masonry cols masonryGap)

                sc, sp, Css.Class.LayoutMasonry + Css.masonryFact cols, []
            | BoxLayout.Flex(direction, flexWrap, flexGap) ->
                let sc, sp =
                    styleSite pc.Csp pc.Collector pc.NodeId "flex" (Csp.Declarations.flex flexGap)

                sc, sp, Css.layoutStack (Css.stackDirection direction) (Css.stackWrap flexWrap), []

        match spec.Heading with
        | None ->
            let mergedStyleProps =
                match themeStyleProps, layoutStyleProps with
                | [ Prop.Style a ], [ Prop.Style b ] -> [ Prop.Style(a @ b) ]
                | a, [] -> a
                | [], b -> b
                | a, b -> a @ b

            Plan.element
                roleTag
                ([ Prop.Attr("class", roleClass + " " + layoutClass + themeSiteClass + layoutSiteClass + brk) ]
                 @ mergedStyleProps
                 @ extra
                 @ themeRefusalProps
                 @ keyBindingsProps)
                (children pc spec.Children)
        | Some heading ->
            Plan.element
                roleTag
                ([ Prop.Attr("class", roleClass + themeSiteClass + brk) ]
                 @ themeStyleProps
                 @ themeRefusalProps
                 @ keyBindingsProps)
                (Content.Children
                    [ Plan.classText
                          "header"
                          Css.Class.CardHeading
                          (BindingResolver.resolveTextSource pc.Sources heading)
                      Plan.element
                          "div"
                          ([ Prop.Attr("class", Css.Class.CardBody + " " + layoutClass + layoutSiteClass) ]
                           @ layoutStyleProps
                           @ extra)
                          (children pc spec.Children) ])

    /// Phase 3342 (D119) — pure resolved geometry and ARIA state for `SplitPanel`,
    /// shared identically between client (`SplitPanelControl`) and server (`LayoutPlan.splitPanel`).
    type SplitPanelResolved =
        { IsInteractive: bool
          MinWeight: float
          MaxWeight: float
          EffectiveWeight: float
          Collapsed: bool
          LeftWeight: float
          RightWeight: float
          PctMin: int
          PctMax: int
          PctNow: int }

    let private isFiniteFloat (v: float) =
        not (System.Double.IsNaN v) && not (System.Double.IsInfinity v)

    let private pctOfWeight (w: float) : int =
        int (System.Math.Floor(w * 100.0 + 0.5))

    let resolveSplitPanel (sources: BindingSources) (spec: SplitPanelSpec<'Msg>) : SplitPanelResolved =
        let isInteractive = spec.WeightStateKey.IsSome || spec.CollapsedStateKey.IsSome

        if not isInteractive then
            let w = max 0.0 (min 1.0 spec.Weight)

            { IsInteractive = false
              MinWeight = 0.05
              MaxWeight = 0.95
              EffectiveWeight = w
              Collapsed = false
              LeftWeight = w
              RightWeight = 1.0 - w
              PctMin = 5
              PctMax = 95
              PctNow = pctOfWeight w }
        else
            let rawMin =
                match spec.MinWeight with
                | Some v when isFiniteFloat v && v >= 0.05 && v <= 0.95 -> v
                | _ -> 0.05

            let rawMax =
                match spec.MaxWeight with
                | Some v when isFiniteFloat v && v >= 0.05 && v <= 0.95 -> v
                | _ -> 0.95

            let minW, maxW = if rawMin <= rawMax then rawMin, rawMax else 0.05, 0.95

            let fallbackW = if isFiniteFloat spec.Weight then spec.Weight else 0.5

            let rawWeight =
                BindingResolver.readSplitPanelWeight sources spec.WeightStateKey
                |> Option.filter isFiniteFloat
                |> Option.defaultValue fallbackW

            let effWeight = max minW (min maxW rawWeight)

            let collapsed =
                BindingResolver.readSplitPanelCollapsed sources spec.CollapsedStateKey
                |> Option.defaultValue false

            let leftW = if collapsed then 0.0 else effWeight
            let rightW = if collapsed then 1.0 else 1.0 - effWeight

            { IsInteractive = true
              MinWeight = minW
              MaxWeight = maxW
              EffectiveWeight = effWeight
              Collapsed = collapsed
              LeftWeight = leftW
              RightWeight = rightW
              PctMin = pctOfWeight minW
              PctMax = pctOfWeight maxW
              PctNow = if collapsed then 0 else pctOfWeight effWeight }

    /// Two panes: the first child takes `Weight` (clamped to 0..1) of the row,
    /// the rest the remainder. Tolerant of any child count.
    /// Phase 3342 (D119): when `WeightStateKey` or `CollapsedStateKey` is set,
    /// renders the interactive `role="separator"` divider (and optional collapse
    /// toggle) while keeping static `SplitPanel` 100% byte-identical.
    let splitPanel (pc: PlanContext<'Msg, 'E>) (spec: SplitPanelSpec<'Msg>) : Plan<'E> =
        let resolved = resolveSplitPanel pc.Sources spec

        let left, right =
            match spec.Children with
            | [] -> [], []
            | a :: rest -> [ a ], rest

        let leftClass =
            if resolved.IsInteractive && resolved.Collapsed then
                Css.Class.SplitPaneLeftCollapsed
            else
                Css.Class.SplitPaneLeft

        let leftExtra =
            if resolved.IsInteractive && resolved.Collapsed then
                [ Prop.Attr("aria-hidden", "true") ]
            else
                []

        let leftPane =
            styled pc "split-left" leftClass (Csp.Declarations.splitPane resolved.LeftWeight) leftExtra left

        let rightPane =
            styled pc "split-right" Css.Class.SplitPaneRight (Csp.Declarations.splitPane resolved.RightWeight) [] right

        if not resolved.IsInteractive then
            Plan.classChildren "div" Css.Class.LayoutSplitPanel [ leftPane; rightPane ]
        else
            let outerClass =
                if resolved.Collapsed then
                    Css.Class.LayoutSplitPanelInteractiveCollapsed
                else
                    Css.Class.LayoutSplitPanelInteractive

            let outerProps =
                [ Prop.Attr("class", outerClass) ]
                @ (if resolved.Collapsed then
                       [ Prop.Attr("data-collapsed", "true") ]
                   else
                       [])

            let divider =
                Plan.element
                    "div"
                    [ Prop.Attr("class", Css.Class.SplitDivider)
                      Prop.Attr("role", "separator")
                      Prop.Attr("aria-orientation", "vertical")
                      Prop.Attr("aria-valuemin", string resolved.PctMin)
                      Prop.Attr("aria-valuemax", string resolved.PctMax)
                      Prop.Attr("aria-valuenow", string resolved.PctNow)
                      Prop.Attr("aria-label", "Resize panes")
                      Prop.Attr("tabindex", "0") ]
                    (Content.Children [])

            let collapseToggle =
                if spec.CollapsedStateKey.IsSome then
                    [ Plan.element
                          "button"
                          [ Prop.Attr("class", Css.Class.SplitCollapseToggle)
                            Prop.Attr("type", "button")
                            Prop.Attr("aria-expanded", if resolved.Collapsed then "false" else "true")
                            Prop.Attr(
                                "aria-label",
                                if resolved.Collapsed then
                                    "Expand pane"
                                else
                                    "Collapse pane"
                            ) ]
                          (Content.Text(if resolved.Collapsed then "\u25B8" else "\u25C2")) ]
                else
                    []

            Plan.element "div" outerProps (Content.Children([ leftPane; divider ] @ collapseToggle @ [ rightPane ]))

    /// The WAI-ARIA tabs pattern: a tablist of buttons (roving tabindex; a
    /// disabled tab is `aria-disabled` + `disabled` and attaches nothing) and
    /// the active child's tabpanel.
    let tabs (pc: PlanContext<'Msg, 'E>) (spec: TabsSpec<'Msg>) (model: TabsModel<'Msg>) : Plan<'E> =
        let tabId i = Ids.tab pc.NodeId i
        let panelId i = Ids.panel pc.NodeId i

        let tabButton (i: int) (t: ResolvedTab) : Plan<'E> =
            let isActive = i = model.ActiveIndex

            let cls =
                String.concat
                    " "
                    [ Css.Class.Tab
                      if isActive then
                          Css.Class.TabActive
                      if t.Disabled then
                          Css.Class.TabDisabled ]

            Plan.Element
                { Tag = "button"
                  // The tab's own DOM id is its identity under reconciliation.
                  Key = Some(tabId i)
                  Props =
                    [ Prop.Attr("id", tabId i)
                      Prop.Attr("class", cls)
                      Prop.Attr("role", "tab")
                      Prop.Attr("aria-selected", (if isActive then "true" else "false"))
                      Prop.Attr("aria-controls", panelId i)
                      Prop.Attr("tabIndex", (if isActive then "0" else "-1"))
                      Prop.Attr("data-tab-index", string i)
                      if t.Disabled then
                          Prop.Attr("aria-disabled", "true")
                          Prop.Flag "disabled"
                      else
                          Prop.Behaviour(Attach.TabSelect, string i) ]
                  Content =
                    Content.Children
                        [ t.Icon |> Plan.ofOption (DisplayPlan.iconHook Css.Class.TabIcon)
                          Plan.classText "span" Css.Class.TabLabel t.Label ] }

        Plan.classChildren
            "div"
            (Css.layoutTabs (Css.tabsOrientation spec.Orientation))
            [ Plan.element
                  "div"
                  [ Prop.Attr("class", Css.Class.TabsBar)
                    Prop.Attr("role", "tablist")
                    Prop.Attr("aria-orientation", (if model.Vertical then "vertical" else "horizontal"))
                    Prop.Behaviour(Attach.TabsKeyDown, "") ]
                  (Content.Children(model.Tabs |> List.mapi tabButton))
              Plan.classChildren
                  "div"
                  Css.Class.TabsPanels
                  [ model.ActiveChild
                    |> Plan.ofOption (fun child ->
                        Plan.element
                            "div"
                            [ Prop.Attr("id", panelId model.ActiveIndex)
                              Prop.Attr("role", "tabpanel")
                              Prop.Attr("aria-labelledby", tabId model.ActiveIndex)
                              Prop.Attr("tabIndex", "0")
                              Prop.Attr("class", Css.Class.TabsPanel) ]
                            (Content.Children [ pc.Child child ])) ] ]

    let summaryList (pc: PlanContext<'Msg, 'E>) (spec: SummaryListSpec<'Msg>) : Plan<'E> =
        Plan.classChildren
            "section"
            Css.Class.LayoutSummaryList
            [ spec.Heading
              |> Plan.ofOption (fun heading ->
                  Plan.classText
                      "header"
                      Css.Class.SummaryListHeading
                      (BindingResolver.resolveTextSource pc.Sources heading))
              Plan.element "div" [ Prop.Attr("class", Css.Class.SummaryListBody) ] (children pc spec.Children) ]

    /// A native `<details>`: open from the bound `Open`, else `DefaultOpen`.
    let disclosure (pc: PlanContext<'Msg, 'E>) (spec: DisclosureSpec<'Msg>) : Plan<'E> =
        let isOpen =
            BindingResolver.tryResolve pc.Sources spec.Open
            |> Option.defaultValue spec.DefaultOpen

        Plan.element
            "details"
            [ Prop.Attr("class", Css.Class.LayoutDisclosure)
              if isOpen then
                  Prop.Flag "open"
              Prop.Behaviour(Attach.DisclosureToggle, "") ]
            (Content.Children
                [ Plan.classText
                      "summary"
                      Css.Class.DisclosureSummary
                      (BindingResolver.resolveTextSource pc.Sources spec.Heading)
                  Plan.element "div" [ Prop.Attr("class", Css.Class.DisclosureBody) ] (children pc spec.Children) ])

    /// Numbered steps (a step IS its position, so the index is its key) and the
    /// active step's child. A step attaches selection only when `OnSelect` is
    /// declared.
    let stepper (pc: PlanContext<'Msg, 'E>) (spec: StepperSpec<'Msg>) : Plan<'E> =
        let activeIndex =
            BindingResolver.tryResolve pc.Sources spec.ActiveStep |> Option.defaultValue 0

        let step (i: int) : Plan<'E> =
            Plan.Element
                { Tag = "li"
                  Key = Some(reconciliationKey None i)
                  Props =
                    [ Prop.Attr(
                          "class",
                          (if i = activeIndex then
                               Css.Class.StepperStepActive
                           else
                               Css.Class.StepperStep)
                      )
                      Prop.Attr("data-step-index", string i)
                      if spec.OnSelect.IsSome then
                          Prop.Behaviour(Attach.StepSelect, string i) ]
                  Content = Content.Text(sprintf "%d" (i + 1)) }

        Plan.classChildren
            "div"
            Css.Class.LayoutStepper
            [ Plan.classChildren "ol" Css.Class.StepperNumbers (List.init spec.Children.Length step)
              Plan.classChildren
                  "div"
                  Css.Class.StepperBody
                  [ List.tryItem activeIndex spec.Children |> Plan.ofOption pc.Child ] ]

    /// Whether a `Modal` is open (an unresolved `Open` is closed).
    let modalOpen (sources: BindingResolver.BindingSources) (spec: ModalSpec<'Msg>) : bool =
        BindingResolver.tryResolve sources spec.Open |> Option.defaultValue false

    let private surfaceChildren
        (pc: PlanContext<'Msg, 'E>)
        (spec: ModalSpec<'Msg>)
        (headingClass: string)
        (dismissClass: string)
        (bodyClass: string)
        (headingId: string option)
        : Plan<'E> list =
        [ spec.Heading
          |> Plan.ofOption (fun h ->
              let headingProps =
                  match headingId with
                  | Some hid -> [ Prop.Attr("id", hid); Prop.Attr("class", headingClass) ]
                  | None -> [ Prop.Attr("class", headingClass) ]

              Plan.element "h2" headingProps (Content.Text(BindingResolver.resolveTextSource pc.Sources h)))
          if spec.Dismissable then
              Plan.element
                  "button"
                  [ Prop.Attr("class", dismissClass)
                    Prop.Attr("type", "button")
                    Prop.Attr("aria-label", "Close")
                    Prop.Behaviour(Attach.ModalDismiss, "") ]
                  (Content.Text "×")
          Plan.element "div" [ Prop.Attr("class", bodyClass) ] (children pc spec.Children) ]

    /// A popover's dialog surface — the child of its positioned outer element.
    let popoverDialog (pc: PlanContext<'Msg, 'E>) (spec: ModalSpec<'Msg>) : Plan<'E> =
        Plan.element
            "div"
            [ Prop.Attr("class", Css.Class.PopoverSurface); Prop.Attr("role", "dialog") ]
            (Content.Children(
                surfaceChildren pc spec Css.Class.PopoverHeading Css.Class.PopoverDismiss Css.Class.PopoverBody None
            ))

    /// A modal (overlay + dialog) or a popover (outer element + dialog surface),
    /// forwarding `semanticAttrs` onto `.fuaran-modal-dialog` for blocking modals
    /// (Phase 2877). A closed one renders `hidden`.
    let modalWith
        (pc: PlanContext<'Msg, 'E>)
        (spec: ModalSpec<'Msg>)
        (semanticAttrs: (string * string) list)
        : Plan<'E> =
        let isOpen = modalOpen pc.Sources spec

        if spec.Modality = ModalityKind.Popover then
            Plan.element
                "div"
                [ Prop.Attr("class", Css.Class.Popover)
                  if not isOpen then
                      Prop.Flag "hidden"
                  match spec.Anchor with
                  | Some a -> Prop.Attr("data-fuaran-popover-anchor", a)
                  | None -> () ]
                (Content.Children [ popoverDialog pc spec ])
        else
            let roleValue =
                semanticAttrs
                |> List.tryFind (fun (k, _) -> k = "role")
                |> Option.map snd
                |> Option.defaultValue "dialog"

            let ariaModalValue =
                semanticAttrs
                |> List.tryFind (fun (k, _) -> k = "aria-modal")
                |> Option.map snd
                |> Option.defaultValue "true"

            let remainingSemanticAttrs =
                semanticAttrs |> List.filter (fun (k, _) -> k <> "role" && k <> "aria-modal")

            let hasExplicitName =
                remainingSemanticAttrs
                |> List.exists (fun (k, _) -> k = "aria-label" || k = "aria-labelledby")

            let headingId =
                if spec.Heading.IsSome && not hasExplicitName then
                    Some(pc.NodeId + "-heading")
                else
                    None

            let dialogProps =
                [ Prop.Attr("class", Css.Class.ModalDialog)
                  Prop.Attr("role", roleValue)
                  Prop.Attr("aria-modal", ariaModalValue)
                  match headingId with
                  | Some hid -> Prop.Attr("aria-labelledby", hid)
                  | None -> ()
                  yield! Plan.attrs remainingSemanticAttrs ]

            Plan.element
                "div"
                [ Prop.Attr("class", Css.Class.ModalOverlay)
                  if not isOpen then
                      Prop.Flag "hidden"
                  if spec.Dismissable then
                      Prop.Behaviour(Attach.ModalOverlay, "") ]
                (Content.Children
                    [ Plan.element
                          "div"
                          dialogProps
                          (Content.Children(
                              surfaceChildren
                                  pc
                                  spec
                                  Css.Class.ModalHeading
                                  Css.Class.ModalDismiss
                                  Css.Class.ModalBody
                                  headingId
                          )) ])

    let private themeScopeSite
        (csp: Csp.CspMode)
        (collector: Csp.StyleCollector option)
        (nodeId: string)
        (decls: (string * string) list)
        : string * Prop list =
        styleSite csp collector nodeId "theme" (Csp.Declarations.themeScope decls)

    /// Phase 3343 — compute the CSP-compliant class suffix and inline style
    /// declarations to forward an enclosing lexical `Box.ThemeScope` onto a
    /// client `PopoverSurface` root element.
    let popoverThemeStyle
        (csp: Csp.CspMode)
        (collector: Csp.StyleCollector option)
        (nodeId: string)
        (activeThemeScope: Map<string, string>)
        : string * (string * string) list =
        let decls = Theme.themeScopeDeclarations activeThemeScope

        if List.isEmpty decls then
            "", []
        else
            let siteClass, styleProps = themeScopeSite csp collector nodeId decls

            let inlineDecls =
                styleProps
                |> List.collect (function
                    | Prop.Style pairs -> pairs
                    | _ -> [])

            siteClass, inlineDecls

    /// Phase 3343 — modal or popover plan that forwards any active lexical
    /// `Box.ThemeScope` declarations onto the overlay root element (`.fuaran-modal-overlay`
    /// or `.fuaran-popover`) via CSP slot `"theme"` so overlays preserve their
    /// enclosing scope tokens even when portalled out of the lexical container.
    let modalWithThemeScope
        (pc: PlanContext<'Msg, 'E>)
        (spec: ModalSpec<'Msg>)
        (semanticAttrs: (string * string) list)
        (activeThemeScope: Map<string, string>)
        : Plan<'E> =
        let basePlan = modalWith pc spec semanticAttrs
        let decls = Theme.themeScopeDeclarations activeThemeScope

        if List.isEmpty decls then
            basePlan
        else
            let siteClass, styleProps = themeScopeSite pc.Csp pc.Collector pc.NodeId decls

            match basePlan with
            | Plan.Element el ->
                let updatedProps =
                    (el.Props
                     |> List.map (function
                         | Prop.Attr("class", cls) -> Prop.Attr("class", cls + siteClass)
                         | p -> p))
                    @ styleProps

                Plan.Element { el with Props = updatedProps }
            | other -> other

    /// A modal (overlay + dialog) or a popover (outer element + dialog surface).
    /// A closed one renders `hidden`. The client's popover outer element is its
    /// own positioning component, which writes the same attributes; it takes
    /// `popoverDialog` as its child.
    let modal (pc: PlanContext<'Msg, 'E>) (spec: ModalSpec<'Msg>) : Plan<'E> = modalWith pc spec []

    /// A focusable scroll container (keyboard-scrollable, WCAG 2.1.1) whose
    /// max extents ride the CSP style site.
    let scrollArea (pc: PlanContext<'Msg, 'E>) (spec: ScrollAreaSpec<'Msg>) : Plan<'E> =
        let siteClass, styleProps =
            styleSite pc.Csp pc.Collector pc.NodeId "scroll" (Csp.Declarations.scrollArea spec.MaxHeight spec.MaxWidth)

        let followProps =
            if spec.FollowEnd then
                [ Prop.Attr("data-fuaran-follow-end", "true")
                  Prop.Behaviour(Attach.ScrollFollowEnd, "") ]
            else
                []

        Plan.element
            "div"
            ([ Prop.Attr("class", Css.scrollArea spec.Orientation + siteClass)
               Prop.Attr("tabindex", "0") ]
             @ followProps
             @ styleProps)
            (children pc spec.Children)

// ─── Media kinds (Phase 2278) ──────────────────────────────────────────────

/// Link, Image, Media and Embed: the egress, srcset and class-map logic each
/// renderer used to carry twice "kept in step" by comment. `semanticAttrs` is
/// the node's a11y projection for the kinds whose body IS the semantic element
/// (Phase 951).
[<RequireQualifiedAccess>]
module MediaPlan =

    /// A media URL that passed egress, or `None` when it resolved empty or was
    /// refused — a refused secondary URL (a srcset candidate, a track, a
    /// poster) is dropped rather than marked.
    let private acceptedMediaUrl (pc: PlanContext<'Msg, 'E>) (src: Binding<string>) : string option =
        let resolved =
            BindingResolver.tryResolveScalarText pc.Sources src |> Option.defaultValue ""

        let safe, refusal =
            Sanitize.sanitizeUrlForEgress pc.Egress Sanitize.EgressClass.Media resolved

        if safe = "" || not (List.isEmpty refusal) then
            None
        else
            Some safe

    /// Every character as a decimal character reference — the protected
    /// e-mail link's obfuscation (Phase 1056).
    let private entityEncode (s: string) : string =
        s |> Seq.map (fun c -> "&#" + string (int c) + ";") |> String.concat ""

    /// The protected anchor's classes, as their own literal so the class
    /// vocabulary scan reads them.
    let private protectedLinkClass = "fuaran-link fuaran-link-protected"

    /// A hyperlink through the hyperlink egress class and the target / rel
    /// sanitiser. A protected `mailto:` link is written as entity-encoded
    /// markup inside its wrapper, so a scraper reading the source finds no
    /// plain address; the document it builds is the same anchor on both tiers.
    let link (pc: PlanContext<'Msg, 'E>) (spec: LinkSpec) (semanticAttrs: (string * string) list) : Plan<'E> =
        let resolvedHref =
            BindingResolver.tryResolveScalarText pc.Sources spec.Href
            |> Option.defaultValue ""

        let safeHref, egressAttrs =
            Sanitize.sanitizeUrlForEgress pc.Egress Sanitize.EgressClass.Hyperlink resolvedHref

        let safeTarget, safeRel = Sanitize.sanitizeLinkAnchor spec.Target spec.Rel
        let label = BindingResolver.resolveTextSource pc.Sources spec.Label

        match spec.Protection with
        | Some LinkProtection.Email when safeHref.StartsWith("mailto:", System.StringComparison.Ordinal) ->
            Plan.element
                "span"
                ([ Prop.Attr("class", Css.Class.LinkProtectedWrap) ] @ Plan.attrs semanticAttrs)
                (Content.InnerHtml(
                    "<a class=\""
                    + protectedLinkClass
                    + "\" href=\""
                    + entityEncode safeHref
                    + "\">"
                    + entityEncode label
                    + "</a>"
                ))
        | _ ->
            Plan.element
                "a"
                ([ Prop.Attr("class", Css.Class.Link)
                   Prop.Attr("href", safeHref)
                   match safeRel with
                   | Some rel -> Prop.Attr("rel", rel)
                   | None -> ()
                   match safeTarget with
                   | Some target -> Prop.Attr("target", target)
                   | None -> ()
                   if spec.Download then
                       Prop.Flag "download" ]
                 @ Plan.attrs semanticAttrs
                 @ Plan.attrs egressAttrs)
                (Content.Text label)

    /// An image: variant / fit / aspect classes, egress-checked `src`, the
    /// width-sorted `srcset` of the candidates that pass egress, lazy loading,
    /// an expand link (only for an accepted, unrefused source) and a caption.
    let image (pc: PlanContext<'Msg, 'E>) (spec: ImageSpec) (semanticAttrs: (string * string) list) : Plan<'E> =
        let resolvedSrc =
            BindingResolver.tryResolveScalarText pc.Sources spec.Src
            |> Option.defaultValue ""

        let safeSrc, egressAttrs =
            Sanitize.sanitizeUrlForEgress pc.Egress Sanitize.EgressClass.Media resolvedSrc

        let srcSetAttrs =
            let candidates =
                spec.SrcSet
                |> List.sortBy _.Width
                |> List.choose (fun entry ->
                    acceptedMediaUrl pc entry.Src
                    |> Option.map (fun safe -> safe + " " + string entry.Width + "w"))

            match candidates with
            | [] -> []
            | xs -> [ "srcset", String.concat ", " xs; "sizes", "100vw" ]

        let loadingAttrs =
            match spec.Loading with
            | ImageLoading.Eager -> []
            | ImageLoading.Lazy -> [ "loading", "lazy" ]

        let img =
            Plan.element
                "img"
                ([ Prop.Attr(
                       "class",
                       Css.imageVariant spec.Variant
                       + Css.imageFit spec.Fit
                       + Css.imageAspect spec.AspectRatio
                   )
                   Prop.Attr("src", safeSrc)
                   Prop.Attr("alt", BindingResolver.resolveTextSource pc.Sources spec.Alt) ]
                 @ Plan.attrs srcSetAttrs
                 @ Plan.attrs loadingAttrs
                 @ Plan.attrs semanticAttrs
                 @ Plan.attrs egressAttrs)
                Content.Empty

        let expandable =
            if spec.Expandable && safeSrc <> "" && List.isEmpty egressAttrs then
                Plan.element
                    "a"
                    [ Prop.Attr("class", Css.Class.ImageExpand)
                      Prop.Attr("href", safeSrc)
                      Prop.Attr("data-fuaran-expandable", "") ]
                    (Content.Children [ img ])
            else
                img

        match spec.Caption with
        | None -> expandable
        | Some caption ->
            Plan.classChildren
                "figure"
                Css.Class.ImageFigure
                [ expandable
                  Plan.classText
                      "figcaption"
                      Css.Class.ImageFigureCaption
                      (BindingResolver.resolveTextSource pc.Sources caption) ]

    let private trackKindToken (k: TrackKind) : string =
        match k with
        | TrackKind.Subtitles -> "subtitles"
        | TrackKind.Captions -> "captions"
        | TrackKind.Descriptions -> "descriptions"
        | TrackKind.Chapters -> "chapters"

    /// Video or audio: egress-checked source, the timed-text tracks that pass
    /// egress (the first `Default` per kind keeps it — HTML allows one), an
    /// accepted poster, autoplay always muted, and an optional transcript
    /// disclosure beside the element.
    let media (pc: PlanContext<'Msg, 'E>) (spec: MediaSpec) (semanticAttrs: (string * string) list) : Plan<'E> =
        let resolvedSrc =
            BindingResolver.tryResolveScalarText pc.Sources spec.Src
            |> Option.defaultValue ""

        let safeSrc, egressAttrs =
            Sanitize.sanitizeUrlForEgress pc.Egress Sanitize.EgressClass.Media resolvedSrc

        let label = BindingResolver.resolveTextSource pc.Sources spec.Label

        let tracks =
            spec.Tracks
            |> List.fold
                (fun (claimed: Set<string>, acc) (t: TrackEntry) ->
                    match acceptedMediaUrl pc t.Src with
                    | None -> claimed, acc
                    | Some safe ->
                        let token = trackKindToken t.Kind
                        let takesDefault = t.Default && not (Set.contains token claimed)

                        let track =
                            Plan.element
                                "track"
                                [ Prop.Attr("kind", token)
                                  Prop.Attr("src", safe)
                                  Prop.Attr("srclang", t.SrcLang)
                                  Prop.Attr("label", BindingResolver.resolveTextSource pc.Sources t.Label)
                                  if takesDefault then
                                      Prop.Flag "default" ]
                                Content.Empty

                        (if takesDefault then Set.add token claimed else claimed), track :: acc)
                (Set.empty, [])
            |> snd
            |> List.rev

        let shared (variantClass: string) : Prop list =
            [ Prop.Attr("class", Css.media variantClass)
              Prop.Attr("src", safeSrc)
              Prop.Attr("aria-label", label)
              if spec.Controls then
                  Prop.Flag "controls"
              if spec.Loop then
                  Prop.Flag "loop" ]

        let trailing = Plan.attrs semanticAttrs @ Plan.attrs egressAttrs

        let content =
            if List.isEmpty tracks then
                Content.Empty
            else
                Content.Children tracks

        let element =
            match spec.Kind with
            | MediaKind.Video(autoplay, poster) ->
                Plan.element
                    "video"
                    (shared Css.Class.MediaVideo
                     @ [ match poster |> Option.bind (acceptedMediaUrl pc) with
                         | Some p -> Prop.Attr("poster", p)
                         | None -> ()
                         if autoplay then
                             Prop.Flag "autoplay"
                             Prop.Flag "muted" ]
                     @ trailing)
                    content
            | MediaKind.Audio -> Plan.element "audio" (shared Css.Class.MediaAudio @ trailing) content

        match spec.Transcript with
        | None -> element
        | Some transcript ->
            Plan.classChildren
                "div"
                Css.Class.MediaGroup
                [ element
                  Plan.element
                      "details"
                      [ Prop.Attr("class", Css.Class.MediaTranscript)
                        Prop.Attr("aria-label", label) ]
                      (Content.Children
                          [ Plan.classText "summary" Css.Class.MediaTranscriptSummary "Transcript"
                            Plan.classText
                                "div"
                                Css.Class.MediaTranscriptBody
                                (BindingResolver.resolveTextSource pc.Sources transcript) ]) ]

    /// A sandboxed, lazy, strict-referrer iframe; external `Src` frames
    /// carry the declared relaxations and egress-filtered `src`, while inline
    /// `SrcDoc` frames (Phase 3179, D80) are always locked to `sandbox=""`,
    /// omit `src` and `allow`, and sanitize `srcdoc` through `sanitizeEmbedSrcDoc`.
    let embed (pc: PlanContext<'Msg, 'E>) (spec: EmbedSpec) (semanticAttrs: (string * string) list) : Plan<'E> =
        let baseProps =
            [ Prop.Attr("class", Css.Class.Embed + Css.embedAspect spec.AspectRatio)
              Prop.Attr("title", BindingResolver.resolveTextSource pc.Sources spec.Title) ]

        match spec.SrcDoc with
        | Some rawHtml ->
            Plan.element
                "iframe"
                (baseProps
                 @ [ Prop.Attr("sandbox", "")
                     Prop.Attr("loading", "lazy")
                     Prop.Attr("referrerpolicy", "strict-origin-when-cross-origin")
                     Prop.Attr("srcdoc", Sanitize.sanitizeEmbedSrcDoc rawHtml) ]
                 @ Plan.attrs semanticAttrs)
                Content.Empty
        | None ->
            let resolvedSrc =
                spec.Src
                |> Option.bind (BindingResolver.tryResolveScalarText pc.Sources)
                |> Option.defaultValue ""

            let safeSrc, egressAttrs = Sanitize.sanitizeEmbedSrcForEgress pc.Egress resolvedSrc
            let has p = List.contains p spec.Permissions

            let sandboxTokens =
                [ if has EmbedPermission.AllowScripts then
                      "allow-scripts"
                  if has EmbedPermission.AllowSameOrigin then
                      "allow-same-origin"
                  if has EmbedPermission.AllowForms then
                      "allow-forms" ]

            Plan.element
                "iframe"
                (baseProps
                 @ [ Prop.Attr("sandbox", String.concat " " sandboxTokens)
                     Prop.Attr("loading", "lazy")
                     Prop.Attr("referrerpolicy", "strict-origin-when-cross-origin")
                     match safeSrc with
                     | Some s -> Prop.Attr("src", s)
                     | None -> ()
                     if has EmbedPermission.AllowFullscreen then
                         Prop.Attr("allow", "fullscreen") ]
                 @ Plan.attrs semanticAttrs
                 @ Plan.attrs egressAttrs)
                Content.Empty

// ─── Structural kinds' leaf markup (Phase 2278) ────────────────────────────

/// The six structural kinds (ErrorBoundary, Switch, Custom, FragmentDecl,
/// FragmentRef, Mount) are WALK CONTROL — they decide which node renders and
/// how (error suspension, case selection, fragment expansion with cycle
/// tracking, host renderer registries, guest loaders), and the walk is each
/// renderer's own, so they stay renderer-side by nature (Phase 2278 ruling).
/// The leaf markup both tiers emit for them is planned here.
/// The input kinds (Phase 2290). Each control is ONE plan both renderers
/// emit: the client binds its handlers at the named attachment points, the
/// server serves it inert. The kinds whose client form is a stateful
/// component (the combobox, the token field, a writable rating, a
/// `Binding.Local` buffer, the upload drop zone and stream shell) have a
/// static FLOOR here — what a document without script can honour — which the
/// server emits; the client renders its component in their place, by nature.
[<RequireQualifiedAccess>]
module InputPlan =

    let private optionPlan (value: string) (label: string) (selected: bool) : Plan<'E> =
        Plan.Element
            { Tag = "option"
              Key = Some value
              Props =
                [ Prop.Attr("value", value)
                  if selected then
                      Prop.Selected ]
              Content = Content.Text label }

    /// A `<datalist>` of suggestions: the user agent's own popup.
    let private datalist
        (sources: BindingResolver.BindingSources)
        (listId: string)
        (options: SelectOption list)
        : Plan<'E> =
        Plan.element
            "datalist"
            [ Prop.Attr("id", listId) ]
            (Content.Children
                [ for option in options ->
                      Plan.element
                          "option"
                          [ Prop.Attr("value", option.Value) ]
                          (Content.Text(BindingResolver.resolveTextSource sources option.Label)) ])

    let private resolvesTrue (sources: BindingResolver.BindingSources) (binding: Binding<bool> option) : bool =
        binding
        |> Option.bind (BindingResolver.tryResolve sources)
        |> Option.defaultValue false

    // A control's value, read through its field's own payload codec, so a State
    // key holding a wire value (a seed, an `Action.SetState` write) reads as the
    // payload a raw client edit stores (`BindingResolver.resolveFieldValue`).
    let private fieldText sources (b: Binding<string>) =
        BindingResolver.tryResolveScalarText sources b

    let private fieldNumber sources (b: Binding<float>) =
        BindingResolver.tryResolveFieldValue FieldValue.decodeNumber sources b

    let private fieldBool sources (b: Binding<bool>) =
        BindingResolver.tryResolveFieldValue FieldValue.decodeBool sources b

    /// An end of a numeric pair as its input shows it: blank where nobody has given one.
    let private endText (v: float) : string =
        if System.Double.IsNaN v then "" else string v

    let private fieldTokens sources (b: Binding<string list>) =
        BindingResolver.tryResolveFieldValue FieldValue.decodeTokens sources b

    /// A string slot's choice: null / empty is no selection.
    let private chosen (sources: BindingResolver.BindingSources) (binding: Binding<string>) : string option =
        fieldText sources binding
        // `IsNullOrEmpty` rather than `isNull`: the resolved string is
        // non-nullable to the type checker (FS3261 under nullness), and a
        // default-less State still resolves null at run time.
        |> Option.bind (fun s -> if System.String.IsNullOrEmpty s then None else Some s)

    let private dateInputType (variant: DateTimeVariant) : string =
        match variant with
        | DateTimeVariant.Date -> "date"
        | DateTimeVariant.Time -> "time"
        | DateTimeVariant.DateTime -> "datetime-local"

    /// `min` / `max` / `step` on a date control, each when declared.
    let private bounds (mn: string option) (mx: string option) (st: float option) : Prop list =
        [ match mn with
          | Some m -> Prop.Attr("min", m)
          | None -> ()
          match mx with
          | Some m -> Prop.Attr("max", m)
          | None -> ()
          match st with
          | Some s -> Prop.Attr("step", string s)
          | None -> () ]

    /// Attributes for a single-thumb `Slider` control (`<input type="range">`, clamped value, ARIA & optional unit).
    let private sliderProps (mn: float) (mx: float) (st: float option) (un: string option) (rawVal: float) : Prop list =
        let clamped =
            if System.Double.IsNaN rawVal || System.Double.IsInfinity rawVal then
                mn
            elif rawVal < mn then
                mn
            elif rawVal > mx then
                mx
            else
                rawVal

        let vText = string clamped
        let minText = string mn
        let maxText = string mx

        let unitAttrs =
            match un with
            | Some u when not (System.String.IsNullOrWhiteSpace u) ->
                [ Prop.Attr("aria-valuetext", vText + " " + u)
                  Prop.Attr("data-fuaran-slider-unit", u) ]
            | _ -> []

        [ Prop.Value vText ]
        @ bounds (Some minText) (Some maxText) st
        @ [ Prop.Attr("aria-valuemin", minText)
            Prop.Attr("aria-valuemax", maxText)
            Prop.Attr("aria-valuenow", vText) ]
        @ unitAttrs

    /// Phase 864 — a declared rule projected onto the platform's own
    /// constraint attributes, so the browser enforces it. `pattern` only where
    /// HTML has it (never on a `<textarea>`); `compare` has no HTML equivalent
    /// and rides as a visible declaration, never claimed as coverage.
    let ruleAttrs (withPattern: bool) (rule: FieldRule option) : Prop list =
        match rule with
        | None -> []
        | Some r ->
            [ if withPattern then
                  match r.Pattern with
                  | Some p -> Prop.Attr("pattern", p)
                  | None -> ()
              match r.MinLength with
              | Some n -> Prop.Attr("minlength", string n)
              | None -> ()
              match r.MaxLength with
              | Some n -> Prop.Attr("maxlength", string n)
              | None -> ()
              match r.Compare with
              | Some c -> Prop.Attr("data-fuaran-field-compare", FieldRules.compareDeclaration c)
              | None -> () ]

    /// A `Button`: the variant class, the label (beside the icon hook when
    /// declared), the author tooltip, `data-fuaran-commit` for an explicit
    /// per-field flush (the server-driven shim's "Apply" boundary, Phase 152;
    /// inert on the client), the node's a11y projection, `disabled`. The click
    /// is `Attach.ButtonClick`. The client's unwired-action cue is a runtime
    /// decoration its emitter applies (Phase 2290 ruling R1), not plan.
    let button
        (sources: BindingResolver.BindingSources)
        (style: SemanticStyle)
        (spec: ButtonSpec<'Msg>)
        (semanticAttrs: (string * string) list)
        : Plan<'E> =
        let label = BindingResolver.resolveTextSource sources spec.Label
        let variantClass = Css.button (Css.buttonVariant style.Appearance style.Tone)
        let isDisabled = resolvesTrue sources spec.Disabled

        let labelContent (iconOpt: string option) (text: string) =
            match iconOpt with
            | Some icon -> Content.Children [ DisplayPlan.iconHook Css.Class.ButtonIcon icon; Plan.TextNode text ]
            | None -> Content.Text text

        if List.isEmpty spec.Menu then
            Plan.element
                "button"
                [ Prop.Attr("class", variantClass)
                  match spec.Tooltip with
                  | Some t -> Prop.Attr("title", BindingResolver.resolveTextSource sources t)
                  | None -> ()
                  match spec.OnClick with
                  | Some(Action.CommitLocal fieldId) -> Prop.Attr("data-fuaran-commit", fieldId)
                  | _ -> ()
                  yield! Plan.attrs semanticAttrs
                  if isDisabled then
                      Prop.Flag "disabled"
                  Prop.Behaviour(Attach.ButtonClick, "") ]
                (labelContent spec.Icon label)
        else
            // Phase 3341 (D118; WIRE_FORMAT §3.6.54) — deterministic zero-JS `<details>`
            // disclosure floor for pure action-menu buttons (`OnClick = None`) and split
            // primary-plus-chevron buttons (`OnClick = Some _`).
            let chevron =
                Plan.element
                    "span"
                    [ Prop.Attr("class", Css.Class.ButtonMenuChevron)
                      Prop.Attr("aria-hidden", "true") ]
                    (Content.Text "\u25BE")

            let menuItems =
                [ for index, item in List.indexed spec.Menu ->
                      let itemLabel = BindingResolver.resolveTextSource sources item.Label
                      let itemDisabled = isDisabled || item.Disabled
                      let itemClass = Css.buttonMenuItem (Css.menuItemToneSuffix item.Tone)

                      Plan.element
                          "button"
                          [ Prop.Attr("class", itemClass)
                            Prop.Attr("type", "button")
                            Prop.Attr("role", "menuitem")
                            Prop.Attr("data-menu-index", string index)
                            match item.Action with
                            | Action.CommitLocal fieldId -> Prop.Attr("data-fuaran-commit", fieldId)
                            | _ -> ()
                            if itemDisabled then
                                Prop.Attr("aria-disabled", "true")
                                Prop.Flag "disabled" ]
                          (labelContent item.Icon itemLabel) ]

            let menuList =
                Plan.element
                    "div"
                    [ Prop.Attr("class", Css.Class.ButtonMenuList); Prop.Attr("role", "menu") ]
                    (Content.Children menuItems)

            match spec.OnClick with
            | None ->
                let menuContainerClass =
                    if isDisabled then
                        Css.Class.ButtonMenu + " " + Css.Class.ButtonMenuDisabled
                    else
                        Css.Class.ButtonMenu

                let summaryChildren =
                    match spec.Icon with
                    | Some icon -> [ DisplayPlan.iconHook Css.Class.ButtonIcon icon; Plan.TextNode label; chevron ]
                    | None -> [ Plan.TextNode label; chevron ]

                let summary =
                    Plan.element
                        "summary"
                        [ Prop.Attr("class", variantClass + " " + Css.Class.ButtonMenuTrigger)
                          match spec.Tooltip with
                          | Some t -> Prop.Attr("title", BindingResolver.resolveTextSource sources t)
                          | None -> ()
                          yield! Plan.attrs semanticAttrs
                          if isDisabled then
                              Prop.Attr("aria-disabled", "true")
                              Prop.Attr("tabindex", "-1") ]
                        (Content.Children summaryChildren)

                Plan.element
                    "details"
                    [ Prop.Attr("class", menuContainerClass)
                      if isDisabled then
                          Prop.Attr("aria-disabled", "true") ]
                    (Content.Children [ summary; menuList ])
            | Some primaryAction ->
                let splitClass =
                    if isDisabled then
                        Css.Class.ButtonSplit + " " + Css.Class.ButtonMenuDisabled
                    else
                        Css.Class.ButtonSplit

                let primaryBtn =
                    Plan.element
                        "button"
                        [ Prop.Attr("class", variantClass + " " + Css.Class.ButtonSplitPrimary)
                          Prop.Attr("type", "button")
                          match spec.Tooltip with
                          | Some t -> Prop.Attr("title", BindingResolver.resolveTextSource sources t)
                          | None -> ()
                          match primaryAction with
                          | Action.CommitLocal fieldId -> Prop.Attr("data-fuaran-commit", fieldId)
                          | _ -> ()
                          yield! Plan.attrs semanticAttrs
                          if isDisabled then
                              Prop.Flag "disabled" ]
                        (labelContent spec.Icon label)

                let moreLabel =
                    if label.Trim() = "" then
                        "More actions"
                    else
                        "More actions for " + label

                let chevronSummary =
                    Plan.element
                        "summary"
                        [ Prop.Attr(
                              "class",
                              variantClass
                              + " "
                              + Css.Class.ButtonMenuTrigger
                              + " "
                              + Css.Class.ButtonSplitTrigger
                          )
                          Prop.Attr("aria-label", moreLabel)
                          if isDisabled then
                              Prop.Attr("aria-disabled", "true")
                              Prop.Attr("tabindex", "-1") ]
                        (Content.Children [ chevron ])

                let disclosure =
                    Plan.element
                        "details"
                        [ Prop.Attr("class", Css.Class.ButtonMenu)
                          if isDisabled then
                              Prop.Attr("aria-disabled", "true") ]
                        (Content.Children [ chevronSummary; menuList ])

                Plan.element
                    "div"
                    [ Prop.Attr("class", splitClass)
                      Prop.Attr("role", "group")
                      if isDisabled then
                          Prop.Attr("aria-disabled", "true") ]
                    (Content.Children [ primaryBtn; disclosure ])

    /// Phase 2571 — a `Select`'s options under its `groups` (WIRE_FORMAT
    /// §3.6.30): one `<optgroup label>` per group in list order, holding the
    /// options it names in `source` order, then the options no group names,
    /// ungrouped. No groups: the options as one flat list. A group value the
    /// resolved options do not hold (a bound source) is simply not drawn.
    let private groupedOptions
        (groups: SelectOptionGroup list)
        (options: SelectOption list)
        (option: SelectOption -> Plan<'E>)
        : Plan<'E> list =
        match groups with
        | [] -> [ for o in options -> option o ]
        | _ ->
            let named = groups |> List.collect (fun g -> g.Values) |> Set.ofList

            [ for index, g in List.indexed groups ->
                  Plan.Element
                      { Tag = "optgroup"
                        Key = Some(sprintf "optgroup:%d" index)
                        Props = [ Prop.Attr("label", g.Label) ]
                        Content =
                          Content.Children
                              [ for o in options do
                                    if List.contains o.Value g.Values then
                                        option o ] } ]
            @ [ for o in options do
                    if not (Set.contains o.Value named) then
                        option o ]

    /// Phase 2538 (D104) — a standalone boolean `Toggle` outside `Form` /
    /// `Filters`. `Switch` (default) emits `role="switch"` and a resolved
    /// `aria-checked`; `Checkbox` emits a native `<input type="checkbox">` with
    /// no `role="switch"` so assistive technology announces it as a checkbox.
    /// The change behaviour is `Attach.ToggleChange`.
    let toggle (sources: BindingResolver.BindingSources) (spec: ToggleSpec<'Msg>) : Plan<'E> =
        let current =
            BindingResolver.tryResolve sources spec.Value |> Option.defaultValue false

        let isSwitch = spec.Appearance = ToggleAppearance.Switch

        let appearanceClass =
            if isSwitch then
                Css.Class.ToggleSwitch
            else
                Css.Class.ToggleCheckbox

        let inputProps =
            [ Prop.Attr("class", Css.Class.ToggleInput)
              Prop.Attr("type", "checkbox")
              if isSwitch then
                  Prop.Attr("role", "switch")
                  Prop.Attr("aria-checked", (if current then "true" else "false"))
              Prop.Checked(current, "checked")
              if resolvesTrue sources spec.Disabled then
                  Prop.Flag "disabled"
              Prop.Behaviour(Attach.ToggleChange, "") ]

        Plan.classChildren
            "label"
            (Css.Class.Toggle + " " + appearanceClass)
            [ Plan.element "input" inputProps Content.Empty
              Plan.classText "span" Css.Class.ToggleLabel (BindingResolver.resolveTextSource sources spec.Label) ]

    /// A `Select`. Single: the placeholder (when declared) and the options,
    /// the chosen one `Selected`; multi (Phase 291): `multiple`, the options
    /// alone, every chosen one `Selected`. The change is `Attach.SelectChange`.
    /// Options are grouped per `groups` (Phase 2571); the placeholder stays first.
    let select (sources: BindingResolver.BindingSources) (spec: SelectSpec<'Msg>) : Plan<'E> =
        let options = BindingResolver.resolveOptions sources spec.Source

        let controlProps, items =
            if spec.Multiple then
                let values =
                    spec.Values
                    |> Option.bind (BindingResolver.tryResolve sources)
                    |> Option.defaultValue []

                [ Prop.Flag "multiple"; Prop.Values values ],
                groupedOptions spec.Groups options (fun o ->
                    optionPlan
                        o.Value
                        (BindingResolver.resolveTextSource sources o.Label)
                        (List.contains o.Value values))
            else
                // Phase 1962 — a single-select carries one `Value`.
                let selected = spec.Value |> Option.bind (chosen sources)

                [ Prop.Value(selected |> Option.defaultValue "") ],
                (match spec.Placeholder with
                 | Some placeholder ->
                     [ Plan.element
                           "option"
                           [ Prop.Attr("value", "") ]
                           (Content.Text(BindingResolver.resolveTextSource sources placeholder)) ]
                 | None -> [])
                @ groupedOptions spec.Groups options (fun o ->
                    optionPlan o.Value (BindingResolver.resolveTextSource sources o.Label) (selected = Some o.Value))

        Plan.classChildren
            "label"
            Css.Class.Select
            [ Plan.classText "span" Css.Class.SelectLabel (BindingResolver.resolveTextSource sources spec.Label)
              Plan.element
                  "select"
                  ([ Prop.Attr("class", Css.Class.SelectControl) ]
                   @ controlProps
                   @ [ if resolvesTrue sources spec.Disabled then
                           Prop.Flag "disabled"
                       Prop.Behaviour(Attach.SelectChange, "") ])
                  (Content.Children items) ]

    /// The segmented control / radio group both callers share — a form field
    /// (id namespace = the field id, container marker `data-fuaran-field`) and
    /// a filter chip (the filter name, `data-filter-name`, with
    /// `data-filter-value` per option). Horizontal: a `radiogroup` of `radio`
    /// buttons, roving tab stop, `Attach.SegmentSelect` per option (key = its
    /// value) and `Attach.SegmentKeyDown` on the group. Vertical: a fieldset
    /// of native radios (`Attach.SegmentRadio`, key = the value).
    let private segmentedChoiceWithDisabled
        (sources: BindingResolver.BindingSources)
        (idNamespace: string)
        (containerAttr: string)
        (optionAttr: string option)
        (options: Binding<SelectOption list>)
        (value: Binding<string>)
        (orientation: Orientation)
        (isDisabled: bool)
        : Plan<'E> =
        let opts = BindingResolver.resolveOptions sources options
        let current = chosen sources value
        let optionId (index: int) : string = Ids.optionId idNamespace index

        match orientation with
        | Orientation.Horizontal ->
            let activeIndex =
                match current with
                | Some v -> opts |> List.tryFindIndex (fun o -> o.Value = v) |> Option.defaultValue -1
                | None -> -1

            let optionButton (index: int) (option: SelectOption) : Plan<'E> =
                let isActive = index = activeIndex

                Plan.Element
                    { Tag = "button"
                      Key = Some(reconciliationKey (Some option.Value) index)
                      Props =
                        [ Prop.Attr("class", Css.Class.SegmentedOption)
                          Prop.Attr("type", "button")
                          Prop.Attr("id", optionId index)
                          Prop.Attr("aria-checked", (if isActive then "true" else "false"))
                          Prop.Attr("role", "radio")
                          Prop.Attr(
                              "tabIndex",
                              (if isActive || (activeIndex < 0 && index = 0) then
                                   "0"
                               else
                                   "-1")
                          )
                          match optionAttr with
                          | Some attr -> Prop.Attr(attr, option.Value)
                          | None -> ()
                          if isDisabled then
                              Prop.Flag "disabled"
                          Prop.Behaviour(Attach.SegmentSelect, option.Value) ]
                      Content = Content.Text(BindingResolver.resolveTextSource sources option.Label) }

            Plan.element
                "div"
                [ Prop.Attr("class", Css.Class.SegmentedHorizontal)
                  Prop.Attr("id", idNamespace)
                  Prop.Attr("role", "radiogroup")
                  Prop.Attr("aria-orientation", "horizontal")
                  Prop.Attr(containerAttr, idNamespace)
                  if isDisabled then
                      Prop.Attr("aria-disabled", "true")
                  Prop.Behaviour(Attach.SegmentKeyDown, "") ]
                (Content.Children(opts |> List.mapi optionButton))
        | Orientation.Vertical ->
            let optionRow (index: int) (option: SelectOption) : Plan<'E> =
                let inputId = optionId index

                Plan.Element
                    { Tag = "div"
                      Key = Some(reconciliationKey (Some option.Value) index)
                      Props = [ Prop.Attr("class", Css.Class.SegmentedRow) ]
                      Content =
                        Content.Children
                            [ Plan.element
                                  "input"
                                  [ Prop.Attr("type", "radio")
                                    Prop.Attr("id", inputId)
                                    Prop.Attr("name", idNamespace)
                                    Prop.Attr("value", option.Value)
                                    Prop.Checked((current = Some option.Value), "")
                                    if isDisabled then
                                        Prop.Flag "disabled"
                                    Prop.Behaviour(Attach.SegmentRadio, option.Value) ]
                                  Content.Empty
                              Plan.element
                                  "label"
                                  [ Prop.Attr("for", inputId) ]
                                  (Content.Text(BindingResolver.resolveTextSource sources option.Label)) ] }

            Plan.element
                "fieldset"
                [ Prop.Attr("class", Css.Class.SegmentedVertical)
                  Prop.Attr("aria-orientation", "vertical")
                  Prop.Attr(containerAttr, idNamespace)
                  if isDisabled then
                      Prop.Attr("aria-disabled", "true") ]
                (Content.Children(
                    Plan.classText "legend" Css.Class.SegmentedLegend idNamespace
                    :: (opts |> List.mapi optionRow)
                ))

    let segmentedChoice
        (sources: BindingResolver.BindingSources)
        (idNamespace: string)
        (containerAttr: string)
        (optionAttr: string option)
        (options: Binding<SelectOption list>)
        (value: Binding<string>)
        (orientation: Orientation)
        : Plan<'E> =
        segmentedChoiceWithDisabled sources idNamespace containerAttr optionAttr options value orientation false

    /// Phase 1130 — the rating floor. A rating nothing can write is the
    /// `role="img"` star row; a writable one floors on native radios (keyboard
    /// adjustable, submitted with the form) beside the star row, with the exact
    /// figure as `data-fuaran-rating-value` (a recorded limit, not coverage).
    /// Served only: the client renders `RatingControl` in its place, and the
    /// CSS tier scan (`CssCoverageTests`) cuts this function from the client's
    /// view of the file at its declaration and the next doc comment below.
    let private curveTable
        (name: string)
        (label: string)
        (xs: RangePair)
        (ys: RangePair)
        (knots: (float * float) list)
        (isDisabled: bool)
        : Plan<'E> =
        let n = List.length knots

        let cell (k: int) (axis: string) (v: float) (scale: RangePair) =
            Plan.element
                "td"
                []
                (Content.Children
                    [ Plan.element
                          "input"
                          [ Prop.Attr("class", "fuaran-form-input fuaran-curve-figure")
                            Prop.Attr("type", "number")
                            Prop.Attr("name", name + "[" + string k + "][" + axis + "]")
                            Prop.Attr("min", CurveModel.figure scale.Min)
                            Prop.Attr("max", CurveModel.figure scale.Max)
                            Prop.Attr("step", "any")
                            Prop.Attr("aria-label", CurveModel.knotLabel label k n + ", " + axis)
                            Prop.Attr("data-fuaran-curve-knot", string k)
                            Prop.Attr("data-fuaran-curve-axis", axis)
                            Prop.Value(CurveModel.figure v)
                            if isDisabled then
                                Prop.Flag "disabled" ]
                          Content.Empty ])

        Plan.classChildren
            "table"
            "fuaran-curve-table"
            [ Plan.element
                  "thead"
                  []
                  (Content.Children
                      [ Plan.element
                            "tr"
                            []
                            (Content.Children
                                [ Plan.element "th" [ Prop.Attr("scope", "col") ] (Content.Text "x")
                                  Plan.element "th" [ Prop.Attr("scope", "col") ] (Content.Text "y") ]) ])
              Plan.element
                  "tbody"
                  []
                  (Content.Children(
                      knots
                      |> List.mapi (fun k (x, y) ->
                          Plan.Element
                              { Tag = "tr"
                                Key = Some(string k)
                                Props = []
                                Content = Content.Children [ cell k "x" x xs; cell k "y" y ys ] })
                  )) ]

    /// Phase 2755 — the curve's FLOOR: the drawing (`CurveModel.staticSvg`, the
    /// method's own curve through the knots, decoration only) above the table
    /// of number inputs that is both the assistive-technology reading of the
    /// value and the form-submittable one — one `[x, y]` row per knot, each
    /// input bounded by its scale. The client mounts `CurveControl` in its
    /// place, which keeps the same table beside interactive knot handles.
    let private curveFloor
        (lead: Prop list)
        (name: string)
        (label: string)
        (method: CurveMethod)
        (xs: RangePair)
        (ys: RangePair)
        (knots: (float * float) list)
        (isDisabled: bool)
        : Plan<'E> =
        let knots = CurveModel.shown xs ys knots

        Plan.element
            "span"
            ([ Prop.Attr("class", "fuaran-curve") ]
             @ lead
             @ (if isDisabled then
                    [ Prop.Attr("aria-disabled", "true") ]
                else
                    []))
            (Content.Children
                [ Plan.element
                      "span"
                      [ Prop.Attr("class", "fuaran-curve-drawing") ]
                      (Content.InnerHtml(CurveModel.staticSvg method xs ys knots))
                  curveTable name label xs ys knots isDisabled ])

    let private ratingFloor
        (className: string)
        (lead: Prop list)
        (name: string)
        (allowHalf: bool)
        (max: int)
        (shown: float)
        (writable: bool)
        (isDisabled: bool)
        : Plan<'E> =
        let starRow =
            RatingModel.fills max shown
            |> List.mapi (fun index fill ->
                Plan.Element
                    { Tag = "span"
                      Key = Some(string index)
                      Props =
                        [ Prop.Attr("class", "fuaran-rating-star " + RatingModel.fillClass fill)
                          Prop.Attr("aria-hidden", "true") ]
                      Content = Content.Empty })

        if not writable then
            Plan.element
                "span"
                ([ Prop.Attr("class", className + " fuaran-rating-static")
                   Prop.Attr("role", "img")
                   Prop.Attr("aria-label", RatingModel.valueText max shown) ]
                 @ lead
                 @ (if isDisabled then
                        [ Prop.Attr("aria-disabled", "true") ]
                    else
                        []))
                (Content.Children starRow)
        else
            let positions = int (System.Math.Round(float max / RatingModel.step allowHalf))

            let choices =
                [ for i in 1..positions do
                      let target = RatingModel.snap allowHalf max (float i * RatingModel.step allowHalf)

                      Plan.classChildren
                          "label"
                          "fuaran-rating-choice"
                          [ Plan.element
                                "input"
                                [ Prop.Attr("type", "radio")
                                  Prop.Attr("name", name)
                                  Prop.Attr("value", string target)
                                  Prop.Checked(abs (target - shown) < 1e-9, "true")
                                  if isDisabled then
                                      Prop.Flag "disabled" ]
                                Content.Empty
                            Plan.classText "span" "fuaran-rating-choice-label" (RatingModel.valueText max target) ] ]

            Plan.element
                "span"
                ([ Prop.Attr("class", className + " fuaran-rating-choices") ]
                 @ lead
                 @ [ Prop.Attr("data-fuaran-rating-value", RatingModel.valueText max shown) ]
                 @ (if isDisabled then
                        [ Prop.Attr("aria-disabled", "true") ]
                    else
                        []))
                (Content.Children(starRow @ choices))

    /// The control of one `Form` field (Phase 2290 rulings R4/R5/R15/R16).
    /// A declared rule's constraint attributes ride every plain control
    /// (Phase 864; the R5 refinement keeps the served projection).
    /// Every control carries the field id (the label's `for`, the client
    /// gate's lookup) AND `data-fuaran-field` (the server-driven shim's
    /// per-field buffer marker, Phase 152); `required` is present only when
    /// the field is required. Each change is `Attach.FieldChange` (key "" —
    /// or "min" / "max" for the two ends of a range). The combobox, token,
    /// rating and `Binding.Local` controls are their no-script floors here;
    /// the client renders its own component for those.
    let fieldControl (sources: BindingResolver.BindingSources) (field: FormField<'Msg>) : Plan<'E> =
        // Phase 2517 — a field that declares an affordance carries its operable
        // surface (WIRE_FORMAT §31.8); `data-fuaran-field` is already the id.
        let ident =
            [ Prop.Attr("id", field.Id); Prop.Attr("data-fuaran-field", field.Id) ]
            @ (Fuaran.UI.Operability.Operability.fieldAnnotations field
               |> List.map (fun (k, v) -> Prop.Attr(k, v)))

        let required = if field.Required then [ Prop.Flag "required" ] else []
        let isDisabled = resolvesTrue sources field.Disabled
        let disabledAttr = if isDisabled then [ Prop.Flag "disabled" ] else []

        let ariaDisabledAttr =
            if isDisabled then
                [ Prop.Attr("aria-disabled", "true") ]
            else
                []

        let change key = Prop.Behaviour(Attach.FieldChange, key)

        let input (className: string) (inputType: string) (rest: Prop list) : Plan<'E> =
            Plan.element
                "input"
                ([ Prop.Attr("class", className) ]
                 @ ident
                 @ [ Prop.Attr("type", inputType) ]
                 @ rest)
                Content.Empty

        let state (fallback: Binding<'T>) (binding: Binding<'T> option) : Binding<'T> =
            binding |> Option.defaultValue fallback

        let auto (value: 'T) : Binding<'T> = Binding.State(field.Id, Some value)

        match field.Kind with
        | FormFieldKind.Text(FieldView.Text v, _) ->
            // Phase 864 — a declared `format` retypes the control so the
            // browser enforces it; absent, it stays `text`.
            let t = FieldRules.textInputType field.Rule
            let v = v |> state (auto Fuaran.UI.Defaults.ControlValueDefaults.text)

            let passwordAttrs =
                if t = "password" then
                    [ Prop.Attr("autocomplete", "off"); Prop.Attr("spellcheck", "false") ]
                else
                    []

            input
                (Css.formControl t)
                t
                (required
                 @ [ Prop.Value(fieldText sources v |> Option.defaultValue "") ]
                 @ passwordAttrs
                 @ ruleAttrs true field.Rule
                 @ disabledAttr
                 @ [ change "" ])
        | FormFieldKind.Number(FieldView.Number v, _) ->
            let v = v |> state (auto Fuaran.UI.Defaults.ControlValueDefaults.number)

            input
                "fuaran-form-input"
                "number"
                (required
                 @ [ Prop.Value(fieldNumber sources v |> Option.defaultValue 0.0 |> string) ]
                 @ ruleAttrs true field.Rule
                 @ disabledAttr
                 @ [ change "" ])
        | FormFieldKind.RangedNumber(FieldView.Number v, _, mn, mx, st) ->
            let v = v |> state (auto Fuaran.UI.Defaults.ControlValueDefaults.number)

            input
                "fuaran-form-input"
                "number"
                (required
                 @ [ Prop.Value(fieldNumber sources v |> Option.defaultValue 0.0 |> string) ]
                 @ bounds (mn |> Option.map string) (mx |> Option.map string) st
                 @ ruleAttrs true field.Rule
                 @ disabledAttr
                 @ [ change "" ])
        | FormFieldKind.Slider(mx, mn, _, st, un, FieldView.Number v) ->
            let v = v |> state (auto Fuaran.UI.Defaults.ControlValueDefaults.number)

            let rawVal =
                fieldNumber sources v
                |> Option.defaultValue Fuaran.UI.Defaults.ControlValueDefaults.number

            input
                Css.Class.FieldSlider
                "range"
                (required
                 @ sliderProps mn mx st un rawVal
                 @ ruleAttrs true field.Rule
                 @ disabledAttr
                 @ [ change "" ])
        | FormFieldKind.Checkbox(FieldView.Bool v, _) ->
            let v = v |> state (auto Fuaran.UI.Defaults.ControlValueDefaults.checkbox)
            let current = fieldBool sources v |> Option.defaultValue false

            input
                "fuaran-form-checkbox"
                "checkbox"
                ([ Prop.Checked(current, "checked") ]
                 @ ruleAttrs true field.Rule
                 @ disabledAttr
                 @ [ change "" ])
        // Phase 766 / 1605 — the switch: a native checkbox with `role="switch"`
        // and a RESOLVED `aria-checked`, so first paint announces it rightly.
        | FormFieldKind.Toggle(FieldView.Bool v, _) ->
            let v = v |> state (auto Fuaran.UI.Defaults.ControlValueDefaults.checkbox)
            let current = fieldBool sources v |> Option.defaultValue false

            input
                (Css.formControl "toggle")
                "checkbox"
                ([ Prop.Attr("role", "switch")
                   Prop.Attr("aria-checked", (if current then "true" else "false"))
                   Prop.Checked(current, "checked") ]
                 @ disabledAttr
                 @ [ change "" ])
        // Phase 1648 — a `<select>` with the leading `—` option that makes "no
        // selection" selectable rather than merely initial.
        | FormFieldKind.Choice(options, FieldView.Text v, _) ->
            let v =
                v
                |> state (Binding.State(field.Id, Fuaran.UI.Defaults.ControlValueDefaults.choice))

            let current = chosen sources v

            Plan.element
                "select"
                ([ Prop.Attr("class", Css.formControl "select") ]
                 @ ident
                 @ required
                 @ [ Prop.Value(current |> Option.defaultValue "") ]
                 @ disabledAttr
                 @ [ change "" ])
                (Content.Children(
                    Plan.element
                        "option"
                        [ Prop.Attr("value", "")
                          if current.IsNone then
                              Prop.Selected ]
                        (Content.Text "—")
                    :: [ for o in BindingResolver.resolveOptions sources options ->
                             optionPlan
                                 o.Value
                                 (BindingResolver.resolveTextSource sources o.Label)
                                 (current = Some o.Value) ]
                ))
        // The dual-thumb numeric range: two number inputs over one `RangePair`;
        // the FROM end carries the field's identity.
        | FormFieldKind.Range(FieldView.Range v, _, _, _, _) ->
            let v = v |> state (auto Fuaran.UI.Defaults.ControlValueDefaults.range)

            let current = BindingResolver.rangeHeld sources v

            Plan.classChildren
                "span"
                Css.Class.FieldRange
                [ input
                      "fuaran-field-range-min"
                      "number"
                      ([ Prop.Value(endText current.Min) ]
                       @ ruleAttrs true field.Rule
                       @ disabledAttr
                       @ [ change "min" ])
                  Plan.classText "span" Css.Class.FieldRangeSep "–"
                  Plan.element
                      "input"
                      ([ Prop.Attr("class", "fuaran-field-range-max")
                         Prop.Attr("type", "number")
                         Prop.Value(endText current.Max) ]
                       @ disabledAttr
                       @ [ change "max" ])
                      Content.Empty ]
        | FormFieldKind.TextArea(FieldView.Text v, _, rows) ->
            let v = v |> state (auto Fuaran.UI.Defaults.ControlValueDefaults.text)

            Plan.element
                "textarea"
                ([ Prop.Attr("class", "fuaran-form-textarea") ]
                 @ ident
                 @ required
                 @ [ Prop.Attr("rows", string rows)
                     Prop.Value(fieldText sources v |> Option.defaultValue "") ]
                 @ ruleAttrs false field.Rule
                 @ disabledAttr
                 @ [ change "" ])
                Content.Empty
        // Phase 1113 — the combobox FLOOR: a native `<input list>` over a
        // `<datalist>` IS a combobox to the user agent. No hand-written ARIA
        // (a static `aria-expanded` would replace the native semantics with a
        // claim the markup cannot keep). RECORDED KNOWN LIMIT: `allowFreeText =
        // false` is not enforceable by a datalist; it rides as
        // `data-fuaran-combobox-constrained`, enforced by the server re-check.
        | FormFieldKind.Combobox(allowFreeText, _, options, FieldView.Text v) ->
            let v =
                v
                |> state (Binding.State(field.Id, Fuaran.UI.Defaults.ControlValueDefaults.combobox))

            let listId = field.Id + "-options"

            Plan.element
                "span"
                ([ Prop.Attr("class", "fuaran-combobox") ] @ ariaDisabledAttr)
                (Content.Children
                    [ input
                          Css.Class.FormFieldControlComboboxInput
                          "text"
                          ([ Prop.Attr("list", listId)
                             Prop.Attr("autocomplete", "off")
                             Prop.Attr("data-fuaran-combobox-constrained", (if allowFreeText then "false" else "true")) ]
                           @ required
                           // Phase 1648 — the null collapse: a default-less State
                           // resolves `null`.
                           @ [ Prop.Value(
                                   fieldText sources v
                                   |> Option.filter (fun s -> not (System.String.IsNullOrEmpty s))
                                   |> Option.defaultValue ""
                               ) ]
                           @ disabledAttr)
                      datalist sources listId (BindingResolver.resolveOptions sources options) ])
        | FormFieldKind.Rating(allowHalf, max, FieldView.OnNumber onChange, FieldView.Number v) ->
            let v = v |> state (auto Fuaran.UI.Defaults.ControlValueDefaults.rating)

            let shown =
                fieldNumber sources v
                |> Option.defaultValue Fuaran.UI.Defaults.ControlValueDefaults.rating
                |> RatingModel.clamp max

            ratingFloor
                "fuaran-form-field-control fuaran-rating"
                ident
                field.Id
                allowHalf
                max
                shown
                (onChange.IsSome || Fuaran.UI.BindingWalk.isWriteBackTarget v)
                isDisabled
        // Phase 1130 — the platform's colour picker; a value it could not hold
        // falls back to the unset black rather than a colour the tree did not
        // choose.
        | FormFieldKind.Color(_, FieldView.Text v) ->
            let v = v |> state (auto Fuaran.UI.Defaults.ControlValueDefaults.color)

            input
                "fuaran-form-input fuaran-color-input"
                "color"
                (required
                 @ [ Prop.Value(
                         fieldText sources v
                         |> Option.filter Fuaran.UI.HostPrelude.HexColor.isValid
                         |> Option.defaultValue Fuaran.UI.Defaults.ControlValueDefaults.color
                     ) ]
                 @ ruleAttrs true field.Rule
                 @ disabledAttr
                 @ [ change "" ])
        // Phase 1121 — the token FLOOR: one text input carrying the tokens
        // comma-separated (a reader can edit it, and it submits), with a
        // `<datalist>` when a suggestion source is declared. RECORDED KNOWN
        // LIMITS: a token containing a comma re-parses as two; `allowFreeText =
        // false` rides as `data-fuaran-tokens-constrained`, never enforced here.
        | FormFieldKind.Tokens(allowFreeText, _, suggestions, FieldView.Tokens v) ->
            let v = v |> state (auto Fuaran.UI.Defaults.ControlValueDefaults.tokens)
            let listId = field.Id + "-suggestions"
            let opts = suggestions |> Option.map (BindingResolver.resolveOptions sources)

            Plan.element
                "span"
                ([ Prop.Attr("class", "fuaran-tokens") ] @ ariaDisabledAttr)
                (Content.Children
                    [ input
                          Css.Class.FormFieldControlTokensInput
                          "text"
                          ([ if Option.isSome opts then
                                 Prop.Attr("list", listId)
                             Prop.Attr("autocomplete", "off")
                             Prop.Attr("data-fuaran-tokens-constrained", (if allowFreeText then "false" else "true")) ]
                           @ required
                           @ [ Prop.Value(
                                   fieldTokens sources v
                                   |> Option.defaultValue Fuaran.UI.Defaults.ControlValueDefaults.tokens
                                   |> TokensModel.toCommaSeparated
                               ) ]
                           @ disabledAttr)
                      opts |> Plan.ofOption (datalist sources listId) ])
        // Phase 2755 — the curve floor: the drawing and the table of knots.
        | FormFieldKind.Curve(method, _, value, xs, ys) ->
            let v =
                value
                |> Option.defaultValue (
                    Binding.State(
                        field.Id,
                        Some(FieldValue.encodeKnots (Fuaran.UI.Defaults.ControlValueDefaults.curve xs ys))
                    )
                )

            curveFloor
                ident
                field.Id
                (BindingResolver.resolveTextSource sources field.Label)
                method
                xs
                ys
                (BindingResolver.tryResolveKnots sources v
                 |> Option.defaultValue (Fuaran.UI.Defaults.ControlValueDefaults.curve xs ys))
                isDisabled
        | FormFieldKind.SegmentedChoice(options, FieldView.Text v, _, orientation) ->
            let v =
                v
                |> state (Binding.State(field.Id, Fuaran.UI.Defaults.ControlValueDefaults.choice))

            segmentedChoiceWithDisabled sources field.Id "data-fuaran-field" None options v orientation isDisabled
        // Phase 288 — the native date / time / datetime control.
        | FormFieldKind.DateTime(FieldView.Text v, _, variant, mn, mx, st) ->
            let v = v |> state (auto Fuaran.UI.Defaults.ControlValueDefaults.dateTime)
            let t = dateInputType variant

            input
                (Css.formControl t)
                t
                (required
                 @ [ Prop.Value(fieldText sources v |> Option.defaultValue "") ]
                 @ bounds mn mx st
                 @ ruleAttrs true field.Rule
                 @ disabledAttr
                 @ [ change "" ])
        // Phase 725 — the date range: two native controls over one pair,
        // sharing the bounds; the FROM end carries the field's identity.
        | FormFieldKind.DateTimeRange(FieldView.DateRange v, _, variant, mn, mx, st) ->
            let v = v |> state (auto Fuaran.UI.Defaults.ControlValueDefaults.dateTimeRange)
            let t = dateInputType variant

            let current = BindingResolver.dateRangeHeld sources v

            Plan.classChildren
                "span"
                Css.Class.FieldRange
                [ input
                      "fuaran-form-input fuaran-form-date fuaran-field-range-min"
                      t
                      (required
                       @ [ Prop.Value current.From ]
                       @ bounds mn mx st
                       @ disabledAttr
                       @ [ change "min" ])
                  Plan.classText "span" Css.Class.FieldRangeSep "–"
                  Plan.element
                      "input"
                      ([ Prop.Attr("class", "fuaran-form-input fuaran-form-date fuaran-field-range-max")
                         Prop.Attr("type", t) ]
                       @ required
                       @ [ Prop.Value current.To ]
                       @ bounds mn mx st
                       @ disabledAttr
                       @ [ change "max" ])
                      Content.Empty ]

    /// One `Form` field: the label (`for` the control; " *" when required),
    /// the control, the help text. Keyed by the field id, so a re-ordered form
    /// moves each field's uncommitted buffer with it.
    let formField (sources: BindingResolver.BindingSources) (field: FormField<'Msg>) (control: Plan<'E>) : Plan<'E> =
        let label = BindingResolver.resolveTextSource sources field.Label
        let isDisabled = resolvesTrue sources field.Disabled

        let fieldClass =
            if isDisabled then
                Css.Class.FormField + " " + Css.Class.FieldDisabled
            else
                Css.Class.FormField

        Plan.Element
            { Tag = "div"
              Key = Some field.Id
              Props = [ Prop.Attr("class", fieldClass) ]
              Content =
                Content.Children
                    [ Plan.element
                          "label"
                          [ Prop.Attr("class", "fuaran-form-label"); Prop.Attr("for", field.Id) ]
                          (Content.Text(if field.Required then label + " *" else label))
                      control
                      field.Help
                      |> Plan.ofOption (fun help ->
                          Plan.classText "div" Css.Class.FormHelp (BindingResolver.resolveTextSource sources help)) ] }

    /// The control of one `Filters` chip. Every control carries
    /// `data-filter-name` (the server-driven shim's name-addressed round
    /// trip; inert on the client), its change is `Attach.FieldChange`, and the
    /// combobox, token and rating chips are their floors here as in
    /// `fieldControl`. A chip's declarative write always has somewhere to go
    /// (`$filters.<name>`), so a filter rating floors as the writable shape.
    let filterControl (sources: BindingResolver.BindingSources) (spec: FilterSpec<'Msg>) : Plan<'E> =
        let marker = Prop.Attr("data-filter-name", spec.Name)
        let isDisabled = resolvesTrue sources spec.Disabled
        let disabledAttr = if isDisabled then [ Prop.Flag "disabled" ] else []

        let ariaDisabledAttr =
            if isDisabled then
                [ Prop.Attr("aria-disabled", "true") ]
            else
                []

        let change key = Prop.Behaviour(Attach.FieldChange, key)
        let labelText = BindingResolver.resolveTextSource sources spec.Label

        let auto (binding: Binding<'T> option) : Binding<'T> =
            binding |> Option.defaultValue (Binding.Filter(spec.Name, None))

        let input (props: Prop list) : Plan<'E> =
            Plan.element "input" props Content.Empty

        match spec.Kind with
        | FormFieldKind.Text(FieldView.Text v, _) ->
            input (
                [ Prop.Attr("class", Css.Class.FilterInput)
                  Prop.Attr("type", "text")
                  Prop.Attr("placeholder", labelText)
                  Prop.Value(fieldText sources (auto v) |> Option.defaultValue "")
                  marker ]
                @ disabledAttr
                @ [ change "" ]
            )
        | FormFieldKind.TextArea(FieldView.Text v, _, rows) ->
            Plan.element
                "textarea"
                ([ Prop.Attr("class", Css.Class.FilterInput)
                   Prop.Attr("rows", string rows)
                   Prop.Value(fieldText sources (auto v) |> Option.defaultValue "")
                   marker ]
                 @ disabledAttr
                 @ [ change "" ])
                Content.Empty
        | FormFieldKind.Number(FieldView.Number v, _)
        | FormFieldKind.RangedNumber(FieldView.Number v, _, _, _, _) ->
            input (
                [ Prop.Attr("class", Css.Class.FilterInput)
                  Prop.Attr("type", "number")
                  Prop.Value(fieldNumber sources (auto v) |> Option.defaultValue 0.0 |> string)
                  marker ]
                @ disabledAttr
                @ [ change "" ]
            )
        | FormFieldKind.Slider(mx, mn, _, st, un, FieldView.Number v) ->
            let rawVal =
                fieldNumber sources (auto v)
                |> Option.defaultValue Fuaran.UI.Defaults.ControlValueDefaults.number

            input (
                [ Prop.Attr("class", Css.Class.FilterInputFieldSlider)
                  Prop.Attr("type", "range") ]
                @ sliderProps mn mx st un rawVal
                @ [ marker ]
                @ disabledAttr
                @ [ change "" ]
            )
        | FormFieldKind.Checkbox(FieldView.Bool v, _) ->
            input (
                [ Prop.Attr("class", Css.Class.FilterCheckbox)
                  Prop.Attr("type", "checkbox")
                  marker
                  Prop.Checked(fieldBool sources (auto v) |> Option.defaultValue false, "checked") ]
                @ disabledAttr
                @ [ change "" ]
            )
        // Phase 766 — the switch semantics must be in the served HTML too.
        | FormFieldKind.Toggle(FieldView.Bool v, _) ->
            let current = fieldBool sources (auto v) |> Option.defaultValue false

            input (
                [ Prop.Attr("class", Css.Class.FilterToggle)
                  Prop.Attr("type", "checkbox")
                  Prop.Attr("role", "switch")
                  Prop.Attr("aria-checked", (if current then "true" else "false"))
                  marker
                  Prop.Checked(current, "checked") ]
                @ disabledAttr
                @ [ change "" ]
            )
        | FormFieldKind.DateTime(FieldView.Text v, _, _, _, _, _) ->
            input (
                [ Prop.Attr("class", Css.Class.FilterInput)
                  Prop.Attr("type", "date")
                  Prop.Value(fieldText sources (auto v) |> Option.defaultValue "")
                  marker ]
                @ disabledAttr
                @ [ change "" ]
            )
        | FormFieldKind.Choice(options, FieldView.Text v, _) ->
            let current = chosen sources (auto v)

            Plan.element
                "select"
                ([ Prop.Attr("class", Css.Class.FilterSelect)
                   Prop.Value(current |> Option.defaultValue "")
                   marker ]
                 @ disabledAttr
                 @ [ change "" ])
                (Content.Children(
                    Plan.element "option" [ Prop.Attr("value", "") ] (Content.Text "—")
                    :: [ for o in BindingResolver.resolveOptions sources options ->
                             optionPlan
                                 o.Value
                                 (BindingResolver.resolveTextSource sources o.Label)
                                 (current = Some o.Value) ]
                ))
        | FormFieldKind.Range(FieldView.Range v, _, _, _, _) ->
            let current = BindingResolver.rangeHeld sources (auto v)

            Plan.element
                "span"
                [ Prop.Attr("class", Css.Class.FilterRange); marker ]
                (Content.Children
                    [ input (
                          [ Prop.Attr("class", Css.Class.FilterRangeMin)
                            Prop.Attr("type", "number")
                            Prop.Value(endText current.Min) ]
                          @ disabledAttr
                          @ [ change "min" ]
                      )
                      Plan.classText "span" Css.Class.FilterRangeSep "–"
                      input (
                          [ Prop.Attr("class", Css.Class.FilterRangeMax)
                            Prop.Attr("type", "number")
                            Prop.Value(endText current.Max) ]
                          @ disabledAttr
                          @ [ change "max" ]
                      ) ])
        | FormFieldKind.DateTimeRange(FieldView.DateRange v, _, variant, mn, mx, st) ->
            let t = dateInputType variant

            let current = BindingResolver.dateRangeHeld sources (auto v)

            Plan.element
                "span"
                [ Prop.Attr("class", Css.Class.FilterRange); marker ]
                (Content.Children
                    [ input (
                          [ Prop.Attr("class", Css.Class.FilterInputFilterRangeMin)
                            Prop.Attr("type", t)
                            Prop.Value current.From ]
                          @ bounds mn mx st
                          @ disabledAttr
                          @ [ change "min" ]
                      )
                      Plan.classText "span" Css.Class.FilterRangeSep "–"
                      input (
                          [ Prop.Attr("class", Css.Class.FilterInputFilterRangeMax)
                            Prop.Attr("type", t)
                            Prop.Value current.To ]
                          @ bounds mn mx st
                          @ disabledAttr
                          @ [ change "max" ]
                      ) ])
        | FormFieldKind.SegmentedChoice(options, FieldView.Text v, _, orientation) ->
            segmentedChoiceWithDisabled
                sources
                spec.Name
                "data-filter-name"
                (Some "data-filter-value")
                options
                (auto v)
                orientation
                isDisabled
        // Phase 1113 — the form field's floor, chip-addressed.
        | FormFieldKind.Combobox(allowFreeText, _, options, FieldView.Text v) ->
            let listId = spec.Name + "-filter-options"

            Plan.element
                "span"
                ([ Prop.Attr("class", "fuaran-combobox") ] @ ariaDisabledAttr)
                (Content.Children
                    [ input (
                          [ Prop.Attr("class", Css.Class.FilterInputComboboxInput)
                            Prop.Attr("type", "text")
                            Prop.Attr("list", listId)
                            Prop.Attr("autocomplete", "off")
                            Prop.Attr("data-fuaran-combobox-constrained", (if allowFreeText then "false" else "true"))
                            Prop.Attr("placeholder", labelText)
                            Prop.Value(fieldText sources (auto v) |> Option.defaultValue "")
                            marker ]
                          @ disabledAttr
                      )
                      datalist sources listId (BindingResolver.resolveOptions sources options) ])
        | FormFieldKind.Rating(allowHalf, max, _, FieldView.Number v) ->
            let shown =
                fieldNumber sources (auto v)
                |> Option.defaultValue Fuaran.UI.Defaults.ControlValueDefaults.rating
                |> RatingModel.clamp max

            ratingFloor "fuaran-rating" [ marker ] spec.Name allowHalf max shown true isDisabled
        | FormFieldKind.Color(_, FieldView.Text v) ->
            input (
                [ Prop.Attr("class", Css.Class.FilterInputColorInput)
                  Prop.Attr("type", "color")
                  Prop.Value(
                      fieldText sources (auto v)
                      |> Option.filter Fuaran.UI.HostPrelude.HexColor.isValid
                      |> Option.defaultValue Fuaran.UI.Defaults.ControlValueDefaults.color
                  )
                  marker ]
                @ disabledAttr
                @ [ change "" ]
            )
        // Phase 1121 — the token chip's floor is the field floor's.
        | FormFieldKind.Tokens(allowFreeText, _, suggestions, FieldView.Tokens v) ->
            let listId = spec.Name + "-suggestions"
            let opts = suggestions |> Option.map (BindingResolver.resolveOptions sources)

            Plan.element
                "span"
                ([ Prop.Attr("class", "fuaran-tokens") ] @ ariaDisabledAttr)
                (Content.Children
                    [ input (
                          [ Prop.Attr("class", "fuaran-filter-input fuaran-tokens-input")
                            Prop.Attr("type", "text")
                            if Option.isSome opts then
                                Prop.Attr("list", listId)
                            Prop.Attr("autocomplete", "off")
                            Prop.Attr("data-fuaran-tokens-constrained", (if allowFreeText then "false" else "true"))
                            Prop.Value(
                                fieldTokens sources (auto v)
                                |> Option.defaultValue Fuaran.UI.Defaults.ControlValueDefaults.tokens
                                |> TokensModel.toCommaSeparated
                            )
                            marker ]
                          @ disabledAttr
                      )
                      opts |> Plan.ofOption (datalist sources listId) ])
        // Phase 2755 — the curve chip's floor is the field floor's.
        | FormFieldKind.Curve(method, _, value, xs, ys) ->
            let v = value |> Option.defaultValue (Binding.Filter(spec.Name, None))

            curveFloor
                [ marker ]
                spec.Name
                labelText
                method
                xs
                ys
                (BindingResolver.tryResolveKnots sources v
                 |> Option.defaultValue (Fuaran.UI.Defaults.ControlValueDefaults.curve xs ys))
                isDisabled

    /// One `Filters` chip: the kind-suffixed class (`Theme.filterKindClass`),
    /// the label, the control; keyed by the filter's name.
    let filter (sources: BindingResolver.BindingSources) (spec: FilterSpec<'Msg>) (control: Plan<'E>) : Plan<'E> =
        let isDisabled = resolvesTrue sources spec.Disabled

        let chipClass =
            let baseClass = Css.filter (Theme.filterKindClass spec.Kind)

            if isDisabled then
                baseClass + " " + Css.Class.FilterDisabled
            else
                baseClass

        Plan.Element
            { Tag = "label"
              Key = Some spec.Name
              Props = [ Prop.Attr("class", chipClass) ]
              Content =
                Content.Children
                    [ Plan.classText "span" Css.Class.FilterLabel (BindingResolver.resolveTextSource sources spec.Label)
                      control ] }

    /// A `Filters` row of chips.
    let filters (chips: Plan<'E> list) : Plan<'E> =
        Plan.classChildren "div" Css.Class.Filters chips

    /// A `FileUpload`'s label text and file input: `multiple` and `disabled`
    /// when declared (R13), the `accept` filter, and Phase 1116's `capture`
    /// (whose floor fully holds: the user agent reads it off the markup). The
    /// selection is `Attach.FileSelect`.
    let fileUploadChildren (sources: BindingResolver.BindingSources) (spec: FileUploadSpec<'Msg>) : Plan<'E> list =
        [ Plan.classText "span" Css.Class.FileUploadLabel (BindingResolver.resolveTextSource sources spec.Label)
          Plan.element
              "input"
              [ Prop.Attr("class", Css.Class.FileUploadInput)
                Prop.Attr("type", "file")
                if spec.Multiple then
                    Prop.Flag "multiple"
                if resolvesTrue sources spec.Disabled then
                    Prop.Flag "disabled"
                if not (List.isEmpty spec.Accept) then
                    Prop.Attr("accept", String.concat "," spec.Accept)
                match spec.Capture with
                | Some source -> Prop.Attr("capture", Fuaran.UI.MediaCapture.keyword source)
                | None -> ()
                Prop.Behaviour(Attach.FileSelect, "") ]
              Content.Empty ]

    /// A `FileUpload` as the plain picker. Phase 1115 / 1117 / 1548 — a
    /// declared gesture, destination or ceiling rides as a READ marker (never
    /// the destination id, never the ceiling's value): each needs script, so
    /// the static floor is the picker and the marker records only that the
    /// declaration was read.
    let fileUpload (sources: BindingResolver.BindingSources) (spec: FileUploadSpec<'Msg>) : Plan<'E> =
        Plan.element
            "label"
            [ Prop.Attr("class", Css.Class.FileUpload)
              if spec.DropTarget then
                  Prop.Attr("data-fuaran-upload-drop", "declared")
              if spec.AcceptPaste then
                  Prop.Attr("data-fuaran-upload-paste", "declared")
              if spec.Destination.IsSome then
                  Prop.Attr("data-fuaran-upload-destination", "declared")
              if spec.MaxBytes.IsSome then
                  Prop.Attr("data-fuaran-upload-max-bytes", "declared")
              if spec.MaxFiles.IsSome then
                  Prop.Attr("data-fuaran-upload-max-files", "declared") ]
            (Content.Children(fileUploadChildren sources spec))


    /// A `Form`: the fields (each renderer's own field arm, as `Plan.Host`),
    /// then the submit button; a bound `Disabled` wraps both in a fieldset so
    /// one resolved `disabled` cascades natively. The client attaches the
    /// submit handler at `Attach.FormSubmit`.
    let form (pc: PlanContext<'Msg, 'E>) (spec: FormSpec<'Msg>) (fields: Plan<'E> list) : Plan<'E> =
        let submit =
            Plan.element
                "button"
                [ Prop.Attr("class", Css.Class.FormSubmit); Prop.Attr("type", "submit") ]
                (Content.Text(BindingResolver.resolveTextSource pc.Sources spec.SubmitLabel))

        let body = fields @ [ submit ]

        let children =
            match spec.Disabled with
            | Some disabled ->
                let isDisabled =
                    BindingResolver.tryResolve pc.Sources disabled |> Option.defaultValue false

                [ Plan.element
                      "fieldset"
                      [ Prop.Attr("class", Css.Class.FormFieldset)
                        if isDisabled then
                            Prop.Flag "disabled" ]
                      (Content.Children body) ]
            | None -> body

        Plan.element
            "form"
            [ Prop.Attr("class", Css.Class.Form); Prop.Behaviour(Attach.FormSubmit, "") ]
            (Content.Children children)

/// The visualisation kinds (Phase 2290).
/// Phase 2776 — a lowered chart's data-table alternative (`Accessibility.ChartTable`,
/// yielded by the chart lowering): a native `<details>` disclosure after the
/// drawing, which the drawing names in `aria-details`, holding a real table.
/// Host chrome under `RenderPolicy.ChartTable`, planned once so both renderers
/// emit the same markup and the server's needs no script.
///
/// The table's semantics are the ones a screen reader's table commands read:
/// a `<caption>`, one `<th scope="col">` per column, and each row's first cell
/// (its x value, the key the row is about) a `<th scope="row">`.
[<RequireQualifiedAccess>]
module ChartTablePlan =

    /// The disclosure's label.
    let toggleText = "View as table"

    /// The statement under a table cut at its row limit, in the bound grid's
    /// wording.
    let limitText (shown: int) (rowCount: int) : string =
        sprintf "Rows 1–%d of %d" shown rowCount

    /// The disclosure for `table`, its id `disclosureId`.
    let plan
        (sources: BindingResolver.BindingSources)
        (disclosureId: string)
        (table: Accessibility.ChartTable)
        : Plan<'E> =
        let header =
            Plan.element
                "tr"
                []
                (Content.Children(
                    table.Columns
                    |> List.map (fun c -> Plan.element "th" [ Prop.Attr("scope", "col") ] (Content.Text c))
                ))

        let row (cells: string list) =
            Plan.element
                "tr"
                []
                (Content.Children(
                    cells
                    |> List.mapi (fun i c ->
                        if i = 0 then
                            Plan.element "th" [ Prop.Attr("scope", "row") ] (Content.Text c)
                        else
                            Plan.element "td" [] (Content.Text c))
                ))

        let shown = List.length table.Rows

        Plan.element
            "details"
            [ Prop.Attr("class", "fuaran-chart-table"); Prop.Attr("id", disclosureId) ]
            (Content.Children
                [ Plan.classText "summary" "fuaran-chart-table-toggle" toggleText
                  Plan.classChildren
                      "table"
                      "fuaran-chart-table-grid"
                      [ Plan.element
                            "caption"
                            []
                            (Content.Text(BindingResolver.resolveTextSource sources table.Caption))
                        Plan.element "thead" [] (Content.Children [ header ])
                        Plan.element "tbody" [] (Content.Children(table.Rows |> List.map row)) ]
                  if shown < table.RowCount then
                      Plan.classText "p" "fuaran-chart-table-limit" (limitText shown table.RowCount) ])

[<RequireQualifiedAccess>]
module VisPlan =

    /// One `Tree` row, resolved: what the client's keyboard and click
    /// handlers need, keyed by the item id.
    type TreeRow = { HasChildren: bool; IsOpen: bool }

    /// The `Tree` model both tiers read: the open set, the selection, the one
    /// focusable row, and each row's state by item id.
    type TreeState =
        { ExpandedKeyNamed: bool
          Expanded: Set<string>
          Selected: string option
          Rows: Map<string, TreeRow> }

    let treeState (sources: BindingResolver.BindingSources) (spec: TreeSpec<'Msg>) : TreeState =
        let expandedKeyNamed = spec.ExpandedStateKey.IsSome
        let expanded = BindingResolver.readExpandedItems sources spec.ExpandedStateKey

        let rec rows (items: TreeItem list) : (string * TreeRow) list =
            items
            |> List.collect (fun item ->
                (item.Id,
                 { HasChildren = not (List.isEmpty item.Children)
                   IsOpen = TreeModel.treeItemExpanded expandedKeyNamed expanded item })
                :: rows item.Children)

        { ExpandedKeyNamed = expandedKeyNamed
          Expanded = expanded
          Selected = BindingResolver.readSelectedItem sources spec.SelectionStateKey
          Rows = Map.ofList (rows spec.Items) }

    /// The WAI-ARIA tree: rows state their accessible name (a treeitem owns
    /// its group, so a computed name would read the whole branch),
    /// `aria-expanded` only on a row with children, `aria-selected` only when
    /// a selection key is named, one roving tab stop. The client attaches the
    /// row's keyboard model at `Attach.TreeKeyDown` and the label click at
    /// `Attach.TreeLabelClick`, both keyed by the item id.
    let tree (sources: BindingResolver.BindingSources) (spec: TreeSpec<'Msg>) (state: TreeState) : Plan<'E> =
        let focusable =
            TreeModel.focusableTreeItem state.ExpandedKeyNamed state.Expanded state.Selected spec.Items

        let rec items (level: int) (rows: TreeItem list) : Plan<'E> list =
            let setSize = List.length rows

            rows
            |> List.mapi (fun i item ->
                let row =
                    { HasChildren = not (List.isEmpty item.Children)
                      IsOpen = TreeModel.treeItemExpanded state.ExpandedKeyNamed state.Expanded item }

                let label = BindingResolver.resolveTextSource sources item.Label

                Plan.Element
                    { Tag = "li"
                      // The item's declared id: expansion and selection key on it.
                      Key = Some(reconciliationKey (Some item.Id) i)
                      Props =
                        [ Prop.Attr("class", Css.Class.TreeItem)
                          Prop.Attr("role", "treeitem")
                          Prop.Attr("aria-label", label)
                          Prop.Attr("aria-level", string level)
                          Prop.Attr("aria-setsize", string setSize)
                          Prop.Attr("aria-posinset", string (i + 1))
                          Prop.Attr("data-fuaran-tree-item", item.Id)
                          Prop.Attr("tabIndex", (if Some item.Id = focusable then "0" else "-1"))
                          Prop.Behaviour(Attach.TreeKeyDown, item.Id)
                          if row.HasChildren then
                              Prop.Attr("aria-expanded", (if row.IsOpen then "true" else "false"))
                          match spec.SelectionStateKey with
                          | Some _ ->
                              Prop.Attr("aria-selected", (if Some item.Id = state.Selected then "true" else "false"))
                          | None -> () ]
                      Content =
                        Content.Children
                            [ Plan.element
                                  "span"
                                  [ Prop.Attr("class", Css.Class.TreeLabel)
                                    Prop.Behaviour(Attach.TreeLabelClick, item.Id) ]
                                  (Content.Text label)
                              if row.IsOpen then
                                  Plan.element
                                      "ul"
                                      [ Prop.Attr("class", Css.Class.TreeGroup); Prop.Attr("role", "group") ]
                                      (Content.Children(items (level + 1) item.Children)) ] })

        Plan.element
            "ul"
            [ Prop.Attr("class", Css.Class.Tree); Prop.Attr("role", "tree") ]
            (Content.Children(items 1 spec.Items))

    /// A chart whose kind is lowered and whose rows resolved: the shared
    /// Drawing SVG (the renderer calls `Charts`, since it owns the text
    /// resolver and the provenance scope) in a container the client delegates point clicks
    /// from (`Attach.ChartPointClick`).
    let loweredChart (svg: string) : Plan<'E> =
        Plan.element "div" [ Prop.Behaviour(Attach.ChartPointClick, "") ] (Content.InnerHtml svg)

    /// Phase 2777 (D87) — the most characters the first drawing of a chart may
    /// hold for the others to be emitted beside it. A chart drawn as several
    /// layouts carries each drawing in full, so a large one would be sent
    /// twice; above this the first (the wide fallback) is emitted alone. 32,768
    /// characters is well above an ordinary chart's few thousand and far below
    /// the drawing's own output ceiling, so it is the large-chart cap.
    let ResponsiveChartCeiling = 32768

    /// Phase 2777 (D87) — the class of a layout's drawing element, by the
    /// layout's name (`Charts.ChartLayout.name`); the two the lowering has are
    /// spelled out so the class vocabulary names them.
    let chartLayoutClass (name: string) : string =
        match name with
        | "wide" -> "fuaran-chart-layout-wide"
        | "compact" -> "fuaran-chart-layout-compact"
        | other -> "fuaran-chart-layout-" + other

    /// Phase 2777 (D87) — a chart drawn as several layouts, `(name, svg)` in
    /// emission order: each drawing in its own `fuaran-chart-layout-<name>`
    /// element inside a `fuaran-chart-layouts` container, which the reference
    /// stylesheet's container query switches between, showing the first where
    /// container queries are unsupported. One drawing is `loweredChart`, byte
    /// for byte. The container takes the point clicks, as `loweredChart` does.
    let loweredChartLayouts (drawings: (string * string) list) : Plan<'E> =
        match drawings with
        | [ _, svg ] -> loweredChart svg
        | _ ->
            Plan.element
                "div"
                [ Prop.Attr("class", "fuaran-chart-layouts")
                  Prop.Behaviour(Attach.ChartPointClick, "") ]
                (Content.Children
                    [ for name, svg in drawings ->
                          Plan.element "div" [ Prop.Attr("class", chartLayoutClass name) ] (Content.InnerHtml svg) ])

    /// The export control's accessible name (Phase 1125): it states the scope
    /// and the count the control can deliver — the whole grid, or the page a
    /// host-paged grid holds.
    let exportLabel (page: bool) (rows: int) : string =
        match page, rows with
        | false, 1 -> "Export 1 row as CSV"
        | false, n -> "Export " + string n + " rows as CSV"
        | true, 1 -> "Export this page (1 row) as CSV"
        | true, n -> "Export this page (" + string n + " rows) as CSV"

    /// The grid's export button: the scope in its accessible name and title;
    /// activation is `Attach.GridExport` (inert on the server, R10).
    let exportButton (accessibleName: string) : Plan<'E> =
        Plan.element
            "button"
            [ Prop.Attr("class", "fuaran-grid-export")
              Prop.Attr("type", "button")
              Prop.Attr("aria-label", accessibleName)
              Prop.Attr("title", accessibleName)
              Prop.Behaviour(Attach.GridExport, "") ]
            (Content.Text "Export CSV")

    /// Phase 393 — a static read-only `DataGrid` is the semantic `<table>`;
    /// Phase 801's declared sort intent rides as data attributes (only when
    /// declared); Phase 1473's print-break classes ride the table. An
    /// `Exportable` grid sits beside its export button (Phase 1125, R10).
    ///
    /// Phase 2473 — the grid's declared `columns` describe the static cells
    /// POSITIONALLY: `columns[j]` is the column of every row's cell `j`. A
    /// `TonedPill` column draws its cell as the toned pill — the cell's own text
    /// (never dropped: the authored text is the content) in the tone the map gives
    /// the row's value at the pill's `field`, where a static row reads as its
    /// record (`GridModel.staticRow`). Every other cell, and a cell no column
    /// describes, is the plain text it always was. The tone lookup is
    /// `GridModel.tonedPillOf`, the bound leg's single definition.
    ///
    /// Phase 2474 — a SELECTABLE static table (its `rowKeyField` is a declared
    /// column, `GridModel.staticKeyColumn`) is the bound leg's Phase 427 default
    /// on the static leg: each row declares `Attach.GridRowSelect` (key = the row
    /// index; the client publishes the row's record under the table's id, inert
    /// on the server), and the row whose key is the selection's — `nodeId`'s
    /// entry in `Selections`, which a designed selection seeds
    /// (`StateSeeds.apply`) — carries `fuaran-grid-row-selected` and
    /// `aria-selected="true"`, so a designed selection survives into the static
    /// render. A table that is not selectable emits exactly what it did.
    ///
    /// Phase 2592 — a cited cell stamps `DisplayPlan.citationProps` on its `<td>`, and
    /// a label is the `fuaran-cited-label` span as the cell's first child, the span a
    /// cited figure in a sentence draws (WIRE_FORMAT.md §3.6.33). A table citing nothing
    /// emits exactly what it did. Coordinates address `sr.Rows` as authored.
    /// Phase 2549 (D105) — when `sr.RowAction = Some actions`, appends one
    /// trailing header cell (`<th class="fuaran-table-header"></th>`) and one
    /// trailing body cell per row holding `<button class="fuaran-grid-cell-button"
    /// type="button" [data-fuaran-commit="..."]>Label</button>` with
    /// `Attach.StaticRowAction`. When `sr.RowAction = None`, emits byte-identical
    /// markup to pre-2549.
    let staticGrid
        (sources: BindingResolver.BindingSources)
        (nodeId: string)
        (spec: DataGridSpec<'Msg>)
        (sr: StaticRows<'Msg>)
        : Plan<'E> =
        let text = BindingResolver.resolveTextSource sources
        let columns = Array.ofList spec.Columns
        let rowActions = sr.RowAction |> Option.map Array.ofList

        let rowActionButton (i: int) (ra: RowAction<'Msg>) : Plan<'E> =
            Plan.element
                "button"
                [ Prop.Attr("class", "fuaran-grid-cell-button")
                  Prop.Attr("type", "button")
                  match ra.Action with
                  | Action.CommitLocal fieldId -> Prop.Attr("data-fuaran-commit", fieldId)
                  | _ -> ()
                  Prop.Behaviour(Attach.StaticRowAction, string i) ]
                (Content.Text(text ra.Label))

        let cellContent (row: Row) (j: int) (cellText: string) : Content<'E> =
            match Array.tryItem j columns |> Option.map _.Kind with
            | Some(CellKindErased.TonedPill(field, toneMap, defaultTone)) ->
                let _, tone = GridModel.tonedPillOf row field toneMap defaultTone
                Content.Children [ Plan.classText "span" (Css.gridCellPill (Theme.toneVar tone)) cellText ]
            | _ -> Content.Text cellText

        let keyAt = GridModel.staticKeyColumn spec.Columns spec.RowKeyField

        // The selection's key, read the way the bound leg reads it: the entry is
        // the row a click (or the designed-selection seed) published.
        let selectedKey: string option =
            match keyAt, spec.RowKeyField with
            | Some _, Some field ->
                Map.tryFind (NodeId nodeId) sources.Selections
                |> Option.map (fun sel -> BindingResolver.projectRowFieldString (unbox<Row> sel) field)
                |> Option.filter (fun k -> k <> "")
            | _ -> None

        let citedAt = sr.Citations |> List.map (fun c -> (c.Row, c.Column), c) |> Map.ofList

        let keyedWith
            (extra: Prop list)
            (tag: string)
            (className: string)
            (index: int)
            (content: Content<'E>)
            : Plan<'E> =
            Plan.Element
                { Tag = tag
                  // A static table's rows are literals in document order.
                  Key = Some(reconciliationKey None index)
                  Props = Prop.Attr("class", className) :: extra
                  Content = content }

        let keyed (tag: string) (className: string) (index: int) (content: Content<'E>) : Plan<'E> =
            keyedWith [] tag className index content

        let bodyCell (i: int) (j: int) (content: Content<'E>) : Plan<'E> =
            match Map.tryFind (i, j) citedAt with
            | None -> keyed "td" Css.Class.TableCell j content
            | Some citation ->
                let labelled =
                    let labelSpan (label: string) =
                        Plan.classText "span" "fuaran-cited-label" (label + " ")

                    match citation.Label |> Option.map text, content with
                    | Some label, Content.Text cellText when label <> "" ->
                        Content.Children [ labelSpan label; Plan.TextNode cellText ]
                    | Some label, Content.Children children when label <> "" ->
                        Content.Children(labelSpan label :: children)
                    | _ -> content

                keyedWith (DisplayPlan.citationProps (Some citation.Reference)) "td" Css.Class.TableCell j labelled

        let table =
            Plan.element
                "table"
                [ Prop.Attr(
                      "class",
                      Css.Class.Table
                      + Theme.gridPrintBreakClasses spec.KeepRowsTogether spec.RepeatHeader
                  )
                  match sr.Sortable with
                  | Some sortable -> Prop.Attr("data-fuaran-sortable", (if sortable then "true" else "false"))
                  | None -> ()
                  match sr.DefaultSort with
                  | Some ds ->
                      Prop.Attr("data-fuaran-sort-column", string ds.Column)

                      Prop.Attr(
                          "data-fuaran-sort-direction",
                          (match ds.Direction with
                           | SortDirection.Asc -> "asc"
                           | SortDirection.Desc -> "desc")
                      )
                  | None -> () ]
                (Content.Children
                    [ Plan.element
                          "thead"
                          []
                          (Content.Children
                              [ Plan.element
                                    "tr"
                                    []
                                    (Content.Children(
                                        [ for i, h in List.indexed sr.Headers do
                                              yield keyed "th" Css.Class.TableHeader i (Content.Text(text h))
                                          if rowActions.IsSome then
                                              yield keyed "th" Css.Class.TableHeader sr.Headers.Length (Content.Text "") ]
                                    )) ])
                      Plan.element
                          "tbody"
                          []
                          (Content.Children(
                              sr.Rows
                              |> List.mapi (fun i row ->
                                  let rowTexts = row |> List.map text
                                  let record = GridModel.staticRow spec.Columns rowTexts

                                  let cells =
                                      Content.Children(
                                          [ for j, cell in List.indexed rowTexts do
                                                yield bodyCell i j (cellContent record j cell)
                                            match rowActions |> Option.bind (Array.tryItem i) with
                                            | Some ra ->
                                                yield
                                                    keyed
                                                        "td"
                                                        Css.Class.TableCell
                                                        rowTexts.Length
                                                        (Content.Children [ rowActionButton i ra ])
                                            | None -> () ]
                                      )

                                  match keyAt with
                                  | None -> keyed "tr" Css.Class.TableRow i cells
                                  | Some k ->
                                      let selected = selectedKey.IsSome && List.tryItem k rowTexts = selectedKey

                                      Plan.Element
                                          { Tag = "tr"
                                            Key = Some(reconciliationKey None i)
                                            Props =
                                              [ if selected then
                                                    Prop.Attr(
                                                        "class",
                                                        Css.Class.TableRow + " fuaran-grid-row-selected"
                                                    )

                                                    Prop.Attr("aria-selected", "true")
                                                else
                                                    Prop.Attr("class", Css.Class.TableRow)
                                                Prop.Behaviour(Attach.GridRowSelect, string i) ]
                                            Content = cells })
                          )) ])

        if spec.Exportable then
            Plan.classChildren
                "div"
                "fuaran-grid-exportable"
                [ table; exportButton (exportLabel false (List.length sr.Rows)) ]
        else
            table

    /// Phase 2041 — a visualisation's state slots: an unresolved source with
    /// `OnLoading` renders the loading node; an errored one with `OnError` the
    /// node it builds, whose correlation id hashes the node id. `None` — render
    /// the body.
    let stateSlot
        (pc: PlanContext<'Msg, 'E>)
        (state: StateBehaviour<'Msg> option)
        (resolution: BindingResolver.Resolution<'T>)
        : Plan<'E> option =
        match resolution, (state |> Option.bind _.OnLoading), (state |> Option.bind _.OnError) with
        | BindingResolver.NotResolved, Some loadingNode, _ -> Some(pc.Child loadingNode)
        | BindingResolver.Errored msg, _, Some errorFn ->
            Some(
                pc.Child(
                    errorFn
                        { Kind = ErrorKind.BindingResolution
                          Message = msg
                          CorrelationId = Ids.deterministicCorrelationId pc.NodeId }
                )
            )
        | _ -> None

    /// Phase 2775 — the most rows a server-rendered bound grid draws. A grid
    /// whose presented rows (after its sort, its declared page and its window)
    /// number more draws the first `BoundGridRowLimit` of them and states the
    /// total, never the whole table. Beside the chart lowering's cost caps
    /// (`Charts.ChartLimits.defaults`): a page of a thousand rows is already
    /// past what a reader scans, and the markup beyond it is cost, not
    /// information. A grid that declares a page size at or under the limit is
    /// never cut.
    [<Literal>]
    let BoundGridRowLimit = 1000

    /// Why a bound grid's source did not resolve on the server, in words: the
    /// placeholder names it, so a page published as static HTML says what is
    /// missing rather than only that something is.
    let private unresolvedReason (source: Binding<Row seq>) (resolution: BindingResolver.Resolution<'T>) : string =
        match resolution, source with
        | BindingResolver.Errored _, _ -> "the source failed to resolve"
        | _, Binding.Query(name, _, _) -> sprintf "the host supplied no rows for query \"%s\"" name
        | _, Binding.State(key, None) -> sprintf "state \"%s\" has no value" key
        | _ -> "the source does not resolve on the server"

    /// The bound grid's no-script floor when its source does not resolve: a
    /// deterministic hydration placeholder naming the reason (never a blank).
    /// The client renders its grid in its place, by nature.
    let private gridPlaceholder (spec: DataGridSpec<'Msg>) (reason: string) : Plan<'E> =
        Plan.element
            "div"
            [ Prop.Attr(
                  "class",
                  "fuaran-grid fuaran-grid-ssr-placeholder"
                  + Theme.gridPrintBreakClasses spec.KeepRowsTogether spec.RepeatHeader
              )
              Prop.Attr("data-fuaran-ssr-placeholder", "DataGrid")
              Prop.Attr("data-fuaran-row-count", "0") ]
            (Content.Text(sprintf "[Grid: %s — hydrates client-side]" reason))

    /// Phase 2860 — first non-empty display cell text for a row, used to derive
    /// an accessible name for `CellKindErased.Checkbox` cells without a wire
    /// change. Mirrors TS `identifyingCellText` in `@fuaran-ui/renderer/treeModel`.
    let private identifyingCellText
        (sources: BindingResolver.BindingSources)
        (columns: ColumnErased<'Msg> list)
        (row: Row)
        : string option =
        let text = BindingResolver.resolveTextSource sources

        columns
        |> List.tryPick (fun col ->
            match col.Kind with
            | CellKindErased.Text
            | CellKindErased.Numeric
            | CellKindErased.Date
            | CellKindErased.Editable _ ->
                let value =
                    match col.Value with
                    | Some accessor -> accessor row
                    | None ->
                        match col.Field with
                        | Some field -> BindingResolver.projectRowFieldValue row field
                        | None -> CellValue.Empty

                let formatted =
                    (Formatting.formatCellValueIn sources.Locale col.Format value).Trim()

                if formatted <> "" then Some formatted else None
            | CellKindErased.Link(_, label) ->
                let s = (text (label row)).Trim()
                if s <> "" then Some s else None
            | CellKindErased.Pill(label, _) ->
                let s = (text (label row)).Trim()
                if s <> "" then Some s else None
            | CellKindErased.TonedPill(field, toneMap, defaultTone) ->
                let label, _ = GridModel.tonedPillOf row field toneMap defaultTone
                let s = label.Trim()
                if s <> "" then Some s else None
            | CellKindErased.Checkbox _
            | CellKindErased.Button _
            | CellKindErased.ButtonGroup _
            | CellKindErased.Progress _
            | CellKindErased.Custom _ -> None)

    /// Phase 2860 — compute a unique, non-empty identifying label for each
    /// rendered row of a `DataGrid` (for checkbox cell accessible names).
    /// Priority: first non-empty identifying display cell → usable row key →
    /// 1-based row ordinal; colliding base labels are disambiguated with
    /// ` (Row N)`. Shared by `ElementPlan.VisPlan.boundGrid` and `Render.fs`.
    let gridRowLabels
        (sources: BindingResolver.BindingSources)
        (columns: ColumnErased<'Msg> list)
        (rowKeyOf: (Row -> string) option)
        (rowOffset: int)
        (rows: Row list)
        : string array =
        let baseLabels =
            rows
            |> List.mapi (fun i row ->
                match identifyingCellText sources columns row with
                | Some s -> s
                | None ->
                    match rowKeyOf with
                    | Some keyOf ->
                        let k = (keyOf row).Trim()

                        if k <> "" && k <> "<closure>" then
                            k
                        else
                            sprintf "Row %d" (rowOffset + i + 1)
                    | None -> sprintf "Row %d" (rowOffset + i + 1))

        let counts =
            baseLabels
            |> List.fold
                (fun acc label ->
                    let n = Map.tryFind label acc |> Option.defaultValue 0
                    Map.add label (n + 1) acc)
                Map.empty

        baseLabels
        |> List.mapi (fun i label ->
            if (Map.tryFind label counts |> Option.defaultValue 0) > 1 then
                sprintf "%s (Row %d)" label (rowOffset + i + 1)
            else
                label)
        |> Array.ofList

    /// Phase 2860 — deterministic accessible name for a `DataGrid` `Checkbox`
    /// cell: the resolved column header (or `Column <1-based>` when empty) plus
    /// the row's identifying label. Shared by `ElementPlan` and `Render.fs`.
    let checkboxAccessibleName (col: ColumnErased<'Msg>) (colIndex: int) (rowLabel: string) : string =
        let trimmed = col.Label.Trim()

        let colName =
            if trimmed <> "" then
                trimmed
            else
                sprintf "Column %d" (colIndex + 1)

        sprintf "%s, %s" colName rowLabel

    /// One bound-grid cell's content as the first-party client grid draws it
    /// before any interaction (`renderGridCell` with no edit commit): the
    /// column's value projection through its declared format, a pill, a link
    /// through the egress policy, a progress fill, a nested node. A cell that
    /// becomes an input once the grid is editable is its display text here:
    /// editing switches on when the page hydrates.
    let private boundCell
        (pc: PlanContext<'Msg, 'E>)
        (cellId: string)
        (col: ColumnErased<'Msg>)
        (colIndex: int)
        (rowLabel: string)
        (row: Row)
        =
        let text = BindingResolver.resolveTextSource pc.Sources

        let value =
            match col.Value with
            | Some accessor -> accessor row
            | None ->
                match col.Field with
                | Some field -> BindingResolver.projectRowFieldValue row field
                | None -> CellValue.Empty

        let formatted () =
            Plan.element "span" [] (Content.Text(Formatting.formatCellValueIn pc.Sources.Locale col.Format value))

        let cellButton (key: string option) (disabled: bool) (labelText: string) =
            Plan.Element
                { Tag = "button"
                  Key = key
                  Props =
                    [ Prop.Attr("class", "fuaran-grid-cell-button")
                      if disabled then
                          Prop.Flag "disabled" ]
                  Content = Content.Text labelText }

        match col.Kind with
        | CellKindErased.Text
        | CellKindErased.Numeric
        | CellKindErased.Date
        | CellKindErased.Editable _ -> formatted ()
        | CellKindErased.Checkbox(getValue, _) ->
            Plan.element
                "input"
                [ Prop.Attr("type", "checkbox")
                  Prop.Attr("aria-label", checkboxAccessibleName col colIndex rowLabel)
                  Prop.Checked(getValue row, "checked") ]
                Content.Empty
        | CellKindErased.Button(label, _, whenField, whenEquals, disabledField, labelField) ->
            let state =
                GridModel.evalRowButton row text label whenField whenEquals disabledField labelField

            if state.Visible then
                cellButton None state.Disabled state.Label
            else
                Plan.Nothing
        | CellKindErased.ButtonGroup buttons ->
            Plan.classChildren
                "span"
                "fuaran-grid-cell-button-group"
                [ for buttonIndex, item in List.indexed buttons do
                      let state =
                          GridModel.evalRowButton
                              row
                              text
                              item.Label
                              item.WhenField
                              item.WhenEquals
                              item.DisabledField
                              item.LabelField

                      if state.Visible then
                          yield cellButton (Some(reconciliationKey None buttonIndex)) state.Disabled state.Label ]
        | CellKindErased.Link(href, label) ->
            let safeHref, egressAttrs =
                Sanitize.sanitizeUrlForEgress pc.Egress Sanitize.EgressClass.Hyperlink (href row)

            Plan.element
                "a"
                ([ Prop.Attr("class", "fuaran-grid-cell-link"); Prop.Attr("href", safeHref) ]
                 @ Plan.attrs egressAttrs)
                (Content.Text(text (label row)))
        | CellKindErased.Pill(label, tone) ->
            Plan.classText "span" (Css.gridCellPill (Theme.toneVar (tone row))) (text (label row))
        | CellKindErased.TonedPill(field, toneMap, defaultTone) ->
            let label, tone = GridModel.tonedPillOf row field toneMap defaultTone
            Plan.classText "span" (Css.gridCellPill (Theme.toneVar tone)) label
        | CellKindErased.Progress(fraction, label) ->
            let fillClass, fillProps =
                styleSite pc.Csp pc.Collector cellId "progress-fill" (Csp.Declarations.progressFill (fraction row))

            Plan.classChildren
                "div"
                "fuaran-grid-cell-progress"
                [ Plan.element
                      "div"
                      (Prop.Attr("class", "fuaran-grid-cell-progress-fill" + fillClass) :: fillProps)
                      Content.Empty
                  label
                  |> Plan.ofOption (fun l -> Plan.element "span" [] (Content.Text(text (l row)))) ]
        | CellKindErased.Custom render ->
            pc.Child(
                render (fun r ->
                    BindingResolver.jvalOfResolved (r :> obj)
                    |> Option.defaultValue (Fuaran.Core.JStr ""))
            )

    /// Phase 2775 — a `DataGrid` whose rows come from a binding, as the
    /// first-party client grid draws it before any interaction: its state
    /// slots, else — when the source resolves — the table, else the placeholder
    /// naming why (a host query with no rows supplied, a state source with no
    /// default, a failed evaluation).
    ///
    /// The table is the client's first render, element for element and
    /// attribute for attribute, because the client hydrates it in place and an
    /// attribute it disagrees with would survive hydration: the declared
    /// columns in order (an empty header filled from its bound field), each cell
    /// through its declared format, the effective sort (`sortStateKey` over
    /// `defaultSort`), the requested page with the renderer-owned pager, the
    /// window a `windowStateKey` presents, the selected row, the row-action
    /// marker, and the cells a reported refresh marked. What needs script to
    /// mean anything is left to hydration, where it switches on: the edit
    /// inputs, the reorder handles, the transfer chrome and the export control.
    /// Past `BoundGridRowLimit` presented rows the first that many are drawn,
    /// with `aria-rowcount` and the pager's status stating the total.
    let boundGrid
        (pc: PlanContext<'Msg, 'E>)
        (policy: RenderPolicy)
        (state: StateBehaviour<'Msg> option)
        (spec: DataGridSpec<'Msg>)
        : Plan<'E> =
        // Phase 2209 — the rows and the schema they were read from come from ONE
        // evaluation; an empty header takes its bound field's column title.
        let resolution, fields =
            BindingResolver.resolveRowsWithFields pc.Sources spec.Source

        let spec = BindingResolver.FieldDisplay.withColumnHeaders fields spec

        match stateSlot pc state resolution with
        | Some slot -> slot
        | None ->
            match resolution with
            | BindingResolver.NotResolved
            | BindingResolver.Errored _
            | BindingResolver.I18nUnresolved _ -> gridPlaceholder spec (unresolvedReason spec.Source resolution)
            | BindingResolver.Resolved resolved ->
                let resolvedRows = Seq.toList resolved

                let sortDescriptor =
                    BindingResolver.effectiveSortDescriptor spec.SortStateKey spec.DefaultSort pc.Sources

                let rows =
                    resolvedRows |> GridModel.sortRowsByDescriptor spec.Columns sortDescriptor

                let rowKeyOf: (Row -> string) option =
                    match spec.RowKey, spec.RowKeyField with
                    | Some key, _ -> Some key
                    | None, Some field -> Some(fun row -> BindingResolver.projectRowFieldString row field)
                    | None, None -> None

                let treeExpandedOverride =
                    BindingResolver.readTreeGridExpandedOverride pc.Sources spec.ExpandedStateKey

                let treeRowsOpt: GridModel.TreeGridRow<Row> list option =
                    match spec.ParentKeyField with
                    | Some pk ->
                        let keyFn = rowKeyOf |> Option.defaultValue (fun _ -> "")
                        let visible, _ = GridModel.flattenTreeRows keyFn pk treeExpandedOverride rows
                        Some visible
                    | None -> None

                let rows =
                    match treeRowsOpt with
                    | Some trs -> trs |> List.map _.Item
                    | None -> rows

                let refreshMarked =
                    RefreshPlan.cellMarker
                        (RefreshPlan.forBinding policy pc.Sources spec.Source |> Option.flatten)
                        resolvedRows

                let pageInfo = BindingResolver.gridPage pc.Sources spec (List.length rows)
                let hostWindows = GridModel.gridHostWindows spec

                let pageRows, pageOffset =
                    match pageInfo with
                    | Some(_, size, page, false, _) when not hostWindows ->
                        GridModel.sliceRowsToPage size page rows, (page - 1) * size
                    | _ -> rows, 0

                let window = BindingResolver.gridWindow pc.Sources spec pageRows

                let presented, rowOffset =
                    match window with
                    | Some w when not hostWindows -> w.Rows, pageOffset + w.Offset
                    | Some w -> w.Rows, pageOffset
                    | None -> pageRows, pageOffset

                // The limit: the first rows, and — where no window already
                // states the range — a window over them that states the total.
                let shownCount = List.length presented
                let overLimit = shownCount > BoundGridRowLimit

                let presented, window =
                    if not overLimit then
                        presented, window
                    else
                        let cut = List.truncate BoundGridRowLimit presented

                        match window with
                        | Some w -> cut, Some { w with Rows = cut }
                        | None ->
                            cut,
                            Some(
                                { Rows = cut
                                  Offset = 0
                                  Total = Some shownCount
                                  Windowed = true }
                                : GridModel.PresentedWindow<Row>
                            )

                match presented, state |> Option.bind _.OnEmpty with
                | [], Some emptyNode -> pc.Child emptyNode
                | _ ->
                    let presentedTreeRows: GridModel.TreeGridRow<Row>[] option =
                        treeRowsOpt
                        |> Option.map (fun trs ->
                            let count = List.length trs

                            trs
                            |> List.skip (min count rowOffset)
                            |> List.truncate (List.length presented)
                            |> List.toArray)

                    let usableKey (k: string) = k <> "" && k <> "<closure>"

                    let selectedKey: string option =
                        match rowKeyOf with
                        | Some keyOf ->
                            Map.tryFind (NodeId pc.NodeId) pc.Sources.Selections
                            |> Option.map (fun sel -> keyOf (unbox<Row> sel))
                            |> Option.filter usableKey
                        | None -> None

                    let columnKey (colIndex: int) (col: ColumnErased<'Msg>) : string =
                        reconciliationKey (Some(defaultArg col.Field col.Label)) colIndex

                    let header (colIndex: int) (col: ColumnErased<'Msg>) : Plan<'E> =
                        let props =
                            match spec.SortStateKey, GridColumn.dataField col, col.Sortable with
                            | Some _, Some _, (None | Some true) ->
                                [ Prop.Attr("class", "fuaran-grid-header")
                                  Prop.Attr("data-sortable", "")
                                  Prop.Attr("tabindex", "0")
                                  match sortDescriptor with
                                  | Some(c, SortDirection.Asc) when c = colIndex -> Prop.Attr("aria-sort", "ascending")
                                  | Some(c, SortDirection.Desc) when c = colIndex ->
                                      Prop.Attr("aria-sort", "descending")
                                  | _ -> () ]
                            | _ -> [ Prop.Attr("class", "fuaran-grid-header") ]

                        Plan.Element
                            { Tag = "th"
                              Key = Some(columnKey colIndex col)
                              Props = props
                              Content = Content.Text col.Label }

                    // Phase 2860 — per-row identifying labels for `Checkbox` cell accessible names.
                    let hasCheckboxCol =
                        spec.Columns
                        |> List.exists (fun c ->
                            match c.Kind with
                            | CellKindErased.Checkbox _ -> true
                            | _ -> false)

                    let rowLabels =
                        if hasCheckboxCol then
                            Some(gridRowLabels pc.Sources spec.Columns rowKeyOf rowOffset presented)
                        else
                            None

                    let bodyRow (rowIndex: int) (row: Row) : Plan<'E> =
                        let selected =
                            match selectedKey, rowKeyOf with
                            | Some sel, Some keyOf -> keyOf row = sel
                            | _ -> false

                        let treeRow =
                            match presentedTreeRows with
                            | Some arr when rowIndex < arr.Length -> Some arr[rowIndex]
                            | _ -> None

                        let rowLabel =
                            match rowLabels with
                            | Some labels when rowIndex < labels.Length -> labels[rowIndex]
                            | _ -> sprintf "Row %d" (rowOffset + rowIndex + 1)

                        let cells =
                            [ for columnIndex, col in List.indexed spec.Columns ->
                                  let isTreeLead = treeRow.IsSome && columnIndex = 0

                                  let cellClass =
                                      match isTreeLead, refreshMarked row col.Field with
                                      | true, true ->
                                          "fuaran-grid-cell "
                                          + Css.Class.GridCellTreeLead
                                          + " "
                                          + RefreshPlan.ChangedCellClass
                                      | true, false -> "fuaran-grid-cell " + Css.Class.GridCellTreeLead
                                      | false, true -> "fuaran-grid-cell " + RefreshPlan.ChangedCellClass
                                      | false, false -> "fuaran-grid-cell"

                                  let leadPrefix =
                                      match treeRow, spec.ExpandedStateKey with
                                      | Some tr, Some _ when columnIndex = 0 ->
                                          if tr.HasChildren then
                                              [ Plan.element
                                                    "button"
                                                    [ Prop.Attr("class", Css.Class.GridTreeToggle)
                                                      Prop.Attr("type", "button")
                                                      Prop.Attr(
                                                          "aria-label",
                                                          if tr.IsExpanded then "Collapse row" else "Expand row"
                                                      ) ]
                                                    (Content.Text(if tr.IsExpanded then "\u25BE" else "\u25B8")) ]
                                          else
                                              [ Plan.element
                                                    "span"
                                                    [ Prop.Attr("class", Css.Class.GridTreeSpacer)
                                                      Prop.Attr("aria-hidden", "true") ]
                                                    Content.Empty ]
                                      | _ -> []

                                  Plan.Element
                                      { Tag = "td"
                                        Key = Some(columnKey columnIndex col)
                                        Props = [ Prop.Attr("class", cellClass) ]
                                        Content =
                                          Content.Children(
                                              leadPrefix
                                              @ [ boundCell
                                                      pc
                                                      (sprintf "%s-r%d-c%d" pc.NodeId rowIndex columnIndex)
                                                      col
                                                      columnIndex
                                                      rowLabel
                                                      row ]
                                          ) } ]

                        Plan.Element
                            { Tag = "tr"
                              Key = Some(reconciliationKey (rowKeyOf |> Option.map (fun keyOf -> keyOf row)) rowIndex)
                              Props =
                                [ Prop.Attr(
                                      "class",
                                      (if selected then
                                           "fuaran-grid-row fuaran-grid-row-selected"
                                       else
                                           "fuaran-grid-row")
                                      + Theme.gridRowInteractiveClass spec.OnRowClick.IsSome
                                  )
                                  match GridModel.windowRowIndex window rowIndex with
                                  | Some index -> Prop.Attr("aria-rowindex", string index)
                                  | None -> ()
                                  match treeRow with
                                  | Some tr ->
                                      Prop.Attr("role", "row")
                                      Prop.Attr("aria-level", string tr.Level)

                                      if tr.HasChildren then
                                          Prop.Attr("aria-expanded", if tr.IsExpanded then "true" else "false")

                                      if spec.ExpandedStateKey.IsSome && tr.HasChildren then
                                          Prop.Attr("tabindex", "0")
                                  | None -> () ]
                              Content = Content.Children cells }

                    let table =
                        Plan.element
                            "table"
                            [ Prop.Attr(
                                  "class",
                                  "fuaran-grid"
                                  + Theme.gridPrintBreakClasses spec.KeepRowsTogether spec.RepeatHeader
                              )
                              match GridModel.windowRowCount window with
                              | Some count -> Prop.Attr("aria-rowcount", string count)
                              | None -> ()
                              if spec.ParentKeyField.IsSome then
                                  Prop.Attr("role", "treegrid") ]
                            (Content.Children
                                [ Plan.element
                                      "thead"
                                      []
                                      (Content.Children
                                          [ Plan.element "tr" [] (Content.Children(spec.Columns |> List.mapi header)) ])
                                  Plan.element "tbody" [] (Content.Children(presented |> List.mapi bodyRow)) ])

                    // The pager, as the client draws it: inert until the page
                    // hydrates, each step disabled exactly where the client's is.
                    let pager (status: string) (steps: (bool * bool) option) =
                        let step (label: string) (disabled: bool) =
                            Plan.element
                                "button"
                                [ Prop.Attr("class", "fuaran-grid-pager-step")
                                  Prop.Attr("type", "button")
                                  if disabled then
                                      Prop.Flag "disabled" ]
                                (Content.Text label)

                        let statusSpan =
                            Plan.element
                                "span"
                                (Plan.attrs [ "class", "fuaran-grid-pager-status"; "aria-live", "polite" ])
                                (Content.Text status)

                        Plan.element
                            "nav"
                            [ Prop.Attr("class", "fuaran-grid-pager")
                              Prop.Attr("aria-label", "Pagination") ]
                            (Content.Children(
                                match steps with
                                | Some(atStart, atEnd) -> [ step "Previous" atStart; statusSpan; step "Next" atEnd ]
                                | None -> [ statusSpan ]
                            ))

                    let paged (chrome: Plan<'E>) =
                        Plan.classChildren "div" "fuaran-grid-paged" [ table; chrome ]

                    match pageInfo with
                    | Some(_, _, page, _, lastPage) ->
                        let atEnd =
                            match lastPage with
                            | Some last -> page >= last
                            | None -> false

                        let status =
                            match lastPage with
                            | Some last -> sprintf "Page %d of %d" page last
                            | None -> sprintf "Page %d" page

                        paged (pager status (Some(page <= 1, atEnd)))
                    | None when overLimit -> paged (pager (sprintf "Rows 1–%d of %d" BoundGridRowLimit shownCount) None)
                    | None -> table

    /// A chart that cannot draw yet — unresolved data, or a kind whose
    /// lowering has not shipped: the labelled placeholder with the row count
    /// (R11: the served markup on both tiers).
    let chartPlaceholder (sources: BindingResolver.BindingSources) (spec: ChartSpec<'Msg>) (rowCount: int) : Plan<'E> =
        Plan.element
            "div"
            [ Prop.Attr("class", "fuaran-chart fuaran-chart-ssr-placeholder")
              Prop.Attr("data-fuaran-ssr-placeholder", "Chart")
              Prop.Attr("data-fuaran-row-count", string rowCount) ]
            (Content.Children
                [ spec.Title
                  |> Plan.ofOption (fun title ->
                      Plan.classText "div" Css.Class.ChartTitle (BindingResolver.resolveTextSource sources title))
                  Plan.classText
                      "div"
                      Css.Class.ChartPlaceholder
                      (sprintf "[Chart: %d rows — hydrates client-side]" rowCount) ])

    /// A `Chart`: its state slots, else — when the kind is `lowered` (`Charts.isLowered`) — the Drawing SVG
    /// with its data table under `policy`, else the placeholder. `resolved` is the chart's rows and the schema
    /// they were read from, resolved ONCE by the renderer (`BindingResolver.resolveRowsWithFields`), so a renderer
    /// that also offers the chart's export reads the same rows.
    ///
    /// Phase 3059 — the chart is READ once: `stage` is the renderer's call into `Charts` that reads the rows for
    /// the spec with its axis titles filled (`Charts.stage`: the caps, the drawing order and the series), handed
    /// the row source as it resolved, unlisted, so a renderer can key a memo on it and an unbounded source is read
    /// only as deep as the lowering reads. Each of `drawings` is a layout's name and its drawing of that reading,
    /// and `table` is the data table read off it (Phase 2776), so no layout and no table reads the rows again.
    /// Phase 2777 (D87) — several layouts are drawn side by side (`loweredChartLayouts`) while the first drawing
    /// is within `ResponsiveChartCeiling`, and the first alone above it; the others are not drawn at all then.
    ///
    /// Phase 3125 — `surface` may answer with an element of the renderer's own, drawn in place of every one of
    /// `drawings` and handed the id of the data table it is described by. It is asked before any markup is built.
    let chartOn
        (pc: PlanContext<'Msg, 'E>)
        (policy: RenderPolicy)
        (state: StateBehaviour<'Msg> option)
        (spec: ChartSpec<'Msg>)
        (lowered: bool)
        (resolved: BindingResolver.Resolution<Row seq> * Fuaran.Core.Field list)
        (stage: ChartSpec<'Msg> -> Row seq -> 'Staged)
        (surface: 'Staged -> (string option -> 'E) option)
        (drawings: (string * ('Staged -> string)) list)
        (table: 'Staged -> Accessibility.ChartTable option)
        : Plan<'E> =
        // Phase 2209 — the rows and the schema they were read from come from ONE
        // evaluation; an axis title the tree leaves absent is filled from its
        // bound field (WIRE_FORMAT §3.6.27) before the lowering measures it.
        let resolution, fields = resolved

        match stateSlot pc state resolution with
        | Some slot -> slot
        | None ->
            match resolution with
            | BindingResolver.Resolved rows when lowered ->
                let staged = stage (BindingResolver.FieldDisplay.withAxisTitles fields spec) rows

                let markup () =
                    match drawings with
                    | [] -> []
                    | (firstName, first) :: others ->
                        let firstSvg = first staged

                        if firstSvg.Length > ResponsiveChartCeiling then
                            [ firstName, firstSvg ]
                        else
                            (firstName, firstSvg) :: [ for name, draw in others -> name, draw staged ]

                let drawn (detailsId: string option) : Plan<'E> =
                    match surface staged with
                    | Some draw -> Plan.Host(draw detailsId)
                    | None ->
                        loweredChartLayouts
                            [ for name, svg in markup () ->
                                  name,
                                  (match detailsId with
                                   | Some id -> DrawingSvg.withDetails id svg
                                   | None -> svg) ]

                // Phase 2776 — the data table, when the policy offers it and the
                // lowering has values to give: the drawing and its disclosure in
                // one host element, the drawing naming the disclosure. With the
                // policy `Off` the table is never computed and the markup is the
                // drawing alone, byte for byte.
                match policy.ChartTable with
                | ChartTablePolicy.Off -> drawn None
                | ChartTablePolicy.Offer ->
                    match table staged with
                    | None -> drawn None
                    | Some model ->
                        let disclosureId = Accessibility.chartTableId pc.NodeId

                        Plan.classChildren
                            "div"
                            "fuaran-chart-table-host"
                            [ drawn (Some disclosureId); ChartTablePlan.plan pc.Sources disclosureId model ]
            | BindingResolver.Resolved rows -> chartPlaceholder pc.Sources spec (Seq.length rows)
            | _ -> chartPlaceholder pc.Sources spec 0

    /// `chartOn` with no surface: every drawing is the Drawing SVG's markup, as the server renderer emits it.
    let chart
        (pc: PlanContext<'Msg, 'E>)
        (policy: RenderPolicy)
        (state: StateBehaviour<'Msg> option)
        (spec: ChartSpec<'Msg>)
        (lowered: bool)
        (resolved: BindingResolver.Resolution<Row seq> * Fuaran.Core.Field list)
        (stage: ChartSpec<'Msg> -> Row seq -> 'Staged)
        (drawings: (string * ('Staged -> string)) list)
        (table: 'Staged -> Accessibility.ChartTable option)
        : Plan<'E> =
        chartOn pc policy state spec lowered resolved stage (fun _ -> None) drawings table

    /// A `Map` (R12): its state slots, else the placeholder with the marker
    /// count and, when markers resolve, the marker list; a marker's click is
    /// `Attach.MarkerClick` (key = its index).
    let map (pc: PlanContext<'Msg, 'E>) (state: StateBehaviour<'Msg> option) (spec: MapSpec<'Msg>) : Plan<'E> =
        let resolution = BindingResolver.resolve<MapMarker list> pc.Sources spec.Source

        match stateSlot pc state resolution with
        | Some slot -> slot
        | None ->
            let markers =
                match resolution with
                | BindingResolver.Resolved markers -> markers
                | _ -> []

            let caption = sprintf "[Map: %d markers — hydrates client-side]" markers.Length

            Plan.element
                "div"
                [ Prop.Attr("class", "fuaran-map fuaran-map-ssr-placeholder")
                  Prop.Attr("data-fuaran-ssr-placeholder", "Map")
                  Prop.Attr("data-fuaran-marker-count", string markers.Length) ]
                (if markers.IsEmpty then
                     Content.Text caption
                 else
                     Content.Children
                         [ Plan.TextNode caption
                           Plan.classChildren
                               "ul"
                               "fuaran-map-marker-list"
                               (markers
                                |> List.mapi (fun i marker ->
                                    Plan.Element
                                        { Tag = "li"
                                          Key =
                                            Some(
                                                reconciliationKey
                                                    (Some(BindingResolver.resolveTextSource pc.Sources marker.Label))
                                                    i
                                            )
                                          Props =
                                            [ Prop.Attr("class", "fuaran-map-marker")
                                              Prop.Behaviour(Attach.MarkerClick, string i) ]
                                          Content =
                                            Content.Text(
                                                sprintf
                                                    "%s @ (%.4f, %.4f)"
                                                    (BindingResolver.resolveTextSource pc.Sources marker.Label)
                                                    marker.Latitude
                                                    marker.Longitude
                                            ) })) ])

[<RequireQualifiedAccess>]
module StructuralPlan =

    /// A `FragmentRef` that re-enters a fragment already being expanded.
    let fragmentCycle (name: string) : Plan<'E> =
        Plan.element
            "div"
            [ Prop.Attr("class", Css.Class.FragmentCyclePlaceholder)
              Prop.Attr("data-fuaran-fragment-cycle", name) ]
            (Content.Text(RenderParity.fragmentCycleText name))

    /// A `FragmentRef` naming no declaration in the tree.
    let fragmentUnresolved (name: string) : Plan<'E> =
        Plan.element
            "div"
            [ Prop.Attr("class", Css.Class.FragmentUnresolvedPlaceholder)
              Prop.Attr("data-fuaran-fragment-unresolved", name) ]
            (Content.Text(sprintf "[fuaran:fragment unresolved '%s']" name))

    /// A `FragmentRef` that exceeded the global expanded-node budget (`MaxNodes`).
    let fragmentBudgetExceeded (name: string) : Plan<'E> =
        Plan.element
            "div"
            [ Prop.Attr("class", Css.Class.DepthExceeded)
              Prop.Attr("data-fuaran-fragment-budget", "exceeded")
              Prop.Attr("data-fuaran-fragment", name) ]
            (Content.Text(sprintf "[fuaran:fragment budget exceeded '%s']" name))

    /// A `Mount`'s boundary around what the guest seam rendered (or the
    /// placeholder).
    let mountBoundary (scopeId: string) (child: Plan<'E>) : Plan<'E> =
        Plan.element
            "div"
            [ Prop.Attr("class", Css.Class.MountBoundary)
              Prop.Attr("data-fuaran-mount-scope", scopeId) ]
            (Content.Children [ child ])

    /// Phase 3343 — a `Mount` boundary that enforces CSS `--fuaran-*` theme-scope
    /// isolation (or opts into inheritance via `data-fuaran-theme-inherit="true"`),
    /// routing any re-anchor / guest-theme declarations through CSP slot `"theme"`.
    let mountBoundaryWithTheme
        (csp: Csp.CspMode)
        (collector: Csp.StyleCollector option)
        (nodeId: string)
        (scopeId: string)
        (inheritTheme: bool)
        (reanchorDecls: (string * string) list)
        (child: Plan<'E>)
        : Plan<'E> =
        if not inheritTheme && List.isEmpty reanchorDecls then
            mountBoundary scopeId child
        else
            let siteClass, styleProps =
                if List.isEmpty reanchorDecls then
                    "", []
                else
                    styleSite csp collector nodeId "theme" (Csp.Declarations.themeScope reanchorDecls)

            Plan.element
                "div"
                ([ Prop.Attr("class", Css.Class.MountBoundary + siteClass)
                   Prop.Attr("data-fuaran-mount-scope", scopeId)
                   if inheritTheme then
                       Prop.Attr("data-fuaran-theme-inherit", "true") ]
                 @ styleProps)
                (Content.Children [ child ])

    /// What a `Mount` shows when no guest loader is attached.
    let mountPlaceholder (scopeId: string) : Plan<'E> =
        Plan.classText
            "div"
            Css.Class.MountPlaceholder
            (sprintf "[fuaran:mount '%s' — guest loader not attached]" scopeId)
