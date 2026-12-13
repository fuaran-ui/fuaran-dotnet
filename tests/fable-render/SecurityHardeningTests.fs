module FableRender.SecurityHardeningTests

// ============================================================================
//  Phase 3034 — client-side security hardening regression probes under Fable.
//
//  Covers the two client-renderer guarantees that only execute under Fable/JS:
//   1. TrustedTypes minting applies Sanitize.sanitizeMarkdownHtml (not identity).
//   2. JsonBridge.jvalToJs blocks __proto__ / constructor / prototype pollution,
//      and JsonBridge.jsToJVal refuses cyclic and over-deep JS inputs while
//      still permitting non-cyclic shared DAG objects.
// ============================================================================

#if FABLE_COMPILER
open Fable.Core
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.Runtime
open FableRender.Expecto

[<Emit("(() => { const a = { ok: 1 }; a.self = a; return a; })()")>]
let private mkCyclicObject () : obj = jsNative

[<Emit("(() => { const a = []; a.push(a); return a; })()")>]
let private mkCyclicArray () : obj = jsNative

[<Emit("(() => { let cur = { leaf: 1 }; for (let i = 1; i < $0; i++) cur = { child: cur }; return cur; })()")>]
let private mkDeepObject (depth: int) : obj = jsNative

[<Emit("(() => { const shared = { x: 42 }; return { first: shared, second: shared }; })()")>]
let private mkSharedDagObject () : obj = jsNative

[<Emit("Object.prototype.hasOwnProperty.call($0, $1)")>]
let private hasOwnProp (target: obj) (propName: string) : bool = jsNative

[<Emit("($0)[$1]")>]
let private getProp (target: obj) (propName: string) : obj = jsNative

[<Emit("($0)[$1] === undefined")>]
let private isPropUndefined (target: obj) (propName: string) : bool = jsNative

[<Emit("Object.getPrototypeOf($0) === Object.prototype")>]
let private hasPlainObjectProto (target: obj) : bool = jsNative

[<Emit("({}).polluted === undefined && Object.prototype.polluted === undefined && Object.prototype.polluted2 === undefined")>]
let private globalsUnpolluted () : bool = jsNative

[<Emit("""(() => {
  const prev = window.trustedTypes;
  let capturedName = null;
  let capturedCreateHtml = null;
  window.trustedTypes = {
    createPolicy(name, rules) {
      capturedName = name;
      capturedCreateHtml = rules.createHTML;
      return { createHTML: (s) => ({ __trusted: true, html: rules.createHTML(s) }) };
    }
  };
  try {
    const policy = $0();
    const cleaned = capturedCreateHtml("<p>ok</p><script>alert(1)</script><a href=\"javascript:alert(1)\" onclick=\"evil()\">x</a>");
    const minted = policy != null ? policy.createHTML("<p>safe</p><script>x</script>") : null;
    return [capturedName, cleaned, minted != null && minted.__trusted === true ? minted.html : ""];
  } finally {
    if (prev === undefined) delete window.trustedTypes;
    else window.trustedTypes = prev;
  }
})()""")>]
let private probeTrustedTypesPolicy (initFn: unit -> obj) : string array = jsNative

let tests =
    testList
        "Phase 3034 — TrustedTypes & JsonBridge client hardening"
        [ testCase
              "TrustedTypes.html and window.trustedTypes.createPolicy strip script tags, inline handlers, and javascript: URIs"
          <| fun () ->
              let scriptCleaned = TrustedTypes.html "<p>ok</p><script>alert(1)</script>"

              Expect.isFalse
                  (scriptCleaned.ToLowerInvariant().Contains "<script")
                  "TrustedTypes.html fallback path must strip raw <script> elements"

              Expect.isTrue (scriptCleaned.Contains "<p>ok</p>") "safe markup survives"

              let attrCleaned =
                  TrustedTypes.html "<a href=\"javascript:alert(1)\" onclick=\"evil()\">x</a>"

              Expect.isFalse
                  (attrCleaned.ToLowerInvariant().Contains "onclick")
                  "TrustedTypes.html must strip inline event handlers"

              Expect.isFalse
                  (attrCleaned.ToLowerInvariant().Contains "javascript:")
                  "TrustedTypes.html must neutralize javascript: URLs"

              let captured = probeTrustedTypesPolicy TrustedTypes.initPolicy
              Expect.equal captured[0] TrustedTypes.policyName "createPolicy uses fuaran-renderer policy name"

              Expect.isFalse
                  (captured[1].ToLowerInvariant().Contains "<script")
                  "createPolicy createHTML strips <script>"

              Expect.isFalse
                  (captured[1].ToLowerInvariant().Contains "onclick")
                  "createPolicy createHTML strips handlers"

              Expect.isFalse
                  (captured[1].ToLowerInvariant().Contains "javascript:")
                  "createPolicy createHTML strips javascript: URIs"

              Expect.isTrue (captured[1].Contains "<p>ok</p>") "createPolicy createHTML keeps safe markup"
              Expect.equal captured[2] "<p>safe</p>" "minted TrustedHTML carries sanitized markup"

          testCase "JsonBridge.jvalToJs filters __proto__, constructor, and prototype keys without polluting prototypes"
          <| fun () ->
              let payload =
                  JObj
                      [ "__proto__", JObj [ "polluted", JBool true ]
                        "constructor", JObj [ "prototype", JObj [ "polluted2", JBool true ] ]
                        "prototype", JStr "evil"
                        "safe", JStr "ok" ]

              let res = JsonBridge.jvalToJs payload

              Expect.isTrue (globalsUnpolluted ()) "Object.prototype and fresh objects remain unpolluted"

              Expect.isTrue
                  (hasPlainObjectProto res)
                  "result retains standard Object.prototype (not hijacked __proto__)"

              Expect.isFalse (hasOwnProp res "__proto__") "__proto__ must not be set as own property"
              Expect.isFalse (hasOwnProp res "constructor") "constructor must not be copied onto result"
              Expect.isFalse (hasOwnProp res "prototype") "prototype must not be copied onto result"
              Expect.isTrue (isPropUndefined res "polluted") "polluted key from __proto__ must not be observable"
              Expect.equal (unbox<string> (getProp res "safe")) "ok" "safe sibling property still bridges"

          testCase "JsonBridge.jsToJVal refuses circular JS objects with a cycle error"
          <| fun () ->
              let mutable threwCycle = false

              try
                  JsonBridge.jsToJVal (mkCyclicObject ()) |> ignore
              with ex ->
                  let msg = ex.Message.ToLowerInvariant()
                  threwCycle <- msg.Contains "cyclic" || msg.Contains "cycle"

              Expect.isTrue threwCycle "circular JS object must fail cleanly with a cycle guard error"

          testCase "JsonBridge.jsToJVal refuses circular JS arrays with a cycle error"
          <| fun () ->
              let mutable threwCycle = false

              try
                  JsonBridge.jsToJVal (mkCyclicArray ()) |> ignore
              with ex ->
                  let msg = ex.Message.ToLowerInvariant()
                  threwCycle <- msg.Contains "cyclic" || msg.Contains "cycle"

              Expect.isTrue threwCycle "circular JS array must fail cleanly with a cycle guard error"

          testCase "JsonBridge.jsToJVal enforces WireLimits.MaxJsonDepth on non-cyclic deep JS objects"
          <| fun () ->
              let atLimit = mkDeepObject WireLimits.MaxJsonDepth

              match JsonBridge.jsToJVal atLimit with
              | JObj [ ("child", _) ] -> ()
              | other -> failtest (sprintf "expected MaxJsonDepth nesting to succeed, got %A" other)

              let deepObj = mkDeepObject (WireLimits.MaxJsonDepth + 1)
              let mutable threwDepth = false

              try
                  JsonBridge.jsToJVal deepObj |> ignore
              with ex ->
                  let msg = ex.Message.ToLowerInvariant()
                  threwDepth <- msg.Contains "depth" || msg.Contains "maxjsondepth"

              Expect.isTrue threwDepth "deep JS object beyond MaxJsonDepth must fail with a depth guard error"

          testCase "JsonBridge.jsToJVal still converts valid non-cyclic shared DAG objects and bounded nesting"
          <| fun () ->
              let dag = JsonBridge.jsToJVal (mkSharedDagObject ())

              match dag with
              | JObj [ ("first", JObj [ ("x", JInt 42) ]); ("second", JObj [ ("x", JInt 42) ]) ] -> ()
              | other -> failtest (sprintf "expected shared DAG to bridge cleanly, got %A" other)

              let bounded = JsonBridge.jsToJVal (mkDeepObject 12)

              match bounded with
              | JObj [ ("child", _) ] -> ()
              | other -> failtest (sprintf "expected bounded object to bridge cleanly, got %A" other) ]
#endif
