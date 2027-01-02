module Fuaran.UI.ServerDriven.Tests.RemoteSessionTests

#nowarn "44" // `Action.Dispatch` is in-process-only (Phase 1152); this suite pins its behaviour in-process.

open System
open Expecto
open Fuaran.ClientEffects
open Fuaran.MVU
open Fuaran.MVU.Remote
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.OpStream.Abstractions
open Fuaran.UI.OpStream.Replay
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.ServerDriven.Driver

type private ExchangeModel =
    { Count: int
      Name: string
      Saved: bool }

type private ExchangeMsg =
    | Increment
    | SetName of string
    | Save

let private initialExchangeModel = { Count = 0; Name = ""; Saved = false }

let private exchangeUpdate (msg: ExchangeMsg) (model: ExchangeModel) : ExchangeModel =
    match msg with
    | Increment -> { model with Count = model.Count + 1 }
    | SetName name -> { model with Name = name }
    | Save -> { model with Saved = true }

let private exchangeView (model: ExchangeModel) : Node<ExchangeMsg> =
    let nameField: FormField<ExchangeMsg> =
        { Defaults.formField<ExchangeMsg> with
            Id = "name"
            Label = TextSource.Literal "Name"
            Required = true
            Kind =
                FormFieldKind.Text(
                    Some(
                        FieldValue.ofText (
                            binding.local
                                (Binding.Static(Some model.Name))
                                LocalFlushTrigger.OnSubmit
                                (fun v -> Action.Dispatch(SetName v))
                                (Some id)
                                Ok
                        )
                    ),
                    Some(FieldChange.ofText (fun _ -> Action.Chain []))
                ) }

    Fuaran.dashboard
        "root"
        { Defaults.dashboard<ExchangeMsg> with
            Children =
                [ Fuaran.button
                      "inc"
                      { Defaults.button<ExchangeMsg> with
                          OnClick = Some(Action.Dispatch Increment) }
                  Fuaran.button
                      "copy"
                      { Defaults.button<ExchangeMsg> with
                          OnClick = Some(Action.WriteToClipboard(TextSource.Literal "hello")) }
                  Fuaran.button
                      "inc-and-copy"
                      { Defaults.button<ExchangeMsg> with
                          OnClick =
                              Some(
                                  Action.Chain
                                      [ Action.Dispatch Increment
                                        Action.WriteToClipboard(TextSource.Literal $"copied:{model.Count + 1}") ]
                              ) }
                  Fuaran.button
                      "save-and-focus"
                      { Defaults.button<ExchangeMsg> with
                          OnClick = Some(Action.Chain [ Action.Dispatch Save; Action.Focus "inc" ]) }
                  Fuaran.form
                      "profile-form"
                      { Defaults.form<ExchangeMsg> with
                          Fields = [ nameField ]
                          OnSubmit = Action.Dispatch Save
                          SubmitLabel = TextSource.Literal "Save" }
                  Fuaran.markdown "count" $"count={model.Count};name={model.Name};saved={model.Saved}" ] }

let private stubRender (n: Node<ExchangeMsg>) : string =
    $"<div id='{n.Id}'>{CanonicalJson.encodeNode n}</div>"

let private clickEvent connId nodeId : LiveEvent =
    { ConnId = connId
      NodeId = nodeId
      Event = "click"
      Payload = Map.empty
      LastSeq = 0 }

let private submitEvent connId (fields: (string * LiveValue) list) : LiveEvent =
    { ConnId = connId
      NodeId = "profile-form"
      Event = "submit"
      Payload = Map.ofList fields
      LastSeq = 0 }

let private fixedClock () =
    DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero)

[<Tests>]
let tests =
    testList
        "Phase 3271 — RemoteSession over Fuaran.MVU.Remote"
        [ test "1. out-of-sequence calls (repeat and earlier sequence) are refused without mutating state" {
              let channel = InMemoryChannel()
              let services = DriverServices.createPermissive stubRender
              let initial = Driver.init services exchangeUpdate exchangeView initialExchangeModel
              let rs = RemoteSession("c1", initial, channel)

              let accepted1 =
                  rs.Receive
                      { Sequence = 1L
                        Applied = 1L
                        Request = Request.Event(clickEvent "c1" "inc") }

              Expect.equal accepted1 (Ok()) "sequence 1 accepted"
              Expect.equal rs.Model.Count 1 "first event applied"
              Expect.equal channel.Pushed.Length 1 "one patch frame pushed"

              // Repeat sequence 1 -> refused as OutOfSequence 1L.
              let repeated =
                  rs.Receive
                      { Sequence = 1L
                        Applied = 2L
                        Request = Request.Event(clickEvent "c1" "inc") }

              Expect.equal
                  repeated
                  (Error(Fuaran.MVU.Remote.Refusal.OutOfSequence 1L))
                  "repeated call sequence 1 is refused"

              // Earlier sequence 0 -> refused as OutOfSequence 1L.
              let earlier =
                  rs.Receive
                      { Sequence = 0L
                        Applied = 2L
                        Request = Request.Event(clickEvent "c1" "inc") }

              Expect.equal
                  earlier
                  (Error(Fuaran.MVU.Remote.Refusal.OutOfSequence 1L))
                  "earlier call sequence 0 is refused"

              Expect.equal rs.Model.Count 1 "refused out-of-sequence calls do not mutate the model"
              Expect.equal channel.Pushed.Length 1 "refused out-of-sequence calls push no wire frame"

              // Strictly higher sequence 2 succeeds.
              let accepted2 =
                  rs.Receive
                      { Sequence = 2L
                        Applied = 2L
                        Request = Request.Event(clickEvent "c1" "inc") }

              Expect.equal accepted2 (Ok()) "sequence 2 accepted after refusal"
              Expect.equal rs.Model.Count 2 "second valid call applied"
          }

          test "2. resync resends missed view patches (or baseline) and never resends a client effect" {
              let channel = InMemoryChannel()
              let services = DriverServices.createPermissive stubRender
              let initial = Driver.init services exchangeUpdate exchangeView initialExchangeModel
              let notices = ResizeArray<Notice<RemoteFrameBody>>()

              let rs =
                  match RemoteSession.Open("c1", initial, channel, historyCapacity = 8, onNotice = notices.Add) with
                  | Ok s -> s
                  | Error r -> failtestf "unexpected open refusal: %A" r

              // Two steps that each emit BOTH a view patch and a WriteToClipboard client effect.
              Expect.equal (rs.Handle(clickEvent "c1" "inc-and-copy")) LiveAdmission.Accepted "step 1 accepted"
              Expect.equal (rs.Handle(clickEvent "c1" "inc-and-copy")) LiveAdmission.Accepted "step 2 accepted"

              // Live stream received: Patch(2), Effect(2), Patch(3), Effect(3).
              Expect.equal channel.Pushed.Length 4 "two patch frames and two separate client-effect frames sent live"
              Expect.equal (channel.Pushed |> List.collect _.Effects |> List.length) 2 "two live client effects sent"
              Expect.equal rs.PendingEffects.Length 2 "two client effects await acknowledgement"

              // Acknowledge the first client effect -> retired with Notice.Acknowledged.
              let firstEffectId = fst rs.PendingEffects.Head

              Expect.equal
                  (rs.Receive
                      { Sequence = rs.CallSequence + 1L
                        Applied = 3L
                        Request = Request.Acknowledge [ firstEffectId ] })
                  (Ok())
                  "effect acknowledgement accepted"

              Expect.equal rs.PendingEffects.Length 1 "acknowledged effect retired from PendingEffects"

              // Client reconnects from Applied = 1 (missed view frames 2 and 3).
              let beforeResyncCount = channel.Pushed.Length
              rs.Reattach(1, ignore)
              let replayed = channel.Pushed |> List.skip beforeResyncCount

              Expect.equal (replayed |> List.map _.Seq) [ 2; 3 ] "missed view frames 2 and 3 replayed in order"
              Expect.isNonEmpty (replayed |> List.collect _.Patches) "replayed frames carry the missed DOM patches"
              Expect.isEmpty (replayed |> List.collect _.Effects) "resync NEVER replays any client effect (P16)"

              // Behind-window resync (`historyCapacity = 1`) sends a full baseline and zero client effects.
              let smallCh = InMemoryChannel()

              let smallRs =
                  RemoteSession(
                      "c2",
                      Driver.init services exchangeUpdate exchangeView initialExchangeModel,
                      smallCh,
                      historyCapacity = 1
                  )

              smallRs.Handle(clickEvent "c2" "inc-and-copy") |> ignore
              smallRs.Handle(clickEvent "c2" "inc-and-copy") |> ignore
              let beforeBaseline = smallCh.Pushed.Length
              smallRs.Reattach(1, ignore)
              let baselineReplay = smallCh.Pushed |> List.skip beforeBaseline

              match baselineReplay with
              | [ baselineFrame ] ->
                  Expect.isEmpty baselineFrame.Effects "baseline resync carries no client effect"

                  match baselineFrame.Patches with
                  | [ DomPatch.ReplaceFragment("root", _) ] -> ()
                  | other -> failtestf "expected root ReplaceFragment on behind-window resync, got %A" other
              | other -> failtestf "expected single baseline resync frame, got %A" other
          }

          test "3. a session opened with None principal is refused when the host channel requires authentication" {
              let channel = InMemoryChannel()
              let services = DriverServices.createPermissive stubRender
              let initial = Driver.init services exchangeUpdate exchangeView initialExchangeModel
              let authRequired = Channel.named "fuaran.authenticated"

              match RemoteSession.Open("c-anon", initial, channel, remoteChannel = authRequired, principal = None) with
              | Error Fuaran.MVU.Remote.Refusal.Anonymous ->
                  let openRefusal = RemoteSession.toOpenRefusal Fuaran.MVU.Remote.Refusal.Anonymous
                  Expect.equal openRefusal LiveOpenRefusal.Unauthenticated "maps to Unauthenticated"
                  Expect.equal (LiveOpenRefusal.statusCode openRefusal) 401 "maps to HTTP 401"
              | Ok _ -> failtest "expected Error Refusal.Anonymous when opening without principal on auth-only channel"
              | Error other -> failtestf "expected Refusal.Anonymous, got %A" other

              match
                  RemoteSession.Open(
                      "c-alice",
                      initial,
                      channel,
                      remoteChannel = authRequired,
                      principal = Some(Principal.User "alice")
                  )
              with
              | Ok rs -> Expect.equal rs.Principal (Principal.User "alice") "authenticated principal stamped on session"
              | Error err -> failtestf "expected authenticated open to succeed, got %A" err
          }

          test "4. a full kernel FixedRing refuses with QueueFull and Handle answers LiveAdmission.Refused" {
              let notices = ResizeArray<Notice<RemoteFrameBody>>()
              let services = DriverServices.createPermissive stubRender
              let initial = Driver.init services exchangeUpdate exchangeView initialExchangeModel
              let mutable sessionRef: RemoteSession<ExchangeModel, ExchangeMsg> option = None
              let mutable reentered = false
              let mutable firstNestedAdmission = LiveAdmission.Refused
              let mutable secondNestedAdmission = LiveAdmission.Accepted
              let mutable queuedAfterFirstNested = -1

              let reentrantChannel =
                  let pushed = ResizeArray<Frame>()

                  { new IFuaranLiveChannel with
                      member _.Push frame =
                          pushed.Add frame

                          if not reentered then
                              reentered <- true
                              let rs = sessionRef.Value
                              // Ring capacity is 1 and runtime is currently draining frame 2:
                              // first nested event fills the 1-slot FixedRing; second hits QueueFull.
                              firstNestedAdmission <- rs.Handle(clickEvent "c-ring" "inc")
                              queuedAfterFirstNested <- rs.Queued
                              secondNestedAdmission <- rs.Handle(clickEvent "c-ring" "inc")

                      member _.Receive _ = ()
                      member _.Close() = () }

              let rs =
                  match
                      RemoteSession.Open("c-ring", initial, reentrantChannel, queueCapacity = 1, onNotice = notices.Add)
                  with
                  | Ok s -> s
                  | Error err -> failtestf "unexpected open refusal: %A" err

              sessionRef <- Some rs
              Expect.equal rs.Capacity 1 "FixedRing capacity is 1"

              let outerAdmission = rs.Handle(clickEvent "c-ring" "inc")
              Expect.isTrue reentered "channel push re-entered while runtime was draining"
              Expect.equal outerAdmission LiveAdmission.Accepted "outer event accepted"
              Expect.equal firstNestedAdmission LiveAdmission.Accepted "first nested event filled the 1-slot ring"
              Expect.equal queuedAfterFirstNested 1 "one envelope sat in the kernel FixedRing"
              Expect.equal secondNestedAdmission LiveAdmission.Refused "second nested event refused by full FixedRing"

              Expect.isTrue
                  (notices
                   |> Seq.exists (function
                       | Notice.Refused(_, Fuaran.MVU.Remote.Refusal.QueueFull 0) -> true
                       | _ -> false))
                  "Notice.Refused(_, QueueFull 0) recorded by Fuaran.MVU.Remote.Session"

              Expect.equal rs.Model.Count 2 "the two accepted events drained and the refused one did not"
          }

          test
              "5. after restart + SessionStore tree-only restore, an inbound event is refused so fresh model never folds" {
              let store = SessionStore.inMemory<ExchangeMsg> ()
              let services = DriverServices.createPermissive stubRender

              // Node before restart: step twice and persist to SessionStore.
              let chBefore = InMemoryChannel()

              let beforeRestart =
                  RemoteSession(
                      "s-dur",
                      Driver.init services exchangeUpdate exchangeView initialExchangeModel,
                      chBefore
                  )

              beforeRestart.EnableDurability(store, checkpointEvery = 1, clock = fixedClock)
              beforeRestart.Handle(clickEvent "s-dur" "inc") |> ignore
              beforeRestart.Handle(clickEvent "s-dur" "inc") |> ignore
              Expect.equal beforeRestart.Model.Count 2 "pre-restart count reached 2"

              // Simulate restart: reconstruct tree from store onto a brand-new RemoteSession
              // whose in-memory model starts at Count = 0 (unrestored).
              let chAfter = InMemoryChannel()

              let afterRestart =
                  RemoteSession("s-dur", Driver.init services exchangeUpdate exchangeView initialExchangeModel, chAfter)

              afterRestart.EnableDurability(store, clock = fixedClock)

              match
                  SessionReplay.reconstruct store "s-dur" (exchangeView initialExchangeModel)
                  |> Async.RunSynchronously
              with
              | Error err -> failtestf "reconstruct failed: %A" err
              | Ok(restoredTree, seq, head) ->
                  afterRestart.ResumeFrom(restoredTree, seq, head)
                  Expect.equal chAfter.Pushed.Length 1 "ResumeFrom pushed one full-document baseline frame"

                  // Send one inbound event after restart: MUST be refused rather than folding
                  // Increment onto fresh Count = 0 (which would corrupt the tree to count=1!).
                  let outcome =
                      afterRestart.Receive
                          { Sequence = afterRestart.CallSequence + 1L
                            Applied = afterRestart.Frame
                            Request = Request.Event(clickEvent "s-dur" "inc") }

                  match outcome with
                  | Error(Fuaran.MVU.Remote.Refusal.Rejected _) -> ()
                  | other -> failtestf "expected Error (Refusal.Rejected _) on unrestored model, got %A" other

                  Expect.equal afterRestart.Model.Count 0 "fresh model was NOT folded over the restored tree"
                  Expect.equal chAfter.Pushed.Length 1 "no corrupt patch frame was pushed after the baseline"
                  Expect.isTrue chAfter.Closed "channel closed so live transports signal Gone and client starts afresh"
          }

          test
              "6. recorded browser exchange replayed through old Driver/FormBuffer loop and RemoteSession produces identical patches and effects" {
              let recordedEvents =
                  [ clickEvent "c-rec" "inc"
                    clickEvent "c-rec" "copy"
                    clickEvent "c-rec" "unknown-node"
                    submitEvent "c-rec" [ "name", LiveValue.Str "" ]
                    submitEvent "c-rec" [ "name", LiveValue.Str "Ada" ]
                    clickEvent "c-rec" "save-and-focus" ]

              // Replay through the old pure step loop (`FormBuffer.step` over `Driver.step`).
              let oldRejects = ResizeArray<RejectReason>()

              let oldServices =
                  { DriverServices.createPermissive stubRender with
                      OnReject = oldRejects.Add }

              let mutable oldSession =
                  Driver.init oldServices exchangeUpdate exchangeView initialExchangeModel

              let oldFrames = ResizeArray<Frame>()
              let mutable oldSeq = 0

              for ev in recordedEvents do
                  let nextSession, out =
                      FormBuffer.step (Some FormValidation.declaredOnly) oldSession ev

                  oldSession <- nextSession

                  match out.Rejected with
                  | Some reason -> oldServices.OnReject reason
                  | None ->
                      if not (out.Patches.IsEmpty && out.Effects.IsEmpty) then
                          oldSeq <- oldSeq + 1

                          oldFrames.Add
                              { Seq = oldSeq
                                Patches = out.Patches
                                Effects = out.Effects }

              // Replay the identical recorded events through `RemoteSession`.
              let newRejects = ResizeArray<RejectReason>()

              let newServices =
                  { DriverServices.createPermissive stubRender with
                      OnReject = newRejects.Add }

              let newChannel = InMemoryChannel()

              let rs =
                  RemoteSession(
                      "c-rec",
                      Driver.init newServices exchangeUpdate exchangeView initialExchangeModel,
                      newChannel
                  )

              rs.EnableFormValidation FormValidation.declaredOnly

              for ev in recordedEvents do
                  rs.Handle ev |> ignore

              // Verify identical patches, client effects, rejections, and final model/tree.
              let oldPatches = oldFrames |> Seq.collect _.Patches |> List.ofSeq
              let newPatches = newChannel.Pushed |> List.collect _.Patches
              let oldEffects = oldFrames |> Seq.collect _.Effects |> List.ofSeq
              let newEffects = newChannel.Pushed |> List.collect _.Effects

              Expect.equal newPatches oldPatches "browser receives identical DOM patches in identical order"
              Expect.equal newEffects oldEffects "browser receives identical ClientEffects in identical order"
              Expect.equal (List.ofSeq newRejects) (List.ofSeq oldRejects) "identical G1 rejections recorded"
              Expect.equal rs.Model oldSession.Model "identical final model"

              Expect.equal
                  (CanonicalJson.encodeNode rs.Tree)
                  (CanonicalJson.encodeNode oldSession.Tree)
                  "identical final rendered tree"

              // Pin the two D116 (d) wire framing properties:
              // (a) first post-boot view patch frame carries Seq = 2 (boot baseline is 1);
              // (b) every frame carries either view patches OR a client effect, never both bundled.
              Expect.equal newChannel.Pushed.Head.Seq 2 "first post-boot view patch is Seq = 2 (boot baseline = 1)"

              for frame in newChannel.Pushed do
                  Expect.isFalse
                      (not frame.Patches.IsEmpty && not frame.Effects.IsEmpty)
                      "view patches and client effects travel in separate wire frames so resync never replays effects"

                  // Every emitted frame encodes through untouched FrameWire.encodeJson / encodeSse.
                  let json = FrameWire.encodeJson frame
                  let sse = FrameWire.encodeSse frame
                  Expect.stringContains json $"\"seq\":{frame.Seq}" "FrameWire JSON schema unchanged"

                  Expect.stringContains
                      sse
                      $"id: {frame.Seq}\nevent: patch\ndata: {json}\n\n"
                      "FrameWire SSE schema unchanged"
          } ]
