module FableRender.SubtreeMemoTests

// ============================================================================
//  Phase 2550 — the element half of Phase 2547's subtree memo.
//
//  `src/Fuaran.UI.Tests/SubtreeMemoTests.fs` pins the memo's value-level pieces
//  on .NET: the decision, the table and the generation. It cannot pin what the
//  memo is FOR, because the client renderer's elements are Feliz's and do not
//  build on .NET. Here they do: under Fable, `Render.render` returns real React
//  elements, so the claim is asserted on the elements themselves.
//
//  Four keys, each with its own case: a kept node under the same context and
//  generation is the IDENTICAL element; a store write, a new context and a new
//  node each rebuild; a node under an action sink is never memoised. And one
//  control without which the first case would be vacuous: with the memo off,
//  two renders of one node are two elements.
// ============================================================================

#if FABLE_COMPILER
open Fable.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Ops.ActionInvocation
open FableRender.Dom
open FableRender.Expecto

/// Every element reachable from `root` through `props.children`, depth-first.
/// Function components are not entered: what they return is React's to build
/// at commit, and the memo's claim is about the element `render` returns.
[<Emit("""(() => {
  const found = [];
  const walk = (e) => {
    if (e == null || typeof e !== "object") return;
    if (Array.isArray(e)) { e.forEach(walk); return; }
    found.push(e);
    if (e.props) walk(e.props.children);
  };
  walk($0);
  return found;
})()""")>]
let private elementsOf (root: RenderedElement) : obj array = jsNative

[<Emit("($0.props != null ? $0.props[$1] : undefined)")>]
let private propOf (element: obj) (name: string) : obj = jsNative

[<Emit("($0.innerHTML || '')")>]
let private innerHtml (element: obj) : string = jsNative

/// The element carrying `data-fuaran-node-id = id` in `root`'s element tree.
/// Absent is a failure, never a pass: a probe that cannot find its subject has
/// proved nothing.
let private elementFor (id: string) (root: RenderedElement) : obj =
    match
        elementsOf root
        |> Array.tryFind (fun e -> (propOf e "data-fuaran-node-id") = box id)
    with
    | Some e -> e
    | None -> failtest (sprintf "no element in the rendered tree carries data-fuaran-node-id=%s" id)

let private heading (id: string) (text: string) : Node<obj> =
    Fuaran.heading
        id
        { Defaults.heading with
            Text = TextSource.Literal text }

let private root (children: Node<obj> list) : Node<obj> =
    Fuaran.stack
        "memo-root"
        { Defaults.stack with
            Children = children }

let private memoContext (node: Node<obj>) : Render.RenderContext<obj> =
    { Render.RenderContext.create BindingResolver.empty ignore node with
        SubtreeMemo = true }

/// A sink that records nothing: its presence on the context is the subject.
let private quietSink: IActionInvocationSink =
    { new IActionInvocationSink with
        member _.CaptureMode = ActionCaptureMode.Redacted
        member _.RecordActionInvocation _ = () }

let tests =
    testList
        "Phase 2547 — the subtree memo, on the elements"
        [ testCase "control: with the memo off, two renders of one node are two elements"
          <| fun () ->
              let node = heading "h" "memoised text"
              let ctx = Render.RenderContext.create BindingResolver.empty ignore node
              Expect.notSame (box (Render.render ctx node)) (box (Render.render ctx node)) "memo off"

          testCase "a kept node under the same context and generation is the identical element"
          <| fun () ->
              let node = heading "h" "memoised text"
              let ctx = memoContext node
              let first = Render.render ctx node
              Expect.same (box (Render.render ctx node)) (box first) "the second render serves the first element"

          testCase "a kept child under a rebuilt parent is the identical element"
          <| fun () ->
              // The host shape the memo pays for: the parent is rebuilt, the child is kept.
              let kept = heading "kept" "unchanged"
              let first = root [ kept; heading "moving" "one" ]
              let ctx = memoContext first
              let before = elementFor "kept" (Render.render ctx first)

              let after =
                  elementFor "kept" (Render.render ctx (root [ kept; heading "moving" "two" ]))

              Expect.same after before "the kept child's element is reused under a new parent"

          testCase "a store write rebuilds"
          <| fun () ->
              let node = heading "h" "memoised text"
              let ctx = memoContext node
              let first = Render.render ctx node
              StateStore.set "fable-render.memo.write" (box 1.0)
              let second = Render.render ctx node
              Expect.notSame (box second) (box first) "an element built before a write is not served after it"
              Expect.same (box (Render.render ctx node)) (box second) "the rebuilt element is memoised again"
              StateStore.remove "fable-render.memo.write"

          testCase "Phase 3041: a fresh context wrapper with the SAME stable environment hits"
          <| fun () ->
              let node = heading "h" "memoised text"
              let ctx = memoContext node
              let first = Render.render ctx node

              let wrapped =
                  { ctx with
                      SubtreeMemo = true
                      CurrentNodeId = Some "other" }

              Expect.same
                  (box (Render.render wrapped node))
                  (box first)
                  "same stable env hits across fresh context wrapper"

          testCase "a context with a changed environment field rebuilds"
          <| fun () ->
              let node = heading "h" "memoised text"
              let ctx = memoContext node
              let first = Render.render ctx node
              let other = { ctx with Dispatch = (fun _ -> ()) }

              Expect.notSame
                  (box (Render.render other node))
                  (box first)
                  "changed environment field misses and rebuilds"

          testCase "a new node rebuilds"
          <| fun () ->
              let node = heading "h" "memoised text"
              let ctx = memoContext node
              let first = Render.render ctx node
              let equal = heading "h" "memoised text"
              Expect.notSame (box (Render.render ctx equal)) (box first) "the node key is identity, not structure"

          testCase "a node under an action sink is never memoised"
          <| fun () ->
              let node = heading "h" "memoised text"

              let ctx =
                  { memoContext node with
                      ActionSink = Some quietSink }

              Expect.notSame
                  (box (Render.render ctx node))
                  (box (Render.render ctx node))
                  "an action sink defeats the memo"

          testCase "Phase 3041 (clause F9): InnerHtmlPropCache LRU eviction preserves MRU entries under Fable"
          <| fun () ->
              let cache = Render.InnerHtmlPropCache<string>(3)
              let mutable n = 0

              let mk (k: string) =
                  n <- n + 1
                  sprintf "%s#%d" k n

              let a = cache.GetOrAdd("<a>", mk)
              let _ = cache.GetOrAdd("<b>", mk)
              let c = cache.GetOrAdd("<c>", mk)
              let _ = cache.GetOrAdd("<a>", mk)
              let _ = cache.GetOrAdd("<d>", mk)
              Expect.equal cache.Count 3 "bounded at capacity"
              Expect.equal (cache.TryGet "<a>") (Some a) "MRU <a> preserved"
              Expect.equal (cache.TryGet "<c>") (Some c) "MRU <c> preserved"
              Expect.equal (cache.TryGet "<b>") None "LRU <b> evicted"

          testCase
              "Phase 3041: equal-write suppression, NaN, mixed numerics, structured values & explicit notify under Fable"
          <| fun () ->
              let checkStore
                  (resetStore: unit -> unit)
                  (setVal: string -> obj -> unit)
                  (notifyKey: string -> unit)
                  (subKeys: Set<string> -> (unit -> unit) -> (unit -> unit))
                  =
                  resetStore ()
                  let mutable hits = 0
                  let u = subKeys (Set.ofList [ "k" ]) (fun () -> hits <- hits + 1)

                  try
                      // First write of absent key notifies even when equal to empty default.
                      setVal "k" (box "")
                      Expect.equal hits 1 "first write notifies"
                      let g1 = StateStore.generation ()
                      setVal "k" (box "")
                      Expect.equal hits 1 "equal string suppresses"
                      Expect.equal (StateStore.generation ()) g1 "equal string leaves generation unchanged"

                      // Boolean
                      setVal "k" (box false)
                      Expect.equal hits 2 "string -> bool notifies"
                      setVal "k" (box false)
                      Expect.equal hits 2 "equal bool suppresses"

                      // NaN equals NaN under JS Number.isNaN
                      setVal "k" (box nan)
                      Expect.equal hits 3 "bool -> NaN notifies"
                      let g3 = StateStore.generation ()
                      setVal "k" (box nan)
                      Expect.equal hits 3 "repeated NaN suppresses under Fable JS"
                      Expect.equal (StateStore.generation ()) g3 "repeated NaN leaves generation unchanged"

                      // Mixed numeric types (int, float, int64/BigInt, decimal)
                      setVal "k" (box 1)
                      Expect.equal hits 4 "NaN -> 1 notifies"
                      let g4 = StateStore.generation ()
                      setVal "k" (box 1.0)
                      setVal "k" (box 1L)
                      setVal "k" (box 1m)
                      Expect.equal hits 4 "1 = 1.0 = 1L (BigInt) = 1m (Decimal) suppresses under Fable JS"
                      Expect.equal (StateStore.generation ()) g4 "mixed equal numerics leave generation unchanged"

                      // Precision boundary above 2^53: float 2^53 vs BigInt 2^53+1 must NOT match
                      setVal "k" (box 9007199254740992.0)
                      Expect.equal hits 5 "write 2^53 float notifies"
                      setVal "k" (box 9007199254740993L)
                      Expect.equal hits 6 "2^53 float vs 2^53+1 BigInt notifies under Fable JS"

                      // Structured value always notifies even with same reference
                      let row = Map.ofList [ "id", box "r1" ]
                      setVal "k" (box row)
                      setVal "k" (box row)
                      Expect.equal hits 8 "structured value always notifies"

                      // Explicit notify
                      setVal "k" (box "steady")
                      Expect.equal hits 9 "change to steady notifies"
                      setVal "k" (box "steady")
                      Expect.equal hits 9 "equal steady suppresses"
                      notifyKey "k"
                      Expect.equal hits 10 "explicit notify fires"
                  finally
                      u ()
                      resetStore ()

              checkStore StateStore.reset StateStore.set StateStore.notify StateStore.subscribeKeys
              checkStore FilterStore.reset FilterStore.set FilterStore.notify FilterStore.subscribeKeys
              checkStore SelectionStore.reset SelectionStore.set SelectionStore.notify SelectionStore.subscribeKeys
              checkStore QueryStore.reset QueryStore.set QueryStore.notify QueryStore.subscribeKeys

          testCase "Phase 3041 (clause F9): O(1) selector subscription under Fable"
          <| fun () ->
              SelectionStore.reset ()
              let mutable r1 = 0
              let mutable r2 = 0
              let mutable r3 = 0
              let u1 = SelectionStore.subscribeSelector "g" "r1" (fun () -> r1 <- r1 + 1)
              let u2 = SelectionStore.subscribeSelector "g" "r2" (fun () -> r2 <- r2 + 1)
              let u3 = SelectionStore.subscribeSelector "g" "r3" (fun () -> r3 <- r3 + 1)

              try
                  SelectionStore.set "g" (box "r1")
                  Expect.equal (r1, r2, r3) (1, 0, 0) "only r1 notified"
                  SelectionStore.set "g" (box "r2")
                  Expect.equal (r1, r2, r3) (2, 1, 0) "only r1 and r2 notified; r3 untouched"
              finally
                  u1 ()
                  u2 ()
                  u3 ()
                  SelectionStore.reset ()

          testCase
              "D113: client stored cards render withheld totals, host notes, dynamic chart marks equal to compiled chart markup, and invalidate SubtreeMemo on SourceAccounts change"
          <| fun () ->
              let priorEvaluator = BindingResolver.currentComputeEvaluator ()
              let wasChartReady = ChartHost.isReady ()
              ComputeHost.register (ComputeHost.ofBundle QueryEvaluator.bundle)
              ChartHost.register (ChartHost.ofBundle ChartBundle.bundle)

              try
                  let mountHtml (sources: BindingSources) (tree: Node<obj>) : string =
                      let container = newContainer ()
                      let root = createRoot container

                      try
                          let ctx = Render.RenderContext.create sources ignore tree
                          flushSync (fun () -> rootRender root (Render.render ctx tree))
                          innerHtml container
                      finally
                          flushSync (fun () -> rootUnmount root)
                          removeContainer container

                  // 1. SubtreeMemo invalidation when `SourceAccounts` changes on a chart's `BindingSources`.
                  let rows: Row list =
                      [ Map.ofList [ "day", box "2024-09-05"; "north", box 110.0; "south", box 55.0 ]
                        Map.ofList [ "day", box "2024-09-09"; "north", box 120.0; "south", box 60.0 ] ]

                  let mark =
                      ChartAnnotation.EventMarker(
                          ChartAnnotationX.Date "2024-09-06",
                          Some(TextSource.Literal "Day not drawn")
                      )

                  let storedTrendChart: Node<obj> =
                      Fuaran.chart
                          "trend-chart"
                          { Defaults.chart with
                              Kind = ChartKind.Line
                              Source = Binding.Query("trend", unbox, None)
                              XField = "day"
                              XScale = Some ChartXScale.Temporal
                              YFields = [ "north"; "south" ]
                              Title = Some(TextSource.Literal "Site trend") }

                  let compiledMarkedChart: Node<obj> =
                      Fuaran.chart
                          "trend-chart"
                          { Defaults.chart with
                              Kind = ChartKind.Line
                              Source = Binding.Query("trend", unbox, None)
                              XField = "day"
                              XScale = Some ChartXScale.Temporal
                              YFields = [ "north"; "south" ]
                              Annotations = Some [ mark ]
                              Title = Some(TextSource.Literal "Site trend") }

                  let plainSources =
                      { BindingSources.empty with
                          QueryResults = Map.ofList [ "trend", box rows ] }

                  let markedSources =
                      BindingSources.applyOutcomes
                          BindingSources.empty
                          [ Ok(
                                "trend",
                                box rows,
                                { Complete = true
                                  Marks = [ mark ]
                                  Notes = [] }
                            ) ]

                  let ctxPlain =
                      { Render.RenderContext.create plainSources ignore storedTrendChart with
                          SubtreeMemo = true }

                  let elPlain1 = Render.render ctxPlain storedTrendChart
                  let elPlain2 = Render.render ctxPlain storedTrendChart
                  Expect.same (box elPlain1) (box elPlain2) "unchanged SourceAccounts hits SubtreeMemo"

                  let ctxMarked =
                      { ctxPlain with
                          Sources = markedSources }

                  let elMarked = Render.render ctxMarked storedTrendChart
                  Expect.notSame (box elPlain1) (box elMarked) "changed SourceAccounts invalidates SubtreeMemo"

                  // 2. Client DOM markup of stored chart with dynamic `Marks` equals compiled chart with `Annotations`.
                  let clientStoredMarkedHtml = mountHtml markedSources storedTrendChart
                  let clientCompiledMarkedHtml = mountHtml plainSources compiledMarkedChart

                  Expect.isTrue
                      (clientStoredMarkedHtml.Contains "Day not drawn")
                      "client chart DOM carries dynamic mark label"

                  Expect.equal
                      clientStoredMarkedHtml
                      clientCompiledMarkedHtml
                      "client chart DOM markup with dynamic Marks equals compiled chart DOM markup"

                  // 3. Client stored breakdown card: withheld figure hides total and shows note; complete shows total and hides note.
                  let gbp0 = CellFormat.Currency("GBP", Some 0, None)

                  let breakdownPageJson =
                      Fuaran.Core.Canonical.write
                          Fuaran.Core.Rendering.CrossHost
                          (Fuaran.Core.JObj
                              [ "kind", Fuaran.Core.JStr "pageDocument"
                                "provenance",
                                Fuaran.Core.JObj
                                    [ "at", Fuaran.Core.JStr "2026-10-30T09:00:00Z"
                                      "author", Fuaran.Core.JStr "team-admin" ]
                                "requests",
                                Fuaran.Core.JObj
                                    [ "breakdown",
                                      Fuaran.Core.JObj
                                          [ "kind", Fuaran.Core.JStr "presentation"
                                            "payload",
                                            Fuaran.Core.JObj
                                                [ "metrics", Fuaran.Core.JArr [ Fuaran.Core.JStr "revenue" ]
                                                  "tableId", Fuaran.Core.JStr "sales.site" ] ]
                                      "has-notes",
                                      Fuaran.Core.JObj
                                          [ "kind", Fuaran.Core.JStr "projection"
                                            "payload",
                                            Fuaran.Core.JObj
                                                [ "kind", Fuaran.Core.JStr "notes"
                                                  "output", Fuaran.Core.JStr "boolean"
                                                  "source", Fuaran.Core.JStr "breakdown" ] ]
                                      "is-complete",
                                      Fuaran.Core.JObj
                                          [ "kind", Fuaran.Core.JStr "projection"
                                            "payload",
                                            Fuaran.Core.JObj
                                                [ "kind", Fuaran.Core.JStr "complete"
                                                  "source", Fuaran.Core.JStr "breakdown" ] ]
                                      "notes-text",
                                      Fuaran.Core.JObj
                                          [ "kind", Fuaran.Core.JStr "projection"
                                            "payload",
                                            Fuaran.Core.JObj
                                                [ "kind", Fuaran.Core.JStr "notes"
                                                  "output", Fuaran.Core.JStr "text"
                                                  "source", Fuaran.Core.JStr "breakdown" ] ]
                                      "sum-total",
                                      Fuaran.Core.JObj
                                          [ "kind", Fuaran.Core.JStr "projection"
                                            "payload",
                                            Fuaran.Core.JObj
                                                [ "kind", Fuaran.Core.JStr "sum"
                                                  "node", Fuaran.Core.JStr "b-chart"
                                                  "of", Fuaran.Core.JObj [ "field", Fuaran.Core.JStr "revenue" ]
                                                  "source", Fuaran.Core.JStr "breakdown" ] ] ]
                                "tree",
                                Generated.encodeNodeJson (
                                    Fuaran.box
                                        "b-card"
                                        { Defaults.box with
                                            Children =
                                                [ Fuaran.metric
                                                      "b-sum"
                                                      { Defaults.metric with
                                                          Label = TextSource.Literal "Total"
                                                          Value = Binding.Query("sum-total", unbox, None)
                                                          Format = gbp0 }
                                                  { Fuaran.text "b-complete-badge" "All stores included" with
                                                      Visible = Some(Binding.Query("is-complete", unbox, None)) }
                                                  Fuaran.chart
                                                      "b-chart"
                                                      { Defaults.chart with
                                                          Kind = ChartKind.Bar
                                                          Source = Binding.Query("breakdown", unbox, None)
                                                          XField = "subject"
                                                          YFields = [ "revenue" ] }
                                                  { Fuaran.callout
                                                        "b-notes"
                                                        { Defaults.callout with
                                                            Body =
                                                                TextSource.Bound(
                                                                    Binding.Query("notes-text", unbox, None)
                                                                ) } with
                                                      Visible = Some(Binding.Query("has-notes", unbox, None)) } ] }
                                )
                                "version", Fuaran.Core.JInt 1 ])

                  let doc =
                      match PageDocument.decode breakdownPageJson with
                      | Ok d -> d
                      | Error e -> failtest (sprintf "client stored breakdown decode failed: %A" e)

                  let partialRows: Row list =
                      [ Map.ofList [ "subject", box "north"; "revenue", box 120.0 ]
                        Map.ofList [ "subject", box "east"; "revenue", box 80.0 ] ]

                  let withheldInit =
                      BindingSources.applyOutcomes
                          BindingSources.empty
                          [ Ok(
                                "breakdown",
                                box partialRows,
                                { Complete = false
                                  Marks = []
                                  Notes = [ "South withheld" ] }
                            ) ]

                  let withheldClientSources =
                      PageDocument.project
                          BindingResolver.resultRows
                          BindingResolver.pagePipelineEvaluator
                          doc
                          withheldInit
                      |> BindingSources.applyOutcomes withheldInit

                  let withheldClientHtml = mountHtml withheldClientSources doc.Tree

                  Expect.isFalse
                      (withheldClientHtml.Contains "£200" || withheldClientHtml.Contains "GBP 200")
                      "client withheld card states no partial total 200"

                  Expect.isFalse (withheldClientHtml.Contains "All stores included") "client complete-only node hidden"
                  Expect.isTrue (withheldClientHtml.Contains "South withheld") "client card renders host note"

                  let fullRows: Row list =
                      partialRows @ [ Map.ofList [ "subject", box "south"; "revenue", box 45.0 ] ]

                  let fullInit =
                      BindingSources.applyOutcomes
                          BindingSources.empty
                          [ Ok("breakdown", box fullRows, SourceAccount.complete) ]

                  let fullClientSources =
                      PageDocument.project BindingResolver.resultRows BindingResolver.pagePipelineEvaluator doc fullInit
                      |> BindingSources.applyOutcomes fullInit

                  let fullClientHtml = mountHtml fullClientSources doc.Tree

                  Expect.isTrue
                      (fullClientHtml.Contains "£245"
                       || fullClientHtml.Contains "GBP 245"
                       || fullClientHtml.Contains "245")
                      "client complete card renders 245 total"

                  Expect.isTrue (fullClientHtml.Contains "All stores included") "client complete-only node shown"
                  Expect.isFalse (fullClientHtml.Contains "b-notes") "client notes callout omitted when Notes = []"
              finally
                  match priorEvaluator with
                  | Some ev -> ComputeHost.register ev
                  | None -> ComputeHost.clear ()

                  if not wasChartReady then
                      ChartHost.clear () ]
#endif
