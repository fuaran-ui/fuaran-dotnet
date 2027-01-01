module Fuaran.UI.ServerDriven.Tests.WireTests

// ─── Phase 152 Track B: DomPatch + ClientEffect wire encoding ───
//
// The shim's instruction set is a stable JSON contract. These pin the
// tagged-object camelCase shape (+ escaping + invariant-culture position)
// so a shim parser / host transport can rely on it.

open Expecto
open Fuaran.ClientEffects
open Fuaran.UI.ServerDriven

[<Tests>]
let domPatchTests =
    testList
        "DomPatch.encode"
        [ test "SetAttr / RemoveAttr" {
              Expect.equal
                  (DomPatch.encode (DomPatch.SetAttr("n1", "aria-label", "Save")))
                  """{"kind":"SetAttr","nodeId":"n1","name":"aria-label","value":"Save"}"""
                  "SetAttr shape"

              Expect.equal
                  (DomPatch.encode (DomPatch.RemoveAttr("n1", "disabled")))
                  """{"kind":"RemoveAttr","nodeId":"n1","name":"disabled"}"""
                  "RemoveAttr shape"

              Expect.equal
                  (DomPatch.encode (DomPatch.SetWrapperAttr("n1", "dir", "rtl")))
                  """{"kind":"SetWrapperAttr","nodeId":"n1","name":"dir","value":"rtl"}"""
                  "SetWrapperAttr shape"

              Expect.equal
                  (DomPatch.encode (DomPatch.RemoveWrapperAttr("n1", "dir")))
                  """{"kind":"RemoveWrapperAttr","nodeId":"n1","name":"dir"}"""
                  "RemoveWrapperAttr shape"

              Expect.equal
                  (DomPatch.kind (DomPatch.SetWrapperAttr("n1", "dir", "rtl")))
                  "SetWrapperAttr"
                  "SetWrapperAttr kind"

              Expect.equal
                  (DomPatch.kind (DomPatch.RemoveWrapperAttr("n1", "dir")))
                  "RemoveWrapperAttr"
                  "RemoveWrapperAttr kind"
          }

          test "SetText / SetSlotText escape control characters" {
              Expect.equal
                  (DomPatch.encode (DomPatch.SetText("t", "a\"b\nc")))
                  """{"kind":"SetText","nodeId":"t","text":"a\"b\nc"}"""
                  "quotes + newline escaped"

              Expect.equal
                  (DomPatch.encode (DomPatch.SetSlotText("card-1", "heading", "Title \"A\"\n2")))
                  """{"kind":"SetSlotText","nodeId":"card-1","slot":"heading","text":"Title \"A\"\n2"}"""
                  "SetSlotText shape"

              Expect.equal
                  (DomPatch.kind (DomPatch.SetSlotText("card-1", "heading", "x")))
                  "SetSlotText"
                  "SetSlotText kind"
          }

          test "AppendText carries nodeId and delta with canonical string escaping (Phase 2537)" {
              Expect.equal
                  (DomPatch.encode (DomPatch.AppendText("reply", "a\"b\nc")))
                  """{"kind":"AppendText","nodeId":"reply","delta":"a\"b\nc"}"""
                  "AppendText shape"

              Expect.equal (DomPatch.kind (DomPatch.AppendText("reply", "x"))) "AppendText" "kind discriminator"
          }

          test "ReplaceFragment / InsertFragment carry HTML; position is invariant-culture" {
              Expect.equal
                  (DomPatch.encode (DomPatch.ReplaceFragment("n", "<div>hi</div>")))
                  """{"kind":"ReplaceFragment","nodeId":"n","html":"<div>hi</div>"}"""
                  "ReplaceFragment shape"

              Expect.equal
                  (DomPatch.encode (DomPatch.InsertFragment("p", 2, "<span/>")))
                  """{"kind":"InsertFragment","parentId":"p","position":2,"html":"<span/>"}"""
                  "InsertFragment shape with numeric position"
          }

          test "RemoveNode / RemoveRange / ReorderChildren" {
              Expect.equal
                  (DomPatch.encode (DomPatch.RemoveNode "gone"))
                  """{"kind":"RemoveNode","nodeId":"gone"}"""
                  "RemoveNode shape"

              Expect.equal
                  (DomPatch.encode (DomPatch.RemoveRange("dash", 2, 5)))
                  """{"kind":"RemoveRange","parentId":"dash","start":2,"count":5}"""
                  "RemoveRange shape"

              Expect.equal (DomPatch.kind (DomPatch.RemoveRange("dash", 2, 5))) "RemoveRange" "RemoveRange kind"

              Expect.equal
                  (DomPatch.encode (DomPatch.ReorderChildren("p", [ "b"; "a"; "c" ])))
                  """{"kind":"ReorderChildren","parentId":"p","orderedIds":["b","a","c"]}"""
                  "ReorderChildren id array in order"

              Expect.equal
                  (DomPatch.encode (DomPatch.MoveNode("x", "p2", 1)))
                  """{"kind":"MoveNode","nodeId":"x","newParentId":"p2","position":1}"""
                  "MoveNode (identity-preserving relocate) shape"
          }

          test "encodeList wraps a JSON array; kind discriminators are stable" {
              let patches = [ DomPatch.SetText("t", "x"); DomPatch.RemoveNode "y" ]

              Expect.equal
                  (DomPatch.encodeList patches)
                  """[{"kind":"SetText","nodeId":"t","text":"x"},{"kind":"RemoveNode","nodeId":"y"}]"""
                  "array of patches"

              Expect.equal (DomPatch.kind (DomPatch.SetAttr("a", "b", "c"))) "SetAttr" "kind discriminator"
              Expect.equal (DomPatch.encodeList []) "[]" "empty list"
          } ]

[<Tests>]
let clientEffectTests =
    testList
        "ClientEffect.encode"
        [ test "WriteToClipboard / Navigate / Focus" {
              Expect.equal
                  (ClientEffect.encode (ClientEffect.WriteToClipboard "copied"))
                  """{"kind":"WriteToClipboard","text":"copied"}"""
                  "clipboard"

              Expect.equal
                  (ClientEffect.encode (ClientEffect.Navigate("/reports/2026", NavigateTarget.Self)))
                  """{"kind":"Navigate","route":"/reports/2026"}"""
                  "navigate"

              Expect.equal
                  (ClientEffect.encode (ClientEffect.Focus "field-1"))
                  """{"kind":"Focus","nodeId":"field-1"}"""
                  "focus"
          }

          test "Download / ReadFileBody" {
              Expect.equal
                  (ClientEffect.encode (ClientEffect.Download("/f.csv", "export.csv")))
                  """{"kind":"Download","url":"/f.csv","name":"export.csv"}"""
                  "download"

              Expect.equal
                  (ClientEffect.encode (ClientEffect.ReadFileBody("upload", "Base64")))
                  """{"kind":"ReadFileBody","nodeId":"upload","encoding":"Base64"}"""
                  "file read"
          }

          test "control characters: short forms for \\n \\r \\t, \\u00XX for the rest" {
              Expect.equal
                  (ClientEffect.encode (ClientEffect.WriteToClipboard "a\tb\nc"))
                  """{"kind":"WriteToClipboard","text":"a\tb\nc"}"""
                  "the three common controls keep their short escapes"

              // U+0001 / U+001F have no short form — emitting them raw would be
              // invalid JSON, so they must come out as \u00XX.
              Expect.equal
                  (ClientEffect.encode (ClientEffect.WriteToClipboard "a\u0001b\u001Fc"))
                  "{\"kind\":\"WriteToClipboard\",\"text\":\"a\\u0001b\\u001fc\"}"
                  "other C0 controls escape as \\u00XX, never raw"
          }

          // Phase 1689 — the two arms the program wire specification declared at
          // format version 2, and the two whose bytes this host emitted for
          // phases before anything specified them (`Print`, Phase 1124;
          // `Confirm`, Phase 1537). Nothing here changed to admit them: the DU
          // is unchanged in shape and the encoder is unchanged in output. What
          // changed is that these bytes are now the corpus's, so what was an
          // unpinned emission is a contract — and it had no byte assertion at
          // all until this phase, which is how an encoder drifts away from a
          // specification that has just caught up with it.
          //
          // The literals below are the corpus vectors verbatim
          // (`client-effect/print.json`, `client-effect/confirm.json`). If this
          // host's encoder ever moves, this goes red HERE rather than in
          // whichever certifying host next reads the corpus.
          test "Print / Confirm — the format-version-2 arms, byte-for-byte against the corpus" {
              Expect.equal
                  (ClientEffect.encode ClientEffect.Print)
                  """{"kind":"Print"}"""
                  "the payload-free arm: the discriminator is the whole document"

              Expect.equal (ClientEffect.kind ClientEffect.Print) "Print" "Print's discriminator"

              Expect.equal
                  (ClientEffect.encode (ClientEffect.Confirm("Settle ORD-4417 for GBP 1250?", "btn-settle#0")))
                  """{"kind":"Confirm","prompt":"Settle ORD-4417 for GBP 1250?","token":"btn-settle#0"}"""
                  "declaration order: prompt before token"

              Expect.equal (ClientEffect.kind (ClientEffect.Confirm("p", "t"))) "Confirm" "Confirm's discriminator"

              // The continuations are not on this wire and there is no member
              // through which they could ride — asserted as an ABSENCE, because
              // that is the arm's central security property and an encoder that
              // grew one would still pass the equality above whenever the branch
              // happened to be empty.
              let asked =
                  ClientEffect.encode (ClientEffect.Confirm("Delete this order?", "btn-delete#1"))

              Expect.isFalse (asked.Contains "onConfirm") "no continuation rides the instruction"
              Expect.isFalse (asked.Contains "onCancel") "no cancel branch rides the instruction"
          }

          test "encodeList wraps a JSON array; kind discriminators are stable" {
              Expect.equal
                  (ClientEffect.encodeList [ ClientEffect.Focus "a"; ClientEffect.Navigate("/x", NavigateTarget.Self) ])
                  """[{"kind":"Focus","nodeId":"a"},{"kind":"Navigate","route":"/x"}]"""
                  "array of effects"

              Expect.equal
                  (ClientEffect.kind (ClientEffect.WriteToClipboard "x"))
                  "WriteToClipboard"
                  "kind discriminator"
          } ]
