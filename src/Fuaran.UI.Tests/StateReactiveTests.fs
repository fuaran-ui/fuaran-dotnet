module Fuaran.UI.Tests.StateReactive

// ============================================================================
//  Phase 106 — state-channel-driven live re-render of all `Binding.State`
//  readers.
//
//  Acceptance criteria pinned by these tests (the .NET-testable pieces; the
//  React re-render itself is browser-only and exercised by the catalog
//  fixture under Playwright):
//
//   1. `Render.collectStateKeys` finds every `Binding.State` key a tree reads
//      — across layout children, disclosure / Metric / label-value-row
//      bindings, and accessibility — and DEDUPES two readers of one key into
//      a single set entry (the "two surfaces, one key" shape).
//   2. State-free trees collect the empty set (zero-cost: `renderStateReactive`
//      subscribes to nothing, so the opt-in stays free for trees that read no
//      state).
//   3. `StateStore.subscribeKeys`: TWO subscribers registered for the same
//      key BOTH fire on a single `set` of that key — the .NET proxy for "two
//      surfaces both re-render on one global Action.SetState". A subscriber
//      keyed on K stays silent when an unrelated key J changes.
//   4. Opt-out path: a value written with NO subscriber registered notifies
//      nobody (legacy per-component-subscription behaviour is preserved — the
//      auto-subscription only fires when a surface opts in).
//   5. Subscription lifecycle: the unsubscribe thunk stops further
//      notifications (no leak across mount/unmount); the empty-key-set
//      subscription is a no-op.
// ============================================================================

open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer

type private Msg = NoOp

// F# 10 `box _` types as `obj | null`; `StateStore.set` takes a non-null
// `obj`. Same `nn` workaround the other test modules use.
let private nn (value: 'T) : obj = box value |> Unchecked.nonNull

// `StateStore` is a process-wide singleton; tests use distinct keys and
// always unsubscribe what they subscribe so they don't cross-talk.

let private metricBoundTo (id: string) (key: string) : Node<Msg> =
    Fuaran.metric
        id
        { Defaults.metric with
            Label = TextSource.Literal "Revenue"
            Value = binding.state key 0.0 }

let private labelValueBoundTo (id: string) (key: string) : Node<Msg> =
    Fuaran.labelValueRow
        id
        { Defaults.labelValueRow with
            Label = TextSource.Literal "Net"
            Value = binding.state key 0.0 }

let private stack (id: string) (children: Node<Msg> list) : Node<Msg> =
    Fuaran.stack
        id
        { Defaults.stack with
            Children = children }

// `StateStore` is a process-wide singleton; Expecto parallelises test lists
// by default, so these must run sequentially relative to each other — the
// keyless-subscribe + subscribeKeys counters would otherwise see `set`s from
// sibling Phase 106 tests interleaving on the shared store.
[<Tests>]
let tests =
    testSequenced
    <| testList
        "Phase 106 — state-channel live re-render"
        [
          // ── collectStateKeys ─────────────────────────────────────────────
          test "collectStateKeys returns empty for a state-free tree" {
              let tree =
                  stack
                      "root"
                      [ Fuaran.metric
                            "k"
                            { Defaults.metric with
                                Label = TextSource.Literal "Static" } ]

              Expect.isEmpty (Render.collectStateKeys tree |> Set.toList) "no Binding.State readers ⇒ empty set"
          }

          test "collectStateKeys finds a single Binding.State key on a Metric source" {
              let tree = metricBoundTo "k" "terms"
              Expect.equal (Render.collectStateKeys tree) (Set.ofList [ "terms" ]) "the Metric's state key is collected"
          }

          test "collectStateKeys DEDUPES two surfaces reading the same key" {
              // The canonical "two readers, one key" shape: a Metric and a
              // label-value row in the same stack both bound to "terms".
              let tree =
                  stack "root" [ metricBoundTo "metric" "terms"; labelValueBoundTo "lvr" "terms" ]

              Expect.equal
                  (Render.collectStateKeys tree)
                  (Set.ofList [ "terms" ])
                  "two readers of one key collapse to a single set entry"
          }

          test "collectStateKeys collects distinct keys across nested layout children" {
              let inner = stack "inner" [ metricBoundTo "metric" "terms" ]

              let disclosure =
                  Fuaran.disclosure
                      "disc"
                      { Defaults.disclosure with
                          Heading = TextSource.Literal "More"
                          Open = binding.state "panelOpen" false
                          Children = [ inner ] }

              Expect.equal
                  (Render.collectStateKeys disclosure)
                  (Set.ofList [ "panelOpen"; "terms" ])
                  "the disclosure's Open key + the nested Metric's source key are both found"
          }

          test "collectStateKeys reads keys out of an accessibility binding" {
              let node =
                  { metricBoundTo "k" "terms" with
                      Accessibility =
                          Some
                              { Label = Some(binding.state "ariaLabelKey" "")
                                LabelledBy = None
                                DescribedBy = None
                                Role = None
                                Speak = None
                                LiveRegion = None
                                Hidden = None } }

              Expect.equal
                  (Render.collectStateKeys node)
                  (Set.ofList [ "terms"; "ariaLabelKey" ])
                  "accessibility Label binding contributes its state key"
          }

          // ── the grid's three `*StateKey` slots ───────────────────────────
          // Tidy-Up (Phase 932 finding): `sortStateKey` gained its subscription
          // in Phase 818 and `pageStateKey` — added by Phase 862 and read at
          // render time through `BindingResolver.readPageDescriptor` — simply
          // never gained the same line, so a pager write moved the page position
          // in State and nothing on screen followed it.
          //
          // This test pins all THREE slots at once, because the interesting
          // content is the asymmetry: sort and page subscribe, edit does not.
          // `editStateKey` is a write DESTINATION with no reader anywhere in the
          // renderer, so subscribing it would be a subscription to a key this
          // walk cannot show anyone reads.
          test "collectStateKeys subscribes a grid's sortStateKey AND pageStateKey, but not editStateKey" {
              let grid: Node<Msg> =
                  { Id = "orders"
                    Kind =
                      NodeKind.DataGrid(
                          { Defaults.dataGrid with
                              Source = binding.state "orders-rows" Seq.empty
                              SortStateKey = Some "orders-sort"
                              PageSize = Some 25
                              PageStateKey = Some "orders-page"
                              EditStateKey = Some "orders-edit"
                              RowKeyField = Some "id"
                              Columns =
                                  [ { Defaults.columnErased with
                                        Label = "Id"
                                        Field = Some "id"
                                        Sortable = Some true } ] }
                      )
                    State = None
                    Style = None
                    Accessibility = None
                    Motion = Defaults.Motion.none
                    Fallback = None
                    ExtraAttributes = None
                    KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
                    Tooltip = None
                    Visible = None }

              Expect.equal
                  (Render.collectStateKeys grid)
                  (Set.ofList [ "orders-rows"; "orders-sort"; "orders-page" ])
                  "source + sortStateKey + pageStateKey subscribe; editStateKey (a write destination) does not"

              // Both slots are STATE-channel reads, so neither may leak onto the
              // filter channel — the `, channel` guard on each arm is what stops
              // it, and without this line dropping that guard stays green.
              Expect.isEmpty
                  (Render.collectFilterKeys grid |> Set.toList)
                  "the grid's state slots contribute nothing to the filter channel"
          }

          // ── StateStore.subscribeKeys — the re-render trigger ─────────────
          test "two subscribers for the same key BOTH fire on a single set" {
              let mutable a = 0
              let mutable b = 0

              let unsubA =
                  StateStore.subscribeKeys (Set.ofList [ "p106-shared" ]) (fun () -> a <- a + 1)

              let unsubB =
                  StateStore.subscribeKeys (Set.ofList [ "p106-shared" ]) (fun () -> b <- b + 1)

              try
                  StateStore.set "p106-shared" (nn 1.0)
                  Expect.equal a 1 "first surface re-rendered"
                  Expect.equal b 1 "second surface re-rendered on the same set"
              finally
                  unsubA ()
                  unsubB ()
          }

          test "a key-scoped subscriber stays silent for unrelated keys" {
              let mutable fired = 0

              let unsub =
                  StateStore.subscribeKeys (Set.ofList [ "p106-watched" ]) (fun () -> fired <- fired + 1)

              try
                  StateStore.set "p106-unrelated" (nn 2.0)
                  Expect.equal fired 0 "a write to a different key does not re-render this surface"
                  StateStore.set "p106-watched" (nn 3.0)
                  Expect.equal fired 1 "a write to the watched key does re-render"
              finally
                  unsub ()
          }

          test "opt-out: a set with no subscriber notifies nobody (legacy preserved)" {
              // No subscribeKeys call — the pre-Phase-106 model. The write
              // simply lands in the store; no surface is forced to re-render.
              StateStore.set "p106-optout" (nn 4.0)

              Expect.equal
                  (StateStore.get "p106-optout")
                  (Some(nn 4.0))
                  "value is stored without any subscription wiring"
          }

          test "unsubscribe stops further notifications (no leak)" {
              let mutable fired = 0

              let unsub =
                  StateStore.subscribeKeys (Set.ofList [ "p106-leak" ]) (fun () -> fired <- fired + 1)

              StateStore.set "p106-leak" (nn 5.0)
              Expect.equal fired 1 "fires while subscribed"
              unsub ()
              StateStore.set "p106-leak" (nn 6.0)
              Expect.equal fired 1 "does not fire after unsubscribe — subscription cleaned up"
          }

          test "subscribeKeys with an empty key set is a no-op subscription" {
              let mutable fired = 0
              let unsub = StateStore.subscribeKeys Set.empty (fun () -> fired <- fired + 1)
              StateStore.set "p106-empty" (nn 7.0)
              Expect.equal fired 0 "an empty key set never fires"
              unsub () // returned thunk is safe to call
          }

          test "keyless subscribe still fires on any key (backward compat)" {
              let mutable fired = 0
              let unsub = StateStore.subscribe (fun () -> fired <- fired + 1)

              try
                  StateStore.set "p106-anyA" (nn 8.0)
                  StateStore.set "p106-anyB" (nn 9.0)
                  Expect.equal fired 2 "the keyless subscriber fires on every set regardless of key"
              finally
                  unsub ()
          } ]

// ============================================================================
//  Phase 2899 — `renderStateReactiveWith` renders under the host's context.
//
//  On .NET the reactive entry renders once (SSR), so what is pinned here is
//  that single render: the transform is handed the context the plain entry
//  renders under, what it supplies (a runtime, a telemetry sink) is what the
//  render runs against, and it cannot replace the live Sources. The browser
//  half — the same context reaching a reader boundary's re-render — is in
//  `tests/fable-render` (`DomMountTests.fs`, `ReaderBoundaryRenderTests.fs`).
//
//  The observable is the seam the `Custom` arm calls INTO before it builds any
//  element (`TryGetCustomRendererInScope`), because the .NET-side element is
//  opaque; a probe that throws there is caught by the per-node guard, which
//  reports through the context's telemetry sink. Every claim has its control.
// ============================================================================

open Fuaran.UI.Renderer.Runtime
open Fuaran.UI.Telemetry.Abstractions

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

/// A runtime that records every `Custom` lookup it is asked for, and throws on
/// it when `throws` is set. Everything else is the diagnostic runtime.
type private LookupProbe(throws: bool) =
    let lookups = ResizeArray<string>()
    member _.Lookups = List.ofSeq lookups

    interface IFuaranRuntime with
        member _.Call(e, o) = Runtime.diagnostic.Call(e, o)
        member _.Notify(c, p) = Runtime.diagnostic.Notify(c, p)
        member _.Navigate(r) = Runtime.diagnostic.Navigate(r)
        member _.SetState(k, v) = Runtime.diagnostic.SetState(k, v)
        member _.InvokeAiTool(t, a) = Runtime.diagnostic.InvokeAiTool(t, a)
        member _.WriteToClipboard(t) = Runtime.diagnostic.WriteToClipboard(t)

        member _.ReadFileBody(f, e, o) =
            Runtime.diagnostic.ReadFileBody(f, e, o)

        member _.Warn(m) = Runtime.diagnostic.Warn(m)
        member _.LayoutObserver = None
        member _.TryRenderCustom(_, _, _) = None
        member _.TryGetCustomRenderer(_, _) = None
        member _.TryRenderCustomInScope(_, _, _, _) = None

        member _.TryGetCustomRendererInScope(_, moduleId, componentId) =
            lookups.Add(moduleId + "." + componentId)

            if throws then
                failwith "the registry is unavailable"

            None

        member _.CanDispatch(_) = true
        member _.TryLoadGuest(_) = None

let private showKey = "phase-2899.show"

/// A `Custom` node shown while `showKey` reads true.
let private dial () : Node<Msg> =
    { Fuaran.custom "dial" "widgets" "dial" Map.empty None [] with
        Visible = Some(Binding.State(showKey, None)) }

/// The .NET element throws at its first property; the seams it reached first
/// are what these cases read.
let private tolerantly (f: unit -> 'a) : unit =
    try
        f () |> ignore
    with _ ->
        ()

let private shown (value: bool) (body: unit -> unit) : unit =
    StateStore.reset ()
    StateStore.set showKey (nn value)

    try
        body ()
    finally
        StateStore.reset ()

[<Tests>]
let hostContextTests =
    testSequenced
    <| testList
        "Phase 2899 — renderStateReactiveWith renders under the host's context (.NET)"
        [ test "the transform is handed the plain entry's context, live state merged" {
              shown true (fun () ->
                  let mutable seen = None

                  tolerantly (fun () ->
                      Render.renderStateReactiveWith
                          (fun ctx ->
                              seen <- Some ctx
                              ctx)
                          BindingResolver.empty
                          ignore
                          (dial ()))

                  match seen with
                  | Some ctx ->
                      Expect.isTrue (obj.ReferenceEquals(ctx.Runtime, Runtime.diagnostic)) "the diagnostic runtime"
                      Expect.isNone ctx.TelemetrySink "no telemetry sink"
                      Expect.isNone ctx.ActionSink "no action sink"
                      Expect.isTrue (obj.ReferenceEquals(ctx.Policy, RenderPolicy.defaults)) "the default policy"
                      Expect.isTrue (Map.containsKey showKey ctx.Sources.State) "the live store merged into Sources"
                  | None -> failtest "the transform was not applied")
          }

          test "control: the plain entry renders under the diagnostic runtime, not the host's" {
              shown true (fun () ->
                  let probe = LookupProbe(false)
                  tolerantly (fun () -> Render.renderStateReactive BindingResolver.empty ignore (dial ()))
                  Expect.equal probe.Lookups [] "the host's runtime was never reached")
          }

          test "the host's runtime is the one the render looks a Custom renderer up in" {
              shown true (fun () ->
                  let probe = LookupProbe(false)

                  tolerantly (fun () ->
                      Render.renderStateReactiveWith
                          (fun ctx ->
                              { ctx with
                                  Runtime = probe :> IFuaranRuntime })
                          BindingResolver.empty
                          ignore
                          (dial ()))

                  Expect.equal probe.Lookups [ "widgets.dial" ] "one lookup, in the host's runtime")
          }

          test "a render failure reaches the host's telemetry sink" {
              shown true (fun () ->
                  let failures = Failures()

                  tolerantly (fun () ->
                      Render.renderStateReactiveWith
                          (fun ctx ->
                              { ctx with
                                  Runtime = LookupProbe(true) :> IFuaranRuntime
                                  TelemetrySink = Some(failures :> IFuaranTelemetrySink) })
                          BindingResolver.empty
                          ignore
                          (dial ()))

                  match failures.All with
                  | [ failure ] ->
                      Expect.equal failure.NodeId "dial" "reported against the Custom node"
                      Expect.equal failure.CaughtBy RenderFailureSource.PerNodeGuard "by the per-node guard"
                      Expect.stringContains failure.ErrorMessage "the registry is unavailable" "with its message"
                  | other -> failtest (sprintf "expected one reported failure, got %d" other.Length))
          }

          test "control: the same failure with no sink supplied reaches no sink" {
              shown true (fun () ->
                  let failures = Failures()

                  tolerantly (fun () ->
                      Render.renderStateReactiveWith
                          (fun ctx ->
                              { ctx with
                                  Runtime = LookupProbe(true) :> IFuaranRuntime })
                          BindingResolver.empty
                          ignore
                          (dial ()))

                  Expect.equal failures.All [] "nothing was wired to it")
          }

          test "the transform cannot replace the live Sources" {
              // The store hides the node; the transform's Sources would show it.
              shown false (fun () ->
                  let probe = LookupProbe(false)

                  tolerantly (fun () ->
                      Render.renderStateReactiveWith
                          (fun ctx ->
                              { ctx with
                                  Runtime = probe :> IFuaranRuntime
                                  Sources =
                                      { ctx.Sources with
                                          State = Map.add showKey (nn true) ctx.Sources.State } })
                          BindingResolver.empty
                          ignore
                          (dial ()))

                  Expect.equal
                      probe.Lookups
                      []
                      "the node stayed hidden: the live Sources were laid over the transform's")
          }

          test "control: the store showing the node reaches the host's runtime" {
              shown true (fun () ->
                  let probe = LookupProbe(false)

                  tolerantly (fun () ->
                      Render.renderStateReactiveWith
                          (fun ctx ->
                              { ctx with
                                  Runtime = probe :> IFuaranRuntime })
                          BindingResolver.empty
                          ignore
                          (dial ()))

                  Expect.equal probe.Lookups [ "widgets.dial" ] "the shown node was looked up")
          } ]
