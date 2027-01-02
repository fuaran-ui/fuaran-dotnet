module Fuaran.UI.ServerDriven.Tests.DriverTests

// Phase 1152 — `Action.Dispatch` carries the IDL's `inProcessOnly` marking, which
// the generator renders as `[<Obsolete(…, false)>]`: FS0044 at every mention, and
// an error under this repo's `TreatWarningsAsErrors`. File-scoped rather than
// per-declaration because the mentions sit INSIDE `testList` expressions, where a
// lexical directive cannot be placed — this is the tightest form the file can
// express. A suite is not an authoring surface: these uses exist to PIN the marked
// case's behaviour, which is the one use the marking is not addressed to.
#nowarn "44"

// ─── Phase 152 Track C: the per-connection driver ──────────────
//
// End-to-end through the server-side Elmish loop: an inbound LiveEvent is
// validated (G1), its action interpreted, update run, the tree re-rendered,
// diffed and lowered to DomPatches. A counter app (model = int) is the
// fixture; a stub renderer stands in for the host's Render.render so the
// tests assert the op→patch mapping without a real HTML renderer.

open Expecto
open Fuaran.ClientEffects
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Ops.Types
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.ServerDriven.Driver

type Model = int

type Msg =
    | Inc
    | Noop

let private update (msg: Msg) (m: Model) : Model =
    match msg with
    | Inc -> m + 1
    | Noop -> m

/// A counter: a button that increments, a markdown showing the count (the node
/// that changes on each step), and a button that navigates (client-only arm).
let private view (m: Model) : Node<Msg> =
    Fuaran.dashboard
        "root"
        { Defaults.dashboard<Msg> with
            Children =
                [ Fuaran.button
                      "inc"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Dispatch Inc) }
                  Fuaran.markdown "count" (string m)
                  Fuaran.button
                      "nav"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Navigate(TextSource.Literal "/next", NavigateTarget.Self)) } ] }

let private stubRender (n: Node<Msg>) : string =
    let s = n.Id
    $"<f id='{s}'/>"

let private ev nodeId event =
    { ConnId = "c1"
      NodeId = nodeId
      Event = event
      Payload = Map.empty
      LastSeq = 0 }

let private session () =
    init (DriverServices.createPermissive stubRender) update view 0

[<Tests>]
let tests =
    testList
        "Driver (per-connection server loop)"
        [ test "a button click runs update and patches the changed node" {
              let s2, out = step (session ()) (ev "inc" "click")

              Expect.equal s2.Model 1 "model incremented"
              Expect.isNone out.Rejected "not rejected"
              // Only the count markdown changed → one targeted ReplaceFragment.
              Expect.equal
                  out.Patches
                  [ DomPatch.ReplaceFragment("count", "<f id='count'/>") ]
                  "one targeted patch for the changed leaf"

              Expect.isEmpty out.Effects "no client effects"
          }

          test "stepping twice accumulates model state across the connection" {
              let s1, _ = step (session ()) (ev "inc" "click")
              let s2, _ = step s1 (ev "inc" "click")
              Expect.equal s2.Model 2 "state persists in the session"
          }

          test "a client-only arm lowers to a ClientEffect with no model change" {
              let s2, out = step (session ()) (ev "nav" "click")

              Expect.equal s2.Model 0 "navigate does not touch the model"

              Expect.equal
                  out.Effects
                  [ ClientEffect.Navigate("/next", Fuaran.ClientEffects.NavigateTarget.Self) ]
                  "navigate lowered to a ClientEffect"

              Expect.isEmpty out.Patches "no tree change → no patches"
          }

          // ─── Phase 782 — the gate default inverted on this path too ────────
          //
          // `DriverServices.create` returned `CanDispatch = fun _ -> true` until
          // Phase 782, so an unconfigured server-driven host validated every
          // inbound LiveEvent against a policy that permitted everything. Every
          // OTHER test in this file now names `createPermissive` deliberately;
          // this one pins what plain `create` does.
          test "DriverServices.create DENIES by default; createPermissive is the named opt-in" {
              let defaultServices: DriverServices<Msg> = DriverServices.create stubRender
              Expect.isFalse (defaultServices.CanDispatch(Action.Dispatch Inc)) "the default gate refuses"

              let permissiveServices: DriverServices<Msg> =
                  DriverServices.createPermissive stubRender

              Expect.isTrue (permissiveServices.CanDispatch(Action.Dispatch Inc)) "the named opt-in allows"

              // …and the refusal is a real refusal end-to-end, not just a flag.
              let s0 = init defaultServices update view 0
              let s2, out = step s0 (ev "inc" "click")
              Expect.equal s2.Model 0 "an unconfigured host mutates nothing"

              match out.Rejected with
              | Some(RejectReason.DispatchDenied("inc", _)) -> ()
              | other -> failtestf "expected DispatchDenied from the default gate, got %A" other
          }

          test "a denied action leaves the session unchanged (default-deny)" {
              let denyServices =
                  { DriverServices.createPermissive stubRender with
                      CanDispatch = fun _ -> false }

              let s0 = init denyServices update view 0
              let s2, out = step s0 (ev "inc" "click")

              Expect.equal s2.Model 0 "no state mutation on reject"
              Expect.isEmpty out.Patches "no patches on reject"

              match out.Rejected with
              | Some(RejectReason.DispatchDenied("inc", _)) -> ()
              | other -> failtestf "expected DispatchDenied, got %A" other
          }

          test "an unknown node is rejected with no state change" {
              let s2, out = step (session ()) (ev "ghost" "click")
              Expect.equal s2.Model 0 "unchanged"

              match out.Rejected with
              | Some(RejectReason.UnknownNode "ghost") -> ()
              | other -> failtestf "expected UnknownNode, got %A" other
          }

          test "OnApply receives the ops applied this step (FGP 5)" {
              let captured = ResizeArray<TreeOp<Msg>>()

              let services =
                  { DriverServices.createPermissive stubRender with
                      OnApply = fun ops -> captured.AddRange ops }

              let s0 = init services update view 0
              let _, _ = step s0 (ev "inc" "click")

              Expect.isNonEmpty (List.ofSeq captured) "ops were emitted to the sink hook"
          } ]

// ─── Phase 2523: query-bound sources re-resolve on a bounded action ─────────
//
// A stored page has no hand-authored `update`: its selectors are `SetState`
// actions and declarative filter chips. Three metrics read three sources; `day`
// feeds two of them (`a`, `b`) and `site` feeds the third (`c`).

let private nn (x: float) : obj = Unchecked.nonNull (box x)

type private PageModel = { Sources: BindingSources }

type private PageMsg =
    | Resolved of SourceOutcome list
    | Idle

let private pageDependents =
    Map.ofList [ "day", Set.ofList [ "a"; "b" ]; "site", Set.ofList [ "c" ] ]

let private pageSources =
    { BindingSources.empty with
        QueryResults = Map.ofList [ "a", nn 1.0; "b", nn 2.0; "c", nn 3.0 ]
        ParameterDependents = pageDependents }

let private metricOf (sources: BindingSources) (name: string) : Node<PageMsg> =
    let binding = Binding.Query(name, (fun (o: obj) -> unbox<float> o), None)

    // The label shows what the source resolves to, so a re-resolution (or a
    // refusal) is a visible, patchable change to exactly this node.
    let label =
        match Fuaran.UI.Renderer.BindingResolver.resolve sources binding with
        | Fuaran.UI.Renderer.BindingResolver.Resolution.Resolved v -> $"{name}={v}"
        | Fuaran.UI.Renderer.BindingResolver.Resolution.Errored m -> $"{name}!{m}"
        | _ -> $"{name}?"

    Fuaran.metric
        name
        { Defaults.metric with
            Label = TextSource.Literal label
            Value = binding }

let private pageView (m: PageModel) : Node<PageMsg> =
    Fuaran.dashboard
        "root"
        { Defaults.dashboard<PageMsg> with
            Children =
                [ Fuaran.button
                      "pick-day"
                      { Defaults.button<PageMsg> with
                          OnClick = Some(Action.SetState("day", Some(Fuaran.Core.JStr "d2"), None)) }
                  Fuaran.button
                      "pick-site"
                      { Defaults.button<PageMsg> with
                          OnClick = Some(Action.SetState("site", Some(Fuaran.Core.JStr "s2"), None)) }
                  Fuaran.button
                      "pick-other"
                      { Defaults.button<PageMsg> with
                          OnClick = Some(Action.SetState("unrelated", Some(Fuaran.Core.JStr "x"), None)) }
                  Fuaran.filters
                      "chips"
                      [ { Defaults.filter with
                            Name = "day"
                            Label = TextSource.Literal "Day"
                            Kind = FormFieldKind.Text(Some(FieldValue.ofText (Binding.Static(Some ""))), None) } ]
                  metricOf m.Sources "a"
                  metricOf m.Sources "b"
                  metricOf m.Sources "c" ] }

let private pageUpdate (msg: PageMsg) (m: PageModel) : PageModel =
    match msg with
    | Resolved outcomes ->
        { m with
            Sources = BindingSources.applyOutcomes m.Sources outcomes }
    | Idle -> m

let private pageRender (n: Node<PageMsg>) : string =
    match n.Kind with
    | NodeKind.Metric spec ->
        match spec.Label with
        | TextSource.Literal t -> $"<m id=\"{n.Id}\">{t}</m>"
        | _ -> $"<m id=\"{n.Id}\"/>"
    | _ -> $"<f id=\"{n.Id}\"/>"

/// A page session whose resolver logs every source it is asked for and answers
/// per `answer`, and whose gate logs every action put to it.
let private pageSession
    (answer: string -> Result<ResolvedSource, string>)
    (asked: ResizeArray<string>)
    (gate: ResizeArray<string>)
    =
    let model = { Sources = pageSources }

    let reResolution: SourceReResolution<PageMsg> =
        { Sources = fun () -> model.Sources
          Resolve =
            fun _ name ->
                asked.Add name
                answer name
          Accept = fun outcomes -> Some(Resolved outcomes) }

    let services =
        { DriverServices.createPermissive pageRender with
            CanDispatch =
                fun a ->
                    gate.Add(Validation.describeAction a)
                    true
            ReResolution = Some reResolution }

    init services pageUpdate pageView model

let private fresh (v: float) name : Result<ResolvedSource, string> =
    Ok(ResolvedSource.ofTypedValue (Some [ Fuaran.Core.Field.create name Fuaran.Core.FloatType ]) (nn v))

[<Tests>]
let reResolutionTests =
    testList
        "Driver (query-bound sources re-resolve, Phase 2523)"
        [ test "changing the day re-resolves exactly its two sources and patches only them" {
              let asked = ResizeArray()
              let s0 = pageSession (fun n -> fresh 10.0 n) asked (ResizeArray())
              let s1, out = step s0 (ev "pick-day" "click")

              Expect.equal (List.ofSeq asked) [ "a"; "b" ] "exactly the sources that depend on day"
              Expect.equal s1.Model.Sources.QueryResults["a"] (nn 10.0) "a is fresh"
              Expect.equal s1.Model.Sources.QueryResults["b"] (nn 10.0) "b is fresh"
              Expect.equal s1.Model.Sources.QueryResults["c"] (nn 3.0) "c is untouched"

              Expect.equal
                  out.Patches
                  [ DomPatch.ReplaceFragment("a", "<m id=\"a\">a=10</m>")
                    DomPatch.ReplaceFragment("b", "<m id=\"b\">b=10</m>") ]
                  "only the affected subtrees are re-lowered"
          }

          test "changing the site re-resolves only the one source that depends on it" {
              let asked = ResizeArray()
              let s0 = pageSession (fun n -> fresh 7.0 n) asked (ResizeArray())
              let _, out = step s0 (ev "pick-site" "click")

              Expect.equal (List.ofSeq asked) [ "c" ] "only c"
              Expect.equal (List.length out.Patches) 1 "one patch"
          }

          test "a parameter no source depends on re-resolves nothing" {
              let asked = ResizeArray()
              let s0 = pageSession (fun n -> fresh 7.0 n) asked (ResizeArray())
              let _, out = step s0 (ev "pick-other" "click")

              Expect.isEmpty asked "nothing was asked"
              Expect.isEmpty out.Patches "nothing changed"
          }

          test "a refusing resolver renders the source's named refusal, never the stale value" {
              let answer name =
                  if name = "a" then
                      Error "upstream said no"
                  else
                      fresh 10.0 name

              let s1, out =
                  step (pageSession answer (ResizeArray()) (ResizeArray())) (ev "pick-day" "click")

              match s1.Model.Sources.QueryResults["a"] with
              | :? SourceRefusal as r ->
                  Expect.equal
                      r
                      { Source = "a"
                        Reason = "upstream said no" }
                      "the refusal is stored in place of the value"
              | other -> failtestf "expected a SourceRefusal, got %A" other

              let patchA =
                  out.Patches
                  |> List.pick (function
                      | DomPatch.ReplaceFragment("a", html) -> Some html
                      | _ -> None)

              Expect.stringContains patchA "refused: upstream said no" "the block names the source's refusal"
              Expect.isFalse (patchA.Contains "a=1") "the stale value is not shown"
              Expect.equal s1.Model.Sources.QueryResults["b"] (nn 10.0) "the other dependent still refreshed"
          }

          test "a result that fails the typed check is refused, not rendered" {
              // A string column bound into a numeric Metric: FUARAN066.
              let wrong name : Result<ResolvedSource, string> =
                  Ok(
                      ResolvedSource.ofTypedValue
                          (Some [ Fuaran.Core.Field.create name Fuaran.Core.StringType ])
                          (nn 9.0)
                  )

              let s1, _ =
                  step (pageSession wrong (ResizeArray()) (ResizeArray())) (ev "pick-day" "click")

              match s1.Model.Sources.QueryResults["a"] with
              | :? SourceRefusal -> ()
              | other -> failtestf "expected the typed check to refuse, got %A" other
          }

          test "CanDispatch is consulted exactly as before: once, for the action itself" {
              let gateWith = ResizeArray()
              let gateWithout = ResizeArray()
              let withRr = pageSession (fun n -> fresh 1.0 n) (ResizeArray()) gateWith

              let withoutRr =
                  let s = pageSession (fun n -> fresh 1.0 n) (ResizeArray()) gateWithout

                  { s with
                      Services = { s.Services with ReResolution = None } }

              step withRr (ev "pick-day" "click") |> ignore
              step withoutRr (ev "pick-day" "click") |> ignore

              Expect.equal (List.ofSeq gateWith) (List.ofSeq gateWithout) "the gate sees the same questions"
              Expect.equal gateWith.Count 1 "one question"
          }

          test "a declarative filter chip write re-resolves its dependents with no action dispatched" {
              let asked = ResizeArray()
              let gate = ResizeArray()
              let s0 = pageSession (fun n -> fresh 5.0 n) asked gate

              let chip =
                  { ev "chips" "change" with
                      Payload = Map.ofList [ "name", LiveValue.Str "day"; "value", LiveValue.Str "d9" ] }

              let _, out = step s0 chip

              Expect.equal (List.ofSeq asked) [ "a"; "b" ] "the chip names the day parameter"
              Expect.isNone out.Rejected "admitted"
              Expect.isEmpty gate "a chip has no action, so the gate is not asked"
          }

          test "a denied SetState re-resolves nothing" {
              let asked = ResizeArray()
              let s0 = pageSession (fun n -> fresh 1.0 n) asked (ResizeArray())

              let denied =
                  { s0 with
                      Services =
                          { s0.Services with
                              CanDispatch = fun _ -> false } }

              step denied (ev "pick-day" "click") |> ignore
              Expect.isEmpty asked "a refused action is never a re-resolution"
          } ]

// ─── Phase 2558: async re-resolution seam and newest-wins rule ──────────────

let private pageSessionAsync
    (resolve: SourceResolverAsync)
    (gate: ResizeArray<string>)
    (accepted: ResizeArray<SourceOutcome list>)
    =
    let model = { Sources = pageSources }

    let reResolutionAsync: SourceReResolutionAsync<PageMsg> =
        { Sources = fun () -> model.Sources
          Resolve = resolve
          Accept =
            fun outcomes ->
                accepted.Add outcomes
                Some(Resolved outcomes) }

    let services =
        { DriverServices.createPermissive pageRender with
            CanDispatch =
                fun a ->
                    gate.Add(Validation.describeAction a)
                    true
            ReResolutionAsync = Some reResolutionAsync }

    init services pageUpdate pageView model

[<Tests>]
let reResolutionAsyncTests =
    testList
        "BindingSources + Driver (async re-resolution and newest-wins, Phase 2558)"
        [ test "BindingSources.reResolveAsync resolves dependents, refuses errors/throws/schema defects" {
              let asked = ResizeArray()
              let lockObj = obj ()

              let resolve: SourceResolverAsync =
                  fun _ name ->
                      async {
                          lock lockObj (fun () -> asked.Add name)

                          match name with
                          | "a" -> return fresh 42.0 "a"
                          | "b" -> return failwith "boom"
                          | other -> return Error $"unexpected {other}"
                      }

              let check name (schema: Fuaran.Core.Schema) =
                  if name = "a" && schema.IsEmpty then [ "empty" ] else []

              let outcomes =
                  BindingSources.reResolveAsync
                      resolve
                      check
                      pageSources
                      [ { Name = "day"
                          Value = Some(Fuaran.Core.JStr "d2") } ]
                  |> Async.RunSynchronously

              Expect.equal (List.sort (List.ofSeq asked)) [ "a"; "b" ] "only day dependents asked"

              match outcomes with
              | [ Ok("a", v, _); Error r ] ->
                  Expect.equal v (nn 42.0) "a resolved"
                  Expect.equal r { Source = "b"; Reason = "boom" } "throwing resolver becomes named refusal"
              | other -> failtestf "unexpected outcomes %A" other
          }

          test "BindingSources newest-wins rule discards stale answers and keeps disjoint/non-superseded ones" {
              let s0 = BindingSources.emptyReResolutionState

              // Asking 1 targets a and b; asking 2 targets b and c.
              let seq1, s1 =
                  BindingSources.beginAsking
                      [ "a"; "b" ]
                      [ { Name = "day"
                          Value = Some(Fuaran.Core.JStr "d1") } ]
                      s0

              let seq2, s2 =
                  BindingSources.beginAsking
                      [ "b"; "c" ]
                      [ { Name = "region"
                          Value = Some(Fuaran.Core.JStr "eu") } ]
                      s1

              Expect.equal seq1.Sequence 1 "first asking gets sequence 1"
              Expect.equal seq2.Sequence 2 "second asking gets sequence 2"

              // Newer asking (seq 2) arrives first.
              let afterNewer =
                  BindingSources.applySequencedOutcomes
                      s2
                      seq2.Sequence
                      pageSources
                      [ Ok("b", nn 20.0, SourceAccount.complete)
                        Ok("c", nn 30.0, SourceAccount.complete) ]

              Expect.equal afterNewer.QueryResults["b"] (nn 20.0) "b updated by seq 2"
              Expect.equal afterNewer.QueryResults["c"] (nn 30.0) "c updated by seq 2"

              // Earlier asking (seq 1) arrives late: a is still newest (seq 1), b is stale (seq 1 < 2).
              let afterStale =
                  BindingSources.applySequencedOutcomes
                      s2
                      seq1.Sequence
                      afterNewer
                      [ Ok("a", nn 10.0, SourceAccount.complete)
                        Error
                            { Source = "b"
                              Reason = "stale failure" } ]

              Expect.equal afterStale.QueryResults["a"] (nn 10.0) "non-superseded source a is admitted"
              Expect.equal afterStale.QueryResults["b"] (nn 20.0) "superseded source b discards stale refusal"
              Expect.equal afterStale.QueryResults["c"] (nn 30.0) "c remains from seq 2"
          }

          test "Driver.stepAsync: two out-of-order answers leave the newer drawn and discard the stale one" {
              let firstA =
                  System.Threading.Tasks.TaskCompletionSource<Result<ResolvedSource, string>>(
                      System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously
                  )

              let firstB =
                  System.Threading.Tasks.TaskCompletionSource<Result<ResolvedSource, string>>(
                      System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously
                  )

              let secondA =
                  System.Threading.Tasks.TaskCompletionSource<Result<ResolvedSource, string>>(
                      System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously
                  )

              let secondB =
                  System.Threading.Tasks.TaskCompletionSource<Result<ResolvedSource, string>>(
                      System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously
                  )

              use firstStarted = new System.Threading.CountdownEvent(2)
              let mutable callCountA = 0
              let mutable callCountB = 0
              let gateObj = obj ()

              let resolve: SourceResolverAsync =
                  fun _ name ->
                      let idx =
                          lock gateObj (fun () ->
                              if name = "a" then
                                  callCountA <- callCountA + 1
                                  callCountA
                              else
                                  callCountB <- callCountB + 1
                                  callCountB)

                      match name, idx with
                      | "a", 1 ->
                          firstStarted.Signal() |> ignore
                          Async.AwaitTask firstA.Task
                      | "b", 1 ->
                          firstStarted.Signal() |> ignore
                          Async.AwaitTask firstB.Task
                      | "a", 2 -> Async.AwaitTask secondA.Task
                      | "b", 2 -> Async.AwaitTask secondB.Task
                      | _ -> async { return Error "unexpected call" }

              let accepted = ResizeArray()
              let tracker = ReResolutionTracker()
              let s0 = pageSessionAsync resolve (ResizeArray()) accepted

              // Start asking 1 and wait until its resolvers are in flight, then start asking 2.
              let t1 = stepAsync tracker s0 (ev "pick-day" "click") |> Async.StartAsTask
              Expect.isTrue (firstStarted.Wait 2000) "asking 1 resolvers entered"
              let t2 = stepAsync tracker s0 (ev "pick-day" "click") |> Async.StartAsTask

              // Newer asking (2) answers FIRST.
              secondA.SetResult(fresh 20.0 "a")
              secondB.SetResult(fresh 21.0 "b")
              let sNewer, outNewer = t2.GetAwaiter().GetResult()

              Expect.equal sNewer.Model.Sources.QueryResults["a"] (nn 20.0) "newer a drawn"
              Expect.equal sNewer.Model.Sources.QueryResults["b"] (nn 21.0) "newer b drawn"

              Expect.equal
                  outNewer.Patches
                  [ DomPatch.ReplaceFragment("a", "<m id=\"a\">a=20</m>")
                    DomPatch.ReplaceFragment("b", "<m id=\"b\">b=21</m>") ]
                  "newer patches emitted"

              // Stale asking (1) answers SECOND — discarded, never drawn.
              firstA.SetResult(fresh 10.0 "a")
              firstB.SetResult(fresh 11.0 "b")
              let sStale, outStale = t1.GetAwaiter().GetResult()

              Expect.isEmpty outStale.Patches "stale answer emits no patches"
              Expect.equal sStale.Model.Sources.QueryResults["a"] (nn 1.0) "stale step did not fold stale a"
              Expect.equal accepted.Count 1 "Accept was called only for the newer asking"
          }

          test "Driver.stepAsync: CanDispatch census is byte-identical to sync step" {
              let gateSync = ResizeArray()
              let gateAsync = ResizeArray()
              let gateNone = ResizeArray()

              let sSync = pageSession (fun n -> fresh 10.0 n) (ResizeArray()) gateSync

              let sAsync =
                  pageSessionAsync (fun _ n -> async { return fresh 10.0 n }) gateAsync (ResizeArray())

              let sNone =
                  { sAsync with
                      Services =
                          { sAsync.Services with
                              CanDispatch =
                                  fun a ->
                                      gateNone.Add(Validation.describeAction a)
                                      true
                              ReResolutionAsync = None } }

              step sSync (ev "pick-day" "click") |> ignore

              stepAsync (ReResolutionTracker()) sAsync (ev "pick-day" "click")
              |> Async.RunSynchronously
              |> ignore

              stepAsync (ReResolutionTracker()) sNone (ev "pick-day" "click")
              |> Async.RunSynchronously
              |> ignore

              Expect.equal (List.ofSeq gateAsync) (List.ofSeq gateSync) "async gate census matches sync"
              Expect.equal (List.ofSeq gateAsync) (List.ofSeq gateNone) "async gate census matches no-reresolution"
              Expect.equal gateAsync.Count 1 "one gate question"
          }

          test
              "Driver.stepAsync: filter chip re-resolves asynchronously with zero gate questions and denied SetState asks nothing" {
              let asked = ResizeArray()
              let gate = ResizeArray()
              let lockObj = obj ()

              let resolve: SourceResolverAsync =
                  fun _ name ->
                      async {
                          lock lockObj (fun () -> asked.Add name)
                          return fresh 5.0 name
                      }

              let s0 = pageSessionAsync resolve gate (ResizeArray())

              let chip =
                  { ev "chips" "change" with
                      Payload = Map.ofList [ "name", LiveValue.Str "day"; "value", LiveValue.Str "d9" ] }

              let _, out = stepAsync (ReResolutionTracker()) s0 chip |> Async.RunSynchronously
              Expect.equal (List.sort (List.ofSeq asked)) [ "a"; "b" ] "chip re-resolved day dependents"
              Expect.isNone out.Rejected "chip admitted"
              Expect.isEmpty gate "chip asks CanDispatch nothing"

              asked.Clear()

              let denied =
                  { s0 with
                      Services =
                          { s0.Services with
                              CanDispatch = fun _ -> false } }

              let _, deniedOut =
                  stepAsync (ReResolutionTracker()) denied (ev "pick-day" "click")
                  |> Async.RunSynchronously

              Expect.isSome deniedOut.Rejected "denied SetState rejected"
              Expect.isEmpty asked "denied SetState asks resolver nothing"
          }

          test "Phase 3354: Driver.step refuses disabled and hidden controls and admits them once enabled/shown" {
              let viewGated (isAvailable: bool) : Node<Msg> =
                  Fuaran.dashboard
                      "root"
                      { Defaults.dashboard<Msg> with
                          Children =
                              [ Fuaran.button
                                    "gated-btn"
                                    { Defaults.button<Msg> with
                                        OnClick = Some(Action.Dispatch Inc)
                                        Disabled = Some(Binding.Static(Some(not isAvailable))) }
                                Fuaran.disclosure
                                    "gated-disc"
                                    { Defaults.disclosure<Msg> with
                                        Open = Binding.Static(Some isAvailable)
                                        DefaultOpen = false
                                        Children =
                                            [ Fuaran.button
                                                  "disc-btn"
                                                  { Defaults.button<Msg> with
                                                      OnClick = Some(Action.Dispatch Inc) } ] } ] }

              let updateGated (msg: Msg) (avail: bool) =
                  match msg with
                  | Inc -> not avail
                  | Noop -> avail

              let sBlocked =
                  init (DriverServices.createPermissive stubRender) updateGated viewGated false

              let sAfterDisabled, outDisabled = step sBlocked (ev "gated-btn" "click")
              Expect.equal sAfterDisabled.Model false "disabled click does not mutate model"

              match outDisabled.Rejected with
              | Some(RejectReason.NodeUnavailable("gated-btn", _)) -> ()
              | other -> failtestf "expected NodeUnavailable for disabled button in Driver.step, got %A" other

              let sAfterHidden, outHidden = step sBlocked (ev "disc-btn" "click")
              Expect.equal sAfterHidden.Model false "hidden click does not mutate model"

              match outHidden.Rejected with
              | Some(RejectReason.NodeUnavailable("disc-btn", _)) -> ()
              | other -> failtestf "expected NodeUnavailable for closed-disclosure button in Driver.step, got %A" other

              let sAvailable =
                  init (DriverServices.createPermissive stubRender) updateGated viewGated true

              let sAfterEnabled, outEnabled = step sAvailable (ev "gated-btn" "click")
              Expect.isNone outEnabled.Rejected "enabled button accepted"
              Expect.equal sAfterEnabled.Model false "enabled button ran update"

              let sAfterShown, outShown = step sAvailable (ev "disc-btn" "click")
              Expect.isNone outShown.Rejected "shown button inside open disclosure accepted"
              Expect.equal sAfterShown.Model false "shown button ran update"
          }

          test
              "reResolve, reResolveAsync, applyOutcomes and applySequencedOutcomes replace and clear (Complete, Marks, Notes) atomically" {
              let mark1 =
                  ChartAnnotation.EventMarker(
                      ChartAnnotationX.Date "2024-09-06",
                      Some(TextSource.Literal "Day not drawn")
                  )

              let mark2 =
                  ChartAnnotation.EventMarker(
                      ChartAnnotationX.Date "2024-09-07",
                      Some(TextSource.Literal "Second day not drawn")
                  )

              let answer1 name : Result<ResolvedSource, string> =
                  if name = "a" then
                      Ok
                          { Value = nn 15.0
                            Schema = None
                            Complete = false
                            Marks = [ mark1 ]
                            Notes = [ "South store withheld" ] }
                  else
                      Ok(ResolvedSource.ofValue (nn 25.0))

              // 1. Sync re-resolution attaches disclosure account to 'a' and leaves 'b' default.
              let s1, _ =
                  step (pageSession answer1 (ResizeArray()) (ResizeArray())) (ev "pick-day" "click")

              let accA1 = BindingSources.accountOf "a" s1.Model.Sources
              Expect.isFalse accA1.Complete "sync reResolve stores Complete = false for 'a'"
              Expect.equal accA1.Notes [ "South store withheld" ] "sync reResolve stores Notes for 'a'"
              Expect.hasLength accA1.Marks 1 "sync reResolve stores Marks for 'a'"

              Expect.isTrue
                  (SourceAccount.isDefault (BindingSources.accountOf "b" s1.Model.Sources))
                  "default complete source pays zero SourceAccounts entry"

              Expect.isFalse
                  (Map.containsKey "b" s1.Model.Sources.SourceAccounts)
                  "'b' omitted from SourceAccounts when complete with no marks/notes"

              // 2. Async re-resolution to a fresh complete answer clears 'a''s stale marks/notes/incomplete flag,
              //    and a refusal on 'b' clears any prior account on 'b'.
              let seeded =
                  s1.Model.Sources
                  |> BindingSources.withAccount
                      "b"
                      { Complete = false
                        Marks = [ mark2 ]
                        Notes = [ "Prior note on b" ] }

              let outcomes2 =
                  BindingSources.reResolveAsync
                      (fun _ name ->
                          async {
                              if name = "a" then
                                  return Ok(ResolvedSource.ofValue (nn 30.0))
                              else
                                  return Error "backend timeout"
                          })
                      (fun _ _ -> [])
                      seeded
                      [ { Name = "day"
                          Value = Some(Fuaran.Core.JStr "d3") } ]
                  |> Async.RunSynchronously

              let after2 = BindingSources.applyOutcomes seeded outcomes2
              Expect.equal after2.QueryResults["a"] (nn 30.0) "fresh value for 'a'"

              Expect.isTrue
                  (SourceAccount.isDefault (BindingSources.accountOf "a" after2))
                  "fresh complete answer clears prior marks, notes and incomplete flag on 'a'"

              Expect.isEmpty
                  after2.SourceAccounts
                  "both fresh complete answer ('a') and SourceRefusal ('b') clear SourceAccounts entries"

              // 3. Out-of-order sequenced outcomes: stale incomplete/marked answer cannot overwrite newer complete answer.
              let seqOld, st1 =
                  BindingSources.beginAsking
                      [ "a" ]
                      [ { Name = "day"
                          Value = Some(Fuaran.Core.JStr "old") } ]
                      BindingSources.emptyReResolutionState

              let seqNew, st2 =
                  BindingSources.beginAsking
                      [ "a" ]
                      [ { Name = "day"
                          Value = Some(Fuaran.Core.JStr "new") } ]
                      st1

              let afterSeqNew =
                  BindingSources.applySequencedOutcomes
                      st2
                      seqNew.Sequence
                      seeded
                      [ Ok("a", nn 99.0, SourceAccount.complete) ]

              let afterSeqStale =
                  BindingSources.applySequencedOutcomes
                      st2
                      seqOld.Sequence
                      afterSeqNew
                      [ Ok(
                            "a",
                            nn 11.0,
                            { Complete = false
                              Marks = [ mark1 ]
                              Notes = [ "Stale note" ] }
                        ) ]

              Expect.equal afterSeqStale.QueryResults["a"] (nn 99.0) "newer value stands"

              Expect.isTrue
                  (SourceAccount.isDefault (BindingSources.accountOf "a" afterSeqStale))
                  "stale account discarded under newest-wins rule"
          } ]
