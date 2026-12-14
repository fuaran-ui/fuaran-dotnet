module Fuaran.UI.JsonDecode.Tests.Limits

// Phase 781 — the decode-side resource limits (`Fuaran.UI.WireLimits`,
// WIRE_FORMAT §21) that make the totality claim true on SHAPE as well as on
// semantics: "a malformed or hostile input yields a structured, typed error,
// never an exception or a hang".
//
// Before these bounds, every walk in the decode stack was plainly recursive with
// no counter. About 200 KB of `[[[[[…` — two bytes per level — produced a
// `StackOverflowException`, which .NET can neither catch nor recover from: the
// process dies and no `DecodeError` is ever returned. So the claim did not fail
// gracefully, it failed by being unobservable.
//
// EVERY hostile payload below is built as a STRING. Constructing one as a nested
// F# value would overflow the stack while BUILDING the input, which proves
// nothing about the decoder and produces a test that cannot distinguish a
// working guard from a broken one.
//
// The pairing matters as much as the rejections: each limit is tested both just
// PAST the bound (typed error) and AT the bound (still decodes). A guard that
// only ever refuses is indistinguishable from a decoder that refuses everything.

open Expecto
open Fuaran.UI
open Fuaran.UI.Ops

/// A canonical-wire `Box` chain `depth` nodes deep with a `Heading` leaf,
/// assembled as text. Matches `CanonicalJson.encodeNode` byte-for-byte on the
/// shape (Ordinal-sorted keys, omit-when-default), so a within-limit chain is a
/// genuinely decodable tree and not merely something the decoder tolerates.
let private boxChain (depth: int) : string =
    let leaf = """{"id":"leaf","kind":{"$type":"Heading","level":1,"text":"x"}}"""

    let mutable acc = leaf

    for i in 1..depth do
        acc <-
            "{\"id\":\"n"
            + string i
            + "\",\"kind\":{\"$type\":\"Box\",\"children\":["
            + acc
            + "],\"layout\":{\"$type\":\"Auto\"},\"role\":\"Group\"}}"

    acc

/// `depth` nested `TreeOp.Batch` ops around an empty innermost `Batch`, so the
/// document holds `depth + 1` nested op objects and no nodes at all — the op
/// nesting axis on its own.
let private batchChain (depth: int) : string =
    let mutable acc = """{"$type":"Batch","ops":[]}"""

    for _ in 1..depth do
        acc <- "{\"$type\":\"Batch\",\"ops\":[" + acc + "]}"

    acc

/// A single `Box` with `childCount` `Heading` children — a tree that is WIDE and
/// only two levels deep, so it isolates the node-count bound from the depth one.
/// Assembled with a `StringBuilder`: at the scale `MaxNodes` sits at, naive
/// string concatenation is quadratic and the test would appear to hang.
let private flatBox (childCount: int) : string =
    let sb = System.Text.StringBuilder()

    sb.Append("{\"id\":\"root\",\"kind\":{\"$type\":\"Box\",\"children\":[")
    |> ignore

    for i in 1..childCount do
        if i > 1 then
            sb.Append(',') |> ignore

        sb
            .Append("{\"id\":\"c")
            .Append(i)
            .Append("\",\"kind\":{\"$type\":\"Heading\",\"level\":1,\"text\":\"x\",\"variant\":\"Standard\"}}")
        |> ignore

    sb.Append("],\"layout\":{\"$type\":\"Auto\"},\"role\":\"Group\"}}") |> ignore
    sb.ToString()

let private expectLimit (label: string) (result: Result<'a, JsonDecode.DecodeError>) =
    match result with
    | Ok _ -> failtestf "%s: expected LIMIT_EXCEEDED but the payload decoded" label
    | Error e ->
        Expect.equal e.Code "LIMIT_EXCEEDED" (sprintf "%s: expected LIMIT_EXCEEDED, got %s (%s)" label e.Code e.Message)

[<Tests>]
let tests =
    testList
        "Fuaran.UI.Ops.JsonDecode — WireLimits (Phase 781)"
        [
          // ─── The original defect ────────────────────────────────────────
          test "a 100k-deep array payload returns a typed error and does not kill the process" {
              // The exact shape from the phase report: ~200 KB of `[[[[[…`.
              // Reaching the assertion at all is half the proof — before the
              // guard this line terminated the test host.
              let hostile = String.replicate 100_000 "[" + String.replicate 100_000 "]"
              expectLimit "100k-deep array" (JsonDecode.decodeNodeObj hostile)
          }

          test "a 100k-deep array payload is refused by decodeOp too" {
              let hostile = String.replicate 100_000 "[" + String.replicate 100_000 "]"
              expectLimit "100k-deep array via decodeOp" (JsonDecode.decodeOp hostile)
          }

          test "a 100k-deep object payload returns a typed error" {
              // Objects nest through a different parser arm than arrays, so the
              // guard has to be on both. `{"a":{"a":{"a": … }}}` unterminated is
              // still refused for DEPTH before it is refused for truncation,
              // because the depth check fires on the way DOWN.
              let hostile =
                  String.replicate 100_000 "{\"a\":" + "1" + String.replicate 100_000 "}"

              expectLimit "100k-deep object" (JsonDecode.decodeNodeObj hostile)
          }

          // ─── Node nesting: MaxDepth ─────────────────────────────────────
          test "a node chain one level past MaxDepth is refused with a typed error" {
              expectLimit "MaxDepth + 1 box chain" (JsonDecode.decodeNodeObj (boxChain (WireLimits.MaxDepth + 1)))
          }

          test "a node chain far past MaxDepth is refused rather than overflowing" {
              // Deep enough to overflow the structural decoder outright (it dies
              // at 186 in Release, 31 in Debug) but shallow enough that the
              // parser's own MaxJsonDepth does not catch it first — so this
              // isolates the decodeNodeAst guard from the parser guard.
              expectLimit "60-deep box chain" (JsonDecode.decodeNodeObj (boxChain 60))
          }

          test "a node chain exactly at MaxDepth still decodes" {
              // The other half: the limit must admit what it claims to admit.
              // `boxChain n` has n Box nodes plus the Heading leaf, so
              // `MaxDepth - 1` boxes is a tree exactly MaxDepth nodes deep.
              match JsonDecode.decodeNodeObj (boxChain (WireLimits.MaxDepth - 1)) with
              | Ok _ -> ()
              | Error e -> failtestf "a tree exactly at MaxDepth was refused: %s at %s — %s" e.Code e.Path e.Message
          }

          // ─── String + array size limits ─────────────────────────────────
          test "a string past MaxStringLength is refused with a typed error" {
              let huge =
                  "{\"id\":\"a\",\"kind\":{\"$type\":\"Heading\",\"level\":1,\"text\":\""
                  + String.replicate (WireLimits.MaxStringLength + 1) "x"
                  + "\",\"variant\":\"Standard\"}}"

              expectLimit "oversize string" (JsonDecode.decodeNodeObj huge)
          }

          // §21.6 — the string bound is measured in CODE POINTS, and the four
          // cases below are the only ones that distinguish that from the two
          // units hosts were actually using. The BMP pair passes under every
          // reading; the ASTRAL pair is the discriminator, and a host counting
          // UTF-16 units (as this one did) or UTF-8 bytes fails the accept half
          // of it while passing everything else.
          //
          // Host-local rather than corpus fixtures, per §21.5: a megabyte of
          // padding committed to a shared repository to assert one integer
          // comparison is a poor trade, and this is not a recursion hazard.
          test "a BMP string of exactly MaxStringLength code points still decodes" {
              let doc =
                  "{\"id\":\"a\",\"kind\":{\"$type\":\"Heading\",\"level\":1,\"text\":\""
                  + String.replicate WireLimits.MaxStringLength "x"
                  + "\",\"variant\":\"Standard\"}}"

              match JsonDecode.decodeNodeObj doc with
              | Ok _ -> ()
              | Error e -> failtestf "a string exactly at MaxStringLength was refused: %s — %s" e.Code e.Message
          }

          test "an ASTRAL string of exactly MaxStringLength code points still decodes" {
              // U+1D11E is one code point and TWO UTF-16 units, so a host counting
              // units sees twice the limit here and refuses a conformant document.
              let doc =
                  "{\"id\":\"a\",\"kind\":{\"$type\":\"Heading\",\"level\":1,\"text\":\""
                  + String.replicate WireLimits.MaxStringLength "\uD834\uDD1E"
                  + "\",\"variant\":\"Standard\"}}"

              match JsonDecode.decodeNodeObj doc with
              | Ok _ -> ()
              | Error e ->
                  failtestf
                      "a string of exactly MaxStringLength ASTRAL code points was refused (%s) — the bound is counting UTF-16 units, not code points: %s"
                      e.Code
                      e.Message
          }

          test "an ASTRAL string past MaxStringLength is refused with a typed error" {
              let doc =
                  "{\"id\":\"a\",\"kind\":{\"$type\":\"Heading\",\"level\":1,\"text\":\""
                  + String.replicate (WireLimits.MaxStringLength + 1) "\uD834\uDD1E"
                  + "\",\"variant\":\"Standard\"}}"

              expectLimit "oversize astral string" (JsonDecode.decodeNodeObj doc)
          }

          test "Embed.srcDoc at MaxStringLength decodes and past MaxStringLength is refused with LIMIT_EXCEEDED" {
              let okDoc =
                  "{\"id\":\"e-lim\",\"kind\":{\"$type\":\"Embed\",\"srcDoc\":\""
                  + String.replicate WireLimits.MaxStringLength "a"
                  + "\",\"title\":\"Max doc\"}}"

              match JsonDecode.decodeNodeObj okDoc with
              | Ok _ -> ()
              | Error e -> failtestf "Embed.srcDoc at MaxStringLength refused (%s): %s" e.Code e.Message

              let badDoc =
                  "{\"id\":\"e-lim-bad\",\"kind\":{\"$type\":\"Embed\",\"srcDoc\":\""
                  + String.replicate (WireLimits.MaxStringLength + 1) "a"
                  + "\",\"title\":\"Too long\"}}"

              expectLimit "Embed.srcDoc past MaxStringLength" (JsonDecode.decodeNodeObj badDoc)
          }

          // ─── §21.7 — the total-payload ceiling ──────────────────────
          //
          // The five structural limits compose multiplicatively, so a document
          // satisfying every one of them can still be arbitrarily large. Each
          // individual check refuses nothing, because each individual check is
          // satisfied.
          test "a document past MaxDocumentBytes is refused with a typed error" {
              let padding = WireLimits.MaxDocumentBytes // ASCII, so 1 byte per char

              let doc =
                  "{\"id\":\"" + String.replicate padding "a" + "\",\"kind\":{\"$type\":\"Box\"}}"

              expectLimit "oversize document" (JsonDecode.decodeNodeObj doc)
          }

          test "MaxDocumentBytes admits a document at exactly MaxNodes" {
              // The constraint that SET this figure: an 8 MiB ceiling would have
              // refused this document, which §21.2 rule 1 requires every host to
              // accept — quietly lowering MaxNodes while leaving its stated value
              // in the table. A ceiling below the node bound's own cost is not a
              // sixth limit, it is a silent redefinition of the fifth.
              let doc = flatBox (WireLimits.MaxNodes - 1)

              Expect.isLessThanOrEqual
                  doc.Length
                  WireLimits.MaxDocumentBytes
                  "a document at exactly MaxNodes must fit inside MaxDocumentBytes"

              match JsonDecode.decodeNodeObj doc with
              | Ok _ -> ()
              | Error e -> failtestf "a document at exactly MaxNodes was refused: %s — %s" e.Code e.Message
          }

          test "an array past MaxArrayLength is refused with a typed error" {
              let elements =
                  String.concat "," (List.replicate (WireLimits.MaxArrayLength + 1) "1")

              let huge = "{\"id\":\"a\",\"kind\":[" + elements + "]}"
              expectLimit "oversize array" (JsonDecode.decodeNodeObj huge)
          }

          // ─── Op nesting: TreeOp.Batch ───────────────────────────────────
          //
          // `decodeOp` is the second public decode entry point and `TreeOp.Batch`
          // makes its decoder self-recursive. The parser's MaxJsonDepth looked
          // like cover — a Batch level costs two JSON levels, so 256 admits only
          // about 127 — and measurably was not: with every other guard in place,
          // 2.6 KB of 100 nested Batches still killed the process outright.
          // These payloads are far inside MaxJsonDepth, so they isolate the op
          // guard from the parser guard.

          test "a Batch nested one level past MaxDepth is refused with a typed error" {
              expectLimit "MaxDepth + 1 batch chain" (JsonDecode.decodeOp (batchChain WireLimits.MaxDepth))
          }

          test "a Batch nested far past MaxDepth is refused rather than overflowing" {
              // 100 levels: the payload measured to kill the process before the
              // op walk was bounded. Reaching the assertion at all is the proof.
              expectLimit "100-deep batch chain" (JsonDecode.decodeOp (batchChain 100))
          }

          test "a Batch nested exactly at MaxDepth still decodes" {
              match JsonDecode.decodeOp (batchChain (WireLimits.MaxDepth - 1)) with
              | Ok _ -> ()
              | Error e -> failtestf "a batch exactly at MaxDepth was refused: %s at %s — %s" e.Code e.Path e.Message
          }

          // ─── Total node count: MaxNodes ─────────────────────────────────
          //
          // A tree can be hostile by being WIDE rather than deep, and depth /
          // string / array limits do not touch that: `MaxArrayLength` bounds one
          // array, not the document. The pair below straddles the ceiling with a
          // single Box whose children array is at exactly `MaxArrayLength`, so
          // only the node total distinguishes them.

          test "a document past MaxNodes is refused with a typed error" {
              expectLimit "MaxNodes + 1" (JsonDecode.decodeNodeObj (flatBox WireLimits.MaxNodes))
          }

          test "a document of exactly MaxNodes still decodes" {
              match JsonDecode.decodeNodeObj (flatBox (WireLimits.MaxNodes - 1)) with
              | Ok _ -> ()
              | Error e -> failtestf "a document of exactly MaxNodes was refused: %s at %s — %s" e.Code e.Path e.Message
          }

          // ─── The limit error is a REFUSAL, not a misdiagnosis ───────────
          test "a limit breach is not reported as invalid JSON" {
              // The distinction is the whole point of the separate code: the
              // input below is perfectly well-formed JSON. Telling an author it
              // is malformed would send them to fix the wrong thing.
              match JsonDecode.decodeNodeObj (boxChain (WireLimits.MaxDepth + 1)) with
              | Ok _ -> failtest "expected a refusal"
              | Error e ->
                  Expect.notEqual e.Code "INVALID_JSON" "a well-formed but over-deep payload is not a syntax error"

                  Expect.isTrue
                      (e.Message.Contains "MaxDepth")
                      (sprintf "the message should name the limit breached; got: %s" e.Message)
          }

          // ─── The expression-carrying steps of Fuaran.Compute 0.43.0 ──────
          // `define` (a function body), `fit` (each predictor and the offset) and
          // `predict` (the same, inside its `fit` document) embed expressions the
          // evaluator reads, so §21.8's bound must reach them as it reaches
          // `derive` and `filter`, or wrapping an expression in one of them would
          // reopen the bypass Phase 1662 closed. Each expression is a `coalesce`
          // over `leaves` leaves: 511 leaves is 512 nodes (inside), 512 is 513.
          test "a define body, a fit term, a fit offset and a predict term count toward the expression bound" {
              let wide (leaf: Fuaran.Compute.ColExpr) (leaves: int) =
                  Fuaran.Compute.Coalesce(List.replicate leaves leaf)

              let node (step: Fuaran.Compute.Transform) =
                  "{\"id\":\"x\",\"kind\":{\"$type\":\"DataGrid\",\"columns\":[],\"rowKeyField\":\"a\",\"source\":{\"$type\":\"Transform\",\"pipeline\":"
                  + Fuaran.Compute.DataFrameCodec.encodePipeline [ step ]
                  + ",\"source\":{\"columns\":{\"a\":{\"validity\":[true],\"values\":[1]}},\"schema\":[{\"name\":\"a\",\"type\":\"int\"}]}}}}"

              let define leaves =
                  Fuaran.Compute.Define
                      { Name = "f"
                        Params = [ { Name = "x"; Default = None } ]
                        Body = wide (Fuaran.Compute.Arg "x") leaves }

              let fitTerm leaves =
                  Fuaran.Compute.FitSpec.ols "a" [ "t", wide (Fuaran.Compute.Col "a") leaves ]

              let fitOffset leaves =
                  { Fuaran.Compute.FitSpec.ols "a" [ "t", Fuaran.Compute.Col "a" ] with
                      Offset = Some(wide (Fuaran.Compute.Col "a") leaves) }

              let predict leaves =
                  Fuaran.Compute.Predict(
                      Fuaran.Compute.PredictSpec.ofTraining (fitTerm leaves) (Fuaran.Core.Ref "training")
                  )

              // Compute 0.45.0 (fuaran#2703): a k-means feature is an expression too.
              let kmeansFeature leaves =
                  Fuaran.Compute.KMeans(
                      Fuaran.Compute.KMeansSpec.create
                          [ "p", Fuaran.Compute.Col "a"; "q", wide (Fuaran.Compute.Col "a") leaves ]
                          2
                          7L
                  )

              let cases =
                  [ "define", define, "$.kind.source.pipeline[0].body"
                    "kmeans feature", kmeansFeature, "$.kind.source.pipeline[0].features[1].expr"
                    "fit term", (fitTerm >> Fuaran.Compute.Fit), "$.kind.source.pipeline[0].predictors[0].expr"
                    "fit offset", (fitOffset >> Fuaran.Compute.Fit), "$.kind.source.pipeline[0].offset"
                    "predict term", predict, "$.kind.source.pipeline[0].fit.predictors[0].expr" ]

              for label, step, path in cases do
                  match JsonDecode.decodeNodeObj (node (step 511)) with
                  | Ok _ -> ()
                  | Error e -> failtestf "%s: 512 nodes was refused: %s at %s — %s" label e.Code e.Path e.Message

                  match JsonDecode.decodeNodeObj (node (step 512)) with
                  | Ok _ -> failtestf "%s: 513 nodes decoded" label
                  | Error e ->
                      Expect.equal e.Code "LIMIT_EXCEEDED" (sprintf "%s: the limit code (%s)" label e.Message)
                      Expect.equal e.Path path (sprintf "%s: the path names the offending member" label)
          }

          // ─── The exact-decimal nodes are counted (Fuaran.Compute 0.36.0) ─
          // `rounded` and `quotient` are new `ColExpr` cases; §21.8's bound must
          // see their operands and their rounding scale (a slot: one leaf), or a
          // pipeline could carry an unbounded expression behind them. Each leaf
          // below is `rounded(col a)` — three nodes — so 170 of them under one
          // `coalesce` is 511 nodes (inside) and 171 is 514 (past the bound).
          test "a rounded node's operand and scale count toward the expression bound" {
              let leaf =
                  Fuaran.Core.Canonical.write
                      Fuaran.Core.Rendering.CrossHost
                      (Fuaran.Compute.DataFrameCodec.encodeExpr (
                          Fuaran.Compute.Rounded(
                              Fuaran.Compute.Col "a",
                              { Scale = Fuaran.Compute.Slot.Lit 2
                                Mode = Fuaran.Compute.RoundingMode.HalfUp }
                          )
                      ))

              let pipeline (leaves: int) =
                  Fixtures.pipelineExprNode "x" "derive" leaf false (leaves + 1)

              Expect.isOk (JsonDecode.decodeNodeObj (pipeline 170)) "511 nodes decodes"
              expectLimit "514 nodes behind rounded" (JsonDecode.decodeNodeObj (pipeline 171))
          }

          test "a quotient node's two operands and scale count toward the expression bound" {
              let leaf =
                  Fuaran.Core.Canonical.write
                      Fuaran.Core.Rendering.CrossHost
                      (Fuaran.Compute.DataFrameCodec.encodeExpr (
                          Fuaran.Compute.Quotient(
                              Fuaran.Compute.Col "a",
                              Fuaran.Compute.Col "a",
                              { Scale = Fuaran.Compute.Slot.Param "s"
                                Mode = Fuaran.Compute.RoundingMode.HalfEven }
                          )
                      ))

              // four nodes a leaf: 127 leaves is 509, 128 is 513.
              let pipeline (leaves: int) =
                  Fixtures.pipelineExprNode "x" "derive" leaf false (leaves + 1)

              Expect.isOk (JsonDecode.decodeNodeObj (pipeline 127)) "509 nodes decodes"
              expectLimit "513 nodes behind quotient" (JsonDecode.decodeNodeObj (pipeline 128))
          }

          // ─── The limits are internally consistent ───────────────────────
          test "MaxJsonDepth admits a MaxDepth-deep tree of any shape" {
              // A tree level costs several JSON levels (a Box costs 3; the
              // worst-shaped kinds about 5). If MaxJsonDepth were set below
              // 5 * MaxDepth, the syntactic bound would refuse legitimate trees
              // BEFORE the node bound could give the accurate diagnosis — a
              // silent mis-attribution rather than a visible failure.
              Expect.isGreaterThanOrEqual
                  WireLimits.MaxJsonDepth
                  (5 * WireLimits.MaxDepth)
                  "MaxJsonDepth must leave room for a MaxDepth-deep tree"
          }

          // ─── Phase 3035 (§21.5 / §21.12) — Shape.Group + Binding depth + shared limits/ corpus ─
          test "Shape.Group nesting admits MaxDepth and rejects MaxDepth + 1 with LIMIT_EXCEEDED" {
              Expect.isOk
                  (JsonDecode.decodeNodeObj (Fixtures.shapeGroupChain WireLimits.MaxDepth))
                  "Shape.Group at MaxDepth (24) decodes"

              expectLimit
                  "Shape.Group at MaxDepth + 1 (25)"
                  (JsonDecode.decodeNodeObj (Fixtures.shapeGroupChain (WireLimits.MaxDepth + 1)))
          }

          test "Binding nesting admits MaxDepth and rejects MaxDepth + 1 with LIMIT_EXCEEDED" {
              Expect.isOk
                  (JsonDecode.decodeNodeObj (Fixtures.bindingLocalChain WireLimits.MaxDepth))
                  "Binding.Local at MaxDepth (24) decodes"

              expectLimit
                  "Binding.Local at MaxDepth + 1 (25)"
                  (JsonDecode.decodeNodeObj (Fixtures.bindingLocalChain (WireLimits.MaxDepth + 1)))
          }

          test "shared wire-format-fixtures/limits decode vectors match §21 expectations" {
              match Fuaran.Tests.CorpusRoot.tryFind () with
              | None -> ()
              | Some root ->
                  let read (name: string) =
                      System.IO.File.ReadAllText(System.IO.Path.Combine(root, "limits", name))

                  expectLimit
                      "limits/shape-group-over-max-depth.json"
                      (JsonDecode.decodeNodeObj (read "shape-group-over-max-depth.json"))

                  expectLimit
                      "limits/binding-over-max-depth.json"
                      (JsonDecode.decodeNodeObj (read "binding-over-max-depth.json"))

                  for okFile in
                      [ "fragment-dag-explosion.json"
                        "fragment-dag-within-budget.json"
                        "fragment-cycle.json"
                        "skeleton-cumulative-over-limit.json"
                        "skeleton-cumulative-via-fragment.json"
                        "skeleton-cumulative-within-limit.json" ] do
                      Expect.isOk
                          (JsonDecode.decodeNodeObj (read okFile))
                          (sprintf "limits/%s must decode structurally" okFile)
          } ]
