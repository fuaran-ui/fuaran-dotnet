module FableLaws.AiWireLaw

// ============================================================================
//  Law 27 (Phase 2780): the AI wire reads and writes one text identically on
//  both pipelines, over the cases `Fuaran.UI.AiTools.Tests/AiWireCases.fs`
//  states.
//
//  The browser read a provider response through `JSON.parse`, which rounds an
//  integer past 2^53, reorders an array-index key, keeps the last of a
//  duplicated one and admits a lone surrogate escape. No .NET suite can see
//  any of those, so the cases are linked here rather than restated.
//
//  Output discipline as everywhere in this harness: ASCII counts and the
//  cases' ASCII names, never the strings themselves. Every line carries the
//  shared `law` prefix, which is what puts it in the byte comparison.
// ============================================================================

module Cases = Fuaran.UI.AiTools.Tests.AiWireCases

type AiWireLaw = { Lines: string list; Violations: int }

let aiWireLaw () : AiWireLaw =
    let refutations = Cases.refutations ()

    let header =
        "law ai-wire cases="
        + string (List.length Cases.cases)
        + " failed="
        + string (List.length refutations)

    { Lines = header :: (refutations |> List.map (fun name -> "law ai-wire refuted: " + name))
      Violations = List.length refutations }
