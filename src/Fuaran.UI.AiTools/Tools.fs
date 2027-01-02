module Fuaran.UI.AiTools.Tools

// ============================================================================
//  Fuaran runtime-introspection AI tools — the four §4i entry points.
//
//  getNodeState  : ctx -> includeKeys -> tree -> nodeId -> Result<NodeState, IntrospectError>
//  getBindingValue: ctx -> tree -> nodeId -> slot -> Result<ResolvedBindingResult, IntrospectError>
//  getRenderedDom: ctx -> tree -> nodeId -> Result<GeometryTree, IntrospectError>
//  getRuntimeErrors: ctx -> sinceTurn -> ErrorEntry list
//
//  All tools are read-only and idempotent — same inputs → same observable
//  state, per the deterministic-contract acceptance criterion. Time-sensitive
//  fields flow through the `IIntrospectionClock` seam; geometry through
//  `IGeometryProbe`; current-state through `ICurrentStateProbe`. Binding
//  resolution uses `BindingProbe.tryResolveBinding` against the context's
//  `Sources`.
//
//  The Introspect helpers from `Fuaran.UI.Ops.Introspect` (kindName /
//  findNode / getChildren) are re-used here; binding-slot enumeration is read
//  from the IDL-generated `Fuaran.UI.Generated.slotsOfBinding` (Phase 2343) so
//  a new binding slot in the vocabulary reaches every AI tool by regeneration.
// ============================================================================

open Fuaran.UI.Types
open Fuaran.UI.Ops.Introspect
open Fuaran.UI.AiTools.Types
open Fuaran.UI.AiTools.Seams
open Fuaran.UI.AiTools.BindingProbe

// ─── Generated binding-slot enumeration (Phase 2343) ───────────────────────
//
// ONE source of truth for Binding-typed slots: `Fuaran.UI.Generated.slotsOfBinding`
// (emitted from `Derivation.SlotsOf "Binding"` in `Fuaran.UI.Idl/Support.fs`).
//
// Absent optional slot policy (one meaning across every AI tool):
//   - A node's `getNodeState.bindings` map enumerates only slots that currently
//     hold a binding (`Generated.slotsOfBinding`), so an absent optional slot
//     is omitted from the map rather than synthesised on every node.
//   - Single-slot tools (`getBindingValue`, `getDerivationTrace`) distinguish
//     "declared optional slot holding no binding" from "undeclared slot":
//       * `getBindingValue` returns `Ok noOverride` (`Resolved` with
//         `Expression = "$none"`, `ResolvedValue = None`, `Source = Static`).
//       * `getDerivationTrace` returns `Ok (Error DerivationRefusal.Absent)`
//         (wire code `"absent"`).
//       * An undeclared slot returns `Error SlotNotFound`.

let private toPascalCase (wireName: string) : string =
    if System.String.IsNullOrEmpty wireName then
        wireName
    else
        string (System.Char.ToUpperInvariant wireName.[0]) + wireName.Substring 1

let private bindingTypeDef = typedefof<Binding<_>>
let private optionTypeDef = typedefof<option<_>>

let private isOptionalBindingType (t: System.Type) : bool =
    t.IsGenericType
    && t.GetGenericTypeDefinition() = optionTypeDef
    && (let inner = t.GetGenericArguments().[0]
        inner.IsGenericType && inner.GetGenericTypeDefinition() = bindingTypeDef)

let private optionalBindingPropertiesOf (t: System.Type) : string list =
    t.GetProperties(
        System.Reflection.BindingFlags.Public
        ||| System.Reflection.BindingFlags.Instance
    )
    |> Array.choose (fun p ->
        if isOptionalBindingType p.PropertyType then
            Some p.Name
        else
            None)
    |> Array.toList

let private envelopeOptionalBindingSlots: string list =
    optionalBindingPropertiesOf typeof<Node<obj>>

let private kindOptionalSlotsCache =
    System.Collections.Concurrent.ConcurrentDictionary<System.Type, string list>()

let private declaredOptionalBindingSlots (kind: NodeKind<'Msg>) : string list =
    let kindSlots =
        kindOptionalSlotsCache.GetOrAdd(
            kind.GetType() |> Unchecked.nonNull,
            fun kt ->
                let _, fields = Microsoft.FSharp.Reflection.FSharpValue.GetUnionFields(kind, kt)

                fields
                |> Array.toList
                |> List.collect (fun f ->
                    match f with
                    | null -> []
                    | v -> optionalBindingPropertiesOf (v.GetType() |> Unchecked.nonNull))
        )

    let filtered =
        match kind with
        // Phase 1962 — a multi-select carries `Values`, not `Value`.
        | NodeKind.Select spec when spec.Multiple -> kindSlots |> List.filter (fun s -> s <> "Value")
        | _ -> kindSlots

    filtered @ envelopeOptionalBindingSlots

let private availableSlotsFor (node: Node<'Msg>) : string list =
    let present =
        Fuaran.UI.Generated.slotsOfBinding node |> List.map (fst >> toPascalCase)

    let optional = declaredOptionalBindingSlots node.Kind

    present @ (optional |> List.filter (fun s -> not (List.contains s present)))

// ─── Error builders ────────────────────────────────────────────────────────

let private nodeNotFound (NodeId rawId) : IntrospectError =
    { Code = IntrospectErrorCode.NodeNotFound
      Message = sprintf "Node '%s' not found in tree." rawId
      Hint = IntrospectErrorHint.empty }

let private slotNotFound (node: Node<'Msg>) (NodeId rawId) (slot: string) : IntrospectError =
    { Code = IntrospectErrorCode.SlotNotFound
      Message = sprintf "Binding slot '%s' not found on node '%s' (kind=%s)." slot rawId (kindName node.Kind)
      Hint =
        { NodeKind = Some(kindName node.Kind)
          AvailableFields = availableSlotsFor node
          Suggestion =
            Some
                "Pick a slot from `available_fields`, or use the node's spec-record top-level fields via getNodeState's `props` block." } }

// ─── Per-NodeKind binding-slot resolution ──────────────────────────────────

let private resolveSlot<'T> (ctx: IntrospectionContext) (binding: Binding<'T>) : ResolvedBindingResult =
    tryResolveBinding ctx binding

/// Fuaran-UI Phase 1532 — resolve a NUMERIC SCALAR slot: one the renderer resolves
/// through `BindingResolver.resolveScalar*` rather than the general entry point.
/// Used for exactly the three the renderer treats that way — `Metric.Value`,
/// `Metric.Trend`, `LabelValueRow.Value` — so a `Transform` or an `Expr` in one
/// of them reports the 1x1 result cell the reader is looking at, and the probe's
/// answer and the rendered value stay one answer.
let private resolveScalarSlot (ctx: IntrospectionContext) (binding: Binding<float>) : ResolvedBindingResult =
    tryResolveScalarBindingWith Fuaran.UI.Renderer.BindingResolver.cellToFloat ctx binding

let private isScalarSlot (kind: NodeKind<'Msg>) (slotName: string) : bool =
    match kind, slotName with
    | NodeKind.Metric _, ("Value" | "Trend")
    | NodeKind.LabelValueRow _, "Value" -> true
    | _ -> false

/// The single answer `getBindingValue` gives when a declared optional slot holds
/// no binding: `Resolved` with no value (Expression `"$none"`), so callers tell
/// "slot exists, no override" from "slot missing" (`SlotNotFound`).
let private noOverride: ResolvedBindingResult =
    ResolvedBindingResult.Resolved
        { Expression = "$none"
          ResolvedValue = None
          TypeHint = None
          Source = BindingSource.Static }

/// What a single-slot tool does with the slot it addresses.
type private SlotReader<'R> =
    /// A slot the renderer resolves through the general entry point.
    abstract General<'T> : Binding<'T> -> 'R
    /// A numeric slot the renderer resolves as a scalar (`Metric.Value`,
    /// `Metric.Trend`, `LabelValueRow.Value`).
    abstract Scalar: Binding<float> -> 'R
    /// A declared optional slot that holds no binding (the single absent-slot policy).
    abstract Absent: unit -> 'R

let private dispatchBoxedBinding<'R> (isScalar: bool) (reader: SlotReader<'R>) (boxed: obj) : 'R =
    match boxed with
    | :? Binding<float> as b -> if isScalar then reader.Scalar b else reader.General b
    | :? Binding<bool> as b -> reader.General b
    | :? Binding<int> as b -> reader.General b
    | :? Binding<string> as b -> reader.General b
    | :? Binding<Fuaran.Core.Table> as b -> reader.General b
    | :? Binding<Map<string, obj> seq> as b -> reader.General b
    | :? Binding<float list> as b -> reader.General b
    | :? Binding<SelectOption list> as b -> reader.General b
    | :? Binding<string list> as b -> reader.General b
    | :? Binding<Fuaran.Core.JVal> as b -> reader.General b
    | _ ->
        let rec tryBindingElemType (t: System.Type | null) : System.Type option =
            match t with
            | null -> None
            | cur when cur.IsGenericType && cur.GetGenericTypeDefinition() = bindingTypeDef ->
                Some(cur.GetGenericArguments().[0])
            | cur -> tryBindingElemType cur.BaseType

        let t = boxed.GetType() |> Unchecked.nonNull

        match tryBindingElemType t with
        | Some elemType ->
            let m =
                typeof<SlotReader<'R>>.GetMethod("General")
                |> Unchecked.nonNull
                |> fun gm -> gm.MakeGenericMethod([| elemType |])

            m.Invoke(reader, [| boxed |]) |> Unchecked.nonNull |> unbox<'R>
        | None -> failwithf "Generated.slotsOfBinding returned non-Binding payload of type %s" t.FullName

/// The probe's reader: each slot resolved exactly as the renderer resolves it.
let private probeReader (ctx: IntrospectionContext) : SlotReader<ResolvedBindingResult> =
    { new SlotReader<ResolvedBindingResult> with
        member _.General<'T>(binding: Binding<'T>) = resolveSlot ctx binding
        member _.Scalar binding = resolveScalarSlot ctx binding
        member _.Absent() = noOverride }

let private extractBindings (ctx: IntrospectionContext) (node: Node<'Msg>) : Map<string, ResolvedBindingResult> =
    let reader = probeReader ctx

    Fuaran.UI.Generated.slotsOfBinding node
    |> List.map (fun (wireName, boxed) ->
        let slotName = toPascalCase wireName
        slotName, dispatchBoxedBinding (isScalarSlot node.Kind slotName) reader boxed)
    |> Map.ofList

let private readSlot<'Msg, 'R> (reader: SlotReader<'R>) (node: Node<'Msg>) (slot: string) : 'R option =
    match
        Fuaran.UI.Generated.slotsOfBinding node
        |> List.tryFind (fun (wireName, _) -> toPascalCase wireName = slot)
    with
    | Some(_, boxed) -> Some(dispatchBoxedBinding (isScalarSlot node.Kind slot) reader boxed)
    | None ->
        if declaredOptionalBindingSlots node.Kind |> List.contains slot then
            Some(reader.Absent())
        else
            None

// ─── Per-NodeKind props extraction ─────────────────────────────────────────
//
// Reads (name, boxed-value) pairs per kind. It is NOT a copy of
// `Fuaran.UI.Ops.Introspect.availableFields`, which is a list of names: the
// values are read per kind without reflection (Fable). Each entry is one of
// three things, and `PropsHintAgreementTests` holds it to that over the
// canonical corpus (Phase 2967 finding F8):
//
//   * a field the UpdateProp hint advertises, under the same name;
//   * an action slot (OnSubmit / OnChange / OnSelect / OnRowClick / etc.),
//     surfaced with `Value = None` + a TypeHint indicating the function
//     shape — enough for the orchestrator to know the slot is wired without
//     us serialising a closure;
//   * a read-only peek (a count, a length, a node id) under a name the hint
//     does not advertise.
//
// The field entries are put in the hint's order by `inHintOrder` below, so the
// order is derived from `availableFields` rather than kept in step by hand.
// Children are omitted (the orchestrator queries those via getRenderedDom +
// tree summary diff).

/// F# 10 `box _` types as `obj | null`; PropEntry / ResolvedBinding
/// require nonnull-obj. Launder via Unchecked.nonNull — same shape
/// Fuaran.UI.Ops.Tests's `nn` helper uses for its boxing.
let private boxNN (value: 'T) : obj = box value |> Unchecked.nonNull

let private entry (name: string) (value: obj option) (typeHint: string option) : PropEntry =
    { Name = name
      Value = value
      TypeHint = typeHint
      Provenance = None }

let private opaqueFn (name: string) (signature: string) : PropEntry = entry name None (Some signature)

let private valueEntry (name: string) (value: obj) : PropEntry =
    let typeName =
        // value.GetType() is `Type | null` under F# 10 nullness; launder
        // before dereferencing .Name.
        (value.GetType() |> Unchecked.nonNull).Name

    entry name (Some(boxNN value)) (Some typeName)

/// Phase 1547 — a text-valued prop: `valueEntry`'s entry with the
/// provenance mark added. It is defined in terms of `valueEntry` rather
/// than beside it so the rendered VALUE and the type hint are the same
/// bytes a text prop produced before the mark existed; a consumer that
/// ignores provenance reads exactly what it read before.
let private textEntry (name: string) (text: TextSource) : PropEntry =
    { valueEntry name text with
        Provenance = Some(textProvenance text) }

let private extractProps (kind: NodeKind<'Msg>) : PropEntry list =
    match kind with
    | NodeKind.Box(spec) ->
        // Phase 390 — surface the layout-mode-appropriate props (mirroring the
        // retired Stack/GridLayout/Card surfaces) plus the optional Heading.
        let layoutEntries =
            match spec.Layout with
            | BoxLayout.Flex(direction, wrap, _) -> [ valueEntry "Orientation" direction; valueEntry "Wrap" wrap ]
            | BoxLayout.Grid(cols, templateColumns, _) ->
                let baseEntries = [ valueEntry "Cols" cols ]

                match templateColumns with
                | Some t -> baseEntries @ [ valueEntry "TemplateColumns" t ]
                | None -> baseEntries @ [ entry "TemplateColumns" None (Some "string option") ]
            // `Masonry` surfaces `Cols` alone — it has no `TemplateColumns`
            // slot, so advertising an absent one would describe a field the
            // case does not carry.
            | BoxLayout.Masonry(cols, _) -> [ valueEntry "Cols" cols ]
            | BoxLayout.Auto -> []

        let headingEntries =
            match spec.Heading with
            | Some h -> [ textEntry "Heading" h ]
            | None -> [ entry "Heading" None (Some "TextSource option") ]

        layoutEntries @ headingEntries @ [ valueEntry "KeyBindings" spec.KeyBindings ]
    | NodeKind.SplitPanel(spec) -> [ valueEntry "Weight" spec.Weight ]
    | NodeKind.Tabs(spec) -> [ valueEntry "Orientation" spec.Orientation ]
    | NodeKind.Stepper(_) ->
        // ActiveStep is a Binding slot exposed via `extractBindings`, not
        // a top-level prop. No non-binding scalars on Stepper.
        []
    | NodeKind.SummaryList(spec) ->
        // Surface the optional section heading.
        match spec.Heading with
        | Some h -> [ textEntry "Heading" h ]
        | None -> [ entry "Heading" None (Some "TextSource option") ]
    | NodeKind.Disclosure(spec) ->
        // Surface required Heading + DefaultOpen scalar.
        // Open is a Binding<bool> — exposed via the binding-slots extractor
        // rather than as a scalar prop.
        [ textEntry "Heading" spec.Heading; valueEntry "DefaultOpen" spec.DefaultOpen ]
    | NodeKind.Modal(spec) ->
        // Phase 289 — Dismissable + optional Heading scalars (Open binding +
        // OnDismiss action are not scalar props).
        [ valueEntry "Dismissable" spec.Dismissable
          (match spec.Heading with
           | Some h -> textEntry "Heading" h
           | None -> entry "Heading" None (Some "TextSource option")) ]
    | NodeKind.ScrollArea(spec) ->
        // Phase 289 — scroll axis + optional pixel bounds.
        [ valueEntry "Orientation" spec.Orientation
          (match spec.MaxHeight with
           | Some h -> valueEntry "MaxHeight" h
           | None -> entry "MaxHeight" None (Some "int option"))
          (match spec.MaxWidth with
           | Some w -> valueEntry "MaxWidth" w
           | None -> entry "MaxWidth" None (Some "int option"))
          valueEntry "FollowEnd" spec.FollowEnd ]
    | NodeKind.Heading(spec) -> [ valueEntry "Level" spec.Level; textEntry "Text" spec.Text ]
    | NodeKind.Markdown(spec) -> [ textEntry "Text" spec.Text ]
    | NodeKind.Text(spec) -> [ textEntry "Text" spec.Text ]
    | NodeKind.Metric(spec) ->
        [ textEntry "Label" spec.Label
          valueEntry "Format" spec.Format
          (match spec.TrendFormat with
           | Some f -> valueEntry "TrendFormat" f
           | None -> entry "TrendFormat" None (Some "CellFormat option"))
          valueEntry "TrendPolarity" spec.TrendPolarity
          (match spec.Icon with
           | Some i -> valueEntry "Icon" i
           | None -> entry "Icon" None (Some "IconSource option"))
          (match spec.Subtext with
           | Some s -> textEntry "Subtext" s
           | None -> entry "Subtext" None (Some "TextSource option")) ]
    | NodeKind.Badge(spec) -> [ textEntry "Label" spec.Label ]
    | NodeKind.Sparkline(_) -> []
    | NodeKind.Callout(spec) ->
        [ (match spec.Heading with
           | Some h -> textEntry "Heading" h
           | None -> entry "Heading" None (Some "TextSource option"))
          textEntry "Body" spec.Body
          (match spec.Icon with
           | Some i -> valueEntry "Icon" i
           | None -> entry "Icon" None (Some "IconSource option"))
          valueEntry "Dismissable" spec.Dismissable ]
    | NodeKind.Progress(spec) ->
        [ (match spec.Label with
           | Some l -> textEntry "Label" l
           | None -> entry "Label" None (Some "TextSource option"))
          (match spec.Caveat with
           | Some c -> textEntry "Caveat" c
           | None -> entry "Caveat" None (Some "TextSource option"))
          valueEntry "Indeterminate" spec.Indeterminate ]
    | NodeKind.Skeleton(spec) -> [ valueEntry "Rows" spec.Rows ]
    | NodeKind.Icon(spec) ->
        [ valueEntry "Icon" spec.Icon
          valueEntry "Size" spec.Size
          (match spec.Label with
           | Some l -> valueEntry "Label" l
           | None -> entry "Label" None (Some "string option")) ]
    | NodeKind.LabelValueRow(spec) ->
        // Source is a Binding slot exposed via
        // extractBindings; the remaining two fields are scalar props.
        [ textEntry "Label" spec.Label
          valueEntry "Format" spec.Format
          (match spec.Help with
           | Some h -> textEntry "Help" h
           | None -> entry "Help" None (Some "TextSource option")) ]
    | NodeKind.Fact(spec) ->
        // No Binding slot: `Value` is a TextSource (its Bound leg resolves
        // through renderText, not the slot surface).
        [ textEntry "Label" spec.Label
          textEntry "Value" spec.Value
          (match spec.Help with
           | Some h -> textEntry "Help" h
           | None -> entry "Help" None (Some "TextSource option"))
          (match spec.Reference with
           | Some r -> valueEntry "Reference" r
           | None -> entry "Reference" None (Some "string option")) ]
    | NodeKind.Link(spec) ->
        // Href is a Binding slot exposed via extractBindings; the remaining
        // fields are scalar props.
        [ textEntry "Label" spec.Label
          (match spec.Rel with
           | Some r -> valueEntry "Rel" r
           | None -> entry "Rel" None (Some "string option"))
          (match spec.Target with
           | Some t -> valueEntry "Target" t
           | None -> entry "Target" None (Some "string option"))
          valueEntry "Download" spec.Download ]
    | NodeKind.Image(spec) ->
        // Phase 287 — Src is a Binding<string> (sanitised at render); Alt +
        // Variant are scalar props.
        [ textEntry "Alt" spec.Alt; valueEntry "Variant" spec.Variant ]
    | NodeKind.Media(spec) ->
        // Phase 1076 — `Src` is a Binding (sanitised at render), so it is not a
        // prop; `Label`, `Controls` and `Loop` are the scalars, and `Kind` is
        // surfaced by its CASE NAME rather than its payload. An introspecting
        // agent asking "what is this node" wants to know it is a video, and the
        // payload's two slots are a separate question the entry cannot answer
        // without inventing a spelling for a union.
        [ textEntry "Label" spec.Label
          valueEntry
              "Kind"
              (match spec.Kind with
               | MediaKind.Video _ -> "Video"
               | MediaKind.Audio -> "Audio")
          valueEntry "Controls" spec.Controls
          valueEntry "Loop" spec.Loop ]
    | NodeKind.Embed(spec) ->
        // Phase 1111 — `Src` is a Binding (routed through the embed egress class
        // at render), so it is not a prop. `Title` is the scalar; `AspectRatio`
        // is the presentation enum; `Permissions` is surfaced as the joined
        // token list, because an agent asking "what is this node" most wants to
        // know what this frame has been allowed to do, and the empty list is a
        // meaningful answer rather than a missing one.
        [ textEntry "Title" spec.Title
          valueEntry "AspectRatio" spec.AspectRatio
          valueEntry
              "Permissions"
              (spec.Permissions
               |> List.map (fun p ->
                   match p with
                   | EmbedPermission.AllowScripts -> "AllowScripts"
                   | EmbedPermission.AllowSameOrigin -> "AllowSameOrigin"
                   | EmbedPermission.AllowForms -> "AllowForms"
                   | EmbedPermission.AllowFullscreen -> "AllowFullscreen")
               |> String.concat " ") ]
    | NodeKind.Tree(spec) ->
        // Phase 1120 — the two State keys are the props that matter to an agent
        // asking what this node is: they are what it would have to WRITE to open
        // a row or move the selection, and a tree naming neither is a static
        // hierarchy. `Items` is surfaced as counts on `List`'s precedent — the
        // whole recursive structure is what `inspectTree` is for.
        [ entry
              "ExpandedStateKey"
              (spec.ExpandedStateKey |> Option.map boxNN)
              (Some "string option (the State key holding the open row ids)")
          entry
              "SelectionStateKey"
              (spec.SelectionStateKey |> Option.map boxNN)
              (Some "string option (the State key holding the selected row id)")
          entry "RootCount" (Some(boxNN (List.length spec.Items))) (Some "TreeItem list (count)")
          entry
              "TotalCount"
              (Some(
                  boxNN (
                      let rec count (items: TreeItem list) =
                          items |> List.sumBy (fun i -> 1 + count i.Children)

                      count spec.Items
                  )
              ))
              (Some "TreeItem (recursive count)") ]
    | NodeKind.List(spec) ->
        [ valueEntry "Ordered" spec.Ordered
          entry "ItemCount" (Some(boxNN (List.length spec.Items))) (Some "TextSource list (count)") ]
    | NodeKind.Toast(spec) ->
        // Phase 289 — Open is a Binding<bool>; Message + Dismissable are
        // scalar props.
        [ textEntry "Message" spec.Message; valueEntry "Dismissable" spec.Dismissable ]
    | NodeKind.CodeBlock(spec) ->
        // Phase 290 — Language + LineNumbers + Copyable scalars + a code-length
        // peek (the raw source itself is not surfaced as a scalar prop).
        [ valueEntry "Language" spec.Language
          valueEntry "LineNumbers" spec.LineNumbers
          valueEntry "Copyable" spec.Copyable
          entry "CodeLength" (Some(boxNN spec.Code.Length)) (Some "int (source length)")
          entry "HighlightLineCount" (Some(boxNN (List.length spec.HighlightLines))) (Some "int list (count)") ]
    | NodeKind.Math(spec) ->
        // Phase 293 — Display mode + a source-length peek (the LaTeX source is
        // not surfaced as a scalar prop).
        [ valueEntry "Display" spec.Display
          entry "SourceLength" (Some(boxNN spec.Source.Length)) (Some "int (LaTeX source length)") ]
    | NodeKind.Drawing(spec) ->
        // Phase 524 — surface shape-count + a viewBox peek; the typed Shape list
        // is inspected structurally, not as scalar props.
        [ entry "ShapeCount" (Some(boxNN (List.length spec.Shapes))) (Some "Shape list (count)")
          entry
              "ViewBox"
              (Some(
                  boxNN (
                      sprintf "%g %g %g %g" spec.ViewBox.MinX spec.ViewBox.MinY spec.ViewBox.Width spec.ViewBox.Height
                  )
              ))
              (Some "ViewBox (minX minY width height)") ]
    | NodeKind.Divider(spec) ->
        [ valueEntry "Orientation" spec.Orientation
          (match spec.Label with
           | Some l -> textEntry "Label" l
           | None -> entry "Label" None (Some "TextSource option")) ]
    | NodeKind.Form(spec) ->
        [ textEntry "SubmitLabel" spec.SubmitLabel
          opaqueFn "OnSubmit" "Action<'Msg>"
          entry "Fields" (Some(boxNN (List.length spec.Fields))) (Some "FormField list (count)") ]
    | NodeKind.Filters(spec) ->
        [ entry "FilterCount" (Some(boxNN (List.length spec.Items))) (Some "FilterSpec list (count)") ]
    | NodeKind.Button(spec) ->
        [ textEntry "Label" spec.Label
          (match spec.Icon with
           | Some i -> valueEntry "Icon" i
           | None -> entry "Icon" None (Some "IconSource option"))
          (match spec.OnClick with
           | Some _ -> opaqueFn "OnClick" "Action<'Msg> option"
           | None -> entry "OnClick" None (Some "Action<'Msg> option"))
          yield!
              (if List.isEmpty spec.Menu then
                   []
               else
                   [ entry "MenuCount" (Some(boxNN (List.length spec.Menu))) (Some "ButtonMenuItem list (count)") ]) ]
    | NodeKind.Toggle(spec) ->
        [ textEntry "Label" spec.Label
          valueEntry "Appearance" (string spec.Appearance)
          opaqueFn "OnChange" "bool -> Action<'Msg>" ]
    | NodeKind.FileUpload(spec) ->
        [ textEntry "Label" spec.Label
          entry "Accept" (Some(boxNN (String.concat ", " spec.Accept))) (Some "string list (comma-joined for the wire)")
          valueEntry "Multiple" spec.Multiple
          opaqueFn "OnSelect" "FileSelection list -> Action<'Msg>" ]
    | NodeKind.Select(spec) ->
        [ textEntry "Label" spec.Label
          (match spec.Placeholder with
           | Some p -> textEntry "Placeholder" p
           | None -> entry "Placeholder" None (Some "TextSource option"))
          opaqueFn "OnChange" "string option -> Action<'Msg>" ]
    | NodeKind.DataGrid(spec) ->
        [ entry "ColumnCount" (Some(boxNN (List.length spec.Columns))) (Some "Column list (count)")
          valueEntry "Editable" spec.Editable
          (match spec.OnRowClick with
           | Some _ -> opaqueFn "OnRowClick" "obj -> Action<'Msg>"
           | None -> entry "OnRowClick" None (Some "(obj -> Action<'Msg>) option"))
          // Phase 393 — a static read-only grid reports its TextSource matrix dimensions.
          yield!
              (match spec.StaticRows with
               | Some sr ->
                   [ entry "HeaderCount" (Some(boxNN (List.length sr.Headers))) (Some "TextSource list (count)")
                     entry "RowCount" (Some(boxNN (List.length sr.Rows))) (Some "TextSource list list (count)") ]
               | None -> []) ]
    | NodeKind.Chart(spec) ->
        [ valueEntry "Kind" spec.Kind
          valueEntry "XField" spec.XField
          entry
              "YFields"
              (Some(boxNN (String.concat ", " spec.YFields)))
              (Some "string list (comma-joined for the wire)")
          // Phase 3126 — the columns of series stated one by one, where they are.
          entry
              "SeriesColumns"
              (spec.Series
               |> Option.map (fun series -> boxNN (series |> List.map _.Field |> String.concat ", ")))
              (Some "ChartSeriesSpec list option (its columns)")
          (match spec.Title with
           | Some t -> textEntry "Title" t
           | None -> entry "Title" None (Some "TextSource option"))
          (match spec.OnPointClick with
           | Some _ -> opaqueFn "OnPointClick" "obj -> Action<'Msg>"
           | None -> entry "OnPointClick" None (Some "(obj -> Action<'Msg>) option")) ]
    | NodeKind.Map(spec) ->
        [ valueEntry "CentreLatitude" spec.CentreLatitude
          valueEntry "CentreLongitude" spec.CentreLongitude
          valueEntry "Zoom" spec.Zoom
          (match spec.OnMarkerClick with
           | Some _ -> opaqueFn "OnMarkerClick" "MapMarker -> Action<'Msg>"
           | None -> entry "OnMarkerClick" None (Some "(MapMarker -> Action<'Msg>) option")) ]
    | NodeKind.Custom spec ->
        // Expose the bounded-escape declarations through the AI
        // introspection surface so `fuaran.getNodeState` shows whether a
        // Custom node has opted into hash verification / exposed-NodeIds
        // observability. The AI consumer can read this to decide whether
        // to address an exposed interior id with structural ops or to
        // treat the Custom body as opaque.
        let hashEntry =
            match spec.ContentHash with
            | Some h ->
                [ valueEntry "ContentHashAlgorithm" h.Algorithm
                  valueEntry "ContentHash" h.Hash
                  valueEntry "ContentHashStrictness" (sprintf "%A" h.Strictness) ]
            | None -> [ entry "ContentHash" None (Some "ContentHash option") ]

        // `ExposedNodeIds` is `string list option` since the swap — `None` ≡
        // the old empty list, so the introspection output is unchanged.
        let exposedIdStrings = spec.ExposedNodeIds |> Option.defaultValue []

        [ valueEntry "ModuleId" spec.ModuleId
          valueEntry "ComponentId" spec.ComponentId
          yield! hashEntry
          valueEntry "ExposedNodeIds" (String.concat ", " exposedIdStrings)
          valueEntry "ExposedNodeIdCount" (List.length exposedIdStrings) ]
    | NodeKind.ErrorBoundary spec ->
        // Surface the boundary's child + fallback
        // NodeIds so the AI introspection consumer can address them
        // structurally (e.g. `fuaran.getNodeState` on the fallback for
        // post-mortem inspection). No further scalar surface — both
        // halves are Node subtrees rather than typed-spec scalars.
        // `Node.Id` is a bare string since the swap — no unwrap needed.
        [ valueEntry "ChildNodeId" spec.Child.Id
          valueEntry "FallbackNodeId" spec.Fallback.Id ]
    | NodeKind.Switch spec ->
        // State-bound conditional child (Phase 392). Surface the state key that
        // selects the case, the ordered match values, and the default child's
        // NodeId so AI introspection can read "what does this switch key off,
        // and what can it show?". The case/default subtrees are addressable via
        // the console tree-walker; these entries are the scalar peek.
        // Phase 768 — the selector is any Binding; surface the State key
        // verbatim (the common case, name unchanged for tool consumers) and a
        // coarse tag for the rest.
        [ (match spec.On with
           | Binding.State(key, _) -> valueEntry "StateKey" key
           | Binding.Selection(nodeId, _, _, field) ->
               valueEntry
                   "On"
                   (sprintf "$selection.%s%s" nodeId (field |> Option.map (sprintf ".%s") |> Option.defaultValue ""))
           | Binding.Filter(name, _) -> valueEntry "On" (sprintf "$filter.%s" name)
           | _ -> valueEntry "On" "$binding")
          // Phase 1535 — the MATCH values only. A predicate case has no match
          // string to report, and reporting a placeholder for one would tell an
          // AI consumer that a literal it could write into the selector selects
          // that branch, which is false. The predicate count is reported
          // separately so the peek does not silently under-report the cases.
          valueEntry "MatchValues" (spec.Cases |> List.choose _.Match |> String.concat ", ")
          valueEntry "PredicateCases" (string (spec.Cases |> List.filter (fun c -> c.When.IsSome) |> List.length))
          valueEntry "DefaultNodeId" spec.Default.Id ]
    | NodeKind.FragmentDecl spec ->
        // Expose the decl's fragment name + the
        // body root NodeId so AI introspection can address either. The
        // body itself is reachable via the standard tree-walker getChildren
        // arm; this entry is the "what's this decl called?" peek.
        // `FragmentDeclSpec.Name` is a bare string since the swap.
        [ valueEntry "FragmentName" spec.Name; valueEntry "BodyNodeId" spec.Body.Id ]
    | NodeKind.FragmentRef spec ->
        // The ref carries only its target name —
        // the body lives at the decl site. Surface as a single scalar so
        // `fuaran.getNodeState` shows "this ref points at fragment X".
        [ valueEntry "FragmentName" spec.Name ]
    | NodeKind.Mount spec ->
        // Isolation/embedding boundary (§4o). Surface the guest scope id, the
        // declared channel direction + optional message shape, and the
        // default-deny capability tags so AI introspection can read a mount's
        // policy posture. The guest interior is opaque here (its own scope);
        // OnBubble / Inputs are not scalar props.
        let directionStr =
            match spec.Channel.Direction with
            | ChannelDirection.OutOnly -> "OutOnly"
            | ChannelDirection.TwoWay -> "TwoWay"

        // `Capabilities` is a bare `string list` since the swap (the old
        // wrapper DU is deleted — Phase 694).
        let capabilityTags = spec.Capabilities

        [ valueEntry "ScopeId" spec.ScopeId
          valueEntry "ChannelDirection" directionStr
          (match spec.Channel.MessageShape with
           | Some s -> valueEntry "MessageShape" s
           | None -> entry "MessageShape" None (Some "string option"))
          valueEntry "Capabilities" (String.concat ", " capabilityTags)
          valueEntry "CapabilityCount" (List.length spec.Capabilities) ]

/// The props block with its field entries in `availableFields`' order: each
/// position a field entry holds is refilled with the fields in hint order, and
/// every action slot and peek keeps its position.
let private inHintOrder (fields: string list) (props: PropEntry list) : PropEntry list =
    let rank (entry: PropEntry) =
        List.tryFindIndex ((=) entry.Name) fields

    let ordered =
        props
        |> List.choose (fun entry -> rank entry |> Option.map (fun i -> i, entry))
        |> List.sortBy fst
        |> List.map snd

    props
    |> List.mapFold
        (fun remaining entry ->
            match rank entry, remaining with
            | Some _, next :: rest -> next, rest
            | _ -> entry, remaining)
        ordered
    |> fst

// ─── Include-key filtering ─────────────────────────────────────────────────

let private hasInclude (keys: IncludeKey list) (key: IncludeKey) : bool =
    List.isEmpty keys || List.contains key keys

// ─── getNodeState ──────────────────────────────────────────────────────────

/// Phase 1615 — the live-`Transform` sites the ADDRESSED node's own spec
/// holds, projected from the one shared analysis walk.
///
/// `BindingWalk.collect` walks the node's whole subtree; the reader filter cuts
/// it back to this node, which is what every other block on `NodeState` reports
/// about. A descendant's sites are that descendant's `getNodeState` answer.
let private liveTransformsOf (node: Node<'Msg>) : LiveTransformSite list =
    (Fuaran.UI.BindingWalk.collect node).TransformSites
    |> List.filter (fun (d: Fuaran.UI.BindingWalk.TransformSiteDecl) -> d.Reader = node.Id && d.Site.IsLive)
    |> List.map (fun d ->
        { StateKey = d.Site.StateKey
          SiteKey = d.Site.SiteKey
          Slot = d.Site.Slot
          IdentityColumn = d.Site.IdentityColumn
          Pipeline = d.Site.Pipeline |> List.map Fuaran.UI.Derivation.verb })

/// `fuaran.getNodeState(nodeId, options?)` — returns the full per-node
/// observable state envelope. `includeKeys = []` returns every block
/// (matches the §4i default); a non-empty list filters to those blocks.
///
/// The `bindings` block enumerates the node's bound slots from
/// `Fuaran.UI.Generated.slotsOfBinding`; optional slots holding no binding are
/// omitted (query them individually via `getBindingValue` to distinguish a
/// declared optional slot holding `$none` from an undeclared slot).
let getNodeState
    (ctx: IntrospectionContext)
    (includeKeys: IncludeKey list)
    (root: Node<'Msg>)
    (nodeId: NodeId)
    : Result<NodeState, IntrospectError> =
    match findNode nodeId root with
    | None -> Error(nodeNotFound nodeId)
    | Some node ->
        let props =
            if hasInclude includeKeys IncludeKey.Props then
                Some(extractProps node.Kind |> inHintOrder (availableFields node.Kind))
            else
                None

        let bindings =
            if hasInclude includeKeys IncludeKey.Bindings then
                Some(extractBindings ctx node)
            else
                None

        // Phase 1615 — gated on the SAME key as the binding block, for the
        // reason recorded on `NodeState`: a live-Transform site is a fact about
        // a binding slot, and §4i's five include keys are not a language-tier
        // phase's to widen.
        let liveTransforms =
            if hasInclude includeKeys IncludeKey.Bindings then
                Some(liveTransformsOf node)
            else
                None

        let probedState =
            if
                hasInclude includeKeys IncludeKey.CurrentState
                || hasInclude includeKeys IncludeKey.StateDetail
            then
                ctx.CurrentState.TryGetCurrentState nodeId
            else
                None

        let currentState =
            if hasInclude includeKeys IncludeKey.CurrentState then
                Some(
                    match probedState with
                    | Some(state, _) -> state
                    | None -> CurrentState.Normal
                )
            else
                None

        let stateDetail =
            if hasInclude includeKeys IncludeKey.StateDetail then
                match probedState with
                | Some(_, detail) -> detail
                | None -> None
            else
                None

        let geometry =
            if hasInclude includeKeys IncludeKey.Geometry then
                ctx.Geometry.TryGetGeometry nodeId
            else
                None

        Ok
            // `Node.Id` is a bare string since the swap; `NodeState.Id` keeps
            // the `NodeId` boundary type — wrap at the envelope.
            { Id = NodeId node.Id
              Kind = kindName node.Kind
              Props = props
              Bindings = bindings
              CurrentState = currentState
              StateDetail = stateDetail
              Geometry = geometry
              LiveTransforms = liveTransforms }

// ─── getBindingValue ───────────────────────────────────────────────────────

/// `fuaran.getBindingValue(nodeId, slot)` — returns the resolved value (or
/// typed BindingError) for a single Binding-typed slot, read from
/// `Fuaran.UI.Generated.slotsOfBinding`. Returns `SlotNotFound` when the slot
/// is not declared on the node's kind or envelope; returns `Ok noOverride`
/// (`Expression = "$none"`, `ResolvedValue = None`, `Source = Static`) when a
/// declared optional slot holds no binding; returns the resolution result
/// (which may itself be a BindingError) otherwise.
let getBindingValue
    (ctx: IntrospectionContext)
    (root: Node<'Msg>)
    (nodeId: NodeId)
    (slot: string)
    : Result<ResolvedBindingResult, IntrospectError> =
    match findNode nodeId root with
    | None -> Error(nodeNotFound nodeId)
    | Some node ->
        match readSlot (probeReader ctx) node slot with
        | Some result -> Ok result
        | None -> Error(slotNotFound node nodeId slot)

// ─── getRenderedDom ────────────────────────────────────────────────────────

/// `fuaran.getRenderedDom(nodeId)` — returns the geometry tree rooted at the
/// addressed node. Child geometry mirrors the typed-tree children; each
/// node's `Geometry` is whatever `IGeometryProbe` returned for it (None
/// under the default probe). The structural tree is always populated;
/// geometry data is opportunistic.
let rec private geometryFor (ctx: IntrospectionContext) (node: Node<'Msg>) : GeometryTree =
    let children =
        match getChildren node.Kind with
        | None -> []
        | Some kids -> kids |> List.map (geometryFor ctx)

    // `Node.Id` is a bare string since the swap; the geometry tree + probe
    // keep the `NodeId` boundary type — wrap at the seam.
    { Id = NodeId node.Id
      Kind = kindName node.Kind
      Geometry = ctx.Geometry.TryGetGeometry(NodeId node.Id)
      Children = children }

let getRenderedDom
    (ctx: IntrospectionContext)
    (root: Node<'Msg>)
    (nodeId: NodeId)
    : Result<GeometryTree, IntrospectError> =
    match findNode nodeId root with
    | None -> Error(nodeNotFound nodeId)
    | Some node -> Ok(geometryFor ctx node)

// ─── getRuntimeErrors ──────────────────────────────────────────────────────

/// `fuaran.getRuntimeErrors(sinceTurn?)` — drain the runtime-error sink. The
/// orchestrator passes `None` at session start (every entry) or a turn
/// watermark on subsequent iterations (strictly-newer entries; entries
/// with `TurnId = None` are filtered out when sinceTurn is `Some _`).
let getRuntimeErrors (ctx: IntrospectionContext) (sinceTurn: int option) : ErrorEntry list = ctx.Errors.Drain sinceTurn

// ─── Convenience: record one error ─────────────────────────────────────────

/// Helper for diagnostics-side writers — increments a small entry-id
/// counter via the sink's `Cleared` flag is left to the sink's own
/// implementation. Callers needing strict monotonic ids supply their own
/// id generator; this helper uses a Guid-fragment per entry which is
/// stable per invocation but not globally ordered.
let recordError
    (ctx: IntrospectionContext)
    (code: string)
    (message: string)
    (nodeId: NodeId option)
    (turnId: int option)
    : unit =
    let id =
        // Fable-compatible short id — same shape Renderer.Render's
        // correlationId helper uses. Not used for ordering; the
        // orchestrator orders by Drain order + TurnId.
        System.Guid.NewGuid().ToString("N").Substring(0, 12)

    let entry =
        { Id = sprintf "err-%s" id
          TurnId = turnId
          Code = code
          Message = message
          NodeId = nodeId
          RecordedAt = ctx.Clock.Now() }

    ctx.Errors.Record entry

// ─── Binding checks into the runtime-error sink (Phase 1889) ──────────────
//
// A chart or grid whose column reference its own source provably cannot
// satisfy renders blank; the pre-emit rules (FUARAN086 / 087 / 097 / 114) refuse
// it. This puts the same findings where the closed loop already looks —
// `getRuntimeErrors` — located by JSONPath and carrying the schema the source
// DOES produce, so a model repairs the binding by name rather than guessing
// which slot, or which column, was meant. It records only findings: a reader
// graded unchecked is not an error and is not recorded.

/// The produced schema as one line — `region:string, total:float, n:?` — with
/// `?` for a column whose type is data-dependent.
let private producedLine (columns: Fuaran.UI.PreEmitValidate.ProducedColumn list) : string =
    match columns with
    | [] -> "(no columns)"
    | cols ->
        cols
        |> List.map (fun c -> c.Name + ":" + (c.Type |> Option.defaultValue "?"))
        |> String.concat ", "

/// Record every binding-check finding for `root` into the context's error
/// sink, and return how many were recorded. Each entry's `Code` is the finding's
/// FUARAN code, its `NodeId` the reader, and its `Message` the finding's own
/// message followed by the JSONPath of the offending slot and the produced
/// schema.
let recordBindingChecks (ctx: IntrospectionContext) (root: Node<'Msg>) (turnId: int option) : int =
    let checks = Fuaran.UI.PreEmitValidate.bindingChecks root

    for check in checks do
        for d in check.Diagnostics do
            recordError
                ctx
                d.Code
                (sprintf "%s — at %s; the source produces: %s" d.Message d.Path (producedLine check.Produced))
                (Some(NodeId check.NodeId))
                turnId

    checks |> List.sumBy (fun c -> List.length c.Diagnostics)

// ─── formFromSchema (Phase 1816) ───────────────────────────────────────────
//
// The one tool in this module that AUTHORS rather than observes: a model
// holding a JSON Schema (a tool's input schema, a request body) asks for the
// form instead of transcribing it. It is `SchemaForm.deriveWire` and nothing
// else, so it returns exactly the bytes `fuaran scaffold form --schema <file>`
// prints for the same schema under the same options — the tier's derivation is
// the single source, and neither front end re-implements a row of the table.

/// The tool's name, as a model calls it.
[<Literal>]
let FormFromSchemaToolName = "fuaran.formFromSchema"

/// The tool's one-sentence description, for a tool listing.
let formFromSchemaDescription =
    "Derive a Fuaran Form node from a JSON Schema object (string, number, integer, boolean, "
    + "enum, array-of-enum and one nested object level). Returns the canonical wire JSON of the "
    + "Form, or a refusal list naming each unsupported construct by its schema path."

/// The tool's input schema: `schema` (required, the JSON Schema object), and
/// the optional `formId` / `submitLabel` the derived node carries.
let formFromSchemaInputSchema: Fuaran.Core.JVal =
    Fuaran.Core.JObj
        [ "type", Fuaran.Core.JStr "object"
          "required", Fuaran.Core.JArr [ Fuaran.Core.JStr "schema" ]
          "properties",
          Fuaran.Core.JObj
              [ "schema",
                Fuaran.Core.JObj
                    [ "type", Fuaran.Core.JStr "object"
                      "description", Fuaran.Core.JStr "The JSON Schema to derive the form from." ]
                "formId",
                Fuaran.Core.JObj
                    [ "type", Fuaran.Core.JStr "string"
                      "description", Fuaran.Core.JStr "The Form node's id (default \"schema-form\")." ]
                "submitLabel",
                Fuaran.Core.JObj
                    [ "type", Fuaran.Core.JStr "string"
                      "description", Fuaran.Core.JStr "The submit button's label (default \"Submit\")." ] ]
          "additionalProperties", Fuaran.Core.JBool false ]

/// The refusal envelope a JSON-argument tool answers with:
/// `{"refusals":[{"code","message","path"}]}`.
let private refusalEnvelope (code: string) (path: string) (message: string) : string =
    Fuaran.Core.Canonical.write
        Fuaran.Core.Rendering.CrossHost
        (Fuaran.Core.JObj
            [ "refusals",
              Fuaran.Core.JArr
                  [ Fuaran.Core.JObj
                        [ "code", Fuaran.Core.JStr code
                          "message", Fuaran.Core.JStr message
                          "path", Fuaran.Core.JStr path ] ] ])

/// `fuaran.formFromSchema(schema, formId?, submitLabel?)`. `Ok` is the Form's
/// canonical wire JSON; `Error` is the refusal envelope
/// (`{"refusals":[{"code","message","path"}]}`) — the derivation's refusals,
/// or one `invalid-arguments` entry when the call's own arguments are wrong.
/// Pure and deterministic, like every tool here.
let formFromSchema (args: Fuaran.Core.JVal) : Result<string, string> =
    let members =
        match args with
        | Fuaran.Core.JObj ms -> Some ms
        | _ -> None

    let find name =
        members |> Option.bind (List.tryFind (fun (k, _) -> k = name)) |> Option.map snd

    let unknown =
        members
        |> Option.defaultValue []
        |> List.map fst
        |> List.filter (fun k -> k <> "schema" && k <> "formId" && k <> "submitLabel")

    match members, find "schema", find "formId", find "submitLabel" with
    | None, _, _, _ -> Error(refusalEnvelope "invalid-arguments" "" "the arguments are not an object")
    | _ when not unknown.IsEmpty -> Error(refusalEnvelope "invalid-arguments" ("/" + unknown.Head) "unknown argument")
    | _, None, _, _ -> Error(refusalEnvelope "invalid-arguments" "/schema" "the schema argument is required")
    | _, _, Some formId, _ when
        (match formId with
         | Fuaran.Core.JStr s -> s = ""
         | _ -> true)
        ->
        Error(refusalEnvelope "invalid-arguments" "/formId" "formId must be a non-empty string")
    | _, _, _, Some label when
        (match label with
         | Fuaran.Core.JStr s -> s = ""
         | _ -> true)
        ->
        Error(refusalEnvelope "invalid-arguments" "/submitLabel" "submitLabel must be a non-empty string")
    | _, Some schema, formId, label ->
        let defaults = Fuaran.UI.SchemaForm.SchemaFormOptions.defaults<obj>

        let options =
            { defaults with
                FormId =
                    match formId with
                    | Some(Fuaran.Core.JStr s) -> s
                    | _ -> defaults.FormId
                SubmitLabel =
                    match label with
                    | Some(Fuaran.Core.JStr s) -> TextSource.Literal s
                    | _ -> defaults.SubmitLabel }

        Fuaran.UI.SchemaForm.deriveWire options schema

// ─── getDerivationTrace (Phase 2749) ──────────────────────────────────────
//
// Beside `getBindingValue`, and over the same slot table: where that tool says
// WHAT a slot resolved to, this one says HOW, for a slot bound through a
// pipeline. It is `BindingResolver.derivationTrace` over the context's sources,
// so the trace's last table is the value the slot shows, and a binding with no
// pipeline is refused with where its value comes from instead.

/// The tool's name, as a model calls it.
[<Literal>]
let DerivationTraceToolName = "fuaran.getDerivationTrace"

/// The tool's description, for a tool listing.
let derivationTraceDescription =
    "Explain how a bound value was computed. For a slot bound through a pipeline (a Binding.Transform "
    + "or a Binding.Expr), returns each step's verb, its canonical wire form, whether it ran (a filter "
    + "reading an unbound param is pruned), the output schema the static walk derives for it (an open "
    + "schema carries the walk's reason), and, when `rows` is given, the table after each step, at most "
    + "that many rows. A slot whose binding carries no pipeline is refused with where its value comes from."

/// The tool's input schema: the node `id` and binding `slot` (both required, as
/// for `getBindingValue`), and the optional `rows` bound on each step's table.
let derivationTraceInputSchema: Fuaran.Core.JVal =
    Fuaran.Core.JObj
        [ "type", Fuaran.Core.JStr "object"
          "required", Fuaran.Core.JArr [ Fuaran.Core.JStr "id"; Fuaran.Core.JStr "slot" ]
          "properties",
          Fuaran.Core.JObj
              [ "id",
                Fuaran.Core.JObj
                    [ "type", Fuaran.Core.JStr "string"
                      "description", Fuaran.Core.JStr "The NodeId owning the binding." ]
                "slot",
                Fuaran.Core.JObj
                    [ "type", Fuaran.Core.JStr "string"
                      "description",
                      Fuaran.Core.JStr
                          "The binding slot on that node's kind, e.g. \"Value\" on a Metric or \"Source\" on a DataGrid." ]
                "rows",
                Fuaran.Core.JObj
                    [ "type", Fuaran.Core.JStr "integer"
                      "minimum", Fuaran.Core.JInt 0
                      "description",
                      Fuaran.Core.JStr
                          "Return the table after each step, at most this many rows of it. Omit for the schema alone, which evaluates nothing." ] ]
          "additionalProperties", Fuaran.Core.JBool false ]

/// `fuaran.getDerivationTrace(nodeId, slot, rows?)`, typed. The outer `Error`
/// is the addressing (`NodeNotFound`, `SlotNotFound`), exactly as for
/// `getBindingValue`; the inner `Result` is the trace or the reason there is
/// none.
let getDerivationTrace
    (ctx: IntrospectionContext)
    (root: Node<'Msg>)
    (nodeId: NodeId)
    (slot: string)
    (rows: int option)
    : Result<Result<Fuaran.UI.Derivation.DerivationTrace, Fuaran.UI.Derivation.DerivationRefusal>, IntrospectError> =
    match findNode nodeId root with
    | None -> Error(nodeNotFound nodeId)
    | Some node ->
        let reader =
            { new SlotReader<Result<Fuaran.UI.Derivation.DerivationTrace, Fuaran.UI.Derivation.DerivationRefusal>> with
                member _.General<'T>(binding: Binding<'T>) =
                    Fuaran.UI.Renderer.BindingResolver.derivationTrace rows ctx.Sources binding

                member _.Scalar binding =
                    Fuaran.UI.Renderer.BindingResolver.derivationTrace rows ctx.Sources binding

                member _.Absent() =
                    Error Fuaran.UI.Derivation.DerivationRefusal.Absent }

        match readSlot reader node slot with
        | Some traced -> Ok traced
        | None -> Error(slotNotFound node nodeId slot)

/// `fuaran.getDerivationTrace` as a tool call: `args` per
/// `derivationTraceInputSchema`. `Ok` is the trace's canonical JSON
/// (`Derivation.toJson`); `Error` is the refusal envelope, one entry coded
/// `invalid-arguments`, `node-not-found`, `slot-not-found`, `no-pipeline`,
/// `absent` or `unresolved`, whose message is the didactic sentence.
let derivationTrace (ctx: IntrospectionContext) (root: Node<'Msg>) (args: Fuaran.Core.JVal) : Result<string, string> =
    let members =
        match args with
        | Fuaran.Core.JObj ms -> Some ms
        | _ -> None

    let find name =
        members |> Option.bind (List.tryFind (fun (k, _) -> k = name)) |> Option.map snd

    let unknown =
        members
        |> Option.defaultValue []
        |> List.map fst
        |> List.filter (fun k -> k <> "id" && k <> "slot" && k <> "rows")

    let text name =
        match find name with
        | Some(Fuaran.Core.JStr s) when s <> "" -> Some s
        | _ -> None

    match members, text "id", text "slot", find "rows" with
    | None, _, _, _ -> Error(refusalEnvelope "invalid-arguments" "" "the arguments are not an object")
    | _ when not unknown.IsEmpty -> Error(refusalEnvelope "invalid-arguments" ("/" + unknown.Head) "unknown argument")
    | _, None, _, _ -> Error(refusalEnvelope "invalid-arguments" "/id" "id must be a non-empty string")
    | _, _, None, _ -> Error(refusalEnvelope "invalid-arguments" "/slot" "slot must be a non-empty string")
    | _, _, _, Some rows when
        (match rows with
         | Fuaran.Core.JInt n -> n < 0
         | _ -> true)
        ->
        Error(refusalEnvelope "invalid-arguments" "/rows" "rows must be a non-negative integer")
    | _, Some id, Some slot, rows ->
        let rows =
            match rows with
            | Some(Fuaran.Core.JInt n) -> Some n
            | _ -> None

        match getDerivationTrace ctx root (NodeId id) slot rows with
        | Error e ->
            let code =
                match e.Code with
                | IntrospectErrorCode.NodeNotFound -> "node-not-found"
                | _ -> "slot-not-found"

            Error(refusalEnvelope code "/id" e.Message)
        | Ok(Error refusal) ->
            let code =
                match refusal with
                | Fuaran.UI.Derivation.DerivationRefusal.NoPipeline _ -> "no-pipeline"
                | Fuaran.UI.Derivation.DerivationRefusal.Absent -> "absent"
                | Fuaran.UI.Derivation.DerivationRefusal.Unresolved _ -> "unresolved"

            Error(refusalEnvelope code "/slot" (Fuaran.UI.Derivation.DerivationRefusal.describe refusal))
        | Ok(Ok trace) -> Ok(Fuaran.UI.Derivation.encode trace)

// ─── Chart legibility (Phase 3124) ─────────────────────────────────────────
//
// The other tools read what a rendered tree holds. This one answers a question
// an author asks BEFORE there is a page to look at: whether a chart it is about
// to emit can be read. The answer is the chart lowering's own
// (`Fuaran.UI.Charts.tryLowerWithDiagnostics`, D88), so it needs no renderer, no
// browser and no picture.

/// What drawing `spec` over `rows` costs its reader: labels turned, cut short or
/// left out, a legend moved or clipped, a squeezed plot, marks drawn on each
/// other. `Findings` holds each breached threshold as a stable code with the
/// value measured and the threshold, in a fixed order, and is empty for a chart
/// with nothing to repair. A chart past the default cost caps is refused, as
/// drawing it would be. `Charts.ChartLayoutDiagnostics.encode` is the answer as
/// JSON; a host with its own style or caps asks `Charts.tryLowerWithDiagnostics`.
let chartLegibility
    (spec: ChartSpec<'Msg>)
    (rows: Row seq)
    : Result<Fuaran.UI.Charts.ChartLayoutDiagnostics, Fuaran.UI.Charts.ChartRefusal> =
    Fuaran.UI.Charts.tryLowerWithDiagnostics
        Fuaran.UI.Charts.ChartLimits.defaults
        Fuaran.UI.Charts.ChartStyle.defaults
        spec
        rows
    |> Result.map snd

// ─── getPageDocument (Phase 2554) ──────────────────────────────────────────
//
// Introspects a mounted `PageDocument`: its request map (key, kind, canonical
// payload, parameter dependencies), inverted parameter dependents map,
// derived demanded document, and verification state. Never returns resolved
// query rows.

/// The tool's name, as a model calls it.
[<Literal>]
let PageDocumentToolName = "fuaran.getPageDocument"

/// The tool's description, for a tool listing.
let pageDocumentDescription =
    "Inspect the mounted stored page document: returns its request map (key, kind, canonical payload), "
    + "inverted parameter dependents map, derived demanded document, and signature verification state. "
    + "Never returns resolved query rows."

let private pageDocumentIncludeKeys =
    [ "requests"; "parameterDependents"; "demanded"; "verification" ]

/// The tool's input schema: optional `include` array filtering the four
/// top-level sections (`requests`, `parameterDependents`, `demanded`,
/// `verification`); default-deny by shape (`additionalProperties: false`).
let pageDocumentInputSchema: Fuaran.Core.JVal =
    Fuaran.Core.JObj
        [ "type", Fuaran.Core.JStr "object"
          "required", Fuaran.Core.JArr []
          "properties",
          Fuaran.Core.JObj
              [ "include",
                Fuaran.Core.JObj
                    [ "type", Fuaran.Core.JStr "array"
                      "items",
                      Fuaran.Core.JObj
                          [ "type", Fuaran.Core.JStr "string"
                            "enum", Fuaran.Core.JArr(pageDocumentIncludeKeys |> List.map Fuaran.Core.JStr) ]
                      "description",
                      Fuaran.Core.JStr
                          "Which sections to return (`requests`, `parameterDependents`, `demanded`, `verification`). Omit or pass [] for all." ] ]
          "additionalProperties", Fuaran.Core.JBool false ]

let private describePageRefusal (refusal: Fuaran.UI.PageRefusal) : string =
    match refusal with
    | Fuaran.UI.PageRefusal.Malformed e -> sprintf "%A: %s" e.Code e.Message
    | Fuaran.UI.PageRefusal.Unbound defects ->
        defects
        |> List.map (function
            | Fuaran.UI.PageDocumentDefect.DanglingRequestKey(nodeId, key) ->
                sprintf "dangling query '%s' on node '%s'" key nodeId
            | Fuaran.UI.PageDocumentDefect.UnnamedRequest key -> sprintf "unnamed request '%s'" key)
        |> String.concat "; "

let private describeVerifyRefusal (refusal: Fuaran.UI.PageVerifyRefusal) : string =
    match refusal with
    | Fuaran.UI.PageVerifyRefusal.NoKey -> "no verification key supplied"
    | Fuaran.UI.PageVerifyRefusal.ForeignKey(expected, actual) ->
        sprintf "key id '%s' does not match signed key '%s'" actual expected
    | Fuaran.UI.PageVerifyRefusal.InvalidDocument r -> describePageRefusal r
    | Fuaran.UI.PageVerifyRefusal.PageRulesBroken defects ->
        defects
        |> List.map (fun d ->
            let code, _, msg = Fuaran.UI.PreEmitValidate.describe d
            sprintf "%s: %s" code msg)
        |> String.concat "; "
    | Fuaran.UI.PageVerifyRefusal.Drift _ -> "recomputed demanded document differs from signed demanded document"
    | Fuaran.UI.PageVerifyRefusal.BadSignature(carriedTree, recomputedTree, carriedReq, recomputedReq) ->
        if carriedTree <> recomputedTree || carriedReq <> recomputedReq then
            "document hashes differ from signed record"
        else
            "signature verification failed"

/// Project a host's `SignedPage.verify` outcome (or `None` when unsigned /
/// unverified) onto `PageVerificationState`.
let verificationStateOf
    (verification: Result<Fuaran.UI.VerifiedPage, Fuaran.UI.PageVerifyRefusal> option)
    : PageVerificationState =
    match verification with
    | None -> PageVerificationState.Unverified
    | Some(Ok verified) -> PageVerificationState.Verified(verified.KeyId, verified.TreeHash, verified.RequestsHash)
    | Some(Error refusal) ->
        PageVerificationState.Refused(Fuaran.UI.SignedPage.refusalName refusal, describeVerifyRefusal refusal)

/// `fuaran.getPageDocument` (typed). Computes the demanded document via
/// `DemandedPage.ofDocument`, collects the request map and `parameterDependents`,
/// and attaches the verification state. Never reads or returns query rows.
let getPageDocument
    (doc: Fuaran.UI.PageDocument)
    (verification: PageVerificationState)
    : Result<PageDocumentIntrospection, Fuaran.UI.PageRefusal> =
    Fuaran.UI.DemandedPage.ofDocument doc
    |> Result.map (fun demanded ->
        let requests =
            doc.Requests
            |> Map.toList
            |> List.map (fun (key, req) ->
                { Key = key
                  Kind = req.Kind
                  Payload = req.Payload
                  DependsOn = req.DependsOn })

        { Requests = requests
          ParameterDependents = Fuaran.UI.PageDocument.parameterDependents doc
          Demanded = demanded
          Verification = verification })

/// Encode a `PageDocumentIntrospection` snapshot as canonical JSON, filtered
/// to `includeKeys` (empty list includes all four sections).
let encodePageDocument (includeKeys: string list) (snapshot: PageDocumentIntrospection) : string =
    let wanted key =
        List.isEmpty includeKeys || List.contains key includeKeys

    let requestsJson () =
        snapshot.Requests
        |> List.map (fun r ->
            r.Key,
            Fuaran.Core.JObj
                [ "kind", Fuaran.Core.JStr r.Kind
                  "payload", r.Payload
                  "dependsOn", Fuaran.Core.JArr(r.DependsOn |> List.map Fuaran.Core.JStr) ])
        |> Fuaran.Core.JObj

    let dependentsJson () =
        snapshot.ParameterDependents
        |> Map.toList
        |> List.map (fun (param, keys) -> param, keys |> Set.toList |> List.map Fuaran.Core.JStr |> Fuaran.Core.JArr)
        |> Fuaran.Core.JObj

    let verificationJson () =
        match snapshot.Verification with
        | PageVerificationState.Unverified -> Fuaran.Core.JObj [ "status", Fuaran.Core.JStr "unverified" ]
        | PageVerificationState.Verified(keyId, treeHash, requestsHash) ->
            Fuaran.Core.JObj
                [ "status", Fuaran.Core.JStr "verified"
                  "keyId", Fuaran.Core.JStr keyId
                  "treeHash", Fuaran.Core.JStr treeHash
                  "requestsHash", Fuaran.Core.JStr requestsHash ]
        | PageVerificationState.Refused(code, detail) ->
            Fuaran.Core.JObj
                [ "status", Fuaran.Core.JStr "refused"
                  "code", Fuaran.Core.JStr code
                  "detail", Fuaran.Core.JStr detail ]

    let fields =
        [ if wanted "requests" then
              "requests", requestsJson ()
          if wanted "parameterDependents" then
              "parameterDependents", dependentsJson ()
          if wanted "demanded" then
              "demanded", Fuaran.UI.DemandedPage.toJson snapshot.Demanded
          if wanted "verification" then
              "verification", verificationJson () ]

    Fuaran.Core.Canonical.write Fuaran.Core.Rendering.CrossHost (Fuaran.Core.JObj fields)

/// `fuaran.getPageDocument` as a tool call: `args` per `pageDocumentInputSchema`.
/// Default-deny by shape (FGP 3): non-object arguments, unknown properties, or
/// unknown `include` keys are refused with `invalid-arguments`.
let pageDocument
    (doc: Fuaran.UI.PageDocument)
    (verification: PageVerificationState)
    (args: Fuaran.Core.JVal)
    : Result<string, string> =
    let members =
        match args with
        | Fuaran.Core.JObj ms -> Some ms
        | _ -> None

    let find name =
        members |> Option.bind (List.tryFind (fun (k, _) -> k = name)) |> Option.map snd

    let unknown =
        members
        |> Option.defaultValue []
        |> List.map fst
        |> List.filter (fun k -> k <> "include")

    let parseInclude (value: Fuaran.Core.JVal option) : Result<string list, string> =
        match value with
        | None -> Ok []
        | Some(Fuaran.Core.JArr items) ->
            let rec loop acc remaining =
                match remaining with
                | [] -> Ok(List.rev acc)
                | Fuaran.Core.JStr s :: rest when List.contains s pageDocumentIncludeKeys -> loop (s :: acc) rest
                | Fuaran.Core.JStr s :: _ ->
                    Error(refusalEnvelope "invalid-arguments" "/include" (sprintf "unknown include key '%s'" s))
                | _ -> Error(refusalEnvelope "invalid-arguments" "/include" "include entries must be strings")

            loop [] items
        | Some _ -> Error(refusalEnvelope "invalid-arguments" "/include" "include must be an array of strings")

    match members with
    | None -> Error(refusalEnvelope "invalid-arguments" "" "the arguments are not an object")
    | Some _ when not unknown.IsEmpty ->
        Error(refusalEnvelope "invalid-arguments" ("/" + unknown.Head) "unknown argument")
    | Some _ ->
        match parseInclude (find "include") with
        | Error e -> Error e
        | Ok includeKeys ->
            match getPageDocument doc verification with
            | Error refusal -> Error(refusalEnvelope "invalid-page-document" "" (describePageRefusal refusal))
            | Ok snapshot -> Ok(encodePageDocument includeKeys snapshot)
