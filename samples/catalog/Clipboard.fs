module Fuaran.Samples.Catalog.Clipboard

// ============================================================================
//  Catalog page exercising `Action.WriteToClipboard`.
//
//  Shape: a single Fuaran.button whose `OnClick = Action.WriteToClipboard
//  "Hello from Fuaran"`. The renderer routes through `BrowserRuntime`'s
//  `IFuaranRuntime.WriteToClipboard` impl (navigator.clipboard.writeText
//  with an execCommand("copy") fallback). The mirror panel below the
//  button surfaces the last copied payload echoed back from a parallel
//  `Action.Dispatch` so the Playwright spec can assert the click fired
//  even when the clipboard-permission UX blocks the actual write
//  (headless Chromium grants the clipboard permission by default; this
//  fallback only matters on locked-down CI environments).
//
//  Mounted at `?clipboard=1`. The page intentionally uses the most
//  conservative shape — no form, no Local binding — so the Action.*
//  forward-coupling is the only thing being exercised.
// ============================================================================

open Feliz
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.Feliz

// ─── Model ─────────────────────────────────────────────────────────────────

type Model =
    { LastCopied: string option
      CopyCount: int }

type Msg = CopiedSentinel of string

let init () : Model = { LastCopied = None; CopyCount = 0 }

let update (msg: Msg) (model: Model) : Model =
    match msg with
    | CopiedSentinel text ->
        { model with
            LastCopied = Some text
            CopyCount = model.CopyCount + 1 }

// ─── View ──────────────────────────────────────────────────────────────────

let private clipboardPayload = "Hello from Fuaran"

let private copyButton: Node<Msg> =
    Fuaran.primaryButton
        "copy-button"
        { Defaults.button<Msg> with
            Label = TextSource.Literal "Copy 'Hello from Fuaran'"
            OnClick =
                Some(
                    Action.Chain
                        // Phase 1126 — the payload is a `TextSource`; a literal
                        // string wraps in `TextSource.Literal`.
                        [ Action.WriteToClipboard(TextSource.Literal clipboardPayload)
                          Action.dispatch (CopiedSentinel clipboardPayload) ]
                ) }

let view (model: Model) (dispatch: Msg -> unit) : ReactElement =
    let render =
        SampleContext.render (BrowserRuntime.create ()) BindingResolver.empty dispatch

    React.Fragment
        [ Render.themeStyleElement Defaults.theme |> Rendered.toReact
          Html.div
              [ prop.id "clipboard-page"
                prop.className "catalog-clipboard"
                prop.style [ style.padding 24; style.maxWidth 720 ]
                prop.children
                    [ Html.h1 [ prop.text "Clipboard" ]
                      Html.p
                          [ prop.text
                                "A single Fuaran.button whose OnClick dispatches Action.WriteToClipboard. The browser runtime wires navigator.clipboard.writeText; the mirror below confirms the dispatch chain fired." ]
                      Html.section [ prop.style [ style.marginTop 16 ]; prop.children [ render copyButton ] ]
                      Html.section
                          [ prop.style [ style.marginTop 24; style.padding 12 ]
                            prop.children
                                [ Html.h2 [ prop.text "Mirror panel (dispatch-chain echo)" ]
                                  Html.dl
                                      [ prop.style [ style.fontFamily "monospace" ]
                                        prop.children
                                            [ Html.dt [ prop.text "Last copied payload" ]
                                              Html.dd
                                                  [ prop.testId "model-last-copied"
                                                    prop.text (model.LastCopied |> Option.defaultValue "<none>") ]
                                              Html.dt [ prop.text "Click count" ]
                                              Html.dd
                                                  [ prop.testId "model-copy-count"; prop.text (string model.CopyCount) ] ] ] ] ] ] ] ]
