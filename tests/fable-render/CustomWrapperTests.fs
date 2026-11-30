module FableRender.CustomWrapperTests

// ============================================================================
//  Phase 2885 — a `Custom` node's wrapper, on a mounted tree.
//
//  When a `Custom` node declares exposed ids, or renders past an ADVISORY hash
//  mismatch, the server renderer wraps the registered renderer's body in a
//  `div` carrying the wrapper class and the two data attributes. The client
//  renderer did not, so a page hydrating the server's markup met a structure
//  the client never produced. `RenderParity.customWrapperAttributes` now decides
//  the wrapper for both; the server's half is pinned in the server suite's
//  `SsrParityTests`, and this file is the client's half, which is only
//  observable on a mounted DOM (on .NET the client's elements do not build).
//
//  Each case reads the element the node's own wrapper holds and compares its
//  attributes, as a set of name/value pairs, with the shared definition. The
//  control is the case with neither declaration, which must stay unwrapped.
// ============================================================================

#if FABLE_COMPILER
open Fable.Core
open Feliz
open Fuaran.UI.Renderer.Feliz
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.Runtime
open FableRender.Dom
open FableRender.Expecto

/// An element's attributes as sorted (name, value) pairs.
[<Emit("Array.from($0.attributes).map(a => [a.name, a.value])")>]
let private attributePairs (element: Browser.Types.Element) : (string * string)[] = jsNative

/// An element's first element child, or null.
[<Emit("$0.firstElementChild")>]
let private firstElementChild (element: Browser.Types.Element) : Browser.Types.Element = jsNative

let private attributesOf (element: Browser.Types.Element) : (string * string) list =
    attributePairs element |> List.ofArray |> List.sort

/// The wrapper the shared definition decides, as the client emits it: `class`
/// is the document's spelling of React's `className`.
let private expected
    (moduleId: string)
    (componentId: string)
    (exposed: string list)
    (advisory: bool)
    : (string * string) list option =
    RenderParity.customWrapperAttributes moduleId componentId exposed advisory
    |> Option.map List.sort

let private hash (h: string) : ContentHash =
    { Algorithm = "SHA256"
      Hash = h
      Strictness = HashStrictness.AdvisoryWarning }

/// Render `node` into a fresh mounted root and hand `read` the element the
/// node's own wrapper (`data-fuaran-node-id`) holds first.
let private withBody (runtime: MutableRuntime) (node: Node<obj>) (read: Browser.Types.Element -> unit) : unit =
    let container = newContainer ()
    let root = createRoot container

    try
        let ctx =
            { Render.RenderContext.create BindingResolver.empty ignore node with
                Runtime = runtime }

        flushSync (fun () -> rootRender root (Render.render ctx node))

        let nodeWrapper =
            (unbox<Browser.Types.HTMLElement> container).querySelector (sprintf "[data-fuaran-node-id=\"%s\"]" node.Id)

        if isNull nodeWrapper then
            failtest (sprintf "no element carries the node address %s" node.Id)

        let first = firstElementChild nodeWrapper

        if isNull first then
            failtest (sprintf "the node wrapper of %s holds no element" node.Id)

        read first
    finally
        flushSync (fun () -> rootUnmount root)
        removeContainer container

let private reactRuntime (contentHash: ContentHash option) : MutableRuntime =
    let runtime = MutableRuntime()

    let render =
        fun (_: Map<string, JVal>) -> Html.span [ prop.className "gauge-face"; prop.text "gauge" ]

    match contentHash with
    | Some h -> runtime.Registry.RegisterReact("widgets", "gauge", render, h)
    | None -> runtime.Registry.RegisterReact("widgets", "gauge", render)

    runtime

let private gauge (id: string) (contentHash: ContentHash option) (exposed: string list) : Node<obj> =
    Fuaran.custom id "widgets" "gauge" Map.empty contentHash (exposed |> List.map NodeId)

let private dialMount: CustomDomMount =
    { Mount =
        fun element _ ->
            let face = Browser.Dom.document.createElement "span"
            face.className <- "dial-face"
            element.appendChild face |> ignore

            { Update = ignore
              Dispose = fun () -> element.removeChild face |> ignore }
      Fallback = fun _ -> "Loading" }

let private hasChild (selector: string) (element: Browser.Types.Element) : bool =
    not (isNull (element.querySelector selector))

let private wrapperTests =
    testList
        "Phase 2885 — a Custom node's wrapper agrees with the server's"
        [ testCase "declared exposed ids wrap the body in the shared wrapper"
          <| fun () ->
              withBody (reactRuntime None) (gauge "g1" None [ "needle"; "scale" ]) (fun body ->
                  Expect.equal
                      (Some(attributesOf body))
                      (expected "widgets" "gauge" [ "needle"; "scale" ] false)
                      "the wrapper's attributes are the shared definition's"

                  Expect.isTrue (hasChild ".gauge-face" body) "and the registered renderer's body is inside it")

          testCase "an advisory hash mismatch wraps the body with the advisory marker"
          <| fun () ->
              CustomHash.clearCustomHashFloorForTests ()

              try
                  CustomHash.installCustomHashFloor HashStrictness.AdvisoryWarning

                  withBody (reactRuntime (Some(hash "registered"))) (gauge "g2" (Some(hash "declared")) []) (fun body ->
                      Expect.equal
                          (Some(attributesOf body))
                          (expected "widgets" "gauge" [] true)
                          "the wrapper carries the advisory marker and no exposed ids"

                      Expect.isTrue (hasChild ".gauge-face" body) "the drifted renderer still renders, inside it")
              finally
                  CustomHash.clearCustomHashFloorForTests ()

          testCase "neither declaration: the body is the node's own child, unwrapped"
          <| fun () ->
              Expect.equal (expected "widgets" "gauge" [] false) None "the shared definition decides no wrapper"

              withBody (reactRuntime None) (gauge "g3" None []) (fun body ->
                  Expect.equal body.className "gauge-face" "the registered element sits directly in the node wrapper")

          testCase "a DOM mount with declared exposed ids is wrapped the same way"
          <| fun () ->
              let runtime = MutableRuntime()
              runtime.Registry.RegisterDomMount("widgets", "dial", dialMount)
              let node = Fuaran.custom "d1" "widgets" "dial" Map.empty None [ NodeId "dial-face" ]

              withBody runtime node (fun body ->
                  Expect.equal
                      (Some(attributesOf body))
                      (expected "widgets" "dial" [ "dial-face" ] false)
                      "the DOM-mount form takes the same wrapper"

                  Expect.isTrue (hasChild ".dial-face" body) "and the widget mounts inside it") ]

// ============================================================================
//  Phase 2897 — a `Custom` node's two failure routes, on a mounted tree.
//
//  An unregistered renderer and a strict content-hash refusal render no body.
//  The server emits a placeholder naming the node's module and component, and a
//  refusal element carrying the strict marker; the client emitted a bare
//  labelled `div` for both, so a page hydrating the server's markup threw it
//  away. `RenderParity` now plans both elements for both renderers; the
//  server's half is pinned in the server suite's `SsrParityTests`.
//
//  Each route is taken with and without an `OnError` slot. The slot is the
//  client's seam for a REFUSAL only: an unregistered renderer is the
//  placeholder whatever the node declares, as it is on the server.
// ============================================================================

/// The server's placeholder for an unregistered `widgets.gauge`, as sorted
/// attribute pairs, and its label.
let private placeholderGolden =
    [ "class", "fuaran-kind-custom-placeholder fuaran-custom-widgets-gauge"
      "data-fuaran-custom-component", "gauge"
      "data-fuaran-custom-module", "widgets" ],
    "[fuaran:custom widgets.gauge]"

/// The server's refusal element for a strict mismatch on `widgets.gauge`.
let private strictRefusalGolden =
    [ "class", "fuaran-custom-hash-mismatch fuaran-custom-widgets-gauge"
      "data-fuaran-custom-hash-mismatch", "strict" ],
    "[fuaran:custom widgets.gauge — content-hash mismatch]"

let private strict (h: string) : ContentHash =
    { Algorithm = "SHA256"
      Hash = h
      Strictness = HashStrictness.StrictReplay }

/// The node's `OnError` slot, which renders a node of its own in place of a
/// refused body.
let private withOnError (node: Node<obj>) : Node<obj> =
    node
    |> Node.onError (fun e -> Fuaran.markdown (node.Id + "-refused") ("refused: " + e.Message))

let private expectElement
    (golden: (string * string) list * string)
    (what: string)
    (element: Browser.Types.Element)
    : unit =
    let attrs, text = golden
    Expect.equal (attributesOf element) attrs (sprintf "the %s's attributes are the server's" what)
    Expect.equal element.textContent text "and so is its text"

let private failureRouteTests =
    testList
        "Phase 2897 — a Custom node's failure routes agree with the server's"
        [ testCase "the goldens are the shared plans, which the server emits"
          <| fun () ->
              let plan attrs text = List.sort attrs, text

              Expect.equal
                  (plan
                      (RenderParity.customPlaceholderAttributes "widgets" "gauge")
                      (RenderParity.customPlaceholderText "widgets" "gauge"))
                  placeholderGolden
                  "the placeholder plan"

              Expect.equal
                  (plan
                      (RenderParity.customStrictRefusalAttributes "widgets" "gauge")
                      (RenderParity.customStrictRefusalText
                          "widgets"
                          "gauge"
                          CustomHash.CustomHashOutcome.MismatchStrict))
                  strictRefusalGolden
                  "the refusal plan"

          testCase "an unregistered renderer renders the server's placeholder"
          <| fun () -> withBody (MutableRuntime()) (gauge "u1" None []) (expectElement placeholderGolden "placeholder")

          testCase "an unregistered renderer is the placeholder, not the OnError slot, whatever its node declares"
          <| fun () ->
              // A declared hash the empty registry cannot verify classifies as
              // `Unverifiable` under the shipped floor; only a REGISTERED body is
              // refused, so the slot is not reached.
              withBody
                  (MutableRuntime())
                  (withOnError (gauge "u2" (Some(strict "declared")) []))
                  (expectElement placeholderGolden "placeholder")

          testCase "a strict hash refusal renders the server's refusal element"
          <| fun () ->
              withBody (reactRuntime (Some(strict "registered"))) (gauge "s1" (Some(strict "declared")) []) (fun body ->
                  expectElement strictRefusalGolden "refusal element" body
                  Expect.isFalse (hasChild ".gauge-face" body) "and the refused renderer does not render")

          testCase "a strict hash refusal with an OnError slot renders the slot, the client's seam"
          <| fun () ->
              let node = withOnError (gauge "s2" (Some(strict "declared")) [])

              withBody (reactRuntime (Some(strict "registered"))) node (fun body ->
                  Expect.equal
                      (body.getAttribute "data-fuaran-node-id")
                      "s2-refused"
                      "the slot's node is the node wrapper's child"

                  Expect.isFalse
                      (body.hasAttribute "data-fuaran-custom-hash-mismatch")
                      "and no refusal element is emitted beside it") ]

// ============================================================================
//  Phase 2916 — the refusal names its reason, and the per-component class is
//  sanitised.
//
//  The refusal element's text named `StrictReplay` whatever refused the hash;
//  under the shipped `Enforced` floor it names a mismatch, or a hash the floor
//  cannot verify. The placeholder, wrapper and refusal plans built their
//  per-component class from raw ids, which `Css` requires sanitised: they now
//  sanitise as `Theme.kindClass` does, and the data attributes and texts keep
//  the raw ids. The goldens are the server's (`SsrParityTests.fs`, the Phase
//  2916 list), as sorted attribute pairs and the text.
// ============================================================================

/// The server's refusal element for a hash the floor cannot verify.
let private unverifiableRefusalGolden =
    [ "class", "fuaran-custom-hash-mismatch fuaran-custom-widgets-gauge"
      "data-fuaran-custom-hash-mismatch", "strict" ],
    "[fuaran:custom widgets.gauge — content hash unverifiable under the enforcing floor]"

/// The server's placeholder for an unregistered `widgets.Gauge Face`.
let private sanitisedPlaceholderGolden =
    [ "class", "fuaran-kind-custom-placeholder fuaran-custom-widgets-Gauge-Face"
      "data-fuaran-custom-component", "Gauge Face"
      "data-fuaran-custom-module", "widgets" ],
    "[fuaran:custom widgets.Gauge Face]"

/// The server's wrapper around `widgets.Gauge Face` declaring one exposed id.
let private sanitisedWrapperGolden =
    [ "class", "fuaran-custom-wrapper fuaran-custom-widgets-Gauge-Face"
      "data-fuaran-exposed-node-ids", "needle" ]

/// The server's refusal of a strict mismatch on `widgets.Gauge Face`.
let private sanitisedRefusalGolden =
    [ "class", "fuaran-custom-hash-mismatch fuaran-custom-widgets-Gauge-Face"
      "data-fuaran-custom-hash-mismatch", "strict" ],
    "[fuaran:custom widgets.Gauge Face — content-hash mismatch]"

let private faceRuntime (contentHash: ContentHash option) : MutableRuntime =
    let runtime = MutableRuntime()

    let render =
        fun (_: Map<string, JVal>) -> Html.span [ prop.className "gauge-face"; prop.text "gauge" ]

    match contentHash with
    | Some h -> runtime.Registry.RegisterReact("widgets", "Gauge Face", render, h)
    | None -> runtime.Registry.RegisterReact("widgets", "Gauge Face", render)

    runtime

let private face (id: string) (contentHash: ContentHash option) (exposed: string list) : Node<obj> =
    Fuaran.custom id "widgets" "Gauge Face" Map.empty contentHash (exposed |> List.map NodeId)

let private reasonAndClassTests =
    testList
        "Phase 2916 — a Custom refusal names its reason, and its class is sanitised, as the server's"
        [ testCase "the unverifiable golden is the shared plan, which the server emits"
          <| fun () ->
              Expect.equal
                  (List.sort (RenderParity.customStrictRefusalAttributes "widgets" "gauge"),
                   RenderParity.customStrictRefusalText "widgets" "gauge" CustomHash.CustomHashOutcome.Unverifiable)
                  unverifiableRefusalGolden
                  "the refusal plan, for a hash the floor cannot verify"

          testCase "a mismatch under the shipped Enforced floor: the refusal names a mismatch"
          <| fun () ->
              withBody (reactRuntime (Some(hash "registered"))) (gauge "r1" (Some(hash "declared")) []) (fun body ->
                  expectElement strictRefusalGolden "refusal element" body)

          testCase "a hash the enforcing floor cannot verify: the refusal names it"
          <| fun () ->
              withBody (reactRuntime None) (gauge "r2" (Some(hash "declared")) []) (fun body ->
                  expectElement unverifiableRefusalGolden "refusal element" body
                  Expect.isFalse (hasChild ".gauge-face" body) "and the refused renderer does not render")

          testCase "an id needing sanitising: the placeholder's class is sanitised, its attributes raw"
          <| fun () ->
              withBody (MutableRuntime()) (face "f1" None []) (expectElement sanitisedPlaceholderGolden "placeholder")

          testCase "an id needing sanitising: the wrapper's class is sanitised"
          <| fun () ->
              withBody (faceRuntime None) (face "f2" None [ "needle" ]) (fun body ->
                  Expect.equal (attributesOf body) sanitisedWrapperGolden "the wrapper's attributes are the server's")

          testCase "an id needing sanitising: the refusal's class is sanitised, its text raw"
          <| fun () ->
              withBody (faceRuntime (Some(strict "registered"))) (face "f3" (Some(strict "declared")) []) (fun body ->
                  expectElement sanitisedRefusalGolden "refusal element" body) ]

let tests =
    testList "Custom" [ wrapperTests; failureRouteTests; reasonAndClassTests ]
#endif
