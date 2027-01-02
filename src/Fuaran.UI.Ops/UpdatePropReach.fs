// GENERATED from src/Fuaran.UI.Idl/idl.json by src/Fuaran.UI.Idl/WireShapes.fs. Do not edit by hand:
// FUARAN_REGEN=1 dotnet run --project src/Fuaran.UI.Idl.Tests rewrites it, and the same suite fails
// when it drifts. Which members a top-level UpdateProp reaches (WIRE_FORMAT §3.4), and the typed
// write of each member this table owns (Phases 2965, 2967 and 2968, DECISIONS.md D56 and D57).
module internal Fuaran.UI.Ops.UpdatePropReach

open Fuaran.UI.Types

/// How a top-level `UpdateProp` meets a member its kind declares.
[<RequireQualifiedAccess>]
type Reach =
    /// Reached: the value is read by the member's own decode rule.
    | Reached
    /// Reached, and binding-typed: it applies as the `ReplaceBinding` naming the member as its slot.
    | Binding
    /// Not reached: a closure-typed or host-only member, or one whose value can carry a node. An
    /// `UpdateProp` naming one is refused with `PathNotSupportedYet` (Phase 2950).
    | Excluded

/// Each kind's declared members, by `$type`, under the PascalCase name an `UpdateProp` path spells.
/// A name absent here is not declared: an `UpdateProp` naming it is `FieldNotFound`, unless the
/// apply engine still reaches it under a retired name (§3.4).
let members: Map<string, Map<string, Reach>> =
    Map.ofList
        [
            "Badge", Map.ofList [ "Label", Reach.Reached ]
            "Box", Map.ofList [ "BreakBefore", Reach.Reached; "Children", Reach.Excluded; "Heading", Reach.Reached; "KeepTogether", Reach.Reached; "KeyBindings", Reach.Reached; "Layout", Reach.Reached; "Role", Reach.Reached; "ThemeScope", Reach.Reached ]
            "Button", Map.ofList [ "Affordance", Reach.Reached; "Disabled", Reach.Binding; "Icon", Reach.Reached; "Label", Reach.Reached; "Menu", Reach.Reached; "OnClick", Reach.Reached; "Tooltip", Reach.Excluded ]
            "Callout", Map.ofList [ "Body", Reach.Reached; "Dismissable", Reach.Reached; "Heading", Reach.Reached; "Icon", Reach.Reached; "OnDismiss", Reach.Reached ]
            "Chart", Map.ofList [ "Annotations", Reach.Reached; "BinEndField", Reach.Reached; "BrushStateKey", Reach.Reached; "CentreLabel", Reach.Reached; "ColumnField", Reach.Reached; "Curve", Reach.Reached; "DataLabels", Reach.Reached; "Exportable", Reach.Reached; "FacetField", Reach.Reached; "FactField", Reach.Reached; "FunnelBase", Reach.Reached; "GroupField", Reach.Reached; "Handles", Reach.Reached; "Inertia", Reach.Reached; "InnerRadius", Reach.Reached; "Interval", Reach.Reached; "Kind", Reach.Reached; "LegendPosition", Reach.Reached; "Markers", Reach.Reached; "MoverThreshold", Reach.Reached; "Normalized", Reach.Reached; "OnPointClick", Reach.Excluded; "Orientation", Reach.Reached; "OutlierField", Reach.Reached; "PathField", Reach.Reached; "Regions", Reach.Reached; "RowField", Reach.Reached; "Scale", Reach.Reached; "Series", Reach.Reached; "Series2", Reach.Reached; "ShowNavigator", Reach.Reached; "SizeField", Reach.Reached; "SortBy", Reach.Reached; "Source", Reach.Binding; "Stacked", Reach.Reached; "Stages", Reach.Reached; "Steps", Reach.Reached; "Subtitle", Reach.Reached; "Title", Reach.Reached; "ValueFormat", Reach.Reached; "ViewportStateKey", Reach.Reached; "WithheldField", Reach.Reached; "XField", Reach.Reached; "XScale", Reach.Reached; "XTitle", Reach.Reached; "Y2Format", Reach.Reached; "Y2Scale", Reach.Reached; "Y2Title", Reach.Reached; "YFields", Reach.Reached; "YScale", Reach.Reached; "YTitle", Reach.Reached ]
            "CodeBlock", Map.ofList [ "Code", Reach.Reached; "Copyable", Reach.Reached; "HighlightLines", Reach.Reached; "Language", Reach.Reached; "LineNumbers", Reach.Reached ]
            "Custom", Map.ofList [ "ComponentId", Reach.Reached; "ContentHash", Reach.Reached; "ExposedNodeIds", Reach.Reached; "ModuleId", Reach.Reached; "Props", Reach.Reached ]
            "DataGrid", Map.ofList [ "Columns", Reach.Reached; "DefaultSort", Reach.Reached; "EditOpKey", Reach.Reached; "EditStateKey", Reach.Reached; "Editable", Reach.Reached; "ExpandedStateKey", Reach.Reached; "Exportable", Reach.Reached; "KeepRowsTogether", Reach.Reached; "OnRowClick", Reach.Excluded; "PageSize", Reach.Reached; "PageStateKey", Reach.Reached; "ParentKeyField", Reach.Reached; "Reorderable", Reach.Reached; "RepeatHeader", Reach.Reached; "RowKey", Reach.Excluded; "RowKeyField", Reach.Reached; "RowTotal", Reach.Binding; "SortStateKey", Reach.Reached; "Source", Reach.Binding; "StaticRows", Reach.Reached; "TransferInKey", Reach.Reached; "TransferOutKey", Reach.Reached; "WindowStateKey", Reach.Reached ]
            "Disclosure", Map.ofList [ "Children", Reach.Excluded; "DefaultOpen", Reach.Reached; "Heading", Reach.Reached; "OnToggle", Reach.Excluded; "Open", Reach.Binding ]
            "Divider", Map.ofList [ "Label", Reach.Reached; "Orientation", Reach.Reached ]
            "Drawing", Map.ofList [ "Description", Reach.Reached; "Handles", Reach.Reached; "Manipulation", Reach.Reached; "Shapes", Reach.Reached; "Style", Reach.Reached; "Title", Reach.Reached; "ViewBox", Reach.Reached ]
            "Embed", Map.ofList [ "AspectRatio", Reach.Reached; "Permissions", Reach.Reached; "Src", Reach.Binding; "SrcDoc", Reach.Reached; "Title", Reach.Reached ]
            "ErrorBoundary", Map.ofList [ "Child", Reach.Excluded; "Fallback", Reach.Excluded ]
            "Fact", Map.ofList [ "Help", Reach.Reached; "Icon", Reach.Reached; "Label", Reach.Reached; "Reference", Reach.Reached; "Value", Reach.Reached ]
            "FileUpload", Map.ofList [ "Accept", Reach.Reached; "AcceptPaste", Reach.Reached; "Capture", Reach.Reached; "Destination", Reach.Reached; "Disabled", Reach.Binding; "DropTarget", Reach.Reached; "Label", Reach.Reached; "MaxBytes", Reach.Reached; "MaxFiles", Reach.Reached; "Multiple", Reach.Reached; "OnSelect", Reach.Excluded ]
            "Filters", Map.ofList [ "Items", Reach.Reached ]
            "Form", Map.ofList [ "Disabled", Reach.Binding; "Fields", Reach.Reached; "OnSubmit", Reach.Reached; "SubmitLabel", Reach.Reached ]
            "FragmentDecl", Map.ofList [ "Body", Reach.Excluded; "Effect", Reach.Reached; "Holes", Reach.Reached; "Name", Reach.Reached ]
            "FragmentRef", Map.ofList [ "Args", Reach.Excluded; "Name", Reach.Reached ]
            "Heading", Map.ofList [ "Level", Reach.Reached; "Text", Reach.Reached ]
            "Icon", Map.ofList [ "Icon", Reach.Reached; "Label", Reach.Reached; "Size", Reach.Reached ]
            "Image", Map.ofList [ "Alt", Reach.Reached; "AspectRatio", Reach.Reached; "Caption", Reach.Reached; "Expandable", Reach.Reached; "Fit", Reach.Reached; "Loading", Reach.Reached; "Src", Reach.Binding; "SrcSet", Reach.Reached; "Variant", Reach.Reached ]
            "LabelValueRow", Map.ofList [ "Format", Reach.Reached; "Help", Reach.Reached; "Label", Reach.Reached; "Value", Reach.Binding ]
            "Link", Map.ofList [ "Download", Reach.Reached; "Href", Reach.Binding; "Label", Reach.Reached; "Protection", Reach.Reached; "Rel", Reach.Reached; "Target", Reach.Reached ]
            "List", Map.ofList [ "Items", Reach.Reached; "Ordered", Reach.Reached ]
            "Map", Map.ofList [ "CentreLatitude", Reach.Reached; "CentreLongitude", Reach.Reached; "OnMarkerClick", Reach.Excluded; "Source", Reach.Binding; "Zoom", Reach.Reached ]
            "Markdown", Map.ofList [ "Citations", Reach.Reached; "Text", Reach.Reached ]
            "Math", Map.ofList [ "Display", Reach.Reached; "Source", Reach.Reached ]
            "Media", Map.ofList [ "Controls", Reach.Reached; "Kind", Reach.Reached; "Label", Reach.Reached; "Loop", Reach.Reached; "Src", Reach.Binding; "Tracks", Reach.Reached; "Transcript", Reach.Reached ]
            "Metric", Map.ofList [ "Comparisons", Reach.Reached; "Format", Reach.Reached; "Icon", Reach.Reached; "Label", Reach.Reached; "Subtext", Reach.Reached; "Trend", Reach.Binding; "TrendFormat", Reach.Reached; "TrendPolarity", Reach.Reached; "Value", Reach.Binding ]
            "Modal", Map.ofList [ "Anchor", Reach.Reached; "Children", Reach.Excluded; "Dismissable", Reach.Reached; "Heading", Reach.Reached; "Modality", Reach.Reached; "OnDismiss", Reach.Reached; "Open", Reach.Binding ]
            "Mount", Map.ofList [ "Capabilities", Reach.Reached; "Channel", Reach.Reached; "Inputs", Reach.Excluded; "OnBubble", Reach.Excluded; "ScopeId", Reach.Reached ]
            "Progress", Map.ofList [ "Caveat", Reach.Reached; "Fraction", Reach.Binding; "Indeterminate", Reach.Reached; "Label", Reach.Reached ]
            "ScrollArea", Map.ofList [ "Children", Reach.Excluded; "FollowEnd", Reach.Reached; "MaxHeight", Reach.Reached; "MaxWidth", Reach.Reached; "Orientation", Reach.Reached ]
            "Select", Map.ofList [ "Affordance", Reach.Reached; "Disabled", Reach.Binding; "Groups", Reach.Reached; "Label", Reach.Reached; "Multiple", Reach.Reached; "OnChange", Reach.Excluded; "OnChangeMulti", Reach.Excluded; "Placeholder", Reach.Reached; "Source", Reach.Binding; "Value", Reach.Binding; "Values", Reach.Binding ]
            "Skeleton", Map.ofList [ "Rows", Reach.Reached ]
            "Sparkline", Map.ofList [ "Source", Reach.Binding ]
            "SplitPanel", Map.ofList [ "Children", Reach.Excluded; "CollapsedStateKey", Reach.Reached; "MaxWeight", Reach.Reached; "MinWeight", Reach.Reached; "Weight", Reach.Reached; "WeightStateKey", Reach.Reached ]
            "Stepper", Map.ofList [ "ActiveStep", Reach.Binding; "Children", Reach.Excluded; "OnSelect", Reach.Excluded ]
            "SummaryList", Map.ofList [ "Children", Reach.Excluded; "Heading", Reach.Reached ]
            "Switch", Map.ofList [ "AutoAdvanceMs", Reach.Reached; "Cases", Reach.Excluded; "Default", Reach.Excluded; "On", Reach.Binding; "StateKey", Reach.Reached ]
            "Tabs", Map.ofList [ "ActiveIndex", Reach.Binding; "ActiveTag", Reach.Binding; "Children", Reach.Excluded; "OnSelect", Reach.Excluded; "OnSelectTag", Reach.Excluded; "Orientation", Reach.Reached; "TabHeaders", Reach.Reached; "TabTags", Reach.Reached ]
            "Text", Map.ofList [ "Text", Reach.Reached ]
            "Toast", Map.ofList [ "Dismissable", Reach.Reached; "Message", Reach.Reached; "Open", Reach.Binding ]
            "Toggle", Map.ofList [ "Affordance", Reach.Reached; "Appearance", Reach.Reached; "Disabled", Reach.Binding; "Label", Reach.Reached; "OnChange", Reach.Excluded; "Value", Reach.Binding ]
            "Tree", Map.ofList [ "ExpandedStateKey", Reach.Reached; "Items", Reach.Reached; "OnSelect", Reach.Excluded; "SelectionStateKey", Reach.Reached ]
        ]

/// The coercion a typed write reads its value through: the apply engine's own, which takes an
/// in-process value of the member's type as it is and reads a wire value by the named reader.
type IRead =
    abstract Read<'T> : read: (obj -> Result<'T, JsonDecode.DecodeError>) * value: obj -> Result<'T, string>

/// The typed write of a member this table owns, by the PascalCase name: `None` when it owns no
/// member `field` of the kind, and otherwise the written kind, or why the value does not read.
let write (read: IRead) (field: string) (v: obj) (kind: NodeKind<'Msg>) : Result<NodeKind<'Msg>, string> option =
    match kind, field with
    | NodeKind.Box spec, "KeyBindings" ->
        Some(
            read.Read(JsonDecode.Coerce.tryKeyBindingList, v)
            |> Result.map (fun x -> NodeKind.Box { spec with KeyBindings = x })
        )
    | NodeKind.Box spec, "Layout" ->
        Some(
            read.Read(JsonDecode.Coerce.tryBoxLayout, v)
            |> Result.map (fun x -> NodeKind.Box { spec with Layout = x })
        )
    | NodeKind.Box spec, "Role" ->
        Some(
            read.Read(JsonDecode.Coerce.tryBoxRole, v)
            |> Result.map (fun x -> NodeKind.Box { spec with Role = x })
        )
    | NodeKind.Box spec, "ThemeScope" ->
        Some(
            read.Read(JsonDecode.Coerce.tryStringMapOption, v)
            |> Result.map (fun x -> NodeKind.Box { spec with ThemeScope = x })
        )
    | NodeKind.Button spec, "Affordance" ->
        Some(
            read.Read(JsonDecode.Coerce.tryButtonAffordanceOption, v)
            |> Result.map (fun x -> NodeKind.Button { spec with Affordance = x })
        )
    | NodeKind.Button spec, "Menu" ->
        Some(
            read.Read(JsonDecode.Coerce.tryButtonMenuItemList, v)
            |> Result.bind (fun x -> if List.isEmpty x && spec.OnClick.IsNone then Error "a Button carries \u0027onClick\u0027 or a non-empty \u0027menu\u0027" else Ok x)
            |> Result.map (fun x -> NodeKind.Button { spec with Menu = x })
        )
    | NodeKind.Button spec, "OnClick" ->
        Some(
            read.Read(JsonDecode.Coerce.tryActionOption, v)
            |> Result.bind (fun x -> if x.IsNone && List.isEmpty spec.Menu then Error "a Button carries \u0027onClick\u0027 or a non-empty \u0027menu\u0027" else Ok x)
            |> Result.map (fun x -> NodeKind.Button { spec with OnClick = x })
        )
    | NodeKind.Chart spec, "Annotations" ->
        Some(
            read.Read(JsonDecode.Coerce.tryChartAnnotationListOption, v)
            |> Result.map (fun x -> NodeKind.Chart { spec with Annotations = x })
        )
    | NodeKind.Chart spec, "DataLabels" ->
        Some(
            read.Read(JsonDecode.Coerce.tryChartDataLabelsOption, v)
            |> Result.map (fun x -> NodeKind.Chart { spec with DataLabels = x })
        )
    | NodeKind.Chart spec, "Interval" ->
        Some(
            read.Read(JsonDecode.Coerce.tryChartIntervalOption, v)
            |> Result.map (fun x -> NodeKind.Chart { spec with Interval = x })
        )
    | NodeKind.Chart spec, "LegendPosition" ->
        Some(
            read.Read(JsonDecode.Coerce.tryChartLegendPositionOption, v)
            |> Result.map (fun x -> NodeKind.Chart { spec with LegendPosition = x })
        )
    | NodeKind.Chart spec, "PathField" ->
        Some(
            read.Read(JsonDecode.Coerce.tryStringOption, v)
            |> Result.map (fun x -> NodeKind.Chart { spec with PathField = x })
        )
    | NodeKind.Chart spec, "Scale" ->
        Some(
            read.Read(JsonDecode.Coerce.tryChartScaleOption, v)
            |> Result.map (fun x -> NodeKind.Chart { spec with Scale = x })
        )
    | NodeKind.Chart spec, "SizeField" ->
        Some(
            read.Read(JsonDecode.Coerce.tryStringOption, v)
            |> Result.map (fun x -> NodeKind.Chart { spec with SizeField = x })
        )
    | NodeKind.Chart spec, "SortBy" ->
        Some(
            read.Read(JsonDecode.Coerce.tryChartSortOption, v)
            |> Result.map (fun x -> NodeKind.Chart { spec with SortBy = x })
        )
    | NodeKind.Chart spec, "Subtitle" ->
        Some(
            read.Read(JsonDecode.Coerce.tryTextSourceOption, v)
            |> Result.map (fun x -> NodeKind.Chart { spec with Subtitle = x })
        )
    | NodeKind.Chart spec, "ValueFormat" ->
        Some(
            read.Read(JsonDecode.Coerce.tryFormatOption, v)
            |> Result.map (fun x -> NodeKind.Chart { spec with ValueFormat = x })
        )
    | NodeKind.Chart spec, "WithheldField" ->
        Some(
            read.Read(JsonDecode.Coerce.tryStringOption, v)
            |> Result.map (fun x -> NodeKind.Chart { spec with WithheldField = x })
        )
    | NodeKind.Chart spec, "XScale" ->
        Some(
            read.Read(JsonDecode.Coerce.tryChartXScaleOption, v)
            |> Result.map (fun x -> NodeKind.Chart { spec with XScale = x })
        )
    | NodeKind.Chart spec, "XTitle" ->
        Some(
            read.Read(JsonDecode.Coerce.tryTextSourceOption, v)
            |> Result.map (fun x -> NodeKind.Chart { spec with XTitle = x })
        )
    | NodeKind.Chart spec, "YTitle" ->
        Some(
            read.Read(JsonDecode.Coerce.tryTextSourceOption, v)
            |> Result.map (fun x -> NodeKind.Chart { spec with YTitle = x })
        )
    | NodeKind.Custom spec, "ComponentId" ->
        Some(
            read.Read(JsonDecode.Coerce.tryString, v)
            |> Result.map (fun x -> NodeKind.Custom { spec with ComponentId = x })
        )
    | NodeKind.Custom spec, "ContentHash" ->
        Some(
            read.Read(JsonDecode.Coerce.tryContentHashOption, v)
            |> Result.map (fun x -> NodeKind.Custom { spec with ContentHash = x })
        )
    | NodeKind.Custom spec, "ExposedNodeIds" ->
        Some(
            read.Read(JsonDecode.Coerce.tryExposedNodeIdsOption, v)
            |> Result.map (fun x -> NodeKind.Custom { spec with ExposedNodeIds = x })
        )
    | NodeKind.Custom spec, "ModuleId" ->
        Some(
            read.Read(JsonDecode.Coerce.tryString, v)
            |> Result.map (fun x -> NodeKind.Custom { spec with ModuleId = x })
        )
    | NodeKind.Custom spec, "Props" ->
        Some(
            read.Read(JsonDecode.Coerce.tryJValMap, v)
            |> Result.map (fun x -> NodeKind.Custom { spec with Props = x })
        )
    | NodeKind.DataGrid spec, "Columns" ->
        Some(
            read.Read(JsonDecode.Coerce.tryColumnErasedList, v)
            |> Result.map (fun x -> NodeKind.DataGrid { spec with Columns = x })
        )
    | NodeKind.DataGrid spec, "DefaultSort" ->
        Some(
            read.Read(JsonDecode.Coerce.tryDefaultSortOption, v)
            |> Result.map (fun x -> NodeKind.DataGrid { spec with DefaultSort = x })
        )
    | NodeKind.DataGrid spec, "EditOpKey" ->
        Some(
            read.Read(JsonDecode.Coerce.tryStringOption, v)
            |> Result.map (fun x -> NodeKind.DataGrid { spec with EditOpKey = x })
        )
    | NodeKind.DataGrid spec, "EditStateKey" ->
        Some(
            read.Read(JsonDecode.Coerce.tryStringOption, v)
            |> Result.map (fun x -> NodeKind.DataGrid { spec with EditStateKey = x })
        )
    | NodeKind.DataGrid spec, "ExpandedStateKey" ->
        Some(
            read.Read(JsonDecode.Coerce.tryNonHostStateKeyOption, v)
            |> Result.map (fun x -> NodeKind.DataGrid { spec with ExpandedStateKey = x })
        )
    | NodeKind.DataGrid spec, "PageSize" ->
        Some(
            read.Read(JsonDecode.Coerce.tryPageSizeOption, v)
            |> Result.map (fun x -> NodeKind.DataGrid { spec with PageSize = x })
        )
    | NodeKind.DataGrid spec, "PageStateKey" ->
        Some(
            read.Read(JsonDecode.Coerce.tryStringOption, v)
            |> Result.map (fun x -> NodeKind.DataGrid { spec with PageStateKey = x })
        )
    | NodeKind.DataGrid spec, "ParentKeyField" ->
        Some(
            read.Read(JsonDecode.Coerce.tryNonBlankStringOption, v)
            |> Result.bind (fun x -> if x.IsSome && (spec.RowKeyField |> Option.forall System.String.IsNullOrWhiteSpace || x = spec.RowKeyField) then Error "DataGrid \u0027parentKeyField\u0027 requires a non-blank \u0027rowKeyField\u0027 and must differ from it" else Ok x)
            |> Result.map (fun x -> NodeKind.DataGrid { spec with ParentKeyField = x })
        )
    | NodeKind.DataGrid spec, "SortStateKey" ->
        Some(
            read.Read(JsonDecode.Coerce.tryStringOption, v)
            |> Result.map (fun x -> NodeKind.DataGrid { spec with SortStateKey = x })
        )
    | NodeKind.DataGrid spec, "StaticRows" ->
        Some(
            read.Read(JsonDecode.Coerce.tryStaticRowsOption, v)
            |> Result.map (fun x -> NodeKind.DataGrid { spec with StaticRows = x })
        )
    | NodeKind.DataGrid spec, "TransferInKey" ->
        Some(
            read.Read(JsonDecode.Coerce.tryStringOption, v)
            |> Result.map (fun x -> NodeKind.DataGrid { spec with TransferInKey = x })
        )
    | NodeKind.DataGrid spec, "TransferOutKey" ->
        Some(
            read.Read(JsonDecode.Coerce.tryStringOption, v)
            |> Result.map (fun x -> NodeKind.DataGrid { spec with TransferOutKey = x })
        )
    | NodeKind.DataGrid spec, "WindowStateKey" ->
        Some(
            read.Read(JsonDecode.Coerce.tryStringOption, v)
            |> Result.map (fun x -> NodeKind.DataGrid { spec with WindowStateKey = x })
        )
    | NodeKind.Divider spec, "Label" ->
        Some(
            read.Read(JsonDecode.Coerce.tryTextSourceOption, v)
            |> Result.map (fun x -> NodeKind.Divider { spec with Label = x })
        )
    | NodeKind.Divider spec, "Orientation" ->
        Some(
            read.Read(JsonDecode.Coerce.tryOrientation, v)
            |> Result.map (fun x -> NodeKind.Divider { spec with Orientation = x })
        )
    | NodeKind.Drawing spec, "Description" ->
        Some(
            read.Read(JsonDecode.Coerce.tryTextSourceOption, v)
            |> Result.map (fun x -> NodeKind.Drawing { spec with Description = x })
        )
    | NodeKind.Drawing spec, "Handles" ->
        Some(
            read.Read(JsonDecode.Coerce.tryDrawingHandleList, v)
            |> Result.map (fun x -> NodeKind.Drawing { spec with Handles = x })
        )
    | NodeKind.Drawing spec, "Manipulation" ->
        Some(
            read.Read(JsonDecode.Coerce.tryDrawingManipulationOption, v)
            |> Result.map (fun x -> NodeKind.Drawing { spec with Manipulation = x })
        )
    | NodeKind.Drawing spec, "Shapes" ->
        Some(
            read.Read(JsonDecode.Coerce.tryShapeList, v)
            |> Result.map (fun x -> NodeKind.Drawing { spec with Shapes = x })
        )
    | NodeKind.Drawing spec, "Style" ->
        Some(
            read.Read(JsonDecode.Coerce.tryDrawStyle, v)
            |> Result.map (fun x -> NodeKind.Drawing { spec with Style = x })
        )
    | NodeKind.Drawing spec, "Title" ->
        Some(
            read.Read(JsonDecode.Coerce.tryTextSourceOption, v)
            |> Result.map (fun x -> NodeKind.Drawing { spec with Title = x })
        )
    | NodeKind.Drawing spec, "ViewBox" ->
        Some(
            read.Read(JsonDecode.Coerce.tryViewBox, v)
            |> Result.map (fun x -> NodeKind.Drawing { spec with ViewBox = x })
        )
    | NodeKind.Embed spec, "AspectRatio" ->
        Some(
            read.Read(JsonDecode.Coerce.tryImageAspect, v)
            |> Result.map (fun x -> NodeKind.Embed { spec with AspectRatio = x })
        )
    | NodeKind.Embed spec, "Permissions" ->
        Some(
            read.Read(JsonDecode.Coerce.tryEmbedPermissionList, v)
            |> Result.map (fun x -> NodeKind.Embed { spec with Permissions = x })
        )
    | NodeKind.Embed spec, "SrcDoc" ->
        Some(
            read.Read(JsonDecode.Coerce.tryStringOption, v)
            |> Result.bind (fun x -> if x.IsNone && spec.Src.IsNone then Error "an Embed carries either \u0027src\u0027 or \u0027srcDoc\u0027" else Ok x)
            |> Result.map (fun x -> NodeKind.Embed { spec with SrcDoc = x; Src = (if Option.isSome x then None else spec.Src) })
        )
    | NodeKind.Filters spec, "Items" ->
        Some(
            read.Read(JsonDecode.Coerce.tryFilterSpecList, v)
            |> Result.map (fun x -> NodeKind.Filters { spec with Items = x })
        )
    | NodeKind.Form spec, "Fields" ->
        Some(
            read.Read(JsonDecode.Coerce.tryFormFieldList, v)
            |> Result.map (fun x -> NodeKind.Form { spec with Fields = x })
        )
    | NodeKind.Form spec, "OnSubmit" ->
        Some(
            read.Read(JsonDecode.Coerce.tryAction, v)
            |> Result.map (fun x -> NodeKind.Form { spec with OnSubmit = x })
        )
    | NodeKind.FragmentDecl spec, "Effect" ->
        Some(
            read.Read(JsonDecode.Coerce.tryEffectClass, v)
            |> Result.map (fun x -> NodeKind.FragmentDecl { spec with Effect = x })
        )
    | NodeKind.FragmentDecl spec, "Holes" ->
        Some(
            read.Read(JsonDecode.Coerce.tryHoleDeclList, v)
            |> Result.map (fun x -> NodeKind.FragmentDecl { spec with Holes = x })
        )
    | NodeKind.Image spec, "SrcSet" ->
        Some(
            read.Read(JsonDecode.Coerce.trySrcSetEntryList, v)
            |> Result.map (fun x -> NodeKind.Image { spec with SrcSet = x })
        )
    | NodeKind.Link spec, "Protection" ->
        Some(
            read.Read(JsonDecode.Coerce.tryLinkProtectionOption, v)
            |> Result.map (fun x -> NodeKind.Link { spec with Protection = x })
        )
    | NodeKind.Markdown spec, "Citations" ->
        Some(
            read.Read(JsonDecode.Coerce.tryMarkdownCitationList, v)
            |> Result.map (fun x -> NodeKind.Markdown { spec with Citations = x })
        )
    | NodeKind.Media spec, "Kind" ->
        Some(
            read.Read(JsonDecode.Coerce.tryMediaKind, v)
            |> Result.map (fun x -> NodeKind.Media { spec with Kind = x })
        )
    | NodeKind.Media spec, "Tracks" ->
        Some(
            read.Read(JsonDecode.Coerce.tryTrackEntryList, v)
            |> Result.map (fun x -> NodeKind.Media { spec with Tracks = x })
        )
    | NodeKind.Metric spec, "Comparisons" ->
        Some(
            read.Read(JsonDecode.Coerce.tryMetricComparisonList, v)
            |> Result.map (fun x -> NodeKind.Metric { spec with Comparisons = x })
        )
    | NodeKind.Modal spec, "OnDismiss" ->
        Some(
            read.Read(JsonDecode.Coerce.tryActionOption, v)
            |> Result.map (fun x -> NodeKind.Modal { spec with OnDismiss = x })
        )
    | NodeKind.Mount spec, "Capabilities" ->
        Some(
            read.Read(JsonDecode.Coerce.tryStringList, v)
            |> Result.map (fun x -> NodeKind.Mount { spec with Capabilities = x })
        )
    | NodeKind.Mount spec, "Channel" ->
        Some(
            read.Read(JsonDecode.Coerce.tryGuestChannel, v)
            |> Result.map (fun x -> NodeKind.Mount { spec with Channel = x })
        )
    | NodeKind.Mount spec, "ScopeId" ->
        Some(
            read.Read(JsonDecode.Coerce.tryString, v)
            |> Result.map (fun x -> NodeKind.Mount { spec with ScopeId = x })
        )
    | NodeKind.ScrollArea spec, "FollowEnd" ->
        Some(
            read.Read(JsonDecode.Coerce.tryBool, v)
            |> Result.map (fun x -> NodeKind.ScrollArea { spec with FollowEnd = x })
        )
    | NodeKind.Select spec, "Affordance" ->
        Some(
            read.Read(JsonDecode.Coerce.trySelectAffordanceOption, v)
            |> Result.map (fun x -> NodeKind.Select { spec with Affordance = x })
        )
    | NodeKind.Select spec, "Groups" ->
        Some(
            read.Read(JsonDecode.Coerce.trySelectOptionGroupListOf spec.Source, v)
            |> Result.map (fun x -> NodeKind.Select { spec with Groups = x })
        )
    | NodeKind.Select spec, "Multiple" ->
        Some(
            read.Read(JsonDecode.Coerce.tryBool, v)
            |> Result.bind (fun x -> if not x && spec.Value.IsNone then Error "a single-select carries a value" else Ok x)
            |> Result.map (fun x -> NodeKind.Select { spec with Multiple = x; Value = (if x then None else spec.Value) })
        )
    | NodeKind.SplitPanel spec, "CollapsedStateKey" ->
        Some(
            read.Read(JsonDecode.Coerce.tryNonHostStateKeyOption, v)
            |> Result.map (fun x -> NodeKind.SplitPanel { spec with CollapsedStateKey = x })
        )
    | NodeKind.SplitPanel spec, "MaxWeight" ->
        Some(
            read.Read(JsonDecode.Coerce.trySplitWeightBoundOption, v)
            |> Result.bind (fun x -> if x.IsSome && ((spec.MinWeight |> Option.defaultValue 0.05) > x.Value) then Error "SplitPanel \u0027maxWeight\u0027 must not be less than \u0027minWeight\u0027" else Ok x)
            |> Result.map (fun x -> NodeKind.SplitPanel { spec with MaxWeight = x })
        )
    | NodeKind.SplitPanel spec, "MinWeight" ->
        Some(
            read.Read(JsonDecode.Coerce.trySplitWeightBoundOption, v)
            |> Result.bind (fun x -> if x.IsSome && (x.Value > (spec.MaxWeight |> Option.defaultValue 0.95)) then Error "SplitPanel \u0027minWeight\u0027 must not exceed \u0027maxWeight\u0027" else Ok x)
            |> Result.map (fun x -> NodeKind.SplitPanel { spec with MinWeight = x })
        )
    | NodeKind.SplitPanel spec, "WeightStateKey" ->
        Some(
            read.Read(JsonDecode.Coerce.tryNonHostStateKeyOption, v)
            |> Result.map (fun x -> NodeKind.SplitPanel { spec with WeightStateKey = x })
        )
    | NodeKind.Switch spec, "AutoAdvanceMs" ->
        Some(
            read.Read(JsonDecode.Coerce.tryAutoAdvanceMsOption, v)
            |> Result.map (fun x -> NodeKind.Switch { spec with AutoAdvanceMs = x })
        )
    | NodeKind.Switch spec, "StateKey" ->
        Some(
            read.Read(JsonDecode.Coerce.tryString, v)
            |> Result.map (fun x -> NodeKind.Switch { spec with On = Binding.State(x, None) })
        )
    | NodeKind.Tabs spec, "TabHeaders" ->
        Some(
            read.Read(JsonDecode.Coerce.tryTabHeaderListOption, v)
            |> Result.map (fun x -> NodeKind.Tabs { spec with TabHeaders = x })
        )
    | NodeKind.Tabs spec, "TabTags" ->
        Some(
            read.Read(JsonDecode.Coerce.tryStringListOption, v)
            |> Result.map (fun x -> NodeKind.Tabs { spec with TabTags = x })
        )
    | NodeKind.Tree spec, "ExpandedStateKey" ->
        Some(
            read.Read(JsonDecode.Coerce.tryStringOption, v)
            |> Result.map (fun x -> NodeKind.Tree { spec with ExpandedStateKey = x })
        )
    | NodeKind.Tree spec, "Items" ->
        Some(
            read.Read(JsonDecode.Coerce.tryTreeItemList, v)
            |> Result.map (fun x -> NodeKind.Tree { spec with Items = x })
        )
    | NodeKind.Tree spec, "SelectionStateKey" ->
        Some(
            read.Read(JsonDecode.Coerce.tryStringOption, v)
            |> Result.map (fun x -> NodeKind.Tree { spec with SelectionStateKey = x })
        )
    | _ -> None
