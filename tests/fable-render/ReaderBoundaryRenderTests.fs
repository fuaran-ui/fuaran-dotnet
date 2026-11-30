module FableRender.ReaderBoundaryRenderTests

// ============================================================================
//  Phase 2886 — a node re-rendered by its own reader keeps its error boundary.
//
//  Under `renderStateReactive` a write re-renders the reader boundaries that
//  read the written key (Phase 2530). A failure must be routed the same way on
//  that re-render as on the first render: to the enclosing `ErrorBoundary`'s
//  fallback when one encloses the failing node, else to the per-node
//  placeholder. Both halves need a mounted tree and a store write, so they are
//  unreachable on .NET, where no boundary is placed.
//
//  What keeps it so: no reader boundary is placed inside an `ErrorBoundary`'s
//  child (`placeBoundary` declines under `InErrorBoundary`), and the walk
//  attributes the child's reads to the `ErrorBoundary` node, so a write
//  re-renders the boundary node itself and its synchronous catch sees the
//  throw. Deleting that decline turns the two "inside" cases red: the failing
//  node then renders behind its own deferred boundary and shows the per-node
//  placeholder.
//
//  The failing node is an ordinary one: a metric whose computed value throws
//  when the state key reads `bad`. Each claim has its control beside it: a
//  write that keeps the value good must still re-render the reader, so a
//  re-render case measures a re-render that happened.
// ============================================================================

#if FABLE_COMPILER
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Telemetry.Abstractions
open FableRender.Dom
open FableRender.Expecto

type private Msg = NoOp

let private key = "phase-2886.gauge"
let private good = 1.0
let private alsoGood = 7.0
let private bad = 2.0

let private metric (id: string) (value: Binding<float>) : Node<Msg> =
    Fuaran.metric
        id
        { Defaults.metric with
            Label = TextSource.Literal id
            Value = value }

/// Reads the key, so the surface subscribes it and a write re-renders.
let private probe () : Node<Msg> =
    metric "probe" (Binding.State(key, None))

/// An ordinary node whose render throws while the key reads `bad`. Its value
/// reads the key, so it is a reader; its label is read from the host clock
/// through an accessor that throws, which nothing between it and the per-node
/// guard catches (a throwing `Computed` is caught by the resolver instead).
let private bomb () : Node<Msg> =
    Fuaran.metric
        "bomb"
        { Defaults.metric with
            Label =
                TextSource.Bound(
                    Binding.Now(
                        (fun _ ->
                            match StateStore.get key with
                            | Some v when unbox<float> v = bad -> failwith "the gauge blew up"
                            | _ -> "bomb"),
                        None
                    )
                )
            Value = Binding.State(key, None) }

/// The sources the surface renders against: the clock is furnished, so the
/// bomb's accessor runs.
let private sources: BindingResolver.BindingSources =
    { BindingResolver.empty with
        Now = "2026-11-28T00:00:00Z" }

let private stack (id: string) (children: Node<Msg> list) : Node<Msg> =
    Fuaran.stack
        id
        { Defaults.stack<Msg> with
            Children = children }

let private guarded (child: Node<Msg>) : Node<Msg> =
    Fuaran.errorBoundary
        "guard"
        { Defaults.errorBoundary with
            Child = child
            Fallback =
                Fuaran.heading
                    "guard-fallback"
                    { Defaults.heading with
                        Text = TextSource.Literal "the gauge is unavailable" } }

let private inside () : Node<Msg> =
    stack "root" [ guarded (stack "guarded" [ probe (); bomb () ]) ]

let private outside () : Node<Msg> = stack "root" [ probe (); bomb () ]

/// Every render failure the host's sink is told about (Phase 2899).
type private Failures() =
    let records = ResizeArray<RenderFailureTelemetry>()
    member _.All = List.ofSeq records

    interface IFuaranTelemetrySink with
        member _.RecordOpApply _ = ()
        member _.RecordDeny _ = ()
        member _.RecordRenderFailure t = records.Add t
        member _.RecordProviderCall _ = ()
        member _.RecordCacheStat _ = ()
        member _.RecordValidateOutcome _ = ()

/// One reactive surface mounted from `initial` through `entry`, each commit
/// synchronous.
type private Surface(entry: Node<Msg> -> RenderedElement, tree: Node<Msg>, initial: float) =
    do StateStore.reset ()
    do StateStore.set key (box initial)
    let container = newContainer ()
    let root = createRoot container

    do flushSync (fun () -> rootRender root (entry tree))

    new(tree: Node<Msg>, initial: float) = Surface(Render.renderStateReactive sources ignore, tree, initial)

    member _.Write(value: float) : unit =
        flushSync (fun () -> StateStore.set key (box value))

    member _.Text: string = (unbox<Browser.Types.HTMLElement> container).textContent

    member _.Has(selector: string) : bool =
        not (isNull ((unbox<Browser.Types.HTMLElement> container).querySelector selector))

    member _.Close() : unit =
        flushSync (fun () -> rootUnmount root)
        removeContainer container
        StateStore.reset ()

let private showsFallback (s: Surface) : unit =
    Expect.isTrue (s.Text.Contains "the gauge is unavailable") ("the boundary's fallback, in: " + s.Text)
    Expect.isFalse (s.Has "[data-fuaran-render-failed]") "not the per-node placeholder"

let private showsPlaceholder (s: Surface) : unit =
    Expect.isTrue (s.Has "[data-fuaran-render-failed]") ("the per-node placeholder, in: " + s.Text)
    Expect.isFalse (s.Text.Contains "the gauge is unavailable") "no boundary fallback"

let private using (tree: Node<Msg>) (initial: float) (body: Surface -> unit) : unit =
    let s = Surface(tree, initial)

    try
        body s
    finally
        s.Close()

let tests =
    testList
        "Phase 2886 — a reader re-render keeps its error boundary"
        [ testCase "control: inside an ErrorBoundary, a good value renders and a good write re-renders"
          <| fun () ->
              using (inside ()) good (fun s ->
                  Expect.isFalse (s.Text.Contains "the gauge is unavailable") "no fallback"
                  Expect.isFalse (s.Has "[data-fuaran-render-failed]") "no placeholder"
                  Expect.isFalse (s.Text.Contains "7") "the probe does not yet read the next value"
                  s.Write alsoGood
                  Expect.isTrue (s.Text.Contains "7") "the write re-rendered the reader")

          testCase "inside an ErrorBoundary, a node failing on the first render shows the fallback"
          <| fun () -> using (inside ()) bad showsFallback

          testCase "inside an ErrorBoundary, a node failing on its reader's re-render shows the fallback"
          <| fun () ->
              using (inside ()) good (fun s ->
                  s.Write bad
                  showsFallback s)

          testCase "outside any ErrorBoundary, a node failing on the first render shows the placeholder"
          <| fun () ->
              using (outside ()) bad (fun s ->
                  showsPlaceholder s
                  Expect.isTrue (s.Has "[data-fuaran-node-id=\"probe\"]") "its sibling stays live")

          testCase "outside any ErrorBoundary, a node failing on its reader's re-render shows the placeholder"
          <| fun () ->
              using (outside ()) good (fun s ->
                  Expect.isFalse (s.Has "[data-fuaran-render-failed]") "control: nothing failed yet"
                  s.Write bad
                  showsPlaceholder s
                  Expect.isTrue (s.Has "[data-fuaran-node-id=\"probe\"]") "its sibling stays live") ]

// ============================================================================
//  Phase 2899 — a reader boundary re-renders under the host's context.
//
//  A reader boundary keeps the context the surface built and rebuilds only its
//  Sources, so what a host supplies through `renderStateReactiveWith` is what a
//  reader's re-render runs under. The observable is the host's telemetry sink:
//  the failure on the re-render above is reported to it, by the route that
//  caught it. Each case's control is the sink before the write.
// ============================================================================

let private reported (tree: Node<Msg>) (body: Surface -> Failures -> unit) : unit =
    let failures = Failures()

    let entry =
        Render.renderStateReactiveWith
            (fun ctx ->
                { ctx with
                    TelemetrySink = Some(failures :> IFuaranTelemetrySink) })
            sources
            ignore

    let s = Surface(entry, tree, good)

    try
        body s failures
    finally
        s.Close()

/// Every failure the sink was told of is the bomb's, reported against `nodeId`
/// (the failing node under the per-node guard, the boundary node under an
/// `ErrorBoundary`) by `source`.
let private onlyBomb (failures: Failures) (nodeId: string) (source: RenderFailureSource) : unit =
    match failures.All with
    | [] -> failtest "the host's sink was told of no failure"
    | all ->
        for failure in all do
            Expect.equal failure.NodeId nodeId "reported against the node that caught it"
            Expect.equal failure.CaughtBy source "by the route that caught it"
            Expect.isTrue (failure.ErrorMessage.Contains "the gauge blew up") "with its own message"

let hostContextTests =
    testList
        "Phase 2899 — a reader re-render runs under the host's context"
        [ testCase "outside any ErrorBoundary, a failure on a reader re-render reaches the host's sink"
          <| fun () ->
              reported (outside ()) (fun s failures ->
                  Expect.equal failures.All [] "control: nothing reported before the write"
                  s.Write bad
                  showsPlaceholder s
                  onlyBomb failures "bomb" RenderFailureSource.PerNodeGuard)

          testCase "inside an ErrorBoundary, a failure on a reader re-render reaches the host's sink"
          <| fun () ->
              reported (inside ()) (fun s failures ->
                  Expect.equal failures.All [] "control: nothing reported before the write"
                  s.Write bad
                  showsFallback s
                  onlyBomb failures "guard" RenderFailureSource.ErrorBoundary) ]
#endif
