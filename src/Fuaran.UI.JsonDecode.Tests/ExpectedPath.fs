module Fuaran.UI.JsonDecode.Tests.ExpectedPath

// ============================================================================
//  The ONE `expectedPath` match every corpus family in this suite asserts with
//  (fuaran#2381): the reject, envelope, elicitation and card legs, and the
//  emit-time self-checks in `Corpus.fs`.
//
//  WIRE_FORMAT §6: an `expectedPath` is a prefix of the reported path at a
//  SEGMENT boundary, so it matches the whole path or the path followed by `.`
//  or `[`. A plain string prefix is wrong: `$.kind.label` would accept `$.kind.labels`,
//  `$.kind.map.40` would accept `$.kind.map.404`, and `$.kind.items` would
//  accept `$.kind.itemsX`. The comparison is ordinal.
// ============================================================================

open Expecto

/// Whether `path` is `expected` itself, or `expected` followed by a further segment.
let extends (path: string) (expected: string) : bool =
    path = expected
    || (path.StartsWith(expected, System.StringComparison.Ordinal)
        && (path.[expected.Length] = '.' || path.[expected.Length] = '['))

[<Tests>]
let extendsTests =
    testCase "an expectedPath matches only whole segments" (fun () ->
        Expect.isTrue (extends "$.kind.map.404" "$.kind.map.404") "the whole path"
        Expect.isTrue (extends "$.kind.map.404.tone" "$.kind.map.404") "then a member"
        Expect.isTrue (extends "$.kind.items[0]" "$.kind.items") "then an index"
        Expect.isTrue (extends "$.kind" "$") "the root"
        Expect.isFalse (extends "$.kind.map.404" "$.kind.map.40") "inside a map key"
        Expect.isFalse (extends "$.kind.itemsX" "$.kind.items") "inside a member name"
        Expect.isFalse (extends "$.kind.labels" "$.kind.label") "a sibling key"
        Expect.isFalse (extends "$.kind" "$.kind.map") "a longer expectation")
