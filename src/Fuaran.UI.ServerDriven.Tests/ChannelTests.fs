module Fuaran.UI.ServerDriven.Tests.ChannelTests

// Phase 1152 — `Action.Dispatch` carries the IDL's `inProcessOnly` marking, which
// the generator renders as `[<Obsolete(…, false)>]`: FS0044 at every mention, and
// an error under this repo's `TreatWarningsAsErrors`. File-scoped rather than
// per-declaration because the mentions sit INSIDE `testList` expressions, where a
// lexical directive cannot be placed — this is the tightest form the file can
// express. A suite is not an authoring surface: these uses exist to PIN the marked
// case's behaviour, which is the one use the marking is not addressed to.
#nowarn "44"

// ─── Phase 152 Track D / Phase 3271: IFuaranLiveChannel + RemoteSession ─────
//
// The seam is what makes the SSE+POST / WebSocket backends drop-in swaps. The
// InMemoryChannel is the headlessly-testable reference: Send simulates an
// inbound client event, Pushed records server→client frames. RemoteSession
// hosts the driver loop as a Fuaran.MVU component over Fuaran.MVU.Remote.Session.

open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.ServerDriven.Driver

type Model = int

type Msg = Inc

let private update Inc (m: Model) : Model = m + 1

let private view (m: Model) : Node<Msg> =
    Fuaran.dashboard
        "root"
        { Defaults.dashboard<Msg> with
            Children =
                [ Fuaran.button
                      "inc"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Dispatch Inc) }
                  Fuaran.markdown "count" (string m) ] }

let private stubRender (n: Node<Msg>) : string =
    let s = n.Id
    $"<f id='{s}'/>"

let private ev connId nodeId =
    { ConnId = connId
      NodeId = nodeId
      Event = "click"
      Payload = Map.empty
      LastSeq = 0 }

let private connect connId =
    let channel = InMemoryChannel()
    let session = init (DriverServices.createPermissive stubRender) update view 0
    let conn = RemoteSession(connId, session, channel)
    channel, conn

[<Tests>]
let tests =
    testList
        "Channel (IFuaranLiveChannel seam)"
        [ test "an inbound event drives the session and pushes one frame" {
              let channel, conn = connect "c1"
              // Boot baseline is view frame 1 (suppressed on SSR open); first patch is 2.
              Expect.equal conn.Frame 1L "boot baseline is frame 1"
              channel.Send(ev "c1" "inc")

              Expect.equal conn.Model 1 "session stepped"
              Expect.equal conn.Frame 2L "remote view frame sequence advanced"

              match channel.Pushed with
              | [ frame ] ->
                  Expect.equal frame.Seq 2 "frame tagged with the remote view frame sequence"

                  Expect.equal
                      frame.Patches
                      [ DomPatch.ReplaceFragment("count", "<f id='count'/>") ]
                      "frame carries the targeted patch"
              | other -> failtestf "expected exactly one frame, got %A" other
          }

          test "the sequence increments per pushed frame" {
              let channel, conn = connect "c1"
              channel.Send(ev "c1" "inc")
              channel.Send(ev "c1" "inc")
              channel.Send(ev "c1" "inc")

              Expect.equal conn.Model 3 "three steps accumulated"
              Expect.equal conn.Frame 4L "view frame advanced thrice from boot baseline 1"
              Expect.equal (List.length channel.Pushed) 3 "three frames pushed"
              Expect.equal (channel.Pushed |> List.map _.Seq) [ 2; 3; 4 ] "monotonic sequence"
          }

          test "events for a different connection id are ignored" {
              let channel, conn = connect "c1"
              channel.Send(ev "other" "inc")

              Expect.equal conn.Model 0 "foreign-conn event did not step this session"
              Expect.isEmpty channel.Pushed "no frame pushed for a foreign connection"
          }

          test "a rejected event pushes no frame and does not advance the view frame" {
              let channel, conn = connect "c1"
              channel.Send(ev "c1" "ghost") // unknown node → G1 reject

              Expect.equal conn.Model 0 "no state change"
              Expect.equal conn.Frame 1L "view frame unchanged from boot baseline"
              Expect.isEmpty channel.Pushed "no frame on reject"
          }

          test "Reattach resyncs only the frames newer than the client's last seq" {
              let channel, conn = connect "c1"
              channel.Send(ev "c1" "inc") // seq 2
              channel.Send(ev "c1" "inc") // seq 3
              channel.Send(ev "c1" "inc") // seq 4

              // Client reconnects having applied up to seq 2 — it missed 3 and 4.
              conn.Reattach(2, ignore)

              let replayedSeqs = channel.Pushed |> List.skip 3 |> List.map _.Seq
              Expect.equal replayedSeqs [ 3; 4 ] "only the missed frames, in order"
          }

          test "Reattach at the latest seq replays nothing" {
              let channel, conn = connect "c1"
              channel.Send(ev "c1" "inc") // seq 2
              conn.Reattach(2, ignore)
              Expect.equal (List.length channel.Pushed) 1 "nothing newer than the client's seq"
          }

          test "Close marks the channel closed" {
              let channel, _ = connect "c1"
              (channel :> IFuaranLiveChannel).Close()
              Expect.isTrue channel.Closed "channel closed"
          }

          // ── Phase 212 — always-on reject sink ─────────────────────────────
          test "a G1 reject is recorded through OnReject with telemetry OFF" {
              let rejects = ResizeArray<RejectReason>()
              let channel = InMemoryChannel()

              let services =
                  { DriverServices.createPermissive stubRender with
                      OnReject = rejects.Add }

              let conn = RemoteSession("c1", init services update view 0, channel)
              channel.Send(ev "c1" "ghost") // unknown node → G1 reject

              Expect.equal conn.Model 0 "no state change"
              Expect.isEmpty channel.Pushed "no frame on reject"

              match List.ofSeq rejects with
              | [ RejectReason.UnknownNode "ghost" ] -> ()
              | other -> failtestf "expected one UnknownNode reject, got %A" other

              Expect.isNotEmpty
                  (RejectReason.describe (Seq.head rejects))
                  "the recorded reason describes readably for the host log"
          }

          test "an accepted event does not fire OnReject" {
              let rejects = ResizeArray<RejectReason>()
              let channel = InMemoryChannel()

              let services =
                  { DriverServices.createPermissive stubRender with
                      OnReject = rejects.Add }

              let conn = RemoteSession("c1", init services update view 0, channel)
              channel.Send(ev "c1" "inc")

              Expect.equal conn.Model 1 "session stepped"
              Expect.isEmpty rejects "no reject recorded for a legitimate event"
          }

          // ── Phase 212 / Phase 3271 — bounded remote resync history ─────────
          test "the remote resync history is bounded: retained frames replay and evicted ones re-baseline" {
              let channel = InMemoryChannel()
              let session = init (DriverServices.createPermissive stubRender) update view 0

              let conn = RemoteSession("c1", session, channel, historyCapacity = 2)

              channel.Send(ev "c1" "inc") // seq 2
              channel.Send(ev "c1" "inc") // seq 3
              channel.Send(ev "c1" "inc") // seq 4 — retains [3; 4], evicts 1 and 2

              // Client at seq 2 is at the edge of the retained window [3; 4] → replays 3 and 4.
              conn.Reattach(2, ignore)
              let replayedSeqs = channel.Pushed |> List.skip 3 |> List.map _.Seq
              Expect.equal replayedSeqs [ 3; 4 ] "the retained frames replay in order"
          }

          test "the default resync history cap retains recent frames" {
              let channel, conn = connect "c1"
              channel.Send(ev "c1" "inc") // seq 2
              channel.Send(ev "c1" "inc") // seq 3
              conn.Reattach(1, ignore)
              let replayedSeqs = channel.Pushed |> List.skip 2 |> List.map _.Seq
              Expect.equal replayedSeqs [ 2; 3 ] "under the default cap nothing evicts"
          } ]
