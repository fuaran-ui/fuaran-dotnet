module Fuaran.UI.BindingReadSet

// ============================================================================
//  Phase 2007 — a tree's binding read-set against a table schema.
//
//  A tree binds to named tables in several ways: a grid's columns, a chart's
//  series and axes, a `Binding.Transform` pipeline over a source in any slot
//  (a form control's value, a badge's label, a metric). This module answers,
//  statically, which columns of which named table each such binding reads, and
//  the type it reads each one at; and, given a candidate schema for a table,
//  whether each binding is unaffected, widened, type-changed or broken by it.
//
//  ── What it stands on, and what it adds ─────────────────────────────────────
//  Nothing here re-derives a verb's schema semantics. The pipeline is walked
//  by the compute strand's static schema walk, `Fuaran.Compute.SchemaWalk`:
//  `readsOf` names what a step reads of its input, `peerReadsOf` what it reads
//  of a join's or a prediction's other table, `namesMustMatch` the peer a set
//  operation's names are held against, and `ofTransform` the knowledge after
//  each step. The binding sites come off the shared walk
//  (`BindingWalk.collect`'s `TransformSites`, its opaque readers), so a new
//  binding-bearing slot reaches this analysis through that one walk.
//
//  What this module adds is LINEAGE: whether a name a step or a node reads is
//  a declared table's own column, renamed or not, or a column the pipeline
//  computed. It is carried by the walk itself rather than by a second copy of
//  its rules. Each declared table's fields are stamped with an extension
//  member naming their origin before the walk runs, and the walk keeps a
//  field's metadata exactly where a verb keeps the field — through a filter, a
//  projection's rename, a group key, a join's columns, a union — and states
//  none on a column a verb produced (`ColumnKnowledge`, Phase 429 of the
//  compute strand). So a read whose column still carries a stamp is a read of
//  that table's column, and a read of an unstamped column is a read of
//  something the pipeline computed, whose own inputs were counted where it was
//  computed. That is how a column reached only through a `Derive` is found:
//  the derive's expression reads it.
//
//  ── What it declines to guess ───────────────────────────────────────────────
//  A binding the analysis cannot see into is reported as OPAQUE, never as a
//  binding that reads nothing: a `Custom` node (its host renderer may read any
//  table), a `Binding.Computed` (its closure is handed the whole state bag), a
//  row feed a capability supplies (`Binding.Invoke`), a live Transform whose
//  source is not a named table, and a grid column or row key computed by a host
//  closure. A read the walk cannot name — a sort key a param names at run time
//  — is listed on its binding as unnamed. A name a binding reads that a CLOSED
//  walk shows nothing provides is listed as dangling; under an OPEN walk (an
//  undeclared source, a pivot's data-named columns) an invisible name is an
//  ignorance, not a finding, exactly as `SchemaKnowledge` says.
//
//  The type a binding expects for a column is the type the declared schema
//  gives that column: the read-set is taken against the schema the tree was
//  authored over, and the comparison holds it against a candidate.
//
//  FSharp.Core and the tier's own packages only; Fable-clean.
// ============================================================================

open Fuaran.Core
open Fuaran.Compute
open Fuaran.UI.Types

/// A table a binding reads by name. The three are separate namespaces: a
/// pipeline's `ref` source, a host query result, and a state slot holding rows
/// may share a name and still be three tables.
[<RequireQualifiedAccess>]
type TableSource =
    /// A `ref` data source: a `Binding.Transform`'s `Data` source, or a join's,
    /// a set operation's or a prediction's other table.
    | Ref of name: string
    /// A host query result read by `Binding.Query`: a grid's or a chart's
    /// direct row feed, or a live Transform's source.
    | Query of name: string
    /// Rows held under a state key read by `Binding.State`: a row feed, or a
    /// live Transform's source.
    | State of key: string

/// One column of a named table that a binding reads.
type ColumnRead =
    {
        Source: TableSource
        Column: string
        /// The type the declared schema gives the column: the type the binding
        /// reads it at.
        Type: ColumnType
    }

/// One binding's reads of the declared tables.
type BindingRead =
    {
        /// The id of the node whose spec holds the binding.
        NodeId: string
        /// The reading node's wire kind (`DataGrid`, `Chart`, `Select`, ...).
        Kind: string
        /// `Some "source"` for a grid's or a chart's row feed, whose own fields
        /// are read from what the feed yields; `None` for a binding elsewhere
        /// in the node.
        Slot: string option
        /// Every declared table column the binding reads, distinct, in the
        /// order the binding first reads it: its pipeline's steps, then the
        /// reading node's own fields.
        Columns: ColumnRead list
        /// Names the binding reads that a closed walk shows nothing provides:
        /// the binding fails over the declared schema as it stands.
        Dangling: string list
        /// Reads the analysis cannot name, one sentence each (a sort key a
        /// param names at run time).
        Unnamed: string list
    }

/// A binding the analysis cannot see into, and why.
type OpaqueBinding =
    {
        NodeId: string
        /// The node's wire kind.
        Kind: string
        Reason: string
    }

/// A tree's reads of a set of declared tables.
type ReadSet =
    {
        /// The schemas the read-set was taken against.
        Schemas: Map<TableSource, Schema>
        /// One entry per binding that reads a declared table, in tree order.
        Reads: BindingRead list
        /// Every binding the analysis cannot see into, in tree order.
        Opaque: OpaqueBinding list
    }

/// A column a candidate schema adds to a table a binding reads.
type AddedColumn =
    { Source: TableSource
      Column: string
      Type: ColumnType }

/// A column a binding reads whose type the candidate schema changes.
type TypeChange =
    {
        Read: ColumnRead
        /// The type the candidate schema gives the column.
        Candidate: ColumnType
    }

/// What a candidate schema does to one binding.
[<RequireQualifiedAccess>]
type SchemaVerdict =
    /// Nothing the binding reads changes, and no table it reads gains a column.
    | Unaffected
    /// Every column the binding reads is unchanged, and a table it reads gains
    /// these columns, none of which it reads.
    | Widened of added: AddedColumn list
    /// Every column the binding reads is still there, and these change type.
    | TypeChanged of changed: TypeChange list
    /// These columns the binding reads are gone from the candidate (a rename is
    /// a removal), each with the type the binding read it at.
    | Broken of missing: ColumnRead list

/// One binding's verdict.
type BindingVerdict =
    { Read: BindingRead
      Verdict: SchemaVerdict }

/// A read-set held against candidate schemas.
type SchemaComparison =
    {
        /// One verdict per binding read, in the read-set's order.
        Verdicts: BindingVerdict list
        /// The bindings no verdict can be given for, carried from the read-set:
        /// a candidate schema may affect them, and the analysis cannot say how.
        Opaque: OpaqueBinding list
    }

// ── lineage: stamped schemas ────────────────────────────────────────────────

/// The extension member a declared field's origin rides on through the walk.
let private originKey = "fuaran.ui.readSet.origin"

/// The declared tables, each field stamped with its origin, and the origins by
/// stamp.
type private Declared =
    { Stamped: Map<TableSource, Schema>
      Origins: Map<string, ColumnRead> }

let private declare (schemas: Map<TableSource, Schema>) : Declared =
    let entries =
        schemas
        |> Map.toList
        |> List.mapi (fun i (source, schema) ->
            let fields =
                schema
                |> List.mapi (fun j (field: Field) ->
                    let stamp = string i + "." + string j

                    Field.withExt originKey stamp field,
                    (stamp,
                     ({ Source = source
                        Column = field.Name
                        Type = field.Type }
                     : ColumnRead)))

            (source, List.map fst fields), List.map snd fields)

    { Stamped = entries |> List.map fst |> Map.ofList
      Origins = entries |> List.collect snd |> Map.ofList }

/// What is known about a named table before any step runs.
let private knowledgeOf (declared: Declared) (source: TableSource) : SchemaKnowledge option =
    Map.tryFind source declared.Stamped |> Option.map SchemaWalk.ofSchema

/// The walk's lookup for a `ref` source a step names.
let private refLookup (declared: Declared) : string -> Schema option =
    fun name -> Map.tryFind (TableSource.Ref name) declared.Stamped

let private tableSourceOfData (source: DataSource) : TableSource option =
    match source with
    | Fuaran.Core.Ref name -> Some(TableSource.Ref name)
    | Fuaran.Core.Embedded _ -> None

// ── reading one binding ─────────────────────────────────────────────────────

/// What one binding has read so far.
type private Acc =
    {
        /// Whether the binding reads any declared table at all.
        Touches: bool
        Columns: ColumnRead list
        Dangling: string list
        Unnamed: string list
    }

let private emptyAcc: Acc =
    { Touches = false
      Columns = []
      Dangling = []
      Unnamed = [] }

let private touchIf (declaredSource: bool) (acc: Acc) : Acc =
    if declaredSource then { acc with Touches = true } else acc

/// Read `name` against `knowledge`: a stamped column is a declared table's, an
/// unstamped one was computed (its inputs were read where it was computed), and
/// an invisible one is dangling only under a closed walk.
let private readName (declared: Declared) (knowledge: SchemaKnowledge) (acc: Acc) (name: string) : Acc =
    match SchemaWalk.columns knowledge |> List.tryFind (fun c -> c.Name = name) with
    | Some column ->
        match
            Map.tryFind originKey column.Ext
            |> Option.bind (fun stamp -> Map.tryFind stamp declared.Origins)
        with
        | Some read when not (List.contains read acc.Columns) ->
            { acc with
                Columns = acc.Columns @ [ read ] }
        | _ -> acc
    | None when SchemaWalk.isClosed knowledge && not (List.contains name acc.Dangling) ->
        { acc with
            Dangling = acc.Dangling @ [ name ] }
    | None -> acc

/// Read every name of `names` against a peer table a step names.
let private readPeer (declared: Declared) (peer: DataSource) (names: string list) (acc: Acc) : Acc =
    let knowledge = SchemaWalk.ofSource (refLookup declared) peer

    let acc =
        touchIf
            (tableSourceOfData peer
             |> Option.exists (fun s -> Map.containsKey s declared.Stamped))
            acc

    names |> List.fold (readName declared knowledge) acc

/// One step's reads, then the knowledge after it.
let private step
    (declared: Declared)
    (index: int)
    (knowledge: SchemaKnowledge, acc: Acc)
    (t: Fuaran.Compute.Transform)
    =
    let acc = SchemaWalk.readsOf t |> List.fold (readName declared knowledge) acc

    let acc =
        SchemaWalk.peerReadsOf t
        |> List.fold (fun (acc: Acc) (peer, names) -> readPeer declared peer names acc) acc

    // A set operation holds its input's column names against its peer's: every
    // peer column is a name the step depends on.
    let acc =
        match SchemaWalk.namesMustMatch t with
        | Some peer -> readPeer declared peer (SchemaWalk.ofSource (refLookup declared) peer |> SchemaWalk.names) acc
        | None -> acc

    let acc =
        match t with
        | Sort by ->
            by
            |> List.collect (fst >> Fuaran.Compute.Slot.paramName)
            |> List.fold
                (fun (acc: Acc) param ->
                    { acc with
                        Unnamed =
                            acc.Unnamed
                            @ [ "step "
                                + string index
                                + " (sort) orders by the column the param '"
                                + param
                                + "' names at run time" ] })
                acc
        | _ -> acc

    SchemaWalk.ofTransform (refLookup declared) knowledge t, acc

/// A pipeline's reads over `input`, then `finalReads` of what it yields.
let private readPipeline
    (declared: Declared)
    (input: SchemaKnowledge)
    (acc: Acc)
    (pipeline: Fuaran.Compute.Transform list)
    (finalReads: SchemaKnowledge -> string list)
    : Acc =
    // The walk reads a pipeline with its functions expanded where they
    // register, as written where they are refused (`SchemaWalk.ofPipelineFrom`).
    let expanded =
        match FnDef.expand pipeline with
        | Ok steps -> steps
        | Error _ -> pipeline

    let output, acc =
        expanded
        |> List.indexed
        |> List.fold (fun state (i, t) -> step declared i state t) (input, acc)

    finalReads output |> List.fold (readName declared output) acc

// ── what a reading node reads of its row feed ───────────────────────────────

/// A grid's own reads of the rows it shows: every data column's field, a toned
/// pill's field, and the row key.
let private gridFields (g: DataGridSpec<'Msg>) : string list =
    (g.Columns
     |> List.collect (fun col ->
         Option.toList (GridColumn.dataField col)
         @ (match col.Kind with
            | CellKindErased.TonedPill(field, _, _) -> [ field ]
            | _ -> [])))
    @ Option.toList g.RowKeyField

/// Why a grid column's cell is read by a host closure, where it is.
let private gridClosures (g: DataGridSpec<'Msg>) : string list =
    let column (col: ColumnErased<'Msg>) =
        let byKind =
            match col.Kind with
            | CellKindErased.Checkbox _
            | CellKindErased.Link _
            | CellKindErased.Pill _
            | CellKindErased.Progress _
            | CellKindErased.Custom _ -> true
            | CellKindErased.Text
            | CellKindErased.Numeric
            | CellKindErased.Date
            | CellKindErased.Editable _
            | CellKindErased.Button _
            | CellKindErased.ButtonGroup _
            | CellKindErased.TonedPill _ -> false

        if col.Value.IsSome || byKind then
            [ "grid column '"
              + col.Label
              + "' computes its cell from the row with a host closure" ]
        else
            []

    (g.Columns |> List.collect column)
    @ (if g.RowKey.IsSome then
           [ "the grid computes its row key from the row with a host closure" ]
       else
           [])

/// The columns a chart's derived series read. A 64-bit integer column is one: its
/// cells reach a row as the exact decimal the integer widens to, and the lowering
/// derives a series from every column its rows carry as a number. This is what is
/// READ; whether a chart should plot one is the validator's question.
let private numericColumn (column: ColumnKnowledge) : bool =
    match column.Type with
    | Some IntType
    | Some FloatType
    | Some DecimalType
    | Some Int64Type -> true
    | _ -> false

/// A chart's own reads of the rows it plots: the x field, the series (an empty
/// list reads every numeric column but x, WIRE_FORMAT §3.6.29), every mark
/// channel's column, and the facet column (§3.6.43).
let private chartFields (c: ChartSpec<'Msg>) (rows: SchemaKnowledge) : string list =
    let series =
        if List.isEmpty c.YFields then
            SchemaWalk.columns rows
            |> List.filter (fun column -> column.Name <> c.XField && numericColumn column)
            |> List.map _.Name
        else
            c.YFields

    [ c.XField ]
    @ series
    @ Option.toList c.WithheldField
    @ (c.Interval
       |> Option.map (fun iv -> [ iv.Low; iv.High ])
       |> Option.defaultValue [])
    @ Option.toList c.SizeField
    @ (c.SortBy |> Option.map _.Field |> Option.toList)
    @ Option.toList c.PathField
    @ Option.toList c.FacetField

/// The fields a row-feed reader reads of what its `source` yields.
let private feedFields (node: Node<'Msg>) (rows: SchemaKnowledge) : string list =
    match node.Kind with
    | NodeKind.DataGrid g -> gridFields g
    | NodeKind.Chart c -> chartFields c rows
    | _ -> []

// ── the tree ────────────────────────────────────────────────────────────────

/// Every node of the tree, in pre-order, through every position a node holds
/// another in.
let rec private nodesOf (node: Node<'Msg>) : Node<'Msg> list =
    node
    :: (NodeChildren.children NodeChildren.Reach.keyed node |> List.collect nodesOf)

/// The named table a live Transform's source reads, where it names one.
let private liveSource (site: BindingWalk.TransformSiteFacts) : TableSource option =
    match site.StateKey with
    | Some key -> Some(TableSource.State key)
    | None ->
        match site.SourceUses with
        | [ BindingWalk.BindingUse.Query(name, _) ] -> Some(TableSource.Query name)
        | _ -> None

type private Entry =
    | Read of BindingRead
    | Opaque of OpaqueBinding

let private entryOf (node: Node<'Msg>) (slot: string option) (acc: Acc) : Entry list =
    if acc.Touches then
        [ Read
              { NodeId = node.Id
                Kind = KindPolicy.wireKindName node.Kind
                Slot = slot
                Columns = acc.Columns
                Dangling = acc.Dangling
                Unnamed = acc.Unnamed } ]
    else
        []

let private opaque (node: Node<'Msg>) (reason: string) : Entry =
    Opaque
        { NodeId = node.Id
          Kind = KindPolicy.wireKindName node.Kind
          Reason = reason }

/// One Transform site's entries.
let private siteEntries (declared: Declared) (node: Node<'Msg>) (site: BindingWalk.TransformSiteFacts) : Entry list =
    let finalReads =
        match site.Slot with
        | Some "source" -> feedFields node
        | _ -> fun _ -> []

    let input =
        if site.IsLive then
            match liveSource site with
            | Some source -> Ok(Some source)
            | None -> Error "a live Transform whose source is not a named table (a State, Query or ref source)"
        else
            Ok(tableSourceOfData site.Source)

    match input with
    | Error reason -> [ opaque node reason ]
    | Ok source ->
        let knowledge =
            match source |> Option.bind (knowledgeOf declared) with
            | Some k -> k
            | None when site.IsLive -> SchemaKnowledge.AtLeast([], "the live source's schema is not declared")
            | None -> SchemaWalk.ofSource (refLookup declared) site.Source

        let acc =
            touchIf (source |> Option.exists (fun s -> Map.containsKey s declared.Stamped)) emptyAcc

        entryOf node site.Slot (readPipeline declared knowledge acc site.Pipeline finalReads)

/// A grid's or a chart's row feed when it is not a Transform: a direct named
/// table, a capability, or nothing this analysis reads.
/// The named table a row feed reads directly, where it is one.
let private directSource (feed: Binding<'T>) : TableSource option =
    match feed with
    | Binding.Query(name, _, _) -> Some(TableSource.Query name)
    | Binding.State(key, _) -> Some(TableSource.State key)
    | _ -> None

let private directFeedEntries (declared: Declared) (node: Node<'Msg>) (feed: Binding<'T>) : Entry list =
    let named = directSource feed

    match
        feed,
        named
        |> Option.bind (fun s -> knowledgeOf declared s |> Option.map (fun k -> s, k))
    with
    | Binding.Invoke(capabilityId, _), _ ->
        [ opaque node ("its rows come from the host capability '" + capabilityId + "'") ]
    | _, Some(_, knowledge) ->
        let acc = touchIf true emptyAcc

        entryOf node (Some "source") (feedFields node knowledge |> List.fold (readName declared knowledge) acc)
    | _ -> []

/// The grid's closure-read columns, reported when the grid reads a declared
/// table at all.
let private closureEntries (node: Node<'Msg>) (reads: Entry list) : Entry list =
    match node.Kind with
    | NodeKind.DataGrid g when
        reads
        |> List.exists (fun e ->
            match e with
            | Read _ -> true
            | Opaque _ -> false)
        ->
        gridClosures g |> List.map (opaque node)
    | _ -> []

let private nodeEntries
    (declared: Declared)
    (sites: Map<string, BindingWalk.TransformSiteDecl list>)
    (opaqueReaders: Map<string, string list>)
    (node: Node<'Msg>)
    : Entry list =
    let feed =
        match node.Kind with
        | NodeKind.DataGrid g ->
            match g.Source with
            | Binding.Transform _ -> []
            | source -> directFeedEntries declared node source
        | NodeKind.Chart c ->
            match c.Source with
            | Binding.Transform _ -> []
            | source -> directFeedEntries declared node source
        | _ -> []

    let fromSites =
        Map.tryFind node.Id sites
        |> Option.defaultValue []
        |> List.collect (fun d -> siteEntries declared node d.Site)

    let reads = feed @ fromSites

    let readers =
        Map.tryFind node.Id opaqueReaders
        |> Option.defaultValue []
        |> List.map (opaque node)

    reads @ closureEntries node reads @ readers

/// The tree's reads of the declared tables `schemas`, and every binding it
/// cannot see into.
let ofTree (schemas: Map<TableSource, Schema>) (root: Node<'Msg>) : ReadSet =
    let declared = declare schemas
    let facts = BindingWalk.collect root

    let sites = facts.TransformSites |> List.groupBy _.Reader |> Map.ofList

    let opaqueReaders =
        facts.StateKeys.OpaqueReaders
        |> List.map (fun r ->
            match r with
            | BindingWalk.OpaqueReaderAt.Custom nodeId -> nodeId, "a Custom node: its host renderer may read any table"
            | BindingWalk.OpaqueReaderAt.Computed reader ->
                reader, "a Binding.Computed: its closure is handed the whole state bag")
        |> List.distinct
        |> List.groupBy fst
        |> List.map (fun (id, reasons) -> id, List.map snd reasons)
        |> Map.ofList

    let entries =
        nodesOf root
        |> List.distinctBy (fun n -> n.Id)
        |> List.collect (nodeEntries declared sites opaqueReaders)

    { Schemas = schemas
      Reads =
        entries
        |> List.choose (fun e ->
            match e with
            | Read r -> Some r
            | Opaque _ -> None)
      Opaque =
        entries
        |> List.choose (fun e ->
            match e with
            | Opaque o -> Some o
            | Read _ -> None) }

/// The tree's reads of ONE declared table.
let ofTable (source: TableSource) (schema: Schema) (root: Node<'Msg>) : ReadSet =
    ofTree (Map.ofList [ source, schema ]) root

/// Every named table the tree's bindings read — row feeds, Transform sources
/// and the tables their steps name — distinct, in tree order: the sources a
/// caller declares to take the tree's whole read-set.
let sourcesOf (root: Node<'Msg>) : TableSource list =
    let facts = BindingWalk.collect root

    let fromSites =
        facts.TransformSites
        |> List.collect (fun d ->
            let input =
                if d.Site.IsLive then
                    Option.toList (liveSource d.Site)
                else
                    Option.toList (tableSourceOfData d.Site.Source)

            input
            @ (d.Site.Pipeline
               |> List.collect Fuaran.Compute.Transform.sourcesOf
               |> List.choose tableSourceOfData))

    let feeds =
        nodesOf root
        |> List.collect (fun node ->
            match node.Kind with
            | NodeKind.DataGrid g -> Option.toList (directSource g.Source)
            | NodeKind.Chart c -> Option.toList (directSource c.Source)
            | _ -> [])

    List.distinct (feeds @ fromSites)

// ── the comparison ──────────────────────────────────────────────────────────

/// One binding's verdict against `candidates`, a candidate schema per table it
/// replaces; a table absent from `candidates` is unchanged. `original` is the
/// schema set the read was taken against.
let classify
    (original: Map<TableSource, Schema>)
    (candidates: Map<TableSource, Schema>)
    (read: BindingRead)
    : SchemaVerdict =
    let candidateField (r: ColumnRead) : Field option option =
        Map.tryFind r.Source candidates
        |> Option.map (List.tryFind (fun (f: Field) -> f.Name = r.Column))

    let missing =
        read.Columns
        |> List.filter (fun r ->
            match candidateField r with
            | Some None -> true
            | _ -> false)

    let changed =
        read.Columns
        |> List.choose (fun r ->
            match candidateField r with
            | Some(Some f) when f.Type <> r.Type -> Some { Read = r; Candidate = f.Type }
            | _ -> None)

    let added =
        read.Columns
        |> List.map _.Source
        |> List.distinct
        |> List.collect (fun source ->
            match Map.tryFind source candidates, Map.tryFind source original with
            | Some candidate, Some before ->
                candidate
                |> List.filter (fun (f: Field) -> not (before |> List.exists (fun (b: Field) -> b.Name = f.Name)))
                |> List.map (fun f ->
                    ({ Source = source
                       Column = f.Name
                       Type = f.Type }
                    : AddedColumn))
            | _ -> [])

    if not (List.isEmpty missing) then
        SchemaVerdict.Broken missing
    elif not (List.isEmpty changed) then
        SchemaVerdict.TypeChanged changed
    elif not (List.isEmpty added) then
        SchemaVerdict.Widened added
    else
        SchemaVerdict.Unaffected

/// The read-set held against `candidates`, a candidate schema per table it
/// replaces: a verdict per binding read, and the opaque bindings no verdict can
/// be given for.
let against (candidates: Map<TableSource, Schema>) (readSet: ReadSet) : SchemaComparison =
    { Verdicts =
        readSet.Reads
        |> List.map (fun r ->
            { Read = r
              Verdict = classify readSet.Schemas candidates r })
      Opaque = readSet.Opaque }
