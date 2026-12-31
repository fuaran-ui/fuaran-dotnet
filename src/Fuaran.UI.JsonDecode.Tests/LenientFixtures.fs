module Fuaran.UI.JsonDecode.Tests.LenientFixtures

// ============================================================================
//  Lenient-ingest fixture corpus (data form) — WIRE_FORMAT §16.
//
//  Each entry pairs a §16 SHORTHAND input with its VERBOSE canonical twin.
//  `Corpus.emit` decodes BOTH, asserts they re-encode byte-identically (the
//  §16 normalization law: `encode(decode(shorthand)) == encode(decode(verbose))`),
//  and writes `lenient/<id>.json` (the shorthand input) + the canonical bytes
//  as `lenient/<id>.expected.json`, with manifest kind `lenient-accept`.
//
//  This is what makes §16 a HOST-ENFORCEABLE contract rather than spec prose:
//  a conformant host MUST decode the shorthand input and re-encode to exactly
//  the expected bytes — a host that rejects the shorthand fails loudly, and a
//  host that decodes it to something else fails the byte comparison. (Before
//  this family existed, §16 lived only in per-host unit tests, so a host could
//  silently diverge while passing full corpus certification.)
//
//  §16 shorthand 1 (bare-string TextSource) needs fixtures; the node-level
//  shorthand 2 (omitted `state`/`style`/`accessibility`) is exercised by every
//  canonical round-trip fixture. Phase 460 extends shorthand 2 to the per-field
//  STYLISTIC slots (`format`/`tone`/`weight`/`emphasis`/`width`): the encoder now
//  omits each at its identity default, and explicit-default / lenient-alias inputs
//  decode-and-canonicalise to the minimal form — pinned by the `lenient-460-*`
//  fixtures below (so a second host must match, not just the F# reference).
//
//  Phase 429 adds a second family — LEGACY-FORM read-compat: the pre-429
//  encoder collapsed slot-typed `Binding.Static` payloads to `"<opaque>"`
//  (and empty lists / `None` to `null`, the F# boxes-to-null asymmetry).
//  Those wire forms stay decode-accepted indefinitely; these fixtures pin
//  that a conformant host decodes them and normalises to the typed forms
//  (the placeholder array / typed empty) — the same accept-and-canonicalise
//  law as §16, applied to superseded wire dialects.
// ============================================================================

type LenientFixture =
    {
        /// Corpus filename stem (`lenient/<id>.json`) + manifest id.
        Id: string
        /// The §16 shorthand form — what a token-frugal AI author emits.
        LenientJson: string
        /// The verbose canonical twin — what the strict encoder would emit for
        /// the same value. The emitter derives the expected bytes from this and
        /// asserts the two decode identically.
        VerboseJson: string
        /// Human-readable corpus/manifest description.
        Description: string
    }

let all: LenientFixture list =
    [
      // ─── fuaran#665 — legacy rows sentinel read-compat ───────────────────
      // Every pre-665 emission carried grid/chart rows as the residual
      // `"<opaque>"` sentinel. The sentinel stays decode-accepted INDEFINITELY
      // and normalises to the typed empty feed (`[]`) — the same
      // accept-and-canonicalise law as the Phase 429 legacy forms.
      { Id = "lenient-665-rows-opaque-sentinel"
        LenientJson =
          """{"id":"len-rows-opq","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"}],"rowKeyField":"dept","source":{"$type":"State","defaultValue":"<opaque>","key":"rows"}}}"""
        VerboseJson =
          """{"id":"len-rows-opq","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"}],"rowKeyField":"dept","source":{"$type":"State","defaultValue":[],"key":"rows"}}}"""
        Description =
          "fuaran#665 read-compat: the legacy \"<opaque>\" rows sentinel decodes to the empty typed feed and re-encodes as []" }

      // ─── 0.2.3 / fuaran-core#88 — Transform embedded-source shorthands ──
      // Core's lenient columnar ingest surfaces at the Transform slot: an
      // embedded source may omit `schema` (inferred from the cells) and a
      // column may ride as a bare array (all-present validity).
      { Id = "lenient-transform-schemaless"
        LenientJson =
          """{"id":"len-tf-s","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"}],"rowKeyField":"dept","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"amount":{"validity":[true,true],"values":[100,200]},"dept":{"validity":[true,true],"values":["ops","eng"]}}}}}}"""
        VerboseJson =
          """{"id":"len-tf-s","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"}],"rowKeyField":"dept","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"amount":{"validity":[true,true],"values":[100,200]},"dept":{"validity":[true,true],"values":["ops","eng"]}},"schema":[{"name":"amount","type":"int"},{"name":"dept","type":"string"}]}}}}"""
        Description =
          "fuaran-core#88 — an embedded Transform source may omit schema; column types infer from the cells (int/float/bool/string only)" }

      { Id = "lenient-transform-bare-columns"
        LenientJson =
          """{"id":"len-tf-b","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"}],"rowKeyField":"dept","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"amount":[100,200],"dept":["ops","eng"]}}}}}"""
        VerboseJson =
          """{"id":"len-tf-b","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"}],"rowKeyField":"dept","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"amount":{"validity":[true,true],"values":[100,200]},"dept":{"validity":[true,true],"values":["ops","eng"]}},"schema":[{"name":"amount","type":"int"},{"name":"dept","type":"string"}]}}}}"""
        Description =
          "fuaran-core#88 — bare-array columns are the just-the-data shorthand (all-present validity); the wrapped form stays canonical" }

      // ─── 0.2.4 / fuaran-core#89 — flat filter-step coercion ─────────────
      { Id = "lenient-transform-flat-filter"
        LenientJson =
          """{"id":"len-tf-f","kind":{"$type":"DataGrid","columns":[{"field":"variety","kind":{"$type":"Text"},"label":"Variety"}],"rowKeyField":"variety","source":{"$type":"Transform","params":[{"from":{"$type":"Filter","name":"variety"},"name":"variety"}],"pipeline":[{"$type":"filter","column":"variety","op":"eq","param":"variety"}],"source":{"columns":{"variety":["Pinot","Chardonnay"]}}}}}"""
        VerboseJson =
          """{"id":"len-tf-f","kind":{"$type":"DataGrid","columns":[{"field":"variety","kind":{"$type":"Text"},"label":"Variety"}],"rowKeyField":"variety","source":{"$type":"Transform","params":[{"from":{"$type":"Filter","name":"variety"},"name":"variety"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"variety"},"op":"eq","right":{"$type":"param","name":"variety"}}}],"source":{"columns":{"variety":{"validity":[true,true],"values":["Pinot","Chardonnay"]}},"schema":[{"name":"variety","type":"string"}]}}}}"""
        Description =
          "fuaran-core#89 — the flat filter step {column, op, param} coerces to the canonical nested predicate" }

      // ─── 0.2.5 / fuaran-core#90 — the search-chip prior (flat `contains`) ─
      { Id = "lenient-transform-flat-contains"
        LenientJson =
          """{"id":"len-tf-c","kind":{"$type":"DataGrid","columns":[{"field":"desk","kind":{"$type":"Text"},"label":"Desk"}],"rowKeyField":"desk","source":{"$type":"Transform","params":[{"from":{"$type":"Filter","name":"q"},"name":"q"}],"pipeline":[{"$type":"filter","column":"desk","op":"contains","param":"q"}],"source":{"columns":{"desk":["A1","B2"]}}}}}"""
        VerboseJson =
          """{"id":"len-tf-c","kind":{"$type":"DataGrid","columns":[{"field":"desk","kind":{"$type":"Text"},"label":"Desk"}],"rowKeyField":"desk","source":{"$type":"Transform","params":[{"from":{"$type":"Filter","name":"q"},"name":"q"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"desk"},"op":"contains","right":{"$type":"param","name":"q"}}}],"source":{"columns":{"desk":{"validity":[true,true],"values":["A1","B2"]}},"schema":[{"name":"desk","type":"string"}]}}}}"""
        Description =
          "fuaran-core#90 — the text-search prior: a flat contains step coerces to the canonical nested predicate" }

      // ─── 0.2.6 / fuaran-core#92 — pipeline-step field aliases (pilot-4 census) ─
      { Id = "lenient-transform-step-aliases"
        LenientJson =
          """{"id":"len-tf-a","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"}],"rowKeyField":"dept","source":{"$type":"Transform","pipeline":[{"$type":"groupBy","by":["dept"],"aggregations":[{"column":"salary","op":"avg","as":"avgPay"}]},{"$type":"sort","keys":[{"column":"avgPay","descending":true}]},{"$type":"limit","count":3}],"source":{"columns":{"dept":["ops","eng"],"salary":[100,200]}}}}}"""
        VerboseJson =
          """{"id":"len-tf-a","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"}],"rowKeyField":"dept","source":{"$type":"Transform","pipeline":[{"$type":"groupBy","aggs":[{"fn":"mean","name":"avgPay","of":"salary"}],"keys":["dept"]},{"$type":"sort","by":[{"column":"avgPay","dir":"desc"}]},{"$type":"limit","n":3,"offset":0}],"source":{"columns":{"dept":{"validity":[true,true],"values":["ops","eng"]},"salary":{"validity":[true,true],"values":[100,200]}},"schema":[{"name":"dept","type":"string"},{"name":"salary","type":"int"}]}}}}"""
        Description =
          "fuaran-core#92 — the SQL/pandas step-field spellings (by/aggregations/op/as/avg, keys/descending, count) coerce to the canonical fields. The sort key's `column` is no longer one of them: `0.28.0` made that spelling CANONICAL and `col` the alias, so the verbose twin here moved with it" }

      // ─── 0.2.6 — CumulSum rename (legacy cumSum admitted) ────────────────
      { Id = "lenient-window-cumsum-legacy"
        LenientJson =
          """{"id":"len-w-cs","kind":{"$type":"DataGrid","columns":[{"field":"running","kind":{"$type":"Text"},"label":"Running"}],"rowKeyField":"running","source":{"$type":"Transform","pipeline":[{"$type":"window","as":"running","fn":"cumSum","of":"salary","orderBy":[{"col":"salary","dir":"asc"}],"partitionBy":["dept"]}],"source":{"columns":{"dept":["ops","eng"],"salary":[100,200]}}}}}"""
        VerboseJson =
          """{"id":"len-w-cs","kind":{"$type":"DataGrid","columns":[{"field":"running","kind":{"$type":"Text"},"label":"Running"}],"rowKeyField":"running","source":{"$type":"Transform","pipeline":[{"$type":"window","as":"running","fn":"cumulSum","of":"salary","orderBy":[{"column":"salary","dir":"asc"}],"partitionBy":["dept"]}],"source":{"columns":{"dept":{"validity":[true,true],"values":["ops","eng"]},"salary":{"validity":[true,true],"values":[100,200]}},"schema":[{"name":"dept","type":"string"},{"name":"salary","type":"int"}]}}}}"""
        Description = "2026-07-19 rename — the legacy cumSum window-fn tag coerces to the canonical cumulSum" }

      // ─── 0.28.0 — a column-naming member is spelled out in full ──────────
      // The rename runs the other way from every alias above it: `cols` and
      // `col` were CANONICAL and are now the aliases, so this pair is what
      // pins that a document written before the rename still decodes and
      // re-encodes to the new spelling. All three sites move together because
      // they are one rule and not three: a `project`'s rename list is
      // `columns`, and a sort key's and a window frame-ordering entry's column
      // is `column`. The `col` EXPRESSION's `$type` tag is deliberately absent
      // from that list — it names a KIND of expression rather than a column,
      // so it is untouched, and the `derive` step below carries one precisely
      // so a future reader can see the tag survive the member rename.
      { Id = "lenient-transform-column-member-legacy"
        LenientJson =
          """{"id":"len-tf-col","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"}],"rowKeyField":"dept","source":{"$type":"Transform","pipeline":[{"$type":"derive","expr":{"$type":"col","name":"salary"},"name":"pay"},{"$type":"sort","by":[{"col":"salary","dir":"desc"}]},{"$type":"window","as":"running","fn":"cumulSum","of":"salary","orderBy":[{"col":"salary","dir":"asc"}],"partitionBy":["dept"]},{"$type":"project","cols":[{"a":"dept","b":"dept"},{"a":"running","b":"total"}]}],"source":{"columns":{"dept":{"validity":[true,true],"values":["ops","eng"]},"salary":{"validity":[true,true],"values":[100,200]}},"schema":[{"name":"dept","type":"string"},{"name":"salary","type":"int"}]}}}}"""
        VerboseJson =
          """{"id":"len-tf-col","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"}],"rowKeyField":"dept","source":{"$type":"Transform","pipeline":[{"$type":"derive","expr":{"$type":"col","name":"salary"},"name":"pay"},{"$type":"sort","by":[{"column":"salary","dir":"desc"}]},{"$type":"window","as":"running","fn":"cumulSum","of":"salary","orderBy":[{"column":"salary","dir":"asc"}],"partitionBy":["dept"]},{"$type":"project","columns":[{"a":"dept","b":"dept"},{"a":"running","b":"total"}]}],"source":{"columns":{"dept":{"validity":[true,true],"values":["ops","eng"]},"salary":{"validity":[true,true],"values":[100,200]}},"schema":[{"name":"dept","type":"string"},{"name":"salary","type":"int"}]}}}}"""
        Description =
          "0.28.0 — the pre-rename column-member spellings decode unchanged and re-encode to the spelled-out names: a project step's `cols` becomes `columns`, and a sort key's and a window frame-ordering entry's `col` becomes `column`. The `col` expression tag is NOT a member name and does not move" }

      // ─── 0.2.7 / fuaran-core#93 — expression-spelling aliases ────────────
      // The verbatim tier-a-055 shakedown filter: predicate + expr-level
      // contains over call/lower both sides -> canonical Binary(Contains, ...).
      { Id = "lenient-transform-expr-spellings"
        LenientJson =
          """{"id":"len-tf-sp","kind":{"$type":"DataGrid","columns":[{"field":"name","kind":{"$type":"Text"},"label":"Name"}],"rowKeyField":"name","source":{"$type":"Transform","params":[{"from":{"$type":"Filter","name":"search"},"name":"search"}],"pipeline":[{"$type":"filter","predicate":{"$type":"contains","expr":{"$type":"call","fn":"lower","args":[{"$type":"col","name":"name"}]},"other":{"$type":"call","fn":"lower","args":[{"$type":"param","name":"search"}]}}}],"source":{"columns":{"name":["Mara","Kit"]}}}}}"""
        VerboseJson =
          """{"id":"len-tf-sp","kind":{"$type":"DataGrid","columns":[{"field":"name","kind":{"$type":"Text"},"label":"Name"}],"rowKeyField":"name","source":{"$type":"Transform","params":[{"from":{"$type":"Filter","name":"search"},"name":"search"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"apply","args":[{"$type":"col","name":"name"}],"fn":"lower"},"op":"contains","right":{"$type":"apply","args":[{"$type":"param","name":"search"}],"fn":"lower"}}}],"source":{"columns":{"name":{"validity":[true,true],"values":["Mara","Kit"]}},"schema":[{"name":"name","type":"string"}]}}}}"""
        Description =
          "fuaran-core#93 — predicate/contains-as-$type/call spellings (the tier-a-055 shape) coerce to the canonical nested binary" }

      // ─── 0.2.2 — LVR emphasis style-enum coercion ──────────────────────
      // Pilot-3 trap: the Emphasis style enum written into the LVR BOOL.
      // "Loud" unambiguously means an emphasised row; "Normal"/"Quiet" not.
      { Id = "lenient-022-lvr-emphasis-loud"
        LenientJson =
          """{"id":"len-lvr-e","kind":{"$type":"LabelValueRow","emphasis":"Loud","label":"Total","value":{"$type":"Static","value":412}}}"""
        VerboseJson =
          """{"id":"len-lvr-e","kind":{"$type":"LabelValueRow","label":"Total","value":{"$type":"Static","value":412}},"style":{"emphasis":"Loud"}}"""
        Description =
          "0.2.2 — the Emphasis style-enum string in LabelValueRow's bool slot coerces (Loud→true; Normal/Quiet→false)" }

      { Id = "lenient-022-lvr-emphasis-normal"
        LenientJson =
          """{"id":"len-lvr-n","kind":{"$type":"LabelValueRow","emphasis":"Normal","label":"Adult fiction","value":{"$type":"Static","value":187}}}"""
        VerboseJson =
          """{"id":"len-lvr-n","kind":{"$type":"LabelValueRow","label":"Adult fiction","value":{"$type":"Static","value":187}}}"""
        Description = "0.2.2 — 'Normal' coerces to false, which is the omitted-when-false canonical form" }

      // ─── Phase 596 — symmetric form-field auto-bind ────────────────────
      // The OMITTED-value field is the canonical form; input carrying the
      // explicit auto-shape (`State(field id, typed placeholder)`) decodes to
      // the same value and re-encodes to the omitted bytes.
      { Id = "lenient-596-form-explicit-auto-state"
        LenientJson =
          """{"id":"len-fda","kind":{"$type":"Form","fields":[{"id":"guest-name","kind":{"$type":"Text","value":{"$type":"State","defaultValue":"","key":"guest-name"}},"label":"Name","required":true}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":"Book"}}"""
        VerboseJson =
          """{"id":"len-fda","kind":{"$type":"Form","fields":[{"id":"guest-name","kind":{"$type":"Text"},"label":"Name","required":true}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":"Book"}}"""
        Description =
          "Phase 596 — a form field's explicit auto-shape value (State(field id, placeholder)) normalises to the omitted-value canonical form" }

      // ─── §16.1 bare-string TextSource ───────────────────────────────────
      { Id = "lenient-bare-text-markdown"
        LenientJson = """{"id":"len-md","kind":{"$type":"Markdown","text":"hello *world*"}}"""
        VerboseJson =
          """{"id":"len-md","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"hello *world*"}}}"""
        Description = "Markdown.text as a bare JSON string (§16.1) — the highest-frequency saving" }

      { Id = "lenient-bare-text-heading"
        LenientJson =
          """{"id":"len-h","kind":{"$type":"Heading","level":2,"text":"Quarterly revenue","variant":"Standard"}}"""
        VerboseJson =
          """{"id":"len-h","kind":{"$type":"Heading","level":2,"text":{"$type":"Literal","text":"Quarterly revenue"}}}"""
        Description = "Heading.text as a bare JSON string (§16.1)" }

      { Id = "lenient-bare-text-button-label"
        LenientJson =
          """{"id":"len-btn","kind":{"$type":"Button","label":"Refresh","onClick":{"$type":"Chain","ops":[]},"variant":"Primary"}}"""
        VerboseJson =
          """{"id":"len-btn","kind":{"$type":"Button","label":{"$type":"Literal","text":"Refresh"},"onClick":{"$type":"Chain","ops":[]}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        Description = "Button.label as a bare JSON string (§16.1)" }

      { Id = "lenient-bare-text-callout"
        LenientJson =
          """{"id":"len-call","kind":{"$type":"Callout","body":"Check the numbers","dismissable":false,"heading":"Heads up","tone":"Warning"}}"""
        VerboseJson =
          """{"id":"len-call","kind":{"$type":"Callout","body":{"$type":"Literal","text":"Check the numbers"},"dismissable":false,"heading":{"$type":"Literal","text":"Heads up"}},"style":{"tone":"Warning"}}"""
        Description = "Callout.body (required) + Callout.heading (optional position) as bare strings (§16.1)" }

      // ─── Phase 429 legacy-form read-compat (pre-429 opaque / null Statics) ──
      { Id = "lenient-opaque-static-options"
        LenientJson =
          """{"id":"len-opt","kind":{"$type":"Select","label":{"$type":"Literal","text":"Region"},"source":{"$type":"Static","value":"<opaque>"},"value":{"$type":"Static","value":"<opaque>"}}}"""
        VerboseJson =
          """{"id":"len-opt","kind":{"$type":"Select","label":{"$type":"Literal","text":"Region"},"source":{"$type":"Static","value":[{"label":{"$type":"Literal","text":"<opaque>"},"value":"<opaque>"}]},"value":{"$type":"Static","value":"<opaque>"}}}"""
        Description = "Pre-429 opaque Static options + value decode to the tagged placeholder forms and re-encode typed" }

      { Id = "lenient-null-static-options"
        LenientJson =
          """{"id":"len-nul","kind":{"$type":"Select","label":{"$type":"Literal","text":"Region"},"source":{"$type":"Static","value":null},"value":{"$type":"Static","value":null}}}"""
        VerboseJson =
          """{"id":"len-nul","kind":{"$type":"Select","label":{"$type":"Literal","text":"Region"},"source":{"$type":"Static","value":[]},"value":{"$type":"Static","value":null}}}"""
        Description =
          "Pre-429 boxes-to-null empty options list decodes to the typed empty array (value None stays null)" }

      { Id = "lenient-opaque-static-values"
        LenientJson =
          """{"id":"len-val","kind":{"$type":"Select","label":{"$type":"Literal","text":"Regions"},"multiple":true,"source":{"$type":"Static","value":[{"label":{"$type":"Literal","text":"UK"},"value":"uk"}]},"value":{"$type":"Static","value":null},"values":{"$type":"Static","value":"<opaque>"}}}"""
        VerboseJson =
          """{"id":"len-val","kind":{"$type":"Select","label":{"$type":"Literal","text":"Regions"},"multiple":true,"source":{"$type":"Static","value":[{"label":{"$type":"Literal","text":"UK"},"value":"uk"}]},"value":{"$type":"Static","value":null},"values":{"$type":"Static","value":["<opaque>"]}}}"""
        Description = "Pre-429 opaque multi-select values decode to the tagged placeholder list and re-encode typed" }

      { Id = "lenient-opaque-static-series"
        LenientJson = """{"id":"len-ser","kind":{"$type":"Sparkline","source":{"$type":"Static","value":"<opaque>"}}}"""
        VerboseJson = """{"id":"len-ser","kind":{"$type":"Sparkline","source":{"$type":"Static","value":[]}}}"""
        Description = "Pre-429 opaque Sparkline series decodes to the typed empty array" }

      { Id = "lenient-opaque-static-markers"
        LenientJson =
          """{"id":"len-mrk","kind":{"$type":"Map","centreLatitude":51.5,"centreLongitude":-0.1,"source":{"$type":"Static","value":"<opaque>"},"zoom":6}}"""
        VerboseJson =
          """{"id":"len-mrk","kind":{"$type":"Map","centreLatitude":51.5,"centreLongitude":-0.1,"source":{"$type":"Static","value":[]},"zoom":6}}"""
        Description = "Pre-429 opaque Map markers decode to the typed empty array" }


      // ─── Phase 460 stylistic omit-when-default read-compat + lenient aliases ──
      //  (a) Explicit-default reads: a pre-460 emission that wrote the stylistic
      //  fields at their identity default decodes and re-encodes to the minimal
      //  form (the encoder now omits them). (b) Lenient aliases: curated decode-only
      //  synonyms canonicalise to the DU case names. Both are the accept-and-
      //  canonicalise law (§16), applied to the stylistic slots.
      { Id = "lenient-460-explicit-default-metric"
        LenientJson =
          """{"id":"len-460-m","kind":{"$type":"Metric","emphasis":"Normal","format":{"$type":"None"},"label":{"$type":"Literal","text":"Revenue"},"tone":"Default","weight":"Standard","value":{"$type":"Static","value":1.0}}}"""
        VerboseJson =
          """{"id":"len-460-m","kind":{"$type":"Metric","label":{"$type":"Literal","text":"Revenue"},"value":{"$type":"Static","value":1.0}}}"""
        Description = "Phase 460 — explicit-default Metric style fields decode and re-encode minimal (read-compat)" }

      { Id = "lenient-460-explicit-default-style"
        LenientJson =
          """{"id":"len-460-s","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        VerboseJson = """{"id":"len-460-s","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}}}"""
        Description = "Phase 460 — explicit all-default SemanticStyle re-encodes as an omitted style (read-compat)" }

      { Id = "lenient-460-explicit-default-column"
        LenientJson =
          """{"id":"len-460-g","kind":{"$type":"DataGrid","columns":[{"format":{"$type":"None"},"kind":{"$type":"Text"},"label":"Channel","width":{"$type":"Auto"}}],"editable":false,"source":{"$type":"Static","value":"<opaque>"}}}"""
        VerboseJson =
          """{"id":"len-460-g","kind":{"$type":"DataGrid","columns":[{"kind":{"$type":"Text"},"label":"Channel"}],"editable":false,"source":{"$type":"Static","value":"<opaque>"}}}"""
        Description = "Phase 460 — explicit-default column format/width decode and re-encode minimal (read-compat)" }

      { Id = "lenient-460-alias-tone-positive"
        LenientJson =
          """{"id":"len-460-tp","kind":{"$type":"Callout","body":{"$type":"Literal","text":"x"},"dismissable":false,"tone":"Positive"}}"""
        VerboseJson =
          """{"id":"len-460-tp","kind":{"$type":"Callout","body":{"$type":"Literal","text":"x"},"dismissable":false},"style":{"tone":"Success"}}"""
        Description = "Phase 460 — lenient tone alias `Positive` canonicalises to `Success`" }

      { Id = "lenient-460-alias-tone-danger"
        LenientJson =
          """{"id":"len-460-td","kind":{"$type":"Callout","body":{"$type":"Literal","text":"x"},"dismissable":false,"tone":"Danger"}}"""
        VerboseJson =
          """{"id":"len-460-td","kind":{"$type":"Callout","body":{"$type":"Literal","text":"x"},"dismissable":false},"style":{"tone":"Critical"}}"""
        Description = "Phase 460 — lenient tone alias `Danger` canonicalises to `Critical`" }

      { Id = "lenient-460-alias-emphasis-strong"
        LenientJson =
          """{"id":"len-460-es","kind":{"$type":"Metric","emphasis":"Strong","label":{"$type":"Literal","text":"R"},"value":{"$type":"Static","value":1.0}}}"""
        VerboseJson =
          """{"id":"len-460-es","kind":{"$type":"Metric","label":{"$type":"Literal","text":"R"},"value":{"$type":"Static","value":1.0}},"style":{"emphasis":"Loud"}}"""
        Description = "Phase 460 — lenient emphasis alias `Strong` canonicalises to `Loud`" }

      { Id = "lenient-460-alias-emphasis-muted"
        LenientJson =
          """{"id":"len-460-em","kind":{"$type":"Metric","emphasis":"Muted","label":{"$type":"Literal","text":"R"},"value":{"$type":"Static","value":1.0}}}"""
        VerboseJson =
          """{"id":"len-460-em","kind":{"$type":"Metric","label":{"$type":"Literal","text":"R"},"value":{"$type":"Static","value":1.0}},"style":{"emphasis":"Quiet"}}"""
        Description = "Phase 460 — lenient emphasis alias `Muted` canonicalises to `Quiet`" }

      // ─── 2026-07-17 web-prior aliases (field names + remaining enum values) ──
      //  The 2026-07-16 Kimi smokes showed models emitting the dominant web-
      //  ecosystem NAME for a Fuaran concept (`href` for Navigate's `route`,
      //  2/2 identical). Field-name aliases join the 460 value aliases under
      //  the same law: decode-only, canonical name wins when both present,
      //  faithful same-concept mappings only. One fixture per alias family.
      { Id = "lenient-alias-navigate-href"
        LenientJson =
          """{"id":"len-nav","kind":{"$type":"Button","label":{"$type":"Literal","text":"Browse jobs"},"onClick":{"$type":"Navigate","href":"/jobs"},"variant":"Danger"}}"""
        VerboseJson =
          """{"id":"len-nav","kind":{"$type":"Button","label":{"$type":"Literal","text":"Browse jobs"},"onClick":{"$type":"Navigate","route":"/jobs"}},"style":{"appearance":"Solid","tone":"Critical"}}"""
        Description =
          "Web-prior aliases — Navigate `href`→`route` (the 2/2 observed Kimi guess) + ButtonVariant `Danger`→`Destructive` style" }

      // Phase 1536 — `Navigate.target` is omitted at `Self`, so an EXPLICIT
      // `"Self"` is accepted and normalises away. Without this fixture nothing
      // pins that half: the round-trip family can only show the member absent
      // when it is absent, never that a host receiving it explicitly must drop
      // it rather than echo it back. A host that echoed it would emit a second
      // byte sequence for one meaning, which is the canonicity defect the whole
      // omit-at-default rule exists to prevent.
      { Id = "lenient-navigate-target-self"
        LenientJson =
          """{"id":"len-nav-self","kind":{"$type":"Button","label":{"$type":"Literal","text":"Home"},"onClick":{"$type":"Navigate","route":"/","target":"Self"},"variant":"Primary"}}"""
        VerboseJson =
          """{"id":"len-nav-self","kind":{"$type":"Button","label":{"$type":"Literal","text":"Home"},"onClick":{"$type":"Navigate","route":"/"}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        Description =
          "Phase 1536 — an explicit `target: \"Self\"` normalises away; `Self` is omitted at default, so the canonical form carries no `target` member at all" }

      // Phase 2328 — the cases one host's hand decoder got wrong (fuaran#2296),
      // each a decision the model already makes.
      { Id = "lenient-2296-navigate-url-alias-target-self"
        LenientJson =
          """{"id":"len-nav-url","kind":{"$type":"Button","label":{"$type":"Literal","text":"Home"},"onClick":{"$type":"Navigate","target":"Self","url":"/"},"variant":"Primary"}}"""
        VerboseJson =
          """{"id":"len-nav-url","kind":{"$type":"Button","label":{"$type":"Literal","text":"Home"},"onClick":{"$type":"Navigate","route":"/"}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        Description =
          "fuaran#2296 — an ALIASED Navigate (`url`→`route`) still takes the full decoding arm: the route is read as a TextSource and the explicit `target: \"Self\"` normalises away" }
      { Id = "lenient-2296-navigate-to-alias"
        LenientJson =
          """{"id":"len-nav-to","kind":{"$type":"Button","label":{"$type":"Literal","text":"Browse"},"onClick":{"$type":"Navigate","target":"Blank","to":"/jobs"},"variant":"Primary"}}"""
        VerboseJson =
          """{"id":"len-nav-to","kind":{"$type":"Button","label":{"$type":"Literal","text":"Browse"},"onClick":{"$type":"Navigate","route":"/jobs","target":"Blank"}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        Description = "fuaran#2296 — the `to` alias of Navigate's `route`, beside a non-default `target` that is kept" }
      { Id = "lenient-2296-modal-modality-explicit"
        LenientJson =
          """{"id":"len-modal","kind":{"$type":"Modal","children":[],"dismissable":true,"modality":"Modal","open":{"$type":"Static","value":false}}}"""
        VerboseJson =
          """{"id":"len-modal","kind":{"$type":"Modal","children":[],"dismissable":true,"open":{"$type":"Static","value":false}}}"""
        Description =
          "fuaran#2296 — an explicit `modality: \"Modal\"` is the default modality's real token: accepted, and omitted at default in the canonical form (one host refused it and accepted an invented `Blocking`)" }
      { Id = "lenient-2296-datagrid-reorderable-false"
        LenientJson =
          """{"id":"len-grid","kind":{"$type":"DataGrid","columns":[{"field":"task","kind":{"$type":"Text"},"label":"Task"}],"reorderable":false,"rowKeyField":"task","source":{"$type":"State","defaultValue":[{"task":"Design"}],"key":"tasks"}}}"""
        VerboseJson =
          """{"id":"len-grid","kind":{"$type":"DataGrid","columns":[{"field":"task","kind":{"$type":"Text"},"label":"Task"}],"rowKeyField":"task","source":{"$type":"State","defaultValue":[{"task":"Design"}],"key":"tasks"}}}"""
        Description =
          "fuaran#2296 — an explicit `reorderable: false` is the default and normalises away; a host passing the member through structurally re-emits a second canonical form" }

      { Id = "lenient-alias-call-url"
        LenientJson =
          """{"id":"len-url","kind":{"$type":"Button","label":{"$type":"Literal","text":"Refresh"},"onClick":{"$type":"Call","url":"/api/refresh"},"variant":"Primary"}}"""
        VerboseJson =
          """{"id":"len-url","kind":{"$type":"Button","label":{"$type":"Literal","text":"Refresh"},"onClick":{"$type":"Call","endpoint":"/api/refresh"}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        Description = "Web-prior alias — Call `url`→`endpoint` (the fetch prior)" }

      { Id = "lenient-alias-grid-columns-row"
        LenientJson =
          """{"id":"len-grid","kind":{"$type":"Box","children":[{"id":"len-flexrow","kind":{"$type":"Box","children":[],"layout":{"$type":"Flex","direction":"row","wrap":false},"role":"Group"}}],"layout":{"$type":"Grid","columns":2},"role":"Group"}}"""
        VerboseJson =
          """{"id":"len-grid","kind":{"$type":"Box","children":[{"id":"len-flexrow","kind":{"$type":"Box","children":[],"layout":{"$type":"Flex","direction":"Horizontal"}}}],"layout":{"$type":"Grid","cols":2}}}"""
        Description =
          "Web-prior aliases — Grid `columns`→`cols` (CSS/Tailwind prior) + Flex direction `row`→`Horizontal` (CSS flex-direction prior)" }

      { Id = "lenient-alias-card-title-metric-value"
        LenientJson =
          """{"id":"len-card","kind":{"$type":"Box","children":[{"id":"len-kpi","kind":{"$type":"Metric","label":{"$type":"Literal","text":"Revenue"},"value":{"$type":"Static","value":1234.5}}},{"id":"len-hd","kind":{"$type":"Heading","level":3,"text":{"$type":"Literal","text":"Detail"},"variant":"Default"}},{"id":"len-bg","kind":{"$type":"Badge","label":{"$type":"Literal","text":"OK"},"variant":"Default"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Card","title":{"$type":"Literal","text":"KPIs"}}}"""
        VerboseJson =
          """{"id":"len-card","kind":{"$type":"Box","children":[{"id":"len-kpi","kind":{"$type":"Metric","label":{"$type":"Literal","text":"Revenue"},"value":{"$type":"Static","value":1234.5}}},{"id":"len-hd","kind":{"$type":"Heading","level":3,"text":{"$type":"Literal","text":"Detail"}}},{"id":"len-bg","kind":{"$type":"Badge","label":{"$type":"Literal","text":"OK"}},"style":{"tone":"Subdued"}}],"heading":{"$type":"Literal","text":"KPIs"},"layout":{"$type":"Flex","direction":"Vertical"},"role":"Section"},"style":{"appearance":"Outline","surface":"Region"}}"""
        Description =
          "Web-prior aliases — Box `title`→`heading`, legacy `role:\"Card\"` lowering (D78), Metric scalar `value`, HeadingVariant/BadgeVariant `Default` lowering (D79)" }

      { Id = "lenient-alias-select-options-query-deps"
        LenientJson =
          """{"id":"len-sel","kind":{"$type":"Select","label":{"$type":"Literal","text":"Region"},"options":{"$type":"Query","accessor":"<closure>","deps":["region"],"name":"regions"},"value":{"$type":"State","initialValue":"uk","key":"sel"}}}"""
        VerboseJson =
          """{"id":"len-sel","kind":{"$type":"Select","label":{"$type":"Literal","text":"Region"},"source":{"$type":"Query","accessor":"<closure>","dependsOn":["region"],"name":"regions"},"value":{"$type":"State","defaultValue":"uk","key":"sel"}}}"""
        Description =
          "Web-prior aliases — Select `options`→`source` (the HTML select prior), Query `deps`→`dependsOn` (React hooks prior), State `initialValue`→`defaultValue` (useState prior)" }

      { Id = "lenient-alias-datagrid-data-column-type"
        LenientJson =
          """{"id":"len-dg","kind":{"$type":"DataGrid","columns":[{"field":"name","header":"Name","type":{"$type":"Text"}}],"data":{"$type":"Static","value":[{"name":"A"}]},"editable":false}}"""
        VerboseJson =
          """{"id":"len-dg","kind":{"$type":"DataGrid","columns":[{"field":"name","kind":{"$type":"Text"},"label":"Name"}],"editable":false,"source":{"$type":"Static","value":[{"name":"A"}]}}}"""
        Description =
          "Web-prior aliases — DataGrid `data`→`source` (Chart.js/react-table prior), column `type`→`kind` + `header`→`label` (react-table prior)" }

      { Id = "lenient-alias-form-field-name"
        LenientJson =
          """{"id":"len-form","kind":{"$type":"Form","fields":[{"kind":{"$type":"Text","value":{"$type":"State","defaultValue":"","key":"email"}},"label":{"$type":"Literal","text":"Email"},"name":"email","required":true}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":{"$type":"Literal","text":"Save"}}}"""
        VerboseJson =
          """{"id":"len-form","kind":{"$type":"Form","fields":[{"id":"email","kind":{"$type":"Text","value":{"$type":"State","defaultValue":"","key":"email"}},"label":{"$type":"Literal","text":"Email"},"required":true}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":{"$type":"Literal","text":"Save"}}}"""
        Description = "Web-prior alias — form field `name`→`id` (the HTML forms prior)" }

      { Id = "lenient-shape-options-bare-strings"
        LenientJson =
          """{"id":"len-optshape","kind":{"$type":"Filters","items":[{"kind":{"$type":"Choice","options":["Pending","In Review","Approved"]},"label":"Status","name":"status"}]}}"""
        VerboseJson =
          """{"id":"len-optshape","kind":{"$type":"Filters","items":[{"kind":{"$type":"Choice","options":{"$type":"Static","value":[{"label":{"$type":"Literal","text":"Pending"},"value":"Pending"},{"label":{"$type":"Literal","text":"In Review"},"value":"In Review"},{"label":{"$type":"Literal","text":"Approved"},"value":"Approved"}]},"value":{"$type":"Filter","name":"status"}},"label":{"$type":"Literal","text":"Status"},"name":"status"}]}}"""
        Description =
          "Web-prior SHAPE coercions — a bare array where a Binding is expected coerces to `Static` (the omitted-envelope prior, 2/2 observed eval failures), and a bare string option element coerces to `{value: s, label: Literal s}` (the HTML `<select>` prior). The value→label map form (`{\"A\":\"A\"}`) is deliberately NOT coerced: JSON key order is not contractual, so it could silently reorder visible options." }

      { Id = "lenient-shape-segmented-orientation-omitted"
        LenientJson =
          """{"id":"len-seg","kind":{"$type":"Filters","items":[{"kind":{"$type":"SegmentedChoice","options":["Last 7 days","Last 30 days"]},"label":"Range","name":"range"}]}}"""
        VerboseJson =
          """{"id":"len-seg","kind":{"$type":"Filters","items":[{"kind":{"$type":"SegmentedChoice","options":{"$type":"Static","value":[{"label":{"$type":"Literal","text":"Last 7 days"},"value":"Last 7 days"},{"label":{"$type":"Literal","text":"Last 30 days"},"value":"Last 30 days"}]},"orientation":"Horizontal","value":{"$type":"Filter","name":"range"}},"label":{"$type":"Literal","text":"Range"},"name":"range"}]}}"""
        Description =
          "Omitted-when-default (the Phase 460 posture applied to `orientation`) — an absent segmented `orientation` restores the language default `Horizontal` (observed omitted in eval emission data); decode-only, the encoder still always emits it. Combined here with the bare-options shape coercion." }

      { Id = "lenient-shape-binding-scalar-fraction"
        LenientJson =
          """{"id":"len-prog","kind":{"$type":"Progress","fraction":0.65,"indeterminate":{"$type":"Static","value":false},"label":{"$type":"Literal","text":"Overall completion"}}}"""
        VerboseJson =
          """{"id":"len-prog","kind":{"$type":"Progress","fraction":{"$type":"Static","value":0.65},"indeterminate":false,"label":{"$type":"Literal","text":"Overall completion"}}}"""
        Description =
          "Envelope-confusion coercions, BOTH directions (2026-07-17 launch-eval evidence) — a bare scalar where a Binding is expected coerces to `Static` (`fraction: 0.65`), and a Static envelope where a PLAIN value is expected unwraps (`indeterminate: {\"$type\":\"Static\",\"value\":false}`). Unambiguous both ways; `null` and untyped objects stay strict." }

      // ─── fuaran#957 — the Accessibility trait's Binding slots ────────────
      // The same bare-scalar rule as the fixture above, pinned AT THE TRAIT
      // POSITION: two hosts independently mis-read `accessibility.label` as a
      // bare-string-only field (dropping the canonical Static envelope), so
      // the ruling that the trait's `label`/`hidden` are ordinary Binding
      // slots — general rule, no positional carve-out — gets its own vector.
      { Id = "lenient-shape-a11y-label-bare-scalar"
        LenientJson =
          """{"id":"len-a11y","kind":{"$type":"Markdown","text":"Site body"},"accessibility":{"hidden":false,"label":"Home navigation"}}"""
        VerboseJson =
          """{"id":"len-a11y","kind":{"$type":"Markdown","text":"Site body"},"accessibility":{"hidden":{"$type":"Static","value":false},"label":{"$type":"Static","value":"Home navigation"}}}"""
        Description =
          "fuaran#957 ruling — the Accessibility trait's `label` (Binding<string>) and `hidden` (Binding<bool>) are ordinary Binding slots: a bare string / bool coerces to `Static` per the general §3.6 scalar rule (decode-only, canonical envelope on re-encode). Pinned at this position because two hosts once implemented the slot as bare-string-ONLY — the opposite error." }

      { Id = "lenient-shape-params-map"
        LenientJson =
          """{"id":"len-params","kind":{"$type":"DataGrid","columns":[],"editable":false,"rowKey":"<closure>","source":{"$type":"Transform","params":{"stockLevel":{"$type":"Filter","name":"stockLevel"},"warehouse":{"$type":"Filter","name":"warehouse"}},"pipeline":[],"source":{"columns":{"sku":{"validity":[true],"values":["A-1"]}},"schema":[{"name":"sku","type":"string"}]}}}}"""
        VerboseJson =
          """{"id":"len-params","kind":{"$type":"DataGrid","columns":[],"editable":false,"rowKey":"<closure>","source":{"$type":"Transform","params":[{"from":{"$type":"Filter","name":"stockLevel"},"name":"stockLevel"},{"from":{"$type":"Filter","name":"warehouse"},"name":"warehouse"}],"pipeline":[],"source":{"columns":{"sku":{"validity":[true],"values":["A-1"]}},"schema":[{"name":"sku","type":"string"}]}}}}"""
        Description =
          "Query-params shape coercion — the name→binding MAP form coerces to the canonical `[{name, from}]` array (params are a name-keyed set, so key order carries no meaning — unlike the options map, which is refused), and `value` aliases `from` at the element. Every provider's first guess in the launch eval; 21/31 failures were repair-proof." }

      { Id = "lenient-shape-grid-no-cols"
        LenientJson =
          """{"id":"len-autogrid","kind":{"$type":"Box","children":[],"layout":{"$type":"Grid"},"role":"Group"}}"""
        VerboseJson = """{"id":"len-autogrid","kind":{"$type":"Box","children":[],"layout":{"$type":"Auto"}}}"""
        Description =
          "Grid with NO column spec (no cols/columns/templateColumns) is the CSS auto-grid prior — accept-and-canonicalise to the language's existing `Auto` responsive auto-tile layout. 35 launch-eval cells across 8 tasks, every provider." }

      { Id = "lenient-fact-explicit-defaults"
        LenientJson =
          """{"id":"len-fact","kind":{"$type":"Fact","emphasis":false,"label":{"$type":"Literal","text":"Patient"},"tone":"Default","value":{"$type":"Literal","text":"Alice Smith"}}}"""
        VerboseJson = """{"id":"len-fact","kind":{"$type":"Fact","label":"Patient","value":"Alice Smith"}}"""
        Description =
          "Fact (the new labeled text-fact kind) — explicit-default `tone`/`emphasis` decode and canonicalise away (omitted-when-default on both boundaries from day one), and the bare-string TextSource shorthand applies to `label`/`value`. The canonical minimal Fact is exactly the two-field form models want to write." }

      // Phase 1077 — the identity defaults stated OUT LOUD. `image-1` proves the
      // absent form by carrying none of the three slots; this proves the other
      // half of the symmetric omit-when-default law: an input that spells each
      // default explicitly decodes (read-compat) and re-encodes to the omitted
      // form. Without it, "absent means Natural/Natural/Eager" is a claim only
      // the reference host's own unit tests make.
      { Id = "lenient-image-explicit-defaults"
        LenientJson =
          """{"id":"len-image","kind":{"$type":"Image","alt":{"$type":"Literal","text":"User avatar"},"aspectRatio":"Natural","fit":"Natural","loading":"Eager","src":{"$type":"Static","value":"/avatar.png"},"variant":"Avatar"}}"""
        VerboseJson =
          """{"id":"len-image","kind":{"$type":"Image","alt":"User avatar","src":{"$type":"Static","value":"/avatar.png"},"variant":"Avatar"}}"""
        Description =
          "Image — explicit-default `fit`/`aspectRatio`/`loading` decode and canonicalise away (omitted-when-default on both boundaries from day one, Phase 1077), and the bare-string TextSource shorthand applies to `alt`. The canonical minimal Image is exactly the pre-phase three-field form." }

      // Phase 1078 — `caption` is a `TextSource`, so the §16 TextSource
      // normalisation reaches it by construction rather than by a
      // caption-specific rule: the enveloped `{"$type":"Literal","text":…}`
      // input is accepted and canonicalises to the bare string, exactly as on
      // `alt`. Worth pinning even so, because a caption READS like a string —
      // "just take the string" is the shortcut a second host is most likely to
      // take, and that host fails the byte comparison here rather than in
      // somebody's locale.
      { Id = "lenient-image-caption-envelope"
        LenientJson =
          """{"id":"len-image-cap","kind":{"$type":"Image","alt":{"$type":"Literal","text":"Fishing boats moored at first light"},"caption":{"$type":"Literal","text":"The harbour at dawn, 1908. Oil on canvas."},"src":{"$type":"Static","value":"/harbour.jpg"},"variant":"Default"}}"""
        VerboseJson =
          """{"id":"len-image-cap","kind":{"$type":"Image","alt":"Fishing boats moored at first light","caption":"The harbour at dawn, 1908. Oil on canvas.","src":{"$type":"Static","value":"/harbour.jpg"},"variant":"Default"}}"""
        Description =
          "Image — the enveloped `{\"$type\":\"Literal\"}` TextSource form on `caption` decodes and canonicalises to the bare string, exactly as it does on `alt` (Phase 1078). The slot is a full `TextSource`, so a host that narrowed it to a plain string cannot decode this input at all." }

      // Phase 1080 — the EMPTY-LIST half of the missing-list-field decode class,
      // pinned explicitly rather than left to `image-1.json`'s silence. The
      // input spells `srcSet` out as `[]`; the canonical form omits the key
      // entirely. That is what makes "absent means empty" a two-way statement:
      // absent decodes to `[]` (the decoder), and `[]` encodes to absent (the
      // encoder), so the two spellings are one document and no host can emit a
      // second set of bytes for it.
      //
      // This fixture is NOT vacuous, which the Phase 1078 lenient fixture had to
      // be rescued from: the lenient input and the canonical output differ by a
      // whole key, so a host that simply echoed its input would fail it.
      { Id = "lenient-image-empty-srcset"
        LenientJson =
          """{"id":"len-image-srcset","kind":{"$type":"Image","alt":"Fishing boats moored at first light","src":{"$type":"Static","value":"/harbour.jpg"},"srcSet":[],"variant":"Default"}}"""
        VerboseJson =
          """{"id":"len-image-srcset","kind":{"$type":"Image","alt":"Fishing boats moored at first light","src":{"$type":"Static","value":"/harbour.jpg"},"variant":"Default"}}"""
        Description =
          "Image — an explicitly EMPTY `srcSet` decodes and canonicalises away to the omitted form (Phase 1080). Absent and `[]` denote the same document, so an image that declares no alternate renditions costs no key on the wire" }
      // Phase 1079 — `"expandable":false` is the plainest instance of the
      // omit-at-default law and the one most likely to be emitted by accident:
      // a host that serialises its record wholesale writes every field, and a
      // bool's `false` is the field it will not think to skip. It decodes
      // (read-compat) and canonicalises to the omitted form, so a document that
      // declares no expansion is byte-identical whichever way it was written.
      { Id = "lenient-image-explicit-expandable-false"
        LenientJson =
          """{"id":"len-image-expandable","kind":{"$type":"Image","alt":"Fishing boats moored at first light","expandable":false,"src":{"$type":"Static","value":"/harbour.jpg"},"variant":"Default"}}"""
        VerboseJson =
          """{"id":"len-image-expandable","kind":{"$type":"Image","alt":"Fishing boats moored at first light","src":{"$type":"Static","value":"/harbour.jpg"},"variant":"Default"}}"""
        Description =
          "Image — an explicit `expandable: false` decodes and canonicalises away to the omitted form (Phase 1079). `false` is the identity: not declaring an expansion and declaring that there is none are the same document" }
      { Id = "lenient-shape-static-envelope-plain-scalars"
        LenientJson =
          """{"id":"len-env","kind":{"$type":"LabelValueRow","emphasis":{"$type":"Static","value":true},"label":"Total","value":{"$type":"Static","value":42.0}}}"""
        VerboseJson =
          """{"id":"len-env","kind":{"$type":"LabelValueRow","label":{"$type":"Literal","text":"Total"},"value":{"$type":"Static","value":42.0}},"style":{"emphasis":"Loud"}}"""
        Description =
          "Static-envelope unwrap GENERALISED to every plain-scalar position (2026-07-18 — the 0.1.6 pilot found `emphasis` wrapped after `indeterminate` was fixed site-locally; the confusion is generic). A well-formed envelope at a plain-scalar position has exactly one reading; D79 lowers true onto Style.Emphasis = Loud." }

      { Id = "lenient-shape-grid-template-no-cols"
        LenientJson =
          """{"id":"len-tmpl","kind":{"$type":"Box","children":[],"layout":{"$type":"Grid","templateColumns":"1fr 2fr"},"role":"Group"}}"""
        VerboseJson =
          """{"id":"len-tmpl","kind":{"$type":"Box","children":[],"layout":{"$type":"Grid","cols":1,"templateColumns":"1fr 2fr"}}}"""
        Description =
          "Grid with `templateColumns` but no `cols` — `Cols` is documented-ignored when `templateColumns` is present, so absence defaults to 1 instead of MISSING_FIELD (the 0.1.6 pilot residual). Distinct from the no-column-spec-at-all form, which canonicalises to `Auto`." }

      // ─── 2026-07-19 collision sweep — the `emphasis` cross-vocabulary slip ─
      // Same field name, two meanings: the behavioural BOOL (Fact /
      // LabelValueRow) vs the Emphasis STYLE ENUM (style / Metric). Models
      // cross it in both directions (pilot-4: 'Strong' hard-failed on the
      // bool; the sweep confirmed the class). Both directions coerce
      // one-to-one: enum + Phase-460 aliases project onto the bool
      // (Loud/Strong/Bold ⇒ true; Normal/Quiet/Subtle/Muted ⇒ false), and a
      // bool in the enum slot projects back (true ⇒ Loud, false ⇒ Normal).
      { Id = "lenient-emphasis-cross-vocab"
        LenientJson =
          """{"id":"len-emph","kind":{"$type":"Box","children":[{"id":"len-emph-row","kind":{"$type":"LabelValueRow","emphasis":"Strong","label":"Total","value":{"$type":"Static","value":42}},"style":{"emphasis":true}},{"id":"len-emph-fact","kind":{"$type":"Fact","emphasis":"Loud","label":"Status","value":"Open"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}"""
        VerboseJson =
          """{"id":"len-emph","kind":{"$type":"Box","children":[{"id":"len-emph-row","kind":{"$type":"LabelValueRow","label":"Total","value":{"$type":"Static","value":42}},"style":{"emphasis":"Loud"}},{"id":"len-emph-fact","kind":{"$type":"Fact","label":"Status","value":"Open"},"style":{"emphasis":"Loud"}}],"layout":{"$type":"Flex","direction":"Vertical"}}}"""
        Description =
          "2026-07-19 collision sweep — `emphasis` cross-vocabulary coercion onto Style.Emphasis (D79): the style enum + Phase-460 aliases in legacy Fact/LabelValueRow positions and a bool in the style-enum slot (true ⇒ Loud)." }

      // ─── 0.2.11 / fuaran-core#94 — the pilot-5 lenient wave ──────────────
      // The pilot-5 n=1 census (gemini continuity arm): three near-canonical
      // shapes, each unambiguous. (1) a wrapped column object carrying
      // `values` but no `validity` mask — the same all-present statement as
      // the #88 bare array; (2) flat logical/comparison expression spellings
      // ({"$type":"or","exprs":[…]} variadic, flat eq/gt with left/right)
      // against the canonical nested `binary`; (3) epoch numbers in a
      // declared-`timestamp` column (unit by magnitude, ≥1e11 ⇒ ms).
      { Id = "lenient-transform-values-only-columns"
        LenientJson =
          """{"id":"len-tf-vo","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"}],"rowKeyField":"dept","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"amount":{"values":[100,200]},"dept":{"values":["ops","eng"]}},"schema":[{"name":"amount","type":"int"},{"name":"dept","type":"string"}]}}}}"""
        VerboseJson =
          """{"id":"len-tf-vo","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"}],"rowKeyField":"dept","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"amount":{"validity":[true,true],"values":[100,200]},"dept":{"validity":[true,true],"values":["ops","eng"]}},"schema":[{"name":"amount","type":"int"},{"name":"dept","type":"string"}]}}}}"""
        Description =
          "fuaran-core#94 — a values-only column object is the all-present shorthand (the canonical wrapped shape minus the mask); the masked form stays canonical" }

      // ─── fuaran#815 — Transform-source leniencies (Phase 822 corpus pin) ──
      // The two organic shapes observed cross-family in the Tier-D pilot
      // (claude, gemini, kimi — 2026-08-13): a State/Static/Bound binding
      // WRAPPER around the data unwraps to its defaultValue/value, and
      // ROW-MAJOR data (an array of row objects) transposes to canonical
      // columnar (first-row key set, absent cells null). Pinned in the shared
      // corpus so all five hosts hold the normalisation forever.
      { Id = "lenient-transform-source-rowmajor"
        LenientJson =
          """{"id":"len-tf-rowmajor","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"}],"rowKeyField":"dept","source":{"$type":"Transform","pipeline":[],"source":[{"dept":"ops","amount":100},{"dept":"eng","amount":200}]}}}"""
        VerboseJson =
          """{"id":"len-tf-rowmajor","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"}],"rowKeyField":"dept","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"amount":{"validity":[true,true],"values":[100,200]},"dept":{"validity":[true,true],"values":["ops","eng"]}},"schema":[{"name":"amount","type":"int"},{"name":"dept","type":"string"}]}}}}"""
        Description =
          "fuaran#815 — ROW-MAJOR Transform source (an array of row objects) transposes to canonical columnar: first-row key set, absent cells null" }

      // Phase 818 upgraded this pair's SEMANTICS in place: the State-shaped
      // source is no longer unwrapped to a snapshot — it is PRESERVED as a
      // LIVE source (re-evaluated when the state key changes) and is itself
      // the canonical spelling, so the pair pins that the shape round-trips
      // byte-for-byte (one wire dialect) instead of normalising away. The
      // initial snapshot (SSR / diagnostic evaluation) still derives from the
      // carried defaultValue exactly as the 815 unwrap did.
      { Id = "lenient-transform-source-state-rows"
        LenientJson =
          """{"id":"len-tf-state-rows","kind":{"$type":"Badge","label":{"$type":"Bound","binding":{"$type":"Transform","pipeline":[],"source":{"$type":"State","defaultValue":[{"dept":"ops","waitMins":12},{"dept":"eng","waitMins":31}],"key":"waitTimes"}}},"variant":"Neutral"}}"""
        VerboseJson =
          """{"id":"len-tf-state-rows","kind":{"$type":"Badge","label":{"$type":"Bound","binding":{"$type":"Transform","pipeline":[],"source":{"$type":"State","defaultValue":[{"dept":"ops","waitMins":12},{"dept":"eng","waitMins":31}],"key":"waitTimes"}}}},"style":{"tone":"Subdued"}}"""
        Description =
          "fuaran#815/fuaran#818 — the Tier-D pilot shape: a State binding as the Transform source is preserved as a LIVE source (subscription semantics; the carried defaultValue is the initial snapshot), with legacy Badge variant Neutral lowered to tone Subdued" }

      { Id = "lenient-transform-flat-or"
        LenientJson =
          """{"id":"len-tf-or","kind":{"$type":"DataGrid","columns":[{"field":"item","kind":{"$type":"Text"},"label":"Item"}],"rowKeyField":"item","source":{"$type":"Transform","pipeline":[{"$type":"filter","pred":{"$type":"or","exprs":[{"$type":"eq","left":{"$type":"col","name":"status"},"right":{"$type":"lit","cell":{"$type":"Str","value":"low"}}},{"$type":"eq","left":{"$type":"col","name":"status"},"right":{"$type":"lit","cell":{"$type":"Str","value":"critical"}}}]}}],"source":{"columns":{"item":["widget","gadget"],"status":["low","ok"]}}}}}"""
        VerboseJson =
          """{"id":"len-tf-or","kind":{"$type":"DataGrid","columns":[{"field":"item","kind":{"$type":"Text"},"label":"Item"}],"rowKeyField":"item","source":{"$type":"Transform","pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"binary","left":{"$type":"col","name":"status"},"op":"eq","right":{"$type":"lit","cell":{"$type":"Str","value":"low"}}},"op":"or","right":{"$type":"binary","left":{"$type":"col","name":"status"},"op":"eq","right":{"$type":"lit","cell":{"$type":"Str","value":"critical"}}}}}],"source":{"columns":{"item":{"validity":[true,true],"values":["widget","gadget"]},"status":{"validity":[true,true],"values":["low","ok"]}},"schema":[{"name":"item","type":"string"},{"name":"status","type":"string"}]}}}}"""
        Description =
          "fuaran-core#94 — flat variadic `or` (exprs array) + flat `eq` (left/right) left-fold into the canonical nested `binary` tree" }

      { Id = "lenient-transform-flat-scalar-fn"
        LenientJson =
          """{"id":"len-tf-fn","kind":{"$type":"DataGrid","columns":[{"field":"desk","kind":{"$type":"Text"},"label":"Desk"}],"rowKeyField":"desk","source":{"$type":"Transform","params":[{"from":{"$type":"Filter","name":"q"},"name":"q"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"fn","fn":"lower","args":[{"$type":"col","name":"desk"}]},"op":"contains","right":{"$type":"lower","expr":{"$type":"param","name":"q"}}}}],"source":{"columns":{"desk":["A1","B2"]}}}}}"""
        VerboseJson =
          """{"id":"len-tf-fn","kind":{"$type":"DataGrid","columns":[{"field":"desk","kind":{"$type":"Text"},"label":"Desk"}],"rowKeyField":"desk","source":{"$type":"Transform","params":[{"from":{"$type":"Filter","name":"q"},"name":"q"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"apply","args":[{"$type":"col","name":"desk"}],"fn":"lower"},"op":"contains","right":{"$type":"apply","args":[{"$type":"param","name":"q"}],"fn":"lower"}}}],"source":{"columns":{"desk":{"validity":[true,true],"values":["A1","B2"]}},"schema":[{"name":"desk","type":"string"}]}}}}"""
        Description =
          "fuaran-core#94 — flat scalar-fn spellings: `fn` aliases `apply` (same fn/args), and a bare fn-name node ({\"$type\":\"lower\",\"expr\":…}) denotes ApplyFn directly; canonical stays `apply`" }

      // ─── 0.2.12 / pilot-5 n=3 gate — the `Bound` wrapper in bare-Binding slots ─
      // Models transfer the canonical `TextSource.Bound` envelope convention
      // uniformly to slots typed as raw Binding (Metric.value / trend, etc.):
      // {"$type":"Bound","binding":X}. Exactly one payload field ⇒ one-to-one
      // unwrap; the canonical encoder never wraps bare-Binding slots.
      { Id = "lenient-binding-bound-wrapper"
        LenientJson =
          """{"id":"len-bound","kind":{"$type":"Metric","format":{"$type":"Currency","code":"GBP"},"icon":"trending-up","label":"Revenue","subtext":"vs last month","tone":"Brand","trend":{"$type":"Bound","binding":{"$type":"Static","value":0.07}},"trendFormat":{"$type":"Percent","decimals":1},"value":{"$type":"Bound","binding":{"$type":"Static","value":1234.5}}}}"""
        VerboseJson =
          """{"id":"len-bound","kind":{"$type":"Metric","format":{"$type":"Currency","code":"GBP"},"icon":"trending-up","label":"Revenue","subtext":"vs last month","trend":{"$type":"Static","value":0.07},"trendFormat":{"$type":"Percent","decimals":1},"value":{"$type":"Static","value":1234.5}},"style":{"tone":"Brand"}}"""
        Description =
          "pilot-5 n=3 gate — the Bound wrapper unwraps in bare-Binding slots (the TextSource.Bound convention transferred; one payload field, one-to-one); canonical stays the bare binding with tone on Node.Style" }

      { Id = "lenient-transform-epoch-timestamps"
        LenientJson =
          """{"id":"len-tf-ts","kind":{"$type":"DataGrid","columns":[{"field":"runner","kind":{"$type":"Text"},"label":"Runner"}],"rowKeyField":"runner","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"finish_ts":{"values":[1752000000,1752000000000]},"runner":{"values":["Asha","Beatriz"]}},"schema":[{"name":"finish_ts","type":"timestamp"},{"name":"runner","type":"string"}]}}}}"""
        VerboseJson =
          """{"id":"len-tf-ts","kind":{"$type":"DataGrid","columns":[{"field":"runner","kind":{"$type":"Text"},"label":"Runner"}],"rowKeyField":"runner","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"finish_ts":{"validity":[true,true],"values":["2025-07-08T18:40:00Z","2025-07-08T18:40:00Z"]},"runner":{"validity":[true,true],"values":["Asha","Beatriz"]}},"schema":[{"name":"finish_ts","type":"timestamp"},{"name":"runner","type":"string"}]}}}}"""
        Description =
          "fuaran-core#94 — epoch numbers in a declared-timestamp column decode to the canonical ISO instant (seconds, and milliseconds via the whole-float path; unit by magnitude)" }

      { Id = "lenient-transform-epoch-timestamp-units"
        LenientJson =
          """{"id":"lenient-transform-epoch-timestamp-units","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"ms":[1752000000123,1752000000000,-1,-62167219200000],"ns":[1752000000123,0,-1,8999999999999999],"s":[1752000000,1752000000123,-100000000001,-1],"us":[1752000000123456,1752000000000000,-1,0]},"schema":[{"name":"s","type":"timestamp"},{"name":"ms","type":"timestamp_ms"},{"name":"us","type":"timestamp_us"},{"name":"ns","type":"timestamp_ns"}]}}}}"""
        VerboseJson =
          """{"id":"lenient-transform-epoch-timestamp-units","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"ms":{"validity":[true,true,true,true],"values":["2025-07-08T18:40:00.123Z","2025-07-08T18:40:00Z","1969-12-31T23:59:59.999Z","0000-01-01T00:00:00Z"]},"ns":{"validity":[true,true,true,true],"values":["1970-01-01T00:29:12.000000123Z","1970-01-01T00:00:00Z","1969-12-31T23:59:59.999999999Z","1970-04-15T03:59:59.999999999Z"]},"s":{"validity":[true,true,true,true],"values":["2025-07-08T18:40:00Z","2025-07-08T18:40:00Z","1966-10-31T14:13:20Z","1969-12-31T23:59:59Z"]},"us":{"validity":[true,true,true,true],"values":["2025-07-08T18:40:00.123456Z","2025-07-08T18:40:00Z","1969-12-31T23:59:59.999999Z","1970-01-01T00:00:00Z"]}},"schema":[{"name":"s","type":"timestamp"},{"name":"ms","type":"timestamp_ms"},{"name":"us","type":"timestamp_us"},{"name":"ns","type":"timestamp_ns"}]}}}}"""
        Description =
          "Phase 2206 — an epoch number is read in its column's unit: a `timestamp` column keeps fuaran-core#94's reading by magnitude (>= 1e11 is milliseconds, TRUNCATED toward zero, so -100000000001 is -100000000 s), and a sub-second column reads the number in its own unit with no guess (floor second, non-negative fraction), written as the minimal canonical text — a whole-second result carries no fraction, and the 0000 boundary is reachable as milliseconds (WIRE_FORMAT §3.6.25)" }
      // ─── Phase 2484 — an `int` column value is a signed 32-bit integer (WIRE_FORMAT §3.6.28) ──
      // A whole-valued number spelled with a point is the integer it denotes (§7.1: `2.0` reads as
      // `2`), and inference classifies a number by its VALUE, so a whole value past the range is not
      // an `int` and an all-whole column holding one infers `float`.
      { Id = "lenient-transform-int-whole-float-token"
        LenientJson =
          """{"id":"lenient-transform-int-whole-float-token","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"declared":{"validity":[true,true],"values":[2.0,-3.0]}},"schema":[{"name":"declared","type":"int"}]}}}}"""
        VerboseJson =
          """{"id":"lenient-transform-int-whole-float-token","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"declared":{"validity":[true,true],"values":[2,-3]}},"schema":[{"name":"declared","type":"int"}]}}}}"""
        Description =
          "Phase 2484 — a whole-valued number written with a point in an `int` column (`2.0`, `-3.0`) is the integer it denotes, and re-encodes without the point: §7.1's integer-slot rule applied to a column value (WIRE_FORMAT §3.6.28)" }
      { Id = "lenient-transform-int-inferred-past-int32"
        LenientJson =
          """{"id":"lenient-transform-int-inferred-past-int32","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"big":[1,2147483648],"small":[2.0,-2147483648]}}}}}"""
        VerboseJson =
          """{"id":"lenient-transform-int-inferred-past-int32","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"big":{"validity":[true,true],"values":[1,2147483648]},"small":{"validity":[true,true],"values":[2,-2147483648]}},"schema":[{"name":"big","type":"float"},{"name":"small","type":"int"}]}}}}"""
        Description =
          "Phase 2484 — inference classifies a number by its value: a column of whole values with one past the signed 32-bit range infers `float` (never `int`, and never a refusal), while whole values inside the range, `2.0` and the minimum included, infer `int` (WIRE_FORMAT §3.6.28)" }
      // ─── Phase 719 — compact authoring twins of the pack exemplars ────────
      // The pack's marker blocks + few-shot render fixture INPUT files
      // verbatim; until 719 they rendered the canonical envelope, teaching by
      // example the all-true validity masks + inferable schema the prose calls
      // optional (models imitate exemplars over prose — envelope share
      // claude-opus 81% / grok 70% / gemini 62%, 2026-07-28 census; on
      // data-heavy cells the dead weight reaches 33% of emission chars). Each
      // twin's lenient side is the compact authoring form of one exemplar
      // (bare all-valid columns, Core#88; schema omitted where every type
      // infers); the verbose side is the exemplar's canonical bytes, so the
      // corpus pins decode-equality and the pack renders the compact form
      // without hand-written JSON.

      { Id = "lenient-grid-field-named-compact"
        LenientJson =
          """{"id":"grid-field-named","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"},{"field":"amount","kind":{"$type":"Text"},"label":"Amount"}],"rowKeyField":"dept","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"amount":[100],"dept":["eng"]}}}}}"""
        VerboseJson =
          """{"id":"grid-field-named","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"},{"field":"amount","kind":{"$type":"Text"},"label":"Amount"}],"rowKeyField":"dept","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"amount":{"validity":[true],"values":[100]},"dept":{"validity":[true],"values":["eng"]}},"schema":[{"name":"amount","type":"int"},{"name":"dept","type":"string"}]}}}}"""
        Description =
          "Phase 719 — the compact authoring twin of `grid-field-named`: all-valid columns as bare arrays (Core#88) and the inferable schema omitted; the canonical envelope stays the encoder's output. The pack teaches this form by example — the exemplar/prose contradiction measurably taught the envelope (claude-opus 81% envelope share, 2026-07-28 census)." }

      { Id = "lenient-grid-transform-param-compact"
        LenientJson =
          """{"id":"grid-transform-param","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","params":[{"from":{"$type":"Filter","name":"dept"},"name":"dept"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"dept"},"op":"eq","right":{"$type":"param","name":"dept"}}}],"source":{"columns":{"amount":[100,90],"dept":["eng","sales"]}}}}}"""
        VerboseJson =
          """{"id":"grid-transform-param","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","params":[{"from":{"$type":"Filter","name":"dept"},"name":"dept"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"dept"},"op":"eq","right":{"$type":"param","name":"dept"}}}],"source":{"columns":{"amount":{"validity":[true,true],"values":[100,90]},"dept":{"validity":[true,true],"values":["eng","sales"]}},"schema":[{"name":"amount","type":"int"},{"name":"dept","type":"string"}]}}}}"""
        Description =
          "Phase 719 — the compact authoring twin of `grid-transform-param`: all-valid columns as bare arrays (Core#88) and the inferable schema omitted; the canonical envelope stays the encoder's output. The pack teaches this form by example — the exemplar/prose contradiction measurably taught the envelope (claude-opus 81% envelope share, 2026-07-28 census)." }

      { Id = "lenient-filterable-static-dashboard-compact"
        LenientJson =
          """{"id":"filterable-static-dashboard","kind":{"$type":"Box","children":[{"id":"content-filters","kind":{"$type":"Filters","items":[{"kind":{"$type":"Choice","options":{"$type":"Static","value":[{"label":"EMEA","value":"emea"},{"label":"Americas","value":"amer"}]}},"label":"Region","name":"region"},{"kind":{"$type":"Choice","options":{"$type":"Static","value":[{"label":"Drama","value":"drama"},{"label":"Documentary","value":"docs"}]}},"label":"Genre","name":"genre"}]}},{"id":"retention-chart","kind":{"$type":"Chart","kind":"Line","source":{"$type":"Transform","params":[{"from":{"$type":"Filter","name":"region"},"name":"region"},{"from":{"$type":"Filter","name":"genre"},"name":"genre"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"region"},"op":"eq","right":{"$type":"param","name":"region"}}},{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"genre"},"op":"eq","right":{"$type":"param","name":"genre"}}}],"source":{"columns":{"genre":["drama","docs"],"month":["jan","jan"],"region":["emea","amer"],"retention":[0.62,0.55]}}},"stacked":false,"title":"Retention","xField":"month","yFields":["retention"]}},{"id":"episode-grid","kind":{"$type":"DataGrid","columns":[{"field":"month","kind":{"$type":"Text"},"label":"Month"},{"field":"retention","kind":{"$type":"Text"},"label":"Retention"}],"rowKeyField":"month","source":{"$type":"Transform","params":[{"from":{"$type":"Filter","name":"region"},"name":"region"},{"from":{"$type":"Filter","name":"genre"},"name":"genre"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"region"},"op":"eq","right":{"$type":"param","name":"region"}}},{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"genre"},"op":"eq","right":{"$type":"param","name":"genre"}}}],"source":{"columns":{"genre":["drama","docs"],"month":["jan","jan"],"region":["emea","amer"],"retention":[0.62,0.55]}}}}}],"heading":"Content performance","layout":{"$type":"Auto"},"role":"Dashboard"}}"""
        VerboseJson =
          """{"id":"filterable-static-dashboard","kind":{"$type":"Box","children":[{"id":"content-filters","kind":{"$type":"Filters","items":[{"kind":{"$type":"Choice","options":{"$type":"Static","value":[{"label":"EMEA","value":"emea"},{"label":"Americas","value":"amer"}]}},"label":"Region","name":"region"},{"kind":{"$type":"Choice","options":{"$type":"Static","value":[{"label":"Drama","value":"drama"},{"label":"Documentary","value":"docs"}]}},"label":"Genre","name":"genre"}]}},{"id":"retention-chart","kind":{"$type":"Chart","kind":"Line","source":{"$type":"Transform","params":[{"from":{"$type":"Filter","name":"region"},"name":"region"},{"from":{"$type":"Filter","name":"genre"},"name":"genre"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"region"},"op":"eq","right":{"$type":"param","name":"region"}}},{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"genre"},"op":"eq","right":{"$type":"param","name":"genre"}}}],"source":{"columns":{"genre":{"validity":[true,true],"values":["drama","docs"]},"month":{"validity":[true,true],"values":["jan","jan"]},"region":{"validity":[true,true],"values":["emea","amer"]},"retention":{"validity":[true,true],"values":[0.62,0.55]}},"schema":[{"name":"genre","type":"string"},{"name":"month","type":"string"},{"name":"region","type":"string"},{"name":"retention","type":"float"}]}},"stacked":false,"title":"Retention","xField":"month","yFields":["retention"]}},{"id":"episode-grid","kind":{"$type":"DataGrid","columns":[{"field":"month","kind":{"$type":"Text"},"label":"Month"},{"field":"retention","kind":{"$type":"Text"},"label":"Retention"}],"rowKeyField":"month","source":{"$type":"Transform","params":[{"from":{"$type":"Filter","name":"region"},"name":"region"},{"from":{"$type":"Filter","name":"genre"},"name":"genre"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"region"},"op":"eq","right":{"$type":"param","name":"region"}}},{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"genre"},"op":"eq","right":{"$type":"param","name":"genre"}}}],"source":{"columns":{"genre":{"validity":[true,true],"values":["drama","docs"]},"month":{"validity":[true,true],"values":["jan","jan"]},"region":{"validity":[true,true],"values":["emea","amer"]},"retention":{"validity":[true,true],"values":[0.62,0.55]}},"schema":[{"name":"genre","type":"string"},{"name":"month","type":"string"},{"name":"region","type":"string"},{"name":"retention","type":"float"}]}}}}],"heading":"Content performance","layout":{"$type":"Auto"},"role":"Dashboard"}}"""
        Description =
          "Phase 719 — the compact authoring twin of `filterable-static-dashboard`: all-valid columns as bare arrays (Core#88) and the inferable schema omitted; the canonical envelope stays the encoder's output. The pack teaches this form by example — the exemplar/prose contradiction measurably taught the envelope (claude-opus 81% envelope share, 2026-07-28 census)." }

      { Id = "lenient-master-detail-preselected-compact"
        LenientJson =
          """{"id":"master-detail-preselected","kind":{"$type":"Box","children":[{"id":"ticket-grid","kind":{"$type":"DataGrid","columns":[{"field":"id","kind":{"$type":"Text"},"label":"Ticket"},{"field":"priority","kind":{"$type":"Text"},"label":"Priority"}],"rowKeyField":"id","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"id":["TCK-2041","TCK-2042"],"priority":["high","low"]}}}}},{"id":"ticket-detail","kind":{"$type":"Box","children":[{"id":"detail-ticket","kind":{"$type":"Fact","emphasis":true,"label":"Selected ticket","value":{"$type":"Bound","binding":{"$type":"Selection","defaultValue":"TCK-2041","field":"id","nodeId":"ticket-grid"}}}}],"heading":"Ticket detail","layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Card"}},{"id":"related-grid","kind":{"$type":"DataGrid","columns":[{"field":"id","kind":{"$type":"Text"},"label":"Ticket"},{"field":"priority","kind":{"$type":"Text"},"label":"Priority"}],"rowKeyField":"id","source":{"$type":"Transform","params":[{"from":{"$type":"Selection","defaultValue":"TCK-2041","field":"id","nodeId":"ticket-grid"},"name":"ticketId"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"id"},"op":"eq","right":{"$type":"param","name":"ticketId"}}}],"source":{"columns":{"id":["TCK-2041","TCK-2042"],"priority":["high","low"]}}}}}],"layout":{"$type":"Auto"},"role":"Dashboard"}}"""
        VerboseJson =
          """{"id":"master-detail-preselected","kind":{"$type":"Box","children":[{"id":"ticket-grid","kind":{"$type":"DataGrid","columns":[{"field":"id","kind":{"$type":"Text"},"label":"Ticket"},{"field":"priority","kind":{"$type":"Text"},"label":"Priority"}],"rowKeyField":"id","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"id":{"validity":[true,true],"values":["TCK-2041","TCK-2042"]},"priority":{"validity":[true,true],"values":["high","low"]}},"schema":[{"name":"id","type":"string"},{"name":"priority","type":"string"}]}}}},{"id":"ticket-detail","kind":{"$type":"Box","children":[{"id":"detail-ticket","kind":{"$type":"Fact","label":"Selected ticket","value":{"$type":"Bound","binding":{"$type":"Selection","defaultValue":"TCK-2041","field":"id","nodeId":"ticket-grid"}}},"style":{"emphasis":"Loud"}}],"heading":"Ticket detail","layout":{"$type":"Flex","direction":"Vertical"},"role":"Section"},"style":{"appearance":"Outline","surface":"Region"}},{"id":"related-grid","kind":{"$type":"DataGrid","columns":[{"field":"id","kind":{"$type":"Text"},"label":"Ticket"},{"field":"priority","kind":{"$type":"Text"},"label":"Priority"}],"rowKeyField":"id","source":{"$type":"Transform","params":[{"from":{"$type":"Selection","defaultValue":"TCK-2041","field":"id","nodeId":"ticket-grid"},"name":"ticketId"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"id"},"op":"eq","right":{"$type":"param","name":"ticketId"}}}],"source":{"columns":{"id":{"validity":[true,true],"values":["TCK-2041","TCK-2042"]},"priority":{"validity":[true,true],"values":["high","low"]}},"schema":[{"name":"id","type":"string"},{"name":"priority","type":"string"}]}}}}],"layout":{"$type":"Auto"},"role":"Section"}}"""
        Description =
          "Phase 719 — the compact authoring twin of `master-detail-preselected`: all-valid columns as bare arrays (Core#88) and the inferable schema omitted; the canonical envelope stays the encoder's output. The pack teaches this form by example — the exemplar/prose contradiction measurably taught the envelope (claude-opus 81% envelope share, 2026-07-28 census)." }

      { Id = "lenient-scalar-transform-composition-compact"
        LenientJson =
          """{"id":"scalar-transform-composition","kind":{"$type":"Box","children":[{"id":"scalar-ticket-grid","kind":{"$type":"DataGrid","columns":[{"field":"id","kind":{"$type":"Text"},"label":"Ticket"},{"field":"severity","kind":{"$type":"Text"},"label":"Severity"}],"rowKeyField":"id","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"alert":["TCK-2041 breaches SLA in 2 hours","TCK-2042 breaches SLA in 5 hours","TCK-2043 breaches SLA in 9 hours"],"id":["TCK-2041","TCK-2042","TCK-2043"],"severity":["critical","high","critical"]}}}}},{"id":"critical-count-badge","kind":{"$type":"Badge","label":{"$type":"Bound","binding":{"$type":"Transform","pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"severity"},"op":"eq","right":{"$type":"lit","cell":{"$type":"Str","value":"critical"}}}},{"$type":"groupBy","aggs":[{"fn":"count","name":"n","of":"id"}],"keys":[]}],"source":{"columns":{"alert":["TCK-2041 breaches SLA in 2 hours","TCK-2042 breaches SLA in 5 hours","TCK-2043 breaches SLA in 9 hours"],"id":["TCK-2041","TCK-2042","TCK-2043"],"severity":["critical","high","critical"]}}}},"variant":"Critical"}},{"id":"sla-warning","kind":{"$type":"Callout","body":{"$type":"Bound","binding":{"$type":"Transform","params":[{"from":{"$type":"Selection","defaultValue":"TCK-2041","field":"id","nodeId":"scalar-ticket-grid"},"name":"ticketId"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"id"},"op":"eq","right":{"$type":"param","name":"ticketId"}}},{"$type":"project","columns":[{"a":"alert","b":"alert"}]},{"$type":"limit","n":1,"offset":0}],"source":{"columns":{"alert":["TCK-2041 breaches SLA in 2 hours","TCK-2042 breaches SLA in 5 hours","TCK-2043 breaches SLA in 9 hours"],"id":["TCK-2041","TCK-2042","TCK-2043"],"severity":["critical","high","critical"]}}}},"heading":"SLA breach imminent","tone":"Warning"}}],"layout":{"$type":"Auto"},"role":"Dashboard"}}"""
        VerboseJson =
          """{"id":"scalar-transform-composition","kind":{"$type":"Box","children":[{"id":"scalar-ticket-grid","kind":{"$type":"DataGrid","columns":[{"field":"id","kind":{"$type":"Text"},"label":"Ticket"},{"field":"severity","kind":{"$type":"Text"},"label":"Severity"}],"rowKeyField":"id","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"alert":{"validity":[true,true,true],"values":["TCK-2041 breaches SLA in 2 hours","TCK-2042 breaches SLA in 5 hours","TCK-2043 breaches SLA in 9 hours"]},"id":{"validity":[true,true,true],"values":["TCK-2041","TCK-2042","TCK-2043"]},"severity":{"validity":[true,true,true],"values":["critical","high","critical"]}},"schema":[{"name":"alert","type":"string"},{"name":"id","type":"string"},{"name":"severity","type":"string"}]}}}},{"id":"critical-count-badge","kind":{"$type":"Badge","label":{"$type":"Bound","binding":{"$type":"Transform","pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"severity"},"op":"eq","right":{"$type":"lit","cell":{"$type":"Str","value":"critical"}}}},{"$type":"groupBy","aggs":[{"fn":"count","name":"n","of":"id"}],"keys":[]}],"source":{"columns":{"alert":{"validity":[true,true,true],"values":["TCK-2041 breaches SLA in 2 hours","TCK-2042 breaches SLA in 5 hours","TCK-2043 breaches SLA in 9 hours"]},"id":{"validity":[true,true,true],"values":["TCK-2041","TCK-2042","TCK-2043"]},"severity":{"validity":[true,true,true],"values":["critical","high","critical"]}},"schema":[{"name":"alert","type":"string"},{"name":"id","type":"string"},{"name":"severity","type":"string"}]}}}},"style":{"tone":"Critical"}},{"id":"sla-warning","kind":{"$type":"Callout","body":{"$type":"Bound","binding":{"$type":"Transform","params":[{"from":{"$type":"Selection","defaultValue":"TCK-2041","field":"id","nodeId":"scalar-ticket-grid"},"name":"ticketId"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"id"},"op":"eq","right":{"$type":"param","name":"ticketId"}}},{"$type":"project","columns":[{"a":"alert","b":"alert"}]},{"$type":"limit","n":1,"offset":0}],"source":{"columns":{"alert":{"validity":[true,true,true],"values":["TCK-2041 breaches SLA in 2 hours","TCK-2042 breaches SLA in 5 hours","TCK-2043 breaches SLA in 9 hours"]},"id":{"validity":[true,true,true],"values":["TCK-2041","TCK-2042","TCK-2043"]},"severity":{"validity":[true,true,true],"values":["critical","high","critical"]}},"schema":[{"name":"alert","type":"string"},{"name":"id","type":"string"},{"name":"severity","type":"string"}]}}},"heading":"SLA breach imminent"},"style":{"tone":"Warning"}}],"layout":{"$type":"Auto"},"role":"Section"}}"""
        Description =
          "Phase 719 — the compact authoring twin of `scalar-transform-composition`: all-valid columns as bare arrays (Core#88) and the inferable schema omitted; the canonical envelope stays the encoder's output. The pack teaches this form by example — the exemplar/prose contradiction measurably taught the envelope (claude-opus 81% envelope share, 2026-07-28 census)." }

      // ─── Phase 1886 — linked views, as the pack teaches them ──────────────
      // A chart publishes the row its user clicks under its own node id
      // (Phase 933), so a sibling reads it with a `Selection` on the CHART and
      // filters through a `Transform` param. The compact form, because this is a
      // pack exemplar (the Phase 719 rule: the pack teaches what it shows).
      { Id = "lenient-linked-views-compact"
        LenientJson =
          """{"id":"linked-views","kind":{"$type":"Box","children":[{"id":"orders-by-channel","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"Transform","pipeline":[{"$type":"groupBy","aggs":[{"fn":"sum","name":"total","of":"amount"}],"keys":["channel"]}],"source":{"columns":{"amount":[120,80,45,60,95],"channel":["Web","Store","Web","Phone","Store"],"order":["A-101","A-102","A-103","A-104","A-105"]}}},"title":"Order value by channel","xField":"channel","yFields":["total"]}},{"id":"order-list","kind":{"$type":"DataGrid","columns":[{"field":"order","kind":{"$type":"Text"},"label":"Order"},{"field":"channel","kind":{"$type":"Text"},"label":"Channel"},{"field":"amount","kind":{"$type":"Numeric"},"label":"Amount"}],"rowKeyField":"order","source":{"$type":"Transform","params":[{"from":{"$type":"Selection","field":"channel","nodeId":"orders-by-channel"},"name":"channel"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"channel"},"op":"eq","right":{"$type":"param","name":"channel"}}}],"source":{"columns":{"amount":[120,80,45,60,95],"channel":["Web","Store","Web","Phone","Store"],"order":["A-101","A-102","A-103","A-104","A-105"]}}}}}],"layout":{"$type":"Auto"},"role":"Dashboard"}}"""
        VerboseJson =
          """{"id":"linked-views","kind":{"$type":"Box","children":[{"id":"orders-by-channel","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"Transform","pipeline":[{"$type":"groupBy","aggs":[{"fn":"sum","name":"total","of":"amount"}],"keys":["channel"]}],"source":{"columns":{"amount":{"validity":[true,true,true,true,true],"values":[120,80,45,60,95]},"channel":{"validity":[true,true,true,true,true],"values":["Web","Store","Web","Phone","Store"]},"order":{"validity":[true,true,true,true,true],"values":["A-101","A-102","A-103","A-104","A-105"]}},"schema":[{"name":"amount","type":"int"},{"name":"channel","type":"string"},{"name":"order","type":"string"}]}},"title":"Order value by channel","xField":"channel","yFields":["total"]}},{"id":"order-list","kind":{"$type":"DataGrid","columns":[{"field":"order","kind":{"$type":"Text"},"label":"Order"},{"field":"channel","kind":{"$type":"Text"},"label":"Channel"},{"field":"amount","kind":{"$type":"Numeric"},"label":"Amount"}],"rowKeyField":"order","source":{"$type":"Transform","params":[{"from":{"$type":"Selection","field":"channel","nodeId":"orders-by-channel"},"name":"channel"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"channel"},"op":"eq","right":{"$type":"param","name":"channel"}}}],"source":{"columns":{"amount":{"validity":[true,true,true,true,true],"values":[120,80,45,60,95]},"channel":{"validity":[true,true,true,true,true],"values":["Web","Store","Web","Phone","Store"]},"order":{"validity":[true,true,true,true,true],"values":["A-101","A-102","A-103","A-104","A-105"]}},"schema":[{"name":"amount","type":"int"},{"name":"channel","type":"string"},{"name":"order","type":"string"}]}}}}],"layout":{"$type":"Auto"},"role":"Dashboard"}}"""
        Description =
          "Phase 1886 — linked views, the compact authoring form: a bar chart of order value by channel and a grid of the orders, the grid's Transform param reading a Selection on the CHART's node id with `field`, so a bar click filters the grid and an unbound param leaves every row. All-valid columns as bare arrays and the inferable schema omitted (the Phase 719 form); the canonical envelope stays the encoder's output." }

      // ─── Phase 725 — the DateRange pair's two accepted non-canonical forms ─
      // The canonical Static pair is the BARE {from, to} object (the `Range`
      // posture). Both shorthands below normalise to exactly that.
      { Id = "lenient-daterange-bare-array"
        LenientJson =
          """{"id":"len-dr-arr","kind":{"$type":"Form","fields":[{"id":"stay","kind":{"$type":"DateTimeRange","value":["2026-03-01","2026-03-08"],"variant":"Date"},"label":"Stay","required":false}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Book"}}"""
        VerboseJson =
          """{"id":"len-dr-arr","kind":{"$type":"Form","fields":[{"id":"stay","kind":{"$type":"DateTimeRange","value":{"from":"2026-03-01","to":"2026-03-08"},"variant":"Date"},"label":"Stay","required":false}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Book"}}"""
        Description =
          "Phase 725 — a DateRange Static pair may ride the [from, to] two-element array (the §3.6 bare-array coercion, mirroring `Range`); it normalises to the canonical bare {from, to} object" }

      { Id = "lenient-daterange-static-envelope"
        LenientJson =
          """{"id":"len-dr-env","kind":{"$type":"Form","fields":[{"id":"stay","kind":{"$type":"DateTimeRange","value":{"$type":"Static","value":{"from":"2026-03-01","to":"2026-03-08"}},"variant":"Date"},"label":"Stay","required":false}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Book"}}"""
        VerboseJson =
          """{"id":"len-dr-env","kind":{"$type":"Form","fields":[{"id":"stay","kind":{"$type":"DateTimeRange","value":{"from":"2026-03-01","to":"2026-03-08"},"variant":"Date"},"label":"Stay","required":false}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Book"}}"""
        Description =
          "Phase 725 — a DateRange Static pair wrapped in the explicit {\"$type\":\"Static\"} envelope stays decode-accepted (the `Range` read-compat posture); the bare {from, to} object is the canonical output" }

      // ─── Phase 1811 — the temporal rename's §16 aliases ─────────────────
      //
      // `Date` / `DateRange` / `Format.Date` / `CellFormat.Date` are the
      // PRE-RENAME spellings, kept as decode-only aliases by the D8 ruling (a
      // coordinated clean-break revision, not a profile major) and NOT admitted
      // on §16's own ground — backward compatibility is not a ground there, and
      // the classification table says so. `Time` / `TimeRange` ARE admitted on
      // §16's ground: they are the spellings a model reaches for when it wants
      // a time input, and closing that discoverability gap is what the rename
      // is for. Each normalises to the canonical name; the time aliases also
      // SUPPLY `variant: "Time"` when it is absent.
      { Id = "lenient-1811-form-date-legacy"
        LenientJson =
          """{"id":"len-1811-date","kind":{"$type":"Form","fields":[{"id":"checkIn","kind":{"$type":"Date","value":{"$type":"Static","value":"2026-01-15"},"variant":"Date"},"label":"Check in","required":false}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Book"}}"""
        VerboseJson =
          """{"id":"len-1811-date","kind":{"$type":"Form","fields":[{"id":"checkIn","kind":{"$type":"DateTime","value":{"$type":"Static","value":"2026-01-15"},"variant":"Date"},"label":"Check in","required":false}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Book"}}"""
        Description =
          "Phase 1811 — the pre-rename form-field `$type` `Date` decodes as `DateTime` and re-encodes canonical. A decode alias kept by the D8 ruling for documents written before the rename, never emitted; `variant` stays required under it exactly as under the canonical name" }

      { Id = "lenient-1811-form-daterange-legacy"
        LenientJson =
          """{"id":"len-1811-dr","kind":{"$type":"Form","fields":[{"id":"stay","kind":{"$type":"DateRange","value":{"from":"2026-03-01","to":"2026-03-08"},"variant":"Date"},"label":"Stay","required":false}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Book"}}"""
        VerboseJson =
          """{"id":"len-1811-dr","kind":{"$type":"Form","fields":[{"id":"stay","kind":{"$type":"DateTimeRange","value":{"from":"2026-03-01","to":"2026-03-08"},"variant":"Date"},"label":"Stay","required":false}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Book"}}"""
        Description =
          "Phase 1811 — the pre-rename form-field `$type` `DateRange` decodes as `DateTimeRange` and re-encodes canonical; the value pair, `variant` and the ordered-pair rule are untouched by the alias" }

      { Id = "lenient-1811-format-date-legacy"
        LenientJson =
          """{"id":"len-1811-fmt","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Date","dateStyle":"Medium","timeStyle":"Short"},"locale":{"$type":"Explicit","tag":"en-GB"},"source":{"$type":"Static","value":1700000000}}}}}"""
        VerboseJson =
          """{"id":"len-1811-fmt","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"DateTime","dateStyle":"Medium","timeStyle":"Short"},"locale":{"$type":"Explicit","tag":"en-GB"},"source":{"$type":"Static","value":1700000000}}}}}"""
        Description =
          "Phase 1811 — a `Format` binding's pre-rename `$type` `Date` decodes as `DateTime` (the Phase 1810 dateStyle / timeStyle pair) and re-encodes canonical; both style slots ride the alias unchanged" }

      { Id = "lenient-1811-cellformat-date-legacy"
        LenientJson =
          """{"id":"len-1811-cell","kind":{"$type":"Metric","format":{"$type":"Date","format":"yyyy-MM-dd"},"label":"Since","value":{"$type":"Static","value":1700000000}}}"""
        VerboseJson =
          """{"id":"len-1811-cell","kind":{"$type":"Metric","format":{"$type":"DateTime","format":"yyyy-MM-dd"},"label":"Since","value":{"$type":"Static","value":1700000000}}}"""
        Description =
          "Phase 1811 — a `CellFormat`'s pre-rename `$type` `Date` decodes as `DateTime` and re-encodes canonical; the .NET format string it carries is untouched. Note the `CellKind` `Date` (a data-cell kind, a different family) does NOT move and takes no alias" }

      { Id = "lenient-1811-form-time-invented"
        LenientJson =
          """{"id":"len-1811-time","kind":{"$type":"Form","fields":[{"id":"alarm","kind":{"$type":"Time","value":{"$type":"Static","value":"08:30"}},"label":"Alarm","required":false}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Set"}}"""
        VerboseJson =
          """{"id":"len-1811-time","kind":{"$type":"Form","fields":[{"id":"alarm","kind":{"$type":"DateTime","value":{"$type":"Static","value":"08:30"},"variant":"Time"},"label":"Alarm","required":false}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Set"}}"""
        Description =
          "Phase 1811 — the invented form-field `$type` `Time` (the spelling a model reaches for when it wants a time-of-day input) decodes as `DateTime` with `variant` SUPPLIED as `Time` when absent, and re-encodes canonical. An explicit `variant` beside it must agree — `Time` is refused by `reject-1811-time-alias-variant-disagrees`" }

      { Id = "lenient-1811-form-timerange-invented"
        LenientJson =
          """{"id":"len-1811-tr","kind":{"$type":"Form","fields":[{"id":"shift","kind":{"$type":"TimeRange","value":{"from":"08:00","to":"17:00"}},"label":"Shift","required":false}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Set"}}"""
        VerboseJson =
          """{"id":"len-1811-tr","kind":{"$type":"Form","fields":[{"id":"shift","kind":{"$type":"DateTimeRange","value":{"from":"08:00","to":"17:00"},"variant":"Time"},"label":"Shift","required":false}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Set"}}"""
        Description =
          "Phase 1811 — the invented form-field `$type` `TimeRange` decodes as `DateTimeRange` with `variant` SUPPLIED as `Time` when absent, on exactly the `Time` alias rule; an explicit disagreeing `variant` beside it is refused, never resolved" }

      // ─── Phase 750 — the declarative pill's three accepted shorthands ────
      //
      // `Pill` + `field`/`map` is the one that MATTERS. Before this phase that
      // document decoded happily as a closure `Pill` and threw `field` and `map`
      // on the floor: the author's whole intent vanished with no error anywhere.
      // Normalising it to `TonedPill` converts silent data loss into the shape
      // the author meant, and it is also the emission an unaided model reaches
      // for first — `Pill` is the word for the thing.
      { Id = "lenient-tonedpill-pill-tag"
        LenientJson =
          """{"id":"shipments","kind":{"$type":"DataGrid","columns":[{"field":"status","kind":{"$type":"Pill","field":"status","map":{"Delayed":"Warning"}},"label":"Status"}],"rowKeyField":"status","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"status":{"validity":[true],"values":["Delayed"]}},"schema":[{"name":"status","type":"string"}]}}}}"""
        VerboseJson =
          """{"id":"shipments","kind":{"$type":"DataGrid","columns":[{"field":"status","kind":{"$type":"TonedPill","field":"status","map":{"Delayed":"Warning"}},"label":"Status"}],"rowKeyField":"status","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"status":{"validity":[true],"values":["Delayed"]}},"schema":[{"name":"status","type":"string"}]}}}}"""
        Description =
          "Phase 750 — a `Pill` cell carrying `field` + `map` normalises to `TonedPill`; before this the declarative fields were silently DROPPED into a closure pill (the author's intent lost with no error)" }

      // `toneMap` / `tones` alias the terse canonical `map`. `map` is the shortest
      // honest name for a value→tone dictionary but the least descriptive one, and
      // the aliases cost nothing: the §16 layer already aliases `header`/`title`
      // onto a column's `label` for the same reason.
      { Id = "lenient-tonedpill-tonemap-alias"
        LenientJson =
          """{"id":"shipments","kind":{"$type":"DataGrid","columns":[{"field":"status","kind":{"$type":"TonedPill","field":"status","toneMap":{"Delayed":"Warning"}},"label":"Status"}],"rowKeyField":"status","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"status":{"validity":[true],"values":["Delayed"]}},"schema":[{"name":"status","type":"string"}]}}}}"""
        VerboseJson =
          """{"id":"shipments","kind":{"$type":"DataGrid","columns":[{"field":"status","kind":{"$type":"TonedPill","field":"status","map":{"Delayed":"Warning"}},"label":"Status"}],"rowKeyField":"status","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"status":{"validity":[true],"values":["Delayed"]}},"schema":[{"name":"status","type":"string"}]}}}}"""
        Description =
          "Phase 750 — `toneMap` (and `tones`) alias the canonical `map` on a TonedPill cell, the `header`/`title`→`label` field-alias device" }

      // The tone-map VALUES are a tone position like any other, so the Phase 460
      // tone aliases (Danger/Negative→Critical, Positive→Success, Neutral→Default)
      // apply inside the map. Pinned because "the aliases work in the new position
      // too" is the kind of claim that is true by construction until someone
      // hand-rolls a second tone reader.
      { Id = "lenient-tonedpill-tone-aliases"
        LenientJson =
          """{"id":"shipments","kind":{"$type":"DataGrid","columns":[{"field":"status","kind":{"$type":"TonedPill","default":"Neutral","field":"status","map":{"Cancelled":"Danger","On time":"Positive"}},"label":"Status"}],"rowKeyField":"status","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"status":{"validity":[true],"values":["Delayed"]}},"schema":[{"name":"status","type":"string"}]}}}}"""
        VerboseJson =
          """{"id":"shipments","kind":{"$type":"DataGrid","columns":[{"field":"status","kind":{"$type":"TonedPill","field":"status","map":{"Cancelled":"Critical","On time":"Success"}},"label":"Status"}],"rowKeyField":"status","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"status":{"validity":[true],"values":["Delayed"]}},"schema":[{"name":"status","type":"string"}]}}}}"""
        Description =
          "Phase 750 — the Phase 460 tone aliases apply inside a TonedPill `map` (Danger→Critical, Positive→Success) and in its `default` (Neutral→Default, which then omits)" }

      // ─── Phase 1126 — the clipboard payload is a TextSource ───────────────
      //
      // `Action.WriteToClipboard.text` widened from a bare string to a
      // `TextSource`, which means §16's oldest normalisation now reaches this
      // slot too: `TextSource.Literal`'s canonical form is the BARE STRING, and
      // the explicit `{"$type":"Literal","text":…}` envelope normalises down to
      // it.
      //
      // Which is the same fact, read the other way round, as the compatibility
      // claim the widening rests on: every document written before 1126 carries
      // a bare string here, and a bare string is what the canonical encoder
      // still emits. The legacy spelling did not become lenient — it stayed
      // canonical. This fixture pins the ENVELOPE spelling, the one thing that
      // genuinely needs normalising, and by doing so it also proves the slot
      // reads as a `TextSource` at all.
      { Id = "lenient-1126-clipboard-literal-envelope"
        LenientJson =
          """{"id":"btn-copy","kind":{"$type":"Button","label":"Copy","onClick":{"$type":"WriteToClipboard","text":{"$type":"Literal","text":"https://example.com/s/1"}},"variant":"Primary"}}"""
        VerboseJson =
          """{"id":"btn-copy","kind":{"$type":"Button","label":"Copy","onClick":{"$type":"WriteToClipboard","text":"https://example.com/s/1"}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        Description =
          "Phase 1126 — the clipboard payload is a TextSource, so §16's transparent-Literal rule reaches it: the explicit {\"$type\":\"Literal\",\"text\":…} envelope normalises to the bare string, which is also the pre-1126 spelling and still the canonical one" }
      // ─── Phase 1521 — §7.1, the integral-float normalisation ────────────
      //
      // ACCEPT-and-canonicalise rather than a refusal, decided rather than
      // discovered: the hosts disagreed, and §7.1 names one answer. Its refusing
      // counterparts are `reject-int-slot-fractional` and
      // `reject-int-slot-out-of-range`. Its Phase 1521 sibling, the integer past
      // 2^53 in a rule-12 payload, is a refusal since Phase 2286
      // (`reject-json-integer-beyond-int53`).
      { Id = "lenient-1521-int-slot-integral-float"
        LenientJson = """{"id":"skel-1","kind":{"$type":"Skeleton","rows":3.0}}"""
        VerboseJson = """{"id":"skel-1","kind":{"$type":"Skeleton","rows":3}}"""
        Description =
          "§7.1 — an integer-VALUED number written with a fractional part decodes at an integer slot and canonicalises to the integer spelling. Two hosts refused `3.0` outright, which refuses a document whose intent is unambiguous for its spelling; `2.5` at the same slot stays a WRONG_TYPE, so the accept set widens by exactly the values an integer slot can hold" }

      // ─── Phase 1656 — the null spelling of an absent State default ──────
      //
      // §5's read-compat rule says a `null` Static payload normalises to the
      // slot's TYPED EMPTY (`[]` / `None`) — the pre-429 F# boxes-to-null
      // asymmetry, pinned at the `Static.value` position by
      // `lenient-null-static-options` above. At the `State.defaultValue`
      // position it means something else, and this fixture is what keeps the
      // two apart: there `null` is a spelling of ABSENCE, so it normalises to
      // the OMITTED key and not to a declaration of the empty collection.
      //
      // The distinction is not pedantry. A declared `[]` at a collection slot
      // is a claim the seeding lattice reads (`BindingWalk`'s `isEmptySeed`);
      // absence is the claim that this reader carries nothing of its own. A
      // host that routed the null through its typed parser — which is exactly
      // what a shared `parseStatic` seam invites, and what one host did at every
      // collection slot — turned the second claim into the first on every round
      // trip.
      //
      // Both spellings ride: the canonical `defaultValue` at an options slot and
      // the `initialValue` alias at a float-sequence one, so a host that special
      // cased the canonical name alone fails on the second child.
      { Id = "lenient-1656-state-default-null"
        LenientJson =
          """{"id":"len-1656","kind":{"$type":"Box","children":[{"id":"len-1656-select","kind":{"$type":"Select","label":"Region","source":{"$type":"State","defaultValue":null,"key":"regionOptions"},"value":{"$type":"State","defaultValue":"uk","key":"region"}}},{"id":"len-1656-spark","kind":{"$type":"Sparkline","source":{"$type":"State","initialValue":null,"key":"series"}}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}"""
        VerboseJson =
          """{"id":"len-1656","kind":{"$type":"Box","children":[{"id":"len-1656-select","kind":{"$type":"Select","label":"Region","source":{"$type":"State","key":"regionOptions"},"value":{"$type":"State","defaultValue":"uk","key":"region"}}},{"id":"len-1656-spark","kind":{"$type":"Sparkline","source":{"$type":"State","key":"series"}}}],"layout":{"$type":"Flex","direction":"Vertical"}}}"""
        Description =
          "§5 — a `null` State.defaultValue is the null SPELLING OF ABSENCE and normalises to the omitted key, not to the slot's typed empty. The `initialValue` alias carrying null takes the same arm. The typed-empty read-compat belongs to `Static.value` (`lenient-null-static-options`); at a collection slot a declared `[]` is a claim the seeding rule reads, and normalising absence into it fabricates one (Phase 1656)" }

      // ─── Phase 1661 — the tagged spelling of a literal I18n argument ────
      //
      // An `I18n` argument is discriminated BY INSPECTION, and a `Static`
      // argument carrying a value emits the BARE value. So the tagged
      // `{"$type":"Static","value":v}` spelling is decode-accepted and
      // normalises DOWN — `TextSource.Literal`'s own bare-string rule, one level
      // in.
      //
      // This vector exists because the widening MANUFACTURES a cross-host
      // divergence if it is not pinned. Two of the five conformant hosts decode
      // a nested `$type` object structurally and re-emit it verbatim, so without
      // an expected-bytes fixture they would keep the tagged spelling while the
      // three typed hosts collapsed it — one document, two canonical byte
      // sequences, two hash-chain digests, and no test anywhere that noticed.
      //
      // A `Static` carrying NO value rides alongside it and does NOT collapse:
      // absence is structural (Phase 677) and has no bare spelling, so
      // `{"$type":"Static"}` is already canonical. Both in one bag, because a
      // host that collapsed unconditionally would drop the second argument
      // entirely and still pass a single-argument fixture.
      { Id = "lenient-1661-i18n-arg-tagged-static"
        LenientJson =
          """{"id":"len-1661","kind":{"$type":"Markdown","text":{"$type":"I18n","args":{"absent":{"$type":"Static"},"year":{"$type":"Static","value":1908}},"key":"gallery.caption.harbour"}}}"""
        VerboseJson =
          """{"id":"len-1661","kind":{"$type":"Markdown","text":{"$type":"I18n","args":{"absent":{"$type":"Static"},"year":1908},"key":"gallery.caption.harbour"}}}"""
        Description =
          "§5 — a `{\"$type\":\"Static\",\"value\":v}` I18n argument is decode-accepted and normalises to the BARE value, which is why the widening from a JVal bag to a Binding<JVal> bag moves no shipped byte. A valueless `Static` is already canonical and stays tagged: absence is structural and has no bare spelling (Phase 1661)" }

      // ─── Phase 1670 — the redundant `FragmentDecl` defaults ────────────────
      //
      // The parameterised-fragment section has always said `effect` is omitted
      // when pure-deterministic and a zero-hole declaration omits `holes`. The
      // TypeScript and Rust hosts implement that as a NORMALISATION; the F# host
      // carried both slots as options and encoded whatever it was handed, so
      // `Some pureDeterministic` and `Some []` reached the wire as the redundant
      // default. Nothing was red: the F# round-trip gate compares
      // `encode(decode(bytes))` against bytes F# itself produced, so it is
      // structurally incapable of noticing, and no fixture in the corpus declared
      // a pure-deterministic effect or an empty hole list — which is how this
      // survived from Phase 180 to Phase 1670.
      //
      // THIS is the fixture that would have caught it, and it is a lenient-accept
      // vector rather than a round-trip one for a reason worth stating. A
      // round-trip fixture emitted from an F# value cannot discriminate the two
      // semantics once the host normalises, because the redundant form is no
      // longer expressible on the emitting side: the bytes it writes are the
      // canonical ones either way. The discriminating document is one that
      // CARRIES the redundant default as INPUT — legal, decode-accepted, and
      // required to re-encode without it. A host that echoes what it was handed
      // fails the byte comparison; a host that normalises passes. That is the
      // whole cross-host claim, stated in bytes.
      //
      // Both slots ride in one vector on purpose: a host that fixed `effect`
      // alone would still emit `"holes":[]` and pass a single-slot fixture.
      { Id = "lenient-1670-fragment-decl-redundant-defaults"
        LenientJson =
          """{"id":"len-1670-frag","kind":{"$type":"FragmentDecl","body":{"id":"len-1670-frag-body","kind":{"$type":"Markdown","text":"Template body"}},"effect":{"determinism":"Deterministic","hostEffect":"Pure"},"holes":[],"name":"card-template"}}"""
        VerboseJson =
          """{"id":"len-1670-frag","kind":{"$type":"FragmentDecl","body":{"id":"len-1670-frag-body","kind":{"$type":"Markdown","text":"Template body"}},"name":"card-template"}}"""
        Description =
          "Parameterised fragments — a `FragmentDecl` carrying the REDUNDANT pure-deterministic `effect` and an empty `holes` list is decode-accepted and re-encodes with both keys OMITTED. Neither slot is optional-with-a-convention any more: both are omit-at-default on every conformant host, so the redundant form is input-only (Phase 1670)" }

      // ─── Phase 1962 — a multi-select's `value` is dropped ───────────────
      //
      // Until Phase 1962 the type model required `value` on every `Select`, so
      // every multi-select carried a meaningless empty `Static` beside its real
      // `values` binding, and models that followed the type wrote a REAL binding
      // there too (measured: 14 of the 16 stored emissions carrying both). The
      // canonical multi-select now carries `values` and no `value`; any `value`
      // beside `"multiple":true` stays decode-accepted, so every stored document
      // (eval results, saved sessions, op-streams) still reads, and normalises
      // to the clean form. Three spellings ride, one per child, so a host that
      // matched only one fails the others: the bare `{"$type":"Static"}` the
      // encoder wrote, the `"value":null` form the pre-429 encoder wrote, and a
      // State binding of the kind models emit.
      { Id = "lenient-1962-multiselect-value-dropped"
        LenientJson =
          """{"id":"len-1962","kind":{"$type":"Box","children":[{"id":"len-1962-tags","kind":{"$type":"Select","label":"Tags","multiple":true,"source":{"$type":"Static","value":[{"label":"Red","value":"red"},{"label":"Green","value":"green"}]},"value":{"$type":"Static"},"values":{"$type":"State","key":"tags"}}},{"id":"len-1962-depts","kind":{"$type":"Select","label":"Departments","multiple":true,"source":{"$type":"Static","value":[{"label":"Sales","value":"sales"}]},"value":{"$type":"Static","value":null},"values":{"$type":"Filter","name":"depts"}}},{"id":"len-1962-cats","kind":{"$type":"Select","label":"Categories","multiple":true,"source":{"$type":"Static","value":[{"label":"Auth","value":"Auth"}]},"value":{"$type":"State","defaultValue":"Auth","key":"category-primary"},"values":{"$type":"State","key":"categories"}}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}"""
        VerboseJson =
          """{"id":"len-1962","kind":{"$type":"Box","children":[{"id":"len-1962-tags","kind":{"$type":"Select","label":"Tags","multiple":true,"source":{"$type":"Static","value":[{"label":"Red","value":"red"},{"label":"Green","value":"green"}]},"values":{"$type":"State","key":"tags"}}},{"id":"len-1962-depts","kind":{"$type":"Select","label":"Departments","multiple":true,"source":{"$type":"Static","value":[{"label":"Sales","value":"sales"}]},"values":{"$type":"Filter","name":"depts"}}},{"id":"len-1962-cats","kind":{"$type":"Select","label":"Categories","multiple":true,"source":{"$type":"Static","value":[{"label":"Auth","value":"Auth"}]},"values":{"$type":"State","key":"categories"}}}],"layout":{"$type":"Flex","direction":"Vertical"}}}"""
        Description =
          "§3.2 — a multi-select (`\"multiple\":true`) carrying a `value` beside its `values` decodes and re-encodes WITHOUT `value`: a multi-select carries `values` and no `value`, and never reads one. Three spellings, one per child: the empty-`Static` placeholder every pre-1962 multi-select carried (bare, and with `\"value\":null`) and a real State binding of the kind models wrote beside `values`. A malformed `value` still refuses as a malformed binding (Phase 1962)" }

      // ─── Phase 2300 — the declared-default rule, one vector per field family ──
      //
      // §3.6's rule is one sentence: a field with a declared default is ABSENT
      // from the canonical form at that default, on every kind, and a document
      // carrying the default explicitly decodes to the same value and
      // re-encodes without it. Phase 2300 declared the default of the fifteen
      // fields of the Phase 1963 list that were `required` until then; the
      // declared default is the authoring default (`Defaults.fs`), which is why
      // `Modal.dismissable` and `CodeBlock.copyable` omit when TRUE. One vector
      // per family — booleans and the empty list, enum cases, and binding
      // initial values — pins the explicit-default spelling every stored
      // document carries.
      { Id = "lenient-2300-declared-default-booleans"
        LenientJson =
          """{"id":"len-2300-bool","kind":{"$type":"Box","children":[{"id":"len-2300-link","kind":{"$type":"Link","download":false,"href":{"$type":"Static","value":"/about"},"label":"About us"}},{"id":"len-2300-list","kind":{"$type":"List","items":["First"],"ordered":false}},{"id":"len-2300-code","kind":{"$type":"CodeBlock","code":"let x = 1","copyable":true,"highlightLines":[],"language":"fsharp","lineNumbers":false}},{"id":"len-2300-upload","kind":{"$type":"FileUpload","accept":[".csv"],"label":"Upload CSV","multiple":false}},{"id":"len-2300-form","kind":{"$type":"Form","fields":[{"id":"guest-name","kind":{"$type":"Text"},"label":"Name","required":false}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":"Book"}},{"id":"len-2300-modal","kind":{"$type":"Modal","children":[{"id":"len-2300-md","kind":{"$type":"Markdown","text":"Updated hourly."}}],"dismissable":true,"heading":"Confirm","open":{"$type":"Static","value":false}}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}"""
        VerboseJson =
          """{"id":"len-2300-bool","kind":{"$type":"Box","children":[{"id":"len-2300-link","kind":{"$type":"Link","href":{"$type":"Static","value":"/about"},"label":"About us"}},{"id":"len-2300-list","kind":{"$type":"List","items":["First"]}},{"id":"len-2300-code","kind":{"$type":"CodeBlock","code":"let x = 1","language":"fsharp"}},{"id":"len-2300-upload","kind":{"$type":"FileUpload","accept":[".csv"],"label":"Upload CSV"}},{"id":"len-2300-form","kind":{"$type":"Form","fields":[{"id":"guest-name","kind":{"$type":"Text"},"label":"Name"}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":"Book"}},{"id":"len-2300-modal","kind":{"$type":"Modal","children":[{"id":"len-2300-md","kind":{"$type":"Markdown","text":"Updated hourly."}}],"heading":"Confirm","open":{"$type":"Static","value":false}}}],"layout":{"$type":"Flex","direction":"Vertical"}}}"""
        Description =
          "§3.6 — the declared-default rule over the boolean and list fields Phase 2300 declared: `Flex.wrap`, `Link.download`, `List.ordered`, `CodeBlock.lineNumbers` / `highlightLines`, `FileUpload.multiple`, `FormField.required` (each `false` / `[]`), and the two that omit when TRUE — `CodeBlock.copyable` (a code block is copyable unless it says otherwise) and `Modal.dismissable` (an overlay is dismissable unless it says otherwise, the `Toast` polarity). Each written explicitly at its default decodes to the same tree and re-encodes WITHOUT the member; the same field at the non-default value is unchanged (Phase 2300)" }

      { Id = "lenient-2300-declared-default-enums"
        LenientJson =
          """{"id":"len-2300-enum","kind":{"$type":"Box","children":[{"id":"len-2300-heading","kind":{"$type":"Heading","level":2,"text":"Channel performance","variant":"Standard"}},{"id":"len-2300-badge","kind":{"$type":"Badge","label":"Beta","variant":"Neutral"}},{"id":"len-2300-button","kind":{"$type":"Button","label":"Save","onClick":{"$type":"Chain","ops":[]},"variant":"Secondary"}},{"id":"len-2300-image","kind":{"$type":"Image","alt":"Logo","src":{"$type":"Static","value":"/logo.png"},"variant":"Default"}},{"id":"len-2300-filters","kind":{"$type":"Filters","items":[{"kind":{"$type":"SegmentedChoice","options":{"$type":"Static","value":[{"label":"Low","value":"low"},{"label":"High","value":"high"}]},"orientation":"Horizontal"},"label":"Tier","name":"tier"}]}}],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Group"}}"""
        VerboseJson =
          """{"id":"len-2300-enum","kind":{"$type":"Box","children":[{"id":"len-2300-heading","kind":{"$type":"Heading","level":2,"text":"Channel performance"}},{"id":"len-2300-badge","kind":{"$type":"Badge","label":"Beta"},"style":{"tone":"Subdued"}},{"id":"len-2300-button","kind":{"$type":"Button","label":"Save","onClick":{"$type":"Chain","ops":[]}},"style":{"appearance":"Outline"}},{"id":"len-2300-image","kind":{"$type":"Image","alt":"Logo","src":{"$type":"Static","value":"/logo.png"}}},{"id":"len-2300-filters","kind":{"$type":"Filters","items":[{"kind":{"$type":"SegmentedChoice","options":{"$type":"Static","value":[{"label":"Low","value":"low"},{"label":"High","value":"high"}]}},"label":"Tier","name":"tier"}]}}],"layout":{"$type":"Flex","direction":"Vertical"}}}"""
        Description =
          "§3.6 — the declared-default rule over `Image.variant` (`Default`), `SegmentedChoice.orientation` (`Horizontal`), and `Heading.variant` (`Standard`), plus D79 lowering of legacy `Badge.variant` (`Neutral`→`Subdued`) and `Button.variant` (`Secondary`→`Outline`)" }

      { Id = "lenient-2300-declared-default-bindings"
        LenientJson =
          """{"id":"len-2300-binding","kind":{"$type":"Stepper","activeStep":{"$type":"Static","value":0},"children":[{"id":"len-2300-s1","kind":{"$type":"Markdown","text":"One"}},{"id":"len-2300-s2","kind":{"$type":"Markdown","text":"Two"}}]}}"""
        VerboseJson =
          """{"id":"len-2300-binding","kind":{"$type":"Stepper","children":[{"id":"len-2300-s1","kind":{"$type":"Markdown","text":"One"}},{"id":"len-2300-s2","kind":{"$type":"Markdown","text":"Two"}}]}}"""
        Description =
          "§3.6 — the declared-default rule over a binding-valued initial slot: `Stepper.activeStep` omits at `Static{value=0}` (the `Tabs.activeIndex` precedent). Written explicitly at its default it re-encodes WITHOUT the member; a State-bound `activeStep` is not a default and is kept (Phase 2300)" }

      // ─── Phase 2451 — the alias-shim vectors of a declared old emitter profile ──
      //
      // `panel@1.0` is the `panel` lineage written in the spelling before Phase
      // 1811 renamed the form-field `Date` to `DateTime` (WIRE_FORMAT §11.4,
      // §15.6). A device that emits it keeps emitting it, so every codec host
      // carries the §16 alias for it under the producer-support commitment. The
      // panel's expected bytes are exactly the `panel@1.1` node vector
      // (`nodes/emitter-panel.json`): the shim maps the old device's first frame
      // onto the current canonical frame and nothing else.

      { Id = "lenient-2451-panel-1-0"
        LenientJson =
          """{"id":"emitter-panel","kind":{"$type":"Box","children":[{"id":"panel-title","kind":{"$type":"Heading","level":2,"text":"Cold room 3"}},{"id":"panel-temp","kind":{"$type":"Metric","label":"Temperature","value":{"$type":"Static","value":4}}},{"id":"panel-status","kind":{"$type":"Badge","label":"Cooling","variant":"Success"}},{"id":"panel-defrost","kind":{"$type":"Button","label":"Start defrost","onClick":{"$type":"Dispatch"}}},{"id":"panel-schedule","kind":{"$type":"Form","fields":[{"id":"minutes","kind":{"$type":"Number","value":{"$type":"Static","value":45}},"label":"Minutes","required":true},{"id":"start","kind":{"$type":"Date","value":{"$type":"Static","value":"06:00"},"variant":"Time"},"label":"Start at"}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Schedule"}}],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Group"}}"""
        VerboseJson =
          """{"id":"emitter-panel","kind":{"$type":"Box","children":[{"id":"panel-title","kind":{"$type":"Heading","level":2,"text":"Cold room 3"}},{"id":"panel-temp","kind":{"$type":"Metric","label":"Temperature","value":{"$type":"Static","value":4}}},{"id":"panel-status","kind":{"$type":"Badge","label":"Cooling"},"style":{"tone":"Success"}},{"id":"panel-defrost","kind":{"$type":"Button","label":"Start defrost","onClick":{"$type":"Dispatch"}}},{"id":"panel-schedule","kind":{"$type":"Form","fields":[{"id":"minutes","kind":{"$type":"Number","value":{"$type":"Static","value":45}},"label":"Minutes","required":true},{"id":"start","kind":{"$type":"DateTime","value":{"$type":"Static","value":"06:00"},"variant":"Time"},"label":"Start at"}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Schedule"}}],"layout":{"$type":"Flex","direction":"Vertical"}}}"""
        Description =
          "§15.6 producer-support shim (Phase 2451) — the `panel@1.0` emitter profile's first frame, written in the spelling before Phase 1811 (`Date` field) and D79 (`Badge.variant`). Every codec host decodes it through §16 lowering and re-encodes the current `panel@1.1` panel byte for byte" }

      { Id = "lenient-2451-panel-schedule-1-0"
        LenientJson =
          """{"id":"panel-schedule","kind":{"$type":"Form","fields":[{"id":"minutes","kind":{"$type":"Number","value":{"$type":"Static","value":45}},"label":"Minutes","required":true},{"id":"start","kind":{"$type":"Date","value":{"$type":"Static","value":"06:00"},"variant":"Time"},"label":"Start at"}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Schedule"}}"""
        VerboseJson =
          """{"id":"panel-schedule","kind":{"$type":"Form","fields":[{"id":"minutes","kind":{"$type":"Number","value":{"$type":"Static","value":45}},"label":"Minutes","required":true},{"id":"start","kind":{"$type":"DateTime","value":{"$type":"Static","value":"06:00"},"variant":"Time"},"label":"Start at"}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Schedule"}}"""
        Description =
          "§15.6 producer-support shim (Phase 2451) — the `panel@1.0` schedule form on its own, the node a frame of that revision carries when it re-inserts the form. Decodes through the §16 `Date` alias and re-encodes in the current spelling" }

      // ─── Phase 2413 — `Select.multiple` joins the omit-at-default rule ────
      //
      // Phase 1962 made `multiple` "an ordinary optional field, emitted as
      // authored", so an explicit `false` was a canonical node vector
      // (`nodes/select-multiple-false.json`). Phase 2300's canonical form is ONE
      // rule with no per-kind exception — a field with a declared default is
      // absent when it holds it — and `FileUpload.multiple` already followed it.
      // The same bytes move here: an explicit `false` still decodes (a
      // single-select, carrying `value`) and re-encodes WITHOUT the member. A
      // host that keeps the key, or refuses it, fails this vector.
      { Id = "lenient-2413-select-multiple-false"
        LenientJson =
          """{"id":"select-multiple-false","kind":{"$type":"Select","label":"Size","multiple":false,"onChange":"<closure>","source":{"$type":"Static","value":[{"label":"Small","value":"s"},{"label":"Large","value":"l"}]},"value":{"$type":"Static","value":"s"}}}"""
        VerboseJson =
          """{"id":"select-multiple-false","kind":{"$type":"Select","label":"Size","onChange":"<closure>","source":{"$type":"Static","value":[{"label":"Small","value":"s"},{"label":"Large","value":"l"}]},"value":{"$type":"Static","value":"s"}}}"""
        Description =
          "§3.6 / §16 (Phase 2413) — `Select.multiple` is omit-at-default like every other defaulted boolean: an explicit `\"multiple\":false` decodes as a single-select and re-encodes without the member. It was the canonical node vector `nodes/select-multiple-false.json` (Phase 1962) until the canonical form lost its last per-kind exception" }

      // ─── Phase 1670 — the `FragmentRef` twin, and why it is NOT here ───────
      //
      // `FragmentRefSpec.Args = Some Map.empty` is the third member of the same
      // class: `"args":{}` where the canonical form omits the key. It is NOT
      // pinned by a vector, because the F# host does not yet normalise it — the
      // codegen's default-literal renderer has no map arm, so the field cannot be
      // declared omit-at-default without a change to the substrate's IDL engine,
      // which is a different repository and a different release. A vector landed
      // now would fail the reference host on arrival, which is how a corpus stops
      // being read. Recorded here rather than left as an unexplained asymmetry;
      // the note in `Vocabulary.fs` beside the field is the other half.

      // ─── Phase 3159 (D78) — legacy `BoxRole` §16 lowering ──────────────────
      { Id = "lenient-3159-box-role-dashboard"
        LenientJson =
          """{"id":"len-3159-dash","kind":{"$type":"Box","children":[{"id":"len-3159-d1","kind":{"$type":"Markdown","text":"Metrics"}}],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Dashboard"}}"""
        VerboseJson =
          """{"id":"len-3159-dash","kind":{"$type":"Box","children":[{"id":"len-3159-d1","kind":{"$type":"Markdown","text":"Metrics"}}],"layout":{"$type":"Auto"},"role":"Section"}}"""
        Description =
          "§16 / D78 (Phase 3159) — legacy Box role:\"Dashboard\" lowers to Role=Section and Layout=Auto (never Main)" }

      { Id = "lenient-3159-box-role-card"
        LenientJson =
          """{"id":"len-3159-card","kind":{"$type":"Box","children":[{"id":"len-3159-c1","kind":{"$type":"Markdown","text":"Body"}}],"heading":"Card","layout":{"$type":"Flex","direction":"Vertical"},"role":"Card"}}"""
        VerboseJson =
          """{"id":"len-3159-card","kind":{"$type":"Box","children":[{"id":"len-3159-c1","kind":{"$type":"Markdown","text":"Body"}}],"heading":"Card","layout":{"$type":"Flex","direction":"Vertical"},"role":"Section"},"style":{"appearance":"Outline","surface":"Region"}}"""
        Description =
          "§16 / D78 (Phase 3159) — legacy Box role:\"Card\" lowers to Role=Section and supplies Region surface + Outline appearance when unset" }

      { Id = "lenient-3159-box-role-card-preserves-style"
        LenientJson =
          """{"id":"len-3159-card-styled","kind":{"$type":"Box","children":[],"layout":{"$type":"Flex","direction":"Horizontal"},"role":"Card"},"style":{"appearance":"Subtle","surface":"Sunken"}}"""
        VerboseJson =
          """{"id":"len-3159-card-styled","kind":{"$type":"Box","children":[],"layout":{"$type":"Flex","direction":"Horizontal"},"role":"Section"},"style":{"appearance":"Subtle","surface":"Sunken"}}"""
        Description =
          "§16 / D78 (Phase 3159) — legacy Box role:\"Card\" lowers to Role=Section while preserving explicit non-Auto surface/appearance" }

      { Id = "lenient-3159-box-role-separator"
        LenientJson =
          """{"id":"len-3159-sep","kind":{"$type":"Box","children":[],"layout":{"$type":"Flex","direction":"Horizontal"},"role":"Separator"}}"""
        VerboseJson = """{"id":"len-3159-sep","kind":{"$type":"Divider"}}"""
        Description = "§16 / D78 (Phase 3159) — childless legacy Box role:\"Separator\" lowers to leaf NodeKind.Divider" }

      { Id = "lenient-3159-box-role-separator-labelled-vertical"
        LenientJson =
          """{"id":"len-3159-sep-v","kind":{"$type":"Box","children":[],"heading":"OR","layout":{"$type":"Flex","direction":"Vertical"},"role":"Separator"}}"""
        VerboseJson = """{"id":"len-3159-sep-v","kind":{"$type":"Divider","label":"OR","orientation":"Vertical"}}"""
        Description =
          "§16 / D78 (Phase 3159) — childless legacy Box role:\"Separator\" carrying heading + vertical layout lowers to labelled vertical NodeKind.Divider" }

      // ─── Phase 3160 (D79) — legacy per-spec style lowering onto Node.Style ──
      { Id = "lenient-3160-button-variants"
        LenientJson =
          """{"id":"len-3160-btns","kind":{"$type":"Box","children":[{"id":"b-p","kind":{"$type":"Button","label":"Save","onClick":{"$type":"Chain","ops":[]},"variant":"Primary"}},{"id":"b-s","kind":{"$type":"Button","label":"Cancel","onClick":{"$type":"Chain","ops":[]},"variant":"Secondary"}},{"id":"b-t","kind":{"$type":"Button","label":"More","onClick":{"$type":"Chain","ops":[]},"variant":"Tertiary"}},{"id":"b-d","kind":{"$type":"Button","label":"Delete","onClick":{"$type":"Chain","ops":[]},"variant":"Destructive"}}],"layout":{"$type":"Auto"}}}"""
        VerboseJson =
          """{"id":"len-3160-btns","kind":{"$type":"Box","children":[{"id":"b-p","kind":{"$type":"Button","label":"Save","onClick":{"$type":"Chain","ops":[]}},"style":{"appearance":"Solid","tone":"Brand"}},{"id":"b-s","kind":{"$type":"Button","label":"Cancel","onClick":{"$type":"Chain","ops":[]}},"style":{"appearance":"Outline"}},{"id":"b-t","kind":{"$type":"Button","label":"More","onClick":{"$type":"Chain","ops":[]}},"style":{"appearance":"Plain","tone":"Brand"}},{"id":"b-d","kind":{"$type":"Button","label":"Delete","onClick":{"$type":"Chain","ops":[]}},"style":{"appearance":"Solid","tone":"Critical"}}],"layout":{"$type":"Auto"}}}"""
        Description =
          "§16 / D79 (Phase 3160) — Button.variant (Primary/Secondary/Tertiary/Destructive) lowers to Node.Style Tone + Appearance" }

      { Id = "lenient-3160-badge-variants"
        LenientJson =
          """{"id":"len-3160-bdgs","kind":{"$type":"Box","children":[{"id":"g-n","kind":{"$type":"Badge","label":"Neutral","variant":"Neutral"}},{"id":"g-d","kind":{"$type":"Badge","label":"Default","variant":"Default"}},{"id":"g-b","kind":{"$type":"Badge","label":"Brand","variant":"Brand"}},{"id":"g-s","kind":{"$type":"Badge","label":"Success","variant":"Success"}},{"id":"g-w","kind":{"$type":"Badge","label":"Warning","variant":"Warning"}},{"id":"g-c","kind":{"$type":"Badge","label":"Critical","variant":"Critical"}},{"id":"g-i","kind":{"$type":"Badge","label":"Info","variant":"Info"}}],"layout":{"$type":"Auto"}}}"""
        VerboseJson =
          """{"id":"len-3160-bdgs","kind":{"$type":"Box","children":[{"id":"g-n","kind":{"$type":"Badge","label":"Neutral"},"style":{"tone":"Subdued"}},{"id":"g-d","kind":{"$type":"Badge","label":"Default"},"style":{"tone":"Subdued"}},{"id":"g-b","kind":{"$type":"Badge","label":"Brand"},"style":{"tone":"Brand"}},{"id":"g-s","kind":{"$type":"Badge","label":"Success"},"style":{"tone":"Success"}},{"id":"g-w","kind":{"$type":"Badge","label":"Warning"},"style":{"tone":"Warning"}},{"id":"g-c","kind":{"$type":"Badge","label":"Critical"},"style":{"tone":"Critical"}},{"id":"g-i","kind":{"$type":"Badge","label":"Info"},"style":{"tone":"Info"}}],"layout":{"$type":"Auto"}}}"""
        Description = "§16 / D79 (Phase 3160) — Badge.variant lowers to Node.Style Tone (Neutral/Default -> Subdued)" }

      { Id = "lenient-3160-heading-variants"
        LenientJson =
          """{"id":"len-3160-hdgs","kind":{"$type":"Box","children":[{"id":"h-s","kind":{"$type":"Heading","level":2,"text":"Standard","variant":"Standard"}},{"id":"h-e","kind":{"$type":"Heading","level":3,"text":"Eyebrow","variant":"Eyebrow"}},{"id":"h-c","kind":{"$type":"Heading","level":4,"text":"Caption","variant":"Caption"}},{"id":"h-l","kind":{"$type":"Heading","level":2,"text":"Lead","variant":"Lead"}}],"layout":{"$type":"Auto"}}}"""
        VerboseJson =
          """{"id":"len-3160-hdgs","kind":{"$type":"Box","children":[{"id":"h-s","kind":{"$type":"Heading","level":2,"text":"Standard"}},{"id":"h-e","kind":{"$type":"Heading","level":3,"text":"Eyebrow"},"style":{"role":"Eyebrow"}},{"id":"h-c","kind":{"$type":"Heading","level":4,"text":"Caption"},"style":{"role":"Caption"}},{"id":"h-l","kind":{"$type":"Heading","level":2,"text":"Lead"},"style":{"role":"Lede"}}],"layout":{"$type":"Auto"}}}"""
        Description =
          "§16 / D79 (Phase 3160) — Heading.variant (Standard/Eyebrow/Caption/Lead) lowers to Node.Style Role (None/Eyebrow/Caption/Lede)" }

      { Id = "lenient-3160-spec-tone-weight-emphasis"
        LenientJson =
          """{"id":"len-3160-specs","kind":{"$type":"Box","children":[{"id":"s-co","kind":{"$type":"Callout","body":"Note","tone":"Info"}},{"id":"s-to","kind":{"$type":"Toast","message":"Saved","open":{"$type":"Static","value":true},"tone":"Warning"}},{"id":"s-pr","kind":{"$type":"Progress","fraction":{"$type":"Static","value":0.5},"tone":"Success"}},{"id":"s-ic","kind":{"$type":"Icon","icon":"alert","tone":"Critical"}},{"id":"s-mt","kind":{"$type":"Metric","emphasis":"Loud","label":"ARR","tone":"Brand","value":{"$type":"Static","value":100},"weight":"Compact"}},{"id":"s-fa","kind":{"$type":"Fact","emphasis":true,"label":"Owner","tone":"Info","value":"Team"}},{"id":"s-f0","kind":{"$type":"Fact","emphasis":false,"label":"Env","value":"Prod"}},{"id":"s-lv","kind":{"$type":"LabelValueRow","emphasis":true,"label":"Margin","value":{"$type":"Static","value":0.5}}}],"layout":{"$type":"Auto"}}}"""
        VerboseJson =
          """{"id":"len-3160-specs","kind":{"$type":"Box","children":[{"id":"s-co","kind":{"$type":"Callout","body":"Note"},"style":{"tone":"Info"}},{"id":"s-to","kind":{"$type":"Toast","message":"Saved","open":{"$type":"Static","value":true}},"style":{"tone":"Warning"}},{"id":"s-pr","kind":{"$type":"Progress","fraction":{"$type":"Static","value":0.5}},"style":{"tone":"Success"}},{"id":"s-ic","kind":{"$type":"Icon","icon":"alert"},"style":{"tone":"Critical"}},{"id":"s-mt","kind":{"$type":"Metric","label":"ARR","value":{"$type":"Static","value":100}},"style":{"emphasis":"Loud","tone":"Brand","weight":"Compact"}},{"id":"s-fa","kind":{"$type":"Fact","label":"Owner","value":"Team"},"style":{"emphasis":"Loud","tone":"Info"}},{"id":"s-f0","kind":{"$type":"Fact","label":"Env","value":"Prod"}},{"id":"s-lv","kind":{"$type":"LabelValueRow","label":"Margin","value":{"$type":"Static","value":0.5}},"style":{"emphasis":"Loud"}}],"layout":{"$type":"Auto"}}}"""
        Description =
          "§16 / D79 (Phase 3160) — Callout/Toast/Progress/Icon tone, Metric tone/weight/emphasis, Fact tone/emphasis, and LabelValueRow emphasis lower onto Node.Style" }

      { Id = "lenient-3160-explicit-style-wins"
        LenientJson =
          """{"id":"len-3160-wins","kind":{"$type":"Box","children":[{"id":"w-btn","kind":{"$type":"Button","label":"Run","onClick":{"$type":"Chain","ops":[]},"variant":"Primary"},"style":{"appearance":"Outline","tone":"Warning"}},{"id":"w-hdg","kind":{"$type":"Heading","level":2,"text":"Sub","variant":"Eyebrow"},"style":{"role":"Caption"}},{"id":"w-met","kind":{"$type":"Metric","emphasis":"Quiet","label":"KPI","tone":"Critical","value":{"$type":"Static","value":42},"weight":"Compact"},"style":{"emphasis":"Loud","weight":"Spacious"}}],"layout":{"$type":"Auto"}}}"""
        VerboseJson =
          """{"id":"len-3160-wins","kind":{"$type":"Box","children":[{"id":"w-btn","kind":{"$type":"Button","label":"Run","onClick":{"$type":"Chain","ops":[]}},"style":{"appearance":"Outline","tone":"Warning"}},{"id":"w-hdg","kind":{"$type":"Heading","level":2,"text":"Sub"},"style":{"role":"Caption"}},{"id":"w-met","kind":{"$type":"Metric","label":"KPI","value":{"$type":"Static","value":42}},"style":{"emphasis":"Loud","tone":"Critical","weight":"Spacious"}}],"layout":{"$type":"Auto"}}}"""
        Description =
          "§16 / D79 (Phase 3160) — explicit non-default Node.Style axes win over legacy per-spec fields while default axes still absorb legacy values" }

      { Id = "lenient-2538-toggle-explicit-switch"
        LenientJson =
          """{"id":"len-2538-tog","kind":{"$type":"Toggle","appearance":"Switch","label":{"$type":"Literal","text":"Alerts"},"value":{"$type":"Static","value":true}}}"""
        VerboseJson =
          """{"id":"len-2538-tog","kind":{"$type":"Toggle","label":{"$type":"Literal","text":"Alerts"},"value":{"$type":"Static","value":true}}}"""
        Description =
          "§16 / D104 (Phase 2538) — explicit default Toggle.appearance \"Switch\" is accepted leniently and normalises away on re-encode" } ]
