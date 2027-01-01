module Fuaran.UI.Tests.I18n

// ============================================================================
//  `Binding.I18n` + `II18nResolver` resolution semantics.
//
//  Asserts:
//  - `Binding.I18n` default resolution (passthrough) returns the
//    `I18nUnresolved key` shape (NOT a `Resolved "[i18n:key]"` string —
//    the resolver does emit that placeholder, but the Resolution layer
//    detects the shape and surfaces it as `I18nUnresolved`).
//  - A custom `II18nResolver` returns real translations.
//  - `makeI18nResolver` (the map-backed convenience) handles `{argName}`
//    substitution + missing keys.
//  - I18n args (each a `Binding<obj>`) resolve before being handed to
//    the resolver — `Binding.Static (box 42)` becomes the arg `42`.
// ============================================================================

open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer

[<Tests>]
let tests =
    testList
        "Binding.I18n + II18nResolver"
        [ test "Binding.I18n resolves to I18nUnresolved under the default passthrough resolver" {
              let binding: Binding<string> = Binding.I18n("greeting.hello", Option.None)
              let resolution = BindingResolver.resolve BindingResolver.empty binding

              match resolution with
              | BindingResolver.I18nUnresolved key -> Expect.equal key "greeting.hello" "key preserved"
              | other -> failtestf "Expected I18nUnresolved, got %A" other
          }

          test "Binding.I18n resolves through a custom II18nResolver to the real translation" {
              let resolver =
                  { new II18nResolver with
                      member _.Resolve(key, _) =
                          match key with
                          | "greeting.hello" -> "Hello"
                          | other -> sprintf "[i18n:%s]" other }

              let sources =
                  { BindingResolver.empty with
                      I18nResolver = resolver }

              let binding: Binding<string> = Binding.I18n("greeting.hello", Option.None)
              let resolution = BindingResolver.resolve sources binding

              Expect.equal resolution (BindingResolver.Resolved "Hello") "Resolved to localised string"
          }

          test "Binding.I18n resolution misses surface as I18nUnresolved even with a custom resolver" {
              let resolver =
                  { new II18nResolver with
                      member _.Resolve(key, _) = sprintf "[i18n:%s]" key }

              let sources =
                  { BindingResolver.empty with
                      I18nResolver = resolver }

              let binding: Binding<string> = Binding.I18n("nonexistent.key", Option.None)
              let resolution = BindingResolver.resolve sources binding

              match resolution with
              | BindingResolver.I18nUnresolved key -> Expect.equal key "nonexistent.key" "key preserved"
              | other -> failtestf "Expected I18nUnresolved, got %A" other
          }

          test "makeI18nResolver consults the catalog map" {
              let catalog = Map.ofList [ "submit", "Submit"; "cancel", "Cancel" ]

              let sources =
                  { BindingResolver.empty with
                      I18nResolver = BindingResolver.makeI18nResolver catalog }

              let bindingSubmit: Binding<string> = Binding.I18n("submit", Option.None)
              let bindingMissing: Binding<string> = Binding.I18n("unknown", Option.None)

              Expect.equal
                  (BindingResolver.resolve sources bindingSubmit)
                  (BindingResolver.Resolved "Submit")
                  "Submit catalog entry resolves"

              match BindingResolver.resolve sources bindingMissing with
              | BindingResolver.I18nUnresolved key -> Expect.equal key "unknown" "missing key surfaces"
              | other -> failtestf "Expected I18nUnresolved, got %A" other
          }

          test "makeI18nResolver substitutes {argName} placeholders from args" {
              let catalog = Map.ofList [ "welcome", "Hello, {name}! You have {count} messages." ]

              let sources =
                  { BindingResolver.empty with
                      I18nResolver = BindingResolver.makeI18nResolver catalog }

              let args: Map<string, Binding<JVal>> =
                  Map.ofList
                      [ "name", Binding.Static(Some(JStr "Anna"))
                        "count", Binding.Static(Some(JInt 3)) ]

              let binding: Binding<string> = Binding.I18n("welcome", Some args)
              let resolution = BindingResolver.resolve sources binding

              Expect.equal
                  resolution
                  (BindingResolver.Resolved "Hello, Anna! You have 3 messages.")
                  "Both placeholders substituted"
          }

          test "I18n args resolve via the binding pipeline — Binding.State arg resolves to state value" {
              let catalog = Map.ofList [ "tab", "Tab {n}" ]

              let sources =
                  { BindingResolver.empty with
                      I18nResolver = BindingResolver.makeI18nResolver catalog
                      // The arg pipeline resolves `Binding<JVal>` since the swap, so
                      // the state slot carries the boxed `JVal` the arg reads.
                      State = Map.ofList [ "currentTab", box 7 |> Unchecked.nonNull ] }

              let args: Map<string, Binding<JVal>> =
                  Map.ofList [ "n", Binding.State("currentTab", Some(JInt 0)) ]

              let binding: Binding<string> = Binding.I18n("tab", Some args)
              let resolution = BindingResolver.resolve sources binding

              Expect.equal resolution (BindingResolver.Resolved "Tab 7") "State-bound arg resolves through the pipeline"
          }

          test "tryResolve returns None for I18nUnresolved" {
              let binding: Binding<string> = Binding.I18n("missing", Option.None)
              let result = BindingResolver.tryResolve BindingResolver.empty binding

              Expect.equal result Option.None "tryResolve folds I18nUnresolved to None"
          }

          test
              "makeI18nResolver formats ICU-subset plural with exact =N, zero/one/two/few/many/other, and # substitution" {
              let arg (v: 'a) : obj = box v |> Unchecked.nonNull

              let catalog =
                  Map.ofList
                      [ "items", "{count, plural, =0 {No items} one {# item} other {# items}}"
                        "full",
                        "{count, plural, =0 {Exact zero} zero {Zero cat} one {# one} two {# two} few {# few} many {# many} other {# other}}"
                        "zeroCat", "{count, plural, zero {Nothing here} one {# entry} other {# entries}}" ]

              let resolver = BindingResolver.makeI18nResolver catalog

              let run key (n: obj) =
                  resolver.Resolve(key, Some(Map.ofList [ "count", n ]))

              Expect.equal (run "items" (arg 0)) "No items" "exact =0 match"
              Expect.equal (run "items" (arg 1)) "1 item" "one match with #"
              Expect.equal (run "items" (arg 2)) "2 items" "fallback to other when two/few absent"
              Expect.equal (run "items" (arg 5)) "5 items" "fallback to other when many absent"
              Expect.equal (run "items" (arg 1.5)) "1.5 items" "fractional falls back to other"
              Expect.equal (run "items" (arg "3")) "3 items" "numeric string parses for plural"
              Expect.equal (run "items" (arg -1)) "-1 item" "negative 1 matches one via abs"

              Expect.equal (run "full" (arg 0)) "Exact zero" "=0 takes precedence over zero"
              Expect.equal (run "zeroCat" (arg 0)) "Nothing here" "zero category used when =0 absent"
              Expect.equal (run "full" (arg 1)) "1 one" "one category"
              Expect.equal (run "full" (arg 2)) "2 two" "two category"
              Expect.equal (run "full" (arg 3)) "3 few" "few category (3)"
              Expect.equal (run "full" (arg 4)) "4 few" "few category (4)"
              Expect.equal (run "full" (arg 5)) "5 many" "many category (5)"
              Expect.equal (run "full" (arg 12)) "12 many" "many category (12)"
              Expect.equal (run "full" (arg 2.5)) "2.5 other" "non-integer falls back to other"
              Expect.equal (resolver.Resolve("items", None)) " items" "missing arg falls back to other"
          }

          test "makeI18nResolver formats ICU-subset select and nested select/plural templates" {
              let arg (v: 'a) : obj = box v |> Unchecked.nonNull

              let catalog =
                  Map.ofList
                      [ "role", "{role, select, admin {Administrator} editor {Editor} other {Guest}}"
                        "nested",
                        "{gender, select, female {{count, plural, =0 {She has no files} one {She has # file for {name}} other {She has # files for {name}}}} other {{count, plural, one {They have # file for {name}} other {They have # files for {name}}}}}" ]

              let resolver = BindingResolver.makeI18nResolver catalog

              Expect.equal
                  (resolver.Resolve("role", Some(Map.ofList [ "role", arg "admin" ])))
                  "Administrator"
                  "select exact match admin"

              Expect.equal
                  (resolver.Resolve("role", Some(Map.ofList [ "role", arg "editor" ])))
                  "Editor"
                  "select exact match editor"

              Expect.equal
                  (resolver.Resolve("role", Some(Map.ofList [ "role", arg "viewer" ])))
                  "Guest"
                  "select other fallback"

              Expect.equal
                  (resolver.Resolve(
                      "nested",
                      Some(Map.ofList [ "gender", arg "female"; "count", arg 1; "name", arg "Anna" ])
                  ))
                  "She has 1 file for Anna"
                  "nested select + plural + flat placeholder"

              Expect.equal
                  (resolver.Resolve(
                      "nested",
                      Some(Map.ofList [ "gender", arg "female"; "count", arg 0; "name", arg "Anna" ])
                  ))
                  "She has no files"
                  "nested select + plural =0"

              Expect.equal
                  (resolver.Resolve(
                      "nested",
                      Some(Map.ofList [ "gender", arg "other"; "count", arg 4; "name", arg "Sam" ])
                  ))
                  "They have 4 files for Sam"
                  "nested select other + plural other"
          }

          test "formatI18nTemplate preserves apostrophes, unknown placeholders, literal #, and unmatched braces" {
              let arg (v: 'a) : obj = box v |> Unchecked.nonNull

              Expect.equal
                  (BindingResolver.formatI18nTemplate
                      "Don't delete {item} #1 (unmatched {open and {missing})"
                      (Some(Map.ofList [ "item", arg "report" ])))
                  "Don't delete report #1 (unmatched {open and {missing})"
                  "backward-compatible flat template handling"
          }

          test
              "pseudoLocalize and pseudoLocalizeRtl accent text, expand ~35%, wrap in markers, and preserve placeholders" {
              let plain = BindingResolver.pseudoLocalize "Save"
              Expect.equal plain "[\u0160\u00E5\u1E7D\u00E9 ~~ !]" "Save pseudo-localised byte-identically"

              let tmpl = BindingResolver.pseudoLocalize "Hello, {name}!"
              Expect.stringContains tmpl "{name}" "flat {name} placeholder preserved intact"
              Expect.isTrue (tmpl.StartsWith("[")) "leading [ marker"
              Expect.isTrue (tmpl.EndsWith(" !]")) "trailing !] marker"

              let pluralTmpl =
                  BindingResolver.pseudoLocalize "{count, plural, =0 {No items} one {# item} other {# items}}"

              Expect.stringContains pluralTmpl "{count, plural," "plural header preserved"
              Expect.stringContains pluralTmpl "=0 {" "=0 selector preserved"
              Expect.stringContains pluralTmpl "one {#" "one selector and # preserved"
              Expect.stringContains pluralTmpl "other {#" "other selector and # preserved"

              let longSentence = "Total revenue across all regions for the selected period"
              let expanded = BindingResolver.pseudoLocalize longSentence
              // Inner content (excluding "[ " / " !]" 4-char markers) expands by ~35% (56 -> 56 + 1 + 20 = 77).
              Expect.isGreaterThan expanded.Length (longSentence.Length + 18) "~35% expansion applied"

              let rtl = BindingResolver.pseudoLocalizeRtl "Save"
              Expect.equal rtl "\u2067[\u0160\u00E5\u1E7D\u00E9 ~~ !]\u2069" "RTL isolate wraps pseudo segment"
              Expect.isTrue (rtl.StartsWith("\u2067")) "starts with U+2067 RLI"
              Expect.isTrue (rtl.EndsWith("\u2069")) "ends with U+2069 PDI"
          }

          test
              "pseudoI18nResolver and pseudoRtlI18nResolver format args after preserving placeholders and surface misses" {
              let catalog =
                  Map.ofList
                      [ "save", "Save"
                        "welcome", "Hello, {name}!"
                        "items", "{count, plural, =0 {No items} one {# item} other {# items}}"
                        "role", "{role, select, admin {Admin panel} other {User view}}" ]

              let pseudoSources =
                  { BindingResolver.empty with
                      I18nResolver = BindingResolver.pseudoI18nResolver catalog }

              let rtlSources =
                  { BindingResolver.empty with
                      I18nResolver = BindingResolver.pseudoRtlI18nResolver catalog }

              let welcomeBinding: Binding<string> =
                  Binding.I18n("welcome", Some(Map.ofList [ "name", Binding.Static(Some(JStr "Anna")) ]))

              Expect.equal
                  (BindingResolver.resolve pseudoSources welcomeBinding)
                  (BindingResolver.Resolved "[\u0124\u00E9\u013C\u013C\u00F6, Anna! ~~~ !]")
                  "pseudoI18nResolver substitutes ungarbled arg into accented expanded template"

              Expect.equal
                  (BindingResolver.resolve rtlSources welcomeBinding)
                  (BindingResolver.Resolved "\u2067[\u0124\u00E9\u013C\u013C\u00F6, Anna! ~~~ !]\u2069")
                  "pseudoRtlI18nResolver wraps expanded resolved text in RTL directional isolates"

              let itemsOne: Binding<string> =
                  Binding.I18n("items", Some(Map.ofList [ "count", Binding.Static(Some(JInt 1)) ]))

              let itemsThree: Binding<string> =
                  Binding.I18n("items", Some(Map.ofList [ "count", Binding.Static(Some(JInt 3)) ]))

              Expect.equal
                  (BindingResolver.resolve pseudoSources itemsOne)
                  (BindingResolver.Resolved "[1 \u00EE\u0163\u00E9\u1E41 ~~~ !]")
                  "pseudoI18nResolver evaluates plural one branch"

              Expect.equal
                  (BindingResolver.resolve pseudoSources itemsThree)
                  (BindingResolver.Resolved "[3 \u00EE\u0163\u00E9\u1E41\u0161 ~~~ !]")
                  "pseudoI18nResolver evaluates plural other branch"

              let roleAdmin: Binding<string> =
                  Binding.I18n("role", Some(Map.ofList [ "role", Binding.Static(Some(JStr "admin")) ]))

              Expect.equal
                  (BindingResolver.resolve pseudoSources roleAdmin)
                  (BindingResolver.Resolved "[\u00C5\u00F0\u1E41\u00EE\u00F1 \u00FE\u00E5\u00F1\u00E9\u013C ~~~~ !]")
                  "pseudoI18nResolver evaluates select branch"

              let missing: Binding<string> = Binding.I18n("does.not.exist", None)

              match BindingResolver.resolve pseudoSources missing with
              | BindingResolver.I18nUnresolved key -> Expect.equal key "does.not.exist" "missing key stays unresolved"
              | other -> failtestf "Expected I18nUnresolved, got %A" other
          }

          test "resolveTextSource supports plural/select and matches pseudoI18nResolver over pseudo-localised catalogs" {
              let catalog =
                  Map.ofList
                      [ "items", "{count, plural, =0 {No items} one {# item} other {# items}}"
                        "welcome", "Hello, {name}!" ]

              let sources =
                  { BindingResolver.empty with
                      I18n = catalog }

              let text =
                  TextSource.I18n("items", Map.ofList [ "count", Binding.Static(Some(JInt 1)) ])

              Expect.equal (BindingResolver.resolveTextSource sources text) "1 item" "TextSource.I18n plural"

              let pseudoCat = catalog |> Map.map (fun _ t -> BindingResolver.pseudoLocalize t)

              let pseudoTextSources =
                  { BindingResolver.empty with
                      I18n = pseudoCat }

              let viaText =
                  BindingResolver.resolveTextSource
                      pseudoTextSources
                      (TextSource.I18n("welcome", Map.ofList [ "name", Binding.Static(Some(JStr "Anna")) ]))

              let viaResolver =
                  (BindingResolver.pseudoI18nResolver catalog)
                      .Resolve("welcome", Some(Map.ofList [ "name", box "Anna" |> Unchecked.nonNull ]))

              Expect.equal viaText viaResolver "TextSource.I18n and pseudoI18nResolver agree byte-for-byte"
          } ]
