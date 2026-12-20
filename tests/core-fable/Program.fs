module CoreFable.Program

// The Fuaran.Core Fable smoke (Phase 217 — it moved here from fuaran-core, which runs no Fable
// compiler; the touches below are that repository's Phase 54 smoke, carried unchanged). Touch one
// public symbol per Fuaran.Core package so the Fable compiler pulls every package's source into the
// compilation — a clean compile here is what fuaran-core's "Fable-clean on encode AND decode" claim
// rests on. A touch matters beyond the project reference because `inline` members and generic
// instantiations are only compiled where they are used.
//
// One constant comes from `CoreFable.fsproj`. `CORE_FABLE_COMPUTE` is defined whenever the compute
// packages (`Fuaran.Compute.DataFrame`, `Fuaran.Compute.ColumnOps`, `Fuaran.Compute.Conformance`)
// are compiled, which is every mode except a Core-only cut: those packages ship from their own
// producer from 0.33.0, and a Core candidate is not what they were built against. Every touch that
// names a compute type or module sits under it. The program is written for Fuaran.Core 0.34.0, the
// pin: the version-conditional arms that let it compile against the 0.32.0 pin and a 0.33.0 / 0.34.0
// candidate alike were retired when the pin was raised to 0.34.0, so a cut-time run against an older
// Core line is no longer a supported mode.
//
// The program is written for the pinned Fuaran.Core line: the `CORE_0_37` arms that let it compile
// against the 0.36.0 pin and the 0.37.0 candidate alike were retired when the pin was raised to
// 0.38.1 (Phase 2226), the 0.40.0 spellings (Text, the `IdlField` canonical-form slots) were
// written unconditionally when it was raised to 0.40.2 (Phase 2286), and the `CORE_0_41` arms
// (`IdlField.Keyed`, Core Phase 494) were written unconditionally when it was raised to 0.41.0
// (Phase 2420). The 0.43.0 and 0.44.0 spellings (a registry's dispatch takes a decision context and
// a `Grant option`, a capability declares its result, the `Idl` record carries `Contracts`; the query
// declaration's writer and `Query.grant` take an `AdmittedQuery`, and a budget is a `PositiveInt`)
// are written unconditionally: the pin passed both long ago, and the `CORE_0_43` / `CORE_0_44` arms
// that kept the older spellings are gone. A later candidate that breaks a spelling touched here gets
// a version constant in `CoreFable.fsproj` (keyed off `CoreFableEffectiveCore`); none is defined today.
//
// With `CORE_PARITY` defined (see `core-fable.ps1`), the program is also the VALUE leg: `--vectors`
// prints `Fuaran.Core.ParityVectors.lines ()` — the cross-pipeline table the conformance kit ships
// — which the runner executes under .NET and under node and byte-compares. The table is compiled by
// the SAME Fable invocation that gates the surfaces it measures, so the two claims cannot drift.

open Fuaran.Core
#if CORE_FABLE_COMPUTE
// The compute layer's namespace from its 0.36.0 (its own package ids); a Core-only cut does not
// reference those packages, so the namespace is opened only where they are compiled.
open Fuaran.Compute
#endif
open Fuaran.Core.Idl

// Tree — content hashing + the portable FNV-1a.
let private treeTouch = Hash.fnv1a "smoke"

// Hash — the pinned pure SHA-256. Both public forms, because the byte form and the hex form take
// different paths out of the compression pass and only the hex one would otherwise be compiled.
// This is the primitive whose Fable-cleanliness is load-bearing rather than incidental: a digest
// taken by a server has to verify in a browser, so a construct that does not transpile here is a
// cross-host verification failure, not a missing feature. The vectors themselves are pinned in
// `Fuaran.Core.Tests.HashTests`; what this file adds is that the code reaches the browser at all.
let private sha256Touch =
    sprintf "%s/%d" (Hash.sha256Hex "smoke") (Hash.sha256Bytes (Hash.utf8Bytes "smoke")).Length

// Ops — reference the skeleton-op type so Ops.fs compiles.
let private opsTouch: SkeletonOp<int, string> option = None

// Wire — canonical render / parse round-trip + the Phase-55 canonical float encoder.
let private wireTouch =
    let s = Json.render (JObj [ "k", JStr "v"; "n", JInt 1; "f", JFloat 1.5 ])

    match Json.parse s with
    | Ok _ -> FloatLayout.canonical 1.5
    | Error e -> e

// OpStream + DAG — the empty stream / DAG + the default hash.
let private opStreamTouch = OpStream.empty
let private dagTouch = Dag.empty
let private hashTouch = OpStream.defaultHash

// Validator — forces Validator.fs (incl. ColumnValidator.cellToken's float layout) to compile.
let private validatorTouch = Validator.canonicalCodes ([]: Defect<string> list)

// Function — signature → JSON-schema projection (+ pulls in applyMemo / observedEffect / registry).
let private functionTouch =
    let sg: Signature =
        { Name = "s"
          Holes = []
          Effect = Effect.pureDeterministic }

    // Phase 210 — the capability seam's `Deferred` envelope: the host body answers in it and the
    // retyped `Registry.dispatch` has to compile under Fable too. Named deliberately, because
    // `Function.toJsonSchema` alone reached neither dispatcher.
    // Core 0.43.0 (Phase 642): a capability declares what it answers.
    let cap = Capability.create "c" sg (ClientIsland Fable) (Returns.Value AnyString)

    let reg =
        CapabilityRegistry.empty
        |> CapabilityRegistry.register cap
        |> Result.toOption
        |> Option.get

    let body (_: Capability) () : Deferred<string> = Pending

    let dispatched =
        // Core 0.43.0 (Phase 638): the context and a grant follow the registry; the grant for this
        // very invocation is presented, so the mint and the identity it is bound to run here too.
        match CapabilityRegistry.dispatch reg () (Some(Capability.grant cap [])) "c" [] body with
        | Ok Pending -> "pending"
        | Ok other -> sprintf "%A" other
        | Error e -> sprintf "%A" e

    sprintf "%s|%s" (Function.toJsonSchema sg |> Json.render) dispatched

// Column + DataFrame — the cell-type probe + the Phase-55 float cell-string.
let private columnTouch = Cell.typeOf (Int 1)

// Unit (Phase 426, Core 0.37.0) — the unit-of-measure parser, its rendering, and a conversion
// factor, so the package's whole public path reaches the Fable compiler. Unconditional since Phase
// 2226 raised the pin to 0.38.1.
let private unitTouch =
    match Unit.parse "km/h", Unit.parse "m/s" with
    | Ok kmh, Ok ms -> sprintf "%s/%A" (Unit.render kmh) (Unit.conversionFactor kmh ms |> Result.isOk)
    | Error e, _
    | _, Error e -> sprintf "unit:error:%A" e

// Text (Phase 531, Core 0.40.0) — the kernel below Tree, Wire and OpStream. `Hash` already reaches it
// through Tree; this names the escape and the string/number grammar deliberately, both directions,
// so the package's own surface is compiled rather than only what Tree happens to call.
let private textTouch =
    let quoted = JsonString.quote "a\"b\u0001"

    let read =
        match JsonSyntax.readString quoted 0 quoted.Length (System.Text.StringBuilder()) with
        | Ok struct (v, next) -> sprintf "%s@%d" v next
        | Error r -> sprintf "text:error:%A" r.Fault

    sprintf "%s|%s|%b|%d" quoted read (JsonSyntax.isNumber "-1.5e3") (Hash.utf8ByteCount "smoke\u00e9")

#if CORE_FABLE_ARROW
// Column.Arrow (fuaran-core#913, from Core 0.49.1) — portable Apache Arrow IPC V5 encode and decode.
let private arrowTouches =
    let t: Table =
        { Schema = [ Field.create "id" StringType; Field.create "a" IntType ]
          Columns =
            [ Column.ofStrs "id" (Vector.ofList [ "r0"; "r1" ]) AllValid
              Column.ofInts "a" (Vector.ofList [ 1; 2 ]) AllValid ] }

    let res =
        match ArrowIpc.writeTable t with
        | Ok bytes ->
            match ArrowIpc.readTableBytes bytes with
            | Ok back -> sprintf "arrow:%d:%d" bytes.Length back.Columns.Length
            | Error e -> sprintf "arrow:decode:%A" e
        | Error e -> sprintf "arrow:encode:%A" e

    [ res ]
#else
let private arrowTouches: string list = []
#endif

#if CORE_FABLE_COMPUTE
// A column, spelled once for every compute table below: a typed vector built by its type's
// constructor (Core 0.37.0, fuaran-core#444).
let private strColumn (name: string) (values: string list) =
    Column.ofStrs name (Vector.ofList values) AllValid

let private intColumn (name: string) (values: int list) =
    Column.ofInts name (Vector.ofList values) AllValid

let private dataFrameTouch = DataFrame.cellString (Float 1.5)

// Delta (Phase 98) — the delta algebra's encode AND decode, plus the identity witness. Named here
// rather than left to ride along on the DataFrame project reference: the point of this file is that
// each surface is reached DELIBERATELY, so a package that stops being Fable-clean is a compile error
// attached to the line that names it.
let private deltaTouch =
    let d =
        Delta.compose
            (Delta.ofRows (RowIdentity.byColumn "id").Scheme [ ByKey "s:a", RowAdded ])
            (Delta.ofColumns (RowIdentity.byColumn "id").Scheme [ "amount" ])

    match DeltaCodec.decode (DeltaCodec.encode d) with
    | Ok back -> Delta.toChange back
    | Error e -> Some(ColumnValuesChanged(ColumnCodec.errorString e))

// Incremental (Phase 99) — the classification, a primed state, and a delta-driven refresh. Named
// deliberately for the same reason `deltaTouch` is: the seam is the piece a browser-side consumer
// most wants (a re-render that re-evaluates only the rows that moved), so a package that stopped
// being Fable-clean here would be discovered by the consumer rather than by this file.
let private incrementalTouch =
    let idw = RowIdentity.byColumn "id"

    let t: Table =
        { Schema = [ Field.create "id" StringType; Field.create "a" IntType ]
          Columns = [ strColumn "id" [ "r0"; "r1" ]; intColumn "a" [ 1; 2 ] ] }

    // The sort is deliberately part of the touched pipeline (Phase 115): the merge path is the
    // only place in the seam that reaches `List.sortWith`, `List.indexed` and a stored order, and a
    // pipeline without it would compile this file while leaving that path untouched.
    let pipeline =
        [ Filter(Binary(Gt, Col "a", Lit(Int 0))); Transform.sortBy [ "a", Asc ] ]

    let declared = Incremental.isIncremental (Incremental.plan pipeline)

    let ordering =
        DataFrame.rowCompareBy [ Field.create "a" IntType ] [ "a", Asc ] [ Int 1 ] [ Int 2 ]

    match Incremental.primeOn idw pipeline t with
    | Ok primed ->
        match Incremental.refreshOn idw pipeline primed (Delta.empty idw.Scheme) t with
        | Ok next -> declared, ordering, Incremental.footprintString (Incremental.footprint next)
        | Error e -> declared, ordering, DataFrame.errorString e
    | Error e -> declared, ordering, DataFrame.errorString e

// Phase 125 — the three new public shapes, touched because each carries a construct the Fable
// pipeline could plausibly refuse and a .NET suite would never notice. `Slot<'T>` is a GENERIC
// union in a wire codec; `ChainBreakReason` is a DU minted inside the op-stream walkers; and
// `ColExpr.Now`'s clock pinning is built on `lazy`, which is the one construct this phase
// introduced whose Fable behaviour is not obvious from its .NET behaviour. A browser-side consumer
// that binds a page size or names `now` reaches all three.
let private slotAndClockTouch =
    let t: Table =
        { Schema = [ Field.create "a" IntType ]
          Columns = [ intColumn "a" [ 3; 1; 2 ] ] }

    // A param at both slot kinds, resolved through the SAME env an expression param reads.
    let paged =
        [ Sort [ Slot.Param "orderBy", Asc ]; Limit(Slot.Param "take", Slot.Lit 0) ]

    let env = Map.ofList [ "orderBy", Str "a"; "take", Int 2 ]
    let wire = DataFrameCodec.encodePipeline paged

    let bound =
        match DataFrame.evalPipelineInEnv env paged t with
        | Ok r -> string (List.length r.Columns)
        | Error e -> DataFrame.errorString e

    // The unbound refusal, which must be the strict named one rather than a default.
    let unbound =
        match DataFrame.evalPipelineInEnv Map.empty paged t with
        | Ok _ -> "UNBOUND SLOT PARAM WAS NOT REFUSED"
        | Error e -> DataFrame.errorString e

    // `Now` pinned through the lazy once-per-grain witness, and the unpinned refusal beside it.
    let clock: ClockWitness =
        fun g ->
            match g with
            | NowGrain.Date -> Date "2026-09-13"
            | NowGrain.Timestamp -> Timestamp "2026-09-13T00:00:00Z"

    let pinned =
        match DataFrame.evalPipelineAt clock [ Derive("d", Now NowGrain.Date) ] t with
        | Ok r -> string (List.length r.Schema)
        | Error e -> DataFrame.errorString e

    let unpinned =
        match DataFrame.evalPipeline [ Derive("d", Now NowGrain.Timestamp) ] t with
        | Ok _ -> "UNPINNED NOW WAS NOT REFUSED"
        | Error e -> DataFrame.errorString e

    sprintf "%s|%s|%s|%s|%s" wire bound unbound pinned unpinned
#endif

// Phase 125's third shape, `ChainBreakReason`, is Fuaran.Core.OpStream's rather than the compute
// layer's, so it is touched on its own: a Core-only cut that skips the compute touches above still
// compiles it.
let private chainBreakTouch =
    ChainBreakReason.toString (ChainBreakReason.ofString "prev-hash link broken")

// fuaran-core Phase 319 (Core 0.33.0) made `EffectClass.Determinism` a set of factors, spelled through
// `Effect.deterministic` / `clock` / `random` / `network`.
let private networkDeterminism = Effect.network

// Query — declaration codec round-trip, plus the seam's `Deferred` envelope (Phase 198): the
// resolver answers in `Deferred<QueryResult>` and that envelope has to encode under Fable too.
let private queryTouch =
    // Core 0.44.0 (Phase 685): a budget is a `PositiveInt`.
    let timeoutMs = PositiveInt.tryCreate 5000

    let q: Query =
        { Id = "q"
          Params = []
          ResultSchema = [ Field.create "n" IntType ]
          Effect =
            { Host = ReadsHost
              Determinism = networkDeterminism }
          Source = Ref "src"
          TimeoutMs = timeoutMs
          PageSize = None
          // Core 0.36.0 (Phase 398): the declaration's row filter and order, both empty here.
          Where = []
          OrderBy = [] }

    // Core 0.44.0 (Phase 685): the writer and the grant take the declaration the admission gate
    // admits, so the gate runs here too.
    let declared = QueryRegistry.admit q |> Result.toOption |> Option.get

    let pending = QueryCodec.encodeDeferredResult Pending

    let dispatched =
        // `register` is the only way in since 0.37.0 made the registry opaque (Phase 386).
        match QueryRegistry.empty |> QueryRegistry.register q with
        | Error e -> sprintf "%A" e
        | Ok registry ->
            // Core 0.43.0 (Phase 651): the query registry takes the context and a grant as the
            // capability registry does; the grant for this read is presented.
            match QueryRegistry.dispatch registry () (Some(Query.grant declared [])) q.Id [] (fun _ -> Pending) with
            | Ok Pending -> "pending"
            | Ok other -> sprintf "%A" other
            | Error e -> sprintf "%A" e

    sprintf "%s|%s|%s" (QueryCodec.encode declared) pending dispatched

// Conformance — a self-contained law (also exercises Wire's canonical float under Fable).
let private conformanceTouch = Conformance.canonicalFloatLaws 1 3

// Projection (Phase 58) — project / render / parseBack over a tiny inline witness: the
// whole encode path (the seam ships source for Fable) must be Fable-clean.
type private SmokeNode = { Id: string; Kids: SmokeNode list }

let private projectionTouch =
    let pw: ProjectionWitness<SmokeNode, string, string> =
        { Tree =
            { Id = _.Id
              KindTag = fun _ -> "n"
              Children = _.Kids
              ReplaceChildren = fun n cs -> { n with Kids = cs } }
          IdW =
            { ToString = id
              OfString = id
              Equals = (=) }
          Encode = _.Id
          Snippet = fun _ -> ""
          ParseBack = fun _ -> Ok [] }

    let root =
        { Id = "r"
          Kids = [ { Id = "c"; Kids = [] } ] }

    let p = Projection.project pw Scope.Whole root
    let snap = Projection.snapshot pw root
    let changed = Projection.project pw (Scope.ChangedSince snap) root

    match Projection.parseBack pw (Projection.render p) with
    | Ok _ -> sprintf "%d/%d" (Projection.sizeOf p) (List.length changed.Lines)
    | Error e -> e

// Propagation (Phase 68) — dependency map + topological sort (Tarjan SCC) + dirty propagation over an
// inline witness: the change-propagation surface (incl. the SCC collections) must be Fable-clean.
let private propagationTouch =
    let tw: NodeWitness<SmokeNode, string> =
        { Id = _.Id
          KindTag = fun _ -> "n"
          Children = _.Kids
          ReplaceChildren = fun n cs -> { n with Kids = cs } }

    let tidw: IdWitness<string> =
        { ToString = id
          OfString = id
          Equals = (=) }

    let root =
        { Id = "r"
          Kids = [ { Id = "a"; Kids = [] }; { Id = "b"; Kids = [] } ] }

    let readsOf (n: SmokeNode) =
        if n.Id = "a" then Seq.singleton "b" else Seq.empty

    let deps = Propagation.dependencyMap tw tidw readsOf root
    let sorted = Propagation.sort deps
    let dirty = Propagation.dirtyFromChangedIds deps (Set.singleton "b")
    let touched = Propagation.touchedBy tw tidw root (RemoveNode "a")
    // Phase 69 — the incremental recompute driver (evalFrom over the dirty subgraph) must be Fable-clean.
    let evalNode (resolve: string -> int option) id =
        Ok(
            (if id = "b" then 1 else 0)
            + (Map.find id deps
               |> Set.fold (fun s r -> s + (resolve r |> Option.defaultValue 0)) 0)
        )

    let recomputed =
        match Propagation.eval evalNode deps with
        | Ok prior ->
            match Propagation.evalFrom evalNode prior.Values (Set.singleton "b") deps with
            | Ok outcome -> Map.count outcome.Values
            | Error _ -> -1
        | Error _ -> -1

    sprintf
        "%d/%d/%d/%d/%d"
        (List.length sorted.Order)
        (List.length sorted.Cycles)
        (Set.count dirty)
        (Set.count touched)
        recomputed

// Relation (Core 0.40.0, fuaran-core Phase 552, Core D205; Phase 2382) — the graph questions'
// one home, which `Propagation` delegates to from 0.40.0. Every public question is asked of one
// prepared relation, so the whole package reaches the Fable compiler: the prepared form (`ofMap`,
// `nodes`, `successors`, `toMap`, `inverse`), the pass (`components`, `cycles`, `cyclesAmong`,
// `sort`), and the closures (`reachable`, `terminals`, both over a cycle and over a chain end). RUN,
// not only compiled: the answers are rendered by hand (never `%A`, whose layout is the pipeline's)
// and ride the value leg as one `VEC relation` line, so the two pipelines' answers are byte-compared.
// Pinned ahead of the spine in this directory's `Directory.Packages.props`.
let private relationTouch =
    let r =
        Map.ofList [ "a", [ "b" ]; "b", [ "c"; "a" ]; "c", [ "d" ]; "x", [ "x" ] ]
        |> Relation.ofMap

    let nodes (ns: string seq) = String.concat "," ns

    let groups (gs: string list list) =
        gs |> List.map nodes |> String.concat "|"

    let ends (node: string) =
        match Relation.terminals r node with
        | Some found -> nodes found
        | None -> "cycle"

    let topo = Relation.sort r

    String.concat
        " "
        [ "nodes=" + nodes (Relation.nodes r)
          "succ(b)=" + nodes (Relation.successors r "b")
          "components=" + groups (Relation.components r)
          "cycles=" + groups (Relation.cycles r)
          "cyclesAmong=" + nodes (Relation.cyclesAmong r)
          "order=" + nodes topo.Order
          "topoCycles=" + groups topo.Cycles
          "upstream(d)=" + nodes (Relation.reachable (Relation.inverse r) [ "d" ])
          "ends(c)=" + ends "c"
          "ends(a)=" + ends "a"
          "keys=" + nodes (Relation.toMap r |> Map.keys) ]

// AiSurface (Phase 59) — catalogue + fast-path resolve + the proposal lifecycle over an
// inline witness: the whole surface must be Fable-clean.
let private aiSurfaceTouch =
    let w: AiSurfaceWitness<string list, string, string> =
        { ReadTools =
            [ { Name = "count"
                Description = "how many"
                Run = fun s -> JInt(List.length s) } ]
          OpKinds =
            [ { Kind = "add"
                Description = "append"
                Schema = Json.kindObj "signature" [] } ]
          KindOfOp = fun _ -> "add"
          Patterns =
            [ { Name = "add"
                Title = "Add"
                PromptAnchors = [ "add {x}" ]
                Emit = fun _ -> Ok [ "op" ] } ]
          Decide = fun _ _ -> PolicyDecision.Allow
          Apply = fun op s -> Ok(s @ [ op ])
          Explain = fun m -> { Message = m; Alternatives = [] } }

    let resolved = PatternBank.resolve w { Text = "add one"; Args = [] }

    match Proposals.submit w "a" "t" None [ "op" ] Proposals.Queue.empty [] with
    | Proposals.SubmitApplied s -> AiSurface.catalogueJson w + sprintf "%d/%A" (List.length s) resolved
    | other -> sprintf "%A" other

// Idl (Phase 97) — the domain-neutral half of the IDL engine: declare a two-kind vocabulary, then
// touch every leg a consumer can reach without the generator. This is the leg the split exists for:
// the browser hosts are Fable, so "the model, codec, sampler and sanitisation floor are portable" was
// an unprovable claim while the emitters sat in the same project and dragged
// `CultureInfo.InvariantCulture` in with them. Sampling is here rather than only encode/decode
// because the sampler's LCG is 64-bit arithmetic, which is exactly the shape that transpiles
// differently — compile-checked here, value-checked by the suite's seeded vectors on .NET.
let private idlTouch =
    let vocab: Idl =
        { Kinds =
            [ { Tag = "Note"
                Category = "leaf"
                Annotations = Annotations.Empty
                Fields =
                  [ { Name = "text"
                      Type = TStr
                      Opt = Required
                      Annotations = Annotations.Empty
                      Aliases = []
                      Presence = None
                      Keyed = false }
                    // Phase 113 — one ANNOTATED field, so the Fable leg actually reaches
                    // `Artifact.annotationsJson`. An empty set short-circuits before any of
                    // it runs, so an all-empty vocabulary would compile the type and prove
                    // nothing about the projection that reads it.
                    { Name = "weight"
                      Type = TFloat
                      Opt = Optional
                      Annotations =
                        { Annotations.Empty with
                            Deprecated =
                                Some
                                    { Replacement = Some "text"
                                      Message = Some "carried by the text slot since 0.18.0" }
                            InProcessOnly = false
                            Since = Some "0.18.0" }
                      Aliases = []
                      Presence = None
                      Keyed = false } ] }
              { Tag = "Box"
                Category = "container"
                Annotations = Annotations.Empty
                Fields =
                  [ { Name = "children"
                      Type = TList TNode
                      Opt = Required
                      Annotations = Annotations.Empty
                      Aliases = []
                      Presence = None
                      Keyed = false } ] } ]
          Unions = []
          Enums = [ Declare.enumOf "Tone" [ "Calm"; "Loud" ] ]
          Records = []
          Defaults = []
          NodeFields = []
          Ops = []
          Wire = WireShape.Default
          Harden = HardenPolicy.Undeclared
          // Core 0.43.0 (Phase 644): the vocabulary declares data only.
          Contracts = [] }

    // `trySampleNodes` is the one spelling from Core 0.36.0 (Phase 384), which removed `sampleNodes`.
    let sampled =
        match Sample.trySampleNodes vocab [ "Note"; "Box" ] 20260821 4 with
        | Ok values -> values
        | Error refusal -> failwithf "the sampler refused the vocabulary at %s: %s" refusal.At refusal.Reason

    let roundTripped =
        sampled
        |> List.map (fun v ->
            match Encode.encode vocab v with
            | Error e -> e
            | Ok json ->
                match Decode.decode vocab json with
                | Ok _ -> json
                | Error e -> e)
        |> String.concat "|"

    sprintf
        "%d/%s/%s/%s/%d"
        (String.length (Artifact.render vocab))
        (Sanitize.sanitizeUrlOrBlank "javascript:alert(1)")
        (Sanitize.scrubMarkdown "[x](javascript:alert(1))")
        roundTripped
        (Map.count (Sanitize.sanitizeAttributes (Map.ofList [ "onclick", "x"; "title", "t" ])))

// Attributed (Phase 81) — the attributed-stream lift + envelope codec must be Fable-clean on
// encode AND decode (GP3): liftWitness derives an attributed witness, whose Encode/Decode wrap the inner
// codec in an attribution envelope decoded via the self-contained JSONL scanner.
let private attributedTouch =
    let sw: StreamWitness<int, int, string> =
        { Apply = fun op st -> Ok(st + op)
          Encode = fun op -> Json.render (JInt op)
          Decode = fun s -> Json.parse s |> Result.bind (Decoder.describing Decoder.int) }

    let lifted = Attributed.liftWitness sw

    let a: Attributed<int> =
        { Actor = "a"
          Session = "s"
          Turn = Some 1
          At = "t"
          Op = 5 }

    match lifted.Decode(lifted.Encode a) with
    | Ok a' -> sprintf "%d/%A" a'.Op a'.Turn
    | Error e -> e

// FoldConfluence (Phase 100) — the N-lane fold pack over a tiny inline string witness: the DAG
// carriage, the pairwise conflict sweep, the canonical report and the shrinker must all be
// Fable-clean, since a local-first client folds its own lanes in the browser.
let private foldConfluenceTouch =
    let sw: StreamWitness<string, string, string> =
        { Apply = fun op st -> Ok(st + op)
          Encode = id
          Decode = Ok }

    let noAddr: Set<string> = Set.empty

    let fp (_: string) : Footprint =
        { Footprint.empty with
            Reads = noAddr
            StructureWrites = noAddr
            ContentWrites = noAddr
            UnknownParentWrites = noAddr }

    let gen: LaneGen<string, string> =
        { State0 = ""
          BaseOp = "base"
          Lanes = fun n r -> [ for i in 1..n -> [ "op" + string i ] ], r }

    // Core 0.36.0 renames the family `laneFoldLawsAt` (Phase 390), same parameters.
    let results = FoldConfluence.laneFoldLawsAt sw fp id gen 2 3 2

    sprintf "%d/%d" (List.length results) (List.length (FoldConfluence.arrivalOrders 3))

// Phase 121 — the sample-adequacy guard. `laneFoldLaws` above reaches `reached` already, so this
// touch exists for the parts it does not: the generic `check` over an `AdequacyDemand` list, both
// demand shapes, and the census. A Fable-clean claim about a surface nothing compiles is a claim
// about nothing.
let private sampleAdequacyTouch =
    let demands: AdequacyDemand<int> list =
        [ ReachesEvery("parity", [ "even"; "odd" ], (fun n -> [ (if n % 2 = 0 then "even" else "odd") ]))
          Spans("magnitude", 2, id) ]

    let results = SampleAdequacy.check "smoke" 1 demands [ 1; 2 ]

    let censusKinds =
        SampleAdequacy.census
        |> List.map (fun (_, cls) ->
            match cls with
            | Guarded ds -> List.length ds
            | Unconditional _ -> 0)
        |> List.sum

    sprintf "%d/%b/%d" (List.length results) (results |> List.forall (fun r -> r.Passed)) censusKinds

// Phase 126 — the construct-then-encode family. It has to be Fable-clean for the same reason the
// rest of the kit does, and one more: the authoring surfaces it certifies are the builders a client
// calls, so a law that only ran on .NET would certify the wrong host. Both arms are touched — the
// adopted one and the by-name not-adopted report — because the second is a whole branch.
let private constructThenEncodeTouch =
    let codec: Corpus.Codec<string> =
        { Encode = fun s -> Json.render (JStr s)
          Decode = fun s -> Json.parse s |> Result.bind (Decoder.describing Decoder.str) }

    let witness: ConstructWitness<string> =
        { Surface = "the smoke's own constructor"
          Construct = fun s -> Ok(String.concat "" [ s ]) }

    let cases =
        [ { Corpus.Name = "one"
            Corpus.Kind = Corpus.RoundTrip
            Corpus.Json = codec.Encode "x"
            Corpus.Tag = "str" } ]

    let adopted = Conformance.constructThenEncodeLaws "smoke" codec (Some witness) cases
    let notAdopted = Conformance.constructThenEncodeLaws "smoke" codec None cases

    sprintf "%b/%b" (adopted |> List.forall (fun r -> r.Passed)) (notAdopted |> List.exists (fun r -> not r.Passed))

// Column.Ops (Phase 185) — the columnar op-algebra's whole round trip: `canApply`, `apply`, the
// partial `invert` (the undo a browser-side editor needs), the wire codec's encode AND decode, and
// the `StreamWitness` that makes a table's edits a hash-chained stream. Named deliberately, like
// `deltaTouch` and `incrementalTouch`: the package's own Description ends "Fable-clean", and until
// this phase nothing in the repository held it to that.
#if CORE_FABLE_COMPUTE
let private columnOpsTouch =
    let t: Table =
        { Schema = [ Field.create "id" StringType; Field.create "amount" IntType ]
          Columns = [ strColumn "id" [ "r0" ]; intColumn "amount" [ 1 ] ] }

    let op = SetCell("amount", 0, Int 2)

    let applied =
        match ColumnOps.canApply op t with
        | Error r -> Error r
        | Ok() -> ColumnOps.apply op t

    let inverted =
        applied
        |> Result.bind (fun _ -> ColumnOps.invert op t)
        |> Result.map (fun back -> ColumnOps.decode (ColumnOps.encode back))

    sprintf
        "%A/%A/%A"
        inverted
        (ColumnOps.changeOf op)
        (ColumnOps.streamWitness.Apply op t |> Result.mapError ColumnOps.rejectionString)

// LinearAlgebra (fuaran-core#590, from compute 0.43.0) — the matrix type. The pinned elementary functions it
// once held left for Fuaran.Compute.Elementary at 0.45.0 (touched below).
let private linAlgTouch =
    sprintf "%A" (Fuaran.Compute.LinearAlgebra.Matrix.identity 2)

// Elementary (from compute 0.45.0, fuaran#2703) — the pinned elementary functions, one special function and the
// pinned generator, whose Fable bytes the package promises; each float is written with `%.17g` so the node leg
// byte-compares it.
let private elementaryTouch =
    let e = Fuaran.Compute.Elementary.Elementary.exp 1.0
    let p = Fuaran.Compute.Elementary.Elementary.normalCdf 0.0
    let g = Fuaran.Compute.Elementary.Special.gammaLn 5.5
    let rng = Fuaran.Compute.Elementary.Rng.ofSeed 42L 0
    let u = Fuaran.Compute.Elementary.Rng.uniform53 rng
    sprintf "%.17g|%.17g|%.17g|%.17g" e p g u

// Regression (from compute 0.45.0) — ordinary least squares over the design `[1, x]`.
let private regressionTouch =
    let x =
        Fuaran.Compute.LinearAlgebra.Matrix.init 4 2 (fun i j -> if j = 0 then 1.0 else float i)

    let y = Vector.adopt [| 1.0; 3.0; 5.0; 8.0 |]

    match Fuaran.Compute.Regression.LeastSquares.solve x y with
    | Ok fit ->
        let coefficients =
            fit.Coefficients
            |> List.map (function
                | Some c -> sprintf "%.17g" c
                | None -> "-")
            |> String.concat ","

        sprintf "%s|%.17g" coefficients fit.Rss
    | Error e -> sprintf "%A" e

// Solvers (from compute 0.45.0) — a bisection under a stated stopping rule.
let private solversTouch =
    let rule =
        Fuaran.Compute.Solvers.StoppingRule.create 200 (Fuaran.Compute.Solvers.StoppingTest.AbsoluteStep 1e-13)

    match Fuaran.Compute.Solvers.Root.bisect rule (fun x -> x * x * x - 2.0 * x - 5.0) 2.0 3.0 with
    | Ok s -> sprintf "%.17g|%d" s.State s.Iterations
    | Error e -> sprintf "%A" e

// Distributions (from compute 0.45.0) — the pinned Student t quantile and the normal quantile.
// From the mathematics 0.57.0 the closed `Continuous` union's `StudentT` and `Normal` cases shadow
// the modules of the same names under Fable, so both are read through `Continuous.quantile`, whose
// arms call those modules (the standard normal's `0 + 1 * q` is `q` exactly).
let private distributionsTouch =
    sprintf
        "%.17g|%.17g"
        (Fuaran.Compute.Distributions.Continuous.quantile (Fuaran.Compute.Distributions.Continuous.StudentT 7.0) 0.975)
        (Fuaran.Compute.Distributions.Continuous.quantile
            (Fuaran.Compute.Distributions.Continuous.Normal(0.0, 1.0))
            0.975)

// The compute touches, consumed by `main` below. Empty when the compute packages are not compiled
// (a Core-only cut), so nothing outside this block names a compute type or module.
let private computeTouches =
    [ dataFrameTouch
      // `deltaTouch` was defined by Phase 98 but never referenced here, so the whole point of the
      // file — a compile error attached to the line that names the surface — did not apply to it.
      (sprintf "%A" deltaTouch)
      (sprintf "%A" incrementalTouch)
      slotAndClockTouch
      columnOpsTouch
      linAlgTouch
      elementaryTouch
      regressionTouch
      solversTouch
      distributionsTouch ]
#else
let private computeTouches: string list = []
#endif

// Observer (Phase 185) — the runtime-verification seam, reached through its witness and the pure
// state it threads (Phase 298; the OO adapter left at 0.37.0, Phase 386). The whole engine is
// reached: register, update, derive, snapshot, observe the tree.
let private observerTouch =
    let w =
        ObserverWitness.create<int, string> (fun n -> if n > 1 then [ "over" ] else [])

    let st, _ = ObserverWitness.register w "n0" 1 None ObserverWitness.empty
    let st, _ = ObserverWitness.update w "n0" 2 st

    sprintf
        "%A/%d"
        (ObserverWitness.snapshot st "n0" |> Option.map (fun o -> o.Flags))
        (ObserverWitness.observeTree st "n0" |> List.length)

// ContentAddress (Phase 382) — the content address of a wire value under a named encoding profile,
// the renderer and the hash in one package. Unconditional since Phase 2039 raised the pin to 0.35.2.
let private contentAddressTouch =
    match ContentAddress.ofValue EncodingProfile.current (JStr "smoke") with
    | Ok d -> "content-address:" + d.Hex
    | Error e -> "content-address:error:" + e

// The column ownership contract (Phase 424's deferred Fable-smoke task, carried by Phase 2226): RUN,
// not only compiled, because what it certifies is a property of the transpiled storage. Under Fable a
// `Vector<bool>` is a packed `Uint8ClampedArray` (Phase 431), so a borrowed bool element is the number
// `1` or `0`: the reads below take it as a CONDITION, as the contract says, and render every read
// through `%b`, so a packed read that leaked a number would print differently on the two pipelines.
// `Conformance.columnOwnershipLaws` (Phase 418) runs green over those reads, and goes red, naming the
// right column and part, for the two writes Phase 431 hand-checked under Fable: a write through a
// borrowed bool VALUES vector, and a write one past a view's MASK into its neighbour's. A verdict that
// is not the expected one raises, which fails the run on .NET and under node alike; each verdict is
// also printed as a `VEC` line, so the runner byte-compares the two pipelines' accounts of it.
let private ownershipLines () : string list =
    let sampleColumn (name: string) (columns: Column list) =
        columns |> List.find (fun c -> c.Name = name)

    let boolReads (columns: Column list) : string =
        match Column.tryBools (sampleColumn "b" columns) with
        | Some xs ->
            let lent = Vector.Unsafe.borrow xs

            // The borrowed element chooses between two strings. `if a[i] then true else false` is NOT
            // a read as a condition under Fable: the compiler folds it to `a[i]`, which is the packed
            // number, and the parity leg printed `1` where .NET printed `true` until it was written so.
            [ for i in 0 .. xs.Length - 1 ->
                  let viaBorrow = if lent.Array[lent.Offset + i] then "T" else "F"
                  let viaCell = Column.cell i (sampleColumn "b" columns) = Bool xs[i]
                  sprintf "%b%s%b" xs[i] viaBorrow viaCell ]
            |> String.concat ","
        | None -> failwith "core-fable: the ownership sample has no bool column b"

    let mutable lastReads = ""

    let readEverything (columns: Column list) =
        for c in columns do
            for i in 0 .. Column.length c - 1 do
                Column.cell i c |> ignore

        lastReads <- boolReads columns

    let flipBoolValue (columns: Column list) =
        match Column.tryBools (sampleColumn "b" columns) with
        | Some xs ->
            let lent = Vector.Unsafe.borrow xs
            lent.Array[lent.Offset] <- not lent.Array[lent.Offset]
        | None -> failwith "core-fable: the ownership sample has no bool column b"

    let maskOverrun (columns: Column list) =
        match Column.validity (sampleColumn "f" columns) with
        | Mask m ->
            let lent = Vector.Unsafe.borrow m
            let next = lent.Offset + lent.Length
            lent.Array[next] <- not lent.Array[next]
        | AllValid -> failwith "core-fable: the ownership sample holds f's mask as a Mask whatever the draw"

    let green = Conformance.columnOwnershipLaws readEverything 4242 50

    match green |> List.filter (fun r -> not r.Passed) with
    | [] -> ()
    | failed -> failwithf "core-fable: the ownership law is red over reads alone: %A" failed

    let redNaming (label: string) (operation: Column list -> unit) (expected: string) (absent: string) =
        match
            Conformance.columnOwnershipLaws operation 4242 20
            |> List.filter (fun r -> not r.Passed)
        with
        | [ { Counterexample = Some cx } ] when cx.Contains expected && not (cx.Contains absent) ->
            sprintf "VEC column-ownership %s red %s" label expected
        | other -> failwithf "core-fable: the %s go-red did not name %s alone: %A" label expected other

    [ sprintf "VEC column-ownership reads green %d %s" (List.length green) lastReads
      redNaming "bool-borrow-write" flipBoolValue "column 3 \"b\" (bool): the bytes of its values moved" "validity mask"
      redNaming
          "mask-overrun"
          maskOverrun
          "column 2 \"g\" (float): the bytes of its validity mask moved"
          "column 1 \"f\"" ]

/// The value leg. Defined only when the restored `Fuaran.Core.Conformance` ships the table — the
/// runner reads that off the restore rather than off a version number, and says so either way. The
/// ownership lines and the relation line ride it, so the two pipelines' answers are byte-compared
/// with the table's.
let private emitVectors () =
#if CORE_PARITY
    ParityVectors.lines () @ ownershipLines () @ [ "VEC relation " + relationTouch ]
    |> List.iter (printfn "%s")

    true
#else
    false
#endif

// Phase 118 — the VALUE leg's entry point. `--vectors` prints the cross-pipeline table and nothing
// else. It is a MODE of this program rather than a project of its own on purpose: the table has to
// be transpiled by the same Fable invocation that gates the surfaces it measures, or the two claims
// drift apart. Without `CORE_PARITY` the mode exits non-zero rather than printing nothing, so a
// runner that asked for vectors can never read an empty table as agreement.
[<EntryPoint>]
let main argv =
    if Array.contains "--vectors" argv then
        if emitVectors () then
            0
        else
            // A NON-ZERO status, not an empty table. (Fable drops `main`'s return value, so this code
            // speaks to the .NET run; under node the runner reads the lines, and an absent table is
            // a line-count mismatch there.)
            eprintfn "core-fable: --vectors asked of a build without CORE_PARITY"
            2
    else
        // Reference each touch so nothing is dead-code-eliminated before the compiler sees it.
        [ treeTouch
          sha256Touch
          attributedTouch
          (sprintf "%A" opsTouch)
          wireTouch
          (sprintf "%A" opStreamTouch)
          (sprintf "%A" dagTouch)
          (sprintf "%A" hashTouch)
          validatorTouch
          functionTouch
          (sprintf "%A" columnTouch)
          chainBreakTouch
          queryTouch
          (sprintf "%A" (List.length conformanceTouch))
          projectionTouch
          propagationTouch
          relationTouch
          aiSurfaceTouch
          idlTouch
          foldConfluenceTouch
          sampleAdequacyTouch
          constructThenEncodeTouch
          observerTouch
          contentAddressTouch
          unitTouch
          textTouch ]
        @ arrowTouches
        @ computeTouches
        |> List.iter (printfn "%s")

        0
