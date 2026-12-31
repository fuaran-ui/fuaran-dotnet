Imports System.Linq
Imports System.Xml.Linq
Imports Csharp = Fuaran.UI.CSharp

' Phase 311 — the Input kinds (Button ships in the foundation). Form fields, filter
' chips, and select options are authored as child elements.
Friend Module InputMapping

    Friend Sub Register(d As Dictionary(Of String, Func(Of XElement, Csharp.FuaranNode)))

        d("Form") = Function(el) Csharp.Fuaran.Form(
            New Csharp.FormOptions With {
                .Id = Attr(el, "id"),
                .Fields = ReadFields(el),
                .SubmitLabel = If(HasAttr(el, "submit-label"), AsText(Attr(el, "submit-label")), CType("Submit", Csharp.Text))})

        ' Phase 1646 — `value` reads as a BINDING, so `<Select value="$state.tier">`
        ' authors the writable slot that makes a handler-less select live, exactly as
        ' `<Disclosure open="$state.panelOpen">` and the grid's own source already do.
        ' The facade slot was a bare string until now, which is why this one control
        ' was left out of Phase 1154's `$state.<key>` spelling: the dialect had the
        ' vocabulary and the veneer had nowhere to put it.
        '
        ' One reinterpretation rides with it, and it is the same one 1154 recorded for
        ' the slots it reached: a literal beginning with `$` was previously an opening
        ' selection spelled with a dollar sign, and is now a query. That is what `$`
        ' means at every other bound attribute in this dialect, and a select whose
        ' option values begin with `$` was already unable to bind.
        d("Select") = Function(el) Csharp.Fuaran.Select(
            New Csharp.SelectOptions With {
                .Id = Attr(el, "id"),
                .Label = AsText(Attr(el, "label")),
                .Options = ReadOptions(el),
                .Value = OptStrBinding(el, "value"),
                .Placeholder = OptText(el, "placeholder")})

        d("MultiSelect") = Function(el) Csharp.Fuaran.MultiSelect(
            New Csharp.MultiSelectOptions With {
                .Id = Attr(el, "id"),
                .Label = AsText(Attr(el, "label")),
                .Options = ReadOptions(el),
                .Values = PipeList(Attr(el, "values"))})

        d("Filters") = Function(el) Csharp.Fuaran.Filters(
            New Csharp.FiltersOptions With {.Id = Attr(el, "id"), .Filters = ReadFilters(el)})

        ' Phase 1115 — `drop-target` / `accept-paste` spell the wire's ingress
        ' declarations, read through the existing AttrBool whose absent-is-false
        ' default already matches the wire's omit-at-false.
        '
        ' Phase 1116 — `capture` names the recording device, read through OptEnum
        ' rather than AsEnum: the spec field is itself optional, absence is the
        ' ordinary picker rather than a device, and an unrecognised device name is
        ' an authoring error here exactly as it is a decode refusal on the wire.
        '
        ' Phase 1117 — `destination` names the host-registered upload sink slot.
        ' Read through the plain Attr, whose absent-is-Nothing already matches the
        ' wire's absent-is-client-only; a name is what the host registered, and a
        ' URL written here is refused by the host as an unregistered id like any
        ' other unknown string.
        '
        ' Phase 1548 — `max-bytes` / `max-files` spell the two declared ceilings,
        ' read through OptIntAttr rather than AttrInt: both spec fields are
        ' themselves optional, and absence means "this document declares no
        ' ceiling" rather than a numeric default, so inventing one here would
        ' erase the distinction the wire is carrying. The positivity floor is the
        ' wire's decode rule and is not re-stated here; a non-positive value
        ' written in the XML reaches it unchanged.
        d("FileUpload") = Function(el) Csharp.Fuaran.FileUpload(
            New Csharp.FileUploadOptions With {
                .Id = Attr(el, "id"),
                .Label = AsText(Attr(el, "label")),
                .Accept = PipeList(Attr(el, "accept")),
                .Multiple = AttrBool(el, "multiple"),
                .DropTarget = AttrBool(el, "drop-target"),
                .AcceptPaste = AttrBool(el, "accept-paste"),
                .Capture = OptEnum(Of Csharp.CaptureSource)(el, "capture"),
                .Destination = Attr(el, "destination"),
                .MaxBytes = OptIntAttr(el, "max-bytes"),
                .MaxFiles = OptIntAttr(el, "max-files")})
    End Sub

    Private Function ReadFields(el As XElement) As IEnumerable(Of Csharp.FormField)
        Return ChildElements(el, "Field").Select(AddressOf ReadField).ToList()
    End Function

    ''' Phase 864's declared field rule, surfaced here by Phase 873. The rule is the
    ''' language's answer to restating the constraint as help text — which is what
    ''' every sighted emission did — so an XML author gets the same slot the wire has.
    Private Function ReadField(f As XElement) As Csharp.FormField
        Dim id = Attr(f, "id")
        Dim label = AsText(Attr(f, "label"))
        Dim required = AttrBool(f, "required")
        Dim help = OptText(f, "help")
        Dim rule = ReadFieldRule(f)
        Dim disabled = OptBoolBinding(f, "disabled")
        Dim field As Csharp.FormField
        Select Case Attr(f, "kind", "text").ToLowerInvariant()
            Case "number"
                field = Csharp.FormField.Number(id, label, AttrDouble(f, "initial", 0.0), required, help, rule)
            Case "checkbox"
                field = Csharp.FormField.Checkbox(id, label, AttrBool(f, "initial"), required, help, rule)
            Case "textarea"
                field = Csharp.FormField.TextArea(id, label, AttrInt(f, "rows", 4), OptStr(f, "initial"), required, help, rule)
            Case "choice"
                field = Csharp.FormField.Choice(id, label, OptStr(f, "selected"), ReadOptions(f), required, help, rule)
            ' Phase 1113 — the typeahead field. `allowFreeText` defaults to False, so
            ' the shortest spelling is the constrained one, exactly as on the wire.
            Case "combobox"
                field = Csharp.FormField.Combobox(id, label, OptStr(f, "selected"), ReadOptions(f), AttrBool(f, "allowFreeText"), required, help, rule)
            ' Phase 1130 — the star scale. `max` defaults to 5 and `allowHalf` to
            ' False, so the shortest spelling is the conventional whole-star control.
            Case "rating"
                field = Csharp.FormField.Rating(id, label, AttrDouble(f, "initial", 0.0), AttrInt(f, "max", 5), AttrBool(f, "allowHalf"), required, help, rule)
            ' Phase 1130 — the colour picker. The initial value is `#rrggbb`; the
            ' unset default is black, which is what a native colour input reports.
            Case "color"
                field = Csharp.FormField.Color(id, label, If(HasAttr(f, "initial"), Attr(f, "initial"), "#000000"), required, help, rule)
            ' Phase 1121 — the multi-token input. `initial` carries the tokens
            ' COMMA-SEPARATED, which is the same projection the SSR floor uses;
            ' the dialect has no list literal, and a repeated child element would
            ' have collided with <Option>. `allowFreeText` defaults to True here
            ' — the opposite of `combobox` — so the shortest spelling is the
            ' plain open token box, which is the commonest one.
            Case "tokens"
                Dim tokens = If(HasAttr(f, "initial"),
                                Attr(f, "initial").Split(","c).Select(Function(t) t.Trim()).Where(Function(t) t <> "").ToList(),
                                New List(Of String)())
                ' No <Option> children means NO suggestion source, which is a
                ' different fact from an empty one: the renderer emits combobox
                ' ARIA only where a source was declared.
                Dim opts = ReadOptions(f)
                field = Csharp.FormField.Tokens(id, label, tokens, If(opts.Any(), opts, Nothing), AttrBool(f, "allowFreeText", True), required, help, rule)
            Case "slider"
                field = Csharp.FormField.Slider(id, label, AttrDouble(f, "min", 0.0), AttrDouble(f, "max", 100.0), AttrDouble(f, "initial", 0.0), OptDoubleAttr(f, "step"), OptStr(f, "unit"), required, help, rule)
            Case Else
                field = Csharp.FormField.Text(id, label, If(HasAttr(f, "initial"), Attr(f, "initial"), ""), required, help, rule)
        End Select
        If disabled IsNot Nothing Then
            field = field.WithDisabled(disabled)
        End If
        Return field
    End Function

    Private Function ReadFilters(el As XElement) As IEnumerable(Of Csharp.Filter)
        Return ChildElements(el, "Filter").Select(AddressOf ReadFilter).ToList()
    End Function

    Private Function ReadFilter(f As XElement) As Csharp.Filter
        Dim name = Attr(f, "name")
        Dim label = AsText(Attr(f, "label"))
        Dim disabled = OptBoolBinding(f, "disabled")
        Dim chip As Csharp.Filter
        Select Case Attr(f, "kind", "text").ToLowerInvariant()
            Case "choice"
                chip = Csharp.Filter.Choice(name, label, ReadOptions(f))
            Case "combobox"
                chip = Csharp.Filter.Combobox(name, label, ReadOptions(f), AttrBool(f, "allowFreeText"))
            Case "rating"
                chip = Csharp.Filter.Rating(name, label, AttrInt(f, "max", 5), AttrBool(f, "allowHalf"))
            Case "color"
                chip = Csharp.Filter.Color(name, label)
            Case "tokens"
                Dim opts = ReadOptions(f)
                chip = Csharp.Filter.Tokens(name, label, If(opts.Any(), opts, Nothing), AttrBool(f, "allowFreeText", True))
            Case "slider"
                chip = Csharp.Filter.Slider(name, label, AttrDouble(f, "min", 0.0), AttrDouble(f, "max", 100.0), OptDoubleAttr(f, "step"), OptStr(f, "unit"))
            Case Else
                chip = Csharp.Filter.Text(name, label)
        End Select
        If disabled IsNot Nothing Then
            chip = chip.WithDisabled(disabled)
        End If
        Return chip
    End Function

End Module
