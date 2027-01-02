/// Phase 2880 — the declared-member table the reference decoder keeps undeclared members
/// against (WIRE_FORMAT §15.8), rendered from `idl.json` exactly as `Generated.fs` is.
///
/// The hand decoder logs the members it reads, but the kinds it delegates to the generated
/// collecting decoders read through the generated layer, which logs nothing. This table is
/// what says, for those positions, which members the shape declares: for each object shape
/// (the node envelope, a kind, a record, a union case, an op) its wire members and the shape
/// of each value. A `hostOnly` row is declared too: the encoder never writes it, but a
/// decoder reads its `"<closure>"` sentinel (or its name) and drops it, a declared
/// normalisation rather than an undeclared member.
module Fuaran.UI.WireShapes

open System.Text
open System.Text.Json

let private header =
    [ "// GENERATED from src/Fuaran.UI.Idl/idl.json by src/Fuaran.UI.Idl/WireShapes.fs. Do not edit by hand:"
      "// FUARAN_REGEN=1 dotnet run --project src/Fuaran.UI.Idl.Tests rewrites it, and the same suite fails"
      "// when it drifts. The declared wire members of every object shape (WIRE_FORMAT §15.8, Phase 2880)."
      "module Fuaran.UI.Ops.WireShapes"
      ""
      "/// What a declared member's value is, as far as finding the objects inside it goes."
      "[<RequireQualifiedAccess>]"
      "type Shape ="
      "    /// A scalar, an enum token, a closure sentinel or a payload carried whole: nothing to walk."
      "    | Leaf"
      "    /// A node: its own members are its own."
      "    | Node"
      "    /// A node kind, chosen by `$type` from `kinds`."
      "    | Kind"
      "    /// A tree op, chosen by `$type` from `ops`."
      "    | Op"
      "    | Record of string"
      "    /// A union, its case chosen by `$type`."
      "    | Union of string"
      "    | List of Shape"
      "    /// A map type: its keys are entries, never members."
      "    | Map of Shape"
      "" ]

/// A string member of an IDL entry; `idl.json` always carries it.
let private str (e: JsonElement) (name: string) : string =
    match e.GetProperty(name).GetString() with
    | null -> failwithf "idl.json: '%s' is not a string" name
    | s -> s

/// Phase 2893 — a generic union applied to an argument that holds objects (`Binding` of a list
/// of `SelectOption` rows) is its own entry in `unions`, named by the union and the argument's
/// shape, with the type variable bound in its cases; an argument that holds none (a `Binding` of
/// a string) is the union's own entry. Each instance met is recorded here, by name, with the
/// union and the binding of its type variables.
type private Instances =
    { Params: Map<string, string list>
      Seen: System.Collections.Generic.Dictionary<string, string * Map<string, string>> }

/// The shape of a type, under `env` (a type variable's binding, `Shape.Leaf` when unbound). A
/// `hosted` type whose `wire` names a type (a form field's `value`, a `Binding` of its value
/// type) is walked as that type: its codec is the host's own, and the members it reads are
/// those the type declares. A `hosted` type carried as `json` is a payload.
let rec private shape (inst: Instances) (env: Map<string, string>) (t: JsonElement) : string =
    match str t "$type" with
    | "node" -> "Shape.Node"
    | "kind" -> "Shape.Kind"
    | "op" -> "Shape.Op"
    | "record" -> sprintf "Shape.Record %s" (JsonSerializer.Serialize(str t "name"))
    | "union" ->
        let name = str t "name"

        let args =
            match t.TryGetProperty "args" with
            | true, a -> [ for x in a.EnumerateArray() -> shape inst env x ]
            | _ -> []

        let holdsObjects (a: string) =
            a.Replace("Shape.List(", "").Replace("Shape.Map(", "").Replace(")", "")
            <> "Shape.Leaf"

        if not (List.exists holdsObjects args) then
            sprintf "Shape.Union %s" (JsonSerializer.Serialize name)
        else
            let key =
                sprintf "%s[%s]" name ((args |> String.concat ", ").Replace("Shape.", "").Replace("\"", ""))

            if not (inst.Seen.ContainsKey key) then
                let ps = inst.Params |> Map.tryFind name |> Option.defaultValue []
                let n = min ps.Length args.Length
                inst.Seen.[key] <- (name, Map.ofList (List.zip (List.truncate n ps) (List.truncate n args)))

            sprintf "Shape.Union %s" (JsonSerializer.Serialize key)
    | "list" -> sprintf "Shape.List(%s)" (shape inst env (t.GetProperty "of"))
    | "map" -> sprintf "Shape.Map(%s)" (shape inst env (t.GetProperty "values"))
    | "var" -> env |> Map.tryFind (str t "name") |> Option.defaultValue "Shape.Leaf"
    | "hosted" ->
        match t.TryGetProperty "wire" with
        | true, w when w.ValueKind = JsonValueKind.Object -> shape inst env w
        | _ -> "Shape.Leaf"
    | _ -> "Shape.Leaf"

let private membersOf
    (inst: Instances)
    (env: Map<string, string>)
    (extra: (string * string) list)
    (fields: JsonElement)
    : string =
    let declared =
        [ for f in fields.EnumerateArray() -> str f "name", shape inst env (f.GetProperty "type") ]

    (extra @ declared)
    |> List.sortBy fst
    |> List.map (fun (n, s) -> sprintf "%s, %s" (JsonSerializer.Serialize n) s)
    |> String.concat "; "
    |> sprintf "[ %s ]"

let private fieldsOf (o: JsonElement) =
    match o.TryGetProperty "fields" with
    | true, f -> f
    | _ -> JsonDocument.Parse("[]").RootElement

/// The F# source of `src/Fuaran.UI.Ops/WireShapes.fs` for the given `idl.json` text.
let render (idlJson: string) : string =
    use doc = JsonDocument.Parse idlJson
    let root = doc.RootElement
    let sb = StringBuilder()
    let line (s: string) = sb.Append(s).Append('\n') |> ignore
    header |> List.iter line
    let tag = [ "$type", "Shape.Leaf" ]

    let unionsByName =
        [ for u in root.GetProperty("unions").EnumerateArray() -> str u "name", u ]
        |> Map.ofList

    let inst =
        { Params =
            unionsByName
            |> Map.map (fun _ u ->
                match u.TryGetProperty "params" with
                | true, ps ->
                    [ for p in ps.EnumerateArray() -> p.GetString() |> Option.ofObj |> Option.defaultValue "" ]
                | _ -> [])
          Seen = System.Collections.Generic.Dictionary() }

    let members = membersOf inst Map.empty

    line "/// The node envelope's wire members."

    line (
        sprintf
            "let node: (string * Shape) list = %s"
            (members [ "id", "Shape.Leaf"; "kind", "Shape.Kind" ] (root.GetProperty "nodeFields"))
    )

    line ""

    let table (name: string) (doc': string) (rows: (string * string) list) =
        line doc'
        line (sprintf "let %s: Map<string, (string * Shape) list> =" name)
        line "    Map.ofList"
        line "        ["

        for (k, v) in rows |> List.sortBy fst do
            line (sprintf "            %s, %s" (JsonSerializer.Serialize k) v)

        line "        ]"
        line ""

    table
        "kinds"
        "/// Each node kind's wire members, by `$type`."
        [ for k in root.GetProperty("kinds").EnumerateArray() -> str k "tag", members tag (fieldsOf k) ]

    table
        "records"
        "/// Each record's wire members, by name."
        [ for r in root.GetProperty("records").EnumerateArray() -> str r "name", members [] (fieldsOf r) ]

    table
        "ops"
        "/// Each tree op's wire members, by `$type`."
        [ for o in root.GetProperty("ops").EnumerateArray() -> str o "tag", members tag (fieldsOf o) ]

    // Every union's cases, then each instance a member above (or an instance's own case) met,
    // until no new instance is met: an instance's cases can name a further one.
    let casesOf (u: JsonElement) (env: Map<string, string>) =
        [ for c in u.GetProperty("cases").EnumerateArray() -> str c "tag", membersOf inst env tag (fieldsOf c) ]

    let rendered =
        System.Collections.Generic.Dictionary<string, (string * string) list>()

    for KeyValue(name, u) in unionsByName do
        rendered.[name] <- casesOf u Map.empty

    let mutable pending =
        [ for k in inst.Seen.Keys -> k ] |> List.filter (rendered.ContainsKey >> not)

    while not pending.IsEmpty do
        for key in pending do
            let name, env = inst.Seen.[key]
            rendered.[key] <- casesOf unionsByName.[name] env

        pending <- [ for k in inst.Seen.Keys -> k ] |> List.filter (rendered.ContainsKey >> not)

    line "/// Each union's cases, by `$type`, and each case's wire members. A generic union applied to"
    line "/// an argument that holds objects is its own entry, named by the union and that argument."
    line "let unions: Map<string, Map<string, (string * Shape) list>> ="
    line "    Map.ofList"
    line "        ["

    for name in rendered.Keys |> Seq.sortWith (fun a b -> System.String.CompareOrdinal(a, b)) do
        line (sprintf "            %s," (JsonSerializer.Serialize name))
        line "            Map.ofList"
        line "                ["

        for (t, m) in rendered.[name] |> List.sortBy fst do
            line (sprintf "                    %s, %s" (JsonSerializer.Serialize t) m)

        line "                ]"

    line "        ]"
    sb.ToString()

// ─── Phase 2965: the UpdateProp reach table (WIRE_FORMAT §3.4) ─────────────────

/// Does a value of `t` carry a node? A node, or a list, map or generic argument of one, or a
/// record or union case with a member that does (a `hostOnly` member is never on the wire).
/// Each named record or union is entered once per question, as the four other hosts' own
/// derivations of the same table do (fuaran-rs `holds_node`).
let rec private holdsNode
    (records: Map<string, JsonElement>)
    (unions: Map<string, JsonElement>)
    (seen: System.Collections.Generic.HashSet<string>)
    (t: JsonElement)
    : bool =
    let tag = str t "$type"

    let inner =
        [ for k in [ "of"; "values" ] do
              match t.TryGetProperty k with
              | true, x -> yield x
              | _ -> ()
          match t.TryGetProperty "args" with
          | true, a when a.ValueKind = JsonValueKind.Array -> yield! a.EnumerateArray()
          | _ -> () ]

    let ownerFields () =
        let name = str t "name"

        match tag with
        | "record" when records.ContainsKey name -> [ fieldsOf records.[name] ]
        | "union" when unions.ContainsKey name ->
            [ for c in unions.[name].GetProperty("cases").EnumerateArray() -> fieldsOf c ]
        | _ -> []

    tag = "node"
    || inner |> List.exists (holdsNode records unions seen)
    || ((tag = "record" || tag = "union") && seen.Add(str t "name"))
       && ownerFields ()
          |> List.exists (fun fs ->
              [ for f in fs.EnumerateArray() -> f ]
              |> List.exists (fun f ->
                  str (f.GetProperty "optionality") "$type" <> "hostOnly"
                  && holdsNode records unions seen (f.GetProperty "type")))

/// The PascalCase name an `UpdateProp` path spells a wire member by (§3.4).
let private pascal (name: string) =
    string (System.Char.ToUpperInvariant name.[0]) + name.Substring 1

/// A member whose decode rule is not its type's alone: the reader that names the rule (applied to
/// a neighbour, as `spec.Source`, where the rule reads one); where
/// this host folds the member into another (`Switch.stateKey` is the `State` form of `on`), or the
/// decoder normalises a neighbour on it (a multi-select drops its `value`), the record update that
/// writes it; and where the decoder refuses the value against a neighbour, that refusal as a
/// condition over `x` and `spec` with the message it carries.
type private Rule =
    { Reader: string
      Assign: string option
      Refuse: (string * string) option }

/// The members whose typed write this table owns, as `(kind, wire member, rule)`: groups 1, 3 and 4
/// of the four the reference host's reach lands in (DECISIONS.md D56) - the scalar and scalar-list
/// members no hand arm of `Apply.fs` wrote (Phase 2965), the structured members, each read by the
/// node decoder's own reader for it (Phase 2967), and the members typed by the host's message type,
/// read by that reader at the tree's message type (Phase 2968, D57). Every other reached member is
/// written by its hand arm, or by none yet (group 2), and a member named here has no hand arm. A
/// member with no rule reads through its type's reader.
let private written: (string * string * Rule option) list =
    let plain kind names = [ for n in names -> kind, n, None ]

    let rule kind name reader assign =
        [ kind,
          name,
          Some
              { Reader = reader
                Assign = assign
                Refuse = None } ]

    List.concat
        [ plain "Box" [ "role"; "themeScope" ]
          plain
              "Chart"
              [ "xTitle"
                "yTitle"
                "subtitle"
                "legendPosition"
                "dataLabels"
                "xScale"
                "withheldField"
                "sizeField"
                "pathField" ]
          plain "Custom" [ "moduleId"; "componentId" ]
          rule "Custom" "exposedNodeIds" "ExposedNodeIdsOption" None
          plain "Divider" [ "label"; "orientation" ]
          plain
              "DataGrid"
              [ "sortStateKey"
                "pageStateKey"
                "editStateKey"
                "editOpKey"
                "transferInKey"
                "transferOutKey"
                "windowStateKey" ]
          [ "DataGrid",
            "parentKeyField",
            Some
                { Reader = "NonBlankStringOption"
                  Assign = None
                  Refuse =
                    Some(
                        "x.IsSome && (spec.RowKeyField |> Option.forall System.String.IsNullOrWhiteSpace || x = spec.RowKeyField)",
                        "DataGrid 'parentKeyField' requires a non-blank 'rowKeyField' and must differ from it"
                    ) }
            "DataGrid",
            "expandedStateKey",
            Some
                { Reader = "NonHostStateKeyOption"
                  Assign = None
                  Refuse = None } ]
          rule "DataGrid" "pageSize" "PageSizeOption" None
          plain "Drawing" [ "description"; "title" ]
          plain "Embed" [ "aspectRatio"; "permissions" ]
          [ "Embed",
            "srcDoc",
            Some
                { Reader = "StringOption"
                  Assign = Some "SrcDoc = x; Src = (if Option.isSome x then None else spec.Src)"
                  Refuse = Some("x.IsNone && spec.Src.IsNone", "an Embed carries either 'src' or 'srcDoc'") } ]
          plain "Link" [ "protection" ]
          plain "Mount" [ "capabilities"; "scopeId" ]
          plain "ScrollArea" [ "followEnd" ]
          [ "SplitPanel",
            "weightStateKey",
            Some
                { Reader = "NonHostStateKeyOption"
                  Assign = None
                  Refuse = None }
            "SplitPanel",
            "collapsedStateKey",
            Some
                { Reader = "NonHostStateKeyOption"
                  Assign = None
                  Refuse = None }
            "SplitPanel",
            "minWeight",
            Some
                { Reader = "SplitWeightBoundOption"
                  Assign = None
                  Refuse =
                    Some(
                        "x.IsSome && (x.Value > (spec.MaxWeight |> Option.defaultValue 0.95))",
                        "SplitPanel 'minWeight' must not exceed 'maxWeight'"
                    ) }
            "SplitPanel",
            "maxWeight",
            Some
                { Reader = "SplitWeightBoundOption"
                  Assign = None
                  Refuse =
                    Some(
                        "x.IsSome && ((spec.MinWeight |> Option.defaultValue 0.05) > x.Value)",
                        "SplitPanel 'maxWeight' must not be less than 'minWeight'"
                    ) } ]
          [ "Select",
            "multiple",
            Some
                { Reader = "Bool"
                  Assign = Some "Multiple = x; Value = (if x then None else spec.Value)"
                  Refuse = Some("not x && spec.Value.IsNone", "a single-select carries a value") } ]
          rule "Switch" "autoAdvanceMs" "AutoAdvanceMsOption" None
          rule "Switch" "stateKey" "String" (Some "On = Binding.State(x, None)")
          plain "Tabs" [ "tabTags" ]
          plain "Tree" [ "expandedStateKey"; "selectionStateKey" ]
          // Group 3 (Phase 2967): the structured members.
          plain "Box" [ "layout" ]
          rule "Button" "affordance" "ButtonAffordanceOption" None
          plain "Chart" [ "valueFormat"; "annotations"; "scale"; "interval"; "sortBy" ]
          plain "Custom" [ "props"; "contentHash" ]
          plain "DataGrid" [ "defaultSort"; "staticRows" ]
          plain "Drawing" [ "handles"; "manipulation"; "shapes"; "style"; "viewBox" ]
          plain "FragmentDecl" [ "holes"; "effect" ]
          plain "Image" [ "srcSet" ]
          plain "Markdown" [ "citations" ]
          plain "Media" [ "kind"; "tracks" ]
          plain "Metric" [ "comparisons" ]
          plain "Mount" [ "channel" ]
          rule "Select" "affordance" "SelectAffordanceOption" None
          rule "Select" "groups" "SelectOptionGroupListOf spec.Source" None
          plain "Tabs" [ "tabHeaders" ]
          plain "Tree" [ "items" ]
          // Group 4 (Phase 2968): the members typed by the host's message type.
          plain "Box" [ "keyBindings" ]
          [ "Button",
            "onClick",
            Some
                { Reader = "ActionOption"
                  Assign = None
                  Refuse =
                    Some("x.IsNone && List.isEmpty spec.Menu", "a Button carries 'onClick' or a non-empty 'menu'") }
            "Button",
            "menu",
            Some
                { Reader = "ButtonMenuItemList"
                  Assign = None
                  Refuse =
                    Some("List.isEmpty x && spec.OnClick.IsNone", "a Button carries 'onClick' or a non-empty 'menu'") } ]
          plain "DataGrid" [ "columns" ]
          plain "Filters" [ "items" ]
          plain "Form" [ "fields"; "onSubmit" ]
          plain "Modal" [ "onDismiss" ] ]

/// The `JsonDecode.Coerce` reader of a member's type: the type's name (`String`, `Int`, `Bool`,
/// `Float`, `JVal` for verbatim JSON, an enum's, a union's or a record's own), then `List` per list
/// level or `Map` per map level, then `Option` where the member is optional. A type with no such
/// name has no typed write here.
let rec private readerName (t: JsonElement) : string =
    match str t "$type" with
    | "str" -> "String"
    | "int" -> "Int"
    | "float" -> "Float"
    | "bool" -> "Bool"
    | "enum" -> str t "name"
    | "json" -> "JVal"
    | "union" when str t "name" <> "Binding" -> str t "name"
    | "record" -> str t "name"
    | "list" -> readerName (t.GetProperty "of") + "List"
    | "map" -> readerName (t.GetProperty "values") + "Map"
    | other -> failwithf "UpdatePropReach: no typed write for a member of type '%s'" other

/// The F# source of `src/Fuaran.UI.Ops/UpdatePropReach.fs` for the given `idl.json` text.
let renderUpdatePropReach (idlJson: string) : string =
    use doc = JsonDocument.Parse idlJson
    let root = doc.RootElement
    let sb = StringBuilder()
    let line (s: string) = sb.Append(s).Append('\n') |> ignore

    let byName (section: string) =
        [ for e in root.GetProperty(section).EnumerateArray() -> str e "name", e ]
        |> Map.ofList

    let records, unions = byName "records", byName "unions"

    let kinds =
        [ for k in root.GetProperty("kinds").EnumerateArray() ->
              str k "tag", [ for f in (fieldsOf k).EnumerateArray() -> f ] ]
        |> List.sortBy fst

    let reach (f: JsonElement) =
        let t = f.GetProperty "type"

        if
            str (f.GetProperty "optionality") "$type" = "hostOnly"
            || str t "$type" = "fn"
            || holdsNode records unions (System.Collections.Generic.HashSet()) t
        then
            "Reach.Excluded"
        elif str t "$type" = "union" && str t "name" = "Binding" then
            "Reach.Binding"
        else
            "Reach.Reached"

    [ "// GENERATED from src/Fuaran.UI.Idl/idl.json by src/Fuaran.UI.Idl/WireShapes.fs. Do not edit by hand:"
      "// FUARAN_REGEN=1 dotnet run --project src/Fuaran.UI.Idl.Tests rewrites it, and the same suite fails"
      "// when it drifts. Which members a top-level UpdateProp reaches (WIRE_FORMAT §3.4), and the typed"
      "// write of each member this table owns (Phases 2965, 2967 and 2968, DECISIONS.md D56 and D57)."
      "module internal Fuaran.UI.Ops.UpdatePropReach"
      ""
      "open Fuaran.UI.Types"
      ""
      "/// How a top-level `UpdateProp` meets a member its kind declares."
      "[<RequireQualifiedAccess>]"
      "type Reach ="
      "    /// Reached: the value is read by the member's own decode rule."
      "    | Reached"
      "    /// Reached, and binding-typed: it applies as the `ReplaceBinding` naming the member as its slot."
      "    | Binding"
      "    /// Not reached: a closure-typed or host-only member, or one whose value can carry a node. An"
      "    /// `UpdateProp` naming one is refused with `PathNotSupportedYet` (Phase 2950)."
      "    | Excluded"
      ""
      "/// Each kind's declared members, by `$type`, under the PascalCase name an `UpdateProp` path spells."
      "/// A name absent here is not declared: an `UpdateProp` naming it is `FieldNotFound`, unless the"
      "/// apply engine still reaches it under a retired name (§3.4)."
      "let members: Map<string, Map<string, Reach>> ="
      "    Map.ofList"
      "        [" ]
    |> List.iter line

    for (tag, fields) in kinds do
        let rows =
            fields
            |> List.map (fun f -> sprintf "%s, %s" (JsonSerializer.Serialize(pascal (str f "name"))) (reach f))
            |> List.sort
            |> String.concat "; "

        line (sprintf "            %s, Map.ofList [ %s ]" (JsonSerializer.Serialize tag) rows)

    [ "        ]"
      ""
      "/// The coercion a typed write reads its value through: the apply engine's own, which takes an"
      "/// in-process value of the member's type as it is and reads a wire value by the named reader."
      "type IRead ="
      "    abstract Read<'T> : read: (obj -> Result<'T, JsonDecode.DecodeError>) * value: obj -> Result<'T, string>"
      ""
      "/// The typed write of a member this table owns, by the PascalCase name: `None` when it owns no"
      "/// member `field` of the kind, and otherwise the written kind, or why the value does not read."
      "let write (read: IRead) (field: string) (v: obj) (kind: NodeKind<'Msg>) : Result<NodeKind<'Msg>, string> option ="
      "    match kind, field with" ]
    |> List.iter line

    for (tag, name, rule) in written |> List.sortBy (fun (k, n, _) -> k, pascal n) do
        let f =
            match
                kinds
                |> List.tryFind (fst >> (=) tag)
                |> Option.bind (snd >> List.tryFind (fun f -> str f "name" = name))
            with
            | Some f -> f
            | None -> failwithf "UpdatePropReach: %s declares no member '%s'" tag name

        if reach f <> "Reach.Reached" then
            failwithf "UpdatePropReach: %s.%s is not a reached value member" tag name

        let reader, assign, refuse =
            match rule with
            | Some r -> r.Reader, r.Assign |> Option.defaultValue (sprintf "%s = x" (pascal name)), r.Refuse
            | None ->
                let optional = str (f.GetProperty "optionality") "$type" = "optional"

                readerName (f.GetProperty "type") + (if optional then "Option" else ""),
                sprintf "%s = x" (pascal name),
                None

        line (sprintf "    | NodeKind.%s spec, %s ->" tag (JsonSerializer.Serialize(pascal name)))
        line "        Some("
        line (sprintf "            read.Read(JsonDecode.Coerce.try%s, v)" reader)

        match refuse with
        | Some(cond, message) ->
            line (
                sprintf
                    "            |> Result.bind (fun x -> if %s then Error %s else Ok x)"
                    cond
                    (JsonSerializer.Serialize message)
            )
        | None -> ()

        line (sprintf "            |> Result.map (fun x -> NodeKind.%s { spec with %s })" tag assign)
        line "        )"

    line "    | _ -> None"
    sb.ToString()
