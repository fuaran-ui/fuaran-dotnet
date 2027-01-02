module Fuaran.UI.Renderer.Server.Tests.ResumeTests

// Phase 1152 — `Action.Dispatch` carries the IDL's `inProcessOnly` marking, which
// the generator renders as `[<Obsolete(…, false)>]`: FS0044 at every mention, and
// an error under this repo's `TreatWarningsAsErrors`. File-scoped rather than
// per-declaration because the mentions sit INSIDE `testList` expressions, where a
// lexical directive cannot be placed — this is the tightest form the file can
// express. A suite is not an authoring surface: these uses exist to PIN the marked
// case's behaviour, which is the one use the marking is not addressed to.
#nowarn "44"

// ============================================================================
//  Zero-hydration resumability — server resume-envelope emission (Phase 177).
//
//  The server half of the resumability spike: render inert HTML + embed a flat
//  `nodeId → { action, disposition }` envelope so the client interpreter can
//  resume the Elmish loop on first interaction with ≈ 0 framework JS at load.
//  These tests pin (1) the envelope's shape + valid-JSON-ness, (2) the
//  per-node disposition classifier, (3) the init-effect classifier, (4) the
//  tree-hash determinism (resume-mismatch detection), and (5) the
//  script-injection escaping. The client `install` mount is browser-only and
//  not exercised by this .NET suite.
// ============================================================================

open Expecto
open Fuaran.UI
open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.Server
open Fuaran.UI.Renderer.Server.Resume
open Fuaran.UI.OpStream.Abstractions

let private contains (needle: string) (haystack: string) =
    haystack.Contains(needle, System.StringComparison.Ordinal)

/// A dashboard with one Navigate button (interpret) + one Dispatch form (boot).
let private tree: Node<obj> =
    Fuaran.dashboard
        "root"
        { Defaults.dashboard<obj> with
            Children =
                [ (Fuaran.button
                      "btn"
                      { Defaults.button<obj> with
                          Label = TextSource.Literal "Go"
                          OnClick = Some(Action.Navigate(TextSource.Literal "/about", NavigateTarget.Self)) }
                  : Node<obj>)
                  Fuaran.form
                      "frm"
                      { Defaults.form<obj> with
                          OnSubmit = Action.Dispatch(box "save") } ] }

[<Tests>]
let resumeTests =
    testList
        "Zero-hydration resumability (server envelope)"
        [ test "renderResumable emits inert body + a keyed resume envelope <script>" {
              let html = Resume.renderResumable BindingResolver.empty "mod.sample" "" [] tree
              // The inert server body is present (crawlable, no-JS HTML)...
              Expect.isTrue (contains "fuaran-layout-dashboard" html) "the rendered body"
              // ...alongside the resume envelope keyed to the root id.
              Expect.isTrue (contains "type=\"application/json\"" html) "json script type"
              Expect.isTrue (contains "id=\"fuaran-resume-root\"" html) "envelope keyed to the root id"
              Expect.isTrue (contains "data-fuaran-resume-root=\"root\"" html) "resume-root marker"
              Expect.isTrue (contains "data-fuaran-resume-hash=" html) "tree-hash marker for mismatch detection"
          }

          test "the envelope is valid JSON carrying the flat action map + dispositions" {
              let json = Resume.encodeEnvelope "mod.sample" "" [] tree
              // Parses as JSON (no malformed escaping / trailing commas).
              use doc = System.Text.Json.JsonDocument.Parse json
              let root = doc.RootElement
              Expect.equal (root.GetProperty("moduleId").GetString()) "mod.sample" "module id"
              let actions = root.GetProperty "actions"
              // The Navigate button interprets; the Dispatch form boots.
              Expect.equal
                  (actions.GetProperty("btn").GetProperty("disposition").GetString())
                  "interpret"
                  "Navigate button → interpret"

              Expect.equal
                  (actions.GetProperty("frm").GetProperty("disposition").GetString())
                  "boot"
                  "Dispatch form → boot"

              Expect.equal
                  (actions.GetProperty("btn").GetProperty("action").GetProperty("$type").GetString())
                  "Navigate"
                  "the button's action is the wire-shaped Navigate"

              Expect.equal
                  (actions.GetProperty("btn").GetProperty("action").GetProperty("route").GetString())
                  "/about"
                  "the navigate route round-trips"
          }

          test "disposition classifier — strictest member wins in a Chain" {
              Expect.equal
                  (disposition (Action.Navigate(TextSource.Literal "/x", NavigateTarget.Self)))
                  ResumeDisposition.Interpret
                  "Navigate"

              Expect.equal (disposition (Action.Dispatch(box "m"))) ResumeDisposition.Boot "Dispatch"

              // Phase 1536 — a BOUND route falls back rather than interpreting.
              // The zero-JS interpreter holds no binding sources, so it cannot
              // say where the declaration points; coercing one into a
              // destination and navigating there is a real, irreversible act on
              // the reader's behalf, where a wrong clipboard write is at least
              // inert until they paste. A LITERAL route still interprets,
              // whatever its target — the client hands `window` a string it
              // already holds.
              Expect.equal
                  (disposition (Action.Navigate(TextSource.Bound(Binding.State("route", None)), NavigateTarget.Self)))
                  ResumeDisposition.Fallback
                  "Navigate with a bound route"

              Expect.equal
                  (disposition (Action.Navigate(TextSource.Literal "/x", NavigateTarget.Blank)))
                  ResumeDisposition.Interpret
                  "Navigate with a literal route and a Blank target"

              Expect.equal (disposition (Action.Call("/api", Some id, None))) ResumeDisposition.Fallback "Call"

              Expect.equal
                  (disposition (
                      Action.Chain
                          [ Action.Navigate(TextSource.Literal "/x", NavigateTarget.Self)
                            Action.Notify("c", JStr "p") ]
                  ))
                  ResumeDisposition.Interpret
                  "all-data Chain interprets"

              Expect.equal
                  (disposition (
                      Action.Chain
                          [ Action.Navigate(TextSource.Literal "/x", NavigateTarget.Self)
                            Action.Dispatch(box "m") ]
                  ))
                  ResumeDisposition.Boot
                  "a Dispatch in the Chain forces boot"

              Expect.equal
                  (disposition (
                      Action.Chain
                          [ Action.Navigate(TextSource.Literal "/x", NavigateTarget.Self)
                            Action.Call("/api", Some id, None) ]
                  ))
                  ResumeDisposition.Fallback
                  "a Call in the Chain forces fallback"
          }

          test "init-effect classifier maps each residual effect to its handling (§4)" {
              Expect.equal (classifyInitEffect InitEffectInput.DataLoad) InitEffectClass.Skip "SSR-resolved data → skip"

              Expect.equal
                  (classifyInitEffect InitEffectInput.LiveSubscription)
                  InitEffectClass.Eager
                  "pre-interaction subscription → eager"

              Expect.equal
                  (classifyInitEffect (InitEffectInput.IslandSubscription "isl"))
                  InitEffectClass.Deferred
                  "island-bound subscription → deferred"

              Expect.equal (classifyInitEffect InitEffectInput.Other) InitEffectClass.Lazy "everything else → lazy"
          }

          test "treeHash is deterministic and tree-sensitive (resume-mismatch basis)" {
              Expect.equal (treeHash tree) (treeHash tree) "same tree → same hash (cache-stable)"

              let altered: Node<obj> =
                  Fuaran.dashboard
                      "root"
                      { Defaults.dashboard<obj> with
                          Children =
                              [ Fuaran.button
                                    "btn"
                                    { Defaults.button<obj> with
                                        OnClick =
                                            Some(Action.Navigate(TextSource.Literal "/CHANGED", NavigateTarget.Self)) } ] }

              Expect.notEqual (treeHash tree) (treeHash altered) "a changed tree → a changed hash"
          }

          test "init-effect classifications surface in the envelope" {
              let json =
                  Resume.encodeEnvelope
                      "mod.sample"
                      ""
                      [ "orders", InitEffectInput.DataLoad
                        "presence", InitEffectInput.LiveSubscription ]
                      tree

              use doc = System.Text.Json.JsonDocument.Parse json
              let effects = doc.RootElement.GetProperty "initEffects"
              Expect.equal (effects.GetProperty("orders").GetString()) "skip" "data load is skipped"
              Expect.equal (effects.GetProperty("presence").GetString()) "eager" "live subscription is eager"
          }

          test "script-injection escaping — a '</script>' in action data cannot break out" {
              let evil: Node<obj> =
                  Fuaran.button
                      "btn"
                      { Defaults.button<obj> with
                          OnClick =
                              Some(
                                  Action.Navigate(
                                      TextSource.Literal "/x</script><script>alert(1)</script>",
                                      NavigateTarget.Self
                                  )
                              ) }

              let html = Resume.renderResumable BindingResolver.empty "m" "" [] evil
              Expect.isFalse (contains "</script><script>alert" html) "no literal break-out sequence"
              Expect.isTrue (contains "\\u003c" html) "the '<' is unicode-escaped in the payload"
          }

          test "envelope is smaller than the full hydrate wire tree (load-transfer win, §7)" {
              // The flat action envelope ships only event-bearing nodes; the
              // hydrate path embeds the whole wire tree. (The spike's measured
              // ratio on a representative page — ~0.45× — is recorded in
              // docs/RESUMABILITY-SPIKE.md, before counting the deferred JS bundle.)
              let page: Node<obj> =
                  Fuaran.dashboard
                      "root"
                      { Defaults.dashboard<obj> with
                          Children =
                              [ for i in 1..12 do
                                    Fuaran.button
                                        (sprintf "btn%d" i)
                                        { Defaults.button<obj> with
                                            Label = TextSource.Literal(sprintf "Action %d" i)
                                            OnClick =
                                                Some(
                                                    Action.Navigate(
                                                        TextSource.Literal(sprintf "/go/%d" i),
                                                        NavigateTarget.Self
                                                    )
                                                ) } ] }

              let envBytes =
                  System.Text.Encoding.UTF8.GetByteCount(Resume.encodeEnvelope "m" "{}" [] page)

              let hydBytes = System.Text.Encoding.UTF8.GetByteCount(CanonicalJson.encodeNode page)
              Expect.isLessThan envBytes hydBytes "the flat action envelope is smaller than the full wire tree"
          }

          test "hard case — a Call handler is marked fallback, never silently dropped" {
              let withCall: Node<obj> =
                  Fuaran.button
                      "btn"
                      { Defaults.button<obj> with
                          OnClick = Some(Action.Call("/api/save", Some id, None)) }

              let json = Resume.encodeEnvelope "m" "" [] withCall
              use doc = System.Text.Json.JsonDocument.Parse json

              Expect.equal
                  (doc.RootElement.GetProperty("actions").GetProperty("btn").GetProperty("disposition").GetString())
                  "fallback"
                  "Call degrades to hydration for that subtree only"
          } ]

[<Tests>]
let resumeModelEscapeTests =
    testList
        "Resume.encodeEnvelope — the host model is script-escaped unconditionally (Phase 1523)"
        [ test "a model carrying `</script>` cannot terminate the block it is embedded in" {
              // It used to be embedded verbatim, on the reasoning that "the host
              // owns its escaping". A host serialising its own model does own its
              // JSON — but nothing about correct JSON keeps a string value from
              // containing `</script`, and this string is spliced inside a
              // `<script>` element, where the HTML parser looks for that sequence
              // BEFORE any JSON parser sees the content. So a model carrying it in
              // any string field terminated the block and put the remainder of the
              // envelope into the document as markup: an injection whose source is
              // whatever data the host happened to serialise, which on a
              // user-content-bearing model is user input.
              let model = """{"note":"</script><img src=x onerror=alert(1)>"}"""
              let json = Resume.encodeEnvelope "m" model [] (Fuaran.markdown "t" "hi")

              Expect.isFalse (json.Contains "</script") "the terminator does not survive into the envelope"
              Expect.stringContains json @"\u003c" "because `<` is escaped, exactly as every other embedded value is"

              // And the escape is sound: `<`, `>` and `&` occur in JSON only
              // inside string literals, and every JSON parser reads the escapes
              // back as the characters they name — so the structured data is
              // unchanged and only the HTML parser is disarmed.
              use doc = System.Text.Json.JsonDocument.Parse json

              Expect.equal
                  (doc.RootElement.GetProperty("model").GetProperty("note").GetString())
                  "</script><img src=x onerror=alert(1)>"
                  "the model round-trips through a JSON parser with its value intact"
          }

          test "ALLOW twin — an ordinary model is embedded unchanged, and an absent one is `{}`" {
              let json = Resume.encodeEnvelope "m" """{"count":3}""" [] (Fuaran.markdown "t" "hi")

              Expect.stringContains
                  json
                  "\"model\":{\"count\":3}"
                  "nothing is rewritten in a model with no markup in it"

              let empty = Resume.encodeEnvelope "m" "" [] (Fuaran.markdown "t" "hi")
              Expect.stringContains empty "\"model\":{}" "and an absent model still falls back to the empty object"
          } ]

// Phase 2318 — the resume payload is the canonical bytes. The hand-rolled `JVal` writer that stood
// in `Resume.fs` claimed byte parity with the canonical codec and had none: short `\n` escapes,
// `-0` kept, `NaN` written unquoted (invalid JSON) and a `{0:R}` that throws under Fable.
[<Tests>]
let resumeCanonicalPayloadTests =
    testList
        "Resume — the action payload is canonical JSON (Phase 2318)"
        [ test "a payload with a control character, -0 and a non-finite float encodes to the canonical bytes" {
              let payload =
                  JObj
                      [ "z", JFloat -0.0
                        "text", JStr "a\nb\u0001<"
                        "n", JFloat nan
                        "inf", JFloat -infinity
                        "f", JFloat 1e-7 ]

              let action: Action<obj> = Action.Notify("ch\t", payload)

              let canonical =
                  (Canonical.write Rendering.CrossHost (Fuaran.UI.Generated.encodeActionJson action))
                      .Replace("<", "\\u003c")
                      .Replace(">", "\\u003e")
                      .Replace("&", "\\u0026")

              let encoded = Resume.encodeAction action
              Expect.equal encoded canonical "the resume encoding is the canonical encoding, script-escaped"

              Expect.equal
                  encoded
                  "{\"$type\":\"Notify\",\"channel\":\"ch\\u0009\",\"payload\":{\"f\":1E-07,\"inf\":\"-Infinity\",\"n\":\"NaN\",\"text\":\"a\\u000ab\\u0001\\u003c\",\"z\":0}}"
                  "the pinned bytes: sorted members, \\u00xx escapes, quoted non-finite tokens, -0 collapsed"

              use doc = System.Text.Json.JsonDocument.Parse encoded

              Expect.equal
                  (doc.RootElement.GetProperty("payload").GetProperty("text").GetString())
                  "a\nb\u0001<"
                  "and it is valid JSON whose string reads back intact"
          }

          test "a bound Confirm prompt carrying '</script>' cannot break out of the envelope" {
              // This arm's escape was a no-op before Phase 2318 (`"\u003c"` in an F# literal IS `<`).
              let action: Action<obj> =
                  Action.Confirm(TextSource.I18n("</script><b>x", Map.empty), Action.Print, None)

              let encoded = Resume.encodeAction action
              Expect.isFalse (contains "</script>" encoded) "no literal closing tag survives"
              Expect.isTrue (contains "\\u003c/script\\u003e" encoded) "the markup is unicode-escaped"
          } ]
