module Fuaran.UI.Renderer.Server.Tests.ElementPlanServerTests

// ============================================================================
//  Phase 2108 — one per-kind element plan, emitted by both renderers.
//
//  The server half. The client renderer's Feliz element is opaque on .NET, so
//  the two tiers cannot be diffed byte for byte here; what makes them agree is
//  that both emit the SAME plan from `Fuaran.UI.Renderer.ElementPlan`. These
//  fixtures pin (1) that the server's HTML is exactly the plan it was given —
//  the wrapper's bytes, attribute order included — and (2) every place the
//  two tiers used to disagree and now emit one behaviour. The client half,
//  which asserts the plan VALUES each tier emits, is
//  `Fuaran.UI.Tests/ElementPlanTests.fs`.
// ============================================================================

open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.Server

let private contains (needle: string) (haystack: string) =
    haystack.Contains(needle, System.StringComparison.Ordinal)

let private md (id: string) (text: string) : Node<obj> = Fuaran.markdown id text

let private throwingRegistry =
    Registry.empty
    |> Registry.register "host" "widget" (fun _ -> failwith "host renderer exploded")

let private throwingCustom (id: string) : Node<obj> =
    Fuaran.custom id "host" "widget" Map.empty Option.None []

[<Tests>]
let tests =
    testList
        "Phase 2108 — the server emits the shared element plan"
        [ testList
              "stage 1 — the per-node wrapper"
              [ test "the wrapper's bytes are the plan's: id, node id, class, routed attributes, body, hint" {
                    let node =
                        { md "n" "body" with
                            Tooltip = Some(TextSource.Literal "the hint")
                            ExtraAttributes = Some(Map.ofList [ "data-test", "x" ]) }

                    let routing = ElementPlan.NodePlan.route BindingResolver.empty node
                    let html = Render.renderStatic node

                    let expectedOpen =
                        sprintf
                            "<div id=\"n\" data-fuaran-node-id=\"n\" class=\"%s\"%s>"
                            routing.ClassName
                            (routing.WrapperAttrs
                             |> List.map (fun (k, v) -> sprintf " %s=\"%s\"" k v)
                             |> String.concat "")

                    Expect.stringStarts html expectedOpen "the wrapper opens exactly as the plan routes it"

                    Expect.stringEnds
                        html
                        (sprintf
                            "<span id=\"%s\" class=\"fuaran-tooltip\" role=\"tooltip\">the hint</span></div>"
                            (Accessibility.tooltipHintId "n"))
                        "the hint is the body's last sibling inside the wrapper"
                }

                test "a blank hint emits nothing, on both tiers' shared rule" {
                    let node =
                        { md "n" "body" with
                            Tooltip = Some(TextSource.Literal "   ") }

                    Expect.isNone (ElementPlan.NodePlan.route BindingResolver.empty node).TooltipText "no hint"
                    Expect.isFalse (contains "fuaran-tooltip" (Render.renderStatic node)) "no hint element"
                }

                test "the island marker rides the boundary, never the node's own wrapper" {
                    let html = Render.renderStatic (Fuaran.UI.Node.asIsland "isl" (md "n" "body"))

                    Expect.stringStarts
                        html
                        "<div class=\"fuaran-island\" data-fuaran-island=\"isl\"><div id=\"n\""
                        "the boundary wraps the node"

                    Expect.equal
                        (html.Split("data-fuaran-island").Length - 1)
                        1
                        "the marker is written once, on the boundary"
                }

                test "a node that throws renders the shared fallback plan inside its wrapper" {
                    let html =
                        Render.renderWith
                            throwingRegistry
                            BindingResolver.empty
                            (Fuaran.dashboard
                                "page"
                                { Defaults.dashboard<obj> with
                                    Children = [ throwingCustom "w" ] })

                    let kindName = "Custom.host.widget"

                    Expect.isTrue
                        (contains
                            (sprintf
                                "data-fuaran-render-correlation=\"%s\""
                                (RenderParity.renderFailureCorrelationId "w" kindName))
                            html)
                        "the per-node guard stamps the failure's own correlation id"
                } ]

          testList
              "stage 2 — parity fixes: the server now emits what the client always did"
              [ test "(a) a dismissable callout carries its (inert) dismiss button" {
                    let html =
                        Render.renderStatic (
                            Fuaran.callout
                                "c"
                                { Defaults.callout with
                                    Body = TextSource.Literal "body"
                                    Dismissable = true }
                        )

                    Expect.stringContains
                        html
                        "<button class=\"fuaran-callout-dismiss\" aria-label=\"Dismiss\">×</button>"
                        "the dismiss button"
                }

                test "(b) a progress caveat renders" {
                    let html =
                        Render.renderStatic (
                            Fuaran.progress
                                "p"
                                { Defaults.progress with
                                    Fraction = Binding.Static(Some 0.5)
                                    Caveat = Some(TextSource.Literal "estimate") }
                        )

                    Expect.stringContains html "<div class=\"fuaran-progress-caveat\">estimate</div>" "the caveat"
                }

                test "(c) a label-value row nests its label and help in the label block" {
                    let html =
                        Render.renderStatic (
                            Fuaran.labelValueRow
                                "r"
                                { Defaults.labelValueRow with
                                    Label = TextSource.Literal "Margin"
                                    Help = Some(TextSource.Literal "gross")
                                    Value = Binding.Static(Some 2.0) }
                        )

                    Expect.stringContains
                        html
                        "<div class=\"fuaran-label-value-row-label-block\"><span class=\"fuaran-label-value-row-label\">Margin</span><span class=\"fuaran-label-value-row-help\">gross</span></div>"
                        "the label block"
                }

                test "(d) an errored value renders the node's OnError slot, with the client's correlation id" {
                    let erroring: Binding<float> = Binding.Computed(fun _ -> failwith "value exploded")

                    let onError (e: ErrorPayload) : Node<obj> =
                        md "err" ("VALUE-ERROR " + e.CorrelationId)

                    let withError (node: Node<obj>) =
                        { node with
                            State =
                                Some
                                    { Defaults.stateBehaviour<obj> with
                                        OnError = Some onError } }

                    for node in
                        [ Fuaran.metric
                              "k"
                              { Defaults.metric with
                                  Value = erroring }
                          Fuaran.progress
                              "k"
                              { Defaults.progress with
                                  Fraction = erroring }
                          Fuaran.labelValueRow
                              "k"
                              { Defaults.labelValueRow with
                                  Value = erroring } ] do
                        let html = Render.renderStatic (withError node)

                        Expect.stringContains
                            html
                            ("VALUE-ERROR " + Ids.deterministicCorrelationId "k")
                            (sprintf "%s renders its OnError slot" (RenderParity.nodeKindName node.Kind))
                } ]

          testList
              "Phase 3180 — SSR emissions for G4 Password, G6 KeyBindings, G7 FollowEnd, G8 Slider"
              [ test "Password emits type=password with autocomplete=off and spellcheck=false" {
                    let html =
                        Render.renderStatic (
                            Fuaran.form
                                "f-pw"
                                { Defaults.form with
                                    Fields =
                                        [ { Defaults.formField with
                                              Id = "pw"
                                              Label = TextSource.Literal "Secret"
                                              Kind =
                                                  FormFieldKind.Text(
                                                      Some(FieldValue.ofText (Binding.Static(Some "abc"))),
                                                      None
                                                  )
                                              Rule =
                                                  Some
                                                      { MinLength = None
                                                        MaxLength = None
                                                        Pattern = None
                                                        Format = Some TextFormat.Password
                                                        Compare = None
                                                        Message = None } } ] }
                        )

                    Expect.stringContains html "type=\"password\"" "emits password type"
                    Expect.stringContains html "autocomplete=\"off\"" "disables autocomplete"
                    Expect.stringContains html "spellcheck=\"false\"" "disables spellcheck"
                }

                test "Box with KeyBindings emits tabindex and data attribute while empty omits both" {
                    let withKeys =
                        Render.renderStatic (
                            Fuaran.section "b-keys" [ md "m" "x" ]
                            |> Fuaran.withKeyBindings
                                [ { Key = BoxKey.ArrowUp
                                    Action = Action.Notify("up", Fuaran.Core.JBool true) }
                                  { Key = BoxKey.Escape
                                    Action = Action.Chain [] } ]
                        )

                    let noKeys = Render.renderStatic (Fuaran.section "b-plain" [ md "m" "x" ])
                    Expect.stringContains withKeys "tabindex=\"0\"" "emits tabindex=0"
                    Expect.stringContains withKeys "data-fuaran-key-bindings=\"ArrowUp,Escape\"" "emits key names"
                    Expect.isFalse (contains "tabindex=" noKeys) "empty keyBindings omits tabindex"
                    Expect.isFalse (contains "data-fuaran-key-bindings" noKeys) "empty keyBindings omits marker"
                }

                test "ScrollArea FollowEnd=true emits data attribute and false omits it" {
                    let on =
                        Render.renderStatic (
                            Fuaran.scrollArea
                                "sa-on"
                                { Defaults.scrollArea with
                                    Children = [ md "m" "line" ]
                                    FollowEnd = true }
                        )

                    let off =
                        Render.renderStatic (
                            Fuaran.scrollArea
                                "sa-off"
                                { Defaults.scrollArea with
                                    Children = [ md "m" "line" ] }
                        )

                    Expect.stringContains on "data-fuaran-follow-end=\"true\"" "emits follow-end attr"
                    Expect.isFalse (contains "data-fuaran-follow-end" off) "FollowEnd=false omits attr"
                }

                test "Slider emits range input, clamped value, aria-*, and unit attributes" {
                    let html =
                        Render.renderStatic (
                            Fuaran.form
                                "f-sl"
                                { Defaults.form with
                                    Fields =
                                        [ { Defaults.formField with
                                              Id = "vol"
                                              Label = TextSource.Literal "Volume"
                                              Kind =
                                                  FormFieldKind.sliderDeclarative
                                                      (Binding.Static(Some 140.0))
                                                      0.0
                                                      100.0
                                                      (Some 5.0)
                                                      (Some "%") } ] }
                        )

                    Expect.stringContains html "class=\"fuaran-field-slider\"" "slider class emitted"
                    Expect.stringContains html "type=\"range\"" "range input type emitted"
                    Expect.stringContains html "value=\"100\"" "clamped value emitted"
                    Expect.stringContains html "aria-valuemin=\"0\"" "aria-valuemin emitted"
                    Expect.stringContains html "aria-valuemax=\"100\"" "aria-valuemax emitted"
                    Expect.stringContains html "aria-valuenow=\"100\"" "aria-valuenow emitted"
                    Expect.stringContains html "aria-valuetext=\"100 %\"" "aria-valuetext with unit emitted"
                    Expect.stringContains html "data-fuaran-slider-unit=\"%\"" "data-fuaran-slider-unit emitted"
                } ] ]
