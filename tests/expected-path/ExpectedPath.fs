// ============================================================================
//  The ONE `expectedPath` match (fuaran#2381), DECLARED ONCE here and linked
//  (not copied) into every F# suite that asserts a corpus refusal's position:
//  the JsonDecode families and their emit-time self-checks, and the teleport
//  reject leg. Its unit test lives in `Fuaran.UI.JsonDecode.Tests`.
//
//  WIRE_FORMAT §6: an `expectedPath` is a prefix of the reported path at a
//  SEGMENT boundary, so it matches the whole path or the path followed by `.`
//  or `[`. A host may report a position deeper than the corpus's stated slot.
//  A plain string prefix is wrong: `$.kind.label` would accept `$.kind.labels`,
//  `$.kind.map.40` would accept `$.kind.map.404`, and `$.kind.items` would
//  accept `$.kind.itemsX`. The comparison is ordinal.
// ============================================================================

module Fuaran.Tests.ExpectedPath

/// Whether `path` is `expected` itself, or `expected` followed by a further segment.
let extends (path: string) (expected: string) : bool =
    path = expected
    || (path.StartsWith(expected, System.StringComparison.Ordinal)
        && (path.[expected.Length] = '.' || path.[expected.Length] = '['))
