module Fuaran.UI.ServerDriven.Tests.FrameWireTests

// ─── Phase 152 Track D: SSE frame wire encoding ──────────────
//
// The pure framing half of the SSE+POST backend. Asserts the JSON body shape
// + the full SSE wire frame (id / event / data / blank-line terminator) the
// generic shim's sseAdapter consumes.

open Expecto
open Fuaran.ClientEffects
open Fuaran.UI.ServerDriven

let private frame =
    { Seq = 7
      Patches = [ DomPatch.SetText("count", "42"); DomPatch.RemoveNode "stale" ]
      Effects = [ ClientEffect.Navigate("/done", NavigateTarget.Self) ] }

[<Tests>]
let tests =
    testList
        "FrameWire (SSE encoding)"
        [ test "encodeJson carries seq + the patch/effect arrays" {
              let json = FrameWire.encodeJson frame
              Expect.stringContains json "\"seq\":7" "sequence present"
              Expect.stringContains json "\"kind\":\"SetText\"" "patch encoded"
              Expect.stringContains json "\"kind\":\"Navigate\"" "effect encoded"
              // Shape: a single object with the three keys, in order.
              Expect.isTrue (json.StartsWith "{\"seq\":7,\"patches\":[") "starts with seq then patches"
              Expect.stringContains json ",\"effects\":[" "effects array follows"
          }

          test "encodeSse frames id + event + data + blank-line terminator" {
              let sse = FrameWire.encodeSse frame
              Expect.stringContains sse "id: 7\n" "id line = the op sequence (Last-Event-ID key)"
              Expect.stringContains sse "event: patch\n" "patch event type"
              Expect.stringContains sse "data: {" "data line carries the JSON body"
              Expect.isTrue (sse.EndsWith "\n\n") "terminated by a blank line"
              // The data line's payload is exactly encodeJson.
              Expect.stringContains sse ("data: " + FrameWire.encodeJson frame) "data = encodeJson"
          }

          test "an empty frame still encodes valid empty arrays" {
              let empty = { Seq = 0; Patches = []; Effects = [] }

              Expect.equal (FrameWire.encodeJson empty) "{\"seq\":0,\"patches\":[],\"effects\":[]}" "empty arrays"
          }

          test "frame bytes across all eight client-effect arms stay byte-identical after Fuaran.ClientEffects move" {
              let fullFrame =
                  { Seq = 42
                    Patches = [ DomPatch.SetText("status", "ok") ]
                    Effects =
                      [ ClientEffect.WriteToClipboard "a\tb\nc"
                        ClientEffect.Navigate("/orders/1", NavigateTarget.Self)
                        ClientEffect.Navigate("https://example.com/doc", NavigateTarget.Blank)
                        ClientEffect.PushState "/orders/1"
                        ClientEffect.Focus "search-box"
                        ClientEffect.Download("/export.csv", "orders.csv")
                        ClientEffect.ReadFileBody("upload-1", "Base64")
                        ClientEffect.Print
                        ClientEffect.Confirm("Proceed?", "btn#0") ] }

              let expectedJson =
                  """{"seq":42,"patches":[{"kind":"SetText","nodeId":"status","text":"ok"}],"effects":[{"kind":"WriteToClipboard","text":"a\tb\nc"},{"kind":"Navigate","route":"/orders/1"},{"kind":"Navigate","route":"https://example.com/doc","target":"Blank"},{"kind":"PushState","route":"/orders/1"},{"kind":"Focus","nodeId":"search-box"},{"kind":"Download","url":"/export.csv","name":"orders.csv"},{"kind":"ReadFileBody","nodeId":"upload-1","encoding":"Base64"},{"kind":"Print"},{"kind":"Confirm","prompt":"Proceed?","token":"btn#0"}]}"""

              let expectedSse = $"id: 42\nevent: patch\ndata: {expectedJson}\n\n"

              Expect.equal (FrameWire.encodeJson fullFrame) expectedJson "JSON frame bytes match pre-move bytes exactly"
              Expect.equal (FrameWire.encodeSse fullFrame) expectedSse "SSE frame bytes match pre-move bytes exactly"
          } ]
