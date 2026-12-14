Imports System.Globalization
Imports System.Linq
Imports System.Xml.Linq
Imports Csharp = Fuaran.UI.CSharp

' Attribute + value reading helpers shared by every element mapping. These define
' the XML authoring conventions:
'
'   * a scalar attribute is a literal; a value prefixed "$" is a bound query
'     (source="$revenue" -> Binding.Query), so authored data flows without a helper;
'   * a value prefixed "$state." is a WRITABLE state slot
'     (open="$state.panelOpen" -> Binding.State), so a control the author leaves
'     handler-free takes the write-back default and is live with no host code;
'   * text slots read a string literal, a "$"-bound query, or a "$state." slot;
'   * the format-* family (format-currency / format-number / format-percent /
'     format-date-time) maps to the bounded CellFormat vocabulary;
'   * enums parse by declared NAME only (case-insensitive) to the C# facade enums;
'     a number, a comma-joined list or an undeclared name is refused (Phase 1930).
'
' All conversions route through the Wave 45 C# facade value types (Text / Binding /
' CellFormat), so no FSharp.Core type is ever named here.
Friend Module Attributes

    ''' <summary>The raw attribute value, or <paramref name="dflt"/> when absent.</summary>
    Friend Function Attr(el As XElement, name As String, Optional dflt As String = Nothing) As String
        Dim a = el.Attribute(name)
        Return If(a IsNot Nothing, a.Value, dflt)
    End Function

    Friend Function HasAttr(el As XElement, name As String) As Boolean
        Return el.Attribute(name) IsNot Nothing
    End Function

    ''' <summary>
    ''' The declared state key for a <c>"$state.&lt;key&gt;"</c> attribute value, or Nothing
    ''' when the value is not the state spelling (a literal, or a <c>"$name"</c> query).
    ''' A malformed spelling — the prefix carrying no key — is an authoring error raised in
    ''' the same shape as every other bad attribute value in this module.
    ''' </summary>
    ''' <remarks>
    ''' Every reader below tests this BEFORE the <c>"$"</c> query test, because the state
    ''' spelling is itself <c>"$"</c>-prefixed. The order is the whole discriminator.
    ''' </remarks>
    Friend Function StateKey(value As String) As String
        If Not FuaranXml.IsStateBinding(value) Then Return Nothing
        Dim key = FuaranXml.StateBindingKey(value)
        If key Is Nothing Then
            Throw New FuaranXmlException(
                $"'{value}' names no state key — the writable-state spelling is ""$state.<key>"" " &
                "(e.g. open=""$state.panelOpen""). A bare ""$name"" is a host-fed query binding.")
        End If
        Return key
    End Function

    ''' <summary>A text source — a literal, a "$name" bound query, or a "$state.name" slot.</summary>
    Friend Function AsText(value As String) As Csharp.Text
        If value Is Nothing Then Return CType("", Csharp.Text)
        Dim key = StateKey(value)
        If key IsNot Nothing Then
            Return CType(Csharp.Binding.State(Of String)(key), Csharp.Text)
        End If
        If value.StartsWith("$", StringComparison.Ordinal) Then
            Return CType(Csharp.Binding.Query(Of String)(value.Substring(1)), Csharp.Text)
        End If
        Return CType(value, Csharp.Text)
    End Function

    ''' <summary>An optional text source — Nothing when the attribute is absent.</summary>
    Friend Function OptText(el As XElement, name As String) As Csharp.Text?
        If Not HasAttr(el, name) Then Return Nothing
        Return AsText(Attr(el, name))
    End Function

    ''' <summary>A double binding — a static literal, a "$name" query, or a "$state.name" slot.</summary>
    Friend Function AsDoubleBinding(value As String) As Csharp.Binding(Of Double)
        If value Is Nothing Then Return CType(0.0, Csharp.Binding(Of Double))
        Dim key = StateKey(value)
        If key IsNot Nothing Then Return Csharp.Binding.State(Of Double)(key)
        If value.StartsWith("$", StringComparison.Ordinal) Then
            Return Csharp.Binding.Query(Of Double)(value.Substring(1))
        End If
        Return CType(Double.Parse(value, CultureInfo.InvariantCulture), Csharp.Binding(Of Double))
    End Function

    ''' <summary>A string binding — a static literal, a "$name" query, or a "$state.name" slot.</summary>
    Friend Function AsStringBinding(value As String) As Csharp.Binding(Of String)
        If value Is Nothing Then Return CType("", Csharp.Binding(Of String))
        Dim key = StateKey(value)
        If key IsNot Nothing Then Return Csharp.Binding.State(Of String)(key)
        If value.StartsWith("$", StringComparison.Ordinal) Then
            Return Csharp.Binding.Query(Of String)(value.Substring(1))
        End If
        Return CType(value, Csharp.Binding(Of String))
    End Function

    ''' <summary>A bool binding — a static literal, a "$name" query, or a "$state.name" slot.</summary>
    Friend Function AsBoolBinding(value As String) As Csharp.Binding(Of Boolean)
        If value Is Nothing Then Return CType(False, Csharp.Binding(Of Boolean))
        Dim key = StateKey(value)
        If key IsNot Nothing Then Return Csharp.Binding.State(Of Boolean)(key)
        If value.StartsWith("$", StringComparison.Ordinal) Then
            Return Csharp.Binding.Query(Of Boolean)(value.Substring(1))
        End If
        Return CType(ParseBool(value), Csharp.Binding(Of Boolean))
    End Function

    ''' <summary>An int binding — a static literal, a "$name" query, or a "$state.name" slot.</summary>
    Friend Function AsIntBinding(value As String) As Csharp.Binding(Of Integer)
        If value Is Nothing Then Return CType(0, Csharp.Binding(Of Integer))
        Dim key = StateKey(value)
        If key IsNot Nothing Then Return Csharp.Binding.State(Of Integer)(key)
        If value.StartsWith("$", StringComparison.Ordinal) Then
            Return Csharp.Binding.Query(Of Integer)(value.Substring(1))
        End If
        Return CType(Integer.Parse(value, CultureInfo.InvariantCulture), Csharp.Binding(Of Integer))
    End Function

    Friend Function ParseBool(value As String) As Boolean
        Return value IsNot Nothing AndAlso
               (value.Equals("true", StringComparison.OrdinalIgnoreCase) OrElse value = "1")
    End Function

    Friend Function AttrBool(el As XElement, name As String, Optional dflt As Boolean = False) As Boolean
        If Not HasAttr(el, name) Then Return dflt
        Return ParseBool(Attr(el, name))
    End Function

    Friend Function AttrInt(el As XElement, name As String, dflt As Integer) As Integer
        Dim v = Attr(el, name)
        If String.IsNullOrEmpty(v) Then Return dflt
        Return Integer.Parse(v, CultureInfo.InvariantCulture)
    End Function

    Friend Function AttrDouble(el As XElement, name As String, dflt As Double) As Double
        Dim v = Attr(el, name)
        If String.IsNullOrEmpty(v) Then Return dflt
        Return Double.Parse(v, CultureInfo.InvariantCulture)
    End Function

    ''' <summary>
    ''' Parse one facade enum NAME (case-insensitive, surrounding blanks ignored).
    ''' Phase 1930 — this is deliberately not <c>[Enum].TryParse</c>, which also
    ''' accepts a numeric string, a comma-joined list (OR-ing the values) and an
    ''' undefined number: <c>permissions="0"</c> parsed to <c>AllowScripts</c> and
    ''' <c>"AllowSameOrigin,AllowForms"</c> to <c>AllowFullscreen</c>. Only a declared
    ''' name maps; anything else is an authoring error naming the attribute and the
    ''' accepted names.
    ''' </summary>
    Friend Function EnumName(Of T As Structure)(raw As String, attribute As String) As T
        Dim token = If(raw, "").Trim()
        Dim names = [Enum].GetNames(GetType(T))
        Dim hit = names.FirstOrDefault(Function(n) String.Equals(n, token, StringComparison.OrdinalIgnoreCase))
        If hit Is Nothing Then
            Throw New FuaranXmlException(
                $"{attribute}=""{raw}"" is not a declared {GetType(T).Name} name. Accepted names: {String.Join(", ", names)}.")
        End If
        Return CType([Enum].Parse(GetType(T), hit), T)
    End Function

    ''' <summary>A facade enum attribute: absent or empty yields <paramref name="dflt"/>;
    ''' anything else must be a declared name (<see cref="EnumName"/>).</summary>
    Friend Function AsEnum(Of T As Structure)(el As XElement, name As String, dflt As T) As T
        Dim value = Attr(el, name)
        If String.IsNullOrEmpty(value) Then Return dflt
        Return EnumName(Of T)(value, name)
    End Function

    ''' <summary>
    ''' An OPTIONAL bounded enum attribute (Phase 880). Absent yields Nothing —
    ''' which is not the same as a default: the consuming spec field is itself
    ''' optional, and absence there means "the host's default", so inventing one
    ''' here would erase the distinction the wire is carrying.
    ''' </summary>
    Friend Function OptEnum(Of T As Structure)(el As XElement, name As String) As T?
        If Not HasAttr(el, name) Then Return Nothing
        Return EnumName(Of T)(Attr(el, name), name)
    End Function

    ''' <summary>Read the bounded cell-format from the format-* attribute family.</summary>
    Friend Function ReadFormat(el As XElement) As Csharp.CellFormat
        If HasAttr(el, "format-currency") Then Return Csharp.CellFormat.Currency(Attr(el, "format-currency"))
        If HasAttr(el, "format-number") Then Return Csharp.CellFormat.Number(OptInt(Attr(el, "format-number")))
        If HasAttr(el, "format-percent") Then Return Csharp.CellFormat.Percent(OptInt(Attr(el, "format-percent")))
        If HasAttr(el, "format-date-time") Then Return Csharp.CellFormat.DateTime(Attr(el, "format-date-time"))
        Return Csharp.CellFormat.None
    End Function

    ''' <summary>Read the value-axis number format from the value-format-* attribute
    ''' family (Phase 876). Nothing when none is declared — the chart lowering then
    ''' applies its canonical default rendering.</summary>
    Friend Function ReadValueFormat(el As XElement) As Csharp.LocaleFormat?
        If HasAttr(el, "value-format-currency") Then Return Csharp.LocaleFormat.Currency(Attr(el, "value-format-currency"))
        If HasAttr(el, "value-format-number") Then Return Csharp.LocaleFormat.Number(OptInt(Attr(el, "value-format-number")))
        If HasAttr(el, "value-format-percent") Then Return Csharp.LocaleFormat.Percent(OptInt(Attr(el, "value-format-percent")))
        Return Nothing
    End Function

    ''' <summary>Parse an optional integer (Nothing when the string is empty).</summary>
    Friend Function OptInt(value As String) As Integer?
        If String.IsNullOrEmpty(value) Then Return Nothing
        Return Integer.Parse(value, CultureInfo.InvariantCulture)
    End Function

    ''' <summary>An optional pixel/int attribute (Nothing when absent).</summary>
    Friend Function OptIntAttr(el As XElement, name As String) As Integer?
        If Not HasAttr(el, name) Then Return Nothing
        Return Integer.Parse(Attr(el, name), CultureInfo.InvariantCulture)
    End Function

    ''' <summary>An optional double attribute (Nothing when absent).</summary>
    Friend Function OptDoubleAttr(el As XElement, name As String) As Double?
        If Not HasAttr(el, name) Then Return Nothing
        Return Double.Parse(Attr(el, name), CultureInfo.InvariantCulture)
    End Function

    ''' <summary>An optional string attribute (Nothing when absent).</summary>
    Friend Function OptStr(el As XElement, name As String) As String
        If Not HasAttr(el, name) Then Return Nothing
        Return Attr(el, name)
    End Function

    ''' <summary>
    ''' An OPTIONAL boolean attribute (Phase 873) — Nothing when absent, which is
    ''' NOT the same as False. The narrowing flags this reads (a column's
    ''' `sortable` / `editable`, a static table's `sortable`) inherit on absence
    ''' and opt out on False, so collapsing the two would turn every unstated
    ''' column into an explicit opt-out.
    ''' </summary>
    Friend Function OptBoolAttr(el As XElement, name As String) As Boolean?
        If Not HasAttr(el, name) Then Return Nothing
        Return ParseBool(Attr(el, name))
    End Function

    ''' <summary>
    ''' Read a declared INITIAL sort order (Phase 801 static / Phase 861 bound) from
    ''' the `default-sort-column` + `default-sort-direction` pair. Nothing when the
    ''' column is absent: a direction with no column names no order at all.
    ''' </summary>
    Friend Function ReadDefaultSort(el As XElement) As Csharp.DefaultSort
        Dim col = OptIntAttr(el, "default-sort-column")
        If Not col.HasValue Then Return Nothing
        Return New Csharp.DefaultSort With {
            .Column = col.Value,
            .Direction = AsEnum(Of Csharp.SortDirection)(el, "default-sort-direction", Csharp.SortDirection.Asc)}
    End Function

    ''' <summary>
    ''' Read a field's declared constraint (Phase 864) from the `rule-*` attribute
    ''' family. Nothing when no slot is declared — an EMPTY rule is refused by the
    ''' wire, so emitting one here would author a document no host accepts.
    ''' </summary>
    Friend Function ReadFieldRule(el As XElement) As Csharp.FieldRule
        Dim compare As Csharp.CompareRule = Nothing
        If HasAttr(el, "rule-compare-field") Then
            compare = Csharp.CompareRule.AgainstField(
                Attr(el, "rule-compare-field"),
                AsEnum(Of Csharp.CompareOp)(el, "rule-compare-op", Csharp.CompareOp.Eq))
        End If

        Dim rule = New Csharp.FieldRule With {
            .Format = OptEnum(Of Csharp.TextFormat)(el, "rule-format"),
            .Pattern = OptStr(el, "rule-pattern"),
            .MinLength = OptIntAttr(el, "rule-min-length"),
            .MaxLength = OptIntAttr(el, "rule-max-length"),
            .Compare = compare,
            .Message = OptText(el, "rule-message")}

        If rule.Format Is Nothing AndAlso rule.Pattern Is Nothing AndAlso
           Not rule.MinLength.HasValue AndAlso Not rule.MaxLength.HasValue AndAlso
           rule.Compare Is Nothing Then
            Return Nothing
        End If

        Return rule
    End Function

    ' Optional bindings — Nothing (null) when the attribute is absent, matching the
    ' C# options records' nullable binding slots.
    Friend Function OptBoolBinding(el As XElement, name As String) As Csharp.Binding(Of Boolean)
        If Not HasAttr(el, name) Then Return Nothing
        Return AsBoolBinding(Attr(el, name))
    End Function

    Friend Function OptIntBinding(el As XElement, name As String) As Csharp.Binding(Of Integer)
        If Not HasAttr(el, name) Then Return Nothing
        Return AsIntBinding(Attr(el, name))
    End Function

    Friend Function OptDoubleBinding(el As XElement, name As String) As Csharp.Binding(Of Double)
        If Not HasAttr(el, name) Then Return Nothing
        Return AsDoubleBinding(Attr(el, name))
    End Function

    ''' <summary>
    ''' Phase 1646 — an optional STRING binding, completing the family beside the three
    ''' above. A literal stays a literal, "$name" is a host-fed query and "$state.&lt;key&gt;"
    ''' is a writable slot, exactly as every other bound attribute in this dialect reads.
    ''' </summary>
    Friend Function OptStrBinding(el As XElement, name As String) As Csharp.Binding(Of String)
        If Not HasAttr(el, name) Then Return Nothing
        Return AsStringBinding(Attr(el, name))
    End Function

    ''' <summary>Split a pipe-separated attribute (e.g. y-fields="a|b") into its parts.</summary>
    Friend Function PipeList(value As String) As IEnumerable(Of String)
        If String.IsNullOrEmpty(value) Then Return Array.Empty(Of String)()
        Return value.Split("|"c)
    End Function

    ''' <summary>The inner-text of a child element by local name (e.g. &lt;Item&gt;text&lt;/Item&gt;).</summary>
    Friend Function ChildTexts(el As XElement, childName As String) As IEnumerable(Of Csharp.Text)
        Return el.Elements().
            Where(Function(c) c.Name.LocalName = childName).
            Select(Function(c) AsText(c.Value)).
            ToList()
    End Function

    Friend Function ChildElements(el As XElement, childName As String) As IEnumerable(Of XElement)
        Return el.Elements().Where(Function(c) c.Name.LocalName = childName)
    End Function

    ''' <summary>An optional obj-seq binding for data-bearing sources — only "$name" (a host
    ''' query) and "$state.name" (a writable rows slot) are meaningful. The state form is the
    ''' canonical editable-grid source: the grid's edits commit to a State key, so a grid whose
    ''' rows come from a read-only query has nowhere to write them back to.</summary>
    Friend Function OptObjSeqBinding(el As XElement, name As String) As Csharp.Binding(Of IEnumerable(Of Object))
        Dim v = Attr(el, name)
        Dim key = StateKey(v)
        If key IsNot Nothing Then Return Csharp.Binding.State(Of IEnumerable(Of Object))(key)
        If v Is Nothing OrElse Not v.StartsWith("$", StringComparison.Ordinal) Then Return Nothing
        Return Csharp.Binding.Query(Of IEnumerable(Of Object))(v.Substring(1))
    End Function

    ''' <summary>An optional TYPED-ROW-seq binding (fuaran#665 — the chart source binds
    ''' name→value row maps) — only "$name" and "$state.name" are meaningful.</summary>
    Friend Function OptRowSeqBinding(el As XElement, name As String) As Csharp.Binding(Of IEnumerable(Of Microsoft.FSharp.Collections.FSharpMap(Of String, Object)))
        Dim v = Attr(el, name)
        Dim key = StateKey(v)
        If key IsNot Nothing Then Return Csharp.Binding.State(Of IEnumerable(Of Microsoft.FSharp.Collections.FSharpMap(Of String, Object)))(key)
        If v Is Nothing OrElse Not v.StartsWith("$", StringComparison.Ordinal) Then Return Nothing
        Return Csharp.Binding.Query(Of IEnumerable(Of Microsoft.FSharp.Collections.FSharpMap(Of String, Object)))(v.Substring(1))
    End Function

    ''' <summary>An optional double-seq binding (sparkline source) — only "$name" and
    ''' "$state.name" are meaningful.</summary>
    Friend Function OptDoubleSeqBinding(el As XElement, name As String) As Csharp.Binding(Of IEnumerable(Of Double))
        Dim v = Attr(el, name)
        Dim key = StateKey(v)
        If key IsNot Nothing Then Return Csharp.Binding.State(Of IEnumerable(Of Double))(key)
        If v Is Nothing OrElse Not v.StartsWith("$", StringComparison.Ordinal) Then Return Nothing
        Return Csharp.Binding.Query(Of IEnumerable(Of Double))(v.Substring(1))
    End Function

    ''' <summary>Read &lt;Option value=".." label=".."/&gt; children as (value, label) pairs.</summary>
    Friend Function ReadOptions(el As XElement) As IEnumerable(Of (Value As String, Label As String))
        Return ChildElements(el, "Option").
            Select(Function(o) (Attr(o, "value"), Attr(o, "label"))).
            ToList()
    End Function

End Module
