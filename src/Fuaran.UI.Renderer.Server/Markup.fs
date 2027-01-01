namespace Fuaran.UI.Renderer.Server

// ============================================================================
//  Fuaran — the server renderer's HTML emitter (Phase 2515; Phase 3064).
//
//  The one place this package turns structure into HTML text. Every element it
//  serves is written here, from an `ElementPlan` (the per-kind plans both
//  renderers share, Phase 2108) or from the small builders below, so the
//  escaping floor has one definition. It replaces `Feliz.ViewEngine`, which the
//  server renderer used to build an element tree and then serialise it; the
//  package's closure now holds no client DSL.
//
//  THE BYTES ARE THE CONTRACT. The served HTML is parity-locked against the
//  client renderer (the SSR parity corpus, hydration ids, the email corpus), so
//  this emitter writes exactly what the library it replaces wrote:
//
//    * text content and attribute values escape the same five characters, the
//      same way: `<` `&lt;`, `>` `&gt;`, `"` `&quot;`, `'` `&apos;`, `&` `&amp;`;
//    * an attribute is ` name="value"`, in the order given, with the NAME
//      written verbatim — names are renderer-controlled, and the untrusted seam
//      (`ExtraAttributes`) is gated upstream by `Sanitize.isSafeAttributeName`
//      in `ElementPlan.NodePlan`, because HTML has no escape for a name;
//    * a void element is `<tag attrs>`, with no closing tag and no content;
//    * an element's text, when it has one, precedes its children.
//
//  Phase 3064 — `Markup` holds structural data (including unmaterialised
//  `ElementPlan.Plan<Markup>` subtrees) rather than per-element closures, and
//  streams directly into a pre-sized `StringBuilder` with single-pass
//  `SearchValues<char>` + `ReadOnlySpan<char>` slice escaping, `FrozenSet`
//  tag/flag lookups, and inline `Prop.Style` emission (no intermediate
//  `(string * string) list` or joined style strings).
// ============================================================================

open System
open System.Buffers
open System.Collections.Frozen
open System.Text
open Fuaran.UI
open Fuaran.UI.Renderer

/// Synchronous `IComputeEvaluator` wired by `Fuaran.UI.Renderer.Server` over
/// `Fuaran.UI.Query.QueryEvaluator` (Phase 3359, D110) so SSR `Binding.Transform`
/// and `Binding.Expr` evaluation remains 100% synchronous with zero host setup.
[<RequireQualifiedAccess>]
module internal ServerComputeEvaluator =

    let reference: BindingResolver.IComputeEvaluator =
        { new BindingResolver.IComputeEvaluator with
            member _.Prepare(table) = QueryEvaluator.prepare table
            member _.ToTable(prepared) = QueryEvaluator.toTable prepared

            member _.EvalPrepared(resolve, env, pipeline, prepared) =
                QueryEvaluator.evalPrepared resolve env pipeline prepared

            member _.EvalPipeline(resolve, env, pipeline, input) =
                QueryEvaluator.evalPipelineWithInEnv resolve env pipeline input

            member _.FormatError(error) = QueryEvaluator.errorString error }

    let ensureRegistered () : unit =
        if BindingResolver.currentComputeEvaluator () |> Option.isNone then
            BindingResolver.registerComputeEvaluator reference

    do BindingResolver.registerComputeEvaluator reference

[<RequireQualifiedAccess>]
module internal MarkupWriter =

    let htmlEscapeChars: SearchValues<char> = SearchValues.Create("<>&\"'")

    let voidTagSet: FrozenSet<string> =
        FrozenSet.ToFrozenSet(ElementPlan.voidTags, StringComparer.Ordinal)

    /// The boolean attributes the server wrote through its element library's
    /// boolean props before Phase 2278, which spell them `name="true"`; every
    /// other flag was a custom attribute with an empty value. Both spellings are
    /// kept, which keeps the served bytes.
    let libraryBooleanSet: FrozenSet<string> =
        FrozenSet.ToFrozenSet(
            [| "disabled"; "controls"; "loop"; "autoplay"; "muted"; "required" |],
            StringComparer.Ordinal
        )

    let appendEscaped (sb: StringBuilder) (s: string) : unit =
        if isNull s || s.Length = 0 then
            ()
        else
            let mutable span = s.AsSpan()
            let mutable idx = span.IndexOfAny(htmlEscapeChars)

            if idx < 0 then
                sb.Append(s) |> ignore
            else
                while idx >= 0 do
                    if idx > 0 then
                        sb.Append(span.Slice(0, idx)) |> ignore

                    let entity =
                        match span[idx] with
                        | '<' -> "&lt;"
                        | '>' -> "&gt;"
                        | '"' -> "&quot;"
                        | '\'' -> "&apos;"
                        | _ -> "&amp;"

                    sb.Append(entity) |> ignore
                    span <- span.Slice(idx + 1)
                    idx <- span.IndexOfAny(htmlEscapeChars)

                if not span.IsEmpty then
                    sb.Append(span) |> ignore

    let escapeString (s: string) : string =
        if isNull s || s.Length = 0 then
            ""
        else
            let span = s.AsSpan()
            let first = span.IndexOfAny(htmlEscapeChars)

            if first < 0 then
                s
            else
                let sb = StringBuilder(s.Length + 16)

                if first > 0 then
                    sb.Append(span.Slice(0, first)) |> ignore

                let firstEntity =
                    match span[first] with
                    | '<' -> "&lt;"
                    | '>' -> "&gt;"
                    | '"' -> "&quot;"
                    | '\'' -> "&apos;"
                    | _ -> "&amp;"

                sb.Append(firstEntity) |> ignore
                let mutable rem = span.Slice(first + 1)
                let mutable idx = rem.IndexOfAny(htmlEscapeChars)

                while idx >= 0 do
                    if idx > 0 then
                        sb.Append(rem.Slice(0, idx)) |> ignore

                    let entity =
                        match rem[idx] with
                        | '<' -> "&lt;"
                        | '>' -> "&gt;"
                        | '"' -> "&quot;"
                        | '\'' -> "&apos;"
                        | _ -> "&amp;"

                    sb.Append(entity) |> ignore
                    rem <- rem.Slice(idx + 1)
                    idx <- rem.IndexOfAny(htmlEscapeChars)

                if not rem.IsEmpty then
                    sb.Append(rem) |> ignore

                sb.ToString()

    let appendAttrs (sb: StringBuilder) (attrs: (string * string) list) : unit =
        for name, value in attrs do
            sb.Append(' ').Append(name).Append("=\"") |> ignore
            appendEscaped sb value
            sb.Append('"') |> ignore

    /// Emit planned properties directly to `sb` in plan order without building
    /// an intermediate `(string * string) list` or joined `style` string.
    let appendPlanProps (sb: StringBuilder) (tag: string) (props: ElementPlan.Prop list) : unit =
        for p in props do
            match p with
            | ElementPlan.Prop.Attr(name, value) ->
                sb.Append(' ').Append(name).Append("=\"") |> ignore
                appendEscaped sb value
                sb.Append('"') |> ignore
            | ElementPlan.Prop.Style declarations ->
                sb.Append(" style=\"") |> ignore
                let mutable first = true

                for k, v in declarations do
                    if not first then
                        sb.Append(';') |> ignore

                    first <- false
                    appendEscaped sb k
                    sb.Append(':') |> ignore
                    appendEscaped sb v

                sb.Append('"') |> ignore
            | ElementPlan.Prop.Flag name ->
                if libraryBooleanSet.Contains(name) then
                    sb.Append(' ').Append(name).Append("=\"true\"") |> ignore
                else
                    sb.Append(' ').Append(name).Append("=\"\"") |> ignore
            | ElementPlan.Prop.Value value ->
                if tag <> "select" && tag <> "textarea" then
                    sb.Append(" value=\"") |> ignore
                    appendEscaped sb value
                    sb.Append('"') |> ignore
            | ElementPlan.Prop.Checked(true, served) ->
                sb.Append(" checked=\"") |> ignore
                appendEscaped sb served
                sb.Append('"') |> ignore
            | ElementPlan.Prop.Selected -> sb.Append(" selected=\"selected\"") |> ignore
            | ElementPlan.Prop.Values _
            | ElementPlan.Prop.Checked _
            | ElementPlan.Prop.Behaviour _ -> ()

    let rec tryPickTextareaValue (props: ElementPlan.Prop list) : string option =
        match props with
        | [] -> None
        | ElementPlan.Prop.Value v :: _ -> Some v
        | _ :: rest -> tryPickTextareaValue rest

/// A server HTML fragment: an element, a run of escaped text, trusted markup,
/// an unmaterialised `ElementPlan`, or a sequence of them. Built with the
/// `Markup` module; turned into HTML once by `Markup.toHtml`.
[<Sealed>]
type Markup internal (node: MarkupNode) =
    static let rec writePlan (sb: StringBuilder) (plan: ElementPlan.Plan<Markup>) : unit =
        match plan with
        | ElementPlan.Plan.Host markup -> writeNode sb markup.Node
        | ElementPlan.Plan.Nothing -> ()
        | ElementPlan.Plan.TextNode s -> MarkupWriter.appendEscaped sb s
        | ElementPlan.Plan.Element spec ->
            sb.Append('<').Append(spec.Tag) |> ignore
            MarkupWriter.appendPlanProps sb spec.Tag spec.Props
            sb.Append('>') |> ignore

            if not (MarkupWriter.voidTagSet.Contains(spec.Tag)) then
                match spec.Content with
                | ElementPlan.Content.Empty ->
                    if spec.Tag = "textarea" then
                        match MarkupWriter.tryPickTextareaValue spec.Props with
                        | Some s -> MarkupWriter.appendEscaped sb s
                        | None -> ()
                | ElementPlan.Content.Text s -> MarkupWriter.appendEscaped sb s
                | ElementPlan.Content.Children children ->
                    for child in children do
                        writePlan sb child
                | ElementPlan.Content.InnerHtml html ->
                    if not (isNull html) then
                        sb.Append(html) |> ignore

                sb.Append("</").Append(spec.Tag).Append('>') |> ignore

    and writeNode (sb: StringBuilder) (n: MarkupNode) : unit =
        match n with
        | EmptyNode -> ()
        | TextNode s -> MarkupWriter.appendEscaped sb s
        | RawNode html ->
            if not (isNull html) then
                sb.Append(html) |> ignore
        | ConcatNode items ->
            for i = 0 to items.Length - 1 do
                writeNode sb items[i].Node
        | ElementNode(tag, attrs, children) ->
            sb.Append('<').Append(tag) |> ignore
            MarkupWriter.appendAttrs sb attrs
            sb.Append('>') |> ignore

            for child in children do
                writeNode sb child.Node

            sb.Append("</").Append(tag).Append('>') |> ignore
        | TextElementNode(tag, attrs, content) ->
            sb.Append('<').Append(tag) |> ignore
            MarkupWriter.appendAttrs sb attrs
            sb.Append('>') |> ignore
            MarkupWriter.appendEscaped sb content
            sb.Append("</").Append(tag).Append('>') |> ignore
        | RawElementNode(tag, attrs, html) ->
            sb.Append('<').Append(tag) |> ignore
            MarkupWriter.appendAttrs sb attrs
            sb.Append('>') |> ignore

            if not (isNull html) then
                sb.Append(html) |> ignore

            sb.Append("</").Append(tag).Append('>') |> ignore
        | VoidElementNode(tag, attrs) ->
            sb.Append('<').Append(tag) |> ignore
            MarkupWriter.appendAttrs sb attrs
            sb.Append('>') |> ignore
        | PlanNode plan -> writePlan sb plan

    member internal _.Node: MarkupNode = node

    member internal _.WriteTo(sb: StringBuilder) : unit = writeNode sb node

    static member internal WritePlan(sb: StringBuilder, plan: ElementPlan.Plan<Markup>) : unit = writePlan sb plan

    /// The fragment's HTML (`Markup.toHtml`).
    override _.ToString() : string =
        match node with
        | EmptyNode -> ""
        | RawNode html -> if isNull html then "" else html
        | TextNode s -> MarkupWriter.escapeString s
        | _ ->
            let sb = StringBuilder(256)
            writeNode sb node
            sb.ToString()

and internal MarkupNode =
    | EmptyNode
    | TextNode of string
    | RawNode of string
    | ConcatNode of Markup array
    | ElementNode of tag: string * attrs: (string * string) list * children: Markup list
    | TextElementNode of tag: string * attrs: (string * string) list * content: string
    | RawElementNode of tag: string * attrs: (string * string) list * html: string
    | VoidElementNode of tag: string * attrs: (string * string) list
    | PlanNode of ElementPlan.Plan<Markup>

/// Builders for server markup, and the emitter for `ElementPlan`.
[<RequireQualifiedAccess>]
module Markup =

    /// The escaping floor: `s` with `<` `>` `"` `'` `&` replaced by their
    /// entities, as text content or as a double-quoted attribute value. A null
    /// string escapes to the empty string.
    let escape (s: string) : string = MarkupWriter.escapeString s

    /// Nothing at all.
    let empty: Markup = Markup(EmptyNode)

    /// Escaped text.
    let text (s: string) : Markup =
        if isNull s || s.Length = 0 then
            empty
        else
            Markup(TextNode s)

    /// Markup written exactly as given — the host trust boundary. The caller
    /// vouches for `html`: nothing here escapes or inspects it. A registered
    /// `Custom` renderer built with another HTML library reaches the server
    /// renderer this way.
    let raw (html: string) : Markup =
        if isNull html || html.Length = 0 then
            empty
        else
            Markup(RawNode html)

    /// Fragments in sequence, with no element around them.
    let concat (items: Markup seq) : Markup =
        let arr = Seq.toArray items

        if arr.Length = 0 then empty
        elif arr.Length = 1 then arr[0]
        else Markup(ConcatNode arr)

    /// `<tag attrs>children</tag>`. Attribute values are escaped; names are
    /// written verbatim (see the file header).
    let element (tag: string) (attrs: (string * string) list) (children: Markup list) : Markup =
        Markup(ElementNode(tag, attrs, children))

    /// `<tag attrs>escaped text</tag>`.
    let textElement (tag: string) (attrs: (string * string) list) (content: string) : Markup =
        Markup(TextElementNode(tag, attrs, content))

    /// `<tag attrs>html</tag>` with `html` written raw — a `<style>` or
    /// `<script>` body the caller has already made safe for its element.
    let rawElement (tag: string) (attrs: (string * string) list) (html: string) : Markup =
        Markup(RawElementNode(tag, attrs, html))

    /// `<tag attrs>`: a void element, which has no content and no closing tag.
    let voidElement (tag: string) (attrs: (string * string) list) : Markup = Markup(VoidElementNode(tag, attrs))

    /// The fragment's HTML.
    let toHtml (markup: Markup) : string = markup.ToString()

    /// Emit a plan. Attributes land in plan order; a void tag takes no content;
    /// a reconciliation key is the client's alone and is dropped; pre-built
    /// markup (`Content.InnerHtml`) is written raw; a `Plan.Host` is markup this
    /// renderer already built.
    let ofPlan (plan: ElementPlan.Plan<Markup>) : Markup =
        match plan with
        | ElementPlan.Plan.Host markup -> markup
        | ElementPlan.Plan.Nothing -> empty
        | ElementPlan.Plan.TextNode s -> text s
        | _ -> Markup(PlanNode plan)
