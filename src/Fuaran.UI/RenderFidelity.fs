module Fuaran.UI.RenderFidelity

// ============================================================================
//  The render-fidelity manifest (Phase 442) — the declared, per-NodeKind
//  answer to "which render tiers exist for this kind, what does the
//  parity-checked fallback pin, and what is declared client-only rich?".
//
//  The tiers themselves are not new. They were pinned by the shipped fidelity
//  contracts — the overlay/overflow contract (Phase 289), the deterministic
//  `<pre><code>` + client-only highlight seam (290), the one deterministic GFM
//  renderer (292), and the MathML/escaped-source floor + client-only KaTeX
//  (293/658) — and they have lived in prose ever since: WIRE_FORMAT §3.2,
//  §14, and `fuaran-dotnet/docs/SSR.md`. Prose is not derivable. A consumer
//  that wants to SAY which tier it is delivering for a given node (a fidelity
//  badge, a certification report, a degradation ladder) had to hand-annotate,
//  and a hand annotation is a second source of truth that drifts silently.
//
//  This table makes the existing contract explicit and machine-readable. It
//  changes no wire byte and no renderer behaviour: every row TRANSCRIBES what
//  already ships. It is emitted as the corpus-root artefact
//  `render-fidelity.json` beside `schema.json`, and the completeness test
//  asserts one row per canonical wire kind — the Phase 430 capability-table
//  discipline applied to fidelity, so the class cannot silently grow.
//
//  Placement note (the same call Phase 430 made for `SlotCapability`): the
//  table lands in `Fuaran.UI` rather than `Fuaran.UI.Validator`. The Validator
//  is a build-time F# AST walker; this declaration is read by renderers, host
//  tiers and the emitted artefact alike, and must stay Fable-compatible.
// ============================================================================

open Fuaran.UI.Types

/// The third tier: what a client-only pass adds on top of the parity-checked
/// fallback, and whether it may touch the hydrated DOM.
///
/// The distinction is load-bearing. `ClientOnly` REPLACES or upgrades the
/// floor's DOM after hydration and is therefore deliberately outside every
/// byte-diff (cross-host and SSR-CSR alike). `Behavioural` attaches behaviour
/// at hydration and must NOT alter the hydrated DOM — it cannot cause a
/// mismatch by construction, which is exactly why the overlay contract admits
/// focus management while refusing a portal.
[<RequireQualifiedAccess>]
type RichTier =
    /// No client-only tier. The parity-checked render IS the whole render.
    | None
    /// Additive behaviour attached on hydration that does not alter the
    /// hydrated DOM (focus traps, keyboard navigation, event handlers on an
    /// otherwise inert control).
    | Behavioural of enhancement: string * seam: string
    /// A declared client-only render that changes the DOM after hydration, and
    /// is excluded from every parity comparison by contract.
    | ClientOnly of technique: string * seam: string

/// A RENDER OBLIGATION a conformant host owes for a kind (Phase 1105) — one
/// member of a CLOSED vocabulary of checkable claims.
///
/// The distinction from the `Fallback` prose beside it is the whole point. That
/// prose is a paragraph: complete, normative, and unfalsifiable by a machine, so
/// a host can render the kind, pass every byte-parity fixture, and still have
/// silently dropped an obligation the paragraph states. (The one media defect
/// the Rust compiler could not catch was exactly that — a boolean site, not a
/// missing arm.) These claims are the checkable REMAINDER: each names one
/// consequence a host's own render suite can assert in emitted output, and each
/// is bound to the spec section that states it.
///
/// The set is closed on purpose. A host reads the manifest, matches each claim
/// it knows, and reports every claim it does NOT — so a new obligation lands in
/// every adopting host as an unasserted claim rather than as a paragraph nobody
/// re-read. It is deliberately NOT a free-form string: an open vocabulary would
/// let a host silently accept a claim it has no checker for.
[<RequireQualifiedAccess>]
type ObligationClaim =
    /// An accessible name is emitted on EVERY instance of the kind — never only
    /// where an author supplied a decorative-looking value.
    | AccessibleNameAlways
    /// `autoplay` is emitted only together with `muted`; neither appears alone.
    | AutoplayMutedPairing
    /// A variant that declares no autoplay slot emits no autoplay pathway of any
    /// kind — not the attribute, not its paired companion.
    | NoAutoplayPathway
    /// A secondary source the URL-scheme + egress floor refuses is DROPPED
    /// rather than emitted at the refusal URL.
    | RefusedSourceDropped
    /// The alternative-text attribute is emitted always, the empty string
    /// included — an absent attribute and an empty one are different claims to
    /// assistive technology.
    | AltAlwaysEmitted
    /// A declared expansion emits a real, working anchor to the full-size asset
    /// — the affordance survives with no script at all.
    | AnchorAffordanceOnExpandable
    /// A source the egress floor refused emits NO affordance: an expansion that
    /// cannot be honoured is worse than none.
    | RefusedSrcNoAffordance
    /// The caption sits OUTSIDE the expansion anchor, so the caption text is not
    /// part of the link target.
    | FigureCaptionOutsideLink
    /// Responsive candidates are emitted in ascending width order, and a
    /// candidate the egress floor refuses is dropped rather than emitted.
    | SrcSetAscendingByWidth
    /// An unregistered `Custom` node for which a CONTRACT CARD is available
    /// renders a labelled placeholder derived from that card — the component
    /// identity, the card's summary, and a machine-readable verdict marker — and
    /// never a blank, never a guess. Where no card is available the placeholder
    /// is unchanged.
    | UnregisteredCustomLabelled
    /// Repeated children are emitted in the AUTHORED order the wire carries,
    /// never re-sorted - the order is content, not a candidate list an algorithm
    /// picks from.
    | AuthoredChildOrder
    /// At most one repeated child per declared kind carries the default marker;
    /// a later duplicate election is emitted WITHOUT it rather than producing
    /// two defaults the user agent must choose between.
    | SingleDefaultPerKind
    /// A declared transcript renders as a disclosure beside the transport,
    /// carrying its own accessible name - never inside an element that would
    /// hide it, and never as an unnamed toggle.
    | TranscriptDisclosureNamed
    /// The sandbox declaration is emitted on EVERY instance — empty when the
    /// document grants nothing — and the relaxation tokens emitted across every
    /// attribute that carries one are EXACTLY the declared set, de-duplicated
    /// and in the vocabulary's declaration order. Omitting the attribute on a
    /// permissionless instance would be the same markup as no sandbox at all,
    /// and emitting a token nobody declared would make the declaration advisory.
    | SandboxAlwaysExactlyDeclared
    /// A PRIMARY source the egress floor refuses omits the source attribute
    /// entirely rather than substituting the refusal URL — a browsing context
    /// pointed at a refusal URL renders that document, where one with no source
    /// is a well-defined empty context that fetches nothing. The refusal is
    /// still recorded in the emitted markup.
    | RefusedEmbedSourceOmitted
    /// Every declared ingress route is ADDITIONAL: the file picker and its label
    /// are emitted whatever gestures the document declares, so the
    /// keyboard-accessible route survives and a no-script host renders a working
    /// upload. A host that replaced the picker with a drop zone would leave a
    /// pointer-only control behind, and a static one would leave no control at
    /// all.
    | PickerAlwaysPresent
    /// `aria-modal="true"` is emitted for the BLOCKING modality and for nothing
    /// else. The attribute tells assistive technology that the rest of the page
    /// is inert; on a non-blocking anchored surface that statement is false, and
    /// a false inertness claim is worse than none — a reader is told the page
    /// behind is unavailable when it is fully interactive. `role="dialog"` is
    /// carried by both, so the claim is about the attribute, not the role.
    | AriaModalOnlyWhenBlocking
    /// Every DECLARED upload ceiling is recorded as READ, and never by VALUE
    /// (Phase 1548). This floor degrades entirely — HTML has no attribute for a
    /// byte ceiling, and `multiple` is a boolean rather than a count — so a
    /// static host emits the plain picker and marks each declared ceiling with a
    /// `data-fuaran-upload-max-bytes` / `data-fuaran-upload-max-files` attribute
    /// saying only that the declaration was read. The value is withheld
    /// deliberately: nothing on this path can act on the number, so emitting it
    /// would invite a reader to believe this tier enforces it. Both directions
    /// are the claim — an undeclared ceiling emits no marker.
    | CeilingRecordedNeverEnforced
    /// A declared text direction is EMITTED on the element carrying the node's
    /// run, so the run resolves in the declared direction rather than from its
    /// own characters (Phase 1696, the `style.direction` trait, §3.1 rule 1).
    | DeclaredDirectionEmitted
    /// A declared run is ISOLATED from the surrounding bidirectional context.
    /// Direction without isolation is half the contract: the value reads
    /// correctly and the text around it is reordered (§3.1 rule 2).
    | DeclaredRunIsolated
    /// A DECLARATION wins over any direction the host would otherwise infer or
    /// inherit for that node. The inference exists for values whose direction is
    /// unknown; the declaration exists for the values it gets wrong (§3.1 rule 3).
    | DeclarationWinsOverInference
    /// The identity value of a declaration is the ABSENCE of one: a node
    /// declaring it renders byte-identically to the same node omitting the
    /// member (§3.1 rule 4).
    | AutoIsNoDeclaration
    /// NO further behaviour is derived from the declaration - not a layout side,
    /// not a locale, not a text alignment, and not a direction for the node's
    /// descendants beyond the receiving surface's own inheritance (§3.1 rule 5).
    | NoDerivedDirectionBehaviour
    /// A rendered grid row carries the interactive-row class ONLY where the grid
    /// declares a row action, so the pointer affordance the reference stylesheet
    /// keys on that class promises a click exactly where the document declared
    /// one - and a grid declaring none carries it on no row at all (§3.6.24).
    | InteractiveRowOnlyWithAction
    /// A resolved float SEQUENCE yields exactly one reading per element: an
    /// element the host cannot read as a number reads as the non-finite
    /// sentinel, and neither shortens the series nor suppresses the rest of it
    /// (Phase 1704, §24.7). A series index is a POSITION, so a dropped element
    /// slides every later reading one place left and the picture stays entirely
    /// plausible while being wrong.
    | FloatSeqReadsElementWise
    /// The element accept set at a float-sequence slot is §7's and is CLOSED: a
    /// JSON number, or one of the three quoted sentinel spellings. No other
    /// spelling of a number - a decimal string such as `"3.5"` included - is
    /// read as one (Phase 1704, §24.7). Accepting whatever the host's own float
    /// parser accepts would make the accept set the RUNTIME's rather than the
    /// format's, and would contradict the decode path at the same slot, which
    /// refuses exactly those spellings.
    | FloatSeqAcceptSetClosed

/// The stable wire token for a claim. This is what the artefact carries and what
/// a host's checker registry is keyed by, so it may not change without a version
/// — the `match` is exhaustive, so a new case fails to compile until it is named.
let claimId (claim: ObligationClaim) : string =
    match claim with
    | ObligationClaim.AccessibleNameAlways -> "accessible-name-always"
    | ObligationClaim.AutoplayMutedPairing -> "autoplay-muted-pairing"
    | ObligationClaim.NoAutoplayPathway -> "no-autoplay-pathway"
    | ObligationClaim.RefusedSourceDropped -> "refused-source-dropped"
    | ObligationClaim.AltAlwaysEmitted -> "alt-always-emitted"
    | ObligationClaim.AnchorAffordanceOnExpandable -> "anchor-affordance-on-expandable"
    | ObligationClaim.RefusedSrcNoAffordance -> "refused-src-no-affordance"
    | ObligationClaim.FigureCaptionOutsideLink -> "figure-caption-outside-link"
    | ObligationClaim.SrcSetAscendingByWidth -> "srcset-ascending-by-width"
    | ObligationClaim.UnregisteredCustomLabelled -> "unregistered-custom-labelled"
    | ObligationClaim.AuthoredChildOrder -> "authored-child-order"
    | ObligationClaim.SingleDefaultPerKind -> "single-default-per-kind"
    | ObligationClaim.TranscriptDisclosureNamed -> "transcript-disclosure-named"
    | ObligationClaim.SandboxAlwaysExactlyDeclared -> "sandbox-always-exactly-declared"
    | ObligationClaim.RefusedEmbedSourceOmitted -> "refused-embed-source-omitted"
    | ObligationClaim.PickerAlwaysPresent -> "picker-always-present"
    | ObligationClaim.AriaModalOnlyWhenBlocking -> "aria-modal-only-when-blocking"
    | ObligationClaim.CeilingRecordedNeverEnforced -> "ceiling-recorded-never-enforced"
    | ObligationClaim.DeclaredDirectionEmitted -> "declared-direction-emitted"
    | ObligationClaim.DeclaredRunIsolated -> "declared-run-isolated"
    | ObligationClaim.DeclarationWinsOverInference -> "declaration-wins-over-inference"
    | ObligationClaim.AutoIsNoDeclaration -> "auto-is-no-declaration"
    | ObligationClaim.NoDerivedDirectionBehaviour -> "no-derived-direction-behaviour"
    | ObligationClaim.InteractiveRowOnlyWithAction -> "interactive-row-only-with-action"
    | ObligationClaim.FloatSeqReadsElementWise -> "float-seq-reads-element-wise"
    | ObligationClaim.FloatSeqAcceptSetClosed -> "float-seq-accept-set-closed"

/// What the claim MEANS, kind-independently — the vocabulary entry a host reads
/// when it meets a claim id it does not yet implement, so "unchecked" can be
/// reported with the obligation's substance rather than as a bare token.
let claimMeaning (claim: ObligationClaim) : string =
    match claim with
    | ObligationClaim.AccessibleNameAlways ->
        "an accessible name is emitted on every instance of the kind, never only where an author supplied one"
    | ObligationClaim.AutoplayMutedPairing ->
        "autoplay is emitted only together with muted; neither attribute ever appears without the other"
    | ObligationClaim.NoAutoplayPathway ->
        "a variant declaring no autoplay slot emits no autoplay pathway at all - neither the attribute nor its pair"
    | ObligationClaim.RefusedSourceDropped ->
        "a secondary source the URL-scheme and egress floor refuses is dropped rather than emitted at the refusal URL"
    | ObligationClaim.AltAlwaysEmitted ->
        "the alternative-text attribute is emitted always, the empty string included - absent and empty are different claims"
    | ObligationClaim.AnchorAffordanceOnExpandable ->
        "a declared expansion emits a real working anchor to the full-size asset, honoured with no script at all"
    | ObligationClaim.RefusedSrcNoAffordance ->
        "a source the egress floor refused emits no affordance - an expansion that cannot be honoured is worse than none"
    | ObligationClaim.FigureCaptionOutsideLink ->
        "the caption sits outside the expansion anchor, so the caption text is not part of the link target"
    | ObligationClaim.SrcSetAscendingByWidth ->
        "responsive candidates are emitted in ascending width order, and a refused candidate is dropped rather than emitted"
    | ObligationClaim.UnregisteredCustomLabelled ->
        "an unregistered custom node with an available contract card renders a labelled placeholder derived from that card - identity, summary and a machine-readable verdict marker - never a blank and never a guess"
    | ObligationClaim.AuthoredChildOrder ->
        "repeated children are emitted in the authored order the wire carries, never re-sorted"
    | ObligationClaim.SingleDefaultPerKind ->
        "at most one repeated child per declared kind carries the default marker; a later duplicate election is emitted without it"
    | ObligationClaim.TranscriptDisclosureNamed ->
        "a declared transcript renders as a disclosure beside the transport, carrying its own accessible name"
    | ObligationClaim.SandboxAlwaysExactlyDeclared ->
        "the sandbox declaration is emitted on every instance, empty when nothing is granted, and carries exactly the declared relaxations - de-duplicated, in declaration order, and never a token the document did not name"
    | ObligationClaim.RefusedEmbedSourceOmitted ->
        "a primary source the egress floor refuses omits the source attribute entirely rather than pointing the browsing context at the refusal URL, while still recording the refusal"
    | ObligationClaim.PickerAlwaysPresent ->
        "a declared ingress gesture is additional: the file picker and its label are emitted whatever the document declares, so the keyboard-accessible route survives and a no-script host renders a working upload"
    | ObligationClaim.AriaModalOnlyWhenBlocking ->
        "the aria-modal inertness claim is emitted for the blocking modality alone; a non-blocking anchored surface carries the dialog role without it, because the page behind it is genuinely still available"
    | ObligationClaim.CeilingRecordedNeverEnforced ->
        "each declared ceiling is recorded as read with a marker carrying no value, and an undeclared ceiling emits no marker at all - the value is withheld because nothing in this tier can act on it"
    | ObligationClaim.DeclaredDirectionEmitted ->
        "a declared text direction is emitted on the element carrying the node's run, so the run resolves in the declared direction rather than from its own characters"
    | ObligationClaim.DeclaredRunIsolated ->
        "a declared run is isolated from the surrounding bidirectional context, so the text around it is not reordered by the value"
    | ObligationClaim.DeclarationWinsOverInference ->
        "a declaration wins over any direction the host would otherwise infer or inherit for that node"
    | ObligationClaim.AutoIsNoDeclaration ->
        "the identity value of a declaration is the absence of one - a node declaring it renders byte-identically to the same node omitting the member"
    | ObligationClaim.NoDerivedDirectionBehaviour ->
        "no further behaviour is derived from the declaration - not a layout side, not a locale, not an alignment, and not a direction for descendants"
    | ObligationClaim.InteractiveRowOnlyWithAction ->
        "a rendered grid row carries the interactive-row class only where the grid declares a row action, and a grid declaring none carries it on no row - the pointer affordance keyed on that class promises a click exactly where the document declared one"
    | ObligationClaim.FloatSeqReadsElementWise ->
        "a resolved float sequence yields exactly one reading per element - an element that is not a number reads as the non-finite sentinel in its own position, and neither shortens the series nor suppresses the rest of it"
    | ObligationClaim.FloatSeqAcceptSetClosed ->
        "the element accept set at a float-sequence slot is closed - a JSON number or one of the three quoted sentinel spellings, and no other spelling of a number"

/// The closed vocabulary, in declaration order.
///
/// `claimId` and `claimMeaning` are exhaustive matches, so a new case cannot
/// compile without being named there; this list is the ENUMERATION, and a
/// reflection test (`RenderObligationVocabularyTests`) asserts it is complete —
/// the one guard a Fable-safe module cannot state about itself.
let allClaims: ObligationClaim list =
    [ ObligationClaim.AccessibleNameAlways
      ObligationClaim.AutoplayMutedPairing
      ObligationClaim.NoAutoplayPathway
      ObligationClaim.RefusedSourceDropped
      ObligationClaim.AltAlwaysEmitted
      ObligationClaim.AnchorAffordanceOnExpandable
      ObligationClaim.RefusedSrcNoAffordance
      ObligationClaim.FigureCaptionOutsideLink
      ObligationClaim.SrcSetAscendingByWidth
      ObligationClaim.UnregisteredCustomLabelled
      ObligationClaim.AuthoredChildOrder
      ObligationClaim.SingleDefaultPerKind
      ObligationClaim.TranscriptDisclosureNamed
      ObligationClaim.SandboxAlwaysExactlyDeclared
      ObligationClaim.RefusedEmbedSourceOmitted
      ObligationClaim.PickerAlwaysPresent
      ObligationClaim.AriaModalOnlyWhenBlocking
      ObligationClaim.CeilingRecordedNeverEnforced
      ObligationClaim.DeclaredDirectionEmitted
      ObligationClaim.DeclaredRunIsolated
      ObligationClaim.DeclarationWinsOverInference
      ObligationClaim.AutoIsNoDeclaration
      ObligationClaim.NoDerivedDirectionBehaviour
      ObligationClaim.InteractiveRowOnlyWithAction
      ObligationClaim.FloatSeqReadsElementWise
      ObligationClaim.FloatSeqAcceptSetClosed ]

/// One obligation as a row declares it: which claim, the normative sentence for
/// THIS kind, and the spec section that states it.
///
/// `Statement` is per-kind because the same claim reads differently on different
/// kinds (an accessible name on a transport is mandatory-on-the-wire; on a
/// decorative image it is the empty string). `Section` is what makes the claim
/// falsifiable against the specification rather than against a host's habit.
type Obligation =
    {
        Claim: ObligationClaim
        /// The normative sentence, as the cited section states it for this kind.
        Statement: string
        /// The spec section that states it (`WIRE_FORMAT.md 3.6.6`).
        Section: string
    }

// ─── Node-level TRAITS (Phase 1696) ──────────────────────────────────────────
//
// Every obligation above is owed BY A KIND, and the roster's shape says so: a
// host reads `kinds`, finds the row, and asserts its claims. A TRAIT is the
// other population. `style.direction` rides the node ENVELOPE, so it is owed by
// a `Badge`, a `Markdown` and a `DataGrid` alike and belongs to none of them —
// and there was no honest place to declare it. Repeating it on forty-three rows
// would state forty-three separate claims where there is one; declaring it on
// the one kind a fixture happens to use would be a claim about that fixture.
//
// So the obligations a trait owes are declared ONCE, here, with the kinds they
// ride named explicitly. Everything else is unchanged and deliberately so: the
// claim vocabulary is the SAME closed set the kind rows draw from (a host
// enumerates the claims that exist, not the claims per subject), the reporting
// shape is the same, and the "not checked is not passed" rule reads identically.
// What a host gains is a second SUBJECT for a claim — a trait id rather than a
// kind name — which is why a trait's id is the wire PATH of the member it
// governs: `style.direction` can never collide with a `kind.$type`, and there is
// no second name to keep in step with the member.

/// Which kinds a trait's obligations ride.
///
/// A tagged scope rather than a bare list, because "every kind" must not be
/// spellable as an empty array: an empty list reads as "no kinds", which is the
/// opposite claim, and a trait that rode nothing would be a declaration a host
/// could satisfy by rendering nothing at all.
[<RequireQualifiedAccess>]
type TraitScope =
    /// The trait rides the node envelope, so every kind a host renders owes it.
    | AllKinds
    /// The trait rides only the named kinds — a host that renders none of them
    /// owes nothing, exactly as for a kind row it does not render.
    | NamedKinds of string list

/// One obligation a TRAIT owes, as the roster declares it.
///
/// `Rule` is the ordinal of the numbered rule in the cited section, and it is
/// carried rather than left to be matched from the prose: §3.1 states five
/// numbered obligations, a host asserts five checkers, and without the ordinal
/// the correspondence between them is a reader's reconstruction. A section with
/// no numbered rules carries `None`.
type TraitObligation =
    {
        Claim: ObligationClaim
        /// The numbered rule in the cited section this claim is, where the
        /// section numbers its rules.
        Rule: int option
        /// The normative sentence for THIS trait, as the cited section states it.
        Statement: string
        /// The spec section that states it (`WIRE_FORMAT.md 3.1`).
        Section: string
    }

/// One trait row: a node-level member and the checkable claims a rendering host
/// owes for it, whatever kind carries it.
type TraitRow =
    {
        /// The trait's identity: the WIRE PATH of the member it governs
        /// (`style.direction`). A host's checker registry is keyed by it, beside
        /// the kind names, and the dot is what keeps the two populations
        /// distinguishable without a second field saying which is which.
        Trait: string
        /// What the member declares, in one sentence — the trait-level
        /// counterpart of a kind row's `Source`.
        Summary: string
        /// The kinds whose rendering owes these claims.
        Scope: TraitScope
        /// Corpus fixture ids (`nodes/<id>.json`) that carry the trait, so a
        /// host has payloads to assert against rather than minting its own.
        Fixtures: string list
        /// The checkable claims, drawn from the same closed vocabulary the kind
        /// rows draw from.
        Obligations: TraitObligation list
        /// Where the contract is written down: the phase that pinned it plus the
        /// normative doc section.
        Contract: string
    }

/// One trait obligation, spelled at the call site.
let private owesRule claim rule section statement =
    { Claim = claim
      Rule = Some rule
      Statement = statement
      Section = section }

/// The declared node-level traits, ordered by trait id (Ordinal), so an addition
/// lands as one clean insert.
let allTraits: TraitRow list =
    [ { Trait = "style.direction"
        Summary =
          "the declared base direction of ONE value's own run - the only `SemanticStyle` member that is not presentational, and a correctness statement rather than a stylistic one: a value declared `ltr` inside right-to-left prose is reordered by the Unicode bidirectional algorithm unless the run is isolated, and the reader then reads its digits back in the wrong order"
        Scope = TraitScope.AllKinds
        Fixtures = [ "style-direction-ltr-1"; "style-direction-isolated-1" ]
        Obligations =
          [ owesRule
                ObligationClaim.DeclaredDirectionEmitted
                1
                "WIRE_FORMAT.md 3.1"
                "a node whose `style.direction` is `ltr` or `rtl` emits that direction on the element carrying the node's own run - as HTML `dir`, or the receiving surface's equivalent - so the run resolves in the declared direction rather than from its own characters"
            owesRule
                ObligationClaim.DeclaredRunIsolated
                2
                "WIRE_FORMAT.md 3.1"
                "the declared run is ISOLATED from the surrounding bidirectional context (`unicode-bidi: isolate`, a `<bdi>` element, or the surface's equivalent). Direction without isolation is half the contract and leaves the neighbouring text reordered around the value"
            owesRule
                ObligationClaim.DeclarationWinsOverInference
                3
                "WIRE_FORMAT.md 3.1"
                "the declaration WINS over any direction the host would otherwise infer for that node, an inherited one from an enclosing declared run included - the inference exists for values whose direction is unknown, the declaration for the values the inference gets wrong"
            owesRule
                ObligationClaim.AutoIsNoDeclaration
                4
                "WIRE_FORMAT.md 3.1"
                "`auto` is the ABSENCE of a declaration: a node declaring `auto` renders identically in every respect to the same node omitting the member, so the claim is a byte comparison of the two emissions rather than an assertion that nothing is emitted"
            owesRule
                ObligationClaim.NoDerivedDirectionBehaviour
                5
                "WIRE_FORMAT.md 3.1"
                "nothing else is derived from it: not a layout side, not a locale, not a text alignment, and not a direction for the node's descendants beyond whatever the receiving surface's own inheritance already does - so a declared run's emission differs from the undeclared one by the direction and its isolation alone" ]
        Contract = "Phase 1472; Phase 1653; Phase 1696; WIRE_FORMAT.md 3.1 + 13" } ]

// ─── Kind-intrinsic ARIA (Phase 1591) ────────────────────────────────────────
//
// What a node DECLARES is the `Accessibility` trait, and it is queryable
// already. What the renderer PINS regardless of that trait was prose: `Toast`
// always emits `role="status"` with `aria-live="polite"`, and the only place
// that was written down was the `Fallback` sentence below. A consumer needing
// the answer had to mirror the render arms in its own repo — the hand-kept copy
// this tier has watched go stale three times — or scan prose.
//
// The fact is DATA rather than an `ObligationClaim`, and the difference is the
// point: a claim is a checkable prose statement a host's suite asserts, this is
// a value a consumer reads. Ten kinds carry a role rather than a live region,
// and "which role, on which element, under what condition" is not a yes/no.

/// Which render tiers pin an intrinsic emission.
///
/// The distinction is the one `RichTier` draws, for the same reason: a role a
/// NO-SCRIPT reader is announced is a different fact from one that arrives at
/// hydration. `ClientOnly` is not by itself a defect claim — the `DataGrid`
/// drag-status region announces a transfer the static floor cannot perform at
/// all, so there is nothing for the server to say — but where the static floor
/// DOES render the control it names a real asymmetry, and naming it is the
/// whole reason the field exists rather than a bare boolean.
[<RequireQualifiedAccess>]
type IntrinsicTier =
    /// Both renderers emit it, and the SSR-parity corpus compares them.
    | BothPipelines
    /// The client renderer alone, with the reason the server floor emits none.
    | ClientOnly of why: string

/// One KIND-INTRINSIC ARIA emission: a role and/or a live-region politeness the
/// renderer emits WHATEVER the node's `Accessibility` trait says.
///
/// `Role` is the emitted TOKEN and deliberately not the `AriaRole` DU beside it.
/// That DU is the AUTHORING vocabulary — what a document may declare — and ten
/// of the tokens here (`tree`, `treeitem`, `group`, `img`, `switch`, `radio`,
/// `radiogroup`, …) are outside its closed set, so they would every one of them
/// spell as `AriaRole.Custom`. A type whose escape hatch carries two thirds of
/// the values states nothing, and it would additionally suggest that these are
/// roles an author selects, which is the opposite of what the field says.
/// `Live` IS the shipped `LiveRegionKind`, because politeness is a genuinely
/// closed three-value vocabulary with no such escape.
type IntrinsicAria =
    {
        /// The element the emission lands on, as prose — a kind can pin three
        /// roles on three elements (`Tree`, `Tabs`), so the role alone does not
        /// locate it.
        Element: string
        /// The emitted `role` token, verbatim as it reaches the DOM, or `None`
        /// where the entry declares only a live region.
        Role: string option
        /// The emitted `aria-live` politeness, or `None`.
        Live: LiveRegionKind option
        /// The condition, where the emission turns on the kind's OWN spec
        /// rather than on every instance (`Icon` announces only when it carries
        /// a label). `None` means every instance of the kind.
        Condition: string option
        /// Which pipelines emit it.
        Tier: IntrinsicTier
    }

/// The wire token for a live-region politeness — `aria-live`'s value, exactly
/// as it reaches the DOM.
///
/// The renderer spine carries a private twin of this match (`Accessibility.fs`,
/// which projects the authored trait). It cannot be shared in that direction:
/// this module is in `Fuaran.UI` and the spine references it, never the
/// reverse.
let liveRegionToken (kind: LiveRegionKind) : string =
    match kind with
    | LiveRegionKind.Polite -> "polite"
    | LiveRegionKind.Assertive -> "assertive"
    | LiveRegionKind.Off -> "off"

/// One role-bearing intrinsic emission, spelled at the call site: unconditional
/// and on both pipelines, which is the common case. A site that differs says so
/// with a record copy — `{ pinsRole … with Condition = Some … }` — so the
/// difference is visible rather than hidden in a seventh positional argument.
let private pinsRole element role =
    { Element = element
      Role = Some role
      Live = None
      Condition = None
      Tier = IntrinsicTier.BothPipelines }

/// The live-region-only twin of `pinsRole`, for an element that is announced
/// without carrying a role of its own.
let private pinsLive element politeness =
    { Element = element
      Role = None
      Live = Some politeness
      Condition = None
      Tier = IntrinsicTier.BothPipelines }

/// One row: a canonical wire kind and its declared fidelity posture.
type FidelityRow =
    {
        /// The wire discriminator (`kind.$type`), NOT `Kind.name` — see
        /// `wireNameOf` for the one place the two diverge.
        Kind: string
        /// True when the kind carries an EXPLICIT, phase-pinned render-fidelity
        /// contract. False means trivially single-tier: the deterministic
        /// render is the only render, and nothing had to be negotiated.
        Sensitive: bool
        /// What the wire carries — the deterministic, parity-clean data.
        Source: string
        /// What the parity-checked render pins. This is the tier the SSR-parity
        /// corpus and the cross-host byte-diff compare.
        Fallback: string
        /// The declared third tier, if any.
        Rich: RichTier
        /// Corpus fixture ids (`nodes/<id>.json`) that pin the floor for this
        /// kind. Declared for the fidelity-sensitive rows only; a test asserts
        /// every named fixture is in the corpus manifest, so a rename cannot
        /// leave a dangling pin.
        Fixtures: string list
        /// The checkable render obligations this kind carries (Phase 1105).
        /// Empty means the row states no claim a host suite is expected to
        /// assert — NOT that the kind's fallback prose is optional.
        Obligations: Obligation list
        /// The ARIA roles and live regions the renderer pins for this kind
        /// whatever the node's `Accessibility` trait says (Phase 1591). Empty
        /// is a positive statement: this kind announces nothing of itself, so
        /// what it announces is exactly what its trait declares.
        Intrinsic: IntrinsicAria list
        /// Where the contract is written down: the phase that pinned it plus
        /// the normative doc section.
        Contract: string
    }

let private row kind sensitive source fallback rich fixtures contract =
    { Kind = kind
      Sensitive = sensitive
      Source = source
      Fallback = fallback
      Rich = rich
      Fixtures = fixtures
      Obligations = []
      Intrinsic = []
      Contract = contract }

/// Attach the checkable obligations to a row. A combinator rather than a tenth
/// parameter on `row`: every row would otherwise carry an empty list at its call
/// site, which reads as "considered and found none" on forty rows where only two
/// were considered at all.
let private obliged (obligations: Obligation list) (r: FidelityRow) = { r with Obligations = obligations }

/// Attach the kind-intrinsic ARIA emissions to a row. A combinator rather than
/// an eleventh parameter on `row`, for the reason `obliged` is one: forty-three
/// rows would otherwise carry an empty list at the call site, reading as
/// "considered and found none" where only nine kinds were considered at all.
let private announces (intrinsic: IntrinsicAria list) (r: FidelityRow) = { r with Intrinsic = intrinsic }

/// One obligation, spelled at the call site.
let private owes claim section statement =
    { Claim = claim
      Statement = statement
      Section = section }

/// A trivially single-tier row: the deterministic render is the whole render.
let private plain kind source fallback =
    row kind false source fallback RichTier.None [] "WIRE_FORMAT.md 3.2; docs/SSR.md (per-kind server behaviour)"

// ─── The table ───────────────────────────────────────────────────────────────
//
// One row per canonical wire kind. Ordered by wire name (Ordinal), so a new
// kind lands as one clean insert and a reorder produces no diff — the same
// diffability posture the IDL artefact takes.

/// The full render-fidelity declaration over the canonical `NodeKind` surface.
let all: FidelityRow list =
    [ plain "Badge" "the label TextSource + tone" "a `fuaran-badge` span carrying the resolved label and tone class"

      // Phase 1082 — the fallback text names the fill direction because
      // `Masonry` made it a RENDER obligation rather than a styling choice:
      // WIRE_FORMAT §3.6.7 fixes the realising CSS family and the
      // break-avoidance rule, so "the full structural container" is no longer
      // the whole of what a conformant host owes for this kind.
      // Phase 1473 — the print-break declarations are named here for the same
      // reason: they are a RENDER obligation both tiers owe identically, and one
      // a STATIC host owes in full. They are markup + CSS with no script at any
      // point, so there is no behavioural tier to defer them to and no
      // degradation to describe — which is why this stays a `plain` row.
      plain
          "Box"
          "the child list + layout spec, container themeScope / print-break declarations, and optional bounded keyBindings"
          "the full structural container, classes identical on both sides; the layout mode's declared fill direction realised per WIRE_FORMAT §3.6.7 (row-fill for `Grid`, column-fill for `Masonry`); a declared `keepTogether` / `breakBefore` carried as the `fuaran-break-inside-avoid` / `fuaran-break-before-page` class, whose paged rules live in the reference stylesheet's `@media print` block; non-empty `keyBindings` emit `tabindex=\"0\"` and `data-fuaran-key-bindings` identically on both sides with client key dispatch through `CanDispatch`"

      row
          "Button"
          false
          "the label, variant, disabled binding, and the declared primary `onClick` action and/or bounded `menu` secondary action items"
          "for a single-action button (`menu` empty), the `<button>` element with its classes, resolved label and `disabled` state, carrying no event handlers; when `menu` is non-empty (Phase 3341 / D118), a deterministic zero-JS `<details class=\"fuaran-button-menu\">` disclosure (either standalone for a pure menu button when `onClick` is absent, or paired beside the primary `<button class=\"fuaran-button … fuaran-button-split-primary\" type=\"button\">` inside `<div class=\"fuaran-button-split\" role=\"group\">` for a split button) whose `<summary>` trigger opens `<div class=\"fuaran-button-menu-list\" role=\"menu\">` holding `<button class=\"fuaran-button-menu-item…\" type=\"button\" role=\"menuitem\" data-menu-index=\"<i>\">` items with per-item tone classes and native `disabled` / `aria-disabled=\"true\"` state"
          (RichTier.Behavioural(
              "the declared primary and secondary menu actions are wired on hydration with WAI-ARIA `aria-haspopup=\"menu\"`, roving arrow/Home/End focus, Escape focus return, outside-pointer dismiss, and per-item `CanDispatch` checking",
              "the single-action control is inert server-side and gains behaviour at hydration (Phase 143); split and action-menu buttons floor on native `<details>` disclosure server-side and upgrade to the WAI-ARIA menu button pattern on the client while keeping the identical `fuaran-*` class set (Phase 3341)"
          ))
          [ "btn-1"; "button-split-menu-1" ]
          "docs/SSR.md (Input - rendered inert); WIRE_FORMAT.md §3.6.54"
      |> announces
          [ { pinsRole "the split-button container pairing primary and chevron triggers" "group" with
                Condition = Some "both `onClick` and a non-empty `menu` are declared" }
            { pinsRole "the secondary action menu container" "menu" with
                Condition = Some "a non-empty `menu` is declared" }
            { pinsRole "each secondary action item button" "menuitem" with
                Condition = Some "a non-empty `menu` is declared" } ]

      plain
          "Callout"
          "the callout TextSource + tone"
          "the full structural callout element, tone class and ARIA identical on both sides"

      row
          "Chart"
          true
          "the chart kind, the row-source binding, and the axis / legend / value-format declarations"
          "for a lowered kind over resolved rows, the SAME first-party lowered `Drawing` SVG the client emits (byte-parity via one shared lowering); otherwise a deterministic `fuaran-chart-ssr-placeholder` carrying `data-fuaran-row-count` and the title - never a blank"
          (RichTier.ClientOnly(
              "the client chart library draws into the placeholder",
              "hydration, for the not-yet-lowered kinds only; a lowered kind has no client-only tier"
          ))
          [ "chart-1" ]
          "Phase 526; docs/SSR.md (Visualisation)"

      row
          "CodeBlock"
          true
          "the code text, a `language` tag, optional `lineNumbers` / `highlightLines`, and `copyable` - deterministic data on the wire"
          "a deterministic `<pre><code class=\"language-{x}\">` with `data-language`, the optional `data-highlight-lines`, and a structurally-present copy button; no markdown library on either side. For a `language` with a grammar (F*: `fstar` / `fst`; F#: `fsharp` / `fs` / `f#`) the reference renderers emit the deterministic highlighting tier: the code as class-only `tok-kw` / `tok-com` / `tok-str` / `tok-num` / `tok-op` / `tok-ty` spans around HTML-escaped text, no span crossing a line break, on a `<code>` marked `data-highlighted=\"deterministic\"`, byte-exact per the fixture table in docs/CODE-HIGHLIGHT.md; any other language is the escaped text alone. The tier is OPTIONAL for any other conformant host: a host that emits it must match the fixture table byte for byte, and a host that does not keeps the plain escaped `<code>` for every language and is conformant"
          (RichTier.ClientOnly(
              "syntax highlighting",
              "a post-hydration pass targeting `.language-{x}`, which may skip or replace a `<code data-highlighted=\"deterministic\">`; a host integration seam, never emitted by a renderer"
          ))
          [ "code-1" ]
          "Phases 290, 1854; WIRE_FORMAT.md 3.2; docs/SSR.md (deterministic-render + client-only-enhancement contract); docs/CODE-HIGHLIGHT.md"

      // Phase 1108 — the fallback prose now names the CARDED degradation,
      // because "the same labelled placeholder on both sides" stopped being the
      // whole of what a host owes for an unregistered node the moment a
      // description of it became obtainable. The obligation below is the
      // checkable remainder of that sentence.
      row
          "Custom"
          true
          "the component name, a bounded prop map, and the optional content-identity envelope"
          "whatever the host's SERVER custom-renderer registry emits for the component; an unregistered node renders a labelled placeholder, identical on both sides — derived from the contract card (WIRE_FORMAT §25) where one is available, and identity-only where none is"
          (RichTier.ClientOnly(
              "the host's registered client renderer",
              "the `IFuaranRuntime.RegisterCustomRenderer` trust boundary (Phase 141) - the sanctioned escape a host uses for a library render such as a diagram"
          ))
          [ "custom-1" ]
          "Phase 141; Phase 1108; docs/SSR.md (custom-renderer registry); WIRE_FORMAT.md 25; SANITIZATION.md"
      |> obliged
          [ owes
                ObligationClaim.UnregisteredCustomLabelled
                "WIRE_FORMAT.md 25.4"
                "where no renderer is registered for a Custom node and a contract card for its identity is available, the emitted placeholder carries the component identity, the card's summary where the card declares one, and a machine-readable verdict marker; it emits no prop value and no guess at the component's appearance, and where the card's content hash contradicts the node's it withholds the description rather than showing one that describes a different shape" ]

      row
          "DataGrid"
          true
          "the column declarations, the row-source binding, the declared sort / page / edit intent, and the two Phase 1473 print-break declarations"
          "in static read-only mode the full semantic `<table class=\"fuaran-table\">` (byte-identical to the retired `Table`, with the declared sort surfaced as `data-fuaran-sort-*`); a static table's declared `columns` are read by position (`columns[j]` describes every row's cell `j`), and a `TonedPill` column draws its cell as `<span class=\"fuaran-grid-cell-pill fuaran-pill-<tone>\">` holding the cell's own text, toned by the map entry for the row's value at the pill's `field` (a static row reads as each declared column's `field` mapped to its cell's text) - a class plus text, never colour alone, and every other cell plain text; a static table whose `rowKeyField` names a declared column's `field` is selectable - a row click publishes the row's record under the table's id, and the row whose key is the selection's (a designed selection is a `Selection` on the table projecting that field with a `defaultValue`, laid under the host's selections before the first render) carries `fuaran-grid-row-selected` and `aria-selected=\"true\"`; a static table declaring `staticRows.rowAction` (one `RowAction` per row, Phase 2549 / D105) appends one trailing header cell (`<th class=\"fuaran-table-header\"></th>`) and one trailing body cell per row holding `<button class=\"fuaran-grid-cell-button\" type=\"button\">` (carrying `data-fuaran-commit` for `Action.CommitLocal`, inert server-side and wired to dispatch through `CanDispatch` with `stopPropagation` on hydration), while a table with `rowAction` omitted renders byte-identically to pre-2549; a bound grid whose source resolves where the page is rendered (a pipeline over an embedded table, a state source with a default, a host query whose rows the host supplied) is the reference grid's own `<table class=\"fuaran-grid\">` as the first-party client draws it before any interaction - the declared columns in order (`fuaran-grid-header`), each row a `fuaran-grid-row` and each display cell a `<span>` inside a `fuaran-grid-cell` holding the value through the column's declared format, while `Button` and `ButtonGroup` action cells evaluate optional declarative row-field predicates (`whenField`, `whenEquals`, `disabledField`, `labelField`, Phase 3363 / D107) identically across all five hosts (omitting hidden buttons — empty `<td></td>` for a hidden `Button`, empty `<span class=\"fuaran-grid-cell-button-group\"></span>` when zero group items are visible — emitting native boolean `disabled` when `disabledField` is `true`, and overriding `label` from non-empty `labelField` text), a hierarchical bound grid declaring `parentKeyField` (Phase 3340 / D117) flattens its rows in cycle-safe pre-order over WAI-ARIA `role=\"treegrid\"` with `role=\"row\"`, 1-based `aria-level`, `aria-expanded` on parent rows only, and logical-property lead-column indentation (`fuaran-grid-cell-tree-lead`, plus `fuaran-grid-tree-toggle` / `fuaran-grid-tree-spacer` when `expandedStateKey` is declared), honouring `sources.State[expandedStateKey]` when set and defaulting to a deterministic static-expanded SSR floor when `expandedStateKey` is absent or unset, the effective sort applied, the requested page with the renderer-owned pager (`fuaran-grid-paged`, inert until hydration), the window a `windowStateKey` presents - so a hydrating client attaches to markup it already agrees with, and the affordances that need script (sorting, paging, editing, reordering, transfer, treegrid expand/collapse) switch on at hydration; a host states a row limit (1000 rows in the reference server renderer), past which it draws the first rows and states the total (`aria-rowcount` and the pager status), never the whole table; a bound grid whose source does not resolve where the page is rendered (a host query with no rows supplied, a state source with no default) is a deterministic `fuaran-grid-ssr-placeholder` carrying `data-fuaran-row-count` and naming why - never a blank. A declared `keepRowsTogether` / `repeatHeader` is carried as the `fuaran-grid-rows-together` / `fuaran-grid-repeat-header` class on EVERY leg - on a table the reference stylesheet's `@media print` rules then reach its rows and its header row group with no script at all, and on the placeholder the class records that the declaration was read and survives to the hydrated grid. A declared `exportable` (Phase 1125) reaches NEITHER leg: the export control is drawn only where it can act, so a server-rendered grid emits the markup it emitted before the affordance existed and the declaration rides the wire to the client tier"
          (RichTier.ClientOnly(
              "the client grid library draws into the placeholder",
              "hydration, for the client-library form only; a `staticRows` grid has no client-only tier"
          ))
          [ "grid-1"
            "grid-row-varying-actions"
            "datagrid-treegrid-1"
            "table-row-action"
            "table-toned-column"
            "table-selectable-detail"
            "figure-locale-en-gb"
            "figure-decimals-en-gb" ]
          "Phase 393; Phase 1701; Phase 2473; Phase 2474; docs/SSR.md (Visualisation, sortable rendered tables); WIRE_FORMAT.md 3.6.24"
      |> obliged
          [ owes
                ObligationClaim.InteractiveRowOnlyWithAction
                "WIRE_FORMAT.md 3.6.24"
                "a rendered grid row carries the interactive-row class (`fuaran-grid-row-interactive` in the reference vocabulary) only where the grid declares a row action, and a grid declaring none carries it on no row at all - so the pointer affordance the reference stylesheet keys on that class promises a click exactly where the document declared one. A `staticRows` grid honours no row action in any tier, and so carries the class on no row whatever it declares; a host that renders the bound leg as a hydration placeholder emits no row, and so no class" ]
      |> announces
          [ { pinsRole "the treegrid table" "treegrid" with
                Condition = Some "a bound grid declaring `parentKeyField`" }
            { pinsRole "each body row of a treegrid" "row" with
                Condition = Some "a bound grid declaring `parentKeyField`" }
            { pinsRole "the transfer status region beside a transfer-enabled grid" "status" with
                Live = Some LiveRegionKind.Polite
                Condition =
                    Some
                        "a grid declaring a transfer key; rendered EMPTY, and only a reader's own gesture puts text in it"
                Tier =
                    IntrinsicTier.ClientOnly
                        "a transfer needs script, so the static floor renders no lift or drop affordance and has nothing to announce" }
            { pinsLive "the pager position" LiveRegionKind.Polite with
                Condition = Some "a paged grid; the page position changes without the surrounding layout moving"
                Tier =
                    IntrinsicTier.ClientOnly
                        "paging is a hydration-time affordance; the static floor emits the requested page and no pager" } ]

      row
          "Disclosure"
          false
          "the summary, the child tree, and the open binding"
          "a native `<details>`/`<summary>` whose `open` attribute reflects the resolved binding - the disclosure opens and closes with no JavaScript at all"
          RichTier.None
          []
          "docs/SSR.md (Layout.Disclosure)"

      (plain
          "Divider"
          "the orientation and optional label TextSource"
          "an `<hr class=\"fuaran-divider fuaran-divider-horizontal\">` for unlabelled horizontal rules, or `<div class=\"fuaran-divider ...\" role=\"separator\">` with optional `aria-orientation=\"vertical\"` and `<span class=\"fuaran-divider-label\">`"
       |> announces
           [ { pinsRole "the divider container (when labelled or vertical)" "separator" with
                 Condition = Some "when labelled or vertical (unlabelled horizontal emits native <hr>)" } ])

      plain
          "Drawing"
          "the declared shape / label geometry"
          "a deterministic SVG built by the shared `DrawingSvg` builder, byte-identical on both sides"

      plain
          "ErrorBoundary"
          "the protected child subtree and the fallback subtree"
          "the protected child subtree rendered directly; the fallback is a client-runtime degradation path (the server has no throws to catch)"

      plain "Fact" "the label / value TextSources" "the resolved, formatted fact row"

      (row
          "FileUpload"
          false
          "the accept / multiple declarations, the label, the two Phase 1115 ingress declarations (`dropTarget` / `acceptPaste`) and the two Phase 1548 ceilings (`maxBytes` / `maxFiles`)"
          "the file control with its classes and `disabled` state, carrying no event handlers. The ingress declarations degrade to the PLAIN PICKER: a drop needs a `drop` listener and a paste needs a `paste` one, and no CSS observes a drag, so a static host emits the control it always emitted and marks each declared gesture with a `data-fuaran-upload-drop` / `data-fuaran-upload-paste` attribute recording that the declaration was read - the marker is NOT coverage and nothing in this tier acts on it"
          (RichTier.Behavioural(
              "selection handling is wired on hydration, and a client tier honouring `dropTarget` / `acceptPaste` writes dropped or pasted files into the control's OWN input so the same selection path and the same `Accept` filter run whatever route the file arrived by",
              "the control is inert server-side (Phase 143); the `onSelect` payload is non-scalar and needs host wiring"
          ))
          [ "upload-1"
            "upload-drop-1"
            "upload-paste-1"
            "upload-max-bytes-1"
            "upload-max-files-1" ]
          "Phase 1115; Phase 1548; WIRE_FORMAT.md 3.6.10 + 3.6.23; docs/SSR.md (Input - rendered inert)"
       |> obliged
           [ owes
                 ObligationClaim.PickerAlwaysPresent
                 "WIRE_FORMAT.md 3.6.10"
                 "the `<input type=\"file\">` and its label are emitted whatever gestures the document declares - a drop zone is an ADDITIONAL route and never a replacement, which is what keeps the keyboard-accessible route intact and what makes the no-script floor a working upload rather than an inert box"
             owes
                 ObligationClaim.CeilingRecordedNeverEnforced
                 "WIRE_FORMAT.md 3.6.23"
                 "a declared `maxBytes` / `maxFiles` is marked read and NEVER carried by value, and an undeclared one is marked not at all - this tier can enforce neither ceiling, so a marker holding the number would claim an enforcement that is not there" ])

      row
          "Filters"
          false
          "the filter item declarations and their bound stores"
          "the filter controls with their classes, resolved values and optional `disabled` state (Phase 3364 / D108), carrying no event handlers"
          (RichTier.Behavioural(
              "filter write-back is wired on hydration",
              "the control is inert server-side (Phase 143); the declarative floor is write-back to the filter's own store"
          ))
          [ "filters-disabled-chip" ]
          "docs/SSR.md (Input - rendered inert)"
      |> announces
          [ { pinsRole "the filter chip's checkbox input" "switch" with
                Condition =
                    Some
                        "a `Toggle` filter - the same boolean data as a checkbox, announced as on/off rather than checked" }
            { pinsRole "the segmented filter's group container" "radiogroup" with
                Condition =
                    Some
                        "a `SegmentedChoice` filter in `Horizontal` orientation; the `Vertical` form floors on native radio inputs and emits no hand-written role" }
            { pinsRole "each segmented option button" "radio" with
                Condition = Some "a `SegmentedChoice` filter in `Horizontal` orientation" } ]

      row
          "Form"
          false
          "the field declarations, their bound values and the submit action"
          "the form and its fields with their classes, resolved values and whole-form or per-field `disabled` state (Phase 3364 / D108), carrying no event handlers"
          (RichTier.Behavioural(
              "field write-back and submit are wired on hydration",
              "the controls are inert server-side (Phase 143)"
          ))
          [ "form-disabled-field" ]
          "docs/SSR.md (Input - rendered inert)"
      // Phase 1605 - all three entries are BothPipelines now. Phase 1591
      // declared them `ClientOnly` and named the reason as a real SSR
      // accessibility gap rather than a posture: the server floor rendered both
      // controls through its generic input arm, so a screen reader on the
      // static form heard a text box where the FILTER twin announced a switch
      // and a radiogroup. 1605 gave the floor its own arms - the toggle's
      // checkbox with `role`/`aria-checked`, and the segmented core the filter
      // side already used - so the tier moved because the emission did.
      |> announces
          [ { pinsRole "the toggle field's checkbox input" "switch" with
                Condition =
                    Some
                        "a `Toggle` field - the same boolean data as a checkbox, announced as on/off rather than checked" }
            { pinsRole "the segmented field's group container" "radiogroup" with
                Condition =
                    Some
                        "a `SegmentedChoice` field in `Horizontal` orientation; the `Vertical` form floors on native radio inputs and emits no hand-written role" }
            { pinsRole "each segmented option button" "radio" with
                Condition = Some "a `SegmentedChoice` field in `Horizontal` orientation" } ]

      plain
          "FragmentDecl"
          "the fragment template and its hole declarations"
          "zero paint - the declaration is a template, not a rendered node"

      plain
          "FragmentRef"
          "the fragment name and its argument bindings"
          "the fragment expanded against the one-shot registry collected from the tree; an unresolved reference renders a labelled placeholder identically on both sides"

      plain "Heading" "the heading TextSource + level" "the full structural heading element"

      plain "Icon" "the icon name + size" "the resolved icon markup through the uniform icon hook"
      |> announces
          [ { pinsRole "the icon span" "img" with
                Condition =
                    Some
                        "a LABELLED icon (`label` present); a decorative icon emits `aria-hidden=\"true\"` instead, which is the same decision made the other way rather than an omission" } ]

      // Phase 1079 promotes `Image` out of `plain`. It now carries an explicit,
      // phase-pinned three-tier contract of exactly the Phase 290 shape: a
      // deterministic parity-checked floor (the anchor), and a declared
      // client-only tier (the overlay) that no renderer emits and no parity
      // comparison sees. The row was `plain` while the kind had only one tier;
      // saying so now is the difference between a table that describes the
      // renderers and one that merely lists the kinds.
      (row
          "Image"
          true
          "the src, alt, variant, the fit / aspectRatio / loading presentation tokens, the optional caption, the srcSet candidate list, and the `expandable` declaration"
          "a real `<img>` with the sanitised `src` (unknown or dangerous schemes collapse to `about:blank`), `alt` always emitted, the per-variant class, and the per-token fit / aspect classes plus `loading=\"lazy\"` under `loading = Lazy`. The aspect box is reserved by CSS alone, so the space is held in the server-rendered output with no script. A `caption` wraps the emission in `<figure class=\"fuaran-image-figure\">` with the resolved text in a `<figcaption>`; with no caption there is no wrapper at all. A non-empty `srcSet` emits `srcset` with `<url> <width>w` candidates ordered ASCENDING by width plus `sizes=\"100vw\"`; every candidate's url passes the same URL-scheme + egress floor as `src`, and one that fails it is dropped from the list rather than emitted, so the primary `src` remains the fallback. An empty `srcSet` emits neither attribute. Under `expandable` the `<img>` is wrapped in a real `<a class=\"fuaran-image-expand\" href=\"<the sanitised src>\" data-fuaran-expandable>` — a WORKING link to the full-size asset with no script, which is the whole no-JS story — nested INSIDE the `<figure>` so a caption is not part of the link target; a `src` the egress floor refused emits no anchor at all, because an affordance that cannot be honoured is worse than none"
          (RichTier.ClientOnly(
              "the in-page lightbox overlay",
              "a post-hydration pass targeting `[data-fuaran-expandable]` (the packaged `content/fuaran-image-expand.js`, or the `@fuaran-ui/renderer/enhance-expandable` module); it appends an overlay to `document.body` and suppresses the anchor's navigation only once that overlay is up, so a failure leaves the working link"
          ))
          [ "image-expandable-1"; "image-expandable-figure-1" ]
          "Phase 1079; WIRE_FORMAT.md 3.6.5; docs/SSR.md (expandable images)"
       |> obliged
           [ owes
                 ObligationClaim.AltAlwaysEmitted
                 "WIRE_FORMAT.md 3.6.2"
                 "`alt` is emitted on every image, the empty string included — a decorative image declares an empty alt rather than omitting the attribute"
             owes
                 ObligationClaim.AnchorAffordanceOnExpandable
                 "WIRE_FORMAT.md 3.6.5"
                 "under `expandable` the `<img>` is wrapped in a real `<a class=\"fuaran-image-expand\" href=\"<the sanitised src>\" data-fuaran-expandable>` — a WORKING link to the full-size asset with no script"
             owes
                 ObligationClaim.RefusedSrcNoAffordance
                 "WIRE_FORMAT.md 3.6.5"
                 "a `src` the URL-scheme + egress floor refused emits no anchor at all, because an affordance that cannot be honoured is worse than none"
             owes
                 ObligationClaim.FigureCaptionOutsideLink
                 "WIRE_FORMAT.md 3.6.3, 3.6.5"
                 "with a caption the anchor nests INSIDE the `<figure>` — `<figure>` wraps `<a>` wraps `<img>`, and the `<figcaption>` follows the anchor — so the caption is not part of the link target"
             owes
                 ObligationClaim.SrcSetAscendingByWidth
                 "WIRE_FORMAT.md 3.6.4"
                 "a non-empty `srcSet` emits `<url> <width>w` candidates ordered ASCENDING by width; a candidate the egress floor refuses is dropped rather than emitted, so the primary `src` remains the fallback" ])

      // Phase 2499 — a figure's `decimals` and `locale` reach the row's value too.
      row
          "LabelValueRow"
          false
          "the label / value TextSources"
          "the resolved, formatted row"
          RichTier.None
          [ "figure-decimals-en-gb" ]
          "WIRE_FORMAT.md 3.2; docs/SSR.md (per-kind server behaviour); Phase 2499"

      row
          "Link"
          false
          "the href, label, and the optional `protection` declaration"
          "a real crawlable `<a href>` with a sanitised href - the no-JS navigation path. Under `protection = email` the SSR side emits every character of the href and label as decimal HTML entities while the client sets the decoded href, so the two agree POST-ENTITY-DECODE rather than byte-for-byte; that narrowing is the declared contract, not a divergence"
          RichTier.None
          [ "link-protected-1" ]
          "Phase 812; WIRE_FORMAT.md 3.2 (link protection); docs/SSR.md (protected email links)"

      plain "List" "the item TextSources + ordered flag" "an `<ol>`/`<ul>` of `<li>`, classes identical on both sides"

      row
          "Map"
          true
          "the marker source binding and the map spec"
          "a deterministic `fuaran-map-ssr-placeholder` carrying `data-fuaran-marker-count` - never a blank"
          (RichTier.ClientOnly("the client map library draws into the placeholder", "hydration"))
          [ "map-1" ]
          "docs/SSR.md (Visualisation)"

      row
          "Markdown"
          true
          "the raw markdown text as a `TextSource`. Markdown is NEVER parsed into the wire format, so a markdown feature change is not a wire change (WIRE_FORMAT.md 14)"
          "one deterministic GFM-to-HTML render, shared by the F# client and server renderers and re-implemented byte-identically by every other host; pinned by its own corpus at `markdown/corpus.json` and its own cross-host gate"
          (RichTier.ClientOnly(
              "KaTeX over inline `$...$` / `$$...$$` spans",
              "a post-hydration pass over `.fuaran-markdown`; the deterministic renderer leaves those spans as escaped literal text, which is the precondition that keeps the enhancement outside the byte-diff"
          ))
          [ "markdown-1" ]
          "Phases 292, 293; WIRE_FORMAT.md 14; docs/MARKDOWN.md"


      row
          "Math"
          true
          "the LaTeX `source` string plus `display` (inline | block) - deterministic, parity-clean data on the wire; the wire never carries rendered math"
          "native MathML for the closed LaTeX subset (real superscripts, subscripts and fractions with NO JavaScript), or the raw escaped source in a `fuaran-math-source` span for out-of-subset input, both inside a `fuaran-math-{block,inline}` container carrying `data-math-display` and `data-fuaran-math-src`. Byte-identical across every renderer; the subset and its byte-exact fixture table are normative in docs/MATH-DEGRADATION.md"
          (RichTier.ClientOnly(
              "KaTeX",
              "a post-hydration pass targeting the `.fuaran-math` container, reading the LaTeX from `data-fuaran-math-src` and replacing the floor wholesale; never emitted by a renderer"
          ))
          [ "math-1" ]
          "Phases 293, 658; WIRE_FORMAT.md 3.2; docs/SSR.md; docs/MATH-DEGRADATION.md"

      // Phase 1076 — `Media` is `sensitive` for the reason `Image` is: the
      // element fetches its `src` (and its `poster`) with no user act, so
      // RENDERING the tree IS the request. It carries NO rich tier, and that is
      // a claim rather than a blank: a `<video controls>` is already a complete
      // interactive control in every browser, so there is nothing a client-only
      // pass would add and no renderer attaches one.
      (row
          "Media"
          true
          "the src binding, the mandatory accessible label, the controls / loop declarations, and the MediaKind variant — Video, carrying autoplay and an optional poster binding, or Audio, carrying neither"
          "a real `<video class=\"fuaran-media fuaran-media-video\">` or `<audio class=\"fuaran-media fuaran-media-audio\">` a browser plays with no script. The sanitised `src` (unknown or dangerous schemes collapse to the refusal URL) and an `aria-label` carrying the resolved label are ALWAYS emitted — the label is mandatory on the wire and a transport has no decorative case. `controls` emits unless the document switches it off; `loop` only when declared. A `poster` passes the same URL-scheme + egress floor as `src` and a refused one is DROPPED rather than emitted, because a `<video>` with no poster shows its first frame while a poster at the refusal URL is a broken image over the player. `autoplay` is emitted ONLY together with `muted` — the pairing is what the declaration means, not a default, which is why the wire carries no separate muted slot to fall out of step with it. The Audio variant has NO autoplay pathway at all: the case declares no such slot, so there is nothing for a renderer to read"
          RichTier.None
          [ "media-video-1"
            "media-video-poster-1"
            "media-video-autoplay-1"
            "media-audio-1"
            "media-video-captions-1"
            "media-video-tracks-2"
            "media-audio-transcript-1" ]
          "Phase 1076; WIRE_FORMAT.md 3.6.6; docs/SSR.md (media)"
       |> obliged
           [ owes
                 ObligationClaim.AccessibleNameAlways
                 "WIRE_FORMAT.md 3.6.6"
                 "an `aria-label` carrying the resolved label is ALWAYS emitted — the label is mandatory on the wire and a transport has no decorative case"
             owes
                 ObligationClaim.AutoplayMutedPairing
                 "WIRE_FORMAT.md 3.6.6"
                 "`autoplay` is emitted ONLY together with `muted`, and `muted` rides `autoplay` — the pairing is what the declaration means, not a default, which is why the wire carries no separate muted slot to fall out of step with it"
             owes
                 ObligationClaim.NoAutoplayPathway
                 "WIRE_FORMAT.md 3.6.6"
                 "the Audio variant has NO autoplay pathway at all: the case declares no such slot, so an `<audio>` emission carries neither `autoplay` nor `muted`"
             owes
                 ObligationClaim.RefusedSourceDropped
                 "WIRE_FORMAT.md 3.6.6"
                 "a `poster` or a `track` source the URL-scheme + egress floor refuses is DROPPED rather than emitted, because a `<video>` with no poster shows its first frame while a poster at the refusal URL is a broken image over the player, and a `<track>` at the refusal URL is a caption menu entry that opens onto nothing"
             owes
                 ObligationClaim.AuthoredChildOrder
                 "WIRE_FORMAT.md 3.6.6"
                 "`<track>` children are emitted in the AUTHORED order the wire carries, never re-sorted - the opposite of `srcSet`, because a browser picks one candidate from a srcset by an algorithm while a reader picks a track from a menu built in document order"
             owes
                 ObligationClaim.SingleDefaultPerKind
                 "WIRE_FORMAT.md 3.6.6"
                 "at most one `<track>` of a given `kind` carries `default`: the FIRST election of a kind is honoured and a later one is emitted without the attribute, the track itself still emitted"
             owes
                 ObligationClaim.TranscriptDisclosureNamed
                 "WIRE_FORMAT.md 3.6.6"
                 "a declared `transcript` renders as a `<details>` disclosure BESIDE the transport, carrying the media's resolved label as its accessible name - never as a child of the media element, where a browser would treat it as fallback content and never show it" ])

      // Phase 1111 — `Embed` is `sensitive` for a SHARPER reason than `Media`
      // and `Image` are. Those fetch their source with no user act, so rendering
      // the tree IS the request; an embed fetches a DOCUMENT with no user act
      // and then runs it, so rendering the tree is the request AND the
      // execution. It carries NO rich tier, and that is a claim rather than a
      // blank: a sandboxed `<iframe>` is already a complete browsing context in
      // every browser, and an enhancement pass that reached into it would be
      // doing the thing the sandbox exists to prevent.
      (row
          "Embed"
          true
          "the src binding, the mandatory accessible title, an optional declared aspect ratio, and the closed list of sandbox relaxations - empty by default, which is total denial"
          "a real `<iframe class=\"fuaran-embed\">` a browser loads with no script. The `sandbox` attribute is ALWAYS emitted and is EMPTY when the document grants nothing, which is the maximally-restrictive value; `allow-scripts`, `allow-same-origin` and `allow-forms` appear only where declared, de-duplicated and in the vocabulary's declaration order so the markup is deterministic whatever order the document authored. Fullscreen is NOT a sandbox token - it is a permissions-policy directive riding an `allow` attribute emitted only when declared. A `title` carrying the resolved title is ALWAYS emitted: it is mandatory on the wire and a browsing context has no decorative case. `loading=\"lazy\"` and a conservative `referrerpolicy` are unconditional. The `src` passes the `embed` egress class - `https` only, no other scheme and no schemeless reference - and a refused one omits the attribute entirely rather than pointing the frame at the refusal URL, the refusal still recorded as a data attribute. A declared aspect ratio is a CLASS on the frame; no value from the tree ever reaches a style attribute"
          RichTier.None
          [ "embed-1"; "embed-aspect-1"; "embed-permissions-1" ]
          "Phase 1111; WIRE_FORMAT.md 3.6.8, 19.1; docs/SSR.md (embed)"
       |> obliged
           [ owes
                 ObligationClaim.AccessibleNameAlways
                 "WIRE_FORMAT.md 3.6.8"
                 "a `title` attribute carrying the resolved title is ALWAYS emitted - the title is mandatory on the wire and a browsing context has no decorative case"
             owes
                 ObligationClaim.SandboxAlwaysExactlyDeclared
                 "WIRE_FORMAT.md 3.6.8"
                 "`sandbox` is emitted on every embed and is EMPTY when no permission is declared; the tokens it carries are exactly the declared relaxations, de-duplicated and in declaration order, and `AllowFullscreen` rides `allow` rather than `sandbox`"
             owes
                 ObligationClaim.RefusedEmbedSourceOmitted
                 "WIRE_FORMAT.md 19.1"
                 "a `src` the `embed` egress class refuses omits the attribute entirely - an `<iframe>` at the refusal URL renders that page, where one with no `src` is an empty frame that fetches nothing - and the refusal is recorded as the egress-refusal data attribute" ])

      // Phase 2490 — a figure case's optional `locale` routes the value through the
      // host's locale formatter (the `Binding.Format` route and its caveat).
      row
          "Metric"
          false
          "the label + value source + format, the figure cases with their optional `locale`"
          "the resolved, formatted metric tile; a figure whose format declares a `locale` reads through the host's locale formatter, as a `Binding.Format` slot does, and every other figure through the locale-free projection"
          RichTier.None
          [ "figure-locale-en-gb"; "figure-decimals-en-gb" ]
          "WIRE_FORMAT.md 3.2; docs/SSR.md (per-kind server behaviour); Phase 2490; Phase 2499"
      |> announces
          [ { pinsRole "the trend glyph beside the figure" "img" with
                Condition =
                    Some
                        "a `trend` binding that resolves to a number; the glyph is a direction, so it carries the sentiment as its accessible name rather than being read out as a character" } ]

      (row
          "Modal"
          true
          "the child tree, the `open` `Binding<bool>`, the heading / dismissable declarations, and the modality with its anchor"
          "rendered INLINE at its tree position - no portal, ever, in either modality. A BLOCKING modal is CSS-positioned (`position: fixed`, `z-index: var(--fuaran-z-modal)`) over a backdrop, with `role=\"dialog\"` + `aria-modal=\"true\"`. A POPOVER carries the `fuaran-popover` family, `role=\"dialog\"` and NO `aria-modal`, no backdrop rule and no positioning at all in the stylesheet - the static floor is the surface IN FLOW at its own document position, with the declared anchor riding as a data attribute that records the id was read. A closed surface stays in the DOM behind the native `[hidden]` attribute rather than being omitted, in both modalities"
          (RichTier.Behavioural(
              "the modal's focus trap, restore-focus and Esc-to-dismiss; the popover's anchored placement, edge flip and light dismiss",
              "attached on hydration and applied imperatively to the mounted element; behaviour and inline geometry, not structure, so neither can cause a hydration mismatch"
          ))
          [ "modal-1"; "popover-anchored-1"; "popover-open-1" ]
          "Phase 289; Phase 1119; WIRE_FORMAT.md 3.2 + 3.6.11; docs/SSR.md (overlay + overflow render-fidelity contract)"
       |> obliged
           [ owes
                 ObligationClaim.AriaModalOnlyWhenBlocking
                 "WIRE_FORMAT.md 3.6.11"
                 "`aria-modal=\"true\"` is emitted for `modality: Modal` and never for `modality: Popover`; both carry `role=\"dialog\"`, and the popover carries no scrim element for the same reason - the page behind it is genuinely still there" ]
       |> announces [ pinsRole "the dialog surface, in BOTH modalities" "dialog" ])

      plain
          "Mount"
          "the guest tree reference and the isolation boundary declaration"
          "the guest subtree rendered within its isolation boundary; the host-bubble channel is host composition, not a rendered affordance"

      plain "Progress" "the value source + max" "the resolved progress element"

      row
          "ScrollArea"
          true
          "the child tree, the scroll orientation, optional pixel bounds, and optional `followEnd` pin"
          "a `fuaran-scrollarea-{vertical,horizontal,both}` overflow container whose clip and scrollbar are entirely CSS-owned, with a structural `role=\"region\"`, a LOWERCASE `tabindex=\"0\"` scroll target (lowercase deliberately: the camelCase form diverges from what React normalises the client's `tabIndex` to), and `data-fuaran-follow-end=\"true\"` when `followEnd` is enabled. Pixel bounds render as an identical inline `max-height`/`max-width` on both sides; hydration imperatively maintains `followEnd` scroll-to-bottom on append without altering the DOM"
          RichTier.None
          [ "scroll-1"; "scroll-follow-end-1" ]
          "Phase 289; Phase 3180; WIRE_FORMAT.md 3.2; docs/SSR.md (overlay + overflow render-fidelity contract)"

      row
          "Select"
          false
          "the options, the bound value and the multiple flag"
          "the `<select>` (with the `multiple` attribute and no scalar `value` in multi mode) carrying its classes and resolved selection, inert server-side"
          (RichTier.Behavioural(
              "selection write-back is wired on hydration",
              "the control is inert server-side (Phase 143); the declarative floor is write-back to the control's own writable binding"
          ))
          []
          "Phase 291; docs/SSR.md (Input - rendered inert)"

      plain "Skeleton" "the skeleton shape declaration" "the full structural placeholder element"

      // Phase 1098 - `clientOnly` -> `none`. The bespoke per-host polyline is
      // retired for a `Sparkline -> Drawing` lowering through the shared
      // `DrawingSvg` builder, so the server and the client emit the same bytes
      // by construction and there is no client-only tier left to exclude from
      // parity. This was the only geometry-bearing kind in the vocabulary so
      // excluded; `Drawing` has said `none` since Phase 525 for the same reason.
      // `sensitive` stays true - the series values are still author data.
      //
      // Phase 1704 - the two float-sequence RESOLUTION claims (§24.7). They sit
      // on this KIND row and not in `traits`, and the distinction is the one
      // Phase 1696 drew: a trait is a member of the node ENVELOPE that every
      // kind owes alike, and `SparklineSpec.source` is a member of ONE kind's
      // spec. It is also the format's only float-sequence slot, so a trait
      // would be a population of one declared as though it rode forty-three.
      //
      // `state-absent-default` joins `spark-1` in the fixtures, and it is what
      // gives the two claims a corpus document to be asserted over: it is the
      // corpus's only BOUND-source sparkline (`$state.series`), and a resolution
      // claim needs a slot a host store can reach. It also pins the half of the
      // fallback prose nothing pinned before - what an UNRESOLVED series renders.
      (row
          "Sparkline"
          true
          "the series values"
          "the `fuaran-sparkline` hook element wrapping a deterministic SVG built by the shared `DrawingSvg` builder from the bounded `Sparkline` lowering, byte-identical on both sides; an unresolved or empty series keeps the em-dash placeholder - a readable, deterministic stand-in rather than a blank"
          RichTier.None
          [ "spark-1"; "state-absent-default" ]
          "Phase 644 4k; Phase 1098; Phase 1704; WIRE_FORMAT.md 24.7; docs/SSR.md (Display.Sparkline)"
       |> obliged
           [ owes
                 ObligationClaim.FloatSeqReadsElementWise
                 "WIRE_FORMAT.md 24.7"
                 "a host-fed series yields exactly one reading per element - an element that is not a number reads as NaN in its OWN position, and the host neither drops it, truncates the series at it, nor abandons the whole series because of it. A series index is a position, so a dropped element slides every later reading one place left"
             owes
                 ObligationClaim.FloatSeqAcceptSetClosed
                 "WIRE_FORMAT.md 24.7"
                 "an element is a number only where it is a JSON number or one of §7's three quoted sentinels; a decimal string such as `\"3.5\"` is NOT one, because the decode path at this same slot refuses it and a resolver that admitted more would make the accept set its runtime's rather than the format's" ])

      plain
          "SplitPanel"
          "the two child subtrees, the split weight, and optional `weightStateKey`, `collapsedStateKey`, `minWeight`, and `maxWeight` declarations"
          "in static mode (both `weightStateKey` and `collapsedStateKey` absent), the unchanged two-pane container; when either state key is declared (Phase 3342 / D119), the interactive container (`fuaran-split-interactive`, plus `fuaran-split-collapsed` and `data-collapsed=\"true\"` when collapsed), the panes sized through `Csp.Declarations.splitPane` (zero inline `style` under `CspMode.Strict`), a focusable `role=\"separator\"` divider (`aria-orientation=\"vertical\"`, deterministic half-up integer `aria-valuemin`/`aria-valuemax`/`aria-valuenow`), and a sibling `.fuaran-split-collapse-toggle` button when `collapsedStateKey` is set — identical on client and SSR, with pointer-capture drag, keyboard arrow/Home/End resizing, and collapse state writes through `CanDispatch` wired on hydration"
      |> announces
          [ { pinsRole "the interactive split divider" "separator" with
                Condition = Some "a SplitPanel declaring `weightStateKey` or `collapsedStateKey`" } ]

      row
          "Stepper"
          false
          "the step declarations and the active-step binding"
          "the full structural step list with the active step marked, ARIA-complete"
          (RichTier.Behavioural("step selection is wired on hydration", "the control is inert server-side (Phase 143)"))
          []
          "docs/SSR.md (Layout)"

      plain "SummaryList" "the summary rows" "the full structural list, classes identical on both sides"

      plain
          "Switch"
          "the selector binding and the per-case child subtrees"
          "the case matching the resolved initial value, else the default. The client's first render reads the same seeded value, so both sides emit the same tree shape"

      row
          "Tabs"
          false
          "the tab declarations, their panels, and the active-tab binding"
          "a static `role=\"tablist\"` plus the active panel, ARIA-complete"
          (RichTier.Behavioural(
              "keyboard navigation and tab switching are wired on hydration",
              "the control is inert server-side (Phase 143); switching a tab after hydration is interaction, not a fidelity tier"
          ))
          []
          "docs/SSR.md (Layout.Tabs)"
      |> announces
          [ pinsRole "the tab bar" "tablist"
            pinsRole "each tab header button" "tab"
            pinsRole "the active panel" "tabpanel" ]

      // Phase 2536 — plain running text: no parse, no enhancement tier.
      row
          "Text"
          false
          "the text as a `TextSource`, never parsed"
          "the resolved words, HTML-escaped into one `<span>` inside the node wrapper, byte-identical on both sides and on every host"
          RichTier.None
          [ "text-1" ]
          "Phase 2536; WIRE_FORMAT.md 3.2"

      row
          "Toast"
          true
          "the content, the `open` `Binding<bool>`, and the tone"
          "rendered INLINE at its tree position with no portal, always emitted, `role=\"status\"` + `aria-live=\"polite\"`, and `[hidden]` when closed rather than absent. This is the DECLARATIVE, hydration-stable notification surface; the imperative `Action.Notify` path renders no node at all and is a host-chrome trigger, not a tier of this kind"
          RichTier.None
          [ "toast-1" ]
          "Phase 289; WIRE_FORMAT.md 3.2 (Toast vs Action.Notify); docs/SSR.md"
      |> announces
          [ { pinsRole "the toast surface" "status" with
                Live = Some LiveRegionKind.Polite } ]

      row
          "Toggle"
          false
          "the label, the bound boolean value, the disabled flag and the Switch | Checkbox appearance"
          "a `<label class=\"fuaran-toggle fuaran-toggle-{switch,checkbox}\">` wrapping an `<input class=\"fuaran-toggle-input\" type=\"checkbox\">` (carrying `role=\"switch\"` and resolved `aria-checked` at `Switch`, and native checkbox role with no `role=\"switch\"` at `Checkbox`) plus a `<span class=\"fuaran-toggle-label\">`, inert server-side"
          (RichTier.Behavioural(
              "change dispatch and State/Filter write-back are wired on hydration",
              "the control is inert server-side (Phase 143); the declarative floor is boolean write-back to a State/Filter value binding"
          ))
          [ "toggle-switch-1"; "toggle-checkbox-1" ]
          "Phase 2538 (D104); WIRE_FORMAT.md 3.2; docs/SSR.md (Input - rendered inert)"

      // Phase 1120 — `Tree` carries a RICH tier where `Disclosure` and `Tabs`
      // carry Behavioural ones, and the difference is the whole admission. Those
      // two are inert server-side and gain their toggling on hydration; a tree is
      // COMPLETE server-side — the hierarchy, the ARIA, the roving tabindex and
      // the statically-resolvable expanded state all reach a reader with no
      // script — and what hydration adds is MOVEMENT within a widget that is
      // already correctly announced. A reader with JavaScript off gets a
      // navigable, correctly-levelled hierarchy rather than a control that does
      // nothing.
      row
          "Tree"
          true
          "the recursive TreeItem rows, and the names of the two State slots the reader's expansion and selection live in - never the state itself, and never a per-row expanded flag"
          "nested `<ul role=\"tree\">` / `<li role=\"treeitem\">` / `<ul role=\"group\">`, every row carrying a stated `aria-label`, `aria-level`, `aria-setsize` and `aria-posinset`; `aria-expanded` on rows that HAVE children and on no others, reflecting the statically-resolvable expanded state; `aria-selected` only where a selection key is named; and EXACTLY ONE row at `tabindex=\"0\"` with every other at `-1` - the widget is one tab stop, computed from state alone so the server and the client's first frame agree. No script at any point"
          (RichTier.Behavioural(
              "the six key bindings - Down/Up move between visible rows, Right opens a closed parent and then moves into it, Left closes an open row and otherwise moves to its parent, Home/End reach the first and last visible row - plus the expansion and selection writes",
              "the server rendering is COMPLETE and navigable by assistive technology; what hydration adds is movement, not legibility"
          ))
          [ "tree-1"; "tree-expanded-1"; "tree-selection-1" ]
          "Phase 1120; WIRE_FORMAT.md 3.6.12, 21.5; docs/SSR.md (the Tree server floor)"
      |> obliged
          [ owes
                ObligationClaim.AccessibleNameAlways
                "WIRE_FORMAT.md 3.6.12"
                "every row carries a stated `aria-label` equal to its visible label - a treeitem OWNS its child group, so a name computed from contents would read the whole branch out as the row's own name" ]
      |> announces
          [ pinsRole "the root list" "tree"
            pinsRole "each row" "treeitem"
            { pinsRole "the nested child list under an expandable row" "group" with
                Condition = Some "a row that HAS children" } ] ]

/// The canonical wire-kind enumeration this table declares a posture for — the
/// `kind.$type` vocabulary of WIRE_FORMAT.md 3.2, Ordinal-sorted.
///
/// Phase 2039 — GENERATED, not pinned: `Generated.allWireTags` is emitted from
/// the same IDL the encoder and decoder are, so a new `NodeKind` reaches this
/// list in the regeneration that admits it. The completeness test still measures
/// it against the corpus's `manifest.json` `kinds` array and fails until the new
/// kind has a row above.
let wireKindNames: string list = Generated.allWireTags

/// The wire discriminator of a node's kind — the token this table is keyed by.
///
/// `Kind.name` is the KIND-CONSTRAINT vocabulary, which coincides with the wire
/// token for every kind but one: `NodeKind.DataGrid` tags as `"Grid"` there and
/// `"DataGrid"` on the wire (moving `Kind.name` would break every published
/// `kindConstraint`). Phase 2039 — this is `KindPolicy.wireKindName`, which reads
/// the generated tag the encoder writes.
let wireNameOf (kind: NodeKind<'Msg>) : string = KindPolicy.wireKindName kind

/// The declared posture of a wire kind, or `None` for a kind with no row (which
/// the completeness test makes impossible for a canonical kind, and which is the
/// honest answer for an unknown kind preserved by the 15.3 tolerance path).
let tryFind (wireKind: string) : FidelityRow option =
    all |> List.tryFind (fun r -> r.Kind = wireKind)

/// The posture of a node's own kind.
let ofNode (node: Node<'Msg>) : FidelityRow option = tryFind (wireNameOf node.Kind)

// ─── Obligation coverage (Phase 1105) ────────────────────────────────────────
//
// The reporting shape every adopting host uses, declared once here so the hosts
// answer the same question in the same words rather than each inventing a way to
// say "we did not check that".

/// Every declared obligation, paired with the kind that owes it, in table order.
let allObligations: (string * Obligation) list =
    [ for r in all do
          for o in r.Obligations -> r.Kind, o ]

/// Every TRAIT obligation, paired with the trait that owes it (Phase 1696).
///
/// The sibling of `allObligations` over the other SUBJECT population. A host's
/// registry is keyed by `(subject, claim id)` where the subject is a kind name
/// or a trait id, which is why the two enumerations have the same shape and the
/// trait id carries a dot no kind name can.
let allTraitObligations: (string * TraitObligation) list =
    [ for t in allTraits do
          for o in t.Obligations -> t.Trait, o ]

// ─── Kind-intrinsic ARIA — the enumeration + the query (Phase 1591) ──────────

/// Every kind-intrinsic emission, paired with the kind that pins it, in table
/// order. The artefact writer and the AI-tools surface both project this rather
/// than re-walking `all`, so the artefact and an agent's answer cannot disagree
/// about what the table says.
let allIntrinsics: (string * IntrinsicAria) list =
    [ for r in all do
          for i in r.Intrinsic -> r.Kind, i ]

/// The kinds that pin something, in table order.
let announcedKinds: string list =
    all
    |> List.filter (fun r -> not (List.isEmpty r.Intrinsic))
    |> List.map (fun r -> r.Kind)

/// Does the renderer announce this kind of its own accord — a role or a live
/// region emitted whatever the node's `Accessibility` trait declares?
///
/// `false` for a kind with no row at all, which is the honest reading of an
/// unknown kind: nothing is KNOWN to be pinned. It is not a claim of silence.
let announcesIntrinsically (wireKind: string) : bool =
    match tryFind wireKind with
    | Some r -> not (List.isEmpty r.Intrinsic)
    | None -> false

/// The one-line rendering of an intrinsic emission, so every surface that shows
/// one shows the same sentence.
let describeIntrinsic (kind: string) (a: IntrinsicAria) : string =
    let attrs =
        [ match a.Role with
          | Some r -> "role=\"" + r + "\""
          | None -> ()
          match a.Live with
          | Some l -> "aria-live=\"" + liveRegionToken l + "\""
          | None -> () ]
        |> String.concat " + "

    let condition =
        match a.Condition with
        | Some c -> " when " + c
        | None -> " on every instance"

    let tier =
        match a.Tier with
        | IntrinsicTier.BothPipelines -> "both pipelines"
        | IntrinsicTier.ClientOnly why -> "CLIENT ONLY (" + why + ")"

    kind + "/" + a.Element + ": " + attrs + condition + " [" + tier + "]"

/// A host's answer for one declared obligation.
///
/// `Unchecked` is the case the whole mechanism exists for. A host that renders a
/// kind and has no checker for one of its claims must say so, WITH a reason —
/// "not checked" is not "passed", and an obligation that quietly falls out of a
/// host's suite is exactly the silent failure the closed vocabulary replaces.
[<RequireQualifiedAccess>]
type ObligationOutcome =
    /// The host renders this kind and its suite asserts this claim in emitted
    /// output.
    | Asserted
    /// The host renders this kind but has no checker for this claim yet.
    | Unchecked of reason: string
    /// The host does not render this kind at all, so the claim does not arise.
    /// Distinct from `Unchecked`: nothing is owed, rather than owed and unpaid.
    | NotRendered of reason: string

/// One line of a host's obligation report.
type ObligationReport =
    {
        /// The SUBJECT that owes the claim: a canonical kind name, or — since
        /// Phase 1696 — the id of a node-level trait (`style.direction`). The
        /// field keeps its name because it is a shipped surface; the dot in a
        /// trait id is what tells the two populations apart.
        Kind: string
        ClaimId: string
        Statement: string
        Section: string
        Outcome: ObligationOutcome
    }

/// Project the declaration through a host's own answer, producing one report
/// line per declared obligation. A host supplies `statusOf`; the enumeration is
/// the declaration's, never the host's, so a NEW obligation appears in the
/// report the moment it is declared rather than when someone remembers it.
let reportWith (statusOf: string -> ObligationClaim -> ObligationOutcome) : ObligationReport list =
    [ for (kind, o) in allObligations ->
          { Kind = kind
            ClaimId = claimId o.Claim
            Statement = o.Statement
            Section = o.Section
            Outcome = statusOf kind o.Claim }
      // Phase 1696 — the TRAIT obligations, after the kind ones and in the same
      // shape. Appended here rather than left to each host to remember: the
      // whole mechanism is that the ENUMERATION is the declaration's, so a trait
      // declared tomorrow must reach a host's report without that host changing
      // anything but its answer.
      for (traitId, o) in allTraitObligations ->
          { Kind = traitId
            ClaimId = claimId o.Claim
            Statement = o.Statement
            Section = o.Section
            Outcome = statusOf traitId o.Claim } ]

/// The report lines a host must SURFACE: everything it did not assert. Empty is
/// the only silent result — anything else is printed, so an unchecked obligation
/// is visible in the run rather than inferable from its absence.
let unasserted (report: ObligationReport list) : ObligationReport list =
    report
    |> List.filter (fun line ->
        match line.Outcome with
        | ObligationOutcome.Asserted -> false
        | _ -> true)

/// The one-line rendering of a report line, so the same sentence appears in
/// every host's output.
let describeReport (line: ObligationReport) : string =
    let outcome =
        match line.Outcome with
        | ObligationOutcome.Asserted -> "asserted"
        | ObligationOutcome.Unchecked reason -> "UNCHECKED (" + reason + ")"
        | ObligationOutcome.NotRendered reason -> "not rendered (" + reason + ")"

    line.Kind + "/" + line.ClaimId + " [" + line.Section + "]: " + outcome

// ─── Badge derivation ────────────────────────────────────────────────────────
//
// The consumer-facing projection: three segments per node, derived from the row
// rather than hand-annotated. A surface that shows per-node fidelity badges
// (the degradation-ladder exhibit is the motivating one) reads these; it must
// hard-code nothing, because a hard-coded badge is precisely the second source
// of truth this manifest exists to remove.

/// One badge segment: which tier, whether the kind HAS that tier, and the
/// detail a hover surface shows.
type BadgeSegment =
    { Tier: string
      Present: bool
      Detail: string }

/// The three-segment fidelity badge for a row: source / fallback / rich.
///
/// `Present = false` on the rich segment means the kind declares no client-only
/// tier at all, which is a positive statement ("the fallback IS the render"),
/// not missing information. A `Behavioural` rich tier is present but marked as
/// such in its detail: it adds behaviour, never DOM.
let badge (r: FidelityRow) : BadgeSegment list =
    [ { Tier = "source"
        Present = true
        Detail = r.Source }
      { Tier = "fallback"
        Present = true
        Detail = r.Fallback }
      { Tier = "rich"
        Present =
          match r.Rich with
          | RichTier.None -> false
          | _ -> true
        Detail =
          match r.Rich with
          | RichTier.None -> "no client-only tier - the parity-checked fallback is the whole render"
          | RichTier.Behavioural(enhancement, seam) ->
              "behaviour only, no DOM change: " + enhancement + " (" + seam + ")"
          | RichTier.ClientOnly(technique, seam) ->
              "client-only, outside every parity comparison: " + technique + " (" + seam + ")" } ]

// ─── The speech column (Phase 1813) ──────────────────────────────────────────
//
// A render target the tiers above do not reach: a surface with no pixels. The
// speech projection (`Fuaran.UI.Renderer.Server.Speech`) walks a tree and
// produces a spoken script; this column declares, per canonical wire kind, what
// that projection does with the kind when the node carries no
// `accessibility.speak` of its own. `speak` (Phase 1812) wins over every ruling
// below, on every kind: it is the author's own words for what the node says
// aloud, and the projection reads it exactly.
//
// The column is a SEPARATE TABLE rather than a field on `FidelityRow` for two
// reasons. It rules on a different target (the tiers answer "how far is this
// render held to the parity contract?", this answers "what is said?"), and
// widening the published row record would break every full-literal
// construction of it for a column most readers of the row never consult.
// Completeness is held the way the rows are: a test measures this table against
// `all`, so a kind that gains a row cannot ship without a speech ruling, and the
// emitter refuses to write a kind it has no ruling for.

/// What the speech projection does with a kind's own content. Four classes, the
/// closed set `render-fidelity.json` enumerates as `speechClasses`; the note is
/// the per-kind derivation, stated for a reader who has to reproduce it.
[<RequireQualifiedAccess>]
type SpeechRuling =
    /// The kind carries authored prose, and that prose is read aloud as written.
    | Spoken of note: string
    /// The utterance is COMPOSED from what the node already carries - typed
    /// fields, a heading, its accessible label, its children in authored order.
    | Derived of note: string
    /// The kind is announced as what it is and its content is never pretended
    /// at: an interactive or client-drawn surface a listener cannot operate.
    | AnnouncedOnly of note: string
    /// Nothing is said. Every such node is REPORTED as omitted, never dropped.
    | Omitted of note: string

/// The class token a ruling carries in `render-fidelity.json`.
let speechClassId (ruling: SpeechRuling) : string =
    match ruling with
    | SpeechRuling.Spoken _ -> "spoken"
    | SpeechRuling.Derived _ -> "derived"
    | SpeechRuling.AnnouncedOnly _ -> "announced-only"
    | SpeechRuling.Omitted _ -> "omitted"

/// The per-kind derivation note a ruling carries.
let speechNote (ruling: SpeechRuling) : string =
    match ruling with
    | SpeechRuling.Spoken note
    | SpeechRuling.Derived note
    | SpeechRuling.AnnouncedOnly note
    | SpeechRuling.Omitted note -> note

/// The closed class vocabulary, in the order `render-fidelity.json` emits it:
/// each class id and what it means for a listener.
let speechClasses: (string * string) list =
    [ "spoken", "the kind's authored prose is read aloud as written"
      "derived",
      "the utterance is composed from what the node already carries - typed fields, a heading, its accessible label, its children in authored order"
      "announced-only",
      "the node is announced as what it is and its content is never pretended at - an interactive or client-drawn surface a listener cannot operate"
      "omitted", "nothing is said, and the node is reported in the projection's omission list rather than dropped" ]

/// The speech ruling for every canonical wire kind, ordered by wire name
/// (Ordinal), so a new kind lands as one clean insert.
///
/// Four rules hold across the table and are stated once here rather than on
/// every row: a node whose `accessibility.speak` resolves says exactly that; a
/// node whose `accessibility.hidden` resolves true, or whose `visible` resolves
/// false, is excluded with its whole subtree; `accessibility.liveRegion` does
/// not move a node out of authored order (a script is read once, top to bottom,
/// so there is no later update for politeness to schedule); and a spoken or
/// derived LEAF kind whose own content resolves to nothing falls back to its
/// accessible label before it is reported as having nothing sayable (a
/// container is reported only when neither it nor any descendant said anything).
///
/// An announcement reads `<noun>[: <name>][, <detail>]`. The name is the node's
/// accessible label where one resolves, else the kind's own naming field (a
/// button's label, a chart's title); a bracketed part is left out, cleanly, when
/// it resolves to nothing.
let speechRulings: (string * SpeechRuling) list =
    [ "Badge", SpeechRuling.Derived "the resolved label, as one short utterance"
      "Box",
      SpeechRuling.Derived
          "no utterance of its own beyond a headed box's heading (emphasised); its children speak in authored order"
      "Button", SpeechRuling.AnnouncedOnly "'Button: <label>' - the declared action is never described as done"
      "Callout", SpeechRuling.Spoken "the heading (emphasised) then the body, as authored"
      "Chart",
      SpeechRuling.AnnouncedOnly
          "'Chart: <title>' - the series are not read out; `speak` is how an author supplies the spoken summary"
      "CodeBlock",
      SpeechRuling.AnnouncedOnly
          "'Code block (<language>)[: <name>], <n> lines' - source text read aloud is noise rather than content"
      "Custom", SpeechRuling.AnnouncedOnly "'Component: <accessible label, else the component id>'"
      "DataGrid",
      SpeechRuling.AnnouncedOnly
          "'Table[: <name>], <n> rows, <m> columns' for the static-rows form, else 'Table[: <name>]'; the cells are not read out"
      "Disclosure",
      SpeechRuling.Derived
          "the heading (emphasised) then its children, always - a spoken summary that skips a closed section is a lie about what it contains"
      "Divider", SpeechRuling.Derived "the resolved label where present; an unlabelled divider says nothing"
      "Drawing", SpeechRuling.AnnouncedOnly "'Diagram: <title>', then the description where one is declared"
      "Embed", SpeechRuling.AnnouncedOnly "'Embedded view: <title>'"
      "ErrorBoundary",
      SpeechRuling.Derived
          "the protected child speaks; the fallback is a client-runtime path and is reported as not taken"
      "Fact", SpeechRuling.Derived "'<label>: <value>', then the help text"
      "FileUpload", SpeechRuling.AnnouncedOnly "'File upload: <label>'"
      "Filters", SpeechRuling.AnnouncedOnly "'Filters[: <name>], <n> fields'"
      "Form", SpeechRuling.AnnouncedOnly "'Form[: <name>], <n> fields' - a form is never filled in by voice here"
      "FragmentDecl", SpeechRuling.Omitted "a template declaration says nothing, here as everywhere"
      "FragmentRef",
      SpeechRuling.Derived
          "expanded against the tree's fragment registry, the body speaks; an unresolved reference is reported"
      "Heading", SpeechRuling.Spoken "the text, emphasised, with a long pause after - a heading announces a section"
      "Icon",
      SpeechRuling.Derived
          "the icon's declared label, else its accessible label; an icon with neither is decorative and is reported as omitted"
      "Image",
      SpeechRuling.Derived "'Image: <alt>'; an EMPTY alt declares the image decorative, and it is reported as omitted"
      "LabelValueRow", SpeechRuling.Derived "'<label>: <value>', the value formatted through the declared format"
      "Link", SpeechRuling.Derived "'Link: <label>'"
      "List", SpeechRuling.Spoken "one utterance per item, numbered for an ordered list"
      "Map", SpeechRuling.AnnouncedOnly "'Map[: <name>]' - the markers are not read out"
      "Markdown",
      SpeechRuling.Spoken
          "the one deterministic GFM render, read as its text: markup removed, entities decoded, one utterance per block"
      "Math",
      SpeechRuling.AnnouncedOnly "'Formula[: <name>]' - LaTeX read aloud is not mathematics; `speak` supplies a reading"
      "Media", SpeechRuling.AnnouncedOnly "'Video: <label>' or 'Audio: <label>'"
      "Metric",
      SpeechRuling.Derived
          "'<label>: <value>' with the value through its format, then 'trend <trend>' through the trend format, then the subtext"
      "Modal", SpeechRuling.AnnouncedOnly "'Dialog: <heading>' - an overlay's content is not read into the page"
      "Mount", SpeechRuling.AnnouncedOnly "'Embedded view[: <name>]' - the guest tree attaches client-side"
      "Progress", SpeechRuling.Derived "'<label>: <n> percent', or 'In progress' when indeterminate"
      "ScrollArea", SpeechRuling.Derived "no utterance of its own; its children speak in full"
      "Select", SpeechRuling.AnnouncedOnly "'Selection: <label>'"
      "Skeleton", SpeechRuling.Omitted "a loading placeholder describes a state a script is never read in"
      "Sparkline", SpeechRuling.AnnouncedOnly "'Trend line[: <name>]' - the points are not read out"
      "SplitPanel", SpeechRuling.Derived "no utterance of its own; the panes speak in authored order"
      "Stepper", SpeechRuling.AnnouncedOnly "'Step-by-step section[: <name>], <n> steps'"
      "SummaryList", SpeechRuling.Derived "the heading (emphasised) then its children"
      "Switch",
      SpeechRuling.Derived
          "the case matching the resolved selector, else the default; every other case is reported as not taken"
      "Tabs",
      SpeechRuling.AnnouncedOnly
          "'Tabbed section[: <name>], <n> tabs' - reading only the active panel would be a lie about how much the section contains"
      "Text", SpeechRuling.Spoken "the text as written, one utterance"
      "Toast", SpeechRuling.Spoken "an OPEN toast reads its message; a closed one is reported as omitted, never read"
      "Toggle", SpeechRuling.AnnouncedOnly "'Switch: <label>' or 'Checkbox: <label>'"
      "Tree", SpeechRuling.AnnouncedOnly "'Hierarchy[: <name>]' - a listener can expand nothing" ]

/// The speech ruling of a wire kind, or `None` for a kind with no ruling (which
/// the completeness test makes impossible for a kind that has a fidelity row).
let speechOf (wireKind: string) : SpeechRuling option =
    speechRulings
    |> List.tryPick (fun (k, r) -> if k = wireKind then Some r else None)

// ─── The Adaptive Card column (Phase 1814) ───────────────────────────────────
//
// A render target this library will never ship a renderer for: the Adaptive
// Card renderers already inside other hosts' clients. The projection
// (`Fuaran.UI.Renderer.Server.AdaptiveCard`) lowers a tree to one Adaptive Card
// at schema 1.4, the newest version both Teams and Outlook render, and this
// column declares, per canonical wire kind, what it does with the kind.
//
// A SEPARATE TABLE beside `speechRulings`, for the reasons given there: it
// rules on a different target, and widening the published row record would
// break every full-literal construction of it. Completeness is held the same
// way: a test measures this table against `all`, the emitter refuses a kind it
// has no ruling for, and the projection matches `NodeKind` exhaustively, so a
// new kind fails to compile there before it can fail a test here.

/// What the Adaptive Card projection does with a kind. Five classes, the closed
/// set `render-fidelity.json` enumerates as `adaptiveCardClasses`.
[<RequireQualifiedAccess>]
type CardRuling =
    /// The kind has a card counterpart and projects to it.
    | Mapped of elements: string list * note: string
    /// A structure carrier: the node lays out its children, which project.
    | Structural of elements: string list * note: string
    /// Projected to a labelled link to the live surface (`Action.OpenUrl`), or
    /// to a labelled note when the host declares no live surface. Never a
    /// half-working control.
    | OpenLive of note: string
    /// The content survives as literal text and its form does not.
    | FlattenToText of elements: string list * note: string
    /// Nothing is emitted, and the node is named in the degradation list.
    | Omitted of note: string

/// The class token a ruling carries in `render-fidelity.json`.
let cardClassId (ruling: CardRuling) : string =
    match ruling with
    | CardRuling.Mapped _ -> "mapped"
    | CardRuling.Structural _ -> "structural"
    | CardRuling.OpenLive _ -> "open-live"
    | CardRuling.FlattenToText _ -> "flatten-to-text"
    | CardRuling.Omitted _ -> "omitted"

/// The per-kind note a ruling carries.
let cardNote (ruling: CardRuling) : string =
    match ruling with
    | CardRuling.Mapped(_, note)
    | CardRuling.Structural(_, note)
    | CardRuling.FlattenToText(_, note)
    | CardRuling.OpenLive note
    | CardRuling.Omitted note -> note

/// The Adaptive Card element types the node itself may emit at its own level
/// (a container's children add their own). An open-live node emits an
/// `ActionSet` holding one `Action.OpenUrl`, or a `RichTextBlock` note when the
/// host declared no live surface; an omitted node emits nothing.
let cardElements (ruling: CardRuling) : string list =
    match ruling with
    | CardRuling.Mapped(elements, _)
    | CardRuling.Structural(elements, _)
    | CardRuling.FlattenToText(elements, _) -> elements
    | CardRuling.OpenLive _ -> [ "ActionSet"; "RichTextBlock" ]
    | CardRuling.Omitted _ -> []

/// The closed class vocabulary, in the order `render-fidelity.json` emits it.
let cardClasses: (string * string) list =
    [ "mapped", "the kind projects to its Adaptive Card counterpart"
      "structural", "the node lays out its children in a Container or ColumnSet, and the children project"
      "open-live",
      "a labelled Action.OpenUrl to the live surface, or a labelled note when none is declared; never a half-working control"
      "flatten-to-text", "the content survives as literal text in a RichTextBlock; the form does not"
      "omitted", "nothing is emitted, and the node is named in the projection's degradation list" ]

/// The Adaptive Card ruling for every canonical wire kind, ordered by wire name
/// (Ordinal), so a new kind lands as one clean insert.
///
/// Four rules hold across the table and are stated once here: a node whose
/// `visible` resolves false is omitted with its subtree; every binding resolves
/// ONCE, at projection time, and the card is inert after that; every string
/// reaches the card as literal text (a `TextRun`, which hosts never read as
/// markdown, or a `Fact` escaped against the markdown hosts apply there); and
/// every URL passes the context's destination policy before it is written.
let cardRulings: (string * CardRuling) list =
    [ "Badge",
      CardRuling.FlattenToText(
          [ "RichTextBlock" ],
          "the label as a bold TextRun coloured by the variant; the pill shape has no card form"
      )
      "Box",
      CardRuling.Structural(
          [ "Container"; "ColumnSet" ],
          "a Container; a horizontal flex row is a ColumnSet, a grid or masonry layout is a Container of ColumnSet rows; a Region/Outline Card gains emphasis style and its heading"
      )
      "Button",
      CardRuling.Mapped(
          [ "ActionSet"; "RichTextBlock" ],
          "an ActionSet holding one action: Navigate to an absolute allowed URL is Action.OpenUrl, an action the backend can run is Action.Execute with a declared verb, a client-only action is open-live; a disabled button is a note"
      )
      "Callout",
      CardRuling.Mapped([ "Container" ], "a Container styled by tone, holding the heading (bold) and the body")
      "Chart",
      CardRuling.OpenLive
          "a chart is drawn as SVG, which neither Teams nor Outlook renders in a card image; the title is the link text"
      "CodeBlock",
      CardRuling.FlattenToText(
          [ "RichTextBlock" ],
          "the source as one monospace TextRun; there is no highlighting pass and no copy control"
      )
      "Custom",
      CardRuling.OpenLive "a host renderer's output is outside this projection's audit, so it is linked, not embedded"
      "DataGrid",
      CardRuling.Mapped(
          [ "Container"; "ActionSet"; "RichTextBlock" ],
          "the staticRows form is a Container of ColumnSet rows under a bold header row (Table is a 1.5 element Outlook does not render); the row ceiling is the host limits' MaxGridRows, refused before projection; the client-library form is open-live"
      )
      "Disclosure",
      CardRuling.Structural(
          [ "Container" ],
          "always expanded: the heading (bold), then the children; a card that hides a section silently loses it"
      )
      "Divider",
      CardRuling.Mapped(
          [ "Container"; "TextBlock" ],
          "a top-separated subtle TextBlock holding the resolved label when labelled, or an empty top-separated hairline container when unlabelled"
      )
      "Drawing", CardRuling.OpenLive "inline SVG, for the same reason as Chart"
      "Embed", CardRuling.OpenLive "a third-party browsing context has no card form; the title is the link text"
      "ErrorBoundary",
      CardRuling.Structural(
          [],
          "the protected child projects; the fallback is a client-runtime path, reported as not taken"
      )
      "Fact",
      CardRuling.Mapped(
          [ "FactSet"; "RichTextBlock" ],
          "a FactSet row (adjacent Facts and LabelValueRows share one FactSet); help text follows as a subtle line"
      )
      "FileUpload", CardRuling.OpenLive "a card cannot carry a file"
      "Filters", CardRuling.OpenLive "filters re-query a live view, and the card is inert after projection"
      "Form",
      CardRuling.Mapped(
          [ "Container"; "ActionSet"; "RichTextBlock" ],
          "a Container of Input elements (Text, Number, Date, Toggle, ChoiceSet), then an ActionSet whose Action.Execute submits them; a field with no faithful input is substituted and declared"
      )
      "FragmentDecl", CardRuling.Omitted "a template declaration paints nothing, here as everywhere"
      "FragmentRef",
      CardRuling.Structural(
          [ "RichTextBlock" ],
          "expanded against the tree's fragment registry; an unresolved reference is a labelled note"
      )
      "Heading",
      CardRuling.Mapped(
          [ "RichTextBlock" ],
          "a bold TextRun sized by level (1 extraLarge, 2 large, 3 medium, 4 to 6 default)"
      )
      "Icon",
      CardRuling.Omitted
          "a card has no icon font, and the name alone would paint as a word; the icon is reported, not drawn"
      "Image",
      CardRuling.Mapped(
          [ "Image"; "RichTextBlock" ],
          "an Image at an absolute allowed URL with the alt as altText, then the caption; a refused or relative source degrades to the alt text"
      )
      "LabelValueRow",
      CardRuling.Mapped(
          [ "FactSet"; "RichTextBlock" ],
          "a FactSet row, the value formatted through the shared projection; adjacent rows share one FactSet"
      )
      "Link",
      CardRuling.Mapped(
          [ "RichTextBlock" ],
          "a TextRun whose selectAction is Action.OpenUrl at the allowed destination; a refused or relative destination is plain text"
      )
      "List",
      CardRuling.FlattenToText(
          [ "RichTextBlock" ],
          "one literal line per item, numbered or bulleted; a card has no list element outside markdown"
      )
      "Map", CardRuling.OpenLive "a client map library draws it; the server has markers, not a picture"
      "Markdown",
      CardRuling.Mapped(
          [ "RichTextBlock" ],
          "the one deterministic GFM render, one RichTextBlock per block: bold, italic, strikethrough and code become TextRun styles, a link at an allowed absolute destination keeps an Action.OpenUrl, an image becomes its alt text"
      )
      "Math",
      CardRuling.FlattenToText(
          [ "RichTextBlock" ],
          "the LaTeX source in a monospace TextRun; readable source beats invisible mathematics"
      )
      "Media",
      CardRuling.Mapped(
          [ "Media"; "ActionSet"; "RichTextBlock" ],
          "a Media element when the source is an absolute allowed URL whose extension names a MIME type, with the poster and the label as altText; otherwise open-live"
      )
      "Metric",
      CardRuling.Mapped(
          [ "Container" ],
          "a Container: the label (subtle), the formatted value (large, bold), the trend and comparisons, then the subtext"
      )
      "Modal", CardRuling.OpenLive "an overlay has no meaning in a card"
      "Mount", CardRuling.OpenLive "the guest tree attaches client-side; there is nothing to project"
      "Progress", CardRuling.FlattenToText([ "RichTextBlock" ], "'<label>: <n>%', or 'in progress' when indeterminate")
      "ScrollArea",
      CardRuling.Structural([ "Container" ], "a Container; a card has no clipping, and hidden content is lost content")
      "Select",
      CardRuling.OpenLive
          "a selection outside a Form has no submit to carry it, and an input that reaches nothing is a half-working control"
      "Skeleton", CardRuling.Omitted "a loading placeholder describes a state a delivered card is never in"
      "Sparkline", CardRuling.OpenLive "the polyline is drawn client-side"
      "SplitPanel", CardRuling.Structural([ "ColumnSet" ], "a two-column ColumnSet at the declared weights")
      "Stepper", CardRuling.OpenLive "step-by-step navigation needs the runtime"
      "SummaryList",
      CardRuling.Structural(
          [ "Container" ],
          "a Container: the heading (bold), then the children, whose adjacent Facts and LabelValueRows share one FactSet"
      )
      "Switch",
      CardRuling.Structural(
          [],
          "the case matching the resolved selector, else the default; the others are reported as not taken"
      )
      "Tabs",
      CardRuling.OpenLive
          "projecting only the active panel would be a lie about how much the section holds, so the card links to it"
      "Text",
      CardRuling.Mapped(
          [ "RichTextBlock" ],
          "one literal TextRun; a TextRun is never parsed, so the words need no escape"
      )
      "Toast",
      CardRuling.FlattenToText(
          [ "Container" ],
          "an OPEN toast is a Container styled by tone holding the message; a closed one is omitted and reported"
      )
      "Toggle",
      CardRuling.OpenLive
          "a standalone toggle outside a Form has no submit to carry it, and an input that reaches nothing is a half-working control"
      "Tree",
      CardRuling.OpenLive "a card can toggle nothing, so a faithful hierarchy would have to show every closed branch" ]

/// The Adaptive Card ruling of a wire kind, or `None` for a kind with no ruling
/// (which the completeness test makes impossible for a kind with a fidelity row).
let cardOf (wireKind: string) : CardRuling option =
    cardRulings
    |> List.tryPick (fun (k, r) -> if k = wireKind then Some r else None)
