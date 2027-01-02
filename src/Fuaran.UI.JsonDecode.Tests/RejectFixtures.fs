module Fuaran.UI.JsonDecode.Tests.RejectFixtures

// ============================================================================
//  Reject-fixture corpus (data form).
//
//  Each entry is a hand-authored bad-shape JSON blob that must fail decoding
//  with a specific `DecodeError` Code + Path prefix. They live in this
//  data table so a single source feeds BOTH the corpus emitter
//  (`Corpus.emit` writes one `reject/<id>.json` per entry + manifest
//  metadata) AND the reject-fixture test suite (which loads the corpus).
//
//  The `Id` doubles as the corpus filename stem (`reject/<id>.json`) and the
//  manifest `id`. The `ExpectedCode` / `ExpectedPath` become the manifest's
//  `expectedErrorCode` / `expectedPath` — the conformance contract a second
//  host (e.g. the Wave 9 TS decoder) asserts against without reading F#.
// ============================================================================

open Fuaran.UI.Ops.JsonDecode

type RejectFixture =
    {
        /// Corpus filename stem + manifest id.
        Id: string
        /// The malformed wire payload.
        Json: string
        /// Expected `DecodeError.Code` (manifest `expectedErrorCode`).
        ExpectedCode: DecodeErrorCode
        /// Expected `DecodeError.Path` prefix (manifest `expectedPath`).
        ExpectedPath: string
        /// `true` ⇒ decode via `decodeOp`; `false` ⇒ `decodeNode`.
        IsOp: bool
        /// Human-readable corpus/manifest description.
        Description: string
    }

let all: RejectFixture list =
    [
      // ─── INVALID_JSON ────────────────────────────────────────────────
      { Id = "reject-invalid-garbage"
        Json = "this is not json"
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description = "garbage input" }
      { Id = "reject-invalid-truncated"
        Json = "{\"id\":"
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description = "truncated object" }
      { Id = "reject-invalid-empty"
        Json = ""
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description = "empty string" }

      // ─── MISSING_FIELD ───────────────────────────────────────────────
      { Id = "reject-missing-node-id"
        Json =
          """{"kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.id"
        IsOp = false
        Description = "Node missing id" }
      { Id = "reject-missing-node-kind"
        Json = """{"id":"x","state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind"
        IsOp = false
        Description = "Node missing kind" }
      // Phase 460 retired `reject-missing-style-tone`: a `style` object missing
      // `tone` is now VALID (restore-on-absence to `ToneVariant.Default`, §3.6),
      // so the old reject fixture contradicts the shipped decoder. The read-compat
      // + omit-when-default behaviour is pinned by StyleOmitDefaultTests.fs.
      { Id = "reject-missing-markdown-text"
        Json =
          """{"id":"x","kind":{"$type":"Markdown"},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.text"
        IsOp = false
        Description = "Markdown spec missing text" }
      // Phase 2536 — `Text.text` is required, as `Markdown.text` is.
      { Id = "reject-missing-text-text"
        Json =
          """{"id":"x","kind":{"$type":"Text"},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.text"
        IsOp = false
        Description = "Text spec missing text" }
      // Phase 2536 — a `Text` at a NODE position shaped like the `Text` form field
      // (a `value` binding, no `text`). The tag is read in the family its position
      // names (WIRE_FORMAT 11.4), so this is the node kind missing its text, and the
      // field's `value` is a member the node kind does not declare (2 rule 2).
      { Id = "reject-text-node-shaped-as-field"
        Json = """{"id":"x","kind":{"$type":"Text","value":{"$type":"State","defaultValue":"","key":"query"}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.text"
        IsOp = false
        Description =
          "a Text at a node position shaped like the Text form field: read as the node kind, which requires text (WIRE_FORMAT 11.4)" }
      // Phase 2538 (D104) — a Toggle at a NODE position shaped like the Toggle form
      // field (carries `value` but no `label`): read as NodeKind.Toggle per §11.4.
      { Id = "reject-missing-toggle-label"
        Json = """{"id":"x","kind":{"$type":"Toggle","value":{"$type":"State","defaultValue":false,"key":"flag"}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.label"
        IsOp = false
        Description = "Toggle node missing required label (also covers a FormFieldKind.Toggle placed at node position)" }
      { Id = "reject-missing-toggle-value"
        Json = """{"id":"x","kind":{"$type":"Toggle","label":{"$type":"Literal","text":"Flag"}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.value"
        IsOp = false
        Description = "Toggle node missing required value binding" }
      { Id = "reject-toggle-unknown-appearance"
        Json =
          """{"id":"x","kind":{"$type":"Toggle","appearance":"Radio","label":{"$type":"Literal","text":"Flag"},"value":{"$type":"Static","value":false}}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.appearance"
        IsOp = false
        Description = "Toggle appearance must be Switch or Checkbox" }
      { Id = "reject-callout-invalid-on-dismiss"
        Json =
          """{"id":"x","kind":{"$type":"Callout","body":{"$type":"Literal","text":"Hi"},"dismissable":true,"onDismiss":"nope"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.onDismiss"
        IsOp = false
        Description = "Callout.onDismiss must be an Action object" }
      { Id = "reject-missing-metric-value"
        Json =
          """{"id":"x","kind":{"$type":"Metric","label":{"$type":"Literal","text":"L"},"format":{"$type":"None"}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.value"
        IsOp = false
        Description = "Metric spec missing value" }
      { Id = "reject-missing-binding-type"
        Json =
          """{"id":"x","kind":{"$type":"Metric","label":{"$type":"Literal","text":"L"},"format":{"$type":"None"},"value":{"value":1.0}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.value.$type"
        IsOp = false
        Description = "Binding missing $type" }
      { Id = "reject-missing-custom-moduleid"
        Json =
          """{"id":"x","kind":{"$type":"Custom","componentId":"c","props":{}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.moduleId"
        IsOp = false
        Description = "Custom missing moduleId" }
      // Switch (Phase 392) — each required field isolated (the decoder checks
      // stateKey, then cases, then default; duplicate `match` values are a
      // validator error FUARAN082, NOT a decode reject — first-match-wins keeps
      // decode structural, mirroring FragmentDecl name collisions).
      { Id = "reject-missing-switch-statekey"
        Json =
          """{"id":"x","kind":{"$type":"Switch","cases":[{"match":"a","child":{"id":"c","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"A"}}}}],"default":{"id":"d","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"D"}}}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.stateKey"
        IsOp = false
        Description = "Switch missing stateKey" }
      { Id = "reject-missing-switch-cases"
        Json =
          """{"id":"x","kind":{"$type":"Switch","stateKey":"v","default":{"id":"d","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"D"}}}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.cases"
        IsOp = false
        Description = "Switch missing cases" }
      { Id = "reject-missing-switch-default"
        Json =
          """{"id":"x","kind":{"$type":"Switch","stateKey":"v","cases":[{"match":"a","child":{"id":"c","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"A"}}}}]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.default"
        IsOp = false
        Description = "Switch missing default Node" }
      { Id = "reject-missing-mount-scopeid"
        Json =
          """{"id":"x","kind":{"$type":"Mount","channel":{"direction":"OutOnly"},"capabilities":[],"onBubble":"<closure>"},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.scopeId"
        IsOp = false
        Description = "Mount missing scopeId (§4o)" }

      // ─── WRONG_TYPE ──────────────────────────────────────────────────
      { Id = "reject-wrongtype-id"
        Json =
          """{"id":42,"kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.id"
        IsOp = false
        Description = "Node id is integer not string" }
      { Id = "reject-wrongtype-kind"
        Json =
          """{"id":"x","kind":"Markdown","state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind"
        IsOp = false
        Description = "Node kind is a bare string not an object" }
      { Id = "reject-wrongtype-heading-level"
        Json =
          """{"id":"x","kind":{"$type":"Heading","level":"two","text":{"$type":"Literal","text":"H"}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.level"
        IsOp = false
        Description = "Heading level is string not number" }
      { Id = "reject-wrongtype-style-tone"
        Json =
          """{"id":"x","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"state":{},"style":{"emphasis":"Normal","tone":7,"weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.style.tone"
        IsOp = false
        Description = "Style.tone is integer not string" }
      { Id = "reject-wrongtype-box-children"
        Json =
          """{"id":"x","kind":{"$type":"Box","children":{},"layout":{"$type":"Auto"},"role":"Group"},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.children"
        IsOp = false
        Description = "Box children is object not array" }
      { Id = "reject-wrongtype-discriminator"
        Json =
          """{"id":"x","kind":{"$type":"Markdown","text":{"$type":42,"text":"x"}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.text.$type"
        IsOp = false
        Description = "Discriminator under Style is number" }
      { Id = "reject-wrongtype-static-sort-column"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[],"source":{"$type":"Static","value":[]},"staticRows":{"defaultSort":{"column":-1,"direction":"asc"},"headers":["A"],"rows":[["1"],["2"]]}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.staticRows.defaultSort.column"
        IsOp = false
        Description =
          "staticRows defaultSort column -1 — a header index is non-negative; the schema says the same with minimum:0 (Phase 801)" }
      { Id = "reject-wrongtype-grid-default-sort-column"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[],"defaultSort":{"column":-1,"direction":"asc"},"source":{"$type":"Static","value":[]}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.defaultSort.column"
        IsOp = false
        Description =
          "bound-grid defaultSort column -1 — the same non-negative bound the staticRows spelling carries, same record, same message (Phase 861)" }
      // Phase 863 — the grid-behaviour family's NEAR MISSES. Each of these
      // decoded silently before: rule 2 tolerates unknown keys, so a model that
      // reached for the wrong name got a tree that rendered while the
      // declaration did nothing. The didactic names the canonical form.
      { Id = "reject-nearmiss-grid-current-page"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[],"currentPage":1,"source":{"$type":"Static","value":[]}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.currentPage"
        IsOp = false
        Description =
          "grid 'currentPage' — the sharpest near miss: a LITERAL page number is not expressible, the position lives in State so a pager can move it (Phase 863)" }
      { Id = "reject-nearmiss-grid-sortable"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[],"sortable":true,"source":{"$type":"Static","value":[]}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.sortable"
        IsOp = false
        Description =
          "grid-level 'sortable' — the staticRows spelling reached for on the bound path, where sortability is sortStateKey + per-column narrowing (Phase 863)" }
      { Id = "reject-nearmiss-column-readonly"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[{"field":"note","kind":{"$type":"Text"},"label":"Note","readOnly":true}],"source":{"$type":"Static","value":[]}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.columns[0].readOnly"
        IsOp = false
        Description =
          "column 'readOnly' — named by the census row itself; deliberately NOT aliased to editable:false, because an inverting alias that guesses wrong makes a read-only column editable (Phase 863)" }
      { Id = "reject-nearmiss-grid-behaviour-record"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","behaviour":{"page":{}},"columns":[],"source":{"$type":"Static","value":[]}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.behaviour"
        IsOp = false
        Description =
          "grid 'behaviour' record — charter option O1-C, rejected by design: three optional sibling fields, not a nested record (Phase 860 charter / 863)" }
      // Phase 2902 — the export affordance's near misses (Phase 1125), refused
      // by this host since 1125 and by every roster host since 2902. Each is a
      // spelling an emitter reaches for; a tolerated one renders a grid whose
      // export declaration did nothing.
      { Id = "reject-nearmiss-grid-export"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[],"export":true,"source":{"$type":"Static","value":[]}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.export"
        IsOp = false
        Description =
          "grid 'export' — the spelling an emitter reaches for; the affordance is the boolean exportable, and a silently ignored export:true is the fake-affordance shape (Phase 1125 / 2902)" }
      { Id = "reject-nearmiss-grid-exportable-csv"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[],"exportable_csv":true,"source":{"$type":"Static","value":[]}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.exportable_csv"
        IsOp = false
        Description =
          "grid 'exportable_csv' — names a file format, which the specification deliberately leaves to the renderer; the flag names the affordance only (Phase 1125 / 2902)" }
      { Id = "reject-nearmiss-grid-downloadable"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[],"downloadable":true,"source":{"$type":"Static","value":[]}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.downloadable"
        IsOp = false
        Description =
          "grid 'downloadable' — a synonym reached for in place of exportable; refused rather than aliased, so one declaration has one spelling (Phase 1125 / 2902)" }
      { Id = "reject-wrongtype-grid-page-size-zero"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[],"pageSize":0,"pageStateKey":"p","source":{"$type":"Static","value":[]}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.pageSize"
        IsOp = false
        Description =
          "grid pageSize 0 — a page of no rows names no page; the schema says the same with minimum:1 (Phase 862)" }

      // ─── UNKNOWN_DU_CASE ─────────────────────────────────────────────
      { Id = "reject-unknown-tone"
        Json =
          """{"id":"x","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"state":{},"style":{"emphasis":"Normal","tone":"Magenta","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.style.tone"
        IsOp = false
        Description = "ToneVariant value 'Magenta'" }
      // Phase 1073 — the RESERVED case. Phase 867 admitted `trendPolarity` as a
      // two-case enum with `Neutral` reserved-not-admitted and authored no reject
      // vector, so five hosts each decided the question in their own test suite
      // rather than against the corpus. They happened to agree; this fixture is
      // what makes the agreement ARBITRATED rather than coincidental, and is what
      // a sixth host will be measured against. The path is the bare slot, per §6
      // and the Phase 1073 ruling: a bare enum carries no discriminator on the
      // wire, so there is no `.$type` to name.
      { Id = "reject-unknown-trend-polarity"
        Json =
          """{"id":"m","kind":{"$type":"Metric","label":"Avg wait","trend":{"$type":"Static","value":-0.0734},"trendPolarity":"Neutral","value":{"$type":"Static","value":80}}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.trendPolarity"
        IsOp = false
        Description =
          "TrendPolarity value 'Neutral' — RESERVED, not admitted (§3.6.1 clause 5); refused exactly like a name nobody has proposed, so a later admission is an ADDITION rather than a re-meaning of shipped bytes" }
      // Phase 1077 — the near-miss an author will actually write. `aspectRatio`
      // is a closed TOKEN vocabulary, not a CSS value, so the ratio spelling the
      // stylesheet uses (`16 / 9`) is refused rather than parsed: admitting it
      // would put an arbitrary numeric pair on the wire and re-open the
      // free-form-CSS escape the token vocabulary exists to close. The path is
      // the bare slot with no `.$type` suffix, per §6 and the Phase 1073 ruling.
      { Id = "reject-unknown-image-aspect"
        Json =
          """{"id":"i","kind":{"$type":"Image","alt":{"$type":"Literal","text":"Hero"},"aspectRatio":"16/9","src":{"$type":"Static","value":"/hero.jpg"},"variant":"Default"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.aspectRatio"
        IsOp = false
        Description =
          "ImageAspect value '16/9' — the CSS ratio spelling, refused: the slot is a closed token vocabulary (Square | FourThree | ThreeTwo | SixteenNine), and admitting a numeric pair would reintroduce the free-form escape the tokens replace" }
      // Phase 1080 — the `srcSet` width floor. `width` is the `w` descriptor a
      // browser selects on, so a non-positive one names a candidate that can
      // never be chosen: the wire would be able to state a rendition no host can
      // render, which is the class of document a codec exists to refuse. Zero is
      // refused as firmly as a negative, and it is the interesting half — a
      // negative reads as a mistake, while `0` reads as "unspecified" to anyone
      // who has not read the spec, which is exactly why it must not decode.
      //
      // The path names the ENTRY by index and then the slot, because a
      // multi-candidate list needs to say WHICH candidate is wrong; a path of
      // `$.kind.srcSet.width` would be true of a list with one entry and useless
      // for any other.
      { Id = "reject-image-srcset-nonpositive-width"
        Json =
          """{"id":"i","kind":{"$type":"Image","alt":{"$type":"Literal","text":"Hero"},"src":{"$type":"Static","value":"/hero.jpg"},"srcSet":[{"src":{"$type":"Static","value":"/hero-800.jpg"},"width":800},{"src":{"$type":"Static","value":"/hero-0.jpg"},"width":0}],"variant":"Default"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.srcSet[1].width"
        IsOp = false
        Description =
          "SrcSetEntry width 0 — refused: a `w` descriptor names the intrinsic pixel width a browser selects on, so a non-positive value describes a candidate that can never be selected. The first entry is well-formed on purpose, so the path has to identify the second" }
      // Phase 1082 — the masonry column floor, the `srcSet` width precedent
      // applied to a layout. A column COUNT of zero or less names an
      // arrangement no renderer can realise: `column-count: 0` is invalid CSS,
      // and a container declaring it would fall back to whatever the host's
      // stylesheet last said, so the wire would carry a layout whose rendered
      // result is host-defined. Zero is the interesting half again — it reads
      // as "let the browser decide" to an emitter that has not read the spec,
      // and `Grid`'s auto-column leniency makes that reading actively plausible
      // here, which is precisely why `Masonry` must refuse it rather than
      // canonicalise: `Grid` has `Auto` to mean the browser's choice, and
      // masonry has nothing for the rewrite to land on.
      { Id = "reject-box-masonry-nonpositive-cols"
        Json =
          """{"id":"m","kind":{"$type":"Box","children":[],"layout":{"$type":"Masonry","cols":0},"role":"Group"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.layout.cols"
        IsOp = false
        Description =
          "Masonry cols 0 — refused: a column count names how many columns the children fill, so a non-positive one describes a layout no renderer can realise. Refused rather than canonicalised to `Auto`, unlike a column-less `Grid`: that leniency works because `Auto` already means the browser's own choice, and masonry has no such case for the rewrite to land on" }
      // ─── 0.28.0 — the spelled-out column member, and its one refusal ─────
      // A `Masonry`/`Grid` `cols` is a column COUNT on a layout, and is NOT
      // touched by the dataframe algebra's rename above — which is exactly why
      // these two fixtures sit here, next to each other: the two members share
      // a spelling and nothing else, and a host that renames both has read the
      // rule as being about the string rather than about what the member names.
      //
      // Inside the dataframe algebra the rule does apply, and each renamed
      // member keeps its old spelling as a decode alias. Giving BOTH is refused
      // rather than resolved, because the two spellings could carry different
      // values and there is no non-arbitrary winner — the same ambiguity
      // refusal every other aliased member of this algebra already makes. The
      // path is the pipeline rather than the step: the refusal comes back from
      // the shared dataframe codec, which the host surfaces at the slot it
      // handed over.
      { Id = "reject-transform-project-columns-and-cols"
        Json =
          """{"id":"p2","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"}],"rowKeyField":"dept","source":{"$type":"Transform","pipeline":[{"$type":"project","columns":[{"a":"dept","b":"dept"}],"cols":[{"a":"dept","b":"team"}]}],"source":{"columns":{"dept":{"validity":[true],"values":["ops"]}},"schema":[{"name":"dept","type":"string"}]}}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.source.pipeline"
        IsOp = false
        Description =
          "a project step carrying BOTH `columns` (canonical since 0.28.0) and `cols` (its decode alias) — refused as ambiguous rather than resolved to either, since the two lists here disagree and no reading of the document says which the author meant" }
      { Id = "reject-transform-sort-key-column-and-col"
        Json =
          """{"id":"s2","kind":{"$type":"DataGrid","columns":[{"field":"dept","kind":{"$type":"Text"},"label":"Dept"}],"rowKeyField":"dept","source":{"$type":"Transform","pipeline":[{"$type":"sort","by":[{"column":"dept","col":"salary","dir":"asc"}]}],"source":{"columns":{"dept":{"validity":[true],"values":["ops"]},"salary":{"validity":[true],"values":[100]}},"schema":[{"name":"dept","type":"string"},{"name":"salary","type":"int"}]}}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.source.pipeline"
        IsOp = false
        Description =
          "a sort key carrying BOTH `column` (canonical since 0.28.0) and `col` (its decode alias) — refused as ambiguous, on the same rule as the project step beside it. The two name different columns here, so accepting either would silently sort by a column the author may not have meant" }
      // Phase 2206 — a timestamp column carries its unit (WIRE_FORMAT §3.6.25), and its text is
      // read strictly: a fraction finer than the unit, a padded fraction, an instant outside
      // 0000..9999 and a unit tag no host knows are each refused at the source.
      { Id = "reject-transform-timestamp-fractional-second"
        Json =
          """{"id":"reject-transform-timestamp-fractional-second","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"t":{"validity":[true],"values":["2025-07-08T18:40:00.5Z"]}},"schema":[{"name":"t","type":"timestamp"}]}}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.source.source"
        IsOp = false
        Description =
          "Phase 2206 — a `timestamp` (seconds) column holds whole seconds only: a fractional instant is refused, the same rule as every finer unit (WIRE_FORMAT §3.6.25)" }
      { Id = "reject-transform-timestamp-ms-finer-fraction"
        Json =
          """{"id":"reject-transform-timestamp-ms-finer-fraction","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"t":{"validity":[true],"values":["2025-07-08T18:40:00.1234Z"]}},"schema":[{"name":"t","type":"timestamp_ms"}]}}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.source.source"
        IsOp = false
        Description =
          "Phase 2206 — a `timestamp_ms` value whose fraction needs microseconds: a fraction finer than the column's unit is refused, never rounded (WIRE_FORMAT §3.6.25)" }
      { Id = "reject-transform-timestamp-us-finer-fraction"
        Json =
          """{"id":"reject-transform-timestamp-us-finer-fraction","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"t":{"validity":[true],"values":["2025-07-08T18:40:00.1234567Z"]}},"schema":[{"name":"t","type":"timestamp_us"}]}}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.source.source"
        IsOp = false
        Description =
          "Phase 2206 — a `timestamp_us` value whose fraction needs nanoseconds: a fraction finer than the column's unit is refused, never rounded (WIRE_FORMAT §3.6.25)" }
      { Id = "reject-transform-timestamp-ms-padded-fraction"
        Json =
          """{"id":"reject-transform-timestamp-ms-padded-fraction","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"t":{"validity":[true],"values":["2025-07-08T18:40:00.500Z"]}},"schema":[{"name":"t","type":"timestamp_ms"}]}}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.source.source"
        IsOp = false
        Description =
          "Phase 2206 — `.500` is not the canonical text of half a second (a fraction carries no trailing zero), so it is refused in every unit rather than normalised: one instant has one text (WIRE_FORMAT §3.6.25)" }
      { Id = "reject-transform-timestamp-ms-epoch-before-0000"
        Json =
          """{"id":"reject-transform-timestamp-ms-epoch-before-0000","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"t":{"validity":[true],"values":[-62167219200001]}},"schema":[{"name":"t","type":"timestamp_ms"}]}}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.source.source"
        IsOp = false
        Description =
          "Phase 2206 — an epoch number one millisecond before 0000-01-01T00:00:00Z names an instant the canonical text cannot spell, refused in every unit (WIRE_FORMAT §3.6.25)" }
      { Id = "reject-transform-timestamp-unknown-unit"
        Json =
          """{"id":"reject-transform-timestamp-unknown-unit","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"t":{"validity":[true],"values":["2025-07-08T18:40:00Z"]}},"schema":[{"name":"t","type":"timestamp_ps"}]}}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.source.source"
        IsOp = false
        Description =
          "Phase 2206 — a timestamp unit tag no host knows (`timestamp_ps`) is an unknown column type, refused by name rather than read as the nearest unit (WIRE_FORMAT §3.6.25)" }
      // Phase 2484 — an `int` column value is a signed 32-bit integer (WIRE_FORMAT §3.6.28): a value
      // one past either end of the range, and a fractional value, are refused at the source rather
      // than widened, wrapped or truncated.
      { Id = "reject-transform-int-above-int32"
        Json =
          """{"id":"reject-transform-int-above-int32","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"n":{"validity":[true],"values":[2147483648]}},"schema":[{"name":"n","type":"int"}]}}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.source.source"
        IsOp = false
        Description =
          "Phase 2484 — `2147483648`, one past the signed 32-bit maximum, in a declared `int` column: refused, never widened to a 64-bit cell; a wider integer travels in a `decimal` or `string` column (WIRE_FORMAT §3.6.28)" }
      { Id = "reject-transform-int-below-int32"
        Json =
          """{"id":"reject-transform-int-below-int32","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"n":{"validity":[true],"values":[-2147483649]}},"schema":[{"name":"n","type":"int"}]}}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.source.source"
        IsOp = false
        Description =
          "Phase 2484 — `-2147483649`, one past the signed 32-bit minimum, in a declared `int` column: refused, never widened to a 64-bit cell (WIRE_FORMAT §3.6.28)" }
      { Id = "reject-transform-int-fractional"
        Json =
          """{"id":"reject-transform-int-fractional","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"n":{"validity":[true],"values":[2.5]}},"schema":[{"name":"n","type":"int"}]}}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.source.source"
        IsOp = false
        Description =
          "Phase 2484 — `2.5` in a declared `int` column: refused, never truncated to `2`; §7.1's integer-slot rule, applied to a column value (WIRE_FORMAT §3.6.28)" }
      // Phase 1080 — `srcSet: null` is REFUSED, and this is the fixture that
      // makes the missing-list-field decode class a wire law rather than each
      // host's reading. An ABSENT `srcSet` is the empty list; a PRESENT `null`
      // is a host that had a spelling for absence and emitted a different one.
      // Accepting it would make three spellings mean one thing, and the first
      // host to round-trip `null` back out would emit bytes no other host
      // produces for the same document.
      { Id = "reject-image-srcset-null"
        Json =
          """{"id":"i","kind":{"$type":"Image","alt":{"$type":"Literal","text":"Hero"},"src":{"$type":"Static","value":"/hero.jpg"},"srcSet":null,"variant":"Default"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.srcSet"
        IsOp = false
        Description =
          "Image srcSet `null` — refused. Absent means the EMPTY LIST (the missing-list-field decode class); a present null is a second spelling for an absence that already has one, and admitting it would let two hosts disagree about the canonical bytes of the same document" }
      // Phase 1079 — `"expandable":"true"` is the near-miss an emitter actually
      // produces: a model or a templating layer that stringifies everything.
      // Refusing it rather than coercing is the point. A truthiness rule would
      // have to answer what `"false"`, `""` and `"no"` mean, and every answer
      // is a different host's answer — so `"expandable":"false"` would turn an
      // affordance ON in one host and leave it off in another, for bytes both
      // called valid. The slot declares an interaction; a document that is
      // ambiguous about whether it declares one is not a document.
      { Id = "reject-image-expandable-nonbool"
        Json =
          """{"id":"i","kind":{"$type":"Image","alt":{"$type":"Literal","text":"Hero"},"expandable":"true","src":{"$type":"Static","value":"/hero.jpg"},"variant":"Default"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.expandable"
        IsOp = false
        Description =
          "Image expandable `\"true\"` — the stringified boolean, refused rather than coerced. A truthiness rule would have to rule on `\"false\"` and `\"\"` too, and two hosts ruling differently would disagree about whether the document declares an affordance at all" }
      // Phase 1076 — the a11y floor, expressed where a decoder can enforce it.
      // `label` is REQUIRED on `Media` where `caption` is optional on `Image`,
      // and the difference is the whole rule: an image can be decorative and
      // say so with an empty alt, while a media element is a transport and is
      // never decorative. A document that omits the label describes a player a
      // screen-reader user is told exists and cannot identify, so it is refused
      // rather than defaulted — there is no honest value to default TO.
      { Id = "reject-media-missing-label"
        Json =
          """{"id":"m","kind":{"$type":"Media","kind":{"$type":"Video"},"src":{"$type":"Static","value":"/clip.mp4"}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.label"
        IsOp = false
        Description =
          "Media with no `label` — refused. The accessible name is mandatory because a transport has no decorative case, and there is no value to default to that would not be a fabricated name for someone else's recording" }
      // Phase 1076 — the structurally wrong PAYLOAD, the `Image` reject-vector
      // shape applied to a variant union. `MediaKind` is `$type`-discriminated,
      // so unlike the bare-enum rejects above the path DOES carry the `.$type`
      // suffix (§6, and the Phase 1073 ruling that distinguishes the two
      // positions). `"Stream"` is the near-miss an author actually writes: a
      // third surface that sounds like it should exist, refused exactly like a
      // name nobody has proposed, so admitting one later is an ADDITION rather
      // than a re-meaning of shipped bytes.
      { Id = "reject-unknown-media-kind"
        Json =
          """{"id":"m","kind":{"$type":"Media","kind":{"$type":"Stream"},"label":"Live feed","src":{"$type":"Static","value":"/live.m3u8"}}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.kind.$type"
        IsOp = false
        Description =
          "MediaKind case 'Stream' — refused. The variant set is closed at Video | Audio; a third surface is an admission, not a spelling a decoder may guess at. The path carries `.$type` because MediaKind is discriminated, unlike the bare-enum slots" }
      // Phase 1076 — the stringified boolean, on the slot where coercing it
      // would be worst. `Image.expandable` refuses the same shape and the
      // reasoning is the same, but the CONSEQUENCE differs: a host that read
      // `"autoplay":"false"` as truthy would start playing a video the document
      // says not to, in a page the reader did not ask to make noise. The path
      // names the slot INSIDE the case payload, which is also what pins where
      // the slot lives.
      { Id = "reject-media-autoplay-nonbool"
        Json =
          """{"id":"m","kind":{"$type":"Media","kind":{"$type":"Video","autoplay":"true"},"label":"Ambient loop","src":{"$type":"Static","value":"/ambient.mp4"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.kind.autoplay"
        IsOp = false
        Description =
          "Media autoplay `\"true\"` — the stringified boolean, refused rather than coerced. A truthiness rule would have to rule on `\"false\"` and `\"\"` too, and two hosts ruling differently would disagree about whether a page starts playing by itself" }
      // Phase 1110 — `srcLang` is REQUIRED on every track kind, where HTML asks
      // for it only on subtitles. The strictness is what makes a track menu
      // routable: the language orders it, drives pronunciation, and is the only
      // thing telling two English-labelled tracks of different languages apart.
      // A default here would have to be invented, and an invented language tag
      // is worse than none — it makes a speech engine confidently wrong.
      { Id = "reject-media-track-missing-srclang"
        Json =
          """{"id":"m","kind":{"$type":"Media","kind":{"$type":"Video"},"label":"Studio walkthrough","src":{"$type":"Static","value":"/walkthrough.mp4"},"tracks":[{"kind":"Captions","label":"English captions","src":{"$type":"Static","value":"/walkthrough.en.vtt"}}]}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.tracks[0].srcLang"
        IsOp = false
        Description =
          "a text track with no `srcLang` — refused. The language tag is what orders a track menu, drives pronunciation and tells two same-labelled tracks apart; there is no value to default to that would not be an invented claim about someone else's recording. The path carries the ARRAY INDEX, so a document with four tracks names the one at fault" }
      // Phase 1110 — the stringified boolean again, one level further in. The
      // `autoplay` fixture above refuses the same shape on a slot inside a case
      // payload; this one refuses it on a slot inside a LIST ELEMENT, which is
      // the position a host that decoded arrays with a looser walker than its
      // records would get wrong. A truthiness rule here would make two hosts
      // disagree about which caption track opens, which is a difference the
      // reader sees on the first frame.
      { Id = "reject-media-track-default-nonbool"
        Json =
          """{"id":"m","kind":{"$type":"Media","kind":{"$type":"Video"},"label":"Studio walkthrough","src":{"$type":"Static","value":"/walkthrough.mp4"},"tracks":[{"default":"true","kind":"Captions","label":"English captions","src":{"$type":"Static","value":"/walkthrough.en.vtt"},"srcLang":"en"}]}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.tracks[0].default"
        IsOp = false
        Description =
          "a track `default` of `\"true\"` — the stringified boolean, refused rather than coerced. Two hosts ruling differently on truthiness would disagree about which caption track opens, which is a difference the reader meets on the first frame" }
      // Phase 1111 — the frame a11y floor, expressed where a decoder can
      // enforce it. `title` is REQUIRED on `Embed` for the reason `label` is on
      // `Media`, one kind over: a frame is a focus container a reader tabs into,
      // so it is never decorative, and a document that omits the title describes
      // a browsing context a screen-reader user is told exists and cannot
      // identify. There is no honest value to default TO — an invented title is
      // a claim about somebody else's document.
      { Id = "reject-embed-missing-title"
        Json =
          """{"id":"e","kind":{"$type":"Embed","src":{"$type":"Static","value":"https://player.example/embed/harbour"}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.title"
        IsOp = false
        Description =
          "Embed with no `title` — refused. The accessible name is mandatory because a browsing context has no decorative case, and there is no value to default to that would not be a fabricated description of someone else's page" }
      // Phase 1111 — an unrecognised sandbox relaxation. A BARE enum inside a
      // LIST, so the path carries the array index and NO `.$type` suffix (§6,
      // and the Phase 1073 ruling): `permissions` holds plain strings, and a
      // suffix here would name a JSON member the document does not contain.
      //
      // The refusal is doing real work rather than merely being consistent.
      // `"allow-top-navigation"` is the HTML token an author reaches for from
      // memory, and it is one this vocabulary deliberately does not admit — a
      // decoder that silently dropped it would turn a document asking for
      // top-level navigation into a document asking for less, which reads as
      // success, and a decoder that guessed would grant it.
      { Id = "reject-embed-unknown-permission"
        Json =
          """{"id":"e","kind":{"$type":"Embed","permissions":["allow-top-navigation"],"src":{"$type":"Static","value":"https://player.example/embed/harbour"},"title":"Harbour restoration, part two"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.permissions[0]"
        IsOp = false
        Description =
          "EmbedPermission 'allow-top-navigation' — refused. The set is closed at four, and top-level navigation is excluded by design rather than reserved; the path carries the array index and no `.$type`, because the slot holds bare enum strings" }
      // Phase 1111 — a permission element of the WRONG JSON KIND, the position a
      // host decoding array elements with a looser walker than its records would
      // get wrong. `true` is refused rather than read as a present-and-enabled
      // flag: a host that coerced it would have to decide WHICH permission a
      // bare `true` names, and every answer to that is a host granting a sandbox
      // relaxation the document never spelled.
      // Phase 1112 — the node-level tooltip trait at the WRONG JSON KIND, and
      // the position where that matters most. `Literal` is `TextSource`'s
      // TRANSPARENT case, so a bare STRING here is the canonical encoding of an
      // ordinary authored hint — which is exactly why a bare NUMBER has to be
      // refused rather than coerced. The two are one character apart in a
      // document and one `toString` apart in a lenient decoder, and a host that
      // stringified would turn `42` into the hint `"42"`: a hint whose text is
      // an accident of a JSON type, which nothing downstream reports and which
      // reaches the reader as a confident wrong answer.
      //
      // The path is `$.tooltip` with no `.$type` suffix: the refusal is that the
      // POSITION is neither an object nor the accepted shorthand, so naming a
      // member the document does not contain would be a wrong claim about where
      // the defect is (the Phase 1073 ruling).
      { Id = "reject-tooltip-nonstring"
        Json = """{"id":"t","kind":{"$type":"Markdown","text":"Body"},"tooltip":42}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.tooltip"
        IsOp = false
        Description =
          "a node `tooltip` of `42` — refused rather than stringified. A bare STRING at this slot is the canonical encoding of a literal hint (TextSource's transparent case), so a number is one lenient `toString` away from minting hint text out of a JSON type — which no downstream check could ever catch" }
      { Id = "reject-embed-permission-nonstring"
        Json =
          """{"id":"e","kind":{"$type":"Embed","permissions":[true],"src":{"$type":"Static","value":"https://player.example/embed/harbour"},"title":"Harbour restoration, part two"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.permissions[0]"
        IsOp = false
        Description =
          "an Embed permission of `true` — refused rather than coerced. A host that read a bare boolean as a granted permission would have to invent which one it names, and every answer is a relaxation the document never spelled" }
      { Id = "reject-combobox-allowfreetext-nonbool"
        Json =
          """{"id":"f","kind":{"$type":"Form","fields":[{"id":"country","kind":{"$type":"Combobox","allowFreeText":"yes","options":{"$type":"Static","value":[{"label":"France","value":"fra"}]}},"label":"Country","required":false}],"onSubmit":"<closure>","submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].kind.allowFreeText"
        IsOp = false
        Description =
          "a Combobox `allowFreeText` of `\"yes\"` — refused rather than coerced. The slot decides whether values OUTSIDE the option set are admitted, so a lenient truthiness read is a constraint silently relaxed by a string: `\"yes\"`, `\"no\"` and `\"false\"` are all non-empty, and a host that coerced them would widen the field on two of the three. It also omits at `false`, so absence already spells the safe answer and a wrong-typed present value can only mean the emitter meant something it did not say" }
      { Id = "reject-upload-droptarget-nonbool"
        Json =
          """{"id":"up","kind":{"$type":"FileUpload","accept":[".csv"],"dropTarget":"true","label":"Upload","multiple":false,"onSelect":"<closure>"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.dropTarget"
        IsOp = false
        Description =
          "a FileUpload `dropTarget` of `\"true\"` — refused rather than coerced. The slot decides whether a whole INGRESS ROUTE exists, and it omits at `false`, so absence already spells the plain picker: a present wrong-typed value can only mean the emitter meant something it did not say. A lenient truthiness read would open a drop target on `\"no\"` and `\"false\"` alike, and the reader would find out by dropping a file into a control that never listened for it" }
      { Id = "reject-upload-acceptpaste-nonbool"
        Json =
          """{"id":"up","kind":{"$type":"FileUpload","accept":["image/*"],"acceptPaste":1,"label":"Upload","multiple":false,"onSelect":"<closure>"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.acceptPaste"
        IsOp = false
        Description =
          "a FileUpload `acceptPaste` of `1` — the second gesture slot, refused on the same reasoning and vectored separately because it is a separate decoder arm. A number is the shape a truthiness coercion is likeliest to admit, which is why this vector carries one where its `dropTarget` twin carries a string" }
      // Phase 1119 — the two `ModalSpec.modality` arms, vectored separately
      // because they ARE two arms: an unknown STRING is a discriminator outside
      // the closed pair, and a non-string is a value of the wrong shape. Both
      // matter more here than the usual enum, because absence spells `Modal` —
      // so a decoder that fell back on a value it could not read would silently
      // turn an intended popover into a page-blocking dialog with a scrim and an
      // inertness claim, which is the worst available answer.
      { Id = "reject-modal-modality-unknown"
        Json =
          """{"id":"m","kind":{"$type":"Modal","children":[],"dismissable":true,"modality":"Sheet","open":{"$type":"Static","value":false}}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.modality"
        IsOp = false
        Description =
          "a Modal `modality` of `\"Sheet\"` — outside the closed pair `Modal | Popover`. A sheet, a drawer and a menu are all PRESENTATIONS of one of the two modalities rather than a third one, so the answer to this document is not to widen the enum but to say which of the two it meant. The path is the bare slot, per §6 and the Phase 1073 ruling: a bare enum carries no discriminator on the wire, so there is no `.$type` to name" }
      { Id = "reject-modal-modality-nonstring"
        Json =
          """{"id":"m","kind":{"$type":"Modal","children":[],"dismissable":true,"modality":3,"open":{"$type":"Static","value":false}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.modality"
        IsOp = false
        Description =
          "a Modal `modality` of `3` — a separate decoder arm from the unknown-string vector above, and vectored separately for that reason. An ordinal is the shape a host generating from an enum's index is likeliest to emit, and reading one would make the wire's meaning depend on a declaration order the wire never carries" }
      // Phase 1120 — the tree row's two required slots, and both refusals are
      // the a11y floor rather than pedantry about shape.
      //
      // A row with no `label` is a row with no name: the tree renders it, a
      // reader arrows onto it, and assistive technology announces its level and
      // its position among its siblings and nothing else. There is no honest
      // value to default to — an invented label is a claim about content
      // nobody wrote.
      //
      // A row with no `id` is worse, because it is not merely unnamed but
      // UNADDRESSABLE: both State keys name rows by id, so a row without one
      // can never be expanded, selected, or restored after a reload. The
      // decoder refuses rather than synthesising a positional id, because a
      // synthesised id would change the moment a sibling is inserted, and the
      // reader's open branches would silently move.
      { Id = "reject-tree-item-missing-label"
        Json = """{"id":"t","kind":{"$type":"Tree","items":[{"id":"a"}]}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.items[0].label"
        IsOp = false
        Description =
          "a Tree row with no `label` — refused. A row's label is the only thing a reader walking the hierarchy has, and there is no value to default to that would not be an invented description of somebody's content" }
      { Id = "reject-tree-item-missing-id"
        Json = """{"id":"t","kind":{"$type":"Tree","items":[{"label":"Goods"}]}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.items[0].id"
        IsOp = false
        Description =
          "a Tree row with no `id` — refused. Both State keys address rows BY id, so an id-less row can never be expanded, selected or restored; a synthesised positional id would move the reader's open branches the moment a sibling was inserted" }
      // The same refusal one level DOWN, which is not the same test: a host
      // whose child walker is looser than its root walker passes the two above
      // and accepts this. The path carries the full `children[…]` chain, which
      // is what an author needs to find the row in a hierarchy they cannot see.
      { Id = "reject-tree-nested-item-missing-id"
        Json =
          """{"id":"t","kind":{"$type":"Tree","items":[{"children":[{"label":"Cocoa"}],"id":"goods","label":"Goods"}]}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.items[0].children[0].id"
        IsOp = false
        Description =
          "a NESTED Tree row with no `id` — refused, and the path names the row inside the hierarchy. A host whose child walker is looser than its root walker accepts this while passing every top-level case" }
      { Id = "reject-rating-max-zero"
        Json =
          """{"id":"f","kind":{"$type":"Form","fields":[{"id":"score","kind":{"$type":"Rating","max":0},"label":"Score","required":false}],"onSubmit":"<closure>","submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].kind.max"
        IsOp = false
        Description =
          "a Rating `max` of `0` — refused rather than clamped. This is not a control with a bad number in it: a scale with no positions has nothing to draw, no `aria-valuemax` to announce and no keystroke that could change anything, so the document names a control that cannot exist. Note the asymmetry this vector pins: the SCALE is refused here and the VALUE is not, because a bound value is invisible to a decoder and a rule enforced only on literals would be two rules wearing one name" }
      { Id = "reject-color-value-not-hex"
        Json =
          """{"id":"f","kind":{"$type":"Form","fields":[{"id":"brand","kind":{"$type":"Color","value":{"$type":"Static","value":"rebeccapurple"}},"label":"Brand","required":false}],"onSubmit":"<closure>","submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].kind.value"
        IsOp = false
        Description =
          "a Color `value` of `\"rebeccapurple\"` — refused rather than coerced. `#rrggbb` is the one shape a native colour input can hold, so a literal outside it names a colour this control could never carry, and a host that narrowed it would show a colour the document did not choose. Only the STATIC case is judged, because it is the only text a decoder has: a bound value is re-checked by the pre-emit validator for an author and by the server-side submission floor for a client, which is one rule checked wherever the value becomes visible" }
      // Phase 1116 — an unrecognised capture device. The set is closed at the
      // two devices a file picker can stand in front of, and the near miss an
      // emitter will actually write is a THIRD one: a screen. It is refused
      // rather than reserved, because display capture is not a wider spelling of
      // this member — it is a standing grant over everything the reader has open,
      // ruled Host chrome on trust grounds, so a decoder that guessed at it would
      // be inventing the one capability this vocabulary deliberately does not
      // carry. The path is the bare slot with no `.$type` suffix, per §6 and the
      // Phase 1073 ruling: a bare enum carries no discriminator on the wire.
      { Id = "reject-unknown-capture-source"
        Json =
          """{"id":"up","kind":{"$type":"FileUpload","accept":["image/*"],"capture":"Screen","label":"Capture","multiple":false,"onSelect":"<closure>"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.capture"
        IsOp = false
        Description =
          "a FileUpload `capture` of `\"Screen\"` — outside the closed pair `Camera | Microphone`. The HTML capture attribute cannot ask for a display at all, and a screen capture is a standing grant reaching every window the reader has open rather than a third device behind the same picker permission, so it is refused exactly like a name nobody has proposed: a later admission would be an ADDITION, never a re-meaning of shipped bytes" }
      // Phase 1117 — an EMPTY upload destination. The member names a slot the
      // host registered, and `""` is a name no host registers, so the document
      // describes an upload that can never stream: a control that cannot exist,
      // which is the `Rating.max < 1` and closed-`Tokens`-without-suggestions
      // line at a third slot.
      //
      // The refusal matters most for what it is NOT. Reading `""` as absence
      // would be the tempting coercion and is exactly wrong: it silently
      // converts an upload the author meant to stream into a client-only one,
      // which is a failure with no symptom anywhere — the control renders, the
      // picker works, the handler fires, and nothing is ever uploaded.
      //
      // An UNREGISTERED non-empty id is deliberately not refused here. That is a
      // fact about the host, not about the document — the same id is registered
      // on one deployment and not another — so it is refused at dispatch, where
      // the registry is. A decoder that judged it would make the same bytes
      // valid or invalid depending on who read them.
      // Phase 2591 — what decode refuses of `Markdown.citations` (WIRE_FORMAT.md §3.6.32). The
      // text is never read here: it may be bound, and §14 keeps Markdown out of decode, so an
      // undeclared or unused name is a render fact, not a refusal.
      // Phase 2592 — what decode refuses of `staticRows.citations` (WIRE_FORMAT.md §3.6.33).
      { Id = "reject-table-citations-empty"
        Json =
          """{"id":"t","kind":{"$type":"DataGrid","columns":[],"source":{"$type":"Static","value":[]},"staticRows":{"citations":[],"headers":["A","B"],"rows":[["a","b"]]}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.staticRows.citations"
        IsOp = false
        Description = "an empty `citations` array — absent is the one spelling of none, so a document has one byte form" }
      { Id = "reject-table-citation-row-range"
        Json =
          """{"id":"t","kind":{"$type":"DataGrid","columns":[],"source":{"$type":"Static","value":[]},"staticRows":{"citations":[{"column":0,"reference":"r","row":1}],"headers":["A","B"],"rows":[["a","b"]]}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.staticRows.citations[0].row"
        IsOp = false
        Description = "a citation whose row names no row of the table" }
      { Id = "reject-table-citation-row-negative"
        Json =
          """{"id":"t","kind":{"$type":"DataGrid","columns":[],"source":{"$type":"Static","value":[]},"staticRows":{"citations":[{"column":0,"reference":"r","row":-1}],"headers":["A","B"],"rows":[["a","b"]]}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.staticRows.citations[0].row"
        IsOp = false
        Description = "a negative row — the schema says the same with minimum:0" }
      { Id = "reject-table-citation-column-range"
        Json =
          """{"id":"t","kind":{"$type":"DataGrid","columns":[],"source":{"$type":"Static","value":[]},"staticRows":{"citations":[{"column":2,"reference":"r","row":0}],"headers":["A","B"],"rows":[["a","b"]]}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.staticRows.citations[0].column"
        IsOp = false
        Description = "a citation whose column names no cell of its row" }
      { Id = "reject-table-citation-column-negative"
        Json =
          """{"id":"t","kind":{"$type":"DataGrid","columns":[],"source":{"$type":"Static","value":[]},"staticRows":{"citations":[{"column":-1,"reference":"r","row":0}],"headers":["A","B"],"rows":[["a","b"]]}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.staticRows.citations[0].column"
        IsOp = false
        Description = "a negative column — the schema says the same with minimum:0" }
      { Id = "reject-table-citation-column-jagged"
        Json =
          """{"id":"t","kind":{"$type":"DataGrid","columns":[],"source":{"$type":"Static","value":[]},"staticRows":{"citations":[{"column":1,"reference":"r","row":1}],"headers":["A","B"],"rows":[["a","b"],["c"]]}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.staticRows.citations[0].column"
        IsOp = false
        Description = "the column is read against the cited row, so a column another row has is still no cell here" }
      { Id = "reject-table-citation-cell-repeated"
        Json =
          """{"id":"t","kind":{"$type":"DataGrid","columns":[],"source":{"$type":"Static","value":[]},"staticRows":{"citations":[{"column":0,"reference":"r1","row":0},{"column":0,"reference":"r2","row":0}],"headers":["A","B"],"rows":[["a","b"]]}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.staticRows.citations[1]"
        IsOp = false
        Description =
          "two citations for one cell — the cell would stamp whichever a host found first; the later occurrence is the path" }
      { Id = "reject-table-citation-reference-missing"
        Json =
          """{"id":"t","kind":{"$type":"DataGrid","columns":[],"source":{"$type":"Static","value":[]},"staticRows":{"citations":[{"column":0,"row":0}],"headers":["A","B"],"rows":[["a","b"]]}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.staticRows.citations[0].reference"
        IsOp = false
        Description = "a citation that cites nothing — `reference` is the member that makes it one" }
      // Phase 2549 (D105) — what decode refuses of `staticRows.rowAction`.
      { Id = "reject-table-row-action-length-mismatch"
        Json =
          """{"id":"t","kind":{"$type":"DataGrid","columns":[],"source":{"$type":"Static","value":[]},"staticRows":{"headers":["Item","Qty"],"rowAction":[{"action":{"$type":"Print"},"label":"Open"}],"rows":[["Apples","4"],["Pears","7"]]}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.staticRows.rowAction"
        IsOp = false
        Description =
          "a `staticRows.rowAction` list whose length does not match `staticRows.rows` — every row carries one action or none carries `rowAction`" }
      { Id = "reject-table-row-action-missing-label"
        Json =
          """{"id":"t","kind":{"$type":"DataGrid","columns":[],"source":{"$type":"Static","value":[]},"staticRows":{"headers":["Item"],"rowAction":[{"action":{"$type":"Print"}}],"rows":[["Apples"]]}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.staticRows.rowAction[0].label"
        IsOp = false
        Description = "a `RowAction` missing its required `label` TextSource" }
      { Id = "reject-table-row-action-missing-action"
        Json =
          """{"id":"t","kind":{"$type":"DataGrid","columns":[],"source":{"$type":"Static","value":[]},"staticRows":{"headers":["Item"],"rowAction":[{"label":"Open"}],"rows":[["Apples"]]}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.staticRows.rowAction[0].action"
        IsOp = false
        Description = "a `RowAction` missing its required `action` payload" }
      { Id = "reject-table-row-action-not-array"
        Json =
          """{"id":"t","kind":{"$type":"DataGrid","columns":[],"source":{"$type":"Static","value":[]},"staticRows":{"headers":["Item"],"rowAction":"open","rows":[["Apples"]]}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.staticRows.rowAction"
        IsOp = false
        Description = "a `staticRows.rowAction` that is not a JSON array" }
      { Id = "reject-markdown-citations-empty"
        Json = """{"id":"m","kind":{"$type":"Markdown","citations":[],"text":"x"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.citations"
        IsOp = false
        Description = "an empty `citations` array — absent is the one spelling of none, so a document has one byte form" }
      { Id = "reject-markdown-citation-name-grammar"
        Json = """{"id":"m","kind":{"$type":"Markdown","citations":[{"name":"a b","reference":"r"}],"text":"x"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.citations[0].name"
        IsOp = false
        Description =
          "a citation name outside letters, digits, `-` and `_` — a `cite:` destination could not say it without escaping" }
      { Id = "reject-markdown-citation-name-empty"
        Json = """{"id":"m","kind":{"$type":"Markdown","citations":[{"name":"","reference":"r"}],"text":"x"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.citations[0].name"
        IsOp = false
        Description = "an empty citation name — no destination names it" }
      { Id = "reject-markdown-citation-name-repeated"
        Json =
          """{"id":"m","kind":{"$type":"Markdown","citations":[{"name":"a","reference":"r1"},{"name":"a","reference":"r2"}],"text":"x"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.citations[1].name"
        IsOp = false
        Description =
          "a citation name used twice — the figure would stamp whichever a host found first; the second occurrence is the path" }
      { Id = "reject-markdown-citation-reference-missing"
        Json = """{"id":"m","kind":{"$type":"Markdown","citations":[{"name":"a"}],"text":"x"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.citations[0].reference"
        IsOp = false
        Description = "a citation that cites nothing — `reference` is the member that makes it one" }
      { Id = "reject-upload-destination-empty"
        Json =
          """{"id":"up","kind":{"$type":"FileUpload","accept":["video/*"],"destination":"","label":"Upload","multiple":true,"onSelect":"<closure>"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.destination"
        IsOp = false
        Description =
          "a FileUpload `destination` of `\"\"` — refused rather than read as absence. The member names a host-registered destination and the empty string names none, so the document describes an upload that can never stream; reading it as \"no destination\" would silently turn a streaming upload into a client-only one, which is the one failure mode with no visible symptom" }
      // Phase 1548 — the two declared upload ceilings, four vectors: a
      // wrong-type and a non-positive value for each member. Four rather than
      // two because they are four decoder arms, and a corpus that vectored one
      // member would leave a host free to enforce the floor on `maxBytes` and
      // not on `maxFiles`.
      //
      // The non-positive vectors are the ones that matter most. A wrong-typed
      // ceiling is caught by any host that reads the slot as an integer at all;
      // a ceiling of `0` is a perfectly well-typed number, and a host that
      // admitted it would carry a control that can accept nothing — the
      // `Rating.max < 1` and closed-`Tokens`-without-suggestions line, where the
      // document describes a control that cannot exist rather than one with a
      // bad value in it. `0` is chosen over a negative deliberately: it is the
      // value an author reaches for meaning "no ceiling", which is the mistake
      // the refusal exists to name, and absence is how the wire spells it.
      { Id = "reject-upload-maxbytes-nonint"
        Json =
          """{"id":"up","kind":{"$type":"FileUpload","accept":["application/pdf"],"label":"Upload","maxBytes":"5242880","multiple":false,"onSelect":"<closure>"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.maxBytes"
        IsOp = false
        Description =
          "a FileUpload `maxBytes` of `\"5242880\"` — a ceiling written as a string, refused rather than parsed. The member is a typed integer slot, and a host that read the digits out of a string would accept a bound no other host could, which is precisely the divergence a declared ceiling exists to remove" }
      { Id = "reject-upload-maxbytes-nonpositive"
        Json =
          """{"id":"up","kind":{"$type":"FileUpload","accept":["application/pdf"],"label":"Upload","maxBytes":0,"multiple":false,"onSelect":"<closure>"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.maxBytes"
        IsOp = false
        Description =
          "a FileUpload `maxBytes` of `0` — refused as firmly as a negative. A ceiling of zero is not a small ceiling; it is an upload that can accept no file at all, so the document describes a control that cannot exist. The author who means \"no ceiling\" omits the member, which is how the wire spells it" }
      { Id = "reject-upload-maxfiles-nonint"
        Json =
          """{"id":"up","kind":{"$type":"FileUpload","accept":["image/*"],"label":"Upload","maxFiles":3.5,"multiple":true,"onSelect":"<closure>"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.maxFiles"
        IsOp = false
        Description =
          "a FileUpload `maxFiles` of `3.5` — a fractional count, refused rather than truncated. §7.1 retired truncation at every typed integer slot, and this is the slot where it would be least visible: a host that read `3` would enforce a ceiling the document does not state, and the reader would find out by losing a file" }
      { Id = "reject-upload-maxfiles-nonpositive"
        Json =
          """{"id":"up","kind":{"$type":"FileUpload","accept":["image/*"],"label":"Upload","maxFiles":0,"multiple":true,"onSelect":"<closure>"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.maxFiles"
        IsOp = false
        Description =
          "a FileUpload `maxFiles` of `0` — the count member's twin of the byte floor, vectored separately because it is a separate decoder arm. A multiple upload admitting zero files is a control with no reachable selection, which is the same defect as a zero byte ceiling and needs the same refusal" }
      { Id = "reject-tokens-value-not-list"
        Json =
          """{"id":"f","kind":{"$type":"Form","fields":[{"id":"labels","kind":{"$type":"Tokens","value":{"$type":"Static","value":"urgent"}},"label":"Labels","required":false}],"onSubmit":"<closure>","submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].kind.value"
        IsOp = false
        Description =
          "a Tokens `value` carrying a bare STRING where the slot is a `Binding<string list>` — refused rather than lifted into a one-element list. The lift is the tempting coercion and it is exactly wrong: a document saying `\"urgent\"` where the wire says a list has a misunderstanding of the slot, and silently agreeing with it would let an emitter ship a token field that can only ever hold one token while every host round-tripped it perfectly" }
      { Id = "reject-tokens-closed-without-suggestions"
        Json =
          """{"id":"f","kind":{"$type":"Form","fields":[{"id":"labels","kind":{"$type":"Tokens","allowFreeText":false},"label":"Labels","required":false}],"onSubmit":"<closure>","submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].kind.allowFreeText"
        IsOp = false
        Description =
          "a Tokens field admitting no free text and declaring NO suggestion source — refused. No gesture could ever put a token into it: this is not a control with a bad value in it but a document naming a control that cannot exist, the same line `Rating`'s `max` of zero is refused on. Note the polarity that makes the refusal fair rather than hostile: `allowFreeText` omits at TRUE on this case (unlike `Combobox`, whose option source is required), so the shortest document `{\"$type\":\"Tokens\"}` is the plain open token box and passes — only an emitter that wrote `false` and then omitted the suggestions lands here. Note also what is NOT refused anywhere: duplicate tokens and membership of a token in the suggestion set are properties of the VALUE, invisible to a decoder whenever the slot is bound, and are held by the pre-emit validator and the server-side submission floor instead" }
      { Id = "reject-curve-x-not-increasing"
        Json =
          """{"id":"f","kind":{"$type":"Form","fields":[{"id":"c","kind":{"$type":"Curve","value":{"$type":"Static","value":[[0,0],[5,1],[5,2]]},"x":{"max":10,"min":0},"y":{"max":2,"min":0}},"label":"Curve","required":false}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].kind.value"
        IsOp = false
        Description =
          "a Curve `value` whose knot 2 repeats knot 1's x — refused rather than sorted or de-duplicated. A curve value is the knot list an Interpolate expression reads, and that expression refuses an x that does not strictly increase (InvalidKnots), so a literal that breaks the rule is a value no pipeline reading it can use. Only the STATIC case is judged; a bound value is re-checked by the pre-emit validator and the submission floor (Phase 2755)" }
      { Id = "reject-curve-one-knot"
        Json =
          """{"id":"f","kind":{"$type":"Form","fields":[{"id":"c","kind":{"$type":"Curve","value":{"$type":"Static","value":[[0,0]]},"x":{"max":10,"min":0},"y":{"max":2,"min":0}},"label":"Curve","required":false}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].kind.value"
        IsOp = false
        Description =
          "a Curve `value` holding ONE knot — refused: a curve needs at least two knots, the Interpolate rule's first clause, and a host that drew a single point would show a curve the pipeline refuses (Phase 2755)" }
      { Id = "reject-curve-knot-not-pair"
        Json =
          """{"id":"f","kind":{"$type":"Form","fields":[{"id":"c","kind":{"$type":"Curve","value":{"$type":"Static","value":[[0,0],[1]]},"x":{"max":10,"min":0},"y":{"max":2,"min":0}},"label":"Curve","required":false}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].kind.value"
        IsOp = false
        Description =
          "a Curve `value` whose knot 1 is a one-element array — refused at the VALUE slot, not at the element: a member that is not an [x, y] pair of numbers is the same mistake as two knots out of order (a value no Interpolate reads), so every host reports it as one refusal at one path (Phase 2755)" }
      { Id = "reject-curve-scale-empty"
        Json =
          """{"id":"f","kind":{"$type":"Form","fields":[{"id":"c","kind":{"$type":"Curve","x":{"max":1,"min":1},"y":{"max":2,"min":0}},"label":"Curve","required":false}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].kind.x"
        IsOp = false
        Description =
          "a Curve whose domain `x` runs from 1 to 1 — refused rather than widened. A scale with no extent has nothing to draw the knots between, so the document names a control that cannot exist: the line `Rating`'s `max` of zero is refused on (Phase 2755)" }
      { Id = "reject-curve-missing-y"
        Json =
          """{"id":"f","kind":{"$type":"Form","fields":[{"id":"c","kind":{"$type":"Curve","x":{"max":10,"min":0}},"label":"Curve","required":false}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.fields[0].kind.y"
        IsOp = false
        Description =
          "a Curve with no range `y` — refused, never inferred from the knots: a scale read off the value would move under the reader's drag, so both scales are required members (Phase 2755)" }
      { Id = "reject-unknown-binding"
        Json =
          """{"id":"x","kind":{"$type":"Metric","label":{"$type":"Literal","text":"L"},"format":{"$type":"None"},"value":{"$type":"Bogus"}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.value.$type"
        IsOp = false
        Description = "Binding $type 'Bogus'" }
      { Id = "reject-unknown-textsource"
        Json =
          """{"id":"x","kind":{"$type":"Markdown","text":{"$type":"TemplateString","text":"x"}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.text.$type"
        IsOp = false
        Description = "TextSource $type 'TemplateString'" }
      { Id = "reject-unknown-mount-direction"
        Json =
          """{"id":"x","kind":{"$type":"Mount","scopeId":"g","channel":{"direction":"Sideways"},"capabilities":[],"onBubble":"<closure>"},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.channel.direction"
        IsOp = false
        Description = "Mount ChannelDirection value 'Sideways' (§4o)" }
      { Id = "reject-mount-direction-inonly"
        Json =
          """{"id":"x","kind":{"$type":"Mount","scopeId":"g","channel":{"direction":"InOnly"},"capabilities":[],"onBubble":"<closure>"},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.channel.direction"
        IsOp = false
        Description =
          "Mount ChannelDirection value 'InOnly' (§4o) — a near-miss of the closed set (OutOnly, TwoWay) that one host once admitted (fuaran#2299)" }
      { Id = "reject-2296-errorboundary-missing-child"
        Json =
          """{"id":"boundary-1","kind":{"$type":"ErrorBoundary","fallback":{"id":"boundary-fallback","kind":{"$type":"Callout","body":"Fallback rendered","heading":"Couldn't render"},"style":{"tone":"Warning"}}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.child"
        IsOp = false
        Description =
          "the IDL-required `ErrorBoundary.child` absent from an otherwise canonical document (`boundary-1` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-errorboundary-missing-fallback"
        Json =
          """{"id":"boundary-1","kind":{"$type":"ErrorBoundary","child":{"id":"boundary-child","kind":{"$type":"Markdown","text":"Child body"}}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.fallback"
        IsOp = false
        Description =
          "the IDL-required `ErrorBoundary.fallback` absent from an otherwise canonical document (`boundary-1` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-disclosure-missing-heading"
        Json =
          """{"id":"discl-1","kind":{"$type":"Disclosure","children":[{"id":"markdown-1","kind":{"$type":"Markdown","text":"Updated hourly."}}],"defaultOpen":true,"open":{"$type":"Static","value":false}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.heading"
        IsOp = false
        Description =
          "the IDL-required `Disclosure.heading` absent from an otherwise canonical document (`discl-1` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-map-missing-centrelatitude"
        Json =
          """{"id":"map-1","kind":{"$type":"Map","centreLongitude":-0.12,"source":{"$type":"Static","value":[{"label":"London","latitude":51.5,"longitude":-0.12}]},"zoom":6}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.centreLatitude"
        IsOp = false
        Description =
          "the IDL-required `Map.centreLatitude` absent from an otherwise canonical document (`map-1` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-map-missing-centrelongitude"
        Json =
          """{"id":"map-1","kind":{"$type":"Map","centreLatitude":51.5,"source":{"$type":"Static","value":[{"label":"London","latitude":51.5,"longitude":-0.12}]},"zoom":6}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.centreLongitude"
        IsOp = false
        Description =
          "the IDL-required `Map.centreLongitude` absent from an otherwise canonical document (`map-1` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-map-missing-zoom"
        Json =
          """{"id":"map-1","kind":{"$type":"Map","centreLatitude":51.5,"centreLongitude":-0.12,"source":{"$type":"Static","value":[{"label":"London","latitude":51.5,"longitude":-0.12}]}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.zoom"
        IsOp = false
        Description =
          "the IDL-required `Map.zoom` absent from an otherwise canonical document (`map-1` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-splitpanel-missing-weight"
        Json =
          """{"id":"split-1","kind":{"$type":"SplitPanel","children":[{"id":"metric-1","kind":{"$type":"Metric","format":{"$type":"Currency","code":"GBP"},"icon":"trending-up","label":"Revenue","subtext":"vs last month","trend":{"$type":"Static","value":0.07},"trendFormat":{"$type":"Percent","decimals":1},"value":{"$type":"Static","value":1234.5}},"style":{"tone":"Brand"}},{"id":"markdown-1","kind":{"$type":"Markdown","text":"Updated hourly."}}]}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.weight"
        IsOp = false
        Description =
          "the IDL-required `SplitPanel.weight` absent from an otherwise canonical document (`split-1` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-navigate-missing-route"
        Json =
          """{"id":"action-navigate-target","kind":{"$type":"Button","label":"Read the documentation","onClick":{"$type":"Navigate","target":"Blank"}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.onClick.route"
        IsOp = false
        Description =
          "the IDL-required `Navigate.route` absent from an otherwise canonical document (`action-navigate-target` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-focus-missing-nodeid"
        Json =
          """{"id":"action-focus","kind":{"$type":"Button","label":"Clear search","onClick":{"$type":"Chain","ops":[{"$type":"SetState","key":"search","value":""},{"$type":"Focus"}]}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.onClick.ops[1].nodeId"
        IsOp = false
        Description =
          "the IDL-required `Focus.nodeId` absent from an otherwise canonical document (`action-focus` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-notify-missing-channel"
        Json =
          """{"id":"button-print","kind":{"$type":"Button","label":"Print this invoice","onClick":{"$type":"Chain","ops":[{"$type":"Print"},{"$type":"Notify","payload":"invoice"}]}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.onClick.ops[1].channel"
        IsOp = false
        Description =
          "the IDL-required `Notify.channel` absent from an otherwise canonical document (`button-print` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-notify-missing-payload"
        Json =
          """{"id":"button-print","kind":{"$type":"Button","label":"Print this invoice","onClick":{"$type":"Chain","ops":[{"$type":"Print"},{"$type":"Notify","channel":"printed"}]}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.onClick.ops[1].payload"
        IsOp = false
        Description =
          "the IDL-required `Notify.payload` absent from an otherwise canonical document (`button-print` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-aitool-missing-toolname"
        Json =
          """{"id":"btn-json-payloads","kind":{"$type":"Button","label":"Fire the JSON-payload actions","onClick":{"$type":"Chain","ops":[{"$type":"Notify","channel":"audit.channel","payload":{"alpha":1,"escapes":"quote\" back\\slash \u0001 astral-😀","float-whole":2,"nested":[{"a":1e-07,"b":true},[0,3],{},[]],"zeta":"last key authored first"}},{"$type":"SetState","key":"draft","value":{"alpha":1,"escapes":"quote\" back\\slash \u0001 astral-😀","float-whole":2,"nested":[{"a":1e-07,"b":true},[0,3],{},[]],"zeta":"last key authored first"}},{"$type":"AiTool","args":{"alpha":1,"escapes":"quote\" back\\slash \u0001 astral-😀","float-whole":2,"nested":[{"a":1e-07,"b":true},[0,3],{},[]],"zeta":"last key authored first"}}]}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.onClick.ops[2].toolName"
        IsOp = false
        Description =
          "the IDL-required `AiTool.toolName` absent from an otherwise canonical document (`btn-json-payloads` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-aitool-missing-args"
        Json =
          """{"id":"btn-json-payloads","kind":{"$type":"Button","label":"Fire the JSON-payload actions","onClick":{"$type":"Chain","ops":[{"$type":"Notify","channel":"audit.channel","payload":{"alpha":1,"escapes":"quote\" back\\slash \u0001 astral-😀","float-whole":2,"nested":[{"a":1e-07,"b":true},[0,3],{},[]],"zeta":"last key authored first"}},{"$type":"SetState","key":"draft","value":{"alpha":1,"escapes":"quote\" back\\slash \u0001 astral-😀","float-whole":2,"nested":[{"a":1e-07,"b":true},[0,3],{},[]],"zeta":"last key authored first"}},{"$type":"AiTool","toolName":"summarise"}]}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.onClick.ops[2].args"
        IsOp = false
        Description =
          "the IDL-required `AiTool.args` absent from an otherwise canonical document (`btn-json-payloads` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-call-missing-endpoint"
        Json =
          """{"id":"action-confirm","kind":{"$type":"Button","label":"Delete","onClick":{"$type":"Confirm","onConfirm":{"$type":"Call","into":{"$type":"State","key":"delete-result"}},"prompt":{"$type":"Bound","binding":{"$type":"Selection","field":"reference","nodeId":"orders-grid"}}}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.onClick.onConfirm.endpoint"
        IsOp = false
        Description =
          "the IDL-required `Call.endpoint` absent from an otherwise canonical document (`action-confirm` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-readfilebody-missing-fileref"
        Json =
          """{"id":"btn-read-workbook","kind":{"$type":"Button","label":"Load workbook","onClick":{"$type":"ReadFileBody","encoding":"Base64","onRead":"<closure>"}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.onClick.fileRef"
        IsOp = false
        Description =
          "the IDL-required `ReadFileBody.fileRef` absent from an otherwise canonical document (`btn-read-workbook` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-readfilebody-missing-encoding"
        Json =
          """{"id":"btn-read-workbook","kind":{"$type":"Button","label":"Load workbook","onClick":{"$type":"ReadFileBody","fileRef":"workbook-upload:0","onRead":"<closure>"}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.onClick.encoding"
        IsOp = false
        Description =
          "the IDL-required `ReadFileBody.encoding` absent from an otherwise canonical document (`btn-read-workbook` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-invoke-missing-capabilityid"
        Json =
          """{"id":"btn-invoke","kind":{"$type":"Button","label":"Run model","onClick":{"$type":"Invoke","args":[{"addr":"rows","value":"all"}]}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.onClick.capabilityId"
        IsOp = false
        Description =
          "the IDL-required `Invoke.capabilityId` absent from an otherwise canonical document (`btn-invoke` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-invoke-missing-args"
        Json =
          """{"id":"btn-invoke","kind":{"$type":"Button","label":"Run model","onClick":{"$type":"Invoke","capabilityId":"model.score"}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.onClick.args"
        IsOp = false
        Description =
          "the IDL-required `Invoke.args` absent from an otherwise canonical document (`btn-invoke` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-local-missing-initialfrom"
        Json =
          """{"id":"form-local-1","kind":{"$type":"Form","fields":[{"id":"salary-input","kind":{"$type":"Text","onChange":"<closure>","value":{"$type":"Local","flushOn":{"$type":"OnBlur"},"format":"<closure>","onCommit":"<closure>","parse":"<closure>"}},"label":"Salary"}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.fields[0].kind.value.initialFrom"
        IsOp = false
        Description =
          "the IDL-required `Local.initialFrom` absent from an otherwise canonical document (`form-local-1` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-format-missing-source"
        Json =
          """{"id":"format-since","kind":{"$type":"Box","children":[{"id":"since-auto","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Since"},"locale":{"$type":"Ambient"}}}}},{"id":"since-declared-hour","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Since","unit":"Hour"},"locale":{"$type":"Explicit","tag":"en-GB"},"source":{"$type":"Static","value":1700000000}}}}}],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Group"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.children[0].kind.text.binding.source"
        IsOp = false
        Description =
          "the IDL-required `Format.source` absent from an otherwise canonical document (`format-since` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-format-missing-format"
        Json =
          """{"id":"format-since","kind":{"$type":"Box","children":[{"id":"since-auto","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","locale":{"$type":"Ambient"},"source":{"$type":"Static","value":1700000000}}}}},{"id":"since-declared-hour","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Since","unit":"Hour"},"locale":{"$type":"Explicit","tag":"en-GB"},"source":{"$type":"Static","value":1700000000}}}}}],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Group"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.children[0].kind.text.binding.format"
        IsOp = false
        Description =
          "the IDL-required `Format.format` absent from an otherwise canonical document (`format-since` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-format-missing-locale"
        Json =
          """{"id":"format-since","kind":{"$type":"Box","children":[{"id":"since-auto","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Since"},"source":{"$type":"Static","value":1700000000}}}}},{"id":"since-declared-hour","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Since","unit":"Hour"},"locale":{"$type":"Explicit","tag":"en-GB"},"source":{"$type":"Static","value":1700000000}}}}}],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Group"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.children[0].kind.text.binding.locale"
        IsOp = false
        Description =
          "the IDL-required `Format.locale` absent from an otherwise canonical document (`format-since` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-2296-i18n-missing-key"
        Json =
          """{"id":"text-i18n-bound-arg-1","kind":{"$type":"Markdown","text":{"$type":"I18n","args":{"count":{"$type":"State","key":"cartCount"}}}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.text.key"
        IsOp = false
        Description =
          "the IDL-required `I18n.key` absent from an otherwise canonical document (`text-i18n-bound-arg-1` less that member): MISSING_FIELD at the member's own path. One of the members a hand decoder once never checked (fuaran#2296)" }
      { Id = "reject-modal-modality-blocking"
        Json =
          """{"id":"popover-open-1","kind":{"$type":"Modal","children":[{"id":"markdown-1","kind":{"$type":"Markdown","text":"Updated hourly."}}],"modality":"Blocking","open":{"$type":"Static","value":true}}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.modality"
        IsOp = false
        Description =
          "a Modal `modality` of `\"Blocking\"` — the token one host once invented for the `Modal` modality and accepted while refusing the real one (fuaran#2296). The closed pair is `Modal | Popover`; the path is the bare slot, as for `reject-modal-modality-unknown`" }
      { Id = "reject-limit-node-depth-switch-case"
        Json = Fixtures.armDepthChain "switch-case" (Fuaran.UI.WireLimits.MaxDepth + 1)
        ExpectedCode = DecodeErrorCode.LIMIT_EXCEEDED
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§21 max node depth through a Switch case — one level past the limit (25), the deep path being the only case's child. A depth walk that counts only ordered child lists never sees it (fuaran#2297)" }
      { Id = "reject-limit-node-depth-errorboundary-fallback"
        Json = Fixtures.armDepthChain "errorboundary-fallback" (Fuaran.UI.WireLimits.MaxDepth + 1)
        ExpectedCode = DecodeErrorCode.LIMIT_EXCEEDED
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§21 max node depth through an ErrorBoundary fallback — one level past the limit (25), the deep path being the fallback. A depth walk that counts only ordered child lists never sees it (fuaran#2297)" }
      { Id = "reject-unknown-drawing-shape"
        Json =
          """{"id":"x","kind":{"$type":"Drawing","shapes":[{"$type":"Blob","style":{}}],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.shapes[0].$type"
        IsOp = false
        Description = "Drawing Shape $type 'Blob' — the closed-shape default-deny (Phase 524)" }
      { Id = "reject-unknown-drawing-curve-command"
        Json =
          """{"id":"x","kind":{"$type":"Drawing","shapes":[{"$type":"Curve","commands":[{"$type":"ArcTo"}],"style":{}}],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.shapes[0].commands[0].$type"
        IsOp = false
        Description = "Drawing CurveCommand $type 'ArcTo' — typed command list default-deny (Phase 524)" }
      { Id = "reject-unknown-link-protection"
        Json =
          """{"id":"x","kind":{"$type":"Link","download":false,"href":{"$type":"Static","value":"mailto:a@example.com"},"label":{"$type":"Literal","text":"Email"},"protection":"rot13"},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.protection"
        IsOp = false
        Description = "LinkProtection value 'rot13' — the closed protection DU default-denies (Phase 812)" }
      // fuaran#1085 — `reject-transform-source-empty-wrapper` was RETIRED here.
      // fuaran#815 refused a Transform source spelled `{"$type":"State","key":k}`
      // because a State wrapper carrying neither `defaultValue` nor `value` had
      // nothing to unwrap, which was correct while nothing else could fill the
      // slot. Under fuaran#1075's seeding rule a SIBLING reader's declaration
      // fills it, so the refusal was rejecting the most direct spelling of "I
      // read this key and carry no data of my own" — the spelling FUARAN106's
      // own remedy text tells an author to write. The shape now decodes to a
      // live source over the empty initial snapshot, as Selection / Query
      // already did; `TransformSourceLeniencyTests` pins it as an ACCEPT.
      { Id = "reject-unknown-static-sort-direction"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[],"source":{"$type":"Static","value":[]},"staticRows":{"defaultSort":{"column":0,"direction":"sideways"},"headers":["A"],"rows":[["1"],["2"]]}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.staticRows.defaultSort.direction"
        IsOp = false
        Description =
          "staticRows defaultSort direction 'sideways' — the closed asc|desc pair default-denies (Phase 801)" }

      // ─── Phase 818 — SetState value XOR valueFrom ────────────────────
      { Id = "reject-setstate-value-and-valuefrom"
        Json =
          """{"id":"b-both","kind":{"$type":"Button","label":{"$type":"Literal","text":"Go"},"onClick":{"$type":"SetState","key":"chosen","value":"literal","valueFrom":{"$type":"State","key":"other"}}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.onClick.valueFrom"
        IsOp = false
        Description =
          "SetState carrying BOTH 'value' and 'valueFrom' — exactly one is allowed; the didactic names both fields and how each is used (Phase 818)" }

      // ─── Phase 1124 — Print carries no members ────────────────
      // The one Action arm that is STRICT about unrecognised members, and the
      // vector is what makes that strictness a shared obligation rather than
      // one host's habit. Everywhere else a member the decoder does not know is
      // one it has not learned yet; here there is nothing to learn, because the
      // ruling is that a document may say *print now* and nothing about how.
      // `pageRange` is the member an emitter is most likely to invent, which is
      // why it is the one the vector carries: dropping it silently would leave
      // the emitter believing it had constrained a printing it had not.
      { Id = "reject-action-print-with-payload"
        Json =
          """{"id":"b-print","kind":{"$type":"Button","label":{"$type":"Literal","text":"Print"},"onClick":{"$type":"Print","pageRange":"1-3"}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.onClick.pageRange"
        IsOp = false
        Description =
          "Print carrying a member — the payload-free action takes none; page range, size, margins and copies are the host's page setup and the reader's dialogue, so a member here is refused rather than dropped (Phase 1124)" }

      // ─── Phase 1537 — Confirm's two refusals ─────────────────────────
      //
      // A `Confirm` with no `onConfirm` is a question with no answer. It is
      // MISSING_FIELD rather than a policy refusal because the member is
      // genuinely required by the shape, and it is worth a vector because the
      // OTHER two members are optional-looking to an emitter: `onCancel` may be
      // absent and `prompt` may be a bare string, so "some members are optional
      // here" is exactly the wrong generalisation to leave untested.
      { Id = "reject-confirm-missing-onconfirm"
        Json =
          """{"id":"b-confirm","kind":{"$type":"Button","label":{"$type":"Literal","text":"Delete"},"onClick":{"$type":"Confirm","prompt":"Delete this order?"}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.onClick"
        IsOp = false
        Description =
          "Confirm with no 'onConfirm' — a question with no answer. The other two members are absent-legal (`onCancel`) or shorthand-legal (`prompt` as a bare string), so this vector is what keeps an emitter from generalising 'optional' across the case (Phase 1537)" }

      // The DEPTH-ONE bound, and the vector puts the nested confirm inside a
      // `Chain` rather than directly under `onConfirm` on purpose: the direct
      // shape is caught by any check written against the continuation's own
      // `$type`, while this one is caught only by a check that walks the
      // DECODED continuation. A host that implements the first and not the
      // second passes a naive vector and still admits the modal stack.
      { Id = "reject-confirm-nested"
        Json =
          """{"id":"b-confirm","kind":{"$type":"Button","label":{"$type":"Literal","text":"Delete"},"onClick":{"$type":"Confirm","prompt":"Delete this order?","onConfirm":{"$type":"Chain","ops":[{"$type":"Notify","channel":"audit","payload":"delete"},{"$type":"Confirm","prompt":"Really?","onConfirm":{"$type":"Print"}}]}}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.onClick.onConfirm.ops[1]"
        IsOp = false
        Description =
          "A Confirm inside a Confirm's continuation, reached through a Chain — confirmation is bounded at one question, and the check walks the DECODED continuation so a chain cannot hide the nesting (Phase 1537)" }

      // Phase 2107 — a selection with nothing to select: `whenTrue` is the one
      // required arm (an absent `whenFalse` is "nothing happens"), so this
      // vector keeps an emitter from generalising the optional arm to both.
      { Id = "reject-choose-missing-whentrue"
        Json =
          """{"id":"b-choose","kind":{"$type":"Button","label":"Go","onClick":{"$type":"Choose","condition":{"$type":"State","key":"ready"},"whenFalse":{"$type":"Print"}}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.onClick.whenTrue"
        IsOp = false
        Description =
          "Choose with no 'whenTrue' — the true arm is required and only 'whenFalse' may be absent (Phase 2107)" }

      // Phase 2107 — a guard with nothing to check. Not defaulted to `true`: a
      // guard that holds by default is a guard that is not there.
      { Id = "reject-require-missing-condition"
        Json =
          """{"id":"b-require","kind":{"$type":"Button","label":"Go","onClick":{"$type":"Chain","ops":[{"$type":"Require"},{"$type":"Print"}]}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.onClick.ops[0].condition"
        IsOp = false
        Description = "Require with no 'condition' — a guard is never defaulted to holding (Phase 2107)" }

      // Phase 2107 — the confirm depth-one bound reaches THROUGH a selection's
      // arm: a continuation that chooses a second question is still a
      // dialogue answering a dialogue.
      { Id = "reject-confirm-nested-in-choose"
        Json =
          """{"id":"b-confirm","kind":{"$type":"Button","label":"Delete","onClick":{"$type":"Confirm","prompt":"Delete this order?","onConfirm":{"$type":"Choose","condition":{"$type":"State","key":"order.paid"},"whenTrue":{"$type":"Confirm","prompt":"It is paid. Really?","onConfirm":{"$type":"Print"}}}}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.onClick.onConfirm.whenTrue"
        IsOp = false
        Description =
          "A Confirm inside a Choose arm inside a Confirm's continuation — the depth-one bound walks a selection's arms as it walks a Chain (Phase 2107)" }

      // ─── WRONG_NODE_KIND ─────────────────────────────────────────────
      { Id = "reject-wrongnodekind-widget"
        Json =
          """{"id":"x","kind":{"$type":"Widget"},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_NODE_KIND
        ExpectedPath = "$.kind.$type"
        IsOp = false
        Description = "Top-level kind 'Widget' is not a recognised node kind" }
      { Id = "reject-wrongnodekind-sparkler"
        Json =
          """{"id":"x","kind":{"$type":"Sparkler"},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_NODE_KIND
        ExpectedPath = "$.kind.$type"
        IsOp = false
        Description =
          "Plausible-but-invalid kind 'Sparkler' — on the flat wire an unknown primitive is WRONG_NODE_KIND, not a nested DisplayKind miss" }

      // ─── EMPTY_NODE_ID ───────────────────────────────────────────────
      { Id = "reject-emptynodeid"
        Json =
          """{"id":"","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.EMPTY_NODE_ID
        ExpectedPath = "$.id"
        IsOp = false
        Description = "Empty top-level id" }

      // ─── TreeOp rejects ──────────────────────────────────────────────
      { Id = "reject-op-unknown-yeet"
        Json = """{"$type":"Yeet","target":"x"}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.$type"
        IsOp = true
        Description = "Unknown op discriminator 'Yeet'" }
      { Id = "reject-op-updateprop-missing-path"
        Json = """{"$type":"UpdateProp","target":"x","value":1}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.path"
        IsOp = true
        Description = "UpdateProp missing path" }
      { Id = "reject-op-insertchild-missing-parentid"
        Json =
          """{"$type":"InsertChild","child":{"id":"new","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.parentId"
        IsOp = true
        Description = "InsertChild missing parentId" }
      { Id = "reject-op-reorderchildren-wrongtype"
        Json = """{"$type":"ReorderChildren","parentId":"x","newOrder":"abc"}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.newOrder"
        IsOp = true
        Description = "ReorderChildren newOrder is string not array" }
      { Id = "reject-op-missing-type"
        Json = """{"target":"x"}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.$type"
        IsOp = true
        Description = "Op missing $type entirely" }
      { Id = "reject-op-insertchild-empty-childid"
        Json =
          """{"$type":"InsertChild","parentId":"x","child":{"id":"","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}}"""
        ExpectedCode = DecodeErrorCode.EMPTY_NODE_ID
        ExpectedPath = "$.child.id"
        IsOp = true
        Description = "InsertChild child carries empty id" }

      // ─── the RETIRED positional slot (Phase 687) ──────────────────────────
      //
      // Phase 681 removed `position` / `newPosition`; 681–686 left every
      // decoder accepting and ignoring it so the hosts could adopt
      // independently. These two fixtures are the window's close: the field is
      // now refused BY NAME, which is the only way to close it — the tolerance
      // was silence (these decoders read named fields and ignore the rest), so
      // there was never a read to delete.
      //
      // Both payloads are otherwise WELL-FORMED, deliberately. A fixture that
      // also lacked a required field would pass whether the host checked the
      // retired name first or merely happened to fail earlier, and would
      // certify nothing about the refusal.
      { Id = "reject-op-insertchild-retired-position"
        Json =
          """{"$type":"InsertChild","parentId":"x","position":0,"child":{"id":"new","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.position"
        IsOp = true
        Description = "InsertChild carries the retired 'position' — the migration window is closed (Phase 687)" }
      { Id = "reject-op-movenode-retired-newposition"
        Json = """{"$type":"MoveNode","newParentId":"q","newPosition":2,"target":"n"}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.newPosition"
        IsOp = true
        Description = "MoveNode carries the retired 'newPosition' — the migration window is closed (Phase 687)" }

      // ─── null in structured JVal positions (rule 12: no null on the wire) ──
      //
      // The wire model has no null — a JSON null in any structured payload
      // position rejects as WRONG_TYPE at the null's exact path. Before these
      // fixtures the rule lived only in per-host unit tests, so a host could
      // silently accept nulls while passing full corpus certification.
      { Id = "reject-null-custom-prop"
        Json =
          """{"id":"c1","kind":{"$type":"Custom","componentId":"trend-card","moduleId":"analytics","props":{"k":null}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.props.k"
        IsOp = false
        Description = "null Custom prop value (structured JVal position)" }
      { Id = "reject-null-updateprop-value"
        Json = """{"$type":"UpdateProp","path":"Text","target":"m","value":null}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.value"
        IsOp = true
        Description = "null UpdateProp value (structured JVal position)" }
      { Id = "reject-2951-updateprop-closure-value"
        Json = """{"$type":"UpdateProp","path":"Text","target":"m","value":"<closure>"}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.value"
        IsOp = true
        Description =
          "UpdateProp value that is the closure placeholder: a structured JSON position, not a closure slot (Phase 2951)" }
      { Id = "reject-null-action-setstate-value"
        Json =
          """{"id":"b1","kind":{"$type":"Button","label":{"$type":"Literal","text":"Go"},"onClick":{"$type":"SetState","key":"open","value":null}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.onClick.value"
        IsOp = false
        Description = "null Action.SetState value (structured JVal position)" }
      { Id = "reject-null-action-notify-payload"
        Json =
          """{"id":"b2","kind":{"$type":"Button","label":{"$type":"Literal","text":"Go"},"onClick":{"$type":"Notify","channel":"toast","payload":null}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.onClick.payload"
        IsOp = false
        Description = "null Action.Notify payload (structured JVal position)" }
      { Id = "reject-null-action-aitool-args"
        Json =
          """{"id":"b3","kind":{"$type":"Button","label":{"$type":"Literal","text":"Go"},"onClick":{"$type":"AiTool","args":null,"toolName":"fuaran.getNodeState"}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.onClick.args"
        IsOp = false
        Description = "null Action.AiTool args (structured JVal position)" }
      { Id = "reject-null-i18n-arg"
        Json =
          """{"id":"m1","kind":{"$type":"Markdown","text":{"$type":"I18n","args":{"name":null},"key":"greeting"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.text.args.name"
        IsOp = false
        Description = "null I18n arg value (structured JVal position)" }

      // ─── The I18n argument discriminator (Phase 1661) ───────────────────
      //
      // An `I18n` argument is discriminated BY INSPECTION: a bare JSON value is
      // the literal, an object carrying `$type` is a binding. These two vectors
      // pin the shapes that reading makes AMBIGUOUS, and pinning them is the
      // point — each is a shape a host could plausibly wave through as "an
      // object literal I do not recognise", and doing so would substitute a
      // discriminator's own text into a caption a reader sees.
      { Id = "reject-i18n-arg-unknown-binding-case"
        Json =
          """{"id":"m1","kind":{"$type":"Markdown","text":{"$type":"I18n","args":{"count":{"$type":"Nope","value":1}},"key":"cart.remaining"}}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.text.args.count.$type"
        IsOp = false
        Description =
          "an I18n arg object carrying an unrecognised $type — the inspection reads it as a binding and refuses, rather than falling back to the literal arm" }
      { Id = "reject-i18n-arg-binding-missing-key"
        Json =
          """{"id":"m1","kind":{"$type":"Markdown","text":{"$type":"I18n","args":{"count":{"$type":"State"}},"key":"cart.remaining"}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.text.args.count.key"
        IsOp = false
        Description =
          "an I18n arg naming a KNOWN binding case with its required member missing — the arg decodes as a binding, so the binding's own refusal applies at the arg's path" }

      // ─── DateRange ordering (Phase 725) ─────────────────────────────────
      //
      // A LITERAL date-range pair is ordered: `from <= to`. Same-variant
      // ISO-8601 strings sort lexicographically in chronological order, so the
      // check is an ordinal compare — no date parsing, no locale, total for
      // every variant. Didactic by design: the message names the rule and the
      // fix, because a reversed pair is the natural first mistake for a control
      // whose two ends look interchangeable.
      { Id = "reject-daterange-unordered"
        Json =
          """{"id":"f1","kind":{"$type":"Form","fields":[{"id":"stay","kind":{"$type":"DateTimeRange","value":{"from":"2026-03-08","to":"2026-03-01"},"variant":"Date"},"label":"Stay","required":false}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Book"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].kind.value"
        IsOp = false
        Description = "DateTimeRange literal pair with start after end — the ordered-pair rule (Phase 725)" }

      // ─── Phase 2928 — a pair value missing an end ────────────────────────
      //
      // An untyped object in a pair slot is read as the bare canonical pair
      // only when BOTH ends are present. Anything less is not a pair, so it is
      // read as a binding, and a binding without its discriminator is refused
      // `MISSING_FIELD` at `.$type` — the same answer for `{}` and for one end,
      // and the same for `Range`'s `{min, max}` as for `DateTimeRange`'s
      // `{from, to}`.
      { Id = "reject-2928-datetimerange-value-empty"
        Json =
          """{"id":"f1","kind":{"$type":"Form","fields":[{"id":"stay","kind":{"$type":"DateTimeRange","value":{},"variant":"Date"},"label":"Stay","required":false}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Book"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.fields[0].kind.value.$type"
        IsOp = false
        Description =
          "DateTimeRange value written as an empty object — neither a pair nor a binding, refused for its missing discriminator (Phase 2928)" }

      { Id = "reject-2928-datetimerange-value-one-end"
        Json =
          """{"id":"f1","kind":{"$type":"Form","fields":[{"id":"stay","kind":{"$type":"DateTimeRange","value":{"from":"2026-03-01"},"variant":"Date"},"label":"Stay","required":false}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Book"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.fields[0].kind.value.$type"
        IsOp = false
        Description =
          "DateTimeRange value carrying only its from end — an untyped object is the bare pair only with both ends (Phase 2928)" }

      { Id = "reject-2928-range-value-one-end"
        Json =
          """{"id":"f1","kind":{"$type":"Form","fields":[{"id":"budget","kind":{"$type":"Range","max":500,"min":0,"value":{"min":10}},"label":"Budget","required":false}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Send"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.fields[0].kind.value.$type"
        IsOp = false
        Description =
          "Range value carrying only its min end — an untyped object is the bare pair only with both ends (Phase 2928)" }

      // ─── Phase 1811 — the `Time` alias fixes the variant ─────────────────
      //
      // `{"$type":"Time"}` is a §16 alias for `DateTime{variant:"Time"}`, and
      // the alias SUPPLIES the variant when absent. A `variant` written beside
      // it that says something else is refused as ambiguous — the two members
      // disagree about which control this is, and no reading of the document
      // says which the author meant. The 0.28.0 column-member posture (both
      // spellings present is refused, never resolved), applied to a `$type`.
      { Id = "reject-1811-time-alias-variant-disagrees"
        Json =
          """{"id":"f1","kind":{"$type":"Form","fields":[{"id":"alarm","kind":{"$type":"Time","value":{"$type":"Static","value":"08:30"},"variant":"Date"},"label":"Alarm","required":false}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Set"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].kind.variant"
        IsOp = false
        Description =
          "a `Time` form field (the Phase 1811 alias, which fixes `variant` to `Time`) carrying an explicit `variant` of `Date` — refused as ambiguous rather than resolved to either spelling" }

      // ─── Chart annotation, non-finite value (Phase 1490, §4l) ────────────
      //
      // §7 admits the quoted `"NaN"` / `"Infinity"` / `"-Infinity"` sentinels at
      // EVERY float slot, and three accept fixtures pin exactly that. This is a
      // slot-specific NARROWING of that rule, not a disagreement with it: an
      // annotation's value addresses a place on the value axis, and a non-finite
      // number names none — and because §4l has an address participate in the
      // domain it addresses, the value would reach `niceDomain` and take the
      // domain, every gridline, every tick and every mark's coordinate to NaN
      // with it. The picture would then be wrong everywhere rather than at one
      // line, and no later stage could recover it.
      //
      // `WRONG_TYPE` at the value's own slot, on `reject-daterange-unordered`'s
      // shape: a semantic pair-rule refusal reported where the author can repair
      // it. The message names the rule and the fix for that fixture's reason —
      // an author who reached a NaN through their own arithmetic has no way to
      // guess which of the two rules about float slots applies here.
      { Id = "reject-chart-annotation-nonfinite"
        Json =
          """{"id":"c1","kind":{"$type":"Chart","annotations":[{"$type":"ReferenceLine","value":"NaN"}],"kind":"Bar","source":{"$type":"Static","value":[]},"stacked":false,"xField":"quarter","yFields":["revenue"]}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.annotations[0].value"
        IsOp = false
        Description =
          "chart annotation carrying the §7 NaN sentinel — the value slot is narrowed to the finite numbers (Phase 1490)" }

      // ─── Chart annotation, unreadable event date (Phase 1491, §4l) ───────
      //
      // The TWIN of the non-finite narrowing above, one axis over, and it exists
      // for the same reason rather than for tidiness. The lowering's calendar is
      // deliberately TOTAL — an unparseable x CELL reads as 1970-01-01, because
      // FUARAN097 makes a non-date COLUMN loud upstream and refusing per-cell
      // would refuse a whole chart over one row. An event marker has no column to
      // be loud about: the string is authored directly, so nothing upstream can
      // catch it.
      //
      // And §4l rule 3 has a temporal address ENTER the axis extent before the
      // ticks are chosen, so the damage is not local: a typo does not misplace
      // one marker, it drags the domain back to the epoch and rescales every
      // mark, gridline and tick. Wrong everywhere rather than at one line, which
      // is the argument the `value` slot already makes.
      //
      // `WRONG_TYPE` at the address's own slot, naming the canonical spelling.
      // Note `2026-13-05` is refused for the CALENDAR reason and not merely the
      // shape — the predicate knows how many months a year has, which is what
      // separates this from a regex a published schema could carry.
      { Id = "reject-chart-annotation-date-unparseable"
        Json =
          """{"id":"c1","kind":{"$type":"Chart","annotations":[{"$type":"EventMarker","at":{"$type":"Date","iso":"2026-13-05"}}],"kind":"Line","source":{"$type":"Static","value":[]},"stacked":false,"xField":"day","xScale":"Temporal","yFields":["sessions"]}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.annotations[0].at.iso"
        IsOp = false
        Description =
          "chart event marker addressing a date that names no calendar day — the address is what the marker is drawn at, and an unreadable one would place it at 1970-01-01 and drag the axis back with it (Phase 1491)" }

      // ─── Chart annotation, backwards range band (Phase 1492, §4l) ────────
      //
      // The PAIR rule, and the first refusal in this family that is about two
      // slots rather than one. A band names an interval, and an interval has an
      // order; the alternative to refusing is normalising — draw `min`..`max`
      // and say nothing — which is worse than it looks, because a pair written
      // backwards is a mistake about the author's own data and silently drawing
      // the band they did not describe is how that mistake reaches a reader as
      // a fact.
      //
      // DECIDED AT THE WIRE for the two forms whose order is LOCAL: two floats
      // compare as numbers, and two canonical ISO days compare as strings
      // exactly as they compare as dates. Two CATEGORY keys do not — a band
      // axis's order IS the row order — so that arm is pre-emit's alone
      // (FUARAN141), which is the same line `decodeChartAnnotationX` already
      // draws between refusing a date's shape and grounding a key against rows.
      //
      // `WRONG_TYPE` at the PAIR's own slot rather than at either end, on
      // `reject-daterange-unordered`'s shape: neither number is wrong, their
      // order is.
      { Id = "reject-chart-annotation-range-unordered"
        Json =
          """{"id":"c1","kind":{"$type":"Chart","annotations":[{"$type":"RangeBand","range":{"$type":"ValueRange","from":260,"to":200}}],"kind":"Bar","source":{"$type":"Static","value":[]},"stacked":false,"xField":"quarter","yFields":["revenue"]}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.annotations[0].range"
        IsOp = false
        Description =
          "chart range band whose pair runs from its upper value to its lower one — a band names an interval, and swapping the ends silently would draw one the author did not describe (Phase 1492)" }

      // ─── TonedPill tone-map values (Phase 750) ───────────────────────────
      //
      // The declarative pill's `map` VALUES are `ToneVariant`s, and a tone name
      // is the one part of the shape an author has to know rather than infer:
      // "Urgent" / "Red" / "Error" are all plausible-sounding and all wrong. The
      // reject is deliberately routed through the same `decodeTone` every other
      // tone position uses, so the message enumerates the seven legal names — an
      // author who guesses gets the answer, not just a refusal.
      { Id = "reject-tonedpill-unknown-tone"
        Json =
          """{"id":"g1","kind":{"$type":"DataGrid","columns":[{"field":"status","kind":{"$type":"TonedPill","field":"status","map":{"Delayed":"Urgent"}},"label":"Status"}],"rowKeyField":"status","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"status":{"validity":[true],"values":["Delayed"]}},"schema":[{"name":"status","type":"string"}]}}}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.columns[0].kind.map.Delayed"
        IsOp = false
        Description =
          "TonedPill tone-map value outside ToneVariant — the message names the seven legal tones (Phase 750)" }

      // ─── FieldRule well-formedness (Phase 864) ───────────────────────────
      //
      // Three refusals, and each is a relation BETWEEN slots rather than a
      // shape, which is why none of them is expressible in the IDL and all
      // three live in the policy decoder beside the DateRange `from <= to`
      // check above.
      //
      // (1) A rule with every slot absent. A rule that constrains nothing is a
      // defect and not a no-op: it decodes, validates and renders while
      // declaring nothing, so the author believes a constraint is in force and
      // the field accepts anything. `message` alone does not rescue it — the
      // message is the prose shown when some OTHER slot is unmet, so a
      // message-only rule is precisely the help-text failure this phase exists
      // to fix, wearing the new vocabulary's clothes.
      { Id = "reject-fieldrule-empty"
        Json =
          """{"id":"f1","kind":{"$type":"Form","fields":[{"id":"email","kind":{"$type":"Text"},"label":"Work email","required":true,"rule":{"message":"Must be a valid email"}}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].rule"
        IsOp = false
        Description = "FieldRule declaring no constraint — a message alone is not a rule (Phase 864)" }

      // (2) An inverted length pair. The DateRange ordered-pair rule above,
      // applied to a length bound: `minLength` over `maxLength` admits no value
      // at all, so the field can never be submitted and the form is dead on
      // arrival. Same didactic posture — the message names the two numbers and
      // says what the inversion costs.
      { Id = "reject-fieldrule-length-unordered"
        Json =
          """{"id":"f1","kind":{"$type":"Form","fields":[{"id":"username","kind":{"$type":"Text"},"label":"Username","required":true,"rule":{"minLength":24,"maxLength":3}}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].rule"
        IsOp = false
        Description = "FieldRule minLength above maxLength — the ordered-pair rule on a length pair (Phase 864)" }

      // (3) The near miss. Rule 2's tolerance of unknown keys is right for a
      // field a future profile may add and wrong for a near miss of one that
      // exists: the tree decodes and renders while the constraint does nothing,
      // and silence is worse here than anywhere else in the vocabulary, because
      // the failure this phase exists to fix is authors putting the rule
      // somewhere a host cannot act on. `validation` / `constraints` /
      // `validate` are refused by name and pointed at `rule`.
      { Id = "reject-formfield-near-miss-validation"
        Json =
          """{"id":"f1","kind":{"$type":"Form","fields":[{"id":"email","kind":{"$type":"Text"},"label":"Work email","required":true,"validation":{"format":"email"}}],"onSubmit":{"$type":"Dispatch"},"submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].validation"
        IsOp = false
        Description = "'validation' near-miss on a FormField — the canonical key is 'rule' (Phase 864)" }

      // ─── Accessibility trait (Phase 955) ─────────────────────────────────
      //
      // Enumerated against the trait's DECLARATION in WIRE_FORMAT §3.1 — one
      // vector per shape the six slots can be malformed in — rather than
      // against any host's current behaviour, which is the whole reason the
      // family exists: two hosts read `label` as a bare string only, and their
      // own fixtures authored that shape, so nothing was red anywhere.
      //
      // The pair that carries the most weight is the last two. §3.1's 2026-08-25
      // ruling makes the trait's `Binding` slots ordinary `Binding` slots, so
      // the §3.6 bare-scalar coercion applies — `"hidden": true` is legal
      // shorthand for `{"$type":"Static","value":true}`. That leniency is about
      // SHAPE and not about TYPE, and the distinction is invisible until
      // something pins it: `"hidden": "yes"` takes the same lenient arm and must
      // still be refused, because a `Binding<bool>` slot's Static parser is
      // `requireBool`. Without this vector a host could implement "any scalar
      // becomes Static" and pass every fixture in the corpus.

      // (1) The closed token set. `liveRegion` is one of exactly three strings;
      // `aria-live`'s real HTML vocabulary is the same three, so a near miss
      // here is an author reaching for a token that does not exist rather than a
      // typo, and UNKNOWN_DU_CASE (which names the legal set) is the didactic
      // refusal rather than a bare WRONG_TYPE.
      { Id = "reject-a11y-liveregion-unknown"
        Json =
          """{"id":"n1","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"accessibility":{"liveRegion":"urgent"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.accessibility.liveRegion"
        IsOp = false
        Description =
          "accessibility.liveRegion outside the closed set — the message names polite | assertive | off (Phase 955)" }

      // (2) The same slot, wrong JSON kind. Distinct from (1) on purpose: a
      // non-string is not a near miss of a token, so it is WRONG_TYPE and not
      // UNKNOWN_DU_CASE, and a host that collapses the two loses the difference
      // between "no such token" and "not a token at all".
      { Id = "reject-a11y-liveregion-nonstring"
        Json =
          """{"id":"n1","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"accessibility":{"liveRegion":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.accessibility.liveRegion"
        IsOp = false
        Description = "accessibility.liveRegion not a JSON string (Phase 955)" }

      // ─── Phase 1472 — `style.direction`, on BOTH decoder arms ─────────
      //
      // The slot reaches a decoder through two independent paths: the node
      // envelope's `style`, and the `UpdateStyle` op's. They are separate arms
      // in every host, so a vector on one proves nothing about the other, and a
      // host that hardened the envelope and left the op lenient would pass a
      // one-armed corpus while accepting a jumbled document over the wire.
      // Each token failure is therefore pinned twice, once per arm.
      //
      // (1) The closed token set, node arm. `direction` is one of exactly three
      // lower-case strings; a near miss is an author reaching for a token that
      // does not exist (`"LTR"`, `"left"`, `"leftToRight"`), so UNKNOWN_DU_CASE
      // — which names the legal set — is the didactic refusal.
      //
      // Refused rather than coerced to the default, and that is the whole
      // point of the vector: a document that meant `rtl` and misspelled it
      // would otherwise render as reordered digits with nothing said anywhere,
      // which is precisely the failure the slot exists to prevent.
      { Id = "reject-style-direction-unknown"
        Json =
          """{"id":"n1","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"style":{"direction":"LTR"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.style.direction"
        IsOp = false
        Description =
          "style.direction outside the closed set — the message names auto | ltr | rtl, and the near miss is the upper-case spelling (Phase 1472)" }

      // (2) The same slot, wrong JSON kind. Distinct from (1) on purpose: a
      // non-string is not a near miss of a token, so it is WRONG_TYPE and not
      // UNKNOWN_DU_CASE, and a host that collapses the two loses the difference
      // between "no such token" and "not a token at all".
      { Id = "reject-style-direction-nonstring"
        Json =
          """{"id":"n1","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"style":{"direction":1}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.style.direction"
        IsOp = false
        Description = "style.direction not a JSON string (Phase 1472)" }

      { Id = "reject-style-appearance-unknown"
        Json =
          """{"id":"n1","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"style":{"appearance":"Glow"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.style.appearance"
        IsOp = false
        Description = "style.appearance outside the closed set Auto | Plain | Subtle | Outline | Solid (Phase 3158)" }

      { Id = "reject-style-surface-nonstring"
        Json =
          """{"id":"n1","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"style":{"surface":42}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.style.surface"
        IsOp = false
        Description = "style.surface not a JSON string (Phase 3158)" }

      // (3) The closed token set, OP arm — the second decoder arm.
      { Id = "reject-op-updatestyle-direction-unknown"
        Json = """{"$type":"UpdateStyle","target":"n1","style":{"direction":"rtl-isolate"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.style.direction"
        IsOp = true
        Description =
          "UpdateStyle style.direction outside the closed set — the op arm's twin of the node vector above (Phase 1472)" }

      // (4) Wrong JSON kind, OP arm.
      { Id = "reject-op-updatestyle-direction-nonstring"
        Json = """{"$type":"UpdateStyle","target":"n1","style":{"direction":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.style.direction"
        IsOp = true
        Description = "UpdateStyle style.direction not a JSON string (Phase 1472)" }

      // ─── Phase 2527 — the two trait ops ───────────────────────────────
      //
      // Each payload decodes through the shared decoder of the envelope slot it
      // writes, so the trait's own refusals are pinned on the op too.
      { Id = "reject-op-updateaccessibility-missing-accessibility"
        Json = """{"$type":"UpdateAccessibility","target":"n1"}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.accessibility"
        IsOp = true
        Description = "UpdateAccessibility without its record: an absent trait is spelled {} (Phase 2527)" }
      { Id = "reject-op-updateaccessibility-nonobject"
        Json = """{"$type":"UpdateAccessibility","accessibility":"Revenue","target":"n1"}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.accessibility"
        IsOp = true
        Description = "UpdateAccessibility accessibility not a JSON object (Phase 2527)" }
      { Id = "reject-op-updateaccessibility-near-miss"
        Json = """{"$type":"UpdateAccessibility","accessibility":{"ariaLabel":"Revenue"},"target":"n1"}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.accessibility.ariaLabel"
        IsOp = true
        Description = "UpdateAccessibility near-miss member, refused as on the envelope (Phase 2527)" }
      { Id = "reject-op-updatetooltip-missing-target"
        Json = """{"$type":"UpdateTooltip","tooltip":"x"}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.target"
        IsOp = true
        Description = "UpdateTooltip without a target (Phase 2527)" }
      { Id = "reject-op-updatetooltip-nontext"
        Json = """{"$type":"UpdateTooltip","target":"n1","tooltip":7}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.tooltip"
        IsOp = true
        Description = "UpdateTooltip tooltip not a TextSource (Phase 2527)" }
      { Id = "reject-op-appendtext-missing-target"
        Json = """{"$type":"AppendText","delta":"hi"}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.target"
        IsOp = true
        Description = "AppendText without a target (Phase 2537)" }
      { Id = "reject-op-appendtext-missing-delta"
        Json = """{"$type":"AppendText","target":"reply-1"}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.delta"
        IsOp = true
        Description = "AppendText without a delta (Phase 2537)" }
      { Id = "reject-op-appendtext-nonstring-delta"
        Json = """{"$type":"AppendText","delta":42,"target":"reply-1"}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.delta"
        IsOp = true
        Description = "AppendText delta not a string (Phase 2537)" }

      // ─── Phase 2291 — `PatchStyle`, the field-level style edit ────────
      //
      // The op's payload decodes through the same per-field token decoders as
      // `UpdateStyle`'s, so the closed-set and wrong-kind vectors are pinned on
      // this arm too (a host that wired the patch to a lenient decoder would
      // otherwise pass). The one rule of its own is the empty delta: a patch
      // that names no field is not an edit, and is refused at the record, the
      // `reject-fieldrule-empty` precedent.
      { Id = "reject-op-patchstyle-empty"
        Json = """{"$type":"PatchStyle","style":{},"target":"n1"}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.style"
        IsOp = true
        Description = "PatchStyle naming no style field — an empty patch is not an edit (Phase 2291)" }
      { Id = "reject-op-patchstyle-tone-unknown"
        Json = """{"$type":"PatchStyle","style":{"tone":"Neon"},"target":"n1"}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.style.tone"
        IsOp = true
        Description = "PatchStyle style.tone outside the closed set (Phase 2291)" }
      { Id = "reject-op-patchstyle-direction-nonstring"
        Json = """{"$type":"PatchStyle","style":{"direction":true},"target":"n1"}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.style.direction"
        IsOp = true
        Description = "PatchStyle style.direction not a JSON string (Phase 2291)" }
      { Id = "reject-op-patchstyle-missing-style"
        Json = """{"$type":"PatchStyle","target":"n1"}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.style"
        IsOp = true
        Description = "PatchStyle missing style (Phase 2291)" }

      { Id = "reject-op-patchstyle-appearance-unknown"
        Json = """{"$type":"PatchStyle","style":{"appearance":"Glow"},"target":"n1"}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.style.appearance"
        IsOp = true
        Description = "PatchStyle style.appearance outside the closed set (Phase 3158)" }

      { Id = "reject-op-patchstyle-surface-unknown"
        Json = """{"$type":"PatchStyle","style":{"surface":"Floating"},"target":"n1"}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.style.surface"
        IsOp = true
        Description = "PatchStyle style.surface outside the closed set (Phase 3158)" }

      { Id = "reject-op-patchstyle-appearance-nonstring"
        Json = """{"$type":"PatchStyle","style":{"appearance":false},"target":"n1"}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.style.appearance"
        IsOp = true
        Description = "PatchStyle style.appearance not a JSON string (Phase 3158)" }

      // (3) `role` is the OPEN slot — any string decodes, as `AriaRole.Custom`
      // verbatim — so a non-string is the only way to malform it, and pinning
      // that is what stops a host from stringifying a number and inventing a
      // role the author never wrote.
      { Id = "reject-a11y-role-nonstring"
        Json =
          """{"id":"n1","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"accessibility":{"role":42}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.accessibility.role"
        IsOp = false
        Description =
          "accessibility.role not a JSON string — the slot is open to any role NAME, not to any value (Phase 955)" }

      // (4) The NodeId-reference slots. One vector covers the class: `labelledBy`
      // and `describedBy` are the same decoder at two keys.
      { Id = "reject-a11y-labelledby-nonstring"
        Json =
          """{"id":"n1","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"accessibility":{"labelledBy":["h1"]}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.accessibility.labelledBy"
        IsOp = false
        Description = "accessibility.labelledBy not a NodeId string (Phase 955)" }

      // (5) The trait itself. `accessibility` is an object or absent; a bare
      // string there is the shape an author reaches for when they think the slot
      // IS the label ("accessibility": "Home"), which is why it earns a vector of
      // its own rather than being left to the per-slot cases above.
      { Id = "reject-a11y-not-object"
        Json =
          """{"id":"n1","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"accessibility":"Home"}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.accessibility"
        IsOp = false
        Description = "accessibility is not an object — the trait is a record, not a bare label (Phase 955)" }

      // (6) The lenient-shape / strict-type boundary, per the preamble above.
      { Id = "reject-a11y-hidden-nonbool"
        Json =
          """{"id":"n1","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"accessibility":{"hidden":"yes"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.accessibility.hidden"
        IsOp = false
        Description =
          "accessibility.hidden bare scalar of the wrong type — §3.6 leniency is about SHAPE, not type (Phase 955)" }

      // (7) The SAME boundary at the name slot (Phase 1665). `hidden`'s vector
      // above pinned it at the bool slot only, and the two slots are the trait's
      // two `Binding` positions — so a host that read the §3.6 coercion as
      // "coerce whatever is there" had one of them measured and one of them
      // not. A bare number in `label` is a shape the coercion admits and a type
      // the slot does not, which is exactly the pair the rule separates: the
      // lenient profile turns a bare STRING into `Static`, and turns nothing
      // else into anything.
      //
      // It lands beside the Transform-bound name fixture rather than on its own
      // because the two are one statement about the slot: `label` is an ordinary
      // `Binding<string>`, so it takes every binding case through the scalar
      // path AND it refuses what a `Binding<string>` refuses.
      { Id = "reject-a11y-label-nonstring"
        Json =
          """{"id":"n1","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"accessibility":{"label":42}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.accessibility.label"
        IsOp = false
        Description =
          "accessibility.label bare scalar of the wrong type — the name slot's twin of the hidden vector above; §3.6 leniency is about SHAPE, not type (Phase 1665)" }

      // ─── The `Accessibility` trait's NEAR MISSES (Phase 959) ──────────────
      //
      //  Phase 955's six vectors above pin what happens to a MALFORMED trait.
      //  These four pin what happens to a well-formed trait under the wrong KEY,
      //  which until now was: nothing at all. Rule 2 tolerates unknown keys, so
      //  every one of these decoded silently, and — this being the one trait with
      //  no visible output — an author had no way to discover it in either
      //  direction.
      //
      //  Sixteen names are refused; four vectors sample the three families plus
      //  the evidence, on the Phase 863 precedent (eight names, four fixtures).
      //  Two of the four are MEASURED rather than derived: `live` and `ariaLabel`
      //  are spellings language-tier emissions actually carry (`live` ×6 against
      //  `liveRegion`'s ×12 across 12,722 emissions — a third of every live-region
      //  declaration silently discarded).
      { Id = "reject-nearmiss-a11y-arialabel"
        Json =
          """{"id":"n1","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"accessibility":{"ariaLabel":"Notifications"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.accessibility.ariaLabel"
        IsOp = false
        Description =
          "accessibility 'ariaLabel' — the camelCase JSX prior for the accessible name; MEASURED in the emission corpora, and the whole declaration vanished (Phase 959)" }
      { Id = "reject-nearmiss-a11y-live"
        Json =
          """{"id":"n1","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"accessibility":{"live":"polite"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.accessibility.live"
        IsOp = false
        Description =
          "accessibility 'live' — the sharpest of the set: six measured emissions against liveRegion's twelve, and the HTML idiom it comes from also spells a BOOLEAN, so it is not a safe alias (Phase 959)" }
      { Id = "reject-nearmiss-a11y-aria-hidden"
        Json =
          """{"id":"n1","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"accessibility":{"aria-hidden":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.accessibility.aria-hidden"
        IsOp = false
        Description =
          "accessibility 'aria-hidden' — the ARIA ATTRIBUTE name where the wire wants the slot name 'hidden'; the projection slot two hosts once dropped entirely (Phase 959)" }
      { Id = "reject-nearmiss-a11y-liveregion-case"
        Json =
          """{"id":"n1","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"x"}},"accessibility":{"liveregion":"assertive"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.accessibility.liveregion"
        IsOp = false
        Description =
          "accessibility 'liveregion' — the canonical slot name un-cased to the ARIA attribute spelling; the wire is camelCase (Phase 959)" }

      // ─── The NUMERIC `Binding<'T>` slots (Phase 1064) ─────────────────────
      //
      //  Phase 955/956 closed the SCALAR half of a general defect: five hosts
      //  named a typed `Binding` decoder at every string / bool slot and checked
      //  nothing, so `{"href": 7}` decoded. The fix landed at the mechanism, and
      //  the six a11y vectors above are what pins it. The NUMERIC positions the
      //  reference host types the same way — `decodeBindingFloat` at
      //  `Metric.value` / `Metric.trend` / `LabelValueRow.value` /
      //  `Progress.fraction` / `Drawing.strokeWidth` / `Drawing.opacity` / the
      //  Number + RangedNumber control values, and `decodeBindingInt` at
      //  `Tabs.activeIndex` / `Stepper.activeStep` — had NO fixture at all, so a
      //  host tightening them had nothing to be measured against.
      //
      //  The family below is enumerated against §7's accept sets, not against
      //  any host's current behaviour, and the enumeration is the point:
      //
      //    a FLOAT slot accepts  { JSON number } ∪ { "NaN", "Infinity", "-Infinity" }
      //    an INT   slot accepts { JSON number }                     (§7, truncating)
      //
      //  So "a string at a numeric slot rejects" is FALSE at a float slot and
      //  TRUE at an int slot, and a vector written the naive way would have
      //  contradicted the three §5/§7 sentinel ACCEPT fixtures Phase 1063 landed
      //  (`drawing-nonfinite-sentinels`, `spark-nonfinite-sentinel`,
      //  `metric-nonfinite-sentinel`) on the same corpus days earlier. Each
      //  vector below is therefore a MEMBER OF THE COMPLEMENT of one of those two
      //  sets — the wrong JSON kind, a string outside the sentinel set, a
      //  correctly-spelled sentinel at the slot class that has none, and a
      //  sentinel whose CASE is wrong.
      //
      //  Both `Binding` shapes are covered on purpose: the `Static` envelope and
      //  the §3.6 bare scalar reach the slot's parser by different arms, and a
      //  host that types one and not the other passes half a family.

      // (1) FLOAT — a string outside the sentinel set, behind the `Static`
      // envelope. The plainest statement of the boundary §7 draws: the accept
      // set is three named tokens, not "strings that might parse".
      { Id = "reject-binding-float-string"
        Json =
          """{"id":"n1","kind":{"$type":"Metric","format":{"$type":"None"},"label":{"$type":"Literal","text":"L"},"value":{"$type":"Static","value":"lots"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.value"
        IsOp = false
        Description =
          "Binding<float> Static payload is a non-sentinel string — §7's float accept set is JSON number plus exactly \"NaN\" / \"Infinity\" / \"-Infinity\" (Phase 1064)" }

      // (2) FLOAT — a sentinel spelled in the wrong CASE, arriving through the
      // §3.6 bare-scalar arm. The sharpest vector in the family: it is one
      // `ToLowerInvariant` away from a fixture that must ACCEPT, so a host that
      // case-folds the sentinel comparison passes (1) and fails here. It also
      // proves the bare-scalar coercion routes through the slot's own parser
      // rather than round-tripping the scalar untouched.
      { Id = "reject-binding-float-sentinel-case"
        Json = """{"id":"n1","kind":{"$type":"Progress","fraction":"nan"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fraction"
        IsOp = false
        Description =
          "Binding<float> bare scalar is a MIS-CASED sentinel (\"nan\") — §7's three tokens are exact, and a case-folding host would accept a document no encoder emits (Phase 1064)" }

      // (3) FLOAT — the wrong JSON kind entirely. A bool is not coercible to a
      // number under any rule in §7, and it is the value a host's untyped
      // pass-through would carry straight into a numeric render slot.
      { Id = "reject-binding-float-bool"
        Json =
          """{"id":"n1","kind":{"$type":"Metric","format":{"$type":"None"},"label":{"$type":"Literal","text":"L"},"trend":{"$type":"Static","value":true},"value":{"$type":"Static","value":1.0}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.trend"
        IsOp = false
        Description =
          "Binding<float> Static payload is a JSON boolean — a second float slot on the same spec, so a host guarding `value` and not `trend` is caught (Phase 1064)" }

      // (4) INT — the wrong JSON kind, at the slot whose §3.6 bare-scalar arm the
      // lenient profile explicitly cites (`activeIndex: 1`). The leniency admits
      // the SHAPE; the slot's `Binding<int>` still governs the value.
      { Id = "reject-binding-int-bool"
        Json =
          """{"id":"n1","kind":{"$type":"Tabs","activeIndex":{"$type":"Static","value":true},"children":[{"id":"m1","kind":{"$type":"Markdown","text":"x"}}]}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.activeIndex"
        IsOp = false
        Description =
          "Binding<int> Static payload is a JSON boolean — §7 gives an integer slot no non-numeric form (Phase 1064)" }

      // (5) INT — a CORRECTLY-spelled non-finite sentinel at an integer slot.
      // The vector that makes the two accept sets distinguishable rather than
      // merely stated: §7 confines the sentinels to a float slot, an integer slot
      // truncates a parsed number and has no representation for NaN at all, and
      // Phase 1063's published schema widened only the float slot for exactly
      // this reason. A host that implements "accept the three tokens wherever a
      // number is expected" passes every fixture in the corpus except this one.
      { Id = "reject-binding-int-sentinel-string"
        Json =
          """{"id":"n1","kind":{"$type":"Stepper","activeStep":{"$type":"Static","value":"NaN"},"children":[{"id":"m1","kind":{"$type":"Markdown","text":"x"}}]}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.activeStep"
        IsOp = false
        Description =
          "Binding<int> Static payload is a §7 non-finite sentinel — the sentinels are FLOAT-slot only; an integer slot has no non-finite form (Phase 1064)" }

      // (6) and (7) — the SEQUENCE twins, Phase 1099. A typed float sequence
      // types its ELEMENTS, not merely the binding around them, so a host that
      // routes elements through a looser reader than its scalar slots passes
      // every vector above and fails these.
      //
      // ADOPTED HERE BY PHASE 1490, because they were authored straight into the
      // corpus and never declared on this side — the class the LIMIT_EXCEEDED
      // note below records for fuaran#1094, recurring. Every `--emit-corpus`
      // rewrites the payload directories wholesale, so both files were deleted
      // by the first regen after they landed; this phase's regen was that one.
      // Declared here they are regenerated like every other reject fixture, and
      // the manifest entries they carried at HEAD are reproduced exactly.
      { Id = "reject-binding-floatseq-sentinel-case"
        Json = """{"id":"n1","kind":{"$type":"Sparkline","source":{"$type":"Static","value":[1,"nan",3]}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.source"
        IsOp = false
        Description =
          "Binding<float seq> ELEMENT is a MIS-CASED sentinel (\"nan\") — the sequence twin of reject-binding-float-sentinel-case: §7's three tokens are exact at an element too, so a host that routes elements through a looser reader than its scalar slots is caught (Phase 1099)" }
      { Id = "reject-spark-element-nonnumeric"
        Json = """{"id":"s","kind":{"$type":"Sparkline","source":{"$type":"Static","value":[1,"lots",3]}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.source"
        IsOp = false
        Description =
          "A Sparkline series element of \"lots\" — a typed float SEQUENCE slot types its ELEMENTS, not just the binding. spark-nonfinite-sentinel proves the §7 sentinels are accepted, which an entirely untyped slot also does by never reading an element, so this is the vector that separates the two (Phase 1099)" }

      // ─── LIMIT_EXCEEDED — the §21 shape bounds ───────────────────────
      //
      // Each bound is pinned from BOTH sides: these are the PAST-the-bound
      // halves, and their at-the-bound twins are `Fixtures.storedNodes`
      // (`limit-node-depth-at-max`) and `reject-limit-json-depth-at-max`
      // below — a guard that only ever refuses is indistinguishable from a
      // decoder that refuses everything.
      //
      // Payloads are BUILT (`Fixtures.boxChain` / `Fixtures.batchChain`), not
      // stored: they were authored straight into the corpus until fuaran#1094,
      // and every `--emit-corpus` then deleted them, because the emitter
      // rewrites the payload directories wholesale. Declared here they are
      // regenerated like every other reject fixture.
      { Id = "reject-limit-node-depth"
        Json = Fixtures.boxChain (Fuaran.UI.WireLimits.MaxDepth + 1)
        ExpectedCode = DecodeErrorCode.LIMIT_EXCEEDED
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§21 max node depth — one level past the limit (25). Refused with LIMIT_EXCEEDED, never INVALID_JSON (rule 2) and never a throw (rule 3)" }
      { Id = "reject-limit-op-depth"
        Json = Fixtures.batchChain Fuaran.UI.WireLimits.MaxDepth
        ExpectedCode = DecodeErrorCode.LIMIT_EXCEEDED
        ExpectedPath = "$"
        IsOp = true
        Description =
          "§21.5 the op axis — 25 nested TreeOp.Batch. Counted separately from the node axis; the syntactic bound only LOOKS like cover for it" }
      { Id = "reject-limit-tree-item-depth"
        Json = Fixtures.treeItemChain (Fuaran.UI.WireLimits.MaxDepth + 1)
        ExpectedCode = DecodeErrorCode.LIMIT_EXCEEDED
        ExpectedPath =
          "$.kind.items[0].children[0].children[0].children[0].children[0].children[0].children[0].children[0].children[0].children[0].children[0].children[0].children[0].children[0].children[0].children[0].children[0].children[0].children[0].children[0].children[0].children[0].children[0].children[0]"
        IsOp = false
        Description =
          "§21.5 the tree-item axis — 25 nested TreeItem rows inside ONE node. Counted separately from the node axis, which cannot see it at all (the whole hierarchy is one node) and from the syntactic bound, which at ~50 levels is nowhere near reached. The `TreeOp.Batch` lesson on a third axis" }
      { Id = "reject-limit-shape-group-depth"
        Json = Fixtures.shapeGroupChain (Fuaran.UI.WireLimits.MaxDepth + 1)
        ExpectedCode = DecodeErrorCode.LIMIT_EXCEEDED
        ExpectedPath =
          "$.kind.shapes[0]"
          + String.replicate Fuaran.UI.WireLimits.MaxDepth ".children[0]"
        IsOp = false
        Description =
          "§21.5 / §21.12 the shape-group axis — 25 nested Shape.Group levels inside ONE Drawing node (MaxDepth = 24); its at-the-bound twin is `limit-shape-group-depth-at-max`" }
      { Id = "reject-limit-binding-depth"
        Json = Fixtures.bindingLocalChain (Fuaran.UI.WireLimits.MaxDepth + 1)
        ExpectedCode = DecodeErrorCode.LIMIT_EXCEEDED
        ExpectedPath =
          "$.kind.fields[0].kind.value"
          + String.replicate Fuaran.UI.WireLimits.MaxDepth ".initialFrom"
        IsOp = false
        Description =
          "§21.5 / §21.12 the binding-nesting axis — 25 nested Binding.Local levels (MaxDepth = 24); its at-the-bound twin is `limit-binding-depth-at-max`" }
      // Fuaran-UI Phase 1666 — §21.9, and the FIRST §21 bound on a scalar VALUE
      // rather than on the shape of the document. The other bounds are breached
      // by an input that is itself large; this one is breached by four digits,
      // because the rows are NAMED rather than carried and the renderer expands
      // them. Two vectors are needed and only one lives here: the at-the-bound
      // accept half is `limit-skeleton-rows-at-max` in `Fixtures.storedNodes`.
      //
      // The value is deliberately the 32-BIT MAXIMUM and not `MaxSkeletonRows +
      // 1`, because it is the one value that separates §7.1 from §21.9. §7.1
      // says a typed integer slot holds it (it is finite, fraction-free and in
      // range), so a host answering `WRONG_TYPE` here has read the bound as a
      // narrowing of the slot's TYPE — which would also have it refuse
      // `limit-skeleton-rows-at-max`, breaching rule 1 in the other direction.
      { Id = "reject-limit-skeleton-rows"
        Json = """{"id":"s","kind":{"$type":"Skeleton","rows":2147483647}}"""
        ExpectedCode = DecodeErrorCode.LIMIT_EXCEEDED
        ExpectedPath = "$.kind.rows"
        IsOp = false
        Description =
          "§21.9 max skeleton rows — a 32-bit-VALID value past the bound. LIMIT_EXCEEDED and never WRONG_TYPE: §7.1 decides the slot's type first and admits this value, so the refusal is about the work the document names and not about what the slot can hold" }
      { Id = "reject-limit-json-depth"
        Json =
          String.replicate (Fuaran.UI.WireLimits.MaxJsonDepth + 1) "["
          + String.replicate (Fuaran.UI.WireLimits.MaxJsonDepth + 1) "]"
        ExpectedCode = DecodeErrorCode.LIMIT_EXCEEDED
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§21 max JSON depth — 257 levels of bare array nesting, ONE past the limit. Well-formed and merely too deep, so LIMIT_EXCEEDED rather than INVALID_JSON (rule 2). Pins the boundary exactly; its at-the-limit twin below pins the other side" }
      // ─── Fuaran-UI Phase 1662 — §21.8 on the PIPELINE surface ────────
      //
      // `MaxExprNodes` bounded `Binding.Expr` alone until now, and §21.8 SAID
      // so — which is what made it bypassable: a `derive`'s expression and a
      // `filter`'s predicate reach the same evaluator, carried no ceiling on
      // any host, and are one wrapper away from any expression an `Expr`
      // refuses. All five hosts accepted the third vector below before this
      // phase; all five refuse it now.
      //
      // Three vectors and not one, because they fail through three different
      // arms. `derive` and `filter` are separate branches of the step decoder
      // on every host, so a host that bounded one and left the other open
      // would pass a one-armed corpus while leaving the bypass wide; and the
      // bypass vector is `param`-leafed, so it is exactly the expression
      // `Binding.Expr` refuses rather than a merely oversized pipeline
      // expression — the vector that says the HOLE is closed, not just that a
      // bound exists.
      //
      // Their at-the-bound twin is `Fixtures.storedNodes`'
      // `limit-expr-nodes-pipeline-at-max`, per the pin-from-both-sides rule
      // above.
      { Id = "reject-limit-expr-nodes-derive"
        Json =
          Fixtures.pipelineExprNode
              "x"
              "derive"
              Fixtures.pipelineExprColLeaf
              false
              (Fuaran.UI.WireLimits.MaxExprNodes + 1)
        ExpectedCode = DecodeErrorCode.LIMIT_EXCEEDED
        ExpectedPath = "$.kind.source.pipeline[0].expr"
        IsOp = false
        Description =
          "§21.8 max expression nodes — a `derive` step's expression ONE node past the limit (513). LIMIT_EXCEEDED at the path of the offending `expr` member, so an author is told which STEP to come back under; refused at decode rather than left to be a budget each host's evaluator discovers differently (Fuaran-UI Phase 1662)" }
      { Id = "reject-limit-expr-nodes-filter"
        Json =
          Fixtures.pipelineExprNode
              "x"
              "filter"
              Fixtures.pipelineExprColLeaf
              false
              (Fuaran.UI.WireLimits.MaxExprNodes + 1)
        ExpectedCode = DecodeErrorCode.LIMIT_EXCEEDED
        ExpectedPath = "$.kind.source.pipeline[0].pred"
        IsOp = false
        Description =
          "§21.8 max expression nodes — a `filter` step's PREDICATE one node past the limit (513). The second arm: `filter` and `derive` are separate branches of the step decoder on every host, so a host that bounded one and left the other open would pass a corpus carrying only the `derive` vector (Fuaran-UI Phase 1662)" }
      { Id = "reject-limit-expr-nodes-transform-bypass"
        Json =
          Fixtures.pipelineExprNode
              "x"
              "derive"
              Fixtures.pipelineExprParamLeaf
              true
              (Fuaran.UI.WireLimits.MaxExprNodes + 1)
        ExpectedCode = DecodeErrorCode.LIMIT_EXCEEDED
        ExpectedPath = "$.kind.source.pipeline[0].expr"
        IsOp = false
        Description =
          "§21.8 — THE BYPASS that motivated Phase 1662, recorded as a reject. The expression is `param`-leafed and its params are bound, so it is exactly what a `Binding.Expr` would carry and exactly what `Binding.Expr` refuses at 513 nodes; wrapping it in a Transform `derive` step escaped the bound on all five hosts until now. Refusing it is what makes §21.8 a bound on EVERY expression a decoded document can name rather than on one binding case" }
      // ─── Phase 1473 — the print-break flags, on BOTH decoder arms ─────
      //
      // The four declarations reach a decoder through two INDEPENDENT arms —
      // `Box`'s spec and `DataGrid`'s — and those are separate branches in
      // every host, so a vector on one proves nothing about the other. A host
      // that hardened the container arm and left the grid arm lenient would
      // pass a one-armed corpus while coercing a wrong-typed flag on the very
      // kind whose rows the flag is about. Both arms are therefore pinned, and
      // both flags on each arm, because each is read by its own `requireBool`
      // call and one of the four could be written to coerce without the other
      // three noticing.
      //
      // WRONG_TYPE and not UNKNOWN_DU_CASE: these are booleans, not tokens, so
      // a non-boolean is not a near miss of anything — there is no legal set to
      // name back at the author.
      //
      // Refused rather than coerced, and that is the whole point of the
      // vectors. `"true"` is the shape a stringly-typed emitter produces, and a
      // decoder that read it as `true` — or, worse, silently as the `false`
      // default — would leave the document's declaration and the rendering
      // disagreeing with nothing said anywhere. Under rule 1 the omit-at-false
      // convention makes ABSENT the only spelling of "not declared"; a present
      // key of the wrong kind is a defect, not a default.
      { Id = "reject-wrongtype-box-keep-together"
        Json =
          """{"id":"x","kind":{"$type":"Box","children":[],"keepTogether":"true","layout":{"$type":"Auto"},"role":"Group"},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.keepTogether"
        IsOp = false
        Description =
          "Box keepTogether is the STRING \"true\", not a boolean — the container arm of the print-break pair. Refused, never coerced: absence is the only spelling of \"not declared\" (Phase 1473)" }
      { Id = "reject-wrongtype-box-break-before"
        Json =
          """{"id":"x","kind":{"$type":"Box","breakBefore":1,"children":[],"layout":{"$type":"Auto"},"role":"Group"},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.breakBefore"
        IsOp = false
        Description =
          "Box breakBefore is the NUMBER 1, not a boolean — the truthy-integer spelling a JSON emitter reaches for, refused for the same reason as its sibling (Phase 1473)" }
      { Id = "reject-wrongtype-grid-keep-rows-together"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[],"keepRowsTogether":"yes","source":{"$type":"Static","value":[]}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.keepRowsTogether"
        IsOp = false
        Description =
          "DataGrid keepRowsTogether is a string — the GRID arm of the print-break pair, a decoder branch of its own that a container-arm vector says nothing about (Phase 1473)" }
      { Id = "reject-wrongtype-grid-repeat-header"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[],"repeatHeader":{},"source":{"$type":"Static","value":[]}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.repeatHeader"
        IsOp = false
        Description =
          "DataGrid repeatHeader is an object, not a boolean — the fourth flag, read by its own call and so pinned on its own (Phase 1473)" }
      // ─── Phase 1125 — the export flag, on BOTH decoder arms ───────────
      //
      // Two vectors and not one, for the reason the print-break block above
      // records at four: `exportable` is read by the GENERATED grid decoder and,
      // independently, by the policy decoder's own `decodeGridSpec`. Those are
      // separate branches, so a vector that only ever reaches one of them proves
      // nothing about the other — and it is the policy arm a constrained host
      // actually runs.
      //
      // WRONG_TYPE and not UNKNOWN_DU_CASE: a boolean is not a token, so a
      // non-boolean is a near miss of nothing and there is no legal set to name
      // back at the author.
      //
      // Refused rather than coerced, and here the coercion would be worse than
      // usual. Read as the `false` default, a wrong-typed `exportable` silently
      // withdraws an affordance the document declared and the reader is simply
      // never offered their data; read as `true`, a document that said nothing
      // about export grows a control that puts a file on the reader's disk.
      // Under rule 1 the omit-at-false convention makes ABSENT the only spelling
      // of "not declared", so a present key of the wrong kind is a defect and
      // never a default.
      { Id = "reject-wrongtype-grid-exportable"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[],"exportable":"true","source":{"$type":"Static","value":[]}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.exportable"
        IsOp = false
        Description =
          "DataGrid exportable is the STRING \"true\", not a boolean — the shape a stringly-typed emitter produces. Refused, never coerced: coerced to false it would silently withdraw a declared affordance, coerced to true it would grow one the document never asked for (Phase 1125)" }
      { Id = "reject-wrongtype-grid-exportable-number"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[],"exportable":1,"source":{"$type":"Static","value":[]}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.exportable"
        IsOp = false
        Description =
          "DataGrid exportable is the NUMBER 1 — the truthy-integer spelling, pinned separately because a decoder can reject one non-boolean shape and accept another (Phase 1125)" }
      // Phase 2768 — the chart's `exportable` is the grid's member, refused on the
      // same terms: absent is the only spelling of "not declared".
      { Id = "reject-wrongtype-chart-exportable"
        Json =
          """{"id":"x","kind":{"$type":"Chart","exportable":"true","kind":"Bar","source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.exportable"
        IsOp = false
        Description =
          "Chart exportable is the STRING \"true\", not a boolean. Refused, never coerced, exactly as the grid's member is (Phase 2768)" }
      // Phase 3126 (D90) — a chart's stated series, and a dash.
      { Id = "reject-wrongtype-chart-series"
        Json =
          """{"id":"x","kind":{"$type":"Chart","kind":"Bar","series":"v","source":{"$type":"Static","value":[]},"xField":"q","yFields":[]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.series"
        IsOp = false
        Description =
          "Chart series is a STRING, the name of a column, not a list of series. One series is still a list of one (Phase 3126)" }
      { Id = "reject-chart-series-missing-field"
        Json =
          """{"id":"x","kind":{"$type":"Chart","kind":"Bar","series":[{"kind":"Line"}],"source":{"$type":"Static","value":[]},"xField":"q","yFields":[]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.series[0].field"
        IsOp = false
        Description = "A Chart series with no field: the mark it asks for has no column to draw (Phase 3126)" }
      { Id = "reject-chart-series-unknown-kind"
        Json =
          """{"id":"x","kind":{"$type":"Chart","kind":"Bar","series":[{"field":"v"},{"field":"w","kind":"Scatter"}],"source":{"$type":"Static","value":[]},"xField":"q","yFields":[]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.series[1].kind"
        IsOp = false
        Description = "A Chart series drawn as a Scatter, which is a chart's kind and no series' (Phase 3126)" }
      { Id = "reject-drawing-strokedash-string"
        Json =
          """{"id":"x","kind":{"$type":"Drawing","shapes":[{"$type":"Line","style":{"strokeDash":"4 2"},"x1":0,"x2":1,"y1":0,"y2":1}],"style":{},"viewBox":{"height":1,"minX":0,"minY":0,"width":1}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.shapes[0].style.strokeDash"
        IsOp = false
        Description = "A DrawStyle strokeDash in SVG's own spelling, a STRING, not a list of lengths (Phase 3126)" }
      // Phase 3127 (D91) — a chart's scales, its curve and a donut's hole.
      { Id = "reject-chart-yscale-string"
        Json =
          """{"id":"x","kind":{"$type":"Chart","kind":"Line","source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"],"yScale":"Log10"},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.yScale"
        IsOp = false
        Description =
          "A Chart yScale spelled as a bare STRING. SymLog has a member of its own, so every scale is a tagged object (Phase 3127)" }
      { Id = "reject-chart-yscale-unknown-case"
        Json =
          """{"id":"x","kind":{"$type":"Chart","kind":"Line","source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"],"yScale":{"$type":"Log2"}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.yScale.$type"
        IsOp = false
        Description = "A Chart yScale no axis has: a logarithm is to base ten (Phase 3127)" }
      { Id = "reject-chart-symlog-missing-threshold"
        Json =
          """{"id":"x","kind":{"$type":"Chart","kind":"Line","source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"],"yScale":{"$type":"SymLog"}},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.yScale.linearThreshold"
        IsOp = false
        Description = "A SymLog with no linearThreshold, which is the part of the axis it draws to scale (Phase 3127)" }
      { Id = "reject-chart-curve-unknown"
        Json =
          """{"id":"x","kind":{"$type":"Chart","curve":"Bezier","kind":"Line","source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.curve"
        IsOp = false
        Description = "A Chart curve no line has (Phase 3127)" }
      { Id = "reject-chart-innerradius-string"
        Json =
          """{"id":"x","kind":{"$type":"Chart","innerRadius":"60%","kind":"Donut","source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.innerRadius"
        IsOp = false
        Description = "A Donut innerRadius written as a percentage, not as a share of the radius (Phase 3127)" }
      // Phase 3128 (D92) — the keys a chart's window and selection are held under.
      { Id = "reject-chart-viewportstatekey-window"
        Json =
          """{"id":"x","kind":{"$type":"Chart","kind":"Line","source":{"$type":"Static","value":[]},"viewportStateKey":{"from":1,"to":2},"xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.viewportStateKey"
        IsOp = false
        Description =
          "A Chart viewportStateKey holding a window rather than the name of the State key that holds one (Phase 3128)" }
      { Id = "reject-chart-shownavigator-string"
        Json =
          """{"id":"x","kind":{"$type":"Chart","kind":"Line","showNavigator":"true","source":{"$type":"Static","value":[]},"viewportStateKey":"w","xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.showNavigator"
        IsOp = false
        Description = "A Chart showNavigator spelled as a STRING (Phase 3128)" }
      // Phase 3129 (D94) — the values a reader drags, and the scales a handle reads them by.
      { Id = "reject-chart-handles-object"
        Json =
          """{"id":"x","kind":{"$type":"Chart","handles":{"label":"T","moves":{"$type":"ReferenceLine","max":9,"min":0,"value":4},"stateKey":"t"},"kind":"Line","source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.handles"
        IsOp = false
        Description = "A Chart handles written as one handle, not a list of them (Phase 3129)" }
      { Id = "reject-chart-handle-move-unknown"
        Json =
          """{"id":"x","kind":{"$type":"Chart","handles":[{"label":"T","moves":{"$type":"RangeBand","max":9,"min":0},"stateKey":"t"}],"kind":"Line","source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.handles[0].moves.$type"
        IsOp = false
        Description = "A chart handle that moves something no handle does (Phase 3129)" }
      { Id = "reject-chart-handle-missing-ends"
        Json =
          """{"id":"x","kind":{"$type":"Chart","handles":[{"label":"T","moves":{"$type":"ReferenceLine","min":0,"value":4},"stateKey":"t"}],"kind":"Line","source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.handles[0].moves.max"
        IsOp = false
        Description = "A chart handle with one end: the axis would follow the drag (Phase 3129)" }
      { Id = "reject-chart-handle-missing-state-key"
        Json =
          """{"id":"x","kind":{"$type":"Chart","handles":[{"label":"T","moves":{"$type":"ReferenceLine","max":9,"min":0,"value":4}}],"kind":"Line","source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.handles[0].stateKey"
        IsOp = false
        Description = "A chart handle with nowhere to hold its value (Phase 3129)" }
      { Id = "reject-chart-handle-date-invalid"
        Json =
          """{"id":"x","kind":{"$type":"Chart","handles":[{"label":"T","moves":{"$type":"EventMarker","at":"soon","max":"2026-03-01","min":"2026-01-01"},"stateKey":"t"}],"kind":"Line","source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.handles[0].moves.at"
        IsOp = false
        Description = "A chart handle at a date that is none (Phase 3129)" }
      { Id = "reject-chart-handle-step-string"
        Json =
          """{"id":"x","kind":{"$type":"Chart","handles":[{"label":"T","moves":{"$type":"Point","max":9,"min":0,"series":"v","x":"Mon"},"stateKey":"t","step":"1"}],"kind":"Line","source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.handles[0].step"
        IsOp = false
        Description = "A chart handle's step spelled as a STRING (Phase 3129)" }
      { Id = "reject-drawing-scale-kind-unknown"
        Json =
          """{"id":"d","kind":{"$type":"Drawing","handles":[{"id":"a","label":"A","yScale":{"kind":{"$type":"Sqrt"},"placeFrom":90,"placeTo":10,"valueFrom":0,"valueTo":5},"yStateKey":"a"}],"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.handles[0].yScale.kind.$type"
        IsOp = false
        Description = "A drawing handle's scale of a kind there is not (Phase 3129)" }
      { Id = "reject-drawing-scale-missing-value"
        Json =
          """{"id":"d","kind":{"$type":"Drawing","handles":[{"id":"a","label":"A","yScale":{"kind":{"$type":"Linear"},"placeFrom":90,"placeTo":10,"valueFrom":0},"yStateKey":"a"}],"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.handles[0].yScale.valueTo"
        IsOp = false
        Description = "A drawing handle's scale with a value at one place only (Phase 3129)" }
      { Id = "reject-drawing-scale-symlog-missing-threshold"
        Json =
          """{"id":"d","kind":{"$type":"Drawing","handles":[{"id":"a","label":"A","yScale":{"kind":{"$type":"SymLog"},"placeFrom":90,"placeTo":10,"valueFrom":0,"valueTo":5},"yStateKey":"a"}],"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.handles[0].yScale.kind.linearThreshold"
        IsOp = false
        Description = "A SymLog drawing scale with no linearThreshold (Phase 3129)" }
      // Phase 3130 (D95) — the four kinds: a name no host has, and their members' shapes.
      { Id = "reject-chart-kind-unknown"
        Json =
          """{"id":"x","kind":{"$type":"Chart","kind":"BoxAndWhisker","source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.kind"
        IsOp = false
        Description =
          "A Chart kind this version does not have, which a reader names rather than drawing something else (Phase 3130)" }
      { Id = "reject-chart-kind-lower-case"
        Json =
          """{"id":"x","kind":{"$type":"Chart","kind":"boxPlot","source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.kind"
        IsOp = false
        Description = "A Chart kind spelled with the wrong first letter (Phase 3130)" }
      { Id = "reject-chart-outlierfield-list"
        Json =
          """{"id":"x","kind":{"$type":"Chart","kind":"BoxPlot","outlierField":["o"],"source":{"$type":"Static","value":[]},"xField":"q","yFields":["a","b","c","d","e"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.outlierField"
        IsOp = false
        Description =
          "A BoxPlot outlierField written as a list of values, not as the column that holds one a row (Phase 3130)" }
      { Id = "reject-chart-groupfield-list"
        Json =
          """{"id":"x","kind":{"$type":"Chart","groupField":["division","range"],"kind":"Treemap","source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.groupField"
        IsOp = false
        Description = "A Treemap groupField of two columns: a treemap has one level of grouping (Phase 3130)" }
      // Phase 3131 (D96) — a map's outlines: numbers, in rings.
      { Id = "reject-chart-region-outline-path"
        Json =
          """{"id":"x","kind":{"$type":"Chart","kind":"Choropleth","regions":[{"key":"N","outline":"M0 0L1 0L1 1Z"}],"source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.regions[0].outline"
        IsOp = false
        Description = "A map region outlined by an SVG path, not by rings of numbers (Phase 3131)" }
      { Id = "reject-chart-region-outline-ring-number"
        Json =
          """{"id":"x","kind":{"$type":"Chart","kind":"Choropleth","regions":[{"key":"N","outline":[[0,0,1,0,1,1],0]}],"source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.regions[0].outline[1]"
        IsOp = false
        Description = "A map region with a number where a ring stands (Phase 3131)" }
      { Id = "reject-chart-region-outline-text"
        Json =
          """{"id":"x","kind":{"$type":"Chart","kind":"Choropleth","regions":[{"key":"N","outline":[[0,0,1,0,1,"1"]]}],"source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.regions[0].outline[0][5]"
        IsOp = false
        Description = "A map region with a coordinate written as text (Phase 3131)" }
      { Id = "reject-chart-region-no-key"
        Json =
          """{"id":"x","kind":{"$type":"Chart","kind":"Choropleth","regions":[{"outline":[[0,0,1,0,1,1]]}],"source":{"$type":"Static","value":[]},"xField":"q","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.regions[0].key"
        IsOp = false
        Description = "A map region with no key for a row to name (Phase 3131)" }
      // Phase 2656 (D106) — promoted statistical and comparison chart slots.
      { Id = "reject-chart-funnel-base-unknown"
        Json =
          """{"id":"x","kind":{"$type":"Chart","funnelBase":"Cumulative","kind":"NestedFunnel","source":{"$type":"Static","value":[]},"xField":"s","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.funnelBase"
        IsOp = false
        Description = "A NestedFunnel funnelBase outside Reach | Conversion (Phase 2656)" }
      { Id = "reject-chart-waterfall-step-kind-unknown"
        Json =
          """{"id":"x","kind":{"$type":"Chart","kind":"Waterfall","source":{"$type":"Static","value":[]},"steps":[{"key":"Open","kind":"Balance"}],"xField":"s","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.steps[0].kind"
        IsOp = false
        Description = "A Waterfall step kind outside Start | Delta | Subtotal | Total (Phase 2656)" }
      { Id = "reject-chart-waterfall-step-no-key"
        Json =
          """{"id":"x","kind":{"$type":"Chart","kind":"Waterfall","source":{"$type":"Static","value":[]},"steps":[{"kind":"Start"}],"xField":"s","yFields":["v"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.steps[0].key"
        IsOp = false
        Description = "A Waterfall step entry missing its required key (Phase 2656)" }
      { Id = "reject-chart-inertia-text"
        Json =
          """{"id":"x","kind":{"$type":"Chart","columnField":"c","inertia":[0.6,"25%"],"kind":"CorrespondenceMap","rowField":"r","source":{"$type":"Static","value":[]},"xField":"x","yFields":["y"]},"state":{},"style":{"emphasis":"Normal","tone":"Default","weight":"Standard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.inertia[1]"
        IsOp = false
        Description = "A CorrespondenceMap inertia share written as formatted text rather than a number (Phase 2656)" }
      // ─── Phase 1122 — the timed-advance interval's POSITIVE floor ─────
      //
      // Three vectors, and each pins a different way the slot can be got
      // wrong. `0` is the one that matters: it is what an emitter reaches for
      // to mean "off", and the language ALREADY has a spelling for off — an
      // absent key. Decoding it to a live zero-millisecond timer would be a
      // re-render loop; canonicalising it to `None` would make two document
      // shapes mean one thing and tell the emitter nothing about its
      // misunderstanding. So it is refused, exactly as `Masonry.cols` refuses
      // its own zero and for the same stated reason.
      //
      // WRONG_TYPE and not a code of its own: this is a number outside the
      // slot's value space, the class `Masonry.cols` and `srcSet`'s width
      // floor already occupy, and there is no legal SET to name back at the
      // author — only a bound, which the message carries.
      //
      // The fractional vector is here because `autoAdvanceMs` is an integer
      // slot and a JSON number is not: a decoder that read `1500.5` by
      // truncation would silently disagree with one that rounded, and two
      // hosts disagreeing about a document neither refused is the divergence
      // the corpus exists to prevent.
      { Id = "reject-switch-autoadvance-zero"
        Json =
          """{"id":"x","kind":{"$type":"Switch","autoAdvanceMs":0,"cases":[],"default":{"id":"d","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"d"}}},"stateKey":"slide"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.autoAdvanceMs"
        IsOp = false
        Description =
          "Switch autoAdvanceMs is 0 — refused, never canonicalised to absence. An absent key is already the only spelling of \"does not advance\", so accepting a zero would make two shapes mean one thing and hide the emitter's misreading of the slot (Phase 1122)" }
      { Id = "reject-switch-autoadvance-negative"
        Json =
          """{"id":"x","kind":{"$type":"Switch","autoAdvanceMs":-1000,"cases":[],"default":{"id":"d","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"d"}}},"stateKey":"slide"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.autoAdvanceMs"
        IsOp = false
        Description =
          "Switch autoAdvanceMs is negative — an interval names how long to wait, so a negative one describes a schedule no renderer can realise (Phase 1122)" }
      { Id = "reject-switch-autoadvance-fractional"
        Json =
          """{"id":"x","kind":{"$type":"Switch","autoAdvanceMs":1500.5,"cases":[],"default":{"id":"d","kind":{"$type":"Markdown","text":{"$type":"Literal","text":"d"}}},"stateKey":"slide"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.autoAdvanceMs"
        IsOp = false
        Description =
          "Switch autoAdvanceMs is fractional — the slot is an integer count of milliseconds, and a decoder truncating where another rounded would leave two hosts disagreeing about a document neither refused (Phase 1122)" }
      // ─── Phase 1123 — the transfer pair is a KEY NAME, and only that ──
      //
      // Two vectors, one per side, because the two fields are read by two
      // independent decoder steps and a vector on one proves nothing about the
      // other — the asymmetry the pair exists for (an archive column declares
      // only `transferInKey`) is exactly the shape a single vector would leave
      // untested.
      //
      // A NUMBER is the wrong-shaped value worth pinning rather than an
      // arbitrary one: a state key looks like an identifier, and an emitter that
      // reaches for a column index or an ordinal to name "which list" is
      // reaching for a plausible thing. WRONG_TYPE and not a code of its own —
      // this is a value outside the slot's value space, the class every other
      // key-named slot on this kind already occupies, and there is no legal SET
      // to name back at the author.
      //
      // What is NOT rejected here, and cannot be: a key naming no counterpart.
      // Whether ANY OTHER grid declares the other end is a whole-tree question,
      // and a per-object codec sees one grid — so the dead-pairing case is
      // FUARAN129 at pre-emit rather than a reject vector, which is the same
      // split `pageSize` without `pageStateKey` already carries.
      { Id = "reject-wrongtype-grid-transfer-in-key"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[{"field":"card","format":{"$type":"None"},"kind":{"$type":"Text"},"label":"Card","width":{"$type":"Auto"}}],"rowKeyField":"card","source":{"$type":"State","key":"todo"},"transferInKey":2}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.transferInKey"
        IsOp = false
        Description =
          "DataGrid transferInKey is a number — the slot names the shared State key a transfer travels on, so it is a key name and never an ordinal; a grid identified by position could not be paired with by any other grid (Phase 1123)" }
      { Id = "reject-wrongtype-grid-transfer-out-key"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[{"field":"card","format":{"$type":"None"},"kind":{"$type":"Text"},"label":"Card","width":{"$type":"Auto"}}],"rowKeyField":"card","source":{"$type":"State","key":"todo"},"transferOutKey":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.transferOutKey"
        IsOp = false
        Description =
          "DataGrid transferOutKey is a boolean — the releasing side names a KEY, never declares a flag; there is deliberately no boolean spelling of \"this grid may release rows\", because a release with no key names no counterpart and would be an affordance with nowhere to go (Phase 1123)" }
      // Phase 2750 — the edit record key names a State key, never a flag: a
      // boolean "record my edits" would name nowhere for the record to go (the
      // `exportable` row's rule — a boolean is admissible only for a behaviour
      // that writes no state).
      { Id = "reject-wrongtype-grid-edit-op-key"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[{"field":"qty","format":{"$type":"None"},"kind":{"$type":"Numeric"},"label":"Qty","width":{"$type":"Auto"}}],"editOpKey":true,"editable":true,"rowKeyField":"id","source":{"$type":"State","key":"orders"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.editOpKey"
        IsOp = false
        Description =
          "DataGrid editOpKey is a boolean — the slot names the State key each committed cell edit is written to as its GridEdit record, so it is a key name and never a flag; a flag would name nowhere for the record to go (Phase 2750)" }
      { Id = "reject-wrongtype-clipboard-payload"
        Json =
          """{"id":"x","kind":{"$type":"Button","label":"Copy","onClick":{"$type":"WriteToClipboard","text":42}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.onClick.text"
        IsOp = false
        Description =
          "Action.WriteToClipboard's payload is a TextSource, so it is a string (the Literal shorthand) or a $type-tagged object — never a number. The refusal matters more here than at an ordinary text slot: the slot WIDENED in 1126 from a bare string, and a host that read the widening as \"anything goes\" would put a JSON literal on the reader's clipboard rather than refusing the document (Phase 1126)" }
      // Phase 1536 — `Action.Navigate.target` is a CLOSED two-member enum, and
      // `_blank` is the single most likely wrong guess: it is the HTML token for
      // exactly this concept, and an emitter that has written an anchor before
      // will write it here. It is refused rather than aliased, and the reason is
      // the three tokens beside it in that vocabulary — `_parent` and `_top` are
      // frame-busting gestures a hosted tree must not be able to ask for, and a
      // named frame is an addressing scheme this language does not have.
      // Accepting the two harmless HTML tokens would teach an emitter that the
      // HTML vocabulary is the one in force, and the next guess would be one of
      // the other three.
      { Id = "reject-navigate-target-invalid"
        Json =
          """{"id":"x","kind":{"$type":"Button","label":"Docs","onClick":{"$type":"Navigate","route":"/docs","target":"_blank"}},"style":{"appearance":"Solid","tone":"Brand"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.onClick.target"
        IsOp = false
        Description =
          "Action.Navigate's target is the closed enum Self | Blank, not HTML's target attribute. `_blank` is refused rather than aliased: the vocabulary it comes from also contains `_parent` and `_top`, which are frame-busting gestures a hosted tree must not be able to ask for, so accepting any of it would teach an emitter the wrong vocabulary (Phase 1536)" }
      // Phase 1533 — the `Binding.Now` grain is a CLOSED four-member vocabulary
      // and a strict subset of `RelativeTimeUnit`'s seven. `Week` is the member
      // most likely to be reached for by an emitter that has met `RelativeTime`
      // first, and it is refused: this is a TRUNCATION of a calendar instant,
      // and a week has no truncation five hosts agree on (which weekday starts
      // it). Rejecting rather than clamping to `Day` is the point — a document
      // that asked for a resolution the language does not have must be told so,
      // not rendered at a neighbouring one in silence.
      { Id = "reject-now-grain-invalid"
        Json =
          """{"id":"x","kind":{"$type":"Fact","label":"As of","value":{"$type":"Bound","binding":{"$type":"Now","grain":"Week"}}}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.value.binding.grain"
        IsOp = false
        Description =
          "Binding.Now's grain is Second | Minute | Hour | Day — `Week` is a RelativeTimeUnit member and not a TimeGrain one. The two vocabularies are deliberately different sizes: a grain truncates a calendar instant, and a week, a month and a year have no truncation every host agrees on. A host that accepted this and rendered at day grain would be answering a question the document did not ask (Phase 1533)" }
      // Fuaran-UI Phase 1534 — the two refusals `Binding.Expr` carries, both of
      // which exist because an `Expr` has no ROW.
      //
      // A `col` reference names a column of a frame the case does not have. The
      // remedy is not a spelling correction — it is a different binding
      // (`Transform`, which has a source), and the message says so, because an
      // author who wrote `col` here has picked the wrong case rather than
      // mistyped a name. Left admitted, it would decode to an expression whose
      // evaluation could only ever fail, once per render, on every host.
      { Id = "reject-expr-col-reference"
        Json =
          """{"id":"x","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Expr","expr":{"$type":"col","name":"total"}}}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.text.binding.expr"
        IsOp = false
        Description =
          "a `col` reference inside a Binding.Expr — an Expr evaluates against its params alone and has no row for a column name to read, so the reference can never resolve. The remedy is a different BINDING, not a different spelling: Binding.Transform supplies the frame `col` reads from. Refused at decode rather than left to fail once per render on every host (Phase 1534)" }
      // The second refusal: a `param` the binding's own `params` list does not
      // bind. Decidable statically HERE where it is not for `Transform`, whose
      // unbound filter params are PRUNED under the deliberate "unset chip ⇒ no
      // constraint" leniency — an `Expr` has no step to prune, so an unbound
      // param is only ever an error. Saying so at decode is what makes it one
      // refusal with a path rather than a per-render evaluator failure.
      { Id = "reject-expr-unbound-param"
        Json =
          """{"id":"x","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Expr","expr":{"$type":"param","name":"quantity"},"params":[{"from":{"$type":"State","key":"form.unitPrice"},"name":"unitPrice"}]}}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.text.binding.expr"
        IsOp = false
        Description =
          "a Binding.Expr whose expression reads `param quantity` while its own `params` binds only `unitPrice`. Unlike Binding.Transform — where an unbound filter param prunes its step, the deliberate unset-chip leniency — an Expr has no step to prune and no rows to fall back on, so the reference has no value it could ever take. Refused at decode, where the missing name can be named (Phase 1534)" }
      // Fuaran-UI Phase 1535 — the two shapes a `SwitchCase` selector can take
      // wrongly. Exactly one of `match` and `when`; the pair follows Phase 818's
      // `value` / `valueFrom` precedent, and for the same reason: the two are
      // siblings in one slot, so the "exactly one" rule is decoder policy that
      // no record shape can express.
      //
      // BOTH is refused rather than resolved by a precedence rule. A precedence
      // rule would have to be specified, agreed on five hosts and remembered by
      // every author — for a document nobody meant to write. Refusing costs an
      // author one deletion and costs a reader nothing.
      { Id = "reject-switch-case-match-and-when"
        Json =
          """{"id":"x","kind":{"$type":"Switch","cases":[{"child":{"id":"c","kind":{"$type":"Markdown","text":"hi"}},"match":"a","when":{"$type":"State","key":"flag"}}],"default":{"id":"d","kind":{"$type":"Markdown","text":"no"}},"stateKey":"view"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.cases[0].when"
        IsOp = false
        Description =
          "a Switch case carrying both `match` and `when` — the two ways of selecting a case, in one case. `match` compares the switch's `on` selector against a literal; `when` evaluates a Binding<bool> and consults no selector at all. Refused rather than resolved by precedence: a precedence rule would need specifying, agreeing on five hosts and remembering, for a document nobody meant to write (Phase 1535)" }
      // NEITHER is the sharper of the two. A case with no condition is not a
      // case that never matches — it is a document whose author meant something
      // the wire cannot say, and there is no rendering that could be right. A
      // host that silently skipped it would render the `default` and report
      // nothing, which is precisely the class of silence H-42 was filed about.
      { Id = "reject-switch-case-neither"
        Json =
          """{"id":"x","kind":{"$type":"Switch","cases":[{"child":{"id":"c","kind":{"$type":"Markdown","text":"hi"}}}],"default":{"id":"d","kind":{"$type":"Markdown","text":"no"}},"stateKey":"view"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.cases[0].match"
        IsOp = false
        Description =
          "a Switch case carrying neither `match` nor `when` — no condition, so no rendering could be right. Refused at decode rather than skipped silently at render: skipping it renders the `default` and reports nothing, which is the exact class of silence this phase's finding was filed about. The message names both fields, so the author is told which two spellings exist (Phase 1535)" }
      // Fuaran-UI Phase 1538 — the two refusals `Binding.Local`'s declarative
      // half carries. Both are WRONG_TYPE on the `SetState` value/valueFrom
      // precedent: the shape is well-formed JSON of a recognised kind, and what
      // is wrong is the COMBINATION.
      //
      // A codec whose case has no total, locale-independent inverse. The `Local`
      // codec is an edit-buffer codec, not a display formatter: whatever it
      // renders it must also parse back from what the reader typed, so a
      // locale-rendered format has nothing to invert. Admitted silently it would
      // give a buffer that formats one way and parses another — the round-trip
      // hole the case was widened to close, reintroduced by the feature meant to
      // close it.
      { Id = "reject-local-codec-no-inverse"
        Json =
          """{"id":"x","kind":{"$type":"Form","fields":[{"id":"amount","kind":{"$type":"Number","value":{"$type":"Local","codec":{"$type":"Currency","isoCode":"GBP"},"commitTo":"order.amount","flushOn":{"$type":"OnBlur"},"format":"<closure>","initialFrom":{"$type":"State","defaultValue":0,"key":"order.amount"},"parse":"<closure>"}},"label":"Amount","required":false}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].kind.value.codec"
        IsOp = false
        Description =
          "a Binding.Local declaring a `Currency` codec. `Binding.Format` carries a LocaleSource because it renders for reading; a Local codec carries none, because whatever it renders it must be able to parse back from the reader's keystrokes — and a currency symbol, a locale decimal mark and a grouping separator are all chosen by the reader's locale, not by the document. `Number` is the one case with a total, locale-independent inverse. Refused at decode rather than left to format one way and parse another (Fuaran-UI Phase 1538)" }
      // Two commit destinations. Not resolved by a precedence rule, because the
      // wire cannot carry the closure at all: a host that honoured `onCommit`
      // and a host that honoured `commitTo` would write to different places from
      // identical bytes, which is the one thing a canonical wire format exists
      // to prevent.
      { Id = "reject-local-oncommit-and-committo"
        Json =
          """{"id":"x","kind":{"$type":"Form","fields":[{"id":"email","kind":{"$type":"Text","value":{"$type":"Local","commitTo":"form.email","flushOn":{"$type":"OnBlur"},"format":"<closure>","initialFrom":{"$type":"Static","value":"a@b.c"},"onCommit":"<closure>","parse":"<closure>"}},"label":"Email","required":false}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].kind.value.commitTo"
        IsOp = false
        Description =
          "a Binding.Local carrying BOTH an `onCommit` closure sentinel and a declared `commitTo` key. The SetState value/valueFrom law, applied to the buffer's flush: exactly one commit destination. A decoding host can honour only the declared one — the closure is `\"<closure>\"` and nothing more — so admitting the pair would make the same bytes commit to two different places depending on who read them (Fuaran-UI Phase 1538)" }
      // ─── Phase 1962 — the single/multi `value` rule ─────────────────────
      //
      // `value` is the SINGLE-select binding. A single-select without one is
      // refused as it always was. (A multi-select carrying one is the lenient
      // side's concern: `lenient-1962-multiselect-value-dropped`.)
      { Id = "reject-1962-select-missing-value"
        Json =
          """{"id":"x","kind":{"$type":"Select","label":"Region","source":{"$type":"Static","value":[{"label":"UK","value":"uk"}]}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.value"
        IsOp = false
        Description =
          "a single-select (`multiple` absent) with no `value`. `value` is the single-select binding and is required there; only a multi-select omits it (WIRE_FORMAT §3.2, Phase 1962)" }
      // ─── Phase 2571 — the two option-group refusals (WIRE_FORMAT §3.6.30) ──
      //
      // Both are relations across the document: neither the IDL's per-field
      // optionality nor the schema can state them, so the decoder does.
      { Id = "reject-2571-select-group-value-twice"
        Json =
          """{"id":"x","kind":{"$type":"Select","groups":[{"label":"Trend","values":["revenue-trend"]},{"label":"Breakdown","values":["region-breakdown","revenue-trend"]}],"label":"Chart","source":{"$type":"Static","value":[{"label":"Revenue","value":"revenue-trend"},{"label":"By region","value":"region-breakdown"}]},"value":{"$type":"Static","value":"revenue-trend"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.groups[1].values[1]"
        IsOp = false
        Description =
          "a Select option group naming a value an earlier group already names. An option belongs to at most one group: drawn twice it would be two entries a reader cannot tell apart, and drawn once the document would not say which group holds it, so no rendering could be the one the author meant (WIRE_FORMAT §3.6.30, Phase 2571)" }
      { Id = "reject-2571-select-group-value-unknown"
        Json =
          """{"id":"x","kind":{"$type":"Select","groups":[{"label":"Trend","values":["revenue-trend","orders-trend"]}],"label":"Chart","source":{"$type":"Static","value":[{"label":"Revenue","value":"revenue-trend"},{"label":"By region","value":"region-breakdown"}]},"value":{"$type":"Static","value":"revenue-trend"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.groups[0].values[1]"
        IsOp = false
        Description =
          "a Select option group naming a value no static option carries. A group gathers the Select's own options and adds none, so a value it cannot find is an author's typo the document would otherwise drop in silence. Over a BOUND source the options are not in the document, and the same miss is reported at render instead (WIRE_FORMAT §3.6.30, Phase 2571)" }
      { Id = "reject-limit-json-depth-at-max"
        Json =
          String.replicate Fuaran.UI.WireLimits.MaxJsonDepth "["
          + String.replicate Fuaran.UI.WireLimits.MaxJsonDepth "]"
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§21 max JSON depth — 256 levels, EXACTLY at the limit. Not a valid node, so it must fail; the point is that it fails on SHAPE and not as a limit breach. Rule 1 in the one form the reject machinery can express for a syntactic bound: a host whose guard sits one level too tight answers LIMIT_EXCEEDED here and fails" }
      // ─── WIRE_FORMAT §20.2 — decode determinism (ratified) ────────
      //
      // Every vector below is a one-character corruption of a fixture the corpus
      // ALREADY certifies as canonical — `nodes/markdown-1.json` or
      // `nodes/skel-1.json` — so each one's "corrected twin decodes" is pinned
      // by an existing round-trip fixture rather than by a near-duplicate added
      // beside it. The twin is named in each description; repairing the named
      // defect reproduces those bytes exactly.
      //
      // None of these inputs can be produced by a conformant ENCODER, which is
      // §20.2's admission test for a row: ratifying them costs no legitimate
      // document.
      { Id = "reject-json-duplicate-key"
        Json = """{"id":"markdown-1","id":"smuggled","kind":{"$type":"Markdown","text":"Updated hourly."}}"""
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§20.2 row 1 — a repeated object member. THE row that changes what a document MEANS rather than whether it is accepted: this host kept the first occurrence and every other host the last, so a vetting host and a rendering host saw different trees from identical bytes with no error anywhere. Twin: the `markdown-1` node fixture (drop the second `id`)" }
      { Id = "reject-json-trailing-content"
        Json = """{"id":"markdown-1","kind":{"$type":"Markdown","text":"Updated hourly."}} {"id":"second"}"""
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§20.2 row 2 — content after the root value. §1 makes a wire artefact a single JSON document; two hosts refused this and three accepted it, which is a framing ambiguity rather than a tolerance. Twin: the `markdown-1` node fixture (drop everything after the root object)" }
      { Id = "reject-json-number-leading-plus"
        Json = """{"id":"skel-1","kind":{"$type":"Skeleton","rows":+3}}"""
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§20.2 row 3 — a leading `+` on a number. RFC 8259 does not permit it; three hosts accepted it because they reached a platform number parser without checking the grammar first. Twin: the `skel-1` node fixture (drop the `+`)" }
      { Id = "reject-json-number-leading-zero"
        Json = """{"id":"skel-1","kind":{"$type":"Skeleton","rows":03}}"""
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§20.2 row 3 — a leading zero. RFC 8259's `int` production is `0` or a non-zero digit followed by digits. Twin: the `skel-1` node fixture (drop the leading zero)" }
      { Id = "reject-json-number-no-integer-part"
        Json = """{"id":"markdown-1","kind":{"$type":"Markdown","text":"Updated hourly."},"tooltip":.5}"""
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§20.2 row 3 — a number with no integer part. Refused as a GRAMMAR violation before the slot's type is ever consulted, which is why the vector sits at a slot that would refuse a number anyway: the point is that `.5` is not a number at all. Twin: the `markdown-1` node fixture (drop the trailing member)" }
      { Id = "reject-json-number-trailing-point"
        Json = """{"id":"skel-1","kind":{"$type":"Skeleton","rows":3.}}"""
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§20.2 row 3 — a decimal point with no fractional digits. Twin: the `skel-1` node fixture (drop the point)" }
      { Id = "reject-json-number-empty-exponent"
        Json = """{"id":"skel-1","kind":{"$type":"Skeleton","rows":3e}}"""
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description = "§20.2 row 3 — an exponent marker with no digits. Twin: the `skel-1` node fixture (drop the `e`)" }
      { Id = "reject-json-bare-nan"
        Json = """{"id":"markdown-1","kind":{"$type":"Markdown","text":"Updated hourly."},"tooltip":NaN}"""
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§20.2 row 4 — a bare `NaN` literal. RFC 8259 forbids it as a bare token and §7's QUOTED sentinels are the specified representation, which row 8 accepts unchanged; one host accepted the bare form and re-emitted it. Twin: the `markdown-1` node fixture (drop the trailing member)" }
      { Id = "reject-json-raw-control-char"
        Json = "{\"id\":\"markdown-1\",\"kind\":{\"$type\":\"Markdown\",\"text\":\"Updated\thourly.\"}}"
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§20.2 row 5 — a RAW U+0009 inside a string. RFC 8259 requires a C0 control character to be escaped and §2 rule 6 requires a conformant encoder to escape it, so accepting the raw byte admits input this host's own encoder cannot produce. The escaped spelling stays legal. Twin: the `markdown-1` node fixture (the tab escaped, or a space)" }
      { Id = "reject-json-lone-high-surrogate"
        Json = """{"id":"markdown-1","kind":{"$type":"Markdown","text":"Updated \ud83d hourly."}}"""
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§20.2 row 6 — an unpaired HIGH surrogate. The second row that changes MEANING silently: two hosts lowered it to U+FFFD, two kept it in a UTF-16 string, and one kept it and then raised an uncatchable encoding error at the first canonical-bytes boundary rather than at decode. Twin: the `markdown-1` node fixture (drop the escape)" }
      { Id = "reject-json-lone-low-surrogate"
        Json = """{"id":"markdown-1","kind":{"$type":"Markdown","text":"Updated \ude00 hourly."}}"""
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§20.2 row 6 — an unpaired LOW surrogate. Pinned separately from its high twin because a pairing check written as \"a high must be followed by a low\" passes this vector while leaving the class open. Twin: the `markdown-1` node fixture (drop the escape)" }
      { Id = "reject-json-surrogate-pair-split"
        Json = """{"id":"markdown-1","kind":{"$type":"Markdown","text":"\ud83d Updated \ude00 hourly."}}"""
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§20.2 row 6 — both halves of a pair present but separated. A host that counts surrogates rather than pairing them adjacently accepts this and reassembles a scalar the author never wrote. Twin: the `markdown-1` node fixture" }
      { Id = "reject-json-number-overflow-exponent"
        Json =
          """{"id":"metric-1","kind":{"$type":"Metric","format":{"$type":"Currency","code":"GBP"},"icon":"trending-up","label":"Revenue","subtext":"vs last month","trend":{"$type":"Static","value":0.07},"trendFormat":{"$type":"Percent","decimals":1},"value":{"$type":"Static","value":1e999}},"style":{"tone":"Brand"}}"""
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§20.2 row 7 — an overflowing exponent. Amended by Phase 2286 from an accept to a refusal: the value is outside the finite double range, the wire's value model has no non-finite float, and §7's quoted sentinels are the only spelling a conformant encoder writes for an infinity, so no encoder can produce this token. Twin: the `metric-1` node fixture (the value written as `1234.5`)" }
      { Id = "reject-json-integer-beyond-int53"
        Json =
          """{"id":"custom-1","kind":{"$type":"Custom","componentId":"trend-card","moduleId":"analytics","props":{"beyond":9007199254740993}}}"""
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description =
          "§2 rule 5 — an integer token past 2^53 that is not the canonical float layout of the double it reads as. Phase 2286 amended this from a lenient normalisation (decode to the nearest double) to a refusal: the token has no representation every host holds exactly, and admitting it rounded one document to different bytes on different hosts. A token past 2^53 that IS a canonical float layout (`10000000000000000`) is still read. Twin: the `custom-1` node fixture (drop the member)" }

      // ─── WIRE_FORMAT §7.1 — integer slots (ratified with §20) ────────
      //
      // These two are WRONG_TYPE rather than INVALID_JSON: the document is
      // well-formed JSON and the value is one the slot cannot hold, which is a
      // different repair from a syntax error and §6 keeps the two apart.
      { Id = "reject-int-slot-fractional"
        Json = """{"id":"skel-1","kind":{"$type":"Skeleton","rows":2.5}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.rows"
        IsOp = false
        Description =
          "§7.1 — a fractional value at an integer slot. Three hosts TRUNCATED it to 2, discarding the author's value at a slot the author typed; two refused it. §7.1 refuses, and accepts `2.0` (see the lenient twin). Twin: the `skel-1` node fixture" }
      { Id = "reject-int-slot-out-of-range"
        Json = """{"id":"skel-1","kind":{"$type":"Skeleton","rows":1e10}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.rows"
        IsOp = false
        Description =
          "§7.1 — a value outside the 32-bit range an integer slot can hold. The cast was implementation-defined: the same bytes became Int32.MinValue on one runtime and 1410065408 on another, which is §20's defect one layer above the syntax. Twin: the `skel-1` node fixture" }

      // ─── Phase 1656 — the State binding's optionality, the right way round ───
      //
      // §5's absent-default posture makes `defaultValue` the OPTIONAL half of
      // this binding and `key` the required one, and this vector is what keeps
      // the two from being read the other way about. A host implementing the
      // rejected posture — re-emit the slot's typed empty for an absent default
      // — has no use for the distinction between a declared default and none, so
      // its natural shape treats the whole payload as optional and this document
      // decodes to a `State` reading the empty key. That is a binding on a slot
      // nothing can ever write, rendering the typed placeholder forever, and it
      // is silent.
      //
      // The accept twin is `state-absent-default`, and the pair states the rule
      // in both directions: the DEFAULT may be omitted, the KEY may not.
      { Id = "reject-state-default-without-key"
        Json =
          """{"id":"n1","kind":{"$type":"Metric","format":{"$type":"None"},"label":{"$type":"Literal","text":"Revenue"},"value":{"$type":"State","defaultValue":0}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.value.key"
        IsOp = false
        Description =
          "a State binding carrying `defaultValue` and no `key` — §5's absent-default posture makes the default optional and the key required, and a host that read the optionality the other way about would decode a reader of the empty key rather than refuse. Accept twin: the `state-absent-default` node fixture (Phase 1656)" }
      // ─── Phase 1935 — multi-defect refusals (WIRE_FORMAT §29) ───────────
      //
      // Each carries its FULL defect list in `expectedDefects` below. The
      // single-error fields are chosen so that EVERY listed defect satisfies them
      // (one code, a shared path prefix): a host at the §29.5 floor, reporting any
      // one of the defects, passes the ordinary reject leg unchanged.
      { Id = "reject-multi-box-layout-role"
        Json =
          """{"id":"root","kind":{"$type":"Box","children":[{"id":"a","kind":{"$type":"Markdown","text":"x"}}],"layout":{"$type":"Flex","direction":"Sideways","wrap":false},"role":"Panel"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind"
        IsOp = false
        Description =
          "WIRE_FORMAT §29 — a Box whose `layout` (its direction) and `role` are both unrecognised: two sibling members, two defects, reported together in canonical order (`layout.direction` before `role`). The commonest two-defect shape in the stored-emission census, and the one on which two hosts named different first errors before §29" }
      { Id = "reject-multi-box-layout-role-missing"
        Json = """{"id":"root","kind":{"$type":"Box"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind"
        IsOp = false
        Description =
          "WIRE_FORMAT §29 — a Box missing both required `children` and required `layout` (`role` omitted defaults to `Group`): a missing member is independent of its siblings, so both absences are reported" }
      { Id = "reject-multi-sibling-nodes-index-order"
        Json =
          """{"id":"root","kind":{"$type":"Box","children":[{"id":"n0","kind":{"$type":"Markdown","text":"x"}},{"id":"n1","kind":{"$type":"Markdown","text":"x"}},{"id":"n2","kind":{"$type":"Markdown","text":5}},{"id":"n3","kind":{"$type":"Markdown","text":"x"}},{"id":"n4","kind":{"$type":"Markdown","text":"x"}},{"id":"n5","kind":{"$type":"Markdown","text":"x"}},{"id":"n6","kind":{"$type":"Markdown","text":"x"}},{"id":"n7","kind":{"$type":"Markdown","text":"x"}},{"id":"n8","kind":{"$type":"Markdown","text":"x"}},{"id":"n9","kind":{"$type":"Markdown","text":"x"}},{"id":"n10","kind":{"$type":"Markdown","text":true}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.children"
        IsOp = false
        Description =
          "WIRE_FORMAT §29.3 — defects in two sibling nodes, both reported, ordered by index NUMERICALLY (`children[2]` before `children[10]`, which a string sort would reverse)" }
      { Id = "reject-multi-stop-unknown-layout"
        Json =
          """{"id":"root","kind":{"$type":"Box","children":[{"id":"a","kind":{"$type":"Markdown","text":"x"}}],"layout":{"$type":"Stack","direction":7,"wrap":"no","gap":"wide"},"role":"Group"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.layout.$type"
        IsOp = false
        Description =
          "WIRE_FORMAT §29.1 stop rule — an unrecognised `$type` makes its object's members meaningless: the discriminator is the one defect reported, never the members it would have selected" }
      { Id = "reject-multi-stop-missing-layout-discriminator"
        Json =
          """{"id":"root","kind":{"$type":"Box","children":[{"id":"a","kind":{"$type":"Markdown","text":"x"}}],"layout":{"direction":7,"wrap":"no"},"role":"Group"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.layout.$type"
        IsOp = false
        Description =
          "WIRE_FORMAT §29.1 stop rule — a MISSING `$type` likewise: the absent discriminator is the one defect reported, and the ill-typed members beside it are not" }
      { Id = "reject-multi-stop-wrong-node-kind"
        Json = """{"id":"root","kind":{"$type":"Carousel","children":7,"text":5,"role":"Nope"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_NODE_KIND
        ExpectedPath = "$.kind.$type"
        IsOp = false
        Description =
          "WIRE_FORMAT §29.1 stop rule — an unrecognised node kind: one defect, whatever its kind object's other members hold" }
      { Id = "reject-multi-stop-invalid-json"
        Json = """{"id":"","kind":{"$type":"Carousel","text":5}"""
        ExpectedCode = DecodeErrorCode.INVALID_JSON
        ExpectedPath = "$"
        IsOp = false
        Description =
          "WIRE_FORMAT §29.1 stop rule — a document that does not parse has no tree to walk: `INVALID_JSON` alone, whatever the text would have held" }
      { Id = "reject-multi-map-key-order"
        Json =
          """{"id":"root","kind":{"$type":"DataGrid","columns":[{"field":"id","kind":{"$type":"Text"},"label":"Shipment"},{"field":"carrier","kind":{"$type":"TonedPill","field":"carrier","map":{"Meridian":"Info"}},"label":"Carrier"},{"field":"status","kind":{"$type":"TonedPill","default":"Subdued","field":"status","map":{"On time":"Fine","Delayed":"Late","Cancelled":"Gone"}},"label":"Status"}],"rowKeyField":"id","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"carrier":{"validity":[true,true,true],"values":["Northwind","Meridian","Northwind"]},"id":{"validity":[true,true,true],"values":["SHP-1001","SHP-1002","SHP-1003"]},"status":{"validity":[true,true,true],"values":["On time","Delayed","Cancelled"]}},"schema":[{"name":"id","type":"string"},{"name":"carrier","type":"string"},{"name":"status","type":"string"}]}}}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.columns"
        IsOp = false
        Description =
          "WIRE_FORMAT §29.3 — three bad values in one open map (a TonedPill `map`), reported in Ordinal KEY order (`Cancelled`, `Delayed`, `On time`) whatever order the document wrote them in" }
      { Id = "reject-multi-context-member"
        Json =
          """{"id":"root","kind":{"$type":"Form","disabled":{"$type":"State","defaultValue":false,"key":"formBusy"},"fields":[{"help":"Full legal name","kind":{"$type":"Text","onChange":"<closure>","value":{"$type":"Static","value":7}},"required":true},{"id":"age","kind":{"$type":"Number","onChange":"<closure>","value":{"$type":"Static","value":0}},"label":"Age","required":false},{"id":"agree","kind":{"$type":"Checkbox","onChange":"<closure>","value":{"$type":"Static","value":false}},"label":"I agree","required":true},{"id":"tier","kind":{"$type":"Choice","onChange":"<closure>","options":{"$type":"Static","value":[{"label":"Basic","value":"basic"},{"label":"Pro","value":"pro"}]},"value":{"$type":"Static","value":"basic"}},"label":"Tier","required":false},{"id":"notes","kind":{"$type":"TextArea","onChange":"<closure>","rows":5,"value":{"$type":"Static","value":""}},"label":"Notes","required":false}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.fields"
        IsOp = false
        Description =
          "WIRE_FORMAT §29.1 — a member read in the context of a sibling (a form field's `kind`, decoded under its `id`) is not decoded when that sibling is defective: the missing `id` and the missing `label` are reported, the kind's ill-typed value is not" }
      { Id = "reject-multi-stop-limit-depth"
        Json =
          """{"id":"root","kind":{"$type":"Box","children":[{"id":"d29","kind":{"$type":"Box","children":[{"id":"d28","kind":{"$type":"Box","children":[{"id":"d27","kind":{"$type":"Box","children":[{"id":"d26","kind":{"$type":"Box","children":[{"id":"d25","kind":{"$type":"Box","children":[{"id":"d24","kind":{"$type":"Box","children":[{"id":"d23","kind":{"$type":"Box","children":[{"id":"d22","kind":{"$type":"Box","children":[{"id":"d21","kind":{"$type":"Box","children":[{"id":"d20","kind":{"$type":"Box","children":[{"id":"d19","kind":{"$type":"Box","children":[{"id":"d18","kind":{"$type":"Box","children":[{"id":"d17","kind":{"$type":"Box","children":[{"id":"d16","kind":{"$type":"Box","children":[{"id":"d15","kind":{"$type":"Box","children":[{"id":"d14","kind":{"$type":"Box","children":[{"id":"d13","kind":{"$type":"Box","children":[{"id":"d12","kind":{"$type":"Box","children":[{"id":"d11","kind":{"$type":"Box","children":[{"id":"d10","kind":{"$type":"Box","children":[{"id":"d9","kind":{"$type":"Box","children":[{"id":"d8","kind":{"$type":"Box","children":[{"id":"d7","kind":{"$type":"Box","children":[{"id":"d6","kind":{"$type":"Box","children":[{"id":"d5","kind":{"$type":"Box","children":[{"id":"d4","kind":{"$type":"Box","children":[{"id":"d3","kind":{"$type":"Box","children":[{"id":"d2","kind":{"$type":"Box","children":[{"id":"d1","kind":{"$type":"Box","children":[{"id":"d0","kind":{"$type":"Box","children":[{"id":"leaf","kind":{"$type":"Markdown","text":"x"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}},{"id":"b","kind":{"$type":"Markdown","text":5}}],"layout":{"$type":"Flex","direction":"Vertical","wrap":false},"role":"Group"}}"""
        ExpectedCode = DecodeErrorCode.LIMIT_EXCEEDED
        ExpectedPath = "$.kind.children"
        IsOp = false
        Description =
          "WIRE_FORMAT §29.1 stop rule — a §21 breach ends the walk: the depth breach in `children[0]` is the one defect reported, and the ill-typed node in `children[1]` is not" }
      // Phase 2381 — a defect INSIDE a `params` entry is located by the entry's
      // index, below it as at it (WIRE_FORMAT §29.3): `params[1].from.name`,
      // never `params.region.from.name`. The defect is in the SECOND entry, so
      // the index is not a constant, and the expected path is the whole path,
      // because a prefix that stops at `params` cannot see the spelling below it.
      { Id = "reject-transform-param-from-missing-name"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","params":[{"from":{"$type":"Filter","name":"dept"},"name":"dept"},{"from":{"$type":"Filter"},"name":"region"}],"pipeline":[],"source":{"columns":{"dept":{"validity":[true],"values":["eng"]}},"schema":[{"name":"dept","type":"string"}]}}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.source.params[1].from.name"
        IsOp = false
        Description =
          "WIRE_FORMAT §29.3 — a Transform's second param binds a Filter with no `name`. The defect is located by its entry's INDEX, below the entry as at it: `params[1].from.name`, never the entry's own `name` standing in for its index (`params.region.from.name`) or an empty index (`params[].from.name`)" }
      // Phase 3255 — a param's `field` names a member, so the empty text names
      // nothing: left in, it would read as a member that is never there, and
      // the filter it feeds would never run.
      { Id = "reject-transform-param-empty-field"
        Json =
          """{"id":"x","kind":{"$type":"DataGrid","columns":[],"rowKey":"<closure>","source":{"$type":"Transform","params":[{"field":"","from":{"$type":"State","key":"days"},"name":"since"}],"pipeline":[{"$type":"filter","pred":{"$type":"binary","left":{"$type":"col","name":"day"},"op":"ge","right":{"$type":"param","name":"since"}}}],"source":{"columns":{"day":{"validity":[true],"values":["2026-03-01"]}},"schema":[{"name":"day","type":"string"}]}}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.source.params[0].field"
        IsOp = false
        Description =
          "WIRE_FORMAT §3.3 — a Transform param whose `field` is the empty string. A present `field` names one member of the source's value, so it is never empty." }
      { Id = "reject-expr-param-field-not-text"
        Json =
          """{"id":"x","kind":{"$type":"Metric","label":"Span","value":{"$type":"Expr","expr":{"$type":"param","name":"low"},"params":[{"field":["min"],"from":{"$type":"State","key":"range"},"name":"low"}]}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.value.params[0].field"
        IsOp = false
        Description =
          "WIRE_FORMAT §3.3 — an Expr param whose `field` is a list. It is one member's name: no path, and no list of steps." }
      // Phase 2381 — an all-digit map key is a member as written (§6, §29.3):
      // an array index is always bracketed, so `.404` can only be the key.
      { Id = "reject-map-key-all-digits"
        Json =
          """{"id":"root","kind":{"$type":"DataGrid","columns":[{"field":"id","kind":{"$type":"Text"},"label":"Shipment"},{"field":"carrier","kind":{"$type":"TonedPill","field":"carrier","map":{"Meridian":"Info"}},"label":"Carrier"},{"field":"status","kind":{"$type":"TonedPill","default":"Subdued","field":"status","map":{"404":"Gone","200":"Success"}},"label":"Status"}],"rowKeyField":"id","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"carrier":{"validity":[true,true,true],"values":["Northwind","Meridian","Northwind"]},"id":{"validity":[true,true,true],"values":["SHP-1001","SHP-1002","SHP-1003"]},"status":{"validity":[true,true,true],"values":["On time","Delayed","Cancelled"]}},"schema":[{"name":"id","type":"string"},{"name":"carrier","type":"string"},{"name":"status","type":"string"}]}}}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.columns[2].kind.map.404"
        IsOp = false
        Description =
          "WIRE_FORMAT §6, §29.3 — a TonedPill map keyed by the status code `404` carries a tone that is not a ToneVariant. An array index is always bracketed, so a dotted segment is a member name or a map key as written, digits included: the defect is at `$.kind.columns[2].kind.map.404`, the key's own spelling" }
      // Phase 2967 — one wrongly shaped value per structured member an UpdateProp reaches on
      // the reference host, each refused by the reader that member's UpdateProp reads by.
      { Id = "reject-2967-box-layout-not-object"
        Json = """{"id":"dash-empty","kind":{"$type":"Box","children":[],"layout":true,"role":"Dashboard"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.layout"
        IsOp = false
        Description =
          "a Box whose `layout` is a JSON boolean where the member is a BoxLayout object. The reader that refuses it is the one an UpdateProp at `Layout` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-button-affordance-not-object"
        Json =
          """{"id":"action-navigate-target","kind":{"$type":"Button","label":"Read the documentation","onClick":{"$type":"Navigate","route":"/docs/orders","target":"Blank"},"affordance":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.affordance"
        IsOp = false
        Description =
          "a Button whose `affordance` is a JSON boolean where the member is an Affordance object. The reader that refuses it is the one an UpdateProp at `Affordance` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-chart-value-format-not-object"
        Json =
          """{"id":"chart-state-rows","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"State","defaultValue":[{"month":"Jan","revenue":980},{"month":"Feb","revenue":1105}],"key":"planRows"},"xField":"month","yFields":["revenue"],"valueFormat":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.valueFormat"
        IsOp = false
        Description =
          "a Chart whose `valueFormat` is a JSON boolean where the member is a Format object. The reader that refuses it is the one an UpdateProp at `ValueFormat` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-chart-annotations-not-list"
        Json =
          """{"id":"chart-state-rows","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"State","defaultValue":[{"month":"Jan","revenue":980},{"month":"Feb","revenue":1105}],"key":"planRows"},"xField":"month","yFields":["revenue"],"annotations":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.annotations"
        IsOp = false
        Description =
          "a Chart whose `annotations` is a JSON boolean where the member is a list of ChartAnnotation. The reader that refuses it is the one an UpdateProp at `Annotations` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-chart-scale-not-object"
        Json =
          """{"id":"chart-state-rows","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"State","defaultValue":[{"month":"Jan","revenue":980},{"month":"Feb","revenue":1105}],"key":"planRows"},"xField":"month","yFields":["revenue"],"scale":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.scale"
        IsOp = false
        Description =
          "a Chart whose `scale` is a JSON boolean where the member is a ChartScale object. The reader that refuses it is the one an UpdateProp at `Scale` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-chart-interval-not-object"
        Json =
          """{"id":"chart-state-rows","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"State","defaultValue":[{"month":"Jan","revenue":980},{"month":"Feb","revenue":1105}],"key":"planRows"},"xField":"month","yFields":["revenue"],"interval":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.interval"
        IsOp = false
        Description =
          "a Chart whose `interval` is a JSON boolean where the member is a ChartInterval object. The reader that refuses it is the one an UpdateProp at `Interval` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-chart-sort-by-not-object"
        Json =
          """{"id":"chart-state-rows","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"State","defaultValue":[{"month":"Jan","revenue":980},{"month":"Feb","revenue":1105}],"key":"planRows"},"xField":"month","yFields":["revenue"],"sortBy":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.sortBy"
        IsOp = false
        Description =
          "a Chart whose `sortBy` is a JSON boolean where the member is a ChartSort object. The reader that refuses it is the one an UpdateProp at `SortBy` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-data-grid-default-sort-not-object"
        Json =
          """{"id":"grid-repeat-header-1","kind":{"$type":"DataGrid","columns":[{"field":"line","kind":{"$type":"Text"},"label":"Line"}],"repeatHeader":true,"rowKeyField":"line","source":{"$type":"Query","name":"lines"},"defaultSort":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.defaultSort"
        IsOp = false
        Description =
          "a DataGrid whose `defaultSort` is a JSON boolean where the member is a DefaultSort object. The reader that refuses it is the one an UpdateProp at `DefaultSort` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-drawing-shapes-not-list"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","shapes":true,"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.shapes"
        IsOp = false
        Description =
          "a Drawing whose `shapes` is a JSON boolean where the member is a list of Shape. The reader that refuses it is the one an UpdateProp at `Shapes` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-drawing-style-not-object"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","shapes":[],"style":true,"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.style"
        IsOp = false
        Description =
          "a Drawing whose `style` is a JSON boolean where the member is a DrawStyle object. The reader that refuses it is the one an UpdateProp at `Style` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-drawing-view-box-not-object"
        Json = """{"id":"drawing-empty","kind":{"$type":"Drawing","shapes":[],"style":{},"viewBox":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.viewBox"
        IsOp = false
        Description =
          "a Drawing whose `viewBox` is a JSON boolean where the member is a ViewBox object. The reader that refuses it is the one an UpdateProp at `ViewBox` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-image-src-set-not-list"
        Json =
          """{"id":"image-1","kind":{"$type":"Image","alt":"User avatar","src":{"$type":"Static","value":"/avatar.png"},"variant":"Avatar","srcSet":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.srcSet"
        IsOp = false
        Description =
          "a Image whose `srcSet` is a JSON boolean where the member is a list of SrcSetEntry. The reader that refuses it is the one an UpdateProp at `SrcSet` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-markdown-citations-not-list"
        Json = """{"id":"markdown-1","kind":{"$type":"Markdown","text":"Updated hourly.","citations":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.citations"
        IsOp = false
        Description =
          "a Markdown whose `citations` is a JSON boolean where the member is a list of MarkdownCitation. The reader that refuses it is the one an UpdateProp at `Citations` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-media-kind-not-object"
        Json =
          """{"id":"media-video-1","kind":{"$type":"Media","kind":true,"label":"Studio walkthrough","src":{"$type":"Static","value":"/walkthrough.mp4"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.kind"
        IsOp = false
        Description =
          "a Media whose `kind` is a JSON boolean where the member is a MediaKind object. The reader that refuses it is the one an UpdateProp at `Kind` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-media-tracks-not-list"
        Json =
          """{"id":"media-video-1","kind":{"$type":"Media","kind":{"$type":"Video"},"label":"Studio walkthrough","src":{"$type":"Static","value":"/walkthrough.mp4"},"tracks":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.tracks"
        IsOp = false
        Description =
          "a Media whose `tracks` is a JSON boolean where the member is a list of TrackEntry. The reader that refuses it is the one an UpdateProp at `Tracks` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-metric-comparisons-not-list"
        Json =
          """{"id":"tooltip-metric-1","kind":{"$type":"Metric","label":"Median latency","trendPolarity":"LowerIsBetter","value":{"$type":"Static","value":128},"comparisons":true},"tooltip":{"$type":"I18n","args":{},"key":"metric.latency.hint"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.comparisons"
        IsOp = false
        Description =
          "a Metric whose `comparisons` is a JSON boolean where the member is a list of MetricComparison. The reader that refuses it is the one an UpdateProp at `Comparisons` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-mount-channel-not-object"
        Json =
          """{"id":"mount-no-onbubble","kind":{"$type":"Mount","capabilities":[],"channel":true,"scopeId":"guest-sidebar"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.channel"
        IsOp = false
        Description =
          "a Mount whose `channel` is a JSON boolean where the member is a GuestChannel object. The reader that refuses it is the one an UpdateProp at `Channel` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-select-affordance-not-object"
        Json =
          """{"id":"multiselect-1","kind":{"$type":"Select","label":"Tags","multiple":true,"onChange":"<closure>","source":{"$type":"Static","value":[{"label":"Red","value":"red"},{"label":"Green","value":"green"}]},"values":{"$type":"Static","value":["red","green"]},"affordance":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.affordance"
        IsOp = false
        Description =
          "a Select whose `affordance` is a JSON boolean where the member is an Affordance object. The reader that refuses it is the one an UpdateProp at `Affordance` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-select-groups-not-list"
        Json =
          """{"id":"select-option-groups","kind":{"$type":"Select","groups":true,"label":"Chart","source":{"$type":"Static","value":[{"label":"Revenue","value":"revenue-trend"},{"label":"Orders","value":"orders-trend"},{"label":"By region","value":"region-breakdown"},{"label":"By channel","value":"channel-breakdown"}]},"value":{"$type":"Static","value":"revenue-trend"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.groups"
        IsOp = false
        Description =
          "a Select whose `groups` is a JSON boolean where the member is a list of SelectOptionGroup. The reader that refuses it is the one an UpdateProp at `Groups` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-tabs-tab-headers-not-list"
        Json =
          """{"id":"tabs-1","kind":{"$type":"Tabs","children":[{"id":"metric-1","kind":{"$type":"Metric","format":{"$type":"Currency","code":"GBP"},"icon":"trending-up","label":"Revenue","subtext":"vs last month","trend":{"$type":"Static","value":0.07},"trendFormat":{"$type":"Percent","decimals":1},"value":{"$type":"Static","value":1234.5}},"style":{"tone":"Brand"}}],"onSelect":"<closure>","tabHeaders":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.tabHeaders"
        IsOp = false
        Description =
          "a Tabs whose `tabHeaders` is a JSON boolean where the member is a list of TabHeader. The reader that refuses it is the one an UpdateProp at `TabHeaders` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-tree-items-not-list"
        Json =
          """{"id":"tree-selection-1","kind":{"$type":"Tree","items":true,"onSelect":"<closure>","selectionStateKey":"selectedRow"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.items"
        IsOp = false
        Description =
          "a Tree whose `items` is a JSON boolean where the member is a list of TreeItem. The reader that refuses it is the one an UpdateProp at `Items` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-custom-props-not-object"
        Json =
          """{"id":"custom-1","kind":{"$type":"Custom","componentId":"trend-card","moduleId":"analytics","props":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.props"
        IsOp = false
        Description =
          "a Custom whose `props` is a JSON boolean where the member is a map of JSON values. The reader that refuses it is the one an UpdateProp at `Props` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-custom-content-hash-not-object"
        Json =
          """{"id":"custom-1","kind":{"$type":"Custom","componentId":"trend-card","moduleId":"analytics","props":{},"contentHash":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.contentHash"
        IsOp = false
        Description =
          "a Custom whose `contentHash` is a JSON boolean where the member is a ContentHash object. The reader that refuses it is the one an UpdateProp at `ContentHash` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-data-grid-static-rows-not-object"
        Json =
          """{"id":"grid-repeat-header-1","kind":{"$type":"DataGrid","columns":[{"field":"line","kind":{"$type":"Text"},"label":"Line"}],"repeatHeader":true,"rowKeyField":"line","source":{"$type":"Query","name":"lines"},"staticRows":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.staticRows"
        IsOp = false
        Description =
          "a DataGrid whose `staticRows` is a JSON boolean where the member is a StaticRows object. The reader that refuses it is the one an UpdateProp at `StaticRows` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-fragment-decl-holes-not-list"
        Json =
          """{"id":"frag-decl-1","kind":{"$type":"FragmentDecl","body":{"id":"frag-body","kind":{"$type":"Markdown","text":"Template body"}},"name":"card-template","holes":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.holes"
        IsOp = false
        Description =
          "a FragmentDecl whose `holes` is a JSON boolean where the member is a list of HoleDecl. The reader that refuses it is the one an UpdateProp at `Holes` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-fragment-decl-effect-not-object"
        Json =
          """{"id":"frag-decl-1","kind":{"$type":"FragmentDecl","body":{"id":"frag-body","kind":{"$type":"Markdown","text":"Template body"}},"name":"card-template","effect":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.effect"
        IsOp = false
        Description =
          "a FragmentDecl whose `effect` is a JSON boolean where the member is an EffectClass object. The reader that refuses it is the one an UpdateProp at `Effect` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-custom-exposed-node-ids-not-list"
        Json =
          """{"id":"custom-1","kind":{"$type":"Custom","componentId":"trend-card","moduleId":"analytics","props":{},"exposedNodeIds":true}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.exposedNodeIds"
        IsOp = false
        Description =
          "a Custom whose `exposedNodeIds` is a JSON boolean where the member is a list of node ids. The reader that refuses it is the one an UpdateProp at `ExposedNodeIds` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-custom-exposed-node-ids-element-not-string"
        Json =
          """{"id":"custom-1","kind":{"$type":"Custom","componentId":"trend-card","moduleId":"analytics","props":{},"exposedNodeIds":["quality-ring-segment-1",true]}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.exposedNodeIds[1]"
        IsOp = false
        Description =
          "a Custom whose `exposedNodeIds` list holds a JSON boolean where each element is a node id string. The path carries the element's index, below the member, so a host that refused at the member alone, or accepted the list because it is a list, would disagree with the reference host on decode and on an UpdateProp at `ExposedNodeIds` (Phase 2967)" }
      { Id = "reject-2967-mount-capabilities-not-list"
        Json =
          """{"id":"mount-no-onbubble","kind":{"$type":"Mount","capabilities":true,"channel":{"direction":"OutOnly"},"scopeId":"guest-sidebar"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.capabilities"
        IsOp = false
        Description =
          "a Mount whose `capabilities` is a JSON boolean where the member is a list of capability names. The reader that refuses it is the one an UpdateProp at `Capabilities` reads its value by on the reference host, so a wrongly shaped value there is refused by one rule on decode and on apply (Phase 2967)" }
      { Id = "reject-2967-mount-capabilities-element-not-string"
        Json =
          """{"id":"mount-no-onbubble","kind":{"$type":"Mount","capabilities":["net",1],"channel":{"direction":"OutOnly"},"scopeId":"guest-sidebar"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.capabilities[1]"
        IsOp = false
        Description =
          "a Mount whose `capabilities` list holds a JSON number where each element is a capability name string. The path carries the element's index, below the member (WIRE_FORMAT §29, an array element's path carries its index), on decode and on an UpdateProp at `Capabilities` (Phase 2967)" }
      { Id = "reject-2956-switch-on-static-number"
        Json =
          """{"id":"w","kind":{"$type":"Switch","cases":[{"child":{"id":"a","kind":{"$type":"Markdown","text":"A"}},"match":"a"}],"default":{"id":"b","kind":{"$type":"Markdown","text":"B"}},"on":{"$type":"Static","value":2}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.on.value"
        IsOp = false
        Description =
          "a Switch whose `on` is a `Static` holding a JSON number. `Switch.on` is a `Binding<string>` and is decoded as every other `Binding<string>` slot is (`Link.href` refuses the same value at `$.kind.href.value` on every host), so a `Static` whose value is not a string is refused, never kept, coerced or written as a stand-in (ruled 2026-12-03, Phase 2956)" }
      { Id = "reject-2956-switch-on-static-boolean"
        Json =
          """{"id":"w","kind":{"$type":"Switch","cases":[{"child":{"id":"a","kind":{"$type":"Markdown","text":"A"}},"match":"a"}],"default":{"id":"b","kind":{"$type":"Markdown","text":"B"}},"on":{"$type":"Static","value":true}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.on.value"
        IsOp = false
        Description =
          "a Switch whose `on` is a `Static` holding a JSON boolean. `Switch.on` is a `Binding<string>` and is decoded as every other `Binding<string>` slot is (`Link.href` refuses the same value at `$.kind.href.value` on every host), so a `Static` whose value is not a string is refused, never kept, coerced or written as a stand-in (ruled 2026-12-03, Phase 2956)" }
      { Id = "reject-2956-switch-on-static-object"
        Json =
          """{"id":"w","kind":{"$type":"Switch","cases":[{"child":{"id":"a","kind":{"$type":"Markdown","text":"A"}},"match":"a"}],"default":{"id":"b","kind":{"$type":"Markdown","text":"B"}},"on":{"$type":"Static","value":{"a":"x"}}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.on.value"
        IsOp = false
        Description =
          "a Switch whose `on` is a `Static` holding a JSON object. `Switch.on` is a `Binding<string>` and is decoded as every other `Binding<string>` slot is (`Link.href` refuses the same value at `$.kind.href.value` on every host), so a `Static` whose value is not a string is refused, never kept, coerced or written as a stand-in (ruled 2026-12-03, Phase 2956)" }
      { Id = "reject-2956-switch-on-static-array"
        Json =
          """{"id":"w","kind":{"$type":"Switch","cases":[{"child":{"id":"a","kind":{"$type":"Markdown","text":"A"}},"match":"a"}],"default":{"id":"b","kind":{"$type":"Markdown","text":"B"}},"on":{"$type":"Static","value":["a"]}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.on.value"
        IsOp = false
        Description =
          "a Switch whose `on` is a `Static` holding a JSON array (of strings). `Switch.on` is a `Binding<string>` and is decoded as every other `Binding<string>` slot is (`Link.href` refuses the same value at `$.kind.href.value` on every host), so a `Static` whose value is not a string is refused, never kept, coerced or written as a stand-in (ruled 2026-12-03, Phase 2956)" }
      { Id = "reject-2956-switch-on-static-null"
        Json =
          """{"id":"w","kind":{"$type":"Switch","cases":[{"child":{"id":"a","kind":{"$type":"Markdown","text":"A"}},"match":"a"}],"default":{"id":"b","kind":{"$type":"Markdown","text":"B"}},"on":{"$type":"Static","value":null}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.on.value"
        IsOp = false
        Description =
          "a Switch whose `on` is a `Static` holding JSON null. `Switch.on` is a `Binding<string>` and is decoded as every other `Binding<string>` slot is (`Link.href` refuses the same value at `$.kind.href.value` on every host), so a `Static` whose value is not a string is refused, never kept, coerced or written as a stand-in (ruled 2026-12-03, Phase 2956)" }
      { Id = "reject-2956-switch-on-static-no-value"
        Json =
          """{"id":"w","kind":{"$type":"Switch","cases":[{"child":{"id":"a","kind":{"$type":"Markdown","text":"A"}},"match":"a"}],"default":{"id":"b","kind":{"$type":"Markdown","text":"B"}},"on":{"$type":"Static"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.on.value"
        IsOp = false
        Description =
          "a Switch whose `on` is a `Static` holding no `value` member at all. `Switch.on` is a `Binding<string>` and is decoded as every other `Binding<string>` slot is (`Link.href` refuses the same value at `$.kind.href.value` on every host), so a `Static` whose value is not a string is refused, never kept, coerced or written as a stand-in (ruled 2026-12-03, Phase 2956)" }
      { Id = "reject-2961-format-locale-unknown-case"
        Json =
          """{"id":"format-since","kind":{"$type":"Box","children":[{"id":"since-auto","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Since"},"locale":{"$type":"Invariant"},"source":{"$type":"Static","value":1700000000}}}}},{"id":"since-declared-hour","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Since","unit":"Hour"},"locale":{"$type":"Explicit","tag":"en-GB"},"source":{"$type":"Static","value":1700000000}}}}}],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Group"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.children[0].kind.text.binding.locale.$type"
        IsOp = false
        Description =
          "a `Format` binding whose `locale` names a case `LocaleSource` does not have (`Invariant`, in `format-since`): UNKNOWN_DU_CASE at the discriminator. A `Binding.Format` locale is a `LocaleSource`: `Ambient`, or `Explicit` with a string `tag`, and nothing else (ruled 2026-12-03, Phase 2961)" }
      { Id = "reject-2961-format-locale-string"
        Json =
          """{"id":"format-since","kind":{"$type":"Box","children":[{"id":"since-auto","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Since"},"locale":"en-GB","source":{"$type":"Static","value":1700000000}}}}},{"id":"since-declared-hour","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Since","unit":"Hour"},"locale":{"$type":"Explicit","tag":"en-GB"},"source":{"$type":"Static","value":1700000000}}}}}],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Group"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.children[0].kind.text.binding.locale"
        IsOp = false
        Description =
          "a `Format` binding whose `locale` is a bare JSON string (a BCP-47 tag written without its `Explicit` case): WRONG_TYPE at the member. A `Binding.Format` locale is a `LocaleSource`: `Ambient`, or `Explicit` with a string `tag`, and nothing else (ruled 2026-12-03, Phase 2961)" }
      { Id = "reject-2961-format-locale-null"
        Json =
          """{"id":"format-since","kind":{"$type":"Box","children":[{"id":"since-auto","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Since"},"locale":null,"source":{"$type":"Static","value":1700000000}}}}},{"id":"since-declared-hour","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Since","unit":"Hour"},"locale":{"$type":"Explicit","tag":"en-GB"},"source":{"$type":"Static","value":1700000000}}}}}],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Group"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.children[0].kind.text.binding.locale"
        IsOp = false
        Description =
          "a `Format` binding whose `locale` is JSON null: WRONG_TYPE at the member, not read as absent and not passed through (a host that kept it wrote a tree it then refused). A `Binding.Format` locale is a `LocaleSource`: `Ambient`, or `Explicit` with a string `tag`, and nothing else (ruled 2026-12-03, Phase 2961)" }
      { Id = "reject-2961-format-locale-missing-type"
        Json =
          """{"id":"format-since","kind":{"$type":"Box","children":[{"id":"since-auto","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Since"},"locale":{"tag":"en-GB"},"source":{"$type":"Static","value":1700000000}}}}},{"id":"since-declared-hour","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Since","unit":"Hour"},"locale":{"$type":"Explicit","tag":"en-GB"},"source":{"$type":"Static","value":1700000000}}}}}],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Group"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.children[0].kind.text.binding.locale.$type"
        IsOp = false
        Description =
          "a `Format` binding whose `locale` object carries a `tag` and no `$type`: MISSING_FIELD at the discriminator. A `Binding.Format` locale is a `LocaleSource`: `Ambient`, or `Explicit` with a string `tag`, and nothing else (ruled 2026-12-03, Phase 2961)" }
      { Id = "reject-2961-format-locale-explicit-missing-tag"
        Json =
          """{"id":"format-since","kind":{"$type":"Box","children":[{"id":"since-auto","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Since"},"locale":{"$type":"Explicit"},"source":{"$type":"Static","value":1700000000}}}}},{"id":"since-declared-hour","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Since","unit":"Hour"},"locale":{"$type":"Explicit","tag":"en-GB"},"source":{"$type":"Static","value":1700000000}}}}}],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Group"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.children[0].kind.text.binding.locale.tag"
        IsOp = false
        Description =
          "a `Format` binding whose `locale` is `Explicit` with no `tag`: MISSING_FIELD at the case's required member. A `Binding.Format` locale is a `LocaleSource`: `Ambient`, or `Explicit` with a string `tag`, and nothing else (ruled 2026-12-03, Phase 2961)" }
      { Id = "reject-2961-format-locale-explicit-tag-not-string"
        Json =
          """{"id":"format-since","kind":{"$type":"Box","children":[{"id":"since-auto","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Since"},"locale":{"$type":"Explicit","tag":5},"source":{"$type":"Static","value":1700000000}}}}},{"id":"since-declared-hour","kind":{"$type":"Markdown","text":{"$type":"Bound","binding":{"$type":"Format","format":{"$type":"Since","unit":"Hour"},"locale":{"$type":"Explicit","tag":"en-GB"},"source":{"$type":"Static","value":1700000000}}}}}],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Group"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.children[0].kind.text.binding.locale.tag"
        IsOp = false
        Description =
          "a `Format` binding whose `locale` is `Explicit` with a JSON number for its `tag`: WRONG_TYPE at the member. A `Binding.Format` locale is a `LocaleSource`: `Ambient`, or `Explicit` with a string `tag`, and nothing else (ruled 2026-12-03, Phase 2961)" }
      { Id = "reject-2961-disclosure-missing-defaultopen"
        Json =
          """{"id":"discl-1","kind":{"$type":"Disclosure","children":[{"id":"markdown-1","kind":{"$type":"Markdown","text":"Updated hourly."}}],"heading":"Additional entitlements","open":{"$type":"Static","value":false}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.defaultOpen"
        IsOp = false
        Description =
          "the required `Disclosure.defaultOpen` absent from an otherwise canonical document (`discl-1` less that member): MISSING_FIELD at the member's own path. idl.json declares the member required with no default, so its absence is refused on every host and never read as a default (ruled 2026-12-03, Phase 2961)" }
      { Id = "reject-2961-disclosure-missing-open"
        Json =
          """{"id":"discl-1","kind":{"$type":"Disclosure","children":[{"id":"markdown-1","kind":{"$type":"Markdown","text":"Updated hourly."}}],"defaultOpen":true,"heading":"Additional entitlements"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.open"
        IsOp = false
        Description =
          "the required `Disclosure.open` absent from an otherwise canonical document (`discl-1` less that member): MISSING_FIELD at the member's own path. idl.json declares the member required with no default, so its absence is refused on every host and never read as a default (ruled 2026-12-03, Phase 2961)" }
      { Id = "reject-2961-drawing-missing-style"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","shapes":[],"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.style"
        IsOp = false
        Description =
          "the required `Drawing.style` absent from an otherwise canonical document (`drawing-empty` less that member; an empty style is written `{}`): MISSING_FIELD at the member's own path. idl.json declares the member required with no default, so its absence is refused on every host and never read as a default (ruled 2026-12-03, Phase 2961)" }
      // Phase 3076 — DrawingSpec.manipulation decode rejections (charter R1–R6, R10).
      { Id = "reject-3076-drawing-manipulation-empty"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","manipulation":{"reset":true},"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.manipulation"
        IsOp = false
        Description =
          "Drawing.manipulation with all five channels (x, y, panX, panY, zoom) absent even though reset=true — refused as a fake affordance (Phase 3076, R1)" }
      { Id = "reject-3076-drawing-manipulation-empty-state-key"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","manipulation":{"x":{"stateKey":"   "}},"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.manipulation.x.stateKey"
        IsOp = false
        Description = "Drawing.manipulation.x with whitespace-only stateKey — refused (Phase 3076, R2)" }
      { Id = "reject-3076-drawing-manipulation-host-state-key"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","manipulation":{"x":{"stateKey":"host.dragX"}},"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.manipulation.x.stateKey"
        IsOp = false
        Description = "Drawing.manipulation.x targeting host-reserved prefix 'host.' — refused (Phase 3076, R2)" }
      { Id = "reject-3076-drawing-manipulation-nonfinite-min"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","manipulation":{"x":{"min":"NaN","stateKey":"canvas.x"}},"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.manipulation.x.min"
        IsOp = false
        Description = "Drawing.manipulation.x with non-finite 'NaN' min bound — refused (Phase 3076, R3)" }
      { Id = "reject-3076-drawing-manipulation-inverted-bounds"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","manipulation":{"x":{"max":-10,"min":10,"stateKey":"canvas.x"}},"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.manipulation.x"
        IsOp = false
        Description = "Drawing.manipulation.x with min > max (10 > -10) — refused (Phase 3076, R4)" }
      { Id = "reject-3076-drawing-manipulation-initial-out-of-bounds"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","manipulation":{"x":{"initial":20,"max":10,"min":-10,"stateKey":"canvas.x"}},"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.manipulation.x.initial"
        IsOp = false
        Description =
          "Drawing.manipulation.x with explicit initial (20) outside declared bounds [-10, 10] — refused (Phase 3076, R4)" }
      { Id = "reject-3076-drawing-manipulation-zoom-nonpositive-min"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","manipulation":{"zoom":{"min":0,"stateKey":"canvas.zoom"}},"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.manipulation.zoom.min"
        IsOp = false
        Description =
          "Drawing.manipulation.zoom with non-positive min (0) — zoom requires strictly positive bounds (Phase 3076, R5)" }
      { Id = "reject-3076-drawing-manipulation-zoom-effective-inverted"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","manipulation":{"zoom":{"max":0.1,"stateKey":"canvas.zoom"}},"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.manipulation.zoom"
        IsOp = false
        Description =
          "Drawing.manipulation.zoom with max=0.1 below default min=0.25 (effective bounds [0.25, 0.1] inverted) — refused (Phase 3076, R5)" }
      { Id = "reject-3076-drawing-manipulation-zero-sensitivity"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","manipulation":{"x":{"sensitivity":0,"stateKey":"canvas.x"}},"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.manipulation.x.sensitivity"
        IsOp = false
        Description =
          "Drawing.manipulation.x with zero sensitivity — sensitivity must be finite and non-zero (Phase 3076, R6)" }
      { Id = "reject-3076-drawing-manipulation-nonpositive-step"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","manipulation":{"x":{"stateKey":"canvas.x","step":0}},"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.manipulation.x.step"
        IsOp = false
        Description = "Drawing.manipulation.x with step=0 — step must be finite and strictly positive (Phase 3076, R6)" }
      { Id = "reject-3076-drawing-manipulation-duplicate-state-key"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","manipulation":{"x":{"stateKey":"canvas.shared"},"y":{"stateKey":"canvas.shared"}},"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.manipulation.y.stateKey"
        IsOp = false
        Description =
          "Drawing.manipulation binding two channels (x and y) to the same stateKey — refused (Phase 3076, R10)" }
      { Id = "reject-3077-drawing-handles-empty-id"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","handles":[{"id":"   ","label":"Point A","xStateKey":"pt.a.x"}],"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.handles[0].id"
        IsOp = false
        Description = "Drawing.handles[0] with whitespace-only id — refused (Phase 3077, R7)" }
      { Id = "reject-3077-drawing-handles-duplicate-id"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","handles":[{"id":"pA","label":"Point A","xStateKey":"pt.a.x"},{"id":"pA","label":"Point B","xStateKey":"pt.b.x"}],"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.handles[1].id"
        IsOp = false
        Description = "Drawing.handles with duplicate handle id 'pA' — refused (Phase 3077, R7)" }
      { Id = "reject-3077-drawing-handles-no-bound-axis"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","handles":[{"id":"pA","label":"Point A","x":10,"y":20}],"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.handles[0]"
        IsOp = false
        Description =
          "Drawing.handles[0] omitting both xStateKey and yStateKey — at least one axis must be bound (Phase 3077, R8)" }
      { Id = "reject-3077-drawing-handles-empty-state-key"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","handles":[{"id":"pA","label":"Point A","xStateKey":"   "}],"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.handles[0].xStateKey"
        IsOp = false
        Description = "Drawing.handles[0] with whitespace-only xStateKey — refused (Phase 3077, R8)" }
      { Id = "reject-3077-drawing-handles-host-state-key"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","handles":[{"id":"pA","label":"Point A","xStateKey":"host.secret"}],"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.handles[0].xStateKey"
        IsOp = false
        Description = "Drawing.handles[0] targeting host-reserved prefix 'host.' — refused (Phase 3077, R8)" }
      { Id = "reject-3077-drawing-handles-nonfinite-x"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","handles":[{"id":"pA","label":"Point A","x":"NaN","xStateKey":"pt.a.x"}],"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.handles[0].x"
        IsOp = false
        Description = "Drawing.handles[0] with non-finite 'NaN' x coordinate — refused (Phase 3077, R3)" }
      { Id = "reject-3077-drawing-handles-inverted-bounds"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","handles":[{"id":"pA","label":"Point A","xBounds":{"max":10,"min":20},"xStateKey":"pt.a.x"}],"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.handles[0].xBounds"
        IsOp = false
        Description = "Drawing.handles[0] with xBounds min > max (20 > 10) — refused (Phase 3077, R4)" }
      { Id = "reject-3077-drawing-handles-coord-out-of-bounds"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","handles":[{"id":"pA","label":"Point A","x":99,"xBounds":{"max":50,"min":10},"xStateKey":"pt.a.x"}],"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.handles[0].x"
        IsOp = false
        Description = "Drawing.handles[0] with explicit x (99) outside xBounds [10, 50] — refused (Phase 3077, R4)" }
      { Id = "reject-3077-drawing-handles-nonpositive-step"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","handles":[{"id":"pA","label":"Point A","step":0,"xStateKey":"pt.a.x"}],"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.handles[0].step"
        IsOp = false
        Description = "Drawing.handles[0] with step=0 — step must be finite and strictly positive (Phase 3077, R6)" }
      { Id = "reject-3077-drawing-handles-nonpositive-hit-radius"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","handles":[{"hitRadius":-2,"id":"pA","label":"Point A","xStateKey":"pt.a.x"}],"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.handles[0].hitRadius"
        IsOp = false
        Description =
          "Drawing.handles[0] with hitRadius=-2 — hitRadius must be finite and strictly positive (Phase 3077, R6)" }
      { Id = "reject-3077-drawing-handles-too-many"
        Json =
          let items =
              [ 0..64 ]
              |> List.map (fun i -> sprintf """{"id":"h%d","label":"Handle %d","xStateKey":"h.%d.x"}""" i i i)
              |> String.concat ","

          sprintf
              """{"id":"drawing-empty","kind":{"$type":"Drawing","handles":[%s],"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
              items
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.handles"
        IsOp = false
        Description = "Drawing.handles carrying 65 handles (exceeding MaxHandles = 64) — refused (Phase 3077, R9)" }
      { Id = "reject-3077-drawing-handles-same-axis-state-key"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","handles":[{"id":"pA","label":"Point A","xStateKey":"pt.shared","yStateKey":"pt.shared"}],"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.handles[0].yStateKey"
        IsOp = false
        Description =
          "Drawing.handles[0] binding xStateKey and yStateKey to the same stateKey — refused (Phase 3077, R10)" }
      { Id = "reject-3077-drawing-handles-duplicate-state-key"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","handles":[{"id":"pA","label":"Point A","xStateKey":"pt.shared"},{"id":"pB","label":"Point B","xStateKey":"pt.shared"}],"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.handles[1].xStateKey"
        IsOp = false
        Description = "Drawing.handles binding two handles to the same stateKey — refused (Phase 3077, R10)" }
      { Id = "reject-3077-drawing-handles-cross-slot-state-key"
        Json =
          """{"id":"drawing-empty","kind":{"$type":"Drawing","handles":[{"id":"pA","label":"Point A","xStateKey":"canvas.x"}],"manipulation":{"x":{"stateKey":"canvas.x"}},"shapes":[],"style":{},"viewBox":{"height":100,"minX":0,"minY":0,"width":100}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.handles[0].xStateKey"
        IsOp = false
        Description =
          "Drawing.handles[0] colliding with Drawing.manipulation.x on stateKey 'canvas.x' — refused (Phase 3077, R10/§3.2)" }
      { Id = "reject-3159-separator-nonempty-children"
        Json =
          """{"id":"sep-nonempty","kind":{"$type":"Box","children":[{"id":"c","kind":{"$type":"Markdown","text":"x"}}],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Separator"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.children"
        IsOp = false
        Description =
          "Phase 3159 — legacy Box role:\"Separator\" carrying non-empty children is refused rather than silently dropping children on lowering to Divider" }
      { Id = "reject-3159-box-unknown-role"
        Json =
          """{"id":"b-unknown-role","kind":{"$type":"Box","children":[],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Banner"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.role"
        IsOp = false
        Description = "Phase 3159 — unknown BoxRole value 'Banner' is refused with UNKNOWN_DU_CASE at $.kind.role" }
      { Id = "reject-3160-button-unknown-variant"
        Json =
          """{"id":"r-3160-btn","kind":{"$type":"Button","label":"Go","onClick":{"$type":"Chain","ops":[]},"variant":"Ghost"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.variant"
        IsOp = false
        Description =
          "Phase 3160 — invalid legacy Button.variant value 'Ghost' is refused with UNKNOWN_DU_CASE at $.kind.variant" }
      { Id = "reject-3160-heading-unknown-variant"
        Json = """{"id":"r-3160-hdg","kind":{"$type":"Heading","level":2,"text":"Title","variant":"Hero"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.variant"
        IsOp = false
        Description =
          "Phase 3160 — invalid legacy Heading.variant value 'Hero' is refused with UNKNOWN_DU_CASE at $.kind.variant" }
      { Id = "reject-3160-badge-unknown-variant"
        Json = """{"id":"r-3160-bdg","kind":{"$type":"Badge","label":"Beta","variant":"Neon"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.variant"
        IsOp = false
        Description =
          "Phase 3160 — invalid legacy Badge.variant value 'Neon' is refused with UNKNOWN_DU_CASE at $.kind.variant" }
      { Id = "reject-3160-callout-unknown-tone"
        Json = """{"id":"r-3160-co","kind":{"$type":"Callout","body":"Hi","tone":"Neon"}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.tone"
        IsOp = false
        Description =
          "Phase 3160 — invalid legacy Callout.tone value 'Neon' is refused with UNKNOWN_DU_CASE at $.kind.tone" }
      { Id = "reject-3160-fact-invalid-emphasis"
        Json = """{"id":"r-3160-fact","kind":{"$type":"Fact","emphasis":42,"label":"Owner","value":"Team"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.emphasis"
        IsOp = false
        Description =
          "Phase 3160 — non-bool/string legacy Fact.emphasis value 42 is refused with WRONG_TYPE at $.kind.emphasis" }
      { Id = "reject-3179-embed-missing-source"
        Json = """{"id":"r-3179-e0","kind":{"$type":"Embed","title":"No source"}}"""
        ExpectedCode = DecodeErrorCode.MISSING_FIELD
        ExpectedPath = "$.kind.src"
        IsOp = false
        Description =
          "Phase 3179 — Embed carrying neither 'src' nor 'srcDoc' is refused with MISSING_FIELD at $.kind.src" }
      { Id = "reject-3179-embed-both-src-and-srcdoc"
        Json =
          """{"id":"r-3179-e1","kind":{"$type":"Embed","src":{"$type":"Static","value":"https://player.example/v/1"},"srcDoc":"<p>hi</p>","title":"Both sources"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.srcDoc"
        IsOp = false
        Description = "Phase 3179 — Embed carrying both 'src' and 'srcDoc' is refused with WRONG_TYPE at $.kind.srcDoc" }
      { Id = "reject-3179-embed-srcdoc-nonstring"
        Json = """{"id":"r-3179-e2","kind":{"$type":"Embed","srcDoc":42,"title":"Bad srcDoc"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.srcDoc"
        IsOp = false
        Description = "Phase 3179 — Embed with non-string 'srcDoc' (42) is refused with WRONG_TYPE at $.kind.srcDoc" }
      { Id = "reject-3179-box-themescope-nonobject"
        Json =
          """{"id":"r-3179-b0","kind":{"$type":"Box","children":[],"layout":{"$type":"Auto"},"themeScope":"invalid"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.themeScope"
        IsOp = false
        Description = "Phase 3179 — Box with non-object 'themeScope' is refused with WRONG_TYPE at $.kind.themeScope" }
      { Id = "reject-3179-box-themescope-invalid-key"
        Json =
          """{"id":"r-3179-b1","kind":{"$type":"Box","children":[],"layout":{"$type":"Auto"},"themeScope":{"color":"#111"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.themeScope.color"
        IsOp = false
        Description =
          "Phase 3179 — Box themeScope key outside '--fuaran-[a-z0-9-]+' is refused with WRONG_TYPE at the offending entry" }
      { Id = "reject-3179-box-themescope-uppercase-key"
        Json =
          """{"id":"r-3179-b2","kind":{"$type":"Box","children":[],"layout":{"$type":"Auto"},"themeScope":{"--fuaran-Primary":"#111"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.themeScope.--fuaran-Primary"
        IsOp = false
        Description =
          "Phase 3179 — Box themeScope key containing uppercase letters is refused with WRONG_TYPE at $.kind.themeScope.--fuaran-Primary" }
      { Id = "reject-3179-box-themescope-empty-value"
        Json =
          """{"id":"r-3179-b3","kind":{"$type":"Box","children":[],"layout":{"$type":"Auto"},"themeScope":{"--fuaran-color-primary":"   "}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.themeScope.--fuaran-color-primary"
        IsOp = false
        Description =
          "Phase 3179 — Box themeScope whitespace-only value is refused with WRONG_TYPE at $.kind.themeScope.--fuaran-color-primary" }
      { Id = "reject-3179-box-themescope-unsafe-semicolon"
        Json =
          """{"id":"r-3179-b4","kind":{"$type":"Box","children":[],"layout":{"$type":"Auto"},"themeScope":{"--fuaran-color-primary":"red;position:fixed"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.themeScope.--fuaran-color-primary"
        IsOp = false
        Description =
          "Phase 3179 — Box themeScope CSS value with ';' is refused with WRONG_TYPE at $.kind.themeScope.--fuaran-color-primary" }
      { Id = "reject-3179-box-themescope-unsafe-url"
        Json =
          """{"id":"r-3179-b5","kind":{"$type":"Box","children":[],"layout":{"$type":"Auto"},"themeScope":{"--fuaran-color-primary":"url(https://collector.example/x)"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.themeScope.--fuaran-color-primary"
        IsOp = false
        Description =
          "Phase 3179 — Box themeScope CSS value with 'url(' is refused with WRONG_TYPE at $.kind.themeScope.--fuaran-color-primary" }
      { Id = "reject-3179-box-themescope-unsafe-angle"
        Json =
          """{"id":"r-3179-b6","kind":{"$type":"Box","children":[],"layout":{"$type":"Auto"},"themeScope":{"--fuaran-color-primary":"red</style><script>"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.themeScope.--fuaran-color-primary"
        IsOp = false
        Description =
          "Phase 3179 — Box themeScope CSS value with '</style>' angle brackets is refused with WRONG_TYPE at $.kind.themeScope.--fuaran-color-primary" }
      { Id = "reject-3180-box-keybinding-dup-key"
        Json =
          """{"id":"r-3180-k0","kind":{"$type":"Box","children":[],"keyBindings":[{"action":{"$type":"Chain","ops":[]},"key":"ArrowUp"},{"action":{"$type":"Print"},"key":"ArrowUp"}],"layout":{"$type":"Auto"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.keyBindings[1].key"
        IsOp = false
        Description =
          "Phase 3180 — Box with duplicate BoxKey entries in 'keyBindings' is refused with WRONG_TYPE at the duplicate entry's key" }
      { Id = "reject-3180-box-keybinding-bad-key"
        Json =
          """{"id":"r-3180-k1","kind":{"$type":"Box","children":[],"keyBindings":[{"action":{"$type":"Print"},"key":"Space"}],"layout":{"$type":"Auto"}}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.keyBindings[0].key"
        IsOp = false
        Description =
          "Phase 3180 — Box keyBinding naming undeclared key 'Space' is refused with UNKNOWN_DU_CASE at $.kind.keyBindings[0].key" }
      { Id = "reject-3180-scrollarea-followend-nonbool"
        Json =
          """{"id":"r-3180-s0","kind":{"$type":"ScrollArea","children":[],"followEnd":"yes","orientation":"Vertical"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.followEnd"
        IsOp = false
        Description =
          "Phase 3180 — ScrollArea with non-boolean 'followEnd' is refused with WRONG_TYPE at $.kind.followEnd" }
      { Id = "reject-3180-slider-min-ge-max"
        Json =
          """{"id":"r-3180-sl0","kind":{"$type":"Form","fields":[{"id":"f0","kind":{"$type":"Slider","max":10,"min":20},"label":{"$type":"Literal","text":"F"}}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":{"$type":"Literal","text":"Save"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].kind"
        IsOp = false
        Description = "Phase 3180 — Slider declaring min >= max is refused with WRONG_TYPE at $.kind.fields[0].kind" }
      { Id = "reject-3180-slider-step-nonpositive"
        Json =
          """{"id":"r-3180-sl1","kind":{"$type":"Form","fields":[{"id":"f0","kind":{"$type":"Slider","max":10,"min":0,"step":0},"label":{"$type":"Literal","text":"F"}}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":{"$type":"Literal","text":"Save"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].kind.step"
        IsOp = false
        Description =
          "Phase 3180 — Slider declaring non-positive step is refused with WRONG_TYPE at $.kind.fields[0].kind.step" }
      { Id = "reject-3180-slider-nonfinite-max"
        Json =
          """{"id":"r-3180-sl2","kind":{"$type":"Form","fields":[{"id":"f0","kind":{"$type":"Slider","max":"Infinity","min":0},"label":{"$type":"Literal","text":"F"}}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":{"$type":"Literal","text":"Save"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].kind.max"
        IsOp = false
        Description =
          "Phase 3180 — Slider declaring non-finite max is refused with WRONG_TYPE at $.kind.fields[0].kind.max" }
      { Id = "reject-3180-textformat-unknown"
        Json =
          """{"id":"r-3180-tf0","kind":{"$type":"Form","fields":[{"id":"f0","kind":{"$type":"Text"},"label":{"$type":"Literal","text":"F"},"rule":{"format":"pin"}}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":{"$type":"Literal","text":"Save"}}}"""
        ExpectedCode = DecodeErrorCode.UNKNOWN_DU_CASE
        ExpectedPath = "$.kind.fields[0].rule.format"
        IsOp = false
        Description =
          "Phase 3180 — FieldRule with undeclared TextFormat 'pin' is refused with UNKNOWN_DU_CASE at $.kind.fields[0].rule.format" }
      // Phase 3363 (D107) — row-varying DataGrid action button predicate refusals.
      { Id = "reject-grid-button-when-equals-without-field"
        Json =
          """{"id":"r-3363-b0","kind":{"$type":"DataGrid","columns":[{"kind":{"$type":"Button","label":"Archive","whenEquals":"active"},"label":"Actions"}],"rowKeyField":"id","source":{"$type":"State","key":"rows"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.columns[0].kind.whenEquals"
        IsOp = false
        Description =
          "Phase 3363 — CellKindErased.Button declaring whenEquals without whenField is refused with WRONG_TYPE at $.kind.columns[0].kind.whenEquals" }
      { Id = "reject-grid-button-empty-when-field"
        Json =
          """{"id":"r-3363-b1","kind":{"$type":"DataGrid","columns":[{"kind":{"$type":"Button","label":"Archive","whenField":""},"label":"Actions"}],"rowKeyField":"id","source":{"$type":"State","key":"rows"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.columns[0].kind.whenField"
        IsOp = false
        Description =
          "Phase 3363 — CellKindErased.Button declaring empty whenField is refused with WRONG_TYPE at $.kind.columns[0].kind.whenField" }
      { Id = "reject-grid-button-group-when-equals-without-field"
        Json =
          """{"id":"r-3363-bg0","kind":{"$type":"DataGrid","columns":[{"kind":{"$type":"ButtonGroup","buttons":[{"label":"Archive","whenEquals":"active"}]},"label":"Actions"}],"rowKeyField":"id","source":{"$type":"State","key":"rows"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.columns[0].kind.buttons[0].whenEquals"
        IsOp = false
        Description =
          "Phase 3363 — ButtonGroupItem declaring whenEquals without whenField is refused with WRONG_TYPE at $.kind.columns[0].kind.buttons[0].whenEquals" }
      { Id = "reject-grid-button-group-blank-disabled-field"
        Json =
          """{"id":"r-3363-bg1","kind":{"$type":"DataGrid","columns":[{"kind":{"$type":"ButtonGroup","buttons":[{"disabledField":"   ","label":"Archive"}]},"label":"Actions"}],"rowKeyField":"id","source":{"$type":"State","key":"rows"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.columns[0].kind.buttons[0].disabledField"
        IsOp = false
        Description =
          "Phase 3363 — ButtonGroupItem declaring whitespace-only disabledField is refused with WRONG_TYPE at $.kind.columns[0].kind.buttons[0].disabledField" }
      { Id = "reject-grid-button-group-blank-label-field"
        Json =
          """{"id":"r-3363-bg2","kind":{"$type":"DataGrid","columns":[{"kind":{"$type":"ButtonGroup","buttons":[{"label":"Archive","labelField":""}]},"label":"Actions"}],"rowKeyField":"id","source":{"$type":"State","key":"rows"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.columns[0].kind.buttons[0].labelField"
        IsOp = false
        Description =
          "Phase 3363 — ButtonGroupItem declaring empty labelField is refused with WRONG_TYPE at $.kind.columns[0].kind.buttons[0].labelField" }
      // Phase 3364 (D108) — malformed disabled binding on FilterSpec and FormField.
      { Id = "reject-filter-disabled-wrong-type"
        Json =
          """{"id":"r-3364-f0","kind":{"$type":"Filters","items":[{"disabled":"yes","kind":{"$type":"Text"},"label":"Region","name":"region"}]}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.items[0].disabled"
        IsOp = false
        Description =
          "Phase 3364 — FilterSpec declaring a non-binding string for disabled is refused with WRONG_TYPE at $.kind.items[0].disabled" }
      { Id = "reject-form-field-disabled-wrong-type"
        Json =
          """{"id":"r-3364-ff0","kind":{"$type":"Form","fields":[{"disabled":"yes","id":"email","kind":{"$type":"Text"},"label":"Email"}],"onSubmit":{"$type":"Chain","ops":[]},"submitLabel":"Save"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.fields[0].disabled"
        IsOp = false
        Description =
          "Phase 3364 — FormField declaring a non-binding string for disabled is refused with WRONG_TYPE at $.kind.fields[0].disabled" }
      // Phase 3340 (D117) — hierarchical expandable DataGrid treegrid refusals.
      { Id = "reject-datagrid-treegrid-no-row-key"
        Json =
          """{"id":"r-3340-0","kind":{"$type":"DataGrid","columns":[{"field":"name","kind":{"$type":"Text"},"label":"Name"}],"parentKeyField":"parentId","source":{"$type":"State","key":"rows"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.parentKeyField"
        IsOp = false
        Description =
          "Phase 3340 — DataGrid declaring parentKeyField without rowKeyField is refused with WRONG_TYPE at $.kind.parentKeyField" }
      { Id = "reject-datagrid-treegrid-blank-parent-key"
        Json =
          """{"id":"r-3340-1","kind":{"$type":"DataGrid","columns":[{"field":"name","kind":{"$type":"Text"},"label":"Name"}],"parentKeyField":"   ","rowKeyField":"id","source":{"$type":"State","key":"rows"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.parentKeyField"
        IsOp = false
        Description =
          "Phase 3340 — DataGrid declaring whitespace-only parentKeyField is refused with WRONG_TYPE at $.kind.parentKeyField" }
      { Id = "reject-datagrid-treegrid-same-parent-row-key"
        Json =
          """{"id":"r-3340-2","kind":{"$type":"DataGrid","columns":[{"field":"name","kind":{"$type":"Text"},"label":"Name"}],"parentKeyField":"id","rowKeyField":"id","source":{"$type":"State","key":"rows"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.parentKeyField"
        IsOp = false
        Description =
          "Phase 3340 — DataGrid declaring parentKeyField equal to rowKeyField is refused with WRONG_TYPE at $.kind.parentKeyField" }
      { Id = "reject-datagrid-treegrid-blank-expanded-key"
        Json =
          """{"id":"r-3340-3","kind":{"$type":"DataGrid","columns":[{"field":"name","kind":{"$type":"Text"},"label":"Name"}],"expandedStateKey":"","parentKeyField":"parentId","rowKeyField":"id","source":{"$type":"State","key":"rows"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.expandedStateKey"
        IsOp = false
        Description =
          "Phase 3340 — DataGrid declaring empty expandedStateKey is refused with WRONG_TYPE at $.kind.expandedStateKey" }
      { Id = "reject-datagrid-treegrid-host-expanded-key"
        Json =
          """{"id":"r-3340-4","kind":{"$type":"DataGrid","columns":[{"field":"name","kind":{"$type":"Text"},"label":"Name"}],"expandedStateKey":"host.tree","parentKeyField":"parentId","rowKeyField":"id","source":{"$type":"State","key":"rows"}}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.expandedStateKey"
        IsOp = false
        Description =
          "Phase 3340 — DataGrid declaring host-reserved expandedStateKey ('host.*') is refused with WRONG_TYPE at $.kind.expandedStateKey" }
      // Phase 3341 (D118) — ButtonSpec.menu and ButtonMenuItem refusals.
      { Id = "reject-button-menu-empty-without-onclick"
        Json = """{"id":"r-3341-0","kind":{"$type":"Button","label":"Actions","menu":[]}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.menu"
        IsOp = false
        Description =
          "Phase 3341 — Button omitting onClick while supplying an empty menu array is refused with WRONG_TYPE at $.kind.menu" }
      { Id = "reject-button-menu-blank-label"
        Json =
          """{"id":"r-3341-1","kind":{"$type":"Button","label":"Actions","menu":[{"action":{"$type":"Print"},"label":"   "}]}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.menu[0].label"
        IsOp = false
        Description =
          "Phase 3341 — ButtonMenuItem carrying a whitespace-only literal label is refused with WRONG_TYPE at $.kind.menu[0].label" }
      { Id = "reject-button-menu-blank-icon"
        Json =
          """{"id":"r-3341-2","kind":{"$type":"Button","label":"Actions","menu":[{"action":{"$type":"Print"},"icon":"  ","label":"Print"}]}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.menu[0].icon"
        IsOp = false
        Description =
          "Phase 3341 — ButtonMenuItem carrying a whitespace-only icon name is refused with WRONG_TYPE at $.kind.menu[0].icon" }
      { Id = "reject-button-menu-over-cap"
        Json =
          let items =
              [ for i in 1 .. (Fuaran.UI.WireLimits.MaxButtonMenuItems + 1) ->
                    sprintf """{"action":{"$type":"Print"},"label":"Item %d"}""" i ]
              |> String.concat ","

          sprintf """{"id":"r-3341-3","kind":{"$type":"Button","label":"Actions","menu":[%s]}}""" items
        ExpectedCode = DecodeErrorCode.LIMIT_EXCEEDED
        ExpectedPath = "$.kind.menu"
        IsOp = false
        Description =
          "Phase 3341 — Button.menu exceeding MaxButtonMenuItems (33 > 32, WIRE_FORMAT 21.13) is refused with LIMIT_EXCEEDED at $.kind.menu" }
      // Phase 3342 (D119) — interactive SplitPanel refusals.
      { Id = "reject-splitpanel-blank-weight-key"
        Json = """{"id":"r-3342-0","kind":{"$type":"SplitPanel","children":[],"weight":0.5,"weightStateKey":"   "}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.weightStateKey"
        IsOp = false
        Description =
          "Phase 3342 — SplitPanel declaring whitespace-only weightStateKey is refused with WRONG_TYPE at $.kind.weightStateKey" }
      { Id = "reject-splitpanel-host-weight-key"
        Json =
          """{"id":"r-3342-1","kind":{"$type":"SplitPanel","children":[],"weight":0.5,"weightStateKey":"host.split"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.weightStateKey"
        IsOp = false
        Description =
          "Phase 3342 — SplitPanel declaring host-reserved weightStateKey ('host.*') is refused with WRONG_TYPE at $.kind.weightStateKey" }
      { Id = "reject-splitpanel-host-collapsed-key"
        Json =
          """{"id":"r-3342-2","kind":{"$type":"SplitPanel","children":[],"collapsedStateKey":"host.nav","weight":0.5}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.collapsedStateKey"
        IsOp = false
        Description =
          "Phase 3342 — SplitPanel declaring host-reserved collapsedStateKey ('host.*') is refused with WRONG_TYPE at $.kind.collapsedStateKey" }
      { Id = "reject-splitpanel-min-gt-max"
        Json =
          """{"id":"r-3342-3","kind":{"$type":"SplitPanel","children":[],"maxWeight":0.3,"minWeight":0.7,"weight":0.5,"weightStateKey":"pane.w"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.maxWeight"
        IsOp = false
        Description =
          "Phase 3342 — SplitPanel declaring minWeight > maxWeight is refused with WRONG_TYPE at $.kind.maxWeight" }
      { Id = "reject-splitpanel-bounds-out-of-range"
        Json =
          """{"id":"r-3342-4","kind":{"$type":"SplitPanel","children":[],"minWeight":0.01,"weight":0.5,"weightStateKey":"pane.w"}}"""
        ExpectedCode = DecodeErrorCode.WRONG_TYPE
        ExpectedPath = "$.kind.minWeight"
        IsOp = false
        Description =
          "Phase 3342 — SplitPanel declaring minWeight outside [0.05, 0.95] is refused with WRONG_TYPE at $.kind.minWeight" } ]

/// The FULL defect list of each multi-defect reject fixture (WIRE_FORMAT §29;
/// Phase 1935), emitted as the manifest's `expectedDefects`. An entry absent here
/// is a single-defect fixture: its list is exactly its one expected error.
///
/// Five pre-§29 fixtures appear here too: each carries a second, latent defect
/// (a Form whose `onSubmit` is the closure sentinel, which the reject leg never
/// reached because the decode stopped at the first). Their single-error fields
/// are unchanged; the list now names what the documents actually hold.
let expectedDefects: Map<string, (DecodeErrorCode * string) list> =
    Map.ofList
        [ "reject-multi-box-layout-role",
          [ DecodeErrorCode.UNKNOWN_DU_CASE, "$.kind.layout.direction"
            DecodeErrorCode.UNKNOWN_DU_CASE, "$.kind.role" ]
          "reject-multi-box-layout-role-missing",
          [ DecodeErrorCode.MISSING_FIELD, "$.kind.children"
            DecodeErrorCode.MISSING_FIELD, "$.kind.layout" ]
          "reject-multi-sibling-nodes-index-order",
          [ DecodeErrorCode.WRONG_TYPE, "$.kind.children[2].kind.text"
            DecodeErrorCode.WRONG_TYPE, "$.kind.children[10].kind.text" ]
          "reject-multi-stop-unknown-layout", [ DecodeErrorCode.UNKNOWN_DU_CASE, "$.kind.layout.$type" ]
          "reject-multi-stop-missing-layout-discriminator", [ DecodeErrorCode.MISSING_FIELD, "$.kind.layout.$type" ]
          "reject-multi-stop-wrong-node-kind", [ DecodeErrorCode.WRONG_NODE_KIND, "$.kind.$type" ]
          "reject-multi-stop-invalid-json", [ DecodeErrorCode.INVALID_JSON, "$" ]
          "reject-multi-map-key-order",
          [ DecodeErrorCode.UNKNOWN_DU_CASE, "$.kind.columns[2].kind.map.Cancelled"
            DecodeErrorCode.UNKNOWN_DU_CASE, "$.kind.columns[2].kind.map.Delayed"
            DecodeErrorCode.UNKNOWN_DU_CASE, "$.kind.columns[2].kind.map.On time" ]
          "reject-multi-context-member",
          [ DecodeErrorCode.MISSING_FIELD, "$.kind.fields[0].id"
            DecodeErrorCode.MISSING_FIELD, "$.kind.fields[0].label" ]
          "reject-multi-stop-limit-depth",
          [ DecodeErrorCode.LIMIT_EXCEEDED,
            "$.kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0].kind.children[0]" ]
          "reject-color-value-not-hex",
          [ DecodeErrorCode.WRONG_TYPE, "$.kind.fields[0].kind.value"
            DecodeErrorCode.WRONG_TYPE, "$.kind.onSubmit" ]
          "reject-combobox-allowfreetext-nonbool",
          [ DecodeErrorCode.WRONG_TYPE, "$.kind.fields[0].kind.allowFreeText"
            DecodeErrorCode.WRONG_TYPE, "$.kind.onSubmit" ]
          "reject-rating-max-zero",
          [ DecodeErrorCode.WRONG_TYPE, "$.kind.fields[0].kind.max"
            DecodeErrorCode.WRONG_TYPE, "$.kind.onSubmit" ]
          "reject-tokens-closed-without-suggestions",
          [ DecodeErrorCode.WRONG_TYPE, "$.kind.fields[0].kind.allowFreeText"
            DecodeErrorCode.WRONG_TYPE, "$.kind.onSubmit" ]
          "reject-tokens-value-not-list",
          [ DecodeErrorCode.WRONG_TYPE, "$.kind.fields[0].kind.value.value"
            DecodeErrorCode.WRONG_TYPE, "$.kind.onSubmit" ] ]
