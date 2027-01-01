module Fuaran.UI.Renderer.ComputeHost

// ============================================================================
//  Fuaran — browser dynamic-import compute-evaluator host (Phase 3359, D110).
//
//  `Fuaran.UI.Renderer.Core` routes `Binding.Transform` and `Binding.Expr`
//  evaluation through `BindingResolver.IComputeEvaluator` with zero static
//  `Fuaran.Compute.DataFrame` evaluator imports under Fable. This module owns
//  the browser-side lazy loader that dynamically `import()`s
//  `Fuaran.UI.Query.QueryEvaluator` on demand when a rendered tree encounters
//  a `Binding.Transform` or `Binding.Expr` with no pre-registered evaluator:
//
//    - Non-compute trees never invoke the loader and carry zero DataFrame /
//      Regression / LinearAlgebra evaluator bytes in their entry chunk.
//    - When a tree encounters `Binding.Transform` or `Binding.Expr` before an
//      evaluator is registered, `BindingResolver` reports `NotResolved` (zero
//      false `RenderFailureTelemetry`) and `Render.fs` wraps that node in
//      `renderPending`, which triggers the memoised dynamic `import()` once,
//      installs the resolved evaluator via `BindingResolver.registerComputeEvaluator`,
//      and re-renders all waiting mounted subtrees to the exact evaluated DOM.
//    - Transient import rejections clear the memoised pending promise and emit
//      `Diagnostics.warn` so a subsequent mount or `preload ()` can retry.
//    - Hosts wanting instant first-frame client pipeline evaluation call
//      `ComputeHost.preload ()` ahead of mount or `ComputeHost.register` with
//      a synchronous `IComputeEvaluator` (e.g. `ComputeHost.ofBundle QueryEvaluator.bundle`).
//
//  On `.NET` (`#if !FABLE_COMPILER`), `BindingResolver` already ships the
//  synchronous evaluator out of the box and this module also adapts
//  `QueryEvaluator.bundle` synchronously.
// ============================================================================

#nowarn "1182" // unused values in cross-pipeline arms

open Fable.Core
open Fable.Core.JsInterop
open Fuaran.UI
open Fuaran.UI.Renderer.ReactBinding

/// Adapt a `QueryEvaluator.EvaluatorBundle` to `BindingResolver.IComputeEvaluator`.
/// Uses only record-field reads so referencing `ofBundle` in a Fable module
/// never introduces a static runtime import of `QueryEvaluator.js`.
let ofBundle (bundle: QueryEvaluator.EvaluatorBundle) : BindingResolver.IComputeEvaluator =
    { new BindingResolver.IComputeEvaluator with
        member _.Prepare(table) = bundle.Prepare table
        member _.ToTable(prepared) = bundle.ToTable prepared

        member _.EvalPrepared(resolve, env, pipeline, prepared) =
            bundle.EvalPrepared resolve env pipeline prepared

        member _.EvalPipeline(resolve, env, pipeline, input) =
            bundle.EvalPipeline resolve env pipeline input

        member _.FormatError(error) = bundle.FormatError error }

#if FABLE_COMPILER
[<Emit("Promise.resolve($0)")>]
let private resolvedPromise (value: 'T) : JS.Promise<'T> = jsNative

[<Emit("$0.then($1)")>]
let private promiseThen (p: JS.Promise<'a>) (onFulfilled: 'a -> 'b) : JS.Promise<'b> = jsNative

[<Emit("$0.then($1, function (e) { $2(e); throw e; })")>]
let private promiseMapOrRecover (p: JS.Promise<'a>) (onFulfilled: 'a -> 'b) (onRejected: obj -> unit) : JS.Promise<'b> =
    jsNative

[<Emit("$0.then($1, $2)")>]
let private promiseObserve (p: JS.Promise<'a>) (onFulfilled: 'a -> unit) (onRejected: obj -> unit) : unit = jsNative

let private defaultEvaluatorLoader () : JS.Promise<BindingResolver.IComputeEvaluator> =
    promiseThen (importValueDynamic QueryEvaluator.bundle) ofBundle

let mutable private evaluatorLoader: unit -> JS.Promise<BindingResolver.IComputeEvaluator> =
    defaultEvaluatorLoader

let mutable private pendingLoad: JS.Promise<BindingResolver.IComputeEvaluator> option =
    None

let mutable private loadedRevision = 0
let mutable private nextListenerId = 0
let private listeners = System.Collections.Generic.Dictionary<int, unit -> unit>()

let private notifyListeners () : unit =
    // Snapshot values so a listener unsubscribing during notification cannot
    // mutate the dictionary during iteration.
    let snapshot = ResizeArray<unit -> unit>(listeners.Count)

    for kv in listeners do
        snapshot.Add kv.Value

    for callback in snapshot do
        callback ()

let internal subscribe (listener: unit -> unit) : unit -> unit =
    let id = nextListenerId
    nextListenerId <- id + 1
    listeners[id] <- listener

    fun () -> listeners.Remove id |> ignore

let internal revision () : int = loadedRevision

/// Register a synchronous `IComputeEvaluator` for instant first-frame client
/// evaluation and wake any mounted subtrees waiting on lazy loading.
let register (evaluator: BindingResolver.IComputeEvaluator) : unit =
    BindingResolver.registerComputeEvaluator evaluator
    pendingLoad <- None
    loadedRevision <- loadedRevision + 1
    notifyListeners ()

/// Clear the process-default compute evaluator and any in-flight dynamic-import
/// promise (primarily for tests verifying lazy loading from a cold state).
let clear () : unit =
    BindingResolver.clearComputeEvaluator ()
    pendingLoad <- None
    loadedRevision <- loadedRevision + 1

/// True when a process-default compute evaluator is installed and ready for
/// synchronous evaluation.
let isReady () : bool =
    BindingResolver.currentComputeEvaluator () |> Option.isSome

let private ensureLoaded () : JS.Promise<BindingResolver.IComputeEvaluator> =
    match BindingResolver.currentComputeEvaluator () with
    | Some evaluator -> resolvedPromise evaluator
    | None ->
        match pendingLoad with
        | Some p -> p
        | None ->
            let p =
                promiseMapOrRecover
                    (evaluatorLoader ())
                    (fun evaluator ->
                        // Preserve any evaluator that was registered synchronously
                        // while the dynamic import was in flight.
                        let active =
                            match BindingResolver.currentComputeEvaluator () with
                            | Some existing -> existing
                            | None ->
                                BindingResolver.registerComputeEvaluator evaluator
                                evaluator

                        pendingLoad <- None
                        loadedRevision <- loadedRevision + 1
                        notifyListeners ()
                        active)
                    (fun err ->
                        pendingLoad <- None
                        Diagnostics.warn (sprintf "ComputeHost: failed to load compute evaluator chunk: %O" err) err)

            pendingLoad <- Some p
            p

/// Preload the browser compute-evaluator chunk ahead of first render
/// (Phase 3359, D110). Memoised: concurrent or repeated calls share a single
/// dynamic `import()` and resolve immediately once an evaluator is installed.
let preload () : JS.Promise<unit> = promiseThen (ensureLoaded ()) ignore

let internal setLoaderForTest (loader: unit -> JS.Promise<BindingResolver.IComputeEvaluator>) : unit =
    evaluatorLoader <- loader
    BindingResolver.clearComputeEvaluator ()
    pendingLoad <- None
    loadedRevision <- loadedRevision + 1

let internal resetForTest () : unit =
    evaluatorLoader <- defaultEvaluatorLoader
    BindingResolver.clearComputeEvaluator ()
    pendingLoad <- None
    loadedRevision <- loadedRevision + 1

type private PendingComputeProps =
    {| renderResolved: unit -> RenderedElement
       pendingElement: RenderedElement |}

let private pendingComputeComponent (props: PendingComputeProps) : RenderedElement =
    let rev, setRev = React.useState (fun () -> loadedRevision)

    React.useEffect (
        (fun () ->
            let mutable disposed = false

            let notify () =
                if not disposed then
                    setRev loadedRevision

            let unsubscribe = subscribe notify

            if BindingResolver.currentComputeEvaluator().IsSome then
                if rev <> loadedRevision then
                    notify ()
            else
                promiseObserve (ensureLoaded ()) (fun _ -> notify ()) (fun _ -> ())

            fun () ->
                disposed <- true
                unsubscribe ()),
        [||]
    )

    if BindingResolver.currentComputeEvaluator().IsSome then
        props.renderResolved ()
    else
        props.pendingElement

let internal renderPending
    (renderResolved: unit -> RenderedElement)
    (pendingElement: RenderedElement)
    : RenderedElement =
    ReactInterop.createComponent
        (box pendingComputeComponent)
        (box
            {| renderResolved = renderResolved
               pendingElement = pendingElement |})

// Arm the lazy-loader posture on module init under Fable so `BindingResolver`
// reports `NotResolved` (zero false render-failure telemetry) while a dynamic
// import is pending rather than `Errored`.
do BindingResolver.setAsyncComputeLoaderAvailable true
#else
/// The synchronous reference `IComputeEvaluator` backed by `Fuaran.UI.Query.QueryEvaluator`
/// on `.NET`.
let referenceEvaluator: BindingResolver.IComputeEvaluator =
    ofBundle QueryEvaluator.bundle

/// Register a synchronous `IComputeEvaluator` as the process default.
let register (evaluator: BindingResolver.IComputeEvaluator) : unit =
    BindingResolver.registerComputeEvaluator evaluator

/// Clear the process-default compute evaluator (primarily for tests).
let clear () : unit =
    BindingResolver.clearComputeEvaluator ()

/// True when a process-default compute evaluator is installed.
let isReady () : bool =
    BindingResolver.currentComputeEvaluator () |> Option.isSome

/// Browser-only dynamic-import preload helper; on `.NET` the synchronous
/// evaluator is already wired out of the box.
let preload () : JS.Promise<unit> = jsNative

do
    if BindingResolver.currentComputeEvaluator () |> Option.isNone then
        BindingResolver.registerComputeEvaluator referenceEvaluator
#endif
