module Fuaran.UI.Renderer.Web.Tests.RendererWebTests

open System
open System.Text
open Expecto
open Fuaran.UI.Renderer.Web

// ============================================================================
//  Phase 577 — the embedded browser renderer for .NET hosts.
//
//  Two of these tests are load-bearing and the rest pin shapes.
//
//   * "the embedded assets are present and describe themselves" is the one that
//     fails when the package is packaged wrong. Every other assertion here
//     passes on an assembly carrying no assets at all, because they exercise
//     pure functions.
//
//   * "the sidecar the sync script writes round-trips" is what keeps TWO
//     writers of one format honest. `scripts/sync-renderer-web.ps1` generates
//     the fingerprint; `Fingerprint.parse` reads it. Neither can see the other,
//     so the committed artefact is the only place they meet.
// ============================================================================

/// The vocabulary fingerprint this build's renderer emits — the authoring half
/// of the drift comparison. Read from the shipped constant rather than
/// duplicated, so a renderer change moves this test's input with it.
let private authoringVocabulary = Fuaran.UI.Renderer.Theme.vocabularyFingerprint

let private sampleFingerprint =
    { Fingerprint.RendererPackage = "@fuaran-ui/renderer"
      Fingerprint.RendererVersion = "0.17.0"
      Fingerprint.BundleVersion = "0.1.0"
      Fingerprint.WireProfile = Fingerprint.AuthoringWireProfile
      Fingerprint.VocabularyFingerprint = authoringVocabulary
      Fingerprint.BundleSha256 = "0F875A5B43D328AC29531C1CC23EB8ECA120E588464B0C947E87790C5E4836BB" }

[<Tests>]
let tests =
    testList
        "Fuaran.UI.Renderer.Web"
        [ // ── The assets ────────────────────────────────────────────────

          test "the embedded assets are present and describe themselves" {
              // The packaging assertion. If the .fsproj stops embedding one of
              // the three, this is where it surfaces — at build time in this
              // repo, rather than as a 404 in a consumer's browser.
              for asset in Assets.all do
                  let bytes = Assets.read asset
                  Expect.isGreaterThan bytes.Length 0 (sprintf "%s is embedded and non-empty" asset.Path)

              let script = Assets.read Assets.rendererScript |> Encoding.UTF8.GetString

              Expect.stringContains
                  script
                  "FuaranRenderer"
                  "the bundle defines the global the mount snippet calls — an embedded file that is not the renderer would pass a size check"

              let css = Assets.read Assets.referenceStylesheet |> Encoding.UTF8.GetString

              Expect.stringContains
                  css
                  Fuaran.UI.Renderer.Theme.vocabularyFingerprintMarker
                  "the embedded stylesheet is the stamped canonical sheet, not some other CSS"
          }

          test "the embedded fingerprint parses and agrees with this build" {
              match Assets.fingerprint () with
              | Error message -> failtestf "the sidecar did not parse: %s" message
              | Ok fp ->
                  Expect.equal fp.RendererPackage "@fuaran-ui/renderer" "the package the bundle came from"

                  // The runtime half of the drift guard, run against the real
                  // committed artefact. The build-time half is
                  // `Build.fsproj -- RendererWebCheck`; this is the same
                  // question asked of the assembly rather than of the repo.
                  Expect.isEmpty
                      (Fingerprint.check authoringVocabulary fp)
                      "the embedded assets agree with this build's authoring surface"
          }

          test "the fingerprint records the bytes it sits beside" {
              // A hand-replaced bundle is the one drift no version comparison
              // catches, so the digest is checked rather than merely carried.
              match Assets.fingerprint () with
              | Error message -> failtestf "the sidecar did not parse: %s" message
              | Ok fp ->
                  let actual =
                      Convert.ToHexString(Security.Cryptography.SHA256.HashData(Assets.read Assets.rendererScript))

                  Expect.equal fp.BundleSha256 actual "the recorded digest is of the embedded bundle"
          }

          test "the fingerprint is served uncached; the assets are fingerprinted" {
              // `Immutable` now means "also served at a content-hashed path,
              // cached immutably there" (Phase 1929); the plain paths revalidate.
              Expect.isTrue Assets.rendererScript.Immutable "the bundle has a content-hashed path"
              Expect.isTrue Assets.referenceStylesheet.Immutable "so does the stylesheet"

              Expect.isFalse
                  Assets.fingerprintDocument.Immutable
                  "the fingerprint is the drift ORACLE — a proxy answering it from last year answers about last year"
          }

          // ── The fingerprint contract ──────────────────────────────────

          test "the sidecar the sync script writes round-trips" {
              // Not a round trip through `toJson` alone, which would only prove
              // this module agrees with itself. The input is the COMMITTED
              // artefact the PowerShell generator wrote, and the assertion is
              // that re-emitting it from the parsed record reproduces it byte
              // for byte — which is what pins the two writers together.
              let onDisk = Assets.read Assets.fingerprintDocument |> Encoding.UTF8.GetString

              match Fingerprint.parse onDisk with
              | Error message -> failtestf "the generator's output did not parse: %s" message
              | Ok fp ->
                  Expect.equal
                      (Fingerprint.toJson fp)
                      (onDisk.Replace("\r\n", "\n"))
                      "the F# writer reproduces the PowerShell writer's bytes — two writers of one format, held together by the committed artefact"
          }

          test "a missing field is refused, naming the field" {
              let truncated =
                  """{ "rendererPackage": "@fuaran-ui/renderer", "rendererVersion": "0.17.0" }"""

              match Fingerprint.parse truncated with
              | Ok _ -> failtest "Expected a refusal — a half-parsed fingerprint is worse than none"
              | Error message -> Expect.stringContains message "bundleVersion" "names the first field it could not find"
          }

          test "a wire-profile mismatch is reported, and names the repair" {
              let drifted =
                  { sampleFingerprint with
                      Fingerprint.WireProfile = "2" }

              match Fingerprint.check authoringVocabulary drifted with
              | [ Fingerprint.WireProfileMismatch(embedded, authoring) ] ->
                  Expect.equal embedded "2" "what the bundle decodes"
                  Expect.equal authoring Fingerprint.AuthoringWireProfile "what this package emits"

                  Expect.stringContains
                      (Fingerprint.describe (Fingerprint.WireProfileMismatch(embedded, authoring)))
                      "sync-renderer-web"
                      "the message names the command that repairs it"
              | other -> failtestf "Expected one WireProfileMismatch, got %A" other
          }

          test "a vocabulary mismatch is reported separately from a profile one" {
              // Both at once, because two disagreements are two facts and
              // collapsing them to a boolean is how a consumer repairs the
              // wrong one.
              let drifted =
                  { sampleFingerprint with
                      Fingerprint.WireProfile = "2"
                      Fingerprint.VocabularyFingerprint = "fv1:0000000000000000" }

              let mismatches = Fingerprint.check authoringVocabulary drifted
              Expect.equal (List.length mismatches) 2 "two independent axes, two findings"
          }

          // ── The snippet ───────────────────────────────────────────────

          test "the asset tags point at the mounted prefix" {
              let tags = Snippet.assetTags "/assets/fuaran"

              Expect.stringContains
                  tags
                  ("/assets/fuaran/" + Assets.versionedPath Assets.referenceStylesheet)
                  "the stylesheet"

              Expect.stringContains tags ("/assets/fuaran/" + Assets.versionedPath Assets.rendererScript) "the bundle"
          }

          test "a trailing slash on the prefix does not double up" {
              Expect.stringContains
                  (Snippet.scriptTag "/_fuaran/")
                  ("\"/_fuaran/" + Assets.versionedPath Assets.rendererScript + "\"")
                  "one slash, not two — a host that types the prefix the other way gets working URLs"
          }

          test "the tree JSON cannot close the script element" {
              // The injection that matters here. A `</script` anywhere in the
              // payload — inside a string literal is enough — ends the element
              // for the HTML tokenizer, and the rest of the tree lands in the
              // document as markup.
              let hostile = """{"id":"root","text":"</script><img src=x onerror=alert(1)>"}"""

              let html = Snippet.mount Snippet.defaults authoringVocabulary hostile

              Expect.isFalse (html.Contains "</script><img") "the payload did not close the element"
              Expect.stringContains html "\\u003c/script\\u003e" "it was escaped instead"
          }

          test "the escaped JSON is still the same JSON" {
              // The escape must be value-preserving: `\u003c` and `<` parse to
              // the same character, so the browser decodes exactly the tree the
              // host encoded. An escape that changed the value would be a
              // second wire format hiding in a helper.
              let json = """{"id":"a<b>c&d"}"""
              let html = Snippet.mount Snippet.defaults authoringVocabulary json

              let payload =
                  let openTag = html.IndexOf("-tree\">", StringComparison.Ordinal) + 7
                  let closeTag = html.IndexOf("</script>", openTag, StringComparison.Ordinal)
                  html.Substring(openTag, closeTag - openTag)

              Expect.notEqual payload json "it was escaped"

              Expect.equal
                  (payload.Replace("\\u003c", "<").Replace("\\u003e", ">").Replace("\\u0026", "&"))
                  json
                  "and unescaping recovers the original bytes"
          }

          test "the mount wires onNotify and leaves dispatch alone" {
              let html =
                  Snippet.mount
                      { Snippet.defaults with
                          Snippet.NotifyEndpoint = Some "/api/fuaran/notify" }
                      authoringVocabulary
                      """{"id":"root"}"""

              Expect.stringContains html "onNotify" "the wire-representable signal is wired"
              Expect.stringContains html "/api/fuaran/notify" "to the endpoint the host named"

              // `dispatch` receives the "<closure>" sentinel, never a message.
              // Wiring it would invite a host to treat a diagnostic as data.
              Expect.isFalse (html.Contains "dispatch:") "the closure callback is not wired as a message channel"
          }

          test "no notify endpoint means no fetch at all" {
              let html = Snippet.mount Snippet.defaults authoringVocabulary """{"id":"root"}"""
              Expect.isFalse (html.Contains "fetch(") "a read-only page posts nothing"
              Expect.stringContains html "id=\"fuaran-root\"" "but still emits its mount element"
          }

          test "a nonce reaches every inline script the snippet emits" {
              let html =
                  Snippet.mount
                      { Snippet.defaults with
                          Snippet.Nonce = Some "n0nc3"
                          Snippet.Development = true }
                      "fv1:deliberately-wrong"
                      """{"id":"root"}"""

              // Two inline scripts under a drifted fingerprint: the diagnostic
              // and the mount. A nonce on one and not the other is a CSP
              // failure that only appears once something has gone wrong, which
              // is the worst time to discover it.
              let occurrences = html.Split("nonce=\"n0nc3\"", StringSplitOptions.None).Length - 1

              Expect.equal occurrences 2 "both inline scripts carry the nonce"
          }

          test "the drift diagnostic is development-only" {
              let drifted = "fv1:deliberately-wrong"

              let dev =
                  Snippet.mount
                      { Snippet.defaults with
                          Snippet.Development = true }
                      drifted
                      """{"id":"root"}"""

              let prod = Snippet.mount Snippet.defaults drifted """{"id":"root"}"""

              Expect.stringContains dev "console.warn" "a developer is told"
              Expect.stringContains dev "class vocabulary" "and told what disagrees"
              Expect.isFalse (prod.Contains "console.warn") "a visitor is not shown internal version state"
          }

          test "development mode is silent when nothing has drifted" {
              // The go-red guard for the test above: a diagnostic that always
              // fires says nothing.
              let html =
                  Snippet.mount
                      { Snippet.defaults with
                          Snippet.Development = true }
                      authoringVocabulary
                      """{"id":"root"}"""

              Expect.isFalse (html.Contains "console.warn") "nothing disagrees, so nothing is said"
          } ]

// ─── Phase 2523, 2558 — query-bound sources re-resolve on a parameter write ──
//
// The browser-driven path: a write to a request parameter in the State or Filter
// store re-asks exactly the dependent sources asynchronously through
// `SourceResolverAsync` and writes admitted outcomes to the query store, which
// the renderer merges over the host's results. Out-of-order answers obey the
// language tier's newest-wins rule (`BindingSources.beginAsking` /
// `admitOutcomes`): a stale answer is discarded and never drawn.

module private ReResolution =
    open System.Threading
    open System.Threading.Tasks
    open Fuaran.UI
    open Fuaran.UI.Renderer

    let sources =
        { BindingSources.empty with
            ParameterDependents = Map.ofList [ "day", Set.ofList [ "a"; "b" ]; "site", Set.ofList [ "c" ] ] }

    let attachAsync (resolve: SourceResolverAsync) =
        StateStore.reset ()
        FilterStore.reset ()
        QueryStore.reset ()
        LocalBindings.attachParameterReResolution (fun () -> sources) resolve (fun _ _ -> [])

    let attach (answer: string -> Result<ResolvedSource, string>) (asked: ResizeArray<string>) =
        let gate = obj ()

        attachAsync (fun _ name ->
            async {
                lock gate (fun () -> asked.Add name)
                return answer name
            })

    let waitUntil (predicate: unit -> bool) =
        let sw = System.Diagnostics.Stopwatch.StartNew()

        while not (predicate ()) && sw.ElapsedMilliseconds < 2000L do
            Thread.Sleep 5

        Expect.isTrue (predicate ()) "condition was not reached within timeout"

    let ok (v: string) : Result<ResolvedSource, string> =
        Ok(ResolvedSource.ofValue (Unchecked.nonNull (box v)))

    let tcs () =
        TaskCompletionSource<Result<ResolvedSource, string>>(TaskCreationOptions.RunContinuationsAsynchronously)

[<Tests>]
let reResolutionTests =
    // Sequenced: the State, Filter and Query stores are process-global.
    testSequenced
    <| testList
        "Fuaran.UI.Renderer.LocalBindings (Phase 2523, 2558)"
        [ test "a state write to a parameter re-resolves exactly its dependents into the query store" {
              let asked = ResizeArray()
              let stop = ReResolution.attach (fun _ -> ReResolution.ok "fresh") asked
              Fuaran.UI.Renderer.StateStore.set "day" (Unchecked.nonNull (box "d2"))

              ReResolution.waitUntil (fun () ->
                  Fuaran.UI.Renderer.QueryStore.get "a" = Some(Unchecked.nonNull (box "fresh"))
                  && Fuaran.UI.Renderer.QueryStore.get "b" = Some(Unchecked.nonNull (box "fresh")))

              stop ()

              Expect.equal (List.sort (List.ofSeq asked)) [ "a"; "b" ] "only the sources that depend on day"
              Expect.equal (Fuaran.UI.Renderer.QueryStore.get "a") (Some(Unchecked.nonNull (box "fresh"))) "a written"
              Expect.equal (Fuaran.UI.Renderer.QueryStore.get "b") (Some(Unchecked.nonNull (box "fresh"))) "b written"
              Expect.isNone (Fuaran.UI.Renderer.QueryStore.get "c") "c untouched"
          }

          test "a filter write counts, and an unchanged value does not" {
              let asked = ResizeArray()
              let stop = ReResolution.attach (fun _ -> ReResolution.ok "x") asked
              Fuaran.UI.Renderer.FilterStore.set "site" (Unchecked.nonNull (box "s2"))
              Fuaran.UI.Renderer.FilterStore.set "site" (Unchecked.nonNull (box "s2"))

              ReResolution.waitUntil (fun () ->
                  Fuaran.UI.Renderer.QueryStore.get "c" = Some(Unchecked.nonNull (box "x")))

              stop ()

              Expect.equal (List.ofSeq asked) [ "c" ] "asked once: the second write changed nothing"
          }

          test "a refusal is written as the source's refusal, replacing any value" {
              let asked = ResizeArray()
              let stop = ReResolution.attach (fun _ -> Error "no") asked
              Fuaran.UI.Renderer.StateStore.set "site" (Unchecked.nonNull (box "s2"))

              ReResolution.waitUntil (fun () -> Fuaran.UI.Renderer.QueryStore.get "c" |> Option.isSome)

              stop ()

              match Fuaran.UI.Renderer.QueryStore.get "c" with
              | Some(:? Fuaran.UI.SourceRefusal as r) -> Expect.equal r { Source = "c"; Reason = "no" } "named refusal"
              | other -> failtestf "expected a refusal, got %A" other
          }

          test "after detaching, writes re-resolve nothing" {
              let asked = ResizeArray()
              let stop = ReResolution.attach (fun _ -> ReResolution.ok "x") asked
              stop ()
              Fuaran.UI.Renderer.StateStore.set "day" (Unchecked.nonNull (box "d3"))
              Expect.isEmpty asked "detached"
          }

          test "Phase 2558: out-of-order answers leave the newer drawn and discard the stale one" {
              let first = ReResolution.tcs ()
              let second = ReResolution.tcs ()
              use firstDone = new System.Threading.CountdownEvent(1)

              let stop =
                  ReResolution.attachAsync (fun changes _ ->
                      async {
                          let value =
                              changes
                              |> List.tryPick (fun c ->
                                  match c.Value with
                                  | Some(Fuaran.Core.JStr s) -> Some s
                                  | _ -> None)

                          match value with
                          | Some "s1" ->
                              let! answer = Async.AwaitTask first.Task
                              firstDone.Signal() |> ignore
                              return answer
                          | Some "s2" -> return! Async.AwaitTask second.Task
                          | other -> return Error $"unexpected value {other}"
                      })

              // Trigger two writes to the same parameter before either answers.
              Fuaran.UI.Renderer.StateStore.set "site" (Unchecked.nonNull (box "s1"))
              Fuaran.UI.Renderer.StateStore.set "site" (Unchecked.nonNull (box "s2"))

              // Newer answer arrives FIRST.
              second.SetResult(ReResolution.ok "newer")

              ReResolution.waitUntil (fun () ->
                  Fuaran.UI.Renderer.QueryStore.get "c" = Some(Unchecked.nonNull (box "newer")))

              // Stale answer arrives SECOND — must be discarded, never drawn.
              first.SetResult(ReResolution.ok "stale")
              Expect.isTrue (firstDone.Wait 2000) "stale resolver completed"
              System.Threading.Thread.Sleep 30

              stop ()

              Expect.equal
                  (Fuaran.UI.Renderer.QueryStore.get "c")
                  (Some(Unchecked.nonNull (box "newer")))
                  "newer answer stays drawn; stale answer discarded"
          }

          test "Phase 2558: a stale refusal arriving after a newer success is discarded" {
              let first = ReResolution.tcs ()
              let second = ReResolution.tcs ()
              use firstDone = new System.Threading.CountdownEvent(1)

              let stop =
                  ReResolution.attachAsync (fun changes _ ->
                      async {
                          let value =
                              changes
                              |> List.tryPick (fun c ->
                                  match c.Value with
                                  | Some(Fuaran.Core.JStr s) -> Some s
                                  | _ -> None)

                          match value with
                          | Some "s1" ->
                              let! answer = Async.AwaitTask first.Task
                              firstDone.Signal() |> ignore
                              return answer
                          | _ -> return! Async.AwaitTask second.Task
                      })

              Fuaran.UI.Renderer.StateStore.set "site" (Unchecked.nonNull (box "s1"))
              Fuaran.UI.Renderer.StateStore.set "site" (Unchecked.nonNull (box "s2"))

              second.SetResult(ReResolution.ok "good")

              ReResolution.waitUntil (fun () ->
                  Fuaran.UI.Renderer.QueryStore.get "c" = Some(Unchecked.nonNull (box "good")))

              first.SetResult(Error "late refusal")
              Expect.isTrue (firstDone.Wait 2000) "stale refusal completed"
              System.Threading.Thread.Sleep 30

              stop ()

              Expect.equal
                  (Fuaran.UI.Renderer.QueryStore.get "c")
                  (Some(Unchecked.nonNull (box "good")))
                  "stale refusal did not overwrite newer success"
          }

          test "Phase 2558: a newer write to a disjoint parameter does not discard an in-flight answer for another" {
              let dayA = ReResolution.tcs ()
              let dayB = ReResolution.tcs ()
              let siteC = ReResolution.tcs ()

              let stop =
                  ReResolution.attachAsync (fun _ name ->
                      match name with
                      | "a" -> Async.AwaitTask dayA.Task
                      | "b" -> Async.AwaitTask dayB.Task
                      | "c" -> Async.AwaitTask siteC.Task
                      | other -> async { return Error $"unexpected {other}" })

              Fuaran.UI.Renderer.StateStore.set "day" (Unchecked.nonNull (box "d1"))
              Fuaran.UI.Renderer.StateStore.set "site" (Unchecked.nonNull (box "s1"))

              // Newer asking (`site`) finishes first.
              siteC.SetResult(ReResolution.ok "site-fresh")

              ReResolution.waitUntil (fun () ->
                  Fuaran.UI.Renderer.QueryStore.get "c" = Some(Unchecked.nonNull (box "site-fresh")))

              // Earlier asking (`day`) finishes second — its sources are disjoint, so it MUST still be drawn.
              dayA.SetResult(ReResolution.ok "day-a")
              dayB.SetResult(ReResolution.ok "day-b")

              ReResolution.waitUntil (fun () ->
                  Fuaran.UI.Renderer.QueryStore.get "a" = Some(Unchecked.nonNull (box "day-a"))
                  && Fuaran.UI.Renderer.QueryStore.get "b" = Some(Unchecked.nonNull (box "day-b")))

              stop ()

              Expect.equal (Fuaran.UI.Renderer.QueryStore.get "a") (Some(Unchecked.nonNull (box "day-a"))) "a drawn"
              Expect.equal (Fuaran.UI.Renderer.QueryStore.get "b") (Some(Unchecked.nonNull (box "day-b"))) "b drawn"

              Expect.equal
                  (Fuaran.UI.Renderer.QueryStore.get "c")
                  (Some(Unchecked.nonNull (box "site-fresh")))
                  "c drawn"
          }

          test "Phase 2558: detaching while an asking is in flight discards the late answer" {
              let inflight = ReResolution.tcs ()
              use doneSignal = new System.Threading.CountdownEvent(1)

              let stop =
                  ReResolution.attachAsync (fun _ _ ->
                      async {
                          let! answer = Async.AwaitTask inflight.Task
                          doneSignal.Signal() |> ignore
                          return answer
                      })

              Fuaran.UI.Renderer.StateStore.set "site" (Unchecked.nonNull (box "s1"))
              stop ()
              inflight.SetResult(ReResolution.ok "too-late")
              Expect.isTrue (doneSignal.Wait 2000) "in-flight resolver completed"
              System.Threading.Thread.Sleep 30

              Expect.isNone (Fuaran.UI.Renderer.QueryStore.get "c") "late answer after detach is discarded"
          }

          test
              "live parameter re-resolution overlays fresh (Complete, Marks, Notes) and clears prior SourceAccounts on complete answers or refusals" {
              let mark1 =
                  Fuaran.UI.Types.ChartAnnotation.EventMarker(
                      Fuaran.UI.Types.ChartAnnotationX.Date "2024-09-06",
                      Some(Fuaran.UI.Types.TextSource.Literal "Day not drawn")
                  )

              let initialSources =
                  { ReResolution.sources with
                      QueryResults =
                          Map.ofList
                              [ "a", Unchecked.nonNull (box "initial-a")
                                "b", Unchecked.nonNull (box "initial-b")
                                "c", Unchecked.nonNull (box "initial-c") ]
                      SourceAccounts =
                          Map.ofList
                              [ "c",
                                { Complete = false
                                  Marks = [ mark1 ]
                                  Notes = [ "Initial withheld note" ] } ] }

              Fuaran.UI.Renderer.StateStore.reset ()
              Fuaran.UI.Renderer.FilterStore.reset ()
              Fuaran.UI.Renderer.QueryStore.reset ()

              let mutable mode = "incomplete"

              let stop =
                  Fuaran.UI.Renderer.LocalBindings.attachParameterReResolution
                      (fun () -> initialSources)
                      (fun _ _ ->
                          async {
                              match mode with
                              | "incomplete" ->
                                  return
                                      Ok
                                          { Value = Unchecked.nonNull (box "partial-c")
                                            Schema = None
                                            Complete = false
                                            Marks = [ mark1 ]
                                            Notes = [ "Fresh withheld note" ] }
                              | "complete" ->
                                  return Ok(Fuaran.UI.ResolvedSource.ofValue (Unchecked.nonNull (box "full-c")))
                              | _ -> return Error "offline"
                          })
                      (fun _ _ -> [])

              try
                  // 1. Re-resolve to a fresh incomplete/marked/noted answer.
                  Fuaran.UI.Renderer.StateStore.set "site" (Unchecked.nonNull (box "s1"))

                  ReResolution.waitUntil (fun () ->
                      Fuaran.UI.Renderer.QueryStore.get "c" = Some(Unchecked.nonNull (box "partial-c")))

                  let live1 =
                      { initialSources with
                          QueryResults = Fuaran.UI.Renderer.QueryStore.overlayOnto initialSources.QueryResults
                          SourceAccounts =
                              Fuaran.UI.Renderer.QueryStore.overlayAccountsOnto initialSources.SourceAccounts }

                  let acc1 = Fuaran.UI.BindingSources.accountOf "c" live1
                  Expect.isFalse acc1.Complete "live overlay carries Complete = false"
                  Expect.equal acc1.Notes [ "Fresh withheld note" ] "live overlay carries fresh Notes"
                  Expect.hasLength acc1.Marks 1 "live overlay carries fresh Marks"

                  // 2. Re-resolve to a complete answer with no marks/notes -> clears 'c' from SourceAccounts!
                  mode <- "complete"
                  Fuaran.UI.Renderer.StateStore.set "site" (Unchecked.nonNull (box "s2"))

                  ReResolution.waitUntil (fun () ->
                      Fuaran.UI.Renderer.QueryStore.get "c" = Some(Unchecked.nonNull (box "full-c")))

                  let live2 =
                      { initialSources with
                          QueryResults = Fuaran.UI.Renderer.QueryStore.overlayOnto initialSources.QueryResults
                          SourceAccounts =
                              Fuaran.UI.Renderer.QueryStore.overlayAccountsOnto initialSources.SourceAccounts }

                  Expect.isTrue
                      (Fuaran.UI.SourceAccount.isDefault (Fuaran.UI.BindingSources.accountOf "c" live2))
                      "complete answer clears initial SourceAccounts entry on 'c'"

                  Expect.isEmpty live2.SourceAccounts "no stale SourceAccounts remain after complete answer"

                  // 3. Re-resolve back to incomplete, then to a refusal -> refusal clears 'c' from SourceAccounts!
                  mode <- "incomplete"
                  Fuaran.UI.Renderer.StateStore.set "site" (Unchecked.nonNull (box "s3"))

                  ReResolution.waitUntil (fun () ->
                      Fuaran.UI.Renderer.QueryStore.get "c" = Some(Unchecked.nonNull (box "partial-c")))

                  mode <- "refuse"
                  Fuaran.UI.Renderer.StateStore.set "site" (Unchecked.nonNull (box "s4"))

                  ReResolution.waitUntil (fun () ->
                      match Fuaran.UI.Renderer.QueryStore.get "c" with
                      | Some(:? Fuaran.UI.SourceRefusal) -> true
                      | _ -> false)

                  let live3 =
                      { initialSources with
                          QueryResults = Fuaran.UI.Renderer.QueryStore.overlayOnto initialSources.QueryResults
                          SourceAccounts =
                              Fuaran.UI.Renderer.QueryStore.overlayAccountsOnto initialSources.SourceAccounts }

                  Expect.isTrue
                      (Fuaran.UI.SourceAccount.isDefault (Fuaran.UI.BindingSources.accountOf "c" live3))
                      "SourceRefusal clears prior SourceAccounts entry so no mark/note outlives its answer"
              finally
                  stop ()
                  Fuaran.UI.Renderer.StateStore.reset ()
                  Fuaran.UI.Renderer.FilterStore.reset ()
                  Fuaran.UI.Renderer.QueryStore.reset ()
          } ]

// ============================================================================
//  Phase 2559 — the renderer's interpreter, reached by an agent operation.
//
//  A runtime whose gate is the subject records what the interpreter asked. The
//  allowed arm of `Confirm` raises a browser dialogue, so on .NET only its
//  refusal is observable; the suite here pins that a refused Confirm performs
//  neither branch.
// ============================================================================

module private Operation =
    open Fuaran.Core
    open Fuaran.UI
    open Fuaran.UI.Generated
    open Fuaran.UI.Ops.ActionInvocation
    open Fuaran.UI.Renderer
    open Fuaran.UI.Renderer.Runtime

    type Recording(gate: ActionDescriptor -> bool) =
        let asked = ResizeArray<ActionDescriptor>()
        let notified = ResizeArray<string>()

        member _.Asked = List.ofSeq asked
        member _.Notified = List.ofSeq notified

        interface IFuaranRuntime with
            member _.Call(e, o) = diagnostic.Call(e, o)

            member _.Notify(channel, _) =
                if channel = "boom" then
                    failwith "the host effect threw"

                notified.Add channel

            member _.Navigate(r) = diagnostic.Navigate r
            member _.SetState(k, v) = diagnostic.SetState(k, v)
            member _.InvokeAiTool(t, a) = diagnostic.InvokeAiTool(t, a)
            member _.Warn(_) = ()
            member _.WriteToClipboard(text) = diagnostic.WriteToClipboard text
            member _.ReadFileBody(f, e, o) = diagnostic.ReadFileBody(f, e, o)
            member _.TryRenderCustom(m, c, p) = diagnostic.TryRenderCustom(m, c, p)
            member _.TryGetCustomRenderer(m, c) = diagnostic.TryGetCustomRenderer(m, c)

            member _.TryRenderCustomInScope(s, m, c, p) =
                diagnostic.TryRenderCustomInScope(s, m, c, p)

            member _.TryGetCustomRendererInScope(s, m, c) =
                diagnostic.TryGetCustomRendererInScope(s, m, c)

            member _.LayoutObserver = None

            member _.CanDispatch(descriptor) =
                asked.Add descriptor
                gate descriptor

            member _.TryLoadGuest(_) = None

    let runWith sources (gate: ActionDescriptor -> bool) (action: Action<unit>) =
        let runtime = Recording gate
        let sink = ActionInvocationSink.Collector()

        let ctx =
            { Render.RenderContext.create sources ignore (Fuaran.divider "root") with
                Runtime = runtime
                ActionSink = Some(sink :> IActionInvocationSink) }

        let outcome = Render.interpretOperation ctx "mount/n:click" "mount/n" action
        outcome, runtime, sink.Recorded

    let run (gate: ActionDescriptor -> bool) (action: Action<unit>) =
        runWith BindingSources.empty gate action

    let notify (channel: string) : Action<unit> = Action.Notify(channel, JStr "")

[<Tests>]
let interpretOperationTests =
    let open_ = fun (_: Fuaran.UI.Renderer.Runtime.ActionDescriptor) -> true

    testList
        "Fuaran.UI.Renderer.Render.interpretOperation (Phase 2559)"
        [ test "an allowed action dispatches and the record says an agent operated this affordance" {
              let outcome, runtime, records = Operation.run open_ (Operation.notify "toast")

              Expect.equal outcome Fuaran.UI.Ops.ActionInvocation.ActionOutcome.Dispatched "dispatched"
              Expect.equal runtime.Notified [ "toast" ] "the effect ran"
              Expect.hasLength records 1 "one record"
              let record = records.Head

              Expect.equal
                  record.Provenance
                  Fuaran.UI.Ops.ActionInvocation.AffordanceProvenance.AgentOperation
                  "distinguishable from a gesture"

              Expect.equal record.Event (Some "mount/n:click") "the affordance"
              Expect.equal record.NodeId (Some "mount/n") "the node path"
          }

          test "Invoke meets the descriptor a gesture's Invoke meets" {
              let outcome, runtime, _ =
                  Operation.run (fun _ -> false) (Fuaran.UI.Generated.Action.Invoke("cap.publish", []))

              // Phase 2576 — its OWN descriptor, no longer the borrowed `AiTool`.
              Expect.equal runtime.Asked [ Fuaran.UI.Renderer.Runtime.ActionDescriptor.Invoke "cap.publish" ] "one gate"

              match outcome with
              | Fuaran.UI.Ops.ActionInvocation.ActionOutcome.Denied reason ->
                  Expect.stringContains reason "denied by policy gate" "the gate's own reason"
              | other -> failtestf "expected Denied, got %A" other
          }

          test "a permitted Invoke dispatches through the context's capability invoker (Phase 2576)" {
              let calls = ResizeArray<string * (string * string) list>()

              let sources =
                  { Fuaran.UI.BindingSources.empty with
                      CapabilityInvoker =
                          fun capabilityId args ->
                              calls.Add((capabilityId, args))
                              Fuaran.UI.Types.Deferred.Ready("a value the tree never sees" :> obj) }

              let arg: Fuaran.UI.Types.InvokeArg = { Addr = "node"; Value = "chart-1" }

              let outcome, runtime, records =
                  Operation.runWith sources (fun _ -> true) (Fuaran.UI.Generated.Action.Invoke("cap.publish", [ arg ]))

              Expect.equal outcome Fuaran.UI.Ops.ActionInvocation.ActionOutcome.Dispatched "dispatched"

              Expect.equal
                  runtime.Asked
                  [ Fuaran.UI.Renderer.Runtime.ActionDescriptor.Invoke "cap.publish" ]
                  "one gate, its own descriptor"

              Expect.equal
                  (List.ofSeq calls)
                  [ "cap.publish", [ "node", "chart-1" ] ]
                  "the invoker saw the id and the args"

              Expect.hasLength records 1 "one record"
          }

          test "a refused Confirm performs neither branch" {
              let action: Fuaran.UI.Generated.Action<unit> =
                  Fuaran.UI.Generated.Action.Confirm(
                      Fuaran.UI.Generated.TextSource.Literal "sure?",
                      Operation.notify "accepted",
                      Some(Operation.notify "cancelled")
                  )

              let outcome, runtime, _ =
                  Operation.run
                      (function
                      | Fuaran.UI.Renderer.Runtime.ActionDescriptor.Confirm _ -> false
                      | _ -> true)
                      action

              Expect.isEmpty runtime.Notified "the reader was never asked, so neither answer happened"

              Expect.isTrue
                  (match outcome with
                   | Fuaran.UI.Ops.ActionInvocation.ActionOutcome.Denied _ -> true
                   | _ -> false)
                  "reported as denied"
          }

          test "a chain with one refused arm runs the rest, and is one Denied record" {
              let action: Fuaran.UI.Generated.Action<unit> =
                  Fuaran.UI.Generated.Action.Chain [ Operation.notify "blocked"; Operation.notify "toast" ]

              let outcome, runtime, records =
                  Operation.run
                      (function
                      | Fuaran.UI.Renderer.Runtime.ActionDescriptor.Notify "blocked" -> false
                      | _ -> true)
                      action

              Expect.equal runtime.Notified [ "toast" ] "the remaining arm ran"
              Expect.hasLength records 1 "a chain is one invocation"
              Expect.equal records.Head.Outcome outcome "the record and the answer agree"
          }

          test "a throwing effect is a Failed outcome and record, not an exception" {
              let outcome, _, records = Operation.run open_ (Operation.notify "boom")

              let failed =
                  Fuaran.UI.Ops.ActionInvocation.ActionOutcome.Failed "the host effect threw"

              Expect.equal outcome failed "returned"
              Expect.equal (records |> List.map _.Outcome) [ failed ] "recorded once"
          } ]

// ============================================================================
//  Phase 2577 — RenderExport: the declarations, the pure half, the registry's
//  admission, and the effect route reaching the performer. The browser half runs
//  only under Fable; here its .NET twin answers the typed no-canvas refusal,
//  which proves the registry admitted the call and the body was reached.
// ============================================================================

[<Tests>]
let renderExportTests =
    let permitBoth (d: Fuaran.UI.Renderer.Runtime.ActionDescriptor) =
        match d with
        | Fuaran.UI.Renderer.Runtime.ActionDescriptor.Invoke id ->
            id = Fuaran.UI.Renderer.RenderExport.CopyImageId
            || id = Fuaran.UI.Renderer.RenderExport.SaveImageId
        | _ -> false

    let sources =
        { Fuaran.UI.BindingSources.empty with
            CapabilityInvoker = Fuaran.UI.Renderer.RenderExport.invoker }

    let arg (addr: string) (value: string) : Fuaran.UI.Types.InvokeArg = { Addr = addr; Value = value }

    testList
        "Fuaran.UI.Renderer.RenderExport (Phase 2577)"
        [ test "the two declarations carry the conventional ids, three holes and a client placement" {
              let copy = Fuaran.UI.Renderer.RenderExport.copyImage
              Expect.equal copy.Id "render.copy-image" "id"

              Expect.equal
                  (copy.Signature.Holes |> List.map (fun h -> h.Addr, h.Required))
                  [ "node", true; "format", false; "scale", false ]
                  "holes — node required, the rest defaulting"

              Expect.equal copy.Placement (Fuaran.Core.ClientIsland Fuaran.Core.IslandKind.Js) "a client performer"
              Expect.equal copy.Signature.Effect.Host Fuaran.Core.WritesHost "writes the host"
              Expect.equal Fuaran.UI.Renderer.RenderExport.saveImage.Id "render.save-image" "id"
          }

          test "plan: the canvas is the on-screen size at the scale, the source a data URL, the name the node's" {
              match
                  Fuaran.UI.Renderer.RenderExport.plan
                      "showcase-chart"
                      "<svg xmlns='http://www.w3.org/2000/svg'/>"
                      640.0
                      400.0
                      2.0
              with
              | Ok p ->
                  Expect.equal (p.Width, p.Height) (1280, 800) "dimensions"
                  Expect.stringStarts (Option.defaultValue "" p.Source) "data:image/svg+xml;charset=utf-8," "source"
                  Expect.equal p.SuggestedName "showcase-chart.png" "name"
              | Error e -> failtestf "expected a plan, got %s" e
          }

          test "plan refuses an empty document, a degenerate size, an out-of-range scale and a canvas past the ceiling" {
              Expect.isError (Fuaran.UI.Renderer.RenderExport.plan "n" "" 10.0 10.0 1.0) "empty"
              Expect.isError (Fuaran.UI.Renderer.RenderExport.plan "n" "<svg/>" 0.0 10.0 1.0) "degenerate"
              Expect.isError (Fuaran.UI.Renderer.RenderExport.plan "n" "<svg/>" 10.0 10.0 9.0) "scale"
              Expect.isError (Fuaran.UI.Renderer.RenderExport.plan "n" "<svg/>" 9000.0 10.0 4.0) "ceiling"
          }

          test "parseArgs: node is required, format and scale default, and the bounds hold without the registry" {
              Expect.equal (Fuaran.UI.Renderer.RenderExport.parseArgs [ "node", "c" ]) (Ok("c", "png", 2.0)) "defaults"
              Expect.isError (Fuaran.UI.Renderer.RenderExport.parseArgs [ "scale", "2" ]) "no node"
              Expect.isError (Fuaran.UI.Renderer.RenderExport.parseArgs [ "node", "c"; "format", "svg" ]) "format"
              Expect.isError (Fuaran.UI.Renderer.RenderExport.parseArgs [ "node", "c"; "scale", "x" ]) "not a number"
              Expect.isError (Fuaran.UI.Renderer.RenderExport.parseArgs [ "node", "c"; "scale", "9" ]) "out of range"
          }

          test "the registry refuses an out-of-space scale, an unknown id and a missing node before any body" {
              match Fuaran.UI.Renderer.RenderExport.invoker "render.copy-image" [ "node", "c"; "scale", "9" ] with
              | Fuaran.UI.Types.Deferred.Error m -> Expect.stringContains m "scale" "names the argument"
              | other -> failtestf "expected a refusal, got %A" other

              match Fuaran.UI.Renderer.RenderExport.invoker "render.nope" [ "node", "c" ] with
              | Fuaran.UI.Types.Deferred.Error _ -> ()
              | other -> failtestf "expected an unknown-id refusal, got %A" other

              match Fuaran.UI.Renderer.RenderExport.invoker "render.save-image" [] with
              | Fuaran.UI.Types.Deferred.Error _ -> ()
              | other -> failtestf "expected a missing-node refusal, got %A" other
          }

          test "on a host with no canvas the body answers the typed refusal, through the registry" {
              match Fuaran.UI.Renderer.RenderExport.invoker "render.copy-image" [ "node", "showcase-chart" ] with
              | Fuaran.UI.Types.Deferred.Error m -> Expect.stringContains m "browser host" "no canvas here"
              | other -> failtestf "expected the no-canvas refusal, got %A" other
          }

          test
              "an Invoke of render.copy-image reaches the performer under a per-name permit, and is refused under default-deny" {
              let action =
                  Fuaran.UI.Generated.Action.Invoke(
                      Fuaran.UI.Renderer.RenderExport.CopyImageId,
                      [ arg "node" "showcase-chart" ]
                  )

              let permitted, runtime, _ = Operation.runWith sources permitBoth action

              match permitted with
              | Fuaran.UI.Ops.ActionInvocation.ActionOutcome.Denied reason ->
                  Expect.stringContains
                      reason
                      "browser host"
                      "reached the performer, which refused for want of a canvas"
              | other -> failtestf "expected the performer's refusal, got %A" other

              Expect.equal
                  runtime.Asked
                  [ Fuaran.UI.Renderer.Runtime.ActionDescriptor.Invoke "render.copy-image" ]
                  "its own descriptor"

              let denied, _, _ = Operation.runWith sources (fun _ -> false) action

              match denied with
              | Fuaran.UI.Ops.ActionInvocation.ActionOutcome.Denied reason ->
                  Expect.stringContains reason "denied by policy gate" "refused before the performer"
              | other -> failtestf "expected the gate's refusal, got %A" other
          } ]

[<Tests>]
let renderExportCanvasTests =
    testList
        "Fuaran.UI.Renderer.RenderExport — the canvas plan (Phase 2577)"
        [ test "planCanvas carries no source and the same dimensions, name and refusals as plan" {
              match Fuaran.UI.Renderer.RenderExport.planCanvas "showcase-chart" 600.0 300.0 2.0 with
              | Ok p ->
                  Expect.equal (p.Width, p.Height) (1200, 600) "dimensions"
                  Expect.isNone p.Source "a canvas is drawn from its own pixels"
                  Expect.equal p.SuggestedName "showcase-chart.png" "name"
              | Error e -> failtestf "expected a plan, got %s" e

              Expect.isError (Fuaran.UI.Renderer.RenderExport.planCanvas "n" 0.0 10.0 1.0) "degenerate"
              Expect.isError (Fuaran.UI.Renderer.RenderExport.planCanvas "n" 10.0 10.0 9.0) "scale"
          } ]

/// A started process and every process it starts, waited for as one.
///
/// On Windows a file another process has open cannot be deleted, and a browser's helper processes
/// outlive its main process: `chrome_debug.log` in the profile folder has been held for more than two
/// seconds after the main process exited, on a busy machine. `Process.WaitForExit` sees the main process
/// only, and once that has gone its helpers can no longer be found from it. So the process goes into a
/// job object, which its children join, and `Dispose` waits until the job is empty.
///
/// Elsewhere an open file can be deleted and there is nothing to wait for.
module private ProcessTree =
    open System.Diagnostics
    open System.Runtime.InteropServices
    open System.Threading

    [<DllImport("kernel32.dll", SetLastError = true)>]
    extern nativeint private CreateJobObjectW(nativeint security, nativeint name)

    [<DllImport("kernel32.dll", SetLastError = true)>]
    extern bool private AssignProcessToJobObject(nativeint job, nativeint proc)

    [<DllImport("kernel32.dll", SetLastError = true)>]
    extern bool private QueryInformationJobObject(nativeint job, int kind, byte[] info, int size, nativeint returned)

    [<DllImport("kernel32.dll")>]
    extern bool private CloseHandle(nativeint handle)

    /// JOBOBJECT_BASIC_ACCOUNTING_INFORMATION: its size, and where its `ActiveProcesses` is.
    let private accountingSize, private activeProcessesAt = 48, 40

    let private activeProcesses (job: nativeint) : int =
        let info = Array.zeroCreate<byte> accountingSize

        if not (QueryInformationJobObject(job, 1, info, accountingSize, 0n)) then
            raise (ComponentModel.Win32Exception())

        BitConverter.ToInt32(info, activeProcessesAt)

    /// Call it as soon as the process has started: a child started before this returns is not waited for.
    /// Dispose waits for the whole tree, for 30 seconds at most. It does not raise when a process is
    /// still running after that: the directory's own delete then fails, and says which file is held.
    let track (p: Process) : IDisposable =
        if not (OperatingSystem.IsWindows()) then
            { new IDisposable with
                member _.Dispose() = () }
        else
            let job = CreateJobObjectW(0n, 0n)

            if job = 0n then
                raise (ComponentModel.Win32Exception())

            // A process that has already ended cannot be assigned.
            if not (AssignProcessToJobObject(job, p.Handle)) && not (p.HasExited) then
                let e = ComponentModel.Win32Exception()
                CloseHandle job |> ignore
                raise e

            { new IDisposable with
                member _.Dispose() =
                    try
                        SpinWait.SpinUntil((fun () -> activeProcesses job = 0), 30000) |> ignore
                    finally
                        CloseHandle job |> ignore }

// ─── Phase 2572 — a modal dismisses on its backdrop, not on a click inside it ─
//
// Browser-driven: the embedded bundle (the renderer a .NET host serves) mounts
// an open modal holding a form in a REAL headless Chromium, and a harness in the
// page clicks into the field, types, clicks the dialog, then the backdrop, with
// every event bubbling as a pointer click's do. The defect was propagation: a
// click inside the dialog reached the overlay's handler and dismissed. A DOM stub
// that calls handlers directly cannot see that, which is why the earlier suites
// passed.
//
// The browser is FUARAN_BROWSER, else the usual Chrome / Edge / Chromium paths —
// the content-js browser leg's lookup. None found is a FAILURE naming the
// variable, never a skip: a browser test that skips reads green and proves nothing.

module private ModalBrowser =
    open System.Diagnostics
    open System.IO

    let private envVar (name: string) : string =
        match Environment.GetEnvironmentVariable name with
        | null -> ""
        | s -> s.Trim()

    let browserPath () =
        let env = envVar "FUARAN_BROWSER"

        if env <> "" then
            if File.Exists env then
                env
            else
                failwithf "FUARAN_BROWSER is set to '%s', which does not exist" env
        else
            let at (var: string) (parts: string list) =
                match envVar var with
                | "" -> None
                | root -> Some(Path.Combine(root :: parts |> Array.ofList))

            let fixedPaths =
                [ at "PROGRAMFILES" [ "Google"; "Chrome"; "Application"; "chrome.exe" ]
                  at "PROGRAMFILES(X86)" [ "Google"; "Chrome"; "Application"; "chrome.exe" ]
                  at "LOCALAPPDATA" [ "Google"; "Chrome"; "Application"; "chrome.exe" ]
                  at "PROGRAMFILES(X86)" [ "Microsoft"; "Edge"; "Application"; "msedge.exe" ]
                  at "PROGRAMFILES" [ "Microsoft"; "Edge"; "Application"; "msedge.exe" ]
                  Some "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"
                  Some "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge" ]
                |> List.choose id

            let pathDirs = (envVar "PATH").Split(Path.PathSeparator)

            let onPath =
                [ for dir in pathDirs do
                      for name in
                          [ "google-chrome"
                            "google-chrome-stable"
                            "chromium"
                            "chromium-browser"
                            "microsoft-edge" ] do
                          if dir <> "" then
                              Path.Combine(dir, name) ]

            match fixedPaths @ onPath |> List.tryFind File.Exists with
            | Some p -> p
            | None ->
                failwith "no Chrome, Edge or Chromium found; set FUARAN_BROWSER to a Chromium-family browser executable"

    /// An open modal holding a one-field form; dismiss raises a `Notify`.
    let tree (dismissable: bool) =
        """{"id":"invite","kind":{"$type":"Modal","children":[{"id":"invite-form","kind":{"$type":"Form","fields":[{"id":"invite-email","kind":{"$type":"Text","onChange":"<closure>","value":{"$type":"Local","flushOn":{"$type":"OnBlur"},"format":"<closure>","initialFrom":{"$type":"State","defaultValue":"","key":"email"},"onCommit":"<closure>","parse":"<closure>"}},"label":"Email"}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":"Invite"}}],"dismissable":DISMISSABLE,"heading":"Invite a member","onDismiss":{"$type":"Notify","channel":"dismissed","payload":"invite"},"open":{"$type":"Static","value":true}}}"""
            .Replace("DISMISSABLE", (if dismissable then "true" else "false"))

    /// The page harness. Each step waits a timer turn so React's root has
    /// committed; the verdict goes to `<body data-fuaran-results>` as base64
    /// JSON, the one thing `--dump-dom` returns.
    let harness =
        """
(function () {
  var results = {};
  var done = function (r) { document.body.setAttribute('data-fuaran-results', btoa(JSON.stringify(r))); };
  var click = function (el) {
    ['pointerdown', 'mousedown', 'pointerup', 'mouseup'].forEach(function (t) {
      el.dispatchEvent(new MouseEvent(t, { bubbles: true, cancelable: true, view: window }));
    });
    el.click();
  };
  var type = function (input, text) {
    input.focus();
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(input, text);
    input.dispatchEvent(new Event('input', { bubbles: true }));
  };
  var later = function (fn) { setTimeout(fn, 20); };
  var waitFor = function (pred, fn, n) { n = n || 0; if (pred() || n > 200) fn(); else setTimeout(function () { waitFor(pred, fn, n + 1); }, 25); };
  var run = function (name, json, next) {
    var el = document.createElement('div');
    document.body.appendChild(el);
    var notes = [];
    var handle = FuaranRenderer.mount(el, JSON.stringify(json), {
      onNotify: function (channel) { notes.push(channel); },
      onError: function (m) { results[name] = { error: m }; }
    });
    waitFor(function () { return !!el.querySelector('input.fuaran-form-input'); }, function () {
      var overlay = el.querySelector('.fuaran-modal-overlay');
      var dialog = el.querySelector('.fuaran-modal-dialog');
      var input = el.querySelector('input.fuaran-form-input');
      if (!overlay || !dialog || !input) {
        results[name] = { error: 'the modal did not render: ' + el.innerHTML.slice(0, 300) };
        handle.unmount();
        next();
        return;
      }
      click(input);
      type(input, 'ada@example.org');
      later(function () {
        click(dialog);
        later(function () {
          var r = { afterInside: notes.length, hiddenAfterInside: overlay.hasAttribute('hidden'), value: input.value };
          click(overlay);
          later(function () {
            r.afterBackdrop = notes.length;
            r.channels = notes.slice();
            results[name] = r;
            handle.unmount();
            next();
          });
        });
      });
    });
  };
  try {
    var data = JSON.parse(document.getElementById('fuaran-data').textContent);
    run('dismissable', data.dismissable, function () {
      run('fixed', data.fixed, function () { done(results); });
    });
  } catch (e) { done({ error: String(e && e.stack || e) }); }
})();
"""

    /// Run the harness in the browser over the embedded bundle; the raw verdict JSON.
    let run () =
        let browser = browserPath ()

        use tmp = Fuaran.UI.Testing.TempDir.create "modal-browser"
        let dir = tmp.Path

        File.WriteAllBytes(Path.Combine(dir, "fuaran-renderer.js"), Assets.read Assets.rendererScript)
        File.WriteAllBytes(Path.Combine(dir, "fuaran-reference.css"), Assets.read Assets.referenceStylesheet)

        let data = "{\"dismissable\":" + tree true + ",\"fixed\":" + tree false + "}"

        let page =
            "<!doctype html><html><head><meta charset=\"utf-8\">"
            + "<link rel=\"stylesheet\" href=\"fuaran-reference.css\">"
            + "<script src=\"fuaran-renderer.js\"></script></head><body>"
            + "<script type=\"application/json\" id=\"fuaran-data\">"
            + data.Replace("</", "<\\/")
            + "</script><script>"
            + harness
            + "</script></body></html>"

        let file = Path.Combine(dir, "page.html")
        File.WriteAllText(file, page, UTF8Encoding(false))

        let psi = ProcessStartInfo(browser)

        for a in
            [ "--headless=new"
              "--disable-gpu"
              "--no-sandbox"
              "--no-first-run"
              "--no-default-browser-check"
              "--disable-extensions"
              "--disable-background-networking"
              "--disable-sync"
              "--disable-component-update"
              "--virtual-time-budget=10000"
              "--user-data-dir=" + Path.Combine(dir, "profile")
              "--dump-dom"
              Uri(file).AbsoluteUri ] do
            psi.ArgumentList.Add a

        psi.RedirectStandardOutput <- true
        psi.RedirectStandardError <- true
        psi.UseShellExecute <- false
        psi.CreateNoWindow <- true
        psi.Environment.Remove "__COMPAT_LAYER" |> ignore

        use p =
            match Process.Start psi with
            | null -> failwithf "the browser at '%s' did not start" browser
            | started -> started

        // Released before `tmp`, which holds the browser's profile folder.
        use _tree = ProcessTree.track p

        let stderr = p.StandardError.ReadToEndAsync()
        let stdout = p.StandardOutput.ReadToEnd()

        if not (p.WaitForExit 120000) then
            p.Kill true
            failwith "the browser did not exit within 120s"

        let m =
            RegularExpressions.Regex.Match(stdout, "data-fuaran-results=\"([A-Za-z0-9+/=]*)\"")

        if not m.Success then
            let e = stderr.Result

            failwithf
                "the page reported no verdict (exit %d); the browser said:\n%s"
                p.ExitCode
                (e.Substring(max 0 (e.Length - 2000)))

        Convert.FromBase64String m.Groups[1].Value |> Encoding.UTF8.GetString

[<Tests>]
let processTreeTests =
    testList
        "Fuaran.UI.Renderer.Web — a browser's folder is deleted once its helper processes have gone"
        [ if OperatingSystem.IsWindows() then
              test "a child that outlives its parent and holds a file does not fail the delete" {
                  use tmp = Fuaran.UI.Testing.TempDir.create "process-tree"
                  // `cmd` waits for a line of input, so it starts nothing before it is tracked, and then
                  // returns at once. `ping` holds the file for about three seconds, which is longer than
                  // the directory's delete is retried.
                  let psi =
                      Diagnostics.ProcessStartInfo(
                          "cmd.exe",
                          "/d /c set /p go=& start /b ping -n 4 127.0.0.1 > held.txt",
                          WorkingDirectory = tmp.Path,
                          RedirectStandardInput = true,
                          UseShellExecute = false,
                          CreateNoWindow = true
                      )

                  use p =
                      match Diagnostics.Process.Start psi with
                      | null -> failwith "cmd.exe did not start"
                      | started -> started

                  use _tree = ProcessTree.track p
                  p.StandardInput.WriteLine "go"
                  Expect.isTrue (p.WaitForExit 30000) "the parent exits"

                  Expect.throws
                      (fun () -> IO.File.Delete(IO.Path.Combine(tmp.Path, "held.txt")))
                      "the child still holds the file"
              } ]

[<Tests>]
let modalDismissBrowserTests =
    testList
        "Fuaran.UI.Renderer.Web — a modal dismisses on its backdrop, not on a click inside it (Phase 2572)"
        [ test
              "in a real browser: a field click keeps the modal open, the backdrop dismisses, a fixed modal ignores both" {
              let verdict = Json.JsonDocument.Parse(ModalBrowser.run ()).RootElement
              let mutable error = Unchecked.defaultof<Json.JsonElement>

              if verdict.TryGetProperty("error", &error) then
                  failtestf "the page harness failed: %s" (error.GetString())

              let case (name: string) =
                  let c = verdict.GetProperty name

                  if c.TryGetProperty("error", &error) then
                      failtestf "%s: %s" name (error.GetString())

                  c

              let d = case "dismissable"

              Expect.equal
                  (d.GetProperty("afterInside").GetInt32())
                  0
                  "a click into the field, typing, and a click on the dialog dismiss nothing"

              Expect.isFalse (d.GetProperty("hiddenAfterInside").GetBoolean()) "the modal is still open"
              Expect.equal (d.GetProperty("value").GetString()) "ada@example.org" "the field holds what was typed"

              Expect.equal
                  (d.GetProperty("afterBackdrop").GetInt32())
                  1
                  "a click on the backdrop of a dismissable modal dismisses it once"

              Expect.equal
                  (d.GetProperty("channels").[0].GetString())
                  "dismissed"
                  "the dismissal is the modal's own onDismiss"

              let f = case "fixed"
              Expect.equal (f.GetProperty("afterInside").GetInt32()) 0 "a non-dismissable modal: the field click"
              Expect.equal (f.GetProperty("value").GetString()) "ada@example.org" "the field holds what was typed"
              Expect.equal (f.GetProperty("afterBackdrop").GetInt32()) 0 "a non-dismissable modal ignores its backdrop"
          } ]

// ─── Phase 2859 — a local buffer flushed on submit commits once ─────────────
//
// Browser-driven twin over the embedded bundle (`Fuaran.UI.Renderer.Web`):
// one `OnSubmit` local input with `commitTo`, three typed values (`a`, `ab`,
// `abc`), one submit, the commits counted; and an unmount followed by a
// broadcast commits nothing. (The Fable client renderer's `LocalBindings.fs`
// itself is proved in `tests/fable-render/LocalBindingsSubmitTests.fs`.)

module private LocalSubmitBrowser =
    open System.Diagnostics
    open System.IO

    let tree =
        """{"id":"local-submit-form","kind":{"$type":"Form","fields":[{"id":"local-name","kind":{"$type":"Text","onChange":"<closure>","value":{"$type":"Local","commitTo":"saved","flushOn":{"$type":"OnSubmit"},"format":"<closure>","initialFrom":{"$type":"Static","value":""},"parse":"<closure>"}},"label":"Name"}],"onSubmit":{"$type":"Notify","channel":"submitted","payload":"ok"},"submitLabel":"Save"}}"""

    let harness =
        """
(function () {
  var done = function (r) { document.body.setAttribute('data-fuaran-results', btoa(JSON.stringify(r))); };
  var type = function (input, text) {
    input.focus();
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(input, text);
    input.dispatchEvent(new Event('input', { bubbles: true }));
  };
  var later = function (fn) { setTimeout(fn, 20); };
  var waitFor = function (pred, fn, n) { n = n || 0; if (pred() || n > 200) fn(); else setTimeout(function () { waitFor(pred, fn, n + 1); }, 25); };
  try {
    var json = document.getElementById('fuaran-data').textContent;
    var el = document.createElement('div');
    document.body.appendChild(el);
    var commits = [];
    var notes = [];
    var handle = FuaranRenderer.mount(el, json, {
      runtime: { setState: function (k, v) { commits.push({ key: k, value: v }); } },
      onNotify: function (channel) { notes.push(channel); },
      onError: function (m) { done({ error: m }); }
    });
    waitFor(function () { return !!el.querySelector('input#local-name'); }, function () {
      var input = el.querySelector('input#local-name');
      var form = el.querySelector('form');
      if (!input || !form) {
        done({ error: 'form did not render: ' + el.innerHTML.slice(0, 300) });
        handle.unmount();
        return;
      }
      type(input, 'a');
      later(function () {
        type(input, 'ab');
        later(function () {
          type(input, 'abc');
          later(function () {
            form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
            later(function () {
              var afterSubmit = commits.slice();
              var afterNotes = notes.slice();
              handle.unmount();
              later(function () {
                window.dispatchEvent(new CustomEvent('fuaran-form-commit'));
                later(function () {
                  done({
                    commits: afterSubmit,
                    notes: afterNotes,
                    afterUnmountDelta: commits.length - afterSubmit.length
                  });
                });
              });
            });
          });
        });
      });
    });
  } catch (e) { done({ error: String(e && e.stack || e) }); }
})();
"""

    let run () =
        let browser = ModalBrowser.browserPath ()

        use tmp = Fuaran.UI.Testing.TempDir.create "local-submit-browser"
        let dir = tmp.Path

        File.WriteAllBytes(Path.Combine(dir, "fuaran-renderer.js"), Assets.read Assets.rendererScript)
        File.WriteAllBytes(Path.Combine(dir, "fuaran-reference.css"), Assets.read Assets.referenceStylesheet)

        let page =
            "<!doctype html><html><head><meta charset=\"utf-8\">"
            + "<link rel=\"stylesheet\" href=\"fuaran-reference.css\">"
            + "<script src=\"fuaran-renderer.js\"></script></head><body>"
            + "<script type=\"application/json\" id=\"fuaran-data\">"
            + tree.Replace("</", "<\\/")
            + "</script><script>"
            + harness
            + "</script></body></html>"

        let file = Path.Combine(dir, "page.html")
        File.WriteAllText(file, page, UTF8Encoding(false))

        let psi = ProcessStartInfo(browser)

        for a in
            [ "--headless=new"
              "--disable-gpu"
              "--no-sandbox"
              "--no-first-run"
              "--no-default-browser-check"
              "--disable-extensions"
              "--disable-background-networking"
              "--disable-sync"
              "--disable-component-update"
              "--virtual-time-budget=10000"
              "--user-data-dir=" + Path.Combine(dir, "profile")
              "--dump-dom"
              Uri(file).AbsoluteUri ] do
            psi.ArgumentList.Add a

        psi.RedirectStandardOutput <- true
        psi.RedirectStandardError <- true
        psi.UseShellExecute <- false
        psi.CreateNoWindow <- true
        psi.Environment.Remove "__COMPAT_LAYER" |> ignore

        use p =
            match Process.Start psi with
            | null -> failwithf "the browser at '%s' did not start" browser
            | started -> started

        use _tree = ProcessTree.track p

        let stderr = p.StandardError.ReadToEndAsync()
        let stdout = p.StandardOutput.ReadToEnd()

        if not (p.WaitForExit 120000) then
            p.Kill true
            failwith "the browser did not exit within 120s"

        let m =
            RegularExpressions.Regex.Match(stdout, "data-fuaran-results=\"([A-Za-z0-9+/=]*)\"")

        if not m.Success then
            let e = stderr.Result

            failwithf
                "the page reported no verdict (exit %d); the browser said:\n%s"
                p.ExitCode
                (e.Substring(max 0 (e.Length - 2000)))

        Convert.FromBase64String m.Groups[1].Value |> Encoding.UTF8.GetString

[<Tests>]
let localSubmitBrowserTests =
    testList
        "Fuaran.UI.Renderer.Web — a local buffer flushed on submit commits once (Phase 2859)"
        [ test
              "in a real browser: three typed values and one submit commit once with the last value, and unmount commits nothing" {
              let verdict = Json.JsonDocument.Parse(LocalSubmitBrowser.run ()).RootElement
              let mutable error = Unchecked.defaultof<Json.JsonElement>

              if verdict.TryGetProperty("error", &error) then
                  failtestf "the page harness failed: %s" (error.GetString())

              let commits = verdict.GetProperty("commits")
              Expect.equal (commits.GetArrayLength()) 1 "one submit commits once"
              Expect.equal (commits.[0].GetProperty("key").GetString()) "saved" "writes to commitTo key"
              Expect.equal (commits.[0].GetProperty("value").GetString()) "abc" "commits the last typed value"

              let notes = verdict.GetProperty("notes")
              Expect.equal (notes.GetArrayLength()) 1 "form onSubmit fires once"
              Expect.equal (notes.[0].GetString()) "submitted" "form onSubmit channel"

              Expect.equal (verdict.GetProperty("afterUnmountDelta").GetInt32()) 0 "an unmounted input commits nothing"
          } ]

module private CheckboxAxBrowser =
    open System.Diagnostics
    open System.IO
    open System.Net
    open System.Net.Http
    open System.Net.Sockets
    open System.Net.WebSockets
    open System.Threading

    let private sendCdp (ws: ClientWebSocket) (id: int) (methodName: string) : Json.JsonDocument =
        let payload = sprintf """{"id":%d,"method":"%s"}""" id methodName
        let bytes = Encoding.UTF8.GetBytes payload

        ws
            .SendAsync(ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None)
            .GetAwaiter()
            .GetResult()

        let buf = Array.zeroCreate<byte> 65536
        use ms = new MemoryStream()
        let mutable reply: Json.JsonDocument option = None

        while reply.IsNone do
            let res =
                ws.ReceiveAsync(ArraySegment<byte>(buf), CancellationToken.None).GetAwaiter().GetResult()

            ms.Write(buf, 0, res.Count)

            if res.EndOfMessage then
                let msg = Encoding.UTF8.GetString(ms.ToArray())
                ms.SetLength 0L
                let doc = Json.JsonDocument.Parse msg
                let mutable idProp = Unchecked.defaultof<Json.JsonElement>

                if doc.RootElement.TryGetProperty("id", &idProp) && idProp.GetInt32() = id then
                    reply <- Some doc
                else
                    doc.Dispose()

        reply.Value

    /// Mount a tree in a real Chromium-family browser and read every node of
    /// `roleName` from Chromium's accessibility tree via CDP
    /// `Accessibility.getFullAXTree`.
    let readAxNamesByRole (roleName: string) (treeJson: string) (expectedCount: int) : string list =
        let browser = ModalBrowser.browserPath ()
        use tmp = Fuaran.UI.Testing.TempDir.create "checkbox-ax-browser"
        let dir = tmp.Path

        File.WriteAllBytes(Path.Combine(dir, "fuaran-renderer.js"), Assets.read Assets.rendererScript)

        let page =
            "<!doctype html><html><head><meta charset=\"utf-8\">"
            + "<script src=\"fuaran-renderer.js\"></script></head><body>"
            + "<script type=\"application/json\" id=\"fuaran-data\">"
            + treeJson.Replace("</", "<\\/")
            + "</script><script>"
            + "(function(){var el=document.createElement('div');document.body.appendChild(el);"
            + "FuaranRenderer.mount(el,document.getElementById('fuaran-data').textContent,{});})();"
            + "</script></body></html>"

        let file = Path.Combine(dir, "page.html")
        File.WriteAllText(file, page, UTF8Encoding(false))

        let strOf (el: Json.JsonElement) : string =
            match el.GetString() with
            | null -> ""
            | s -> s

        let listener = new TcpListener(IPAddress.Loopback, 0)
        listener.Start()
        let port = (listener.LocalEndpoint :?> IPEndPoint).Port
        listener.Stop()

        let psi = ProcessStartInfo(browser)

        for a in
            [ "--headless=new"
              sprintf "--remote-debugging-port=%d" port
              "--disable-gpu"
              "--no-sandbox"
              "--no-first-run"
              "--no-default-browser-check"
              "--disable-extensions"
              "--disable-background-networking"
              "--disable-sync"
              "--disable-component-update"
              "--user-data-dir=" + Path.Combine(dir, "profile")
              Uri(file).AbsoluteUri ] do
            psi.ArgumentList.Add a

        psi.UseShellExecute <- false
        psi.CreateNoWindow <- true
        psi.Environment.Remove "__COMPAT_LAYER" |> ignore

        use p =
            match Process.Start psi with
            | null -> failwithf "the browser at '%s' did not start" browser
            | started -> started

        use _tree = ProcessTree.track p
        use http = new HttpClient()
        let mutable wsUrl: string option = None
        let mutable attempt = 0

        while wsUrl.IsNone && attempt < 60 do
            Thread.Sleep 150
            attempt <- attempt + 1

            try
                let json =
                    http.GetStringAsync(sprintf "http://127.0.0.1:%d/json/list" port).GetAwaiter().GetResult()

                use doc = Json.JsonDocument.Parse json

                for item in doc.RootElement.EnumerateArray() do
                    let mutable t = Unchecked.defaultof<Json.JsonElement>
                    let mutable u = Unchecked.defaultof<Json.JsonElement>
                    let mutable ws = Unchecked.defaultof<Json.JsonElement>

                    if
                        wsUrl.IsNone
                        && item.TryGetProperty("type", &t)
                        && strOf t = "page"
                        && item.TryGetProperty("url", &u)
                        && (strOf u).StartsWith("file://", StringComparison.OrdinalIgnoreCase)
                        && item.TryGetProperty("webSocketDebuggerUrl", &ws)
                    then
                        wsUrl <- Some(strOf ws)
            with _ ->
                ()

        let targetWs =
            match wsUrl with
            | Some u -> u
            | None -> failwith "no CDP page target became reachable"

        use ws = new ClientWebSocket()
        ws.ConnectAsync(Uri targetWs, CancellationToken.None).GetAwaiter().GetResult()
        use _en = sendCdp ws 1 "Accessibility.enable"

        let mutable names: string list = []
        let mutable poll = 0

        while names.Length < expectedCount && poll < 40 do
            Thread.Sleep 100
            poll <- poll + 1
            use ax = sendCdp ws (poll + 1) "Accessibility.getFullAXTree"
            let nodes = ax.RootElement.GetProperty("result").GetProperty("nodes")

            names <-
                [ for node in nodes.EnumerateArray() do
                      let mutable role = Unchecked.defaultof<Json.JsonElement>
                      let mutable rv = Unchecked.defaultof<Json.JsonElement>

                      if
                          node.TryGetProperty("role", &role)
                          && role.TryGetProperty("value", &rv)
                          && strOf rv = roleName
                      then
                          let mutable nameProp = Unchecked.defaultof<Json.JsonElement>
                          let mutable nv = Unchecked.defaultof<Json.JsonElement>

                          if node.TryGetProperty("name", &nameProp) && nameProp.TryGetProperty("value", &nv) then
                              strOf nv
                          else
                              "" ]

        if not p.HasExited then
            p.Kill true
            p.WaitForExit 10000 |> ignore

        names

    let readCheckboxAxNames (treeJson: string) (expectedCount: int) : string list =
        readAxNamesByRole "checkbox" treeJson expectedCount

[<Tests>]
let gridCheckboxAxBrowserTests =
    testList
        "Fuaran.UI.Renderer.Web — DataGrid checkbox cells have row-distinct accessible names in Chromium AXTree (Phase 2860)"
        [ test "in a real browser: every DataGrid checkbox has a non-empty accessible name that differs between rows" {
              let tree =
                  """{"id":"g","kind":{"$type":"DataGrid","columns":[{"kind":{"$type":"Checkbox","get":"<closure>"},"label":"Select"},{"field":"name","kind":{"$type":"Text"},"label":"Name"}],"rowKeyField":"id","source":{"$type":"State","defaultValue":[{"id":"r1","name":"Alpha"},{"id":"r2","name":"Beta"}],"key":"rows"}}}"""

              let axNames = CheckboxAxBrowser.readCheckboxAxNames tree 2
              Expect.equal axNames [ "Select, Alpha"; "Select, Beta" ] "AXTree exposes header + identifying cell"
              Expect.equal (Set.ofList axNames).Count 2 "accessible names differ between rows"
          } ]

[<Tests>]
let modalDialogAxBrowserTests =
    testList
        "Fuaran.UI.Renderer.Web — an open Modal exposes exactly one named dialog in Chromium AXTree (Phase 2877)"
        [ test "in a real browser: open modal with heading exposes one dialog named by its heading" {
              let tree =
                  """{"id":"modal-1","kind":{"$type":"Modal","children":[{"id":"markdown-1","kind":{"$type":"Markdown","text":"Updated hourly."}}],"heading":"Confirm","onDismiss":{"$type":"Chain","ops":[]},"open":{"$type":"Static","value":true}}}"""

              let axNames = CheckboxAxBrowser.readAxNamesByRole "dialog" tree 1
              Expect.equal axNames [ "Confirm" ] "AXTree exposes exactly one dialog named Confirm"
          }

          test
              "in a real browser: confirm modal with node-level Accessibility exposes one dialog with its label (no nested dialog)" {
              let tree =
                  """{"accessibility":{"label":{"$type":"Static","value":"Confirm deletion"},"role":"Dialog"},"id":"confirm-del","kind":{"$type":"Modal","children":[{"id":"markdown-del","kind":{"$type":"Markdown","text":"This cannot be undone."}}],"heading":"Confirm","onDismiss":{"$type":"Chain","ops":[]},"open":{"$type":"Static","value":true}}}"""

              let axNames = CheckboxAxBrowser.readAxNamesByRole "dialog" tree 1
              Expect.equal axNames [ "Confirm deletion" ] "AXTree exposes exactly one dialog named Confirm deletion"
          } ]
