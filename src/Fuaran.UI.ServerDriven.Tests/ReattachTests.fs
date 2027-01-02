module Fuaran.UI.ServerDriven.Tests.ReattachTests

#nowarn "44" // `Action.Dispatch` is in-process-only (Phase 1152); this suite pins its behaviour in-process.

// ─── Phase 1928 / Phase 3271: transport-agnostic reconnect over RemoteSession
//
// `RemoteSession.Reattach` delegates reconnect catch-up to
// `Fuaran.MVU.Remote.Session` (`Request.Resync`) under the session's lock:
// a replay of missed view patches when every missed frame is retained in the
// remote session's history ring, otherwise one full-document baseline frame —
// never a partial replay.

open System.Threading.Tasks
open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.ServerDriven.Driver

type Msg = Inc

let private view (m: int) : Node<Msg> =
    Fuaran.dashboard
        "root"
        { Defaults.dashboard<Msg> with
            Children =
                [ Fuaran.button
                      "inc"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Dispatch Inc) }
                  Fuaran.markdown "count" (string m) ] }

let private render (n: Node<Msg>) = $"<f id='{n.Id}'/>"

let private click =
    { ConnId = "c"
      NodeId = "inc"
      Event = "click"
      Payload = Map.empty
      LastSeq = 0 }

let private connect (capacity: int) (update: Msg -> int -> int) =
    let channel = InMemoryChannel()
    let session = init (DriverServices.createPermissive render) update view 0
    channel, RemoteSession("c", session, channel, historyCapacity = capacity)

let private isRebaseline (frame: Frame) =
    match frame.Patches with
    | [ DomPatch.ReplaceFragment("root", _) ] -> true
    | _ -> false

[<Tests>]
let tests =
    testList
        "Phase 1928 / 3271 — RemoteSession.Reattach"
        [ test "inside the retained window, the missed frames are replayed after attach runs" {
              let channel, conn = connect 8 (fun Inc m -> m + 1)

              for _ in 1..3 do
                  conn.Handle click |> ignore

              let mutable pushedWhenAttached = -1
              // Boot baseline is 1, the 3 clicks pushed 2, 3, 4; client applied 2.
              conn.Reattach(2, (fun () -> pushedWhenAttached <- channel.Pushed.Length))

              Expect.equal pushedWhenAttached 3 "attach ran before anything was re-pushed"
              Expect.equal (channel.Pushed |> List.skip 3 |> List.map _.Seq) [ 3; 4 ] "in order, once each"
          }

          test "a client with nothing missed replays nothing" {
              let channel, conn = connect 8 (fun Inc m -> m + 1)
              conn.Handle click |> ignore
              conn.Reattach(2, ignore)
              Expect.equal channel.Pushed.Length 1 "nothing re-pushed"
          }

          test "behind the retained window, one full-document frame re-baselines the current session" {
              let channel, conn = connect 2 (fun Inc m -> m + 1)

              for _ in 1..5 do
                  conn.Handle click |> ignore

              conn.Reattach(1, ignore)
              let last = List.last channel.Pushed
              Expect.isTrue (isRebaseline last) "the frame replaces the whole document"
              Expect.equal last.Seq 6 "at the remote session's current view frame number"
              Expect.equal conn.Model 5 "the session is the one the client had: nothing reset"
              Expect.equal channel.Pushed.Length 6 "no partial replay before it"
          }

          test "a sequence this connection never pushed is re-baselined" {
              let channel, conn = connect 8 (fun Inc m -> m + 1)
              conn.Handle click |> ignore
              conn.Reattach(7, ignore)
              conn.Reattach(-1, ignore)
              Expect.equal channel.Pushed.Length 3 "one live patch plus two baselines"
              Expect.isTrue (channel.Pushed |> List.skip 1 |> List.forall isRebaseline) "only re-baselines pushed"
          }

          testTask "overlapping Handle calls are serialised: distinct Seq values, no lost transition" {
              let slow Inc m =
                  System.Threading.Thread.Sleep 20
                  m + 1

              let channel, conn = connect 64 slow
              let steps = [| for _ in 1..8 -> Task.Run(fun () -> conn.Handle click |> ignore) |]
              do! Task.WhenAll steps
              Expect.equal conn.Model 8 "every transition applied"
              Expect.equal (channel.Pushed |> List.map _.Seq |> List.sort) [ 2..9 ] "one Seq per frame"
          }

          test "Reattach with negative lastSeq pushes the current tree as a baseline" {
              let channel, conn = connect 8 (fun Inc m -> m + 1)
              conn.Reattach(-1, ignore)
              Expect.equal channel.Pushed.Length 1 "one frame"
              Expect.isTrue (isRebaseline channel.Pushed.Head) "of the whole document"
              Expect.equal channel.Pushed.Head.Seq 1 "at the session's boot view frame number"
          } ]
