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
