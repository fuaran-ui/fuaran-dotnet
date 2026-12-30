namespace Fuaran.UI.Profiles

open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.KindPolicy
open Fuaran.UI.Ops
open Fuaran.UI.Ops.Types

/// Canonical JSON representation of a named subset of the Fuaran UI wire language.
///
/// A profile is pure data: it names the optional node-envelope traits, the admitted
/// node kinds and the fields of each, the binding forms, the data-source forms,
/// and the compute pipeline verbs and expression forms a binding may use.
type ProfileDocument =
    {
        /// Schema version of the profile document (`1`).
        Version: int
        /// Stable identifier of the profile, cited in refusals and generated schema identifiers.
        Name: string
        /// Concise overview of the profile's purpose and scope, included in generated tool metadata.
        Summary: string
        /// Whether the profile's contents are marked draft and subject to revision from evaluation findings.
        Draft: bool
        /// Optional provenance or scope note included in generated tool descriptions.
        Notes: string option
        /// Admitted optional node-envelope wire fields.
        NodeFields: string list
        /// Admitted wire node kinds mapped to the admitted wire fields of each.
        Kinds: Map<string, string list>
        /// Admitted wire binding forms.
        Bindings: string list
        /// Admitted data-source forms inside pipeline bindings and steps.
        DataSources: string list
        /// Admitted pipeline step verbs.
        PipelineVerbs: string list
        /// Admitted column and scalar expression forms.
        ExprForms: string list
    }

/// Reason a profile JSON document failed structural decoding.
[<RequireQualifiedAccess>]
type ProfileCodecErrorCode =
    | MalformedJson
    | WrongType
    | MissingMember
    | UnknownMember
    | UnsupportedVersion
    | EmptyValue
    | DuplicateEntry

/// Structural decode refusal for a profile JSON document.
type ProfileCodecError =
    { Code: ProfileCodecErrorCode
      Path: string
      Message: string }

/// Reason a profile document failed validation against the language's type model.
[<RequireQualifiedAccess>]
type ProfileLoadErrorCode =
    | CodecError
    | EmptyKinds
    | EmptyBindings
    | UnknownNodeField
    | UnknownKind
    | UnknownField
    | MissingRequiredField
    | UnknownBinding
    | UnknownDataSource
    | EmptyDataSources
    | UnknownPipelineVerb
    | UnknownExprForm
    | EmptyExprForms

/// Refusal returned when loading or checking a profile against the language's type model.
type ProfileLoadError =
    { Code: ProfileLoadErrorCode
      Profile: string
      Construct: string
      Path: string
      Message: string }

type internal LoadedProfileState =
    { Document: ProfileDocument
      NodeFieldSet: Set<string>
      KindFieldSets: Map<string, Set<string>>
      BindingSet: Set<string>
      DataSourceSet: Set<string>
      PipelineVerbSet: Set<string>
      ExprFormSet: Set<string>
      Policy: DecodePolicy }

/// A profile verified against the language's type model. Minted only by `Profile.check`
/// and `Profile.load`, so downstream decode and schema-generation calls operate over a
/// known-valid subset of the language.
type LoadedProfile = private LoadedProfile of LoadedProfileState

/// Reason a wire document was refused when decoded under a `LoadedProfile`.
[<RequireQualifiedAccess>]
type ProfileDecodeErrorCode =
    | WireDecode
    | KindNotAdmitted
    | NodeFieldNotAdmitted
    | KindFieldNotAdmitted
    | UnknownWireMember
    | BindingNotAdmitted
    | DataSourceNotAdmitted
    | PipelineVerbNotAdmitted
    | ExprFormNotAdmitted

/// Refusal returned when decoding a wire document under a `LoadedProfile`.
type ProfileDecodeError =
    { Code: ProfileDecodeErrorCode
      Profile: string
      Construct: string option
      Path: string
      Message: string
      WireError: JsonDecode.DecodeError option }

/// Functions for encoding, loading, enforcing and projecting language profiles.
module Profile =

    [<Literal>]
    let private DocumentDiscriminator = "LanguageProfile"

    [<Literal>]
    let private SupportedDocumentVersion = 1

    let private sortDistinct (xs: string list) : string list = xs |> Set.ofList |> Set.toList

    let private describeJsonKind (v: JVal) : string =
        match v with
        | JStr _ -> "a string"
        | JInt _ -> "an integer"
        | JFloat _ -> "a number"
        | JBool _ -> "a boolean"
        | JArr _ -> "an array"
        | JObj _ -> "an object"

    let private codecFail
        (code: ProfileCodecErrorCode)
        (path: string)
        (message: string)
        : Result<'a, ProfileCodecError> =
        Error
            { Code = code
              Path = path
              Message = message }

    let private declaredDocumentMembers: string list =
        [ "$type"
          "version"
          "name"
          "summary"
          "draft"
          "notes"
          "nodeFields"
          "kinds"
          "bindings"
          "dataSources"
          "pipelineVerbs"
          "exprForms" ]

    let private readObjectMembers
        (path: string)
        (allowed: string list option)
        (v: JVal)
        : Result<Map<string, JVal>, ProfileCodecError> =
        match v with
        | JObj fields ->
            let duplicateKey =
                fields
                |> List.fold
                    (fun (seen: Set<string>, dup: string option) (k, _) ->
                        match dup with
                        | Some _ -> seen, dup
                        | None ->
                            if Set.contains k seen then
                                seen, Some k
                            else
                                Set.add k seen, None)
                    (Set.empty, None)
                |> snd

            match duplicateKey with
            | Some k -> codecFail ProfileCodecErrorCode.DuplicateEntry $"{path}.{k}" $"duplicate object member '{k}'"
            | None ->
                let unknownKey =
                    match allowed with
                    | None -> None
                    | Some decl -> fields |> List.tryFind (fun (k, _) -> not (List.contains k decl))

                match unknownKey with
                | Some(k, _) ->
                    codecFail
                        ProfileCodecErrorCode.UnknownMember
                        $"{path}.{k}"
                        $"'{k}' is not a declared member of {DocumentDiscriminator}"
                | None -> Ok(Map.ofList fields)
        | other -> codecFail ProfileCodecErrorCode.WrongType path $"expected an object, found {describeJsonKind other}"

    let private requireMember (path: string) (key: string) (m: Map<string, JVal>) : Result<JVal, ProfileCodecError> =
        match Map.tryFind key m with
        | Some v -> Ok v
        | None -> codecFail ProfileCodecErrorCode.MissingMember $"{path}.{key}" $"the required member '{key}' is absent"

    let private asNonEmptyString (path: string) (v: JVal) : Result<string, ProfileCodecError> =
        match v with
        | JStr s ->
            if System.String.IsNullOrWhiteSpace s then
                codecFail ProfileCodecErrorCode.EmptyValue path "expected a non-empty string"
            else
                Ok s
        | other -> codecFail ProfileCodecErrorCode.WrongType path $"expected a string, found {describeJsonKind other}"

    let private asInt (path: string) (v: JVal) : Result<int, ProfileCodecError> =
        match v with
        | JInt n -> Ok n
        | other -> codecFail ProfileCodecErrorCode.WrongType path $"expected an integer, found {describeJsonKind other}"

    let private asBool (path: string) (v: JVal) : Result<bool, ProfileCodecError> =
        match v with
        | JBool b -> Ok b
        | other -> codecFail ProfileCodecErrorCode.WrongType path $"expected a boolean, found {describeJsonKind other}"

    let private asDistinctStringList (path: string) (v: JVal) : Result<string list, ProfileCodecError> =
        match v with
        | JArr items ->
            let rec loop (idx: int) (seen: Set<string>) (acc: string list) (rest: JVal list) =
                match rest with
                | [] -> Ok(List.rev acc)
                | head :: tail ->
                    let itemPath = $"{path}[{idx}]"

                    match asNonEmptyString itemPath head with
                    | Error e -> Error e
                    | Ok s ->
                        if Set.contains s seen then
                            codecFail
                                ProfileCodecErrorCode.DuplicateEntry
                                itemPath
                                $"duplicate entry '{s}' in list at {path}"
                        else
                            loop (idx + 1) (Set.add s seen) (s :: acc) tail

            loop 0 Set.empty [] items
        | other ->
            codecFail
                ProfileCodecErrorCode.WrongType
                path
                $"expected an array of strings, found {describeJsonKind other}"

    let private asKindsMap (path: string) (v: JVal) : Result<Map<string, string list>, ProfileCodecError> =
        readObjectMembers path None v
        |> Result.bind (fun entries ->
            let pairs = Map.toList entries

            let rec loop (acc: (string * string list) list) (rest: (string * JVal) list) =
                match rest with
                | [] -> Ok(Map.ofList (List.rev acc))
                | (k, fv) :: tail ->
                    if System.String.IsNullOrWhiteSpace k then
                        codecFail ProfileCodecErrorCode.EmptyValue path "kind name in 'kinds' must not be empty"
                    else
                        match asDistinctStringList $"{path}.{k}" fv with
                        | Error e -> Error e
                        | Ok fields -> loop ((k, fields) :: acc) tail

            loop [] pairs)

    /// Encode a `ProfileDocument` to canonical cross-host JSON bytes (`\n`-free single-line canonical JSON
    /// with Ordinal-sorted object keys and Ordinal-sorted construct lists).
    let encodeDocument (doc: ProfileDocument) : string =
        let kindsObj =
            doc.Kinds
            |> Map.toList
            |> List.sortBy fst
            |> List.map (fun (k, fs) -> k, JArr(sortDistinct fs |> List.map JStr))
            |> JObj

        let fields =
            [ Some("version", JInt doc.Version)
              Some("name", JStr doc.Name)
              Some("summary", JStr doc.Summary)
              Some("draft", JBool doc.Draft)
              doc.Notes |> Option.map (fun n -> "notes", JStr n)
              Some("nodeFields", JArr(sortDistinct doc.NodeFields |> List.map JStr))
              Some("kinds", kindsObj)
              Some("bindings", JArr(sortDistinct doc.Bindings |> List.map JStr))
              Some("dataSources", JArr(sortDistinct doc.DataSources |> List.map JStr))
              Some("pipelineVerbs", JArr(sortDistinct doc.PipelineVerbs |> List.map JStr))
              Some("exprForms", JArr(sortDistinct doc.ExprForms |> List.map JStr)) ]
            |> List.choose id

        Canonical.write Rendering.CrossHost (Canonical.typed DocumentDiscriminator fields)

    type private ResultBuilder() =
        member _.Bind(x: Result<'a, 'e>, f: 'a -> Result<'b, 'e>) : Result<'b, 'e> = Result.bind f x
        member _.Return(x: 'a) : Result<'a, 'e> = Ok x
        member _.ReturnFrom(x: Result<'a, 'e>) : Result<'a, 'e> = x

    let private result = ResultBuilder()

    /// Decode a `ProfileDocument` from JSON text, refusing unknown or missing members,
    /// duplicate list entries and unsupported document versions.
    let decodeDocument (json: string) : Result<ProfileDocument, ProfileCodecError> =
        match Json.parse json with
        | Error err -> codecFail ProfileCodecErrorCode.MalformedJson "$" err
        | Ok root ->
            result {
                let! m = readObjectMembers "$" (Some declaredDocumentMembers) root
                let! discVal = requireMember "$" "$type" m
                let! disc = asNonEmptyString "$.$type" discVal

                if disc <> DocumentDiscriminator then
                    return!
                        codecFail
                            ProfileCodecErrorCode.WrongType
                            "$.$type"
                            $"expected $type '{DocumentDiscriminator}', found '{disc}'"
                else
                    let! verVal = requireMember "$" "version" m
                    let! ver = asInt "$.version" verVal

                    if ver <> SupportedDocumentVersion then
                        return!
                            codecFail
                                ProfileCodecErrorCode.UnsupportedVersion
                                "$.version"
                                $"unsupported profile document version {ver}; expected {SupportedDocumentVersion}"
                    else
                        let! nameVal = requireMember "$" "name" m
                        let! pName = asNonEmptyString "$.name" nameVal
                        let! summaryVal = requireMember "$" "summary" m
                        let! summary = asNonEmptyString "$.summary" summaryVal
                        let! draftVal = requireMember "$" "draft" m
                        let! isDraft = asBool "$.draft" draftVal

                        let! notes =
                            match Map.tryFind "notes" m with
                            | None -> Ok None
                            | Some nv -> asNonEmptyString "$.notes" nv |> Result.map Some

                        let! nfVal = requireMember "$" "nodeFields" m
                        let! nodeFields = asDistinctStringList "$.nodeFields" nfVal
                        let! kindsVal = requireMember "$" "kinds" m
                        let! kinds = asKindsMap "$.kinds" kindsVal
                        let! bindingsVal = requireMember "$" "bindings" m
                        let! bindings = asDistinctStringList "$.bindings" bindingsVal
                        let! dsVal = requireMember "$" "dataSources" m
                        let! dataSources = asDistinctStringList "$.dataSources" dsVal
                        let! pvVal = requireMember "$" "pipelineVerbs" m
                        let! pipelineVerbs = asDistinctStringList "$.pipelineVerbs" pvVal
                        let! efVal = requireMember "$" "exprForms" m
                        let! exprForms = asDistinctStringList "$.exprForms" efVal

                        return
                            { Version = ver
                              Name = pName
                              Summary = summary
                              Draft = isDraft
                              Notes = notes
                              NodeFields = nodeFields
                              Kinds = kinds
                              Bindings = bindings
                              DataSources = dataSources
                              PipelineVerbs = pipelineVerbs
                              ExprForms = exprForms }
            }

    let private loadFail
        (code: ProfileLoadErrorCode)
        (profileName: string)
        (construct: string)
        (path: string)
        (message: string)
        : Result<'a, ProfileLoadError> =
        Error
            { Code = code
              Profile = profileName
              Construct = construct
              Path = path
              Message = message }

    /// Check a `ProfileDocument` against the language's wire type model and return a `LoadedProfile`.
    /// Any node kind, node field, kind field, binding form, data-source form, pipeline verb or
    /// expression form the language does not have is refused by name.
    let check (doc: ProfileDocument) : Result<LoadedProfile, ProfileLoadError> =
        let vocab = SchemaGen.languageVocabulary
        let pName = doc.Name

        let checkMembership
            (code: ProfileLoadErrorCode)
            (categoryLabel: string)
            (pathPrefix: string)
            (known: Set<string>)
            (items: string list)
            : Result<Set<string>, ProfileLoadError> =
            match items |> List.tryFindIndex (fun x -> not (Set.contains x known)) with
            | Some idx ->
                let bad = items[idx]

                loadFail
                    code
                    pName
                    bad
                    $"{pathPrefix}[{idx}]"
                    $"profile '{pName}' names unknown {categoryLabel} '{bad}' at {pathPrefix}[{idx}]"
            | None -> Ok(Set.ofList items)

        if Map.isEmpty doc.Kinds then
            loadFail
                ProfileLoadErrorCode.EmptyKinds
                pName
                "kinds"
                "$.kinds"
                $"profile '{pName}' must admit at least one node kind in 'kinds'"
        elif List.isEmpty doc.Bindings then
            loadFail
                ProfileLoadErrorCode.EmptyBindings
                pName
                "bindings"
                "$.bindings"
                $"profile '{pName}' must admit at least one binding form in 'bindings'"
        else
            checkMembership
                ProfileLoadErrorCode.UnknownNodeField
                "node field"
                "$.nodeFields"
                vocab.NodeFields
                doc.NodeFields
            |> Result.bind (fun nodeFieldSet ->
                let kindEntries = Map.toList doc.Kinds

                let rec checkKinds (acc: (string * Set<string>) list) (rest: (string * string list) list) =
                    match rest with
                    | [] -> Ok(Map.ofList (List.rev acc))
                    | (kName, kFields) :: tail ->
                        match Map.tryFind kName vocab.Kinds with
                        | None ->
                            loadFail
                                ProfileLoadErrorCode.UnknownKind
                                pName
                                kName
                                $"$.kinds.{kName}"
                                $"profile '{pName}' names unknown node kind '{kName}' at $.kinds.{kName}"
                        | Some kv ->
                            match kFields |> List.tryFindIndex (fun f -> not (Set.contains f kv.AllFields)) with
                            | Some idx ->
                                let badField = kFields[idx]

                                loadFail
                                    ProfileLoadErrorCode.UnknownField
                                    pName
                                    badField
                                    $"$.kinds.{kName}[{idx}]"
                                    $"profile '{pName}' names unknown field '{badField}' on node kind '{kName}' at $.kinds.{kName}[{idx}]"
                            | None ->
                                let fSet = Set.ofList kFields
                                let missingReq = Set.difference kv.RequiredFields fSet

                                if not (Set.isEmpty missingReq) then
                                    let firstMissing = missingReq |> Set.toList |> List.head

                                    loadFail
                                        ProfileLoadErrorCode.MissingRequiredField
                                        pName
                                        firstMissing
                                        $"$.kinds.{kName}"
                                        $"profile '{pName}' admits node kind '{kName}' without its wire-required field '{firstMissing}'"
                                else
                                    let unsatisfiedGroup =
                                        kv.AnyOfRequired
                                        |> List.tryFind (fun grp -> Set.isEmpty (Set.intersect grp fSet))

                                    match unsatisfiedGroup with
                                    | Some grp ->
                                        let joined = grp |> Set.toList |> String.concat " | "

                                        loadFail
                                            ProfileLoadErrorCode.MissingRequiredField
                                            pName
                                            joined
                                            $"$.kinds.{kName}"
                                            $"profile '{pName}' admits node kind '{kName}' without admitting at least one of its required fields ({joined})"
                                    | None -> checkKinds ((kName, fSet) :: acc) tail

                checkKinds [] kindEntries
                |> Result.bind (fun kindFieldSets ->
                    checkMembership
                        ProfileLoadErrorCode.UnknownBinding
                        "binding form"
                        "$.bindings"
                        vocab.Bindings
                        doc.Bindings
                    |> Result.bind (fun bindingSet ->
                        checkMembership
                            ProfileLoadErrorCode.UnknownDataSource
                            "data-source form"
                            "$.dataSources"
                            vocab.DataSources
                            doc.DataSources
                        |> Result.bind (fun dataSourceSet ->
                            checkMembership
                                ProfileLoadErrorCode.UnknownPipelineVerb
                                "pipeline verb"
                                "$.pipelineVerbs"
                                vocab.PipelineVerbs
                                doc.PipelineVerbs
                            |> Result.bind (fun pipelineVerbSet ->
                                checkMembership
                                    ProfileLoadErrorCode.UnknownExprForm
                                    "expression form"
                                    "$.exprForms"
                                    vocab.ExprForms
                                    doc.ExprForms
                                |> Result.bind (fun exprFormSet ->
                                    let usesPipeline =
                                        not (Set.isEmpty (Set.intersect bindingSet vocab.PipelineBindingForms))

                                    let hasLiveSource =
                                        not (Set.isEmpty (Set.intersect bindingSet vocab.LiveSourceBindingForms))

                                    let usesScalarExpr =
                                        not (Set.isEmpty (Set.intersect bindingSet vocab.ScalarExprBindingForms))

                                    let usesPipelineExpr =
                                        usesPipeline
                                        && not (
                                            Set.isEmpty (Set.intersect pipelineVerbSet vocab.ExprBearingVerbs)
                                        )

                                    let scalarAdmittedExprs = Set.difference exprFormSet vocab.RowScopedExprForms

                                    if usesPipeline && Set.isEmpty dataSourceSet && not hasLiveSource then
                                        loadFail
                                            ProfileLoadErrorCode.EmptyDataSources
                                            pName
                                            "dataSources"
                                            "$.dataSources"
                                            $"profile '{pName}' admits a pipeline binding form with empty 'dataSources' and no live-channel binding"
                                    elif usesScalarExpr && Set.isEmpty scalarAdmittedExprs then
                                        loadFail
                                            ProfileLoadErrorCode.EmptyExprForms
                                            pName
                                            "exprForms"
                                            "$.exprForms"
                                            $"profile '{pName}' admits a scalar expression binding form without any row-independent entry in 'exprForms'"
                                    elif usesPipelineExpr && Set.isEmpty exprFormSet then
                                        loadFail
                                            ProfileLoadErrorCode.EmptyExprForms
                                            pName
                                            "exprForms"
                                            "$.exprForms"
                                            $"profile '{pName}' admits expression-bearing pipeline verbs with empty 'exprForms'"
                                    else
                                        let admittedKinds = kindFieldSets |> Map.toList |> List.map fst

                                        Ok(
                                            LoadedProfile
                                                { Document = doc
                                                  NodeFieldSet = nodeFieldSet
                                                  KindFieldSets = kindFieldSets
                                                  BindingSet = bindingSet
                                                  DataSourceSet = dataSourceSet
                                                  PipelineVerbSet = pipelineVerbSet
                                                  ExprFormSet = exprFormSet
                                                  Policy = DecodePolicy.admitting pName admittedKinds }
                                        )))))))

    /// Parse a profile JSON document and validate every construct it names against the language's type model.
    let load (json: string) : Result<LoadedProfile, ProfileLoadError> =
        match decodeDocument json with
        | Error ce ->
            Error
                { Code = ProfileLoadErrorCode.CodecError
                  Profile = ""
                  Construct = ""
                  Path = ce.Path
                  Message = ce.Message }
        | Ok doc -> check doc

    /// The checked `ProfileDocument` underlying a `LoadedProfile`.
    let document (LoadedProfile profile: LoadedProfile) : ProfileDocument = profile.Document

    /// The profile's declared name.
    let name (LoadedProfile profile: LoadedProfile) : string = profile.Document.Name

    /// Project a `LoadedProfile` onto a `Fuaran.UI.KindPolicy.DecodePolicy` for callers
    /// such as `PreEmitValidate.validateWithPolicy`.
    let toDecodePolicy (LoadedProfile profile: LoadedProfile) : DecodePolicy = profile.Policy

    let private decodeWith
        (decodeWire: DecodePolicy -> string -> Result<'T, JsonDecode.DecodeError>)
        (LoadedProfile profile: LoadedProfile)
        (json: string)
        : Result<'T, ProfileDecodeError> =
        let pName = profile.Document.Name

        let firstViolation (rootJVal: JVal) : ProfileDecodeError option =
            SchemaGen.collectNodeConstructs rootJVal
            |> List.tryPick (fun c ->
                match c.Kind with
                | SchemaGen.WireConstructKind.NodeKind ->
                    if Map.containsKey c.Name profile.KindFieldSets then
                        None
                    else
                        Some
                            { Code = ProfileDecodeErrorCode.KindNotAdmitted
                              Profile = pName
                              Construct = Some c.Name
                              Path = c.Path
                              Message = $"profile '{pName}' does not admit node kind '{c.Name}' at {c.Path}"
                              WireError = None }
                | SchemaGen.WireConstructKind.NodeField ->
                    if Set.contains c.Name profile.NodeFieldSet then
                        None
                    else
                        Some
                            { Code = ProfileDecodeErrorCode.NodeFieldNotAdmitted
                              Profile = pName
                              Construct = Some c.Name
                              Path = c.Path
                              Message = $"profile '{pName}' does not admit node field '{c.Name}' at {c.Path}"
                              WireError = None }
                | SchemaGen.WireConstructKind.KindField kindTag ->
                    let allowedForKind =
                        Map.tryFind kindTag profile.KindFieldSets |> Option.defaultValue Set.empty

                    if Set.contains c.Name allowedForKind then
                        None
                    else
                        Some
                            { Code = ProfileDecodeErrorCode.KindFieldNotAdmitted
                              Profile = pName
                              Construct = Some c.Name
                              Path = c.Path
                              Message =
                                $"profile '{pName}' does not admit field '{c.Name}' on node kind '{kindTag}' at {c.Path}"
                              WireError = None }
                | SchemaGen.WireConstructKind.UnknownMember holder ->
                    Some
                        { Code = ProfileDecodeErrorCode.UnknownWireMember
                          Profile = pName
                          Construct = Some c.Name
                          Path = c.Path
                          Message =
                            $"profile '{pName}' does not admit undeclared member '{c.Name}' on '{holder}' at {c.Path}"
                          WireError = None }
                | SchemaGen.WireConstructKind.BindingForm ->
                    if Set.contains c.Name profile.BindingSet then
                        None
                    else
                        Some
                            { Code = ProfileDecodeErrorCode.BindingNotAdmitted
                              Profile = pName
                              Construct = Some c.Name
                              Path = c.Path
                              Message = $"profile '{pName}' does not admit binding form '{c.Name}' at {c.Path}"
                              WireError = None }
                | SchemaGen.WireConstructKind.DataSourceForm ->
                    if Set.contains c.Name profile.DataSourceSet then
                        None
                    else
                        Some
                            { Code = ProfileDecodeErrorCode.DataSourceNotAdmitted
                              Profile = pName
                              Construct = Some c.Name
                              Path = c.Path
                              Message = $"profile '{pName}' does not admit data-source form '{c.Name}' at {c.Path}"
                              WireError = None }
                | SchemaGen.WireConstructKind.PipelineVerb ->
                    if Set.contains c.Name profile.PipelineVerbSet then
                        None
                    else
                        Some
                            { Code = ProfileDecodeErrorCode.PipelineVerbNotAdmitted
                              Profile = pName
                              Construct = Some c.Name
                              Path = c.Path
                              Message = $"profile '{pName}' does not admit pipeline verb '{c.Name}' at {c.Path}"
                              WireError = None }
                | SchemaGen.WireConstructKind.ExprForm ->
                    if Set.contains c.Name profile.ExprFormSet then
                        None
                    else
                        Some
                            { Code = ProfileDecodeErrorCode.ExprFormNotAdmitted
                              Profile = pName
                              Construct = Some c.Name
                              Path = c.Path
                              Message = $"profile '{pName}' does not admit expression form '{c.Name}' at {c.Path}"
                              WireError = None })

        let wireHardError (code: string) =
            code = "INVALID_JSON"
            || code = "LIMIT_EXCEEDED"
            || code = "WRONG_NODE_KIND"
            || code = "EMPTY_NODE_ID"

        match decodeWire profile.Policy json with
        | Error we when not (wireHardError we.Code) ->
            match Json.parse json |> Result.toOption |> Option.bind firstViolation with
            | Some err -> Error { err with WireError = Some we }
            | None ->
                let errCode =
                    if we.Code = "KIND_NOT_ADMITTED" then
                        ProfileDecodeErrorCode.KindNotAdmitted
                    else
                        ProfileDecodeErrorCode.WireDecode

                Error
                    { Code = errCode
                      Profile = pName
                      Construct = None
                      Path = we.Path
                      Message = $"profile '{pName}': wire decode failed at {we.Path} ({we.Code}): {we.Message}"
                      WireError = Some we }
        | Error we ->
            Error
                { Code = ProfileDecodeErrorCode.WireDecode
                  Profile = pName
                  Construct = None
                  Path = we.Path
                  Message = $"profile '{pName}': wire decode failed at {we.Path} ({we.Code}): {we.Message}"
                  WireError = Some we }
        | Ok decodedNode ->
            match Json.parse json with
            | Error parseErr ->
                Error
                    { Code = ProfileDecodeErrorCode.WireDecode
                      Profile = pName
                      Construct = None
                      Path = "$"
                      Message = $"profile '{pName}': JSON parse failed: {parseErr}"
                      WireError = None }
            | Ok rootJVal ->
                match firstViolation rootJVal with
                | Some err -> Error err
                | None -> Ok decodedNode

    /// Decode a wire `Node` JSON document into `Node<obj>` under `profile`, refusing any
    /// construct outside the profile with the profile's name, the offending construct and its path.
    let decodeNodeObj (profile: LoadedProfile) (json: string) : Result<Node<obj>, ProfileDecodeError> =
        decodeWith JsonDecode.decodeNodeObjWithPolicy profile json

    /// Decode a wire `Node` JSON document into `WireTree` under `profile`, refusing any
    /// construct outside the profile with the profile's name, the offending construct and its path.
    let decodeNode (profile: LoadedProfile) (json: string) : Result<WireTree, ProfileDecodeError> =
        decodeWith JsonDecode.decodeNodeWithPolicy profile json

    /// Generate a closed, `Node`-rooted Draft 2020-12 tool JSON Schema from `profile`
    /// through `Fuaran.UI.Ops.SchemaGen`.
    let generateToolSchema (LoadedProfile profile: LoadedProfile) : string =
        let doc = profile.Document
        let statusSuffix = if doc.Draft then " (draft)" else ""

        SchemaGen.subsetNodeSchema
            { SchemaId = $"https://fuaran.dev/wire-format/v1/profiles/{doc.Name}.schema.json"
              Title = $"Fuaran UI profile '{doc.Name}'{statusSuffix}"
              Description = doc.Summary
              NodeFields = profile.NodeFieldSet
              Kinds = profile.KindFieldSets
              Bindings = profile.BindingSet
              DataSources = profile.DataSourceSet
              PipelineVerbs = profile.PipelineVerbSet
              ExprForms = profile.ExprFormSet }

    /// Generate a concise, deterministic Markdown tool description from `profile`.
    let generateDescription (LoadedProfile profile: LoadedProfile) : string =
        let doc = profile.Document
        let vocab = SchemaGen.languageVocabulary
        let statusTag = if doc.Draft then " [draft]" else ""

        let formatInlineList (xs: string list) : string =
            match sortDistinct xs with
            | [] -> "_(none)_"
            | items -> items |> List.map (fun s -> $"`{s}`") |> String.concat ", "

        let kindLines =
            profile.KindFieldSets
            |> Map.toList
            |> List.sortBy fst
            |> List.map (fun (kName, fSet) ->
                let reqSet =
                    match Map.tryFind kName vocab.Kinds with
                    | Some kv -> Set.intersect kv.RequiredFields fSet
                    | None -> Set.empty

                let optSet = Set.difference fSet reqSet

                let reqPart =
                    if Set.isEmpty reqSet then
                        "required: _(none beyond discriminator)_"
                    else
                        let joined =
                            reqSet |> Set.toList |> List.map (fun f -> $"`{f}`") |> String.concat ", "

                        $"required: {joined}"

                let optPart =
                    if Set.isEmpty optSet then
                        ""
                    else
                        let joined =
                            optSet |> Set.toList |> List.map (fun f -> $"`{f}`") |> String.concat ", "

                        $"; optional: {joined}"

                $"- **`{kName}`** — {reqPart}{optPart}")

        let sections =
            [ yield $"# Fuaran UI profile: `{doc.Name}`{statusTag}"
              yield ""
              yield doc.Summary
              yield ""
              yield "## Envelope and wire rules"
              yield ""
              yield
                  "- Emit a single canonical Fuaran UI `Node` JSON object; every union branch object carries its `\"$type\"` discriminator and no undeclared properties are permitted."
              yield $"- Admitted optional node-envelope traits: {formatInlineList doc.NodeFields}."
              yield ""
              yield "## Admitted node kinds"
              yield ""
              yield! kindLines
              yield ""
              yield "## Admitted bindings and compute grammar"
              yield ""
              yield $"- **Binding forms:** {formatInlineList doc.Bindings}"
              if not (List.isEmpty doc.DataSources) then
                  yield $"- **Data-source forms:** {formatInlineList doc.DataSources}"
              if not (List.isEmpty doc.PipelineVerbs) then
                  yield $"- **Pipeline verbs:** {formatInlineList doc.PipelineVerbs}"
              if not (List.isEmpty doc.ExprForms) then
                  yield $"- **Expression forms:** {formatInlineList doc.ExprForms}"
              match doc.Notes with
              | None -> ()
              | Some noteText ->
                  yield ""
                  yield "## Notes"
                  yield ""
                  yield noteText ]

        (sections |> String.concat "\n") + "\n"
