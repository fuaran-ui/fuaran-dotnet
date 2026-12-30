module Fuaran.UI.Tests.StateStoreScoping

// ============================================================================
//  Phase 128 — StateStore scoping + reset seam.
//
//  The store is a single-process / single-threaded singleton (see the
//  assumption note in StateStore.fs). These tests pin the test-isolation
//  seam the phase ships:
//
//   1. `reset ()` clears in-memory store values.
//   2. `reset ()` clears live subscriptions (so a stale subscriber from a
//      prior case does not fire in the next).
//   3. After `reset ()`, a fresh subscriber + write behave from a clean slate
//      — the "no cross-bleed between cases" guarantee.
// ============================================================================

open Expecto
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.Runtime

let private nn (value: 'T) : obj = box value |> Unchecked.nonNull

[<Tests>]
let tests =
    testSequenced
    <| testList
        "Phase 128 — StateStore reset / scoping"
        [ test "reset clears stored values" {
              StateStore.set "p128-a" (nn 1.0)
              Expect.equal (StateStore.get "p128-a") (Some(nn 1.0)) "value present before reset"
              StateStore.reset ()
              Expect.equal (StateStore.get "p128-a") None "value gone after reset"
          }

          test "reset clears live subscriptions (no cross-bleed)" {
              let mutable fired = 0
              // Register a subscriber but deliberately never unsubscribe it —
              // the pre-128 leak that bled across cases.
              StateStore.subscribeKeys (Set.ofList [ "p128-leak" ]) (fun () -> fired <- fired + 1)
              |> ignore

              StateStore.set "p128-leak" (nn 1.0)
              Expect.equal fired 1 "fires while subscribed"

              StateStore.reset ()
              StateStore.set "p128-leak" (nn 2.0)
              Expect.equal fired 1 "the leaked subscriber is gone after reset — no cross-bleed"
          }

          test "a case can start from a clean slate after reset" {
              StateStore.set "p128-prev" (nn 99.0)
              StateStore.reset ()

              let mutable fired = 0

              let unsub =
                  StateStore.subscribeKeys (Set.ofList [ "p128-fresh" ]) (fun () -> fired <- fired + 1)

              try
                  Expect.isEmpty (StateStore.snapshot () |> Map.toList) "snapshot empty after reset"
                  StateStore.set "p128-fresh" (nn 1.0)
                  Expect.equal fired 1 "fresh subscriber fires"
                  Expect.equal (StateStore.get "p128-prev") None "prior-case value did not survive reset"
              finally
                  unsub ()
          } ]

// ============================================================================
//  Phase 128 task 4 — keyed-notify split.
//
//  `set` notifies keyless subscribers (every write) + only the keyed
//  subscribers registered for that key. These pin the split contract on the
//  process-global default store (the `subscribe` / `subscribeKeys` facade).
// ============================================================================
[<Tests>]
let keyedNotifyTests =
    testSequenced
    <| testList
        "Phase 128 — keyed-notify split"
        [ test "a write notifies the keyless subscriber AND only the matching keyed subscriber" {
              StateStore.reset ()
              let mutable keyless = 0
              let mutable watchedA = 0
              let mutable watchedB = 0

              let unsubKeyless = StateStore.subscribe (fun () -> keyless <- keyless + 1)

              let unsubA =
                  StateStore.subscribeKeys (Set.ofList [ "p128n-a" ]) (fun () -> watchedA <- watchedA + 1)

              let unsubB =
                  StateStore.subscribeKeys (Set.ofList [ "p128n-b" ]) (fun () -> watchedB <- watchedB + 1)

              try
                  StateStore.set "p128n-a" (nn 1.0)
                  Expect.equal keyless 1 "keyless fires on the write"
                  Expect.equal watchedA 1 "the subscriber watching the written key fires"
                  Expect.equal watchedB 0 "the subscriber watching a different key stays silent"
              finally
                  unsubKeyless ()
                  unsubA ()
                  unsubB ()
          }

          test "unsubscribing a keyed subscriber stops only its notifications" {
              StateStore.reset ()
              let mutable a = 0
              let mutable b = 0

              let unsubA =
                  StateStore.subscribeKeys (Set.ofList [ "p128n-shared" ]) (fun () -> a <- a + 1)

              let unsubB =
                  StateStore.subscribeKeys (Set.ofList [ "p128n-shared" ]) (fun () -> b <- b + 1)

              try
                  StateStore.set "p128n-shared" (nn 1.0)
                  Expect.equal (a, b) (1, 1) "both watchers fire while subscribed"
                  unsubA ()
                  StateStore.set "p128n-shared" (nn 2.0)
                  Expect.equal (a, b) (1, 2) "only the still-subscribed watcher fires after one unsubscribes"
              finally
                  unsubB ()
          } ]

// ============================================================================
//  Phase 128 task 3 — scope-keyed instance isolation.
//
//  `forScope` mints an isolated store per scope id so `Binding.State` keys
//  never collide across trees sharing one process, and a `resetScope` of one
//  scope never touches another or the global default.
// ============================================================================
[<Tests>]
let scopeIsolationTests =
    testSequenced
    <| testList
        "Phase 128 — scope-keyed store isolation"
        [ test "forScope returns the same instance for the same id" {
              let a = StateStore.forScope "p128s-stable"
              let b = StateStore.forScope "p128s-stable"
              Expect.isTrue (System.Object.ReferenceEquals(a, b)) "repeated forScope calls share one instance"
              StateStore.resetAllScopes ()
          }

          test "the same key in two scopes does not collide (and neither leaks to the default)" {
              StateStore.reset ()
              let tenantA = StateStore.forScope "p128s-tenantA"
              let tenantB = StateStore.forScope "p128s-tenantB"

              tenantA.Set("terms", nn "cash")
              tenantB.Set("terms", nn "real")

              Expect.equal (tenantA.Get "terms") (Some(nn "cash")) "scope A keeps its own value"
              Expect.equal (tenantB.Get "terms") (Some(nn "real")) "scope B keeps its own value — no collision"
              Expect.equal (StateStore.get "terms") None "the scoped writes never reached the global default"
              StateStore.resetAllScopes ()
          }

          test "resetScope clears only the named scope" {
              let a = StateStore.forScope "p128s-resetA"
              let b = StateStore.forScope "p128s-resetB"
              a.Set("k", nn 1.0)
              b.Set("k", nn 2.0)

              StateStore.resetScope "p128s-resetA"

              Expect.equal (a.Get "k") None "the reset scope is cleared"
              Expect.equal (b.Get "k") (Some(nn 2.0)) "the other scope is untouched"
              StateStore.resetAllScopes ()
          }

          test "a scoped subscriber fires for its own scope only" {
              let a = StateStore.forScope "p128s-subA"
              let b = StateStore.forScope "p128s-subB"
              let mutable firedA = 0

              let unsub =
                  a.SubscribeKeys(Set.ofList [ "watched" ], (fun () -> firedA <- firedA + 1))

              try
                  b.Set("watched", nn 1.0)
                  Expect.equal firedA 0 "a write to another scope does not notify this scope's subscriber"
                  a.Set("watched", nn 2.0)
                  Expect.equal firedA 1 "a write to this scope notifies its subscriber"
              finally
                  unsub ()
                  StateStore.resetAllScopes ()
          }

          test "resetAllScopes leaves the global default store intact" {
              StateStore.reset ()
              StateStore.set "p128s-global" (nn 7.0)
              let scoped = StateStore.forScope "p128s-ephemeral"
              scoped.Set("k", nn 1.0)

              StateStore.resetAllScopes ()

              Expect.equal (StateStore.get "p128s-global") (Some(nn 7.0)) "the default store survives resetAllScopes"
              // A fresh forScope after resetAllScopes is a brand-new instance.
              let again = StateStore.forScope "p128s-ephemeral"
              Expect.equal (again.Get "k") None "the dropped scope's value is gone"
              StateStore.reset ()
              StateStore.resetAllScopes ()
          }

          // Phase 3176 — the store-level half of the children's scoping law: two children binding one key hold
          // separate values, their host a third, and a child dropped and initialised again starts from its seed,
          // because its new incarnation is a new scope and its old one was disposed.
          test "two child scopes and their host hold one key apart, and a disposed scope comes back empty" {
              StateStore.reset ()
              let childA = StateStore.forScope "p3176-child:a#1"
              let childB = StateStore.forScope "p3176-child:b#1"

              childA.Set("draft", nn "draft of a")
              childB.Set("draft", nn "draft of b")
              StateStore.set "draft" (nn "draft of the host")

              Expect.equal (childA.Get "draft") (Some(nn "draft of a")) "child a holds its own"
              Expect.equal (childB.Get "draft") (Some(nn "draft of b")) "child b holds its own"
              Expect.equal (StateStore.get "draft") (Some(nn "draft of the host")) "and the host a third"

              StateStore.disposeScope "p3176-child:a#1"

              Expect.equal
                  ((StateStore.forScope "p3176-child:a#1").Get "draft")
                  None
                  "a disposed scope, asked for again, is a fresh store"

              Expect.equal ((StateStore.forScope "p3176-child:a#2").Get "draft") None "as is the next incarnation's"
              Expect.equal (childB.Get "draft") (Some(nn "draft of b")) "and child b is untouched"
              Expect.equal (StateStore.get "draft") (Some(nn "draft of the host")) "as is the host"
              StateStore.reset ()
              StateStore.resetAllScopes ()
          } ]

// ============================================================================
//  Phase 266 — scope-aware render + Mount guest-loader seam (§4o).
//
//  The renderer's `Mount` arm resolves the guest via
//  `IFuaranRuntime.TryLoadGuest scopeId`, renders it under its own scope, and
//  falls back to the declared empty state when no loader is wired. These pin
//  the .NET-observable wiring: the seam is called with the mount's scope id;
//  the default (unwired) runtime returns None so a Mount is inert (never a
//  throw). The scoped-SetState routing (guest write → forScope, host untouched)
//  is browser-triggered (render on .NET does not fire event handlers) and is
//  exercised by the scope-isolation tests above at the `StateStore` level.
// ============================================================================
let private mkNode (id: string) (kind: NodeKind<obj>) : Node<obj> =
    { Id = id
      Kind = kind
      State = None
      Style = None
      Accessibility = None
      Motion = None
      Fallback = None
      ExtraAttributes = None
      KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
      Tooltip = None
      Visible = None }

/// An `IFuaranRuntime` that records the scope ids `TryLoadGuest` is called with
/// and returns `guest` for each. All other members delegate to the diagnostic
/// runtime. `loaded` accumulates the scope ids so a test can assert the seam was
/// reached with the mount's scope.
let private recordingRuntime (loaded: ResizeArray<string>) (guest: Node<obj> option) : IFuaranRuntime =
    { new IFuaranRuntime with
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
        member _.TryGetCustomRendererInScope(_, _, _) = None
        member _.CanDispatch(_) = true

        member _.TryLoadGuest(scopeId) =
            loaded.Add scopeId
            guest }

let private mountNode (mountId: string) (scopeId: string) : Node<obj> =
    mkNode
        mountId
        (NodeKind.Mount
            { ScopeId = scopeId
              Inputs = None
              Channel =
                { Direction = ChannelDirection.OutOnly
                  MessageShape = None }
              OnBubble = Some(fun _ -> Action.Chain [])
              Capabilities = [] })

[<Tests>]
let mountScopeTests =
    testSequenced
    <| testList
        "Phase 266 — Mount scope-aware render + guest-loader seam"
        [ test "the Mount arm invokes TryLoadGuest with the mount's guest scope id" {
              let loaded = ResizeArray<string>()

              let guest =
                  mkNode
                      "guest-root"
                      (NodeKind.Box(
                          { Fuaran.UI.Defaults.box with
                              Layout = BoxLayout.Auto
                              Role = BoxRole.Section
                              Children = [] }
                      ))

              let rt = recordingRuntime loaded (Some guest)
              let host = mountNode "m266" "guest-266"

              // The Mount arm reaches the loader seam synchronously during render;
              // the final element *evaluation* is a Fable/browser concern
              // (the .NET React shim casts lazily), so we tolerate a render-eval
              // throw and assert the wiring — TryLoadGuest was consulted with the
              // mount's scope id — which happens before any such evaluation.
              let _ =
                  try
                      Render.renderWithSourcesInScope "host-266" BindingResolver.empty rt ignore host
                      |> ignore
                  with _ ->
                      ()

              Expect.equal
                  (List.ofSeq loaded)
                  [ "guest-266" ]
                  "the Mount arm called TryLoadGuest exactly once with the guest scope id"
          }

          test "the Mount arm consults the loader even when it returns None (inert guest)" {
              let loaded = ResizeArray<string>()
              let rt = recordingRuntime loaded None
              let host = mountNode "m266b" "guest-266b"

              let _ =
                  try
                      Render.renderWithSourcesInScope "host-266b" BindingResolver.empty rt ignore host
                      |> ignore
                  with _ ->
                      ()

              Expect.equal (List.ofSeq loaded) [ "guest-266b" ] "the seam was consulted with the guest scope id"
          }

          // Phase 3176 — the guest-sources hook is asked for the mount's scope and the tree it loaded, and an
          // unset hook is never a question: the guest reads its host's sources, as every mount did before it.
          test "the Mount arm asks the guest-sources hook for the guest's scope id" {
              let loaded = ResizeArray<string>()
              let asked = ResizeArray<string>()
              let guest = mkNode "guest-3176" (NodeKind.Box Fuaran.UI.Defaults.box)
              let rt = recordingRuntime loaded (Some guest)

              Render.installGuestSources (fun scopeId tree ->
                  asked.Add(scopeId + " " + tree.Id)
                  None)

              try
                  let _ =
                      try
                          Render.renderWithSourcesInScope
                              "host-3176"
                              BindingResolver.empty
                              rt
                              ignore
                              (mountNode "m3176" "guest-3176")
                          |> ignore
                      with _ ->
                          ()

                  Expect.equal
                      (List.ofSeq asked)
                      [ "guest-3176 guest-3176" ]
                      "the hook was asked once, for the guest's scope and tree"
              finally
                  Render.clearGuestSources ()

              Expect.isNone (Render.currentGuestSources ()) "and cleared, no hook is installed"
          }

          // Phase 3176 — a seam may carry its runtime decision for a mount to its bubble decision by the identity
          // of the context the renderer hands both (`Children.install` does), so the order and the shared value
          // are pinned here.
          test "the Mount arm asks WrapRuntime before GateBubble, with one context value" {
              let loaded = ResizeArray<string>()
              let calls = ResizeArray<string * obj>()
              let guest = mkNode "guest-3176b" (NodeKind.Box Fuaran.UI.Defaults.box)
              let rt = recordingRuntime loaded (Some guest)

              Render.installGuestSeam
                  { WrapRuntime =
                      fun ctx runtime ->
                          calls.Add("wrap", nn ctx)
                          runtime
                    GateBubble =
                      fun ctx raw ->
                          calls.Add("gate", nn ctx)
                          raw
                    GrantTwoWay = fun _ -> false }

              try
                  let _ =
                      try
                          Render.renderWithSourcesInScope
                              "host-3176b"
                              BindingResolver.empty
                              rt
                              ignore
                              (mountNode "m3176b" "guest-3176b")
                          |> ignore
                      with _ ->
                          ()

                  Expect.equal (calls |> Seq.map fst |> List.ofSeq) [ "wrap"; "gate" ] "WrapRuntime, then GateBubble"

                  Expect.isTrue
                      (System.Object.ReferenceEquals(snd calls[0], snd calls[1]))
                      "and both receive the same context value"
              finally
                  Render.clearGuestSeam ()
          }

          test "the diagnostic runtime's TryLoadGuest is None (seam default)" {
              Expect.isNone (Runtime.diagnostic.TryLoadGuest "any-scope") "the default runtime composes no guest loader"
          } ]

// ============================================================================
//  Phase 3041 — Equal-writes suppression, explicit notify, and O(1) Selector
//  subscriptions across StateStore, FilterStore, SelectionStore, QueryStore.
// ============================================================================

type private TestRowRecord = { Id: string; Count: int }

[<Tests>]
let equalWritesAndSelectorTests =
    let verifyStoreEqualWrites
        (label: string)
        (resetStore: unit -> unit)
        (setVal: string -> obj -> unit)
        (notifyKey: string -> unit)
        (subscribeKeyed: Set<string> -> (unit -> unit) -> (unit -> unit))
        (subscribeKeyless: (unit -> unit) -> (unit -> unit))
        =
        testList
            (sprintf "Phase 3041 — equal-writes rule on %s" label)
            [ test "equal string, number, and boolean writes suppress notification and generation" {
                  resetStore ()
                  let mutable keyedHits = 0
                  let mutable keylessHits = 0

                  let u1 =
                      subscribeKeyed (Set.ofList [ "s"; "n"; "b" ]) (fun () -> keyedHits <- keyedHits + 1)

                  let u2 = subscribeKeyless (fun () -> keylessHits <- keylessHits + 1)

                  try
                      // First writes to absent keys ALWAYS notify (even when equal to empty/0/false defaults).
                      setVal "s" (nn "")
                      setVal "n" (nn 0)
                      setVal "b" (nn false)
                      Expect.equal keyedHits 3 "first write of each absent key notifies even when equal to default"
                      Expect.equal keylessHits 3 "keyless notified for each first write"

                      let genAfterFirst = StateStore.generation ()

                      // Equal writes suppress notification and do not advance generation.
                      setVal "s" (nn "")
                      setVal "n" (nn 0)
                      setVal "b" (nn false)
                      Expect.equal keyedHits 3 "equal string/number/bool writes notify no keyed subscriber"
                      Expect.equal keylessHits 3 "equal string/number/bool writes notify no keyless subscriber"
                      Expect.equal (StateStore.generation ()) genAfterFirst "equal writes do not advance generation"

                      // Different values DO notify and advance generation.
                      setVal "s" (nn "next")
                      setVal "n" (nn 42)
                      setVal "b" (nn true)
                      Expect.equal keyedHits 6 "different values notify keyed subscribers"
                      Expect.equal keylessHits 6 "different values notify keyless subscribers"

                      Expect.isGreaterThan
                          (StateStore.generation ())
                          genAfterFirst
                          "different values advance generation"

                      // Repeat equal writes of non-default values also suppress.
                      let genAfterDiff = StateStore.generation ()
                      setVal "s" (nn "next")
                      setVal "n" (nn 42)
                      setVal "b" (nn true)
                      Expect.equal keyedHits 6 "repeated equal non-default writes suppress"

                      Expect.equal
                          (StateStore.generation ())
                          genAfterDiff
                          "generation unchanged on repeated equal write"
                  finally
                      u1 ()
                      u2 ()
                      resetStore ()
              }

              test "NaN and mixed numeric types are deterministic" {
                  resetStore ()
                  let mutable hits = 0
                  let u = subscribeKeyed (Set.ofList [ "x" ]) (fun () -> hits <- hits + 1)

                  try
                      // NaN equals NaN (float and float32), does not equal 0.0.
                      setVal "x" (nn nan)
                      Expect.equal hits 1 "first NaN write notifies"
                      let g1 = StateStore.generation ()
                      setVal "x" (nn nan)
                      setVal "x" (nn nanf)
                      Expect.equal hits 1 "repeated NaN (float or float32) suppresses notification"
                      Expect.equal (StateStore.generation ()) g1 "repeated NaN does not advance generation"

                      setVal "x" (nn 0.0)
                      Expect.equal hits 2 "NaN -> 0.0 notifies"

                      // Mixed numeric representations of the same value suppress.
                      setVal "x" (nn 1)
                      Expect.equal hits 3 "0.0 -> 1 notifies"
                      let g3 = StateStore.generation ()
                      setVal "x" (nn 1.0)
                      setVal "x" (nn 1L)
                      setVal "x" (nn 1m)
                      setVal "x" (nn 1.0f)
                      Expect.equal hits 3 "1 = 1.0 = 1L = 1m = 1.0f suppresses notification"
                      Expect.equal (StateStore.generation ()) g3 "mixed equal numeric types do not advance generation"

                      // Fractional vs int64 and precision boundary above 2^53 do NOT falsely match.
                      setVal "x" (nn 1.5)
                      Expect.equal hits 4 "1 -> 1.5 notifies"
                      setVal "x" (nn 1.5m)
                      Expect.equal hits 4 "1.5 = 1.5m suppresses"

                      setVal "x" (nn 9007199254740992.0)
                      Expect.equal hits 5 "write 2^53 float notifies"
                      setVal "x" (nn 9007199254740993L)
                      Expect.equal hits 6 "2^53 float vs 2^53+1 int64 is NOT equal and notifies"

                      // Disjoint scalar categories: string vs number vs bool never match.
                      setVal "x" (nn 1)
                      Expect.equal hits 7 "write int 1 notifies"
                      setVal "x" (nn "1")
                      Expect.equal hits 8 "int 1 vs string \"1\" notifies"
                      setVal "x" (nn true)
                      Expect.equal hits 9 "string \"1\" vs bool true notifies"
                      setVal "x" (nn 1)
                      Expect.equal hits 10 "bool true vs int 1 notifies"
                  finally
                      u ()
                      resetStore ()
              }

              test "structured values ALWAYS notify even with identical reference or contents" {
                  resetStore ()
                  let mutable hits = 0

                  let u =
                      subscribeKeyed (Set.ofList [ "rec"; "map"; "arr"; "lst" ]) (fun () -> hits <- hits + 1)

                  try
                      let r = { Id = "r1"; Count = 1 }
                      let m = Map.ofList [ "id", nn "r1" ]
                      let a = [| 1; 2; 3 |]
                      let l = [ 1; 2; 3 ]

                      setVal "rec" (nn r)
                      setVal "rec" (nn r)
                      Expect.equal hits 2 "record always notifies even on same reference"

                      setVal "map" (nn m)
                      setVal "map" (nn m)
                      Expect.equal hits 4 "map/row always notifies even on same reference"

                      setVal "arr" (nn a)
                      setVal "arr" (nn a)
                      Expect.equal hits 6 "array always notifies even on same reference"

                      setVal "lst" (nn l)
                      setVal "lst" (nn l)
                      Expect.equal hits 8 "list always notifies even on same reference"
                  finally
                      u ()
                      resetStore ()
              }

              test "explicit notify fires subscribers and advances generation without changing value" {
                  resetStore ()
                  let mutable hits = 0
                  let u = subscribeKeyed (Set.ofList [ "k" ]) (fun () -> hits <- hits + 1)

                  try
                      setVal "k" (nn "same")
                      Expect.equal hits 1 "initial write notifies"
                      setVal "k" (nn "same")
                      Expect.equal hits 1 "equal write suppresses"
                      let before = StateStore.generation ()
                      notifyKey "k"
                      Expect.equal hits 2 "explicit notify fires subscriber"
                      Expect.isGreaterThan (StateStore.generation ()) before "explicit notify advances generation"
                  finally
                      u ()
                      resetStore ()
              } ]

    testSequenced
    <| testList
        "Phase 3041 — equal-writes, persistence & O(1) selector"
        [ verifyStoreEqualWrites
              "StateStore"
              StateStore.reset
              StateStore.set
              StateStore.notify
              StateStore.subscribeKeys
              StateStore.subscribe
          verifyStoreEqualWrites
              "FilterStore"
              FilterStore.reset
              FilterStore.set
              FilterStore.notify
              FilterStore.subscribeKeys
              FilterStore.subscribe
          verifyStoreEqualWrites
              "SelectionStore"
              SelectionStore.reset
              SelectionStore.set
              SelectionStore.notify
              SelectionStore.subscribeKeys
              SelectionStore.subscribe
          verifyStoreEqualWrites
              "QueryStore"
              QueryStore.reset
              QueryStore.set
              QueryStore.notify
              QueryStore.subscribeKeys
              QueryStore.subscribe

          test "declared persistent key is STILL persisted on an equal write" {
              let writes = ResizeArray<string * string>()

              let persistence: StateStore.StatePersistence =
                  { Read = fun _ -> None
                    Write = fun k v -> writes.Add(k, v)
                    Remove = fun _ -> ()
                    RemovePrefix = fun _ -> () }

              let inst = StateStore.StateStoreInstance("test.", persistence)
              inst.DeclarePersistent [ "theme" ]
              let mutable hits = 0
              let u = inst.SubscribeKeys(Set.ofList [ "theme" ], fun () -> hits <- hits + 1)

              try
                  inst.Set("theme", nn "dark")
                  inst.Set("theme", nn "dark")
                  Expect.equal hits 1 "equal write suppressed subscriber notification"
                  Expect.equal writes.Count 2 "declared key was still persisted on the equal write"
              finally
                  u ()
          }

          test "Phase 3041 (clause F9): O(1) selector subscription notifies only old and new row" {
              SelectionStore.reset ()
              let counts = Array.zeroCreate<int> 100

              let unsubs =
                  [| for i = 0 to 99 do
                         SelectionStore.subscribeSelector "grid-1" (sprintf "row-%d" i) (fun () ->
                             counts[i] <- counts[i] + 1) |]

              try
                  SelectionStore.set "grid-1" (nn "row-5")
                  Expect.equal counts[5] 1 "newly selected row-5 notified"
                  Expect.equal (Array.sum counts) 1 "zero other rows notified"

                  // Switch selection from row-5 to row-42 -> only row-5 and row-42 fire.
                  SelectionStore.set "grid-1" (nn "row-42")
                  Expect.equal counts[5] 2 "deselected row-5 notified"
                  Expect.equal counts[42] 1 "newly selected row-42 notified"
                  Expect.equal (Array.sum counts) 3 "total notifications across 100 rows is O(1)"

                  // Equal scalar write to row-42 suppresses all notifications.
                  SelectionStore.set "grid-1" (nn "row-42")
                  Expect.equal (Array.sum counts) 3 "equal selection write notifies nobody"

                  // Clearing selection notifies only row-42.
                  SelectionStore.clear "grid-1"
                  Expect.equal counts[42] 2 "cleared row-42 notified"
                  Expect.equal (Array.sum counts) 4 "only cleared row notified"
              finally
                  for u in unsubs do
                      u ()

                  SelectionStore.reset ()
          } ]
