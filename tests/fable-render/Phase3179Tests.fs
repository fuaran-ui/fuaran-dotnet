module FableRender.Phase3179Tests

// ============================================================================
//  Phase 3179 (D80) — Fable client render parity for inline-doc `Embed`
//  (`srcDoc`) and container-scoped `Box.ThemeScope` on a mounted DOM.
// ============================================================================

#if FABLE_COMPILER
open Fable.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open FableRender.Dom
open FableRender.Expecto

[<Emit("$0.querySelector($1)")>]
let private querySelector (root: obj) (selector: string) : obj = jsNative

[<Emit("($0 != null && $0.hasAttribute($1))")>]
let private hasAttribute (el: obj) (name: string) : bool = jsNative

[<Emit("($0 != null ? $0.getAttribute($1) : null)")>]
let private getAttribute (el: obj) (name: string) : string = jsNative

[<Emit("($0 != null && $0.style != null ? $0.style.getPropertyValue($1) : '')")>]
let private styleProp (el: obj) (name: string) : string = jsNative

let private renderFresh (node: Node<obj>) : RenderedElement =
    Render.render (Render.RenderContext.create BindingResolver.empty ignore node) node

let private mountAndCheck (node: Node<obj>) (check: obj -> unit) : unit =
    let container = newContainer ()
    let root = createRoot container

    try
        flushSync (fun () -> rootRender root (renderFresh node))
        check container
    finally
        flushSync (fun () -> rootUnmount root)
        removeContainer container

let tests: Test =
    testList
        "Phase 3179 (D80)"
        [ testCase "Fuaran.embedHtml renders strictly sandboxed iframe with no src or allow"
          <| fun () ->
              let baseEmbed = Fuaran.embedHtml "e1" "<p>Hi</p><script>bad()</script>" "Doc"

              let raw =
                  match baseEmbed.Kind with
                  | NodeKind.Embed spec ->
                      { baseEmbed with
                          Kind =
                              NodeKind.Embed
                                  { spec with
                                      Permissions =
                                          [ EmbedPermission.AllowScripts
                                            EmbedPermission.AllowSameOrigin
                                            EmbedPermission.AllowFullscreen ] } }
                  | _ -> failtest "expected Embed"

              mountAndCheck raw (fun container ->
                  let iframe = querySelector container "iframe.fuaran-embed"
                  Expect.isTrue (not (isNull iframe)) "rendered iframe must be mounted"
                  Expect.equal (getAttribute iframe "sandbox") "" "inline-doc Embed must force sandbox=\"\""
                  Expect.isFalse (hasAttribute iframe "src") "inline-doc Embed must omit src"
                  Expect.isFalse (hasAttribute iframe "allow") "inline-doc Embed must omit allow"
                  let srcdoc = getAttribute iframe "srcdoc"
                  Expect.isTrue (srcdoc.Contains("<p>Hi</p>")) "safe HTML body survives"
                  Expect.isFalse (srcdoc.Contains("<script")) "defence-in-depth scrubs scripts")

          testCase "Fuaran.withThemeScope scopes custom properties onto outer Box container without leaking"
          <| fun () ->
              let tree =
                  Fuaran.dashboard
                      "root"
                      { Defaults.dashboard with
                          Children =
                              [ Fuaran.withThemeScope
                                    [ "--fuaran-accent", "#1d4ed8"; "--fuaran-surface-region", "#f8fafc" ]
                                    (Fuaran.card
                                        "card-1"
                                        { Defaults.card with
                                            Heading = Some(TextSource.Literal "Scoped")
                                            Children = [ Fuaran.markdown "m1" "Body" ] })
                                Fuaran.markdown "sibling" "Outside" ] }

              mountAndCheck tree (fun container ->
                  let sectionEl =
                      querySelector container "[data-fuaran-node-id='card-1'] section.fuaran-box-section"

                  let siblingEl = querySelector container "[data-fuaran-node-id='sibling']"
                  Expect.isTrue (not (isNull sectionEl)) "headed card mounts as section"
                  Expect.equal (styleProp sectionEl "--fuaran-accent") "#1d4ed8" "outer landmark carries accent var"

                  Expect.equal
                      (styleProp sectionEl "--fuaran-surface-region")
                      "#f8fafc"
                      "outer landmark carries surface-region var"

                  Expect.equal (styleProp siblingEl "--fuaran-accent") "" "sibling outside Box does not receive token")

          testCase "unvalidated invalid Box.ThemeScope emits data-fuaran-css-refused=themeScope and drops bad key"
          <| fun () ->
              let baseBox = Fuaran.box "bad-scope" Defaults.box

              let tampered =
                  match baseBox.Kind with
                  | NodeKind.Box s ->
                      { baseBox with
                          Kind =
                              NodeKind.Box
                                  { s with
                                      ThemeScope = Some(Map.ofList [ "--evil", "red"; "--fuaran-ok", "#0f766e" ]) } }
                  | _ -> failtest "expected Box"

              mountAndCheck tampered (fun container ->
                  let boxEl = querySelector container ".fuaran-box-group"
                  Expect.isTrue (not (isNull boxEl)) "group box mounts"
                  Expect.equal (getAttribute boxEl "data-fuaran-css-refused") "themeScope" "refusal marker emitted"
                  Expect.equal (styleProp boxEl "--evil") "" "disallowed property dropped"
                  Expect.equal (styleProp boxEl "--fuaran-ok") "#0f766e" "valid property survives") ]
#endif
