module Fuaran.UI.Types

#if FABLE_COMPILER
// `emitJsExpr` in `Binding.coerceCell` — the Fable leg's runtime type test,
// which is how that leg reaches the parity the .NET leg gets from
// `Convert.ChangeType`. Scoped to the Fable branch: nothing on the .NET leg
// references it, and this module otherwise takes FSharp.Core and Fuaran.Core.
open Fable.Core.JsInterop
#endif

open Fuaran.Core

// ============================================================================
//  Fuaran — canonical type contract (§4b of the Fuaran design specification, dated 2026-05-21)
//
//  Resolves the four flagged design
//  defects and lifts Children into per-LayoutKind spec records per the §4b
//  amendment (lines 467–468). Smart constructors + Defaults.X live in
//  Fuaran.fs / Defaults.fs — this file owns the type contract only.
//
//  DESIGN-DEFECT RESOLUTIONS (session 2)
//
//   (1) Row-encoding for GridSpec — resolved 2026-05-21 via "(c) runtime obj
//       boundary, typed at the smart-constructor layer". GridSpec<'Msg>'s
//       row-typed fields stay `obj`-typed at the tree level (Source =
//       Binding<obj seq>, RowKey = obj -> string, Columns = obj list,
//       OnRowClick = (obj -> Action<'Msg>) option). The typed surface is the
//       smart-ctor `Fuaran.grid<'row,'Msg>` which accepts a typed `GridSpec<'row,
//       'Msg>` facade record (`GridSpecOf<'row,'Msg>`) and boxes its accessors
//       internally. Authors never see `obj`. The renderer (session 3+) trusts
//       the per-Kind type-tag invariant. See §4c lines 504–542 — the author
//       surface is unchanged under this encoding. Fallback (a) IGridSpec
//       visitor remains in the back pocket if (c)'s invariant proves leaky.
//
//   (2) Free type vars in Action.Call / Binding.Query / Binding.Selection —
//       resolved 2026-05-21 via the same smart-ctor boundary. Wire-level
//       payloads stay `obj`-typed (Action.Call: obj -> 'Msg; Binding.Query:
//       obj -> 'T; Binding.Selection: obj -> 'T). Typed entry points
//       (`Action.call`, `binding.query`, `binding.selection`) take typed
//       accessor functions (`'a -> 'Msg`, `'result -> 'T`, `'row -> 'T`) and
//       wrap them in obj-erasing closures.
//
//   (3) Children-as-positional vs §4b amendment ("Children are a record
//       field") — resolved 2026-05-21 by lifting Children into per-LayoutKind
//       spec records. NodeKind.Layout is now of LayoutKind (single argument);
//       each LayoutKind case carries its own spec record with a typed
//       `Children: Node<'Msg> list` field. Seven layouts: Dashboard, Stack,
//       Grid, SplitPanel, Tabs, Card, Stepper. Tree-ops apply uniformly
//       (`UpdateProp(id, "Children", ...)` is the same op shape as any other
//       field update) per the amendment rationale.
//
//   (4) Not actually a defect — `[<RequireQualifiedAccess>]` per DU is the
//       right answer (matches §4c examples: Action.Dispatch, Binding.Query,
//       CellFormat.Currency). Kept; "defect" framing removed.
// ============================================================================

// ─── Placeholders for types §4b references but does not define inline ──────
//     Session 2 fleshes out the bodies the canonical seed needs (MetricSpec,
//     CalloutSpec, ProgressSpec). The rest stay as TODO
//     single-case placeholders until session 3+ wires the renderer.

// JSON-valued payloads (NodeKind.Custom props, CellKind.Custom, Action.Notify /
// SetState / AiTool, TextSource.I18n args) carry the structured `Fuaran.Core.JVal`
// AST — the same canonical wire model the whole substrate encodes and decodes.
// The model has no `null` (omit the field instead, per WIRE_FORMAT.md), so a
// null-valued payload is unrepresentable by construction, and nested objects /
// arrays round-trip faithfully through the canonical codec. `TreeOp.UpdateProp`'s
// value payload is NOT a JVal — it is the two-case `Fuaran.UI.Ops.Types.PropValue`
// (in-process `Native` vs canonical `Wire`); see the op contract.

type Orientation = Generated.Orientation
type IconSource = IconSource of string


/// Presentation shape for `NodeKind.Image` (Phase 287). `Default` is a
/// plain in-flow `<img>`; `Avatar` is a circular crop (the "user picture"
/// shape that was previously impossible without a Custom escape); `Rounded`
/// is a soft-cornered rectangle. Bounded by design — the renderer maps each
/// to a `fuaran-image-{variant}` class; no free-form CSS escape.
type ImageVariant = Generated.ImageVariant

/// §4b — how `NodeKind.Image`'s decoded pixels fill the box the layout gives
/// the element (Phase 1077). `Natural` is the pre-phase behaviour: the
/// intrinsic aspect ratio with `height: auto`, and NO `object-fit` rule at
/// all. `Cover` fills the box and crops the overflow; `Contain` fits the whole
/// image inside and letterboxes. Bounded by design — the renderers map each to
/// a `fuaran-image-fit-{token}` class (nothing is emitted for `Natural`); no
/// free-form CSS escape, the `ImageVariant` precedent.
type ImageFit = Generated.ImageFit

/// §4b — the box `NodeKind.Image` reserves BEFORE the image arrives (Phase
/// 1077). This is the cumulative-layout-shift slot: under `Natural` the
/// browser learns the shape only once the bytes land, and everything below the
/// image jumps; a declared ratio reserves the space in the first layout pass,
/// so the page settles once. The vocabulary is the four ratios a page actually
/// asks for and no more — admitting arbitrary ratios would put a numeric value
/// in a style attribute, which is the escape this language does not have. The
/// renderers map each to a `fuaran-image-aspect-{token}` class carrying the
/// `aspect-ratio` rule (`Square` / `FourThree` → `four-three` / `ThreeTwo` →
/// `three-two` / `SixteenNine` → `sixteen-nine`); nothing is emitted for
/// `Natural`.
type ImageAspect = Generated.ImageAspect

/// §4b — whether the browser fetches a `NodeKind.Image` during the initial
/// load or defers it until it nears the viewport (Phase 1077). `Eager` is the
/// pre-phase behaviour and stays the default deliberately: deferring an
/// above-the-fold image is a REGRESSION, not an optimisation, and only the
/// author knows where the image sits. `Lazy` emits `loading="lazy"` on the
/// `<img>`; `Eager` emits no attribute at all, leaving the browser default.
type ImageLoading = Generated.ImageLoading
/// Scroll axis for `NodeKind.ScrollArea` (Phase 289). Selects which
/// overflow axis the container clips + scrolls: `Vertical` → `overflow-y`,
/// `Horizontal` → `overflow-x`, `Both` → both. The renderer maps each to a
/// `fuaran-scrollarea-{axis}` class.
type ScrollOrientation = Generated.ScrollOrientation

/// WHICH overlay a `NodeKind.Modal` node is (Phase 1119). The axis is whether
/// the surface BLOCKS the page, and it has exactly two answers:
///
/// - `Modal` — a blocking task surface. Scrim, focus trap, `aria-modal="true"`,
///   dismissed only by the affordances the document declares. The default, and
///   omitted on the wire, so every pre-1119 modal document keeps its bytes.
/// - `Popover` — a transient anchored surface. No scrim, no focus trap, no
///   `aria-modal`; positioned against `ModalSpec.Anchor` and light-dismissed by
///   an outside click or `Escape`.
///
/// **The teaching line for the `Tooltip` ↔ `Popover` ↔ `Modal` cluster** — one
/// sentence, because the three are chosen at emission time and a reader who has
/// to weigh three paragraphs will pick by resemblance:
///
/// > A **hint** about something already on screen is the `Tooltip` trait. An
/// > **anchored interactive surface** — one with controls in it, opened from
/// > something the reader pointed at — is a `Popover`. A **blocking task** that
/// > must be finished or abandoned before the page continues is a `Modal`.
type ModalityKind = Generated.ModalityKind

/// Which of the reader's own recording devices a `FileUpload` asks the platform
/// to open instead of the ordinary file browser (Phase 1116). Two cases, closed:
/// a screen is not one of them, because the HTML `capture` attribute cannot ask
/// for one and the charter rules display capture Host chrome on trust grounds.
///
/// An enum rather than a boolean so that a later source — a user-facing camera,
/// say — is an ADDITION to a closed set rather than the replacement of a flag
/// that could only ever have meant one device.
type CaptureSource = Generated.CaptureSource
/// Temporal breadth for `FormFieldKind.DateTime` (Phase 288). Selects the native
/// HTML control the renderer emits: `Date` → `<input type=date>`, `Time` →
/// `<input type=time>`, `DateTime` → `<input type=datetime-local>`. The bound
/// value is always an ISO-8601 string on the wire (`YYYY-MM-DD` /
/// `HH:MM` / `YYYY-MM-DDTHH:MM`) regardless of variant.
type DateTimeVariant = Generated.DateTimeVariant
/// The interpolation a `FormFieldKind.Curve` draws its knots with (Phase 2755):
/// `Linear`, `Step` or `MonotoneCubic`, spelled on the wire as the compute
/// layer's own `Interpolate` `kind` tags (`linear`, `step`, `monotoneCubic`).
type CurveMethod = Generated.CurveMethod
/// Presentation mode for `NodeKind.Math` (Phase 293). `Inline` flows the
/// equation within surrounding text (a `<span>`); `Block` is a centred display
/// equation on its own line (a `<div>`). The renderer's deterministic fallback
/// emits the raw LaTeX source in the matching container; KaTeX upgrades it
/// client-side post-hydration (outside the parity output).
type MathDisplay = Generated.MathDisplay
type ColumnWidth = Generated.ColumnWidth
// ─── Locale-aware formatting vocabulary (Phase 102) ─────────────────────
//
// `Binding.Format` (below) projects a numeric source to a localised display
// string via the browser `Intl` API (Fable) / a documented `System.Globalization`
// fallback (.NET). The `Format` DU is the BOUNDED, SEMANTIC intent the AI
// emits ("format as GBP currency") — NOT an arbitrary `Intl` option bag. This
// is the same discipline as `CellFormat` (no raw-format-string escape on the
// typed surface, FGP 1) but locale-aware end-to-end: distinct from `CellFormat`,
// which is the column / Metric display-format vocabulary keyed to a `CellValue`
// projection and has no locale dimension. Phase 12.I shipped i18n *string*
// bindings (`Binding.I18n`); this closes the locale-correct *number / date /
// currency* formatting gap a data-heavy consumer needs.

// Stage 1 of the 692-694 swap: the locale-aware format vocabulary is the
// IDL-GENERATED type set now — these abbreviations point the established names
// at `Fuaran.UI.Generated`. Shapes are identical (RQA, same cases, same field
// names); the semantic documentation lives on the IDL declarations in
// Fuaran-Core's `UiIdl.fs` and in `docs/` (Format semantics: the numeric cases
// read the source as a plain number, `Date` as whole Unix-epoch seconds,
// `RelativeTime` as a signed count of its unit; no raw `Intl` option-bag
// escape — FGP 1).

/// Date-presentation breadth for `Format.DateTime` (generated — see `Fuaran.UI.Generated`).
type DateStyle = Generated.DateStyle

/// Time-of-day breadth for `Format.DateTime` (Phase 1810; generated). The other half
/// of the platform formatter's `dateStyle` / `timeStyle` pair: `timeStyle` alone
/// displays a time of day, both together a date-time.
type TimeStyle = Generated.TimeStyle

/// Relative-time grain for `Format.RelativeTime` (generated).
type RelativeTimeUnit = Generated.RelativeTimeUnit

/// Phase 1533 — the resolution a `Binding.Now` declares for the host-furnished
/// instant (generated). `Second` is the default and is omitted on the wire; the
/// host truncates its instant to the declared grain BEFORE the binding's
/// accessor sees it, so a `Day`-grain `Now` is the `YYYY-MM-DD` that
/// `Fuaran.Core`'s `DateDiffDays` accepts.
type TimeGrain = Generated.TimeGrain

/// Phase 819 — the unit the raw numeric source counts for
/// `Format.Duration` / `CellFormat.Duration` (generated).
type DurationUnit = Generated.DurationUnit

/// Phase 819 — presentation style for a duration: `Compact` "1h 20m",
/// `Clock` "1:20:00", `Long` "1 hour 20 minutes" (generated).
type DurationStyle = Generated.DurationStyle

/// Bounded, semantic locale-aware formatting intent carried by `Binding.Format` (generated).
type Format = Generated.Format

/// Locale selector for `Binding.Format` — `Ambient` defers to the host-supplied
/// ambient locale; `Explicit` pins a BCP-47 tag (generated).
type LocaleSource = Generated.LocaleSource

/// TODO P12 s3+: ApiEndpoint shape (likely a Fable.Remoting handle).
type ApiEndpoint = ApiEndpoint of string

/// The read-only context handed to a `Binding.Computed (fun ctx -> …)` closure
/// (§4b — the host-side derived-value escape). Phase 137 gives it a real shape:
/// typed read accessors over the module-state bag the renderer projects from
/// the live `StateStore` (Phase 106). A `Computed` closure can therefore read a
/// `Binding.State` slot and derive a value from it — e.g. label text that
/// depends on whether a `"busy"` flag is set.
///
/// The accessor never throws: a missing key or a runtime-type mismatch returns
/// `None`, so a `Computed` closure stays total. `State` is `obj`-erased (the
/// same erasure `BindingSources.State` carries); `TryGetState<'T>` unboxes.
///
/// Reactivity caveat: a `Computed` closure's state reads are opaque to the
/// renderer's static `stateKeysOfBinding` analysis, so a `Computed`-over-state
/// binding does NOT auto-re-render when the state changes (unlike a direct
/// `Binding.State` reader). For reactive text, prefer `binding.state`; reach
/// for a `Computed` projection only when the derivation can't be expressed as a
/// direct read. See `AI_AUTHORING_GUIDE.md`.
type BindingContext =
    { State: Map<string, obj> }

    /// Read the value at `key` from the module-state bag, unboxed to `'T`.
    /// Returns `None` for a missing key or a value that doesn't unbox to `'T`
    /// (never throws — a `Computed` closure stays total).
    member this.TryGetState<'T>(key: string) : 'T option =
        match Map.tryFind key this.State with
        | Some raw ->
            try
                Some(unbox<'T> raw)
            with _ ->
                None
        | None -> None

/// Companion helpers for `BindingContext`. `tryGetState` is the pipeline-style
/// form of the `TryGetState` member:
/// `ctx |> BindingContext.tryGetState<bool> "busy"`.
[<RequireQualifiedAccess; CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module BindingContext =
    /// The empty context — no state visible. The renderer replaces this with a
    /// context projected over the live `BindingSources.State` when it resolves a
    /// `Binding.Computed`; the empty value is the resolver default + a test seam.
    let empty: BindingContext = { State = Map.empty }

    /// Build a context over a module-state bag.
    let ofState (state: Map<string, obj>) : BindingContext = { State = state }

    /// Pipeline-style typed read: `ctx |> BindingContext.tryGetState<bool> "busy"`.
    let tryGetState<'T> (key: string) (ctx: BindingContext) : 'T option = ctx.TryGetState<'T>(key)

/// Moved to `HostPrelude.fs` with the swap (the IDL's `THosted` slots reference
/// it from `Generated.fs`, which compiles first); re-exposed here unchanged.
type ErrorKind = HostPrelude.ErrorKind

// ─── Identity ───────────────────────────────────────────────────────

type NodeId = NodeId of string

// ─── Content-hash ──────────────────────────────────────────────────────
//
// `NodeKind.Custom` is the language's principled escape hatch for
// components that don't fit the typed surface. Originally it was
// opaque to op-stream replay, the layout observer, and the validator —
// the contract stopped at the wrapper. The bounded escape turns the unbounded
// escape into a *bounded* one: a Custom node MAY declare an optional
// `ContentHash` that the orchestrator and renderer verify against the
// registered renderer's hash before dispatch. `StrictReplay` routes
// mismatches through the `OnError` slot; `AdvisoryWarning` renders
// normally and logs through `IFuaranRuntime.Warn`; `Enforced` adds a
// *build-time* gate — the validator computes a SHA-256 over the Custom
// body's declared shape (props schema + exposedNodeIds + moduleId /
// componentId) and fails the build (FUARAN062, Error) when the hand-set
// hash has drifted (Phase 134). The hash itself is just bytes —
// `Strictness` governs what happens on mismatch (anti-pattern: don't
// conflate the two).

type HashStrictness = Generated.HashStrictness
/// Content-identity envelope for a `NodeKind.Custom` body. `Algorithm`
/// is `"SHA256"` for v1 (forward-compatible — a future `"BLAKE3"` etc.
/// is additive); `Hash` is the hex-encoded digest of the renderer's
/// source. Callers that opt out leave the Custom field `None`.
type ContentHash = Generated.ContentHash
// ─── First-class extension registry: the declared prop schema ─────────────────
//
// A `NodeKind.Custom` component's props are a `Map<string, JVal>`. A `PropSchema`
// makes that bag a DECLARED, typed, checkable contract — so a third-party widget
// is emittable-by-an-AI and validated the same way a built-in kind is: the schema
// projects into the AI's available-kinds prompt context AND drives runtime
// prop validation. See `CustomContract` / `CustomRegistry`.

/// The type a `NodeKind.Custom` prop is declared to hold — the closed vocabulary
/// an AI reads (to emit the prop) and the validator checks a `JVal` prop against.
/// `PJson` is the escape: any structured JSON value (the pre-schema behaviour).
[<RequireQualifiedAccess>]
type PropType =
    | PString
    | PInt
    | PFloat
    | PBool
    | PEnum of choices: string list
    | PObject
    | PArray
    | PJson

// ─── Payload-language declaration (Phase 1107) ────────────────────────────────
//
// `PropType` answers ONE question — what JSON shape does this prop hold — and it
// is closed so that the validator can switch on it exhaustively. A payload prop
// asks a second, orthogonal question: the string IS a wire format, with its own
// decoder and its own gate, and losing that is how a prose payload passes prop
// validation and is caught only at render.
//
// The declaration is therefore an ANNOTATION on the prop, not a ninth `PropType`
// case. `PropType` stays closed and answers what it answered before; the set of
// payload languages is OPEN (every domain names its own) and could never have
// been enumerated inside it. See the `CustomContract` header for the full
// argument.

/// The identity of the gate that judges a declared payload language: which gate,
/// and which version of it. `Version` is opaque on purpose — a content hash, a
/// tool version, a corpus stamp; the domain that owns the gate decides, and the
/// only property this layer relies on is that it changes when the gate does.
///
/// Deliberately a MIRROR of the shape an eval substrate already models rather
/// than a reference to it: `Fuaran.UI` depends on FSharp.Core and nothing else,
/// and a two-field record is a cheaper thing to keep in step than a package edge
/// is to carry. `AsStamp` is the joinable half — a harness reading both surfaces
/// matches on that one token without either side knowing the other exists.
type PayloadGate =
    { Gate: string
      Version: string }

    /// The single-token form a card row, a sidecar row or a provenance record
    /// stores. An empty `Version` degrades to the bare gate name rather than
    /// emitting a trailing colon.
    member this.AsStamp: string =
        if this.Version = "" then
            this.Gate
        else
            this.Gate + ":" + this.Version

/// A declaration that a prop's value is not merely a string (or object, or
/// array) but a WIRE FORMAT in its own right — an inner language with its own
/// decoder and its own gate.
///
/// `Language` is the format's identifier, an OPEN set. `Gate` is an option
/// because "declared but ungated" is a real, distinguishable state — a claim
/// with no falsifier — and NOT the same thing as undeclared; `CustomRegistry`
/// reports the two as different obligation classes for exactly that reason.
type PayloadLanguage =
    { Language: string
      Gate: PayloadGate option }

[<RequireQualifiedAccess>]
module PayloadLanguage =
    /// A payload language WITH the gate that judges it — the complete
    /// declaration, and the one a domain should aim to make.
    let gated (language: string) (gate: string) (version: string) : PayloadLanguage =
        { Language = language
          Gate = Some { Gate = gate; Version = version } }

    /// A payload language with NO gate named. Legitimate — a domain may declare
    /// the format before it has a runnable gate — but it is a claim nothing can
    /// falsify, and it is reported as its own obligation class rather than
    /// folded into "a gate is owed".
    let ungated (language: string) : PayloadLanguage =
        { Language = language
          Gate = Option.None }

/// One declared prop of a Custom component: its wire key, its type, whether an
/// author must supply it, and — optionally — the inner wire format its value is
/// written in. `PayloadLanguage = None` is an ORDINARY prop: the `PropType` is
/// the whole of what is declared about it.
type PropDecl =
    { Name: string
      Type: PropType
      Required: bool
      PayloadLanguage: PayloadLanguage option }

/// The declared prop contract of a Custom component — the ordered prop list a
/// `CustomContract` carries. Its key set is the same set the content hash folds
/// (so a schema and hash never disagree on WHICH props exist); the `PropType` +
/// `Required` are the added, checkable detail.
type PropSchema = PropDecl list

// ─── Accessibility ──────────────────────────────────────────────────
//
// Per-Node ARIA metadata. Defaults to `None` on every Node (no aria-*
// emission); per-component `Defaults.Accessibility.X` populates sensible
// defaults for interactive / notification shapes. The renderer reads this
// field and emits matching `aria-*` / `role` / `aria-live` attributes.
// `LabelledBy` / `DescribedBy` reference other Nodes by `NodeId`; the
// renderer resolves them to the target's stable HTML `id` attribute.

// `AriaRole` moved to `HostPrelude.fs` with the swap — the Accessibility
// record's `role` slot is `THosted` in the IDL (its set is OPEN: `Custom of
// string` emits any string verbatim), so `Generated.fs` (compiled first)
// references the prelude definition + its codecs.
type AriaRole = HostPrelude.AriaRole

// `LiveRegionKind` came BACK from the prelude with fuaran-core Phase 707. Its set
// was always closed — only its lower-case wire strings were unspellable as IDL
// enum cases, and the IDL now maps case name to wire string, so `liveRegion` is a
// declared `TEnum` and the generated layer owns the DU and its codecs. Same wire
// bytes; the closed set is now visible to the schema, the TS decoder and the
// sampler, which a host-owned codec kept opaque to all three.
type LiveRegionKind = Generated.LiveRegionKind

// ─── i18n resolver ──────────────────────────────────────────────────
//
// Apps wire a concrete `II18nResolver` (e.g. a host platform's I18n
// implementation, or a hand-rolled gettext / ICU / template-string resolver).
// `Binding.I18n` (below) consults the resolver via `BindingSources.I18nResolver`.
// The default resolver lives in `Fuaran.UI.Renderer.BindingResolver` and is a
// pass-through identity (`key -> "[i18n:" + key + "]"`) so missing-translation
// cases stay loud in dev.

type II18nResolver =
    /// Resolve an i18n key to a localised string. `args` carries pre-resolved
    /// values for `{argName}`-style placeholders (or any ICU shape the resolver
    /// implements). Implementations decide the substitution format; the interface
    /// is deliberately format-agnostic.
    abstract member Resolve: key: string * args: Map<string, obj> option -> string

// ─── Motion vocabulary ──────────────────────────────────────────────
//
// The 8-token motion DU §4h declares as the typed escape valve for
// AI-emittable animation. Renderer emits `fuaran-motion-{token}` as an
// outer-wrapper class; the reference CSS implements 4 tokens via
// `@keyframes` and leaves the remaining 4 as no-op class hooks for
// host extension.
//
// NB: The §4h design-doc enumeration
// uses `SpinDuringLoad` / `ScaleOnHover` where this DU uses
// `RotateOnRefresh` / `SlideInFromRight`. This DU is authoritative —
// §4h should be reconciled to match before public release.

type Motion = Generated.Motion
// ─── Parameterised-fragment hole + effect surface (Phase 180) ────────
//
// The wire-coupled `FragmentDeclSpec` / `FragmentRefSpec` carry these so a
// saved tree behaves as a FUNCTION of declared holes (the artifact-function
// abstraction). Defined here (ahead of the `Node` chain) because the specs in
// that chain reference them; the pure laws (signature derivation, currying,
// the effect join, arg validation) live in `Fuaran.UI.Fragment`. A zero-hole
// decl + a pure-deterministic effect is exactly the degenerate fixed-body
// fragment (Phase 61), which encodes byte-identically (both fields omitted).

/// A hole's value-space — the type domain of a value argument, validated at
/// bind time. A small bounded vocabulary (the Phase 53 `Bounded` kit projected
/// onto holes); `AnyString` is the unconstrained escape.
type HoleValueSpace = Generated.HoleValueSpace

module HoleValueSpace =
    /// Validate a boxed argument against a value-space. Returns the validated
    /// value (unchanged) or a human/AI-readable rejection.
    let validate (space: HoleValueSpace) (arg: obj) : Result<obj, string> =
        match space, arg with
        | HoleValueSpace.IntRange(lo, hi), (:? int as n) ->
            if n >= lo && n <= hi then
                Ok arg
            else
                Error(sprintf "value %d outside [%d, %d]" n lo hi)
        | HoleValueSpace.IntRange _, _ -> Error "expected an int argument"
        | HoleValueSpace.FloatRange(lo, hi), (:? float as f) ->
            if f >= lo && f <= hi then
                Ok arg
            else
                Error(sprintf "value %g outside [%g, %g]" f lo hi)
        | HoleValueSpace.FloatRange _, _ -> Error "expected a float argument"
        | HoleValueSpace.StringLen(lo, hi), (:? string as s) ->
            if s.Length >= lo && s.Length <= hi then
                Ok arg
            else
                Error(sprintf "string length %d outside [%d, %d]" s.Length lo hi)
        | HoleValueSpace.StringLen _, _ -> Error "expected a string argument"
        | HoleValueSpace.Enum choices, (:? string as s) ->
            if List.contains s choices then
                Ok arg
            else
                Error(sprintf "'%s' not in {%s}" s (String.concat ", " choices))
        | HoleValueSpace.Enum _, _ -> Error "expected a string (enum) argument"
        | HoleValueSpace.AnyString, (:? string) -> Ok arg
        | HoleValueSpace.AnyString, _ -> Error "expected a string argument"

/// A declared hole on a parameterised fragment. A `Value` hole binds a typed
/// value; a `Slot` hole binds a subtree (a tree-typed parameter); a `Repeat`
/// slot binds a subtree expanded a bounded number of times — the count
/// value-space MUST be bounded (totality, invariant 1).
/// A boxed-scalar hole default / fragment value arg (generated; typed `Scalar`,
/// the old `obj option` default payload).
type Scalar = Generated.Scalar

type HoleDecl = Generated.HoleDecl

module HoleDecl =
    let name (h: HoleDecl) : string =
        match h with
        | HoleDecl.Value(n, _, _) -> n
        | HoleDecl.Slot(n, _) -> n
        | HoleDecl.Repeat(n, _) -> n

    /// A hole is REQUIRED (must be bound at a complete application) when it has
    /// no usable default. Value holes with a default are optional; slots and
    /// repeats are always required.
    let isRequired (h: HoleDecl) : bool =
        match h with
        | HoleDecl.Value(_, _, Some _) -> false
        | _ -> true

    /// TOTALITY (invariant 1): a `Repeat` count must be a bounded value-space —
    /// never `AnyString` (an unbounded count is divergence). `true` when the
    /// hole satisfies the finiteness bound.
    let isTotal (h: HoleDecl) : bool =
        match h with
        | HoleDecl.Repeat(_, HoleValueSpace.IntRange _) -> true
        | HoleDecl.Repeat _ -> false // unbounded repeat count — refused
        | _ -> true

// ─── Effect / determinism signature (invariant 3) ──────────────────────────

/// The host-effect axis: does the fragment read or write host state?
type HostEffect = Generated.HostEffect
/// The determinism-source axis (mirrors Calc's `Volatility`): is the output a
/// pure function of its inputs, or does it depend on a clock / randomness / the
/// network?
type DeterminismSource = Generated.DeterminismSource
/// A total two-axis effect class. Defaults to pure-deterministic for a
/// value-only fragment. Joined componentwise through composition: the wider
/// (more-effecting / less-deterministic) value wins on each axis (pure ∘ impure
/// = impure; deterministic ∘ clock = clock).
type EffectClass = Generated.EffectClass

module EffectClass =
    let private hostRank =
        function
        | HostEffect.Pure -> 0
        | HostEffect.ReadsHost -> 1
        | HostEffect.WritesHost -> 2

    let private detRank =
        function
        | DeterminismSource.Deterministic -> 0
        | DeterminismSource.Clock -> 1
        | DeterminismSource.Random -> 2
        | DeterminismSource.Network -> 3

    /// The default for a value-only fragment — pure + deterministic.
    let pureDeterministic: EffectClass =
        { HostEffect = HostEffect.Pure
          Determinism = DeterminismSource.Deterministic }

    /// Componentwise join — the wider value wins on each axis. Associative +
    /// commutative (a lattice join), so composition order is irrelevant.
    let join (a: EffectClass) (b: EffectClass) : EffectClass =
        { HostEffect =
            (if hostRank a.HostEffect >= hostRank b.HostEffect then
                 a.HostEffect
             else
                 b.HostEffect)
          Determinism =
            (if detRank a.Determinism >= detRank b.Determinism then
                 a.Determinism
             else
                 b.Determinism) }

    /// `true` when `declared` is at least as wide as `actual` on both axes — the
    /// understatement check (a declared class narrower than the body's actual
    /// effects is a defect the validator flags).
    let covers (declared: EffectClass) (actual: EffectClass) : bool =
        hostRank declared.HostEffect >= hostRank actual.HostEffect
        && detRank declared.Determinism >= detRank actual.Determinism

// ─── The tree ───────────────────────────────────────────────────────

/// Stage 4b of the 692-694 swap: the Node envelope IS the generated record.
/// Deltas vs the pre-swap hand record: `Id` is a bare `string` (the `NodeId`
/// wrapper survives above as the ops/API-boundary type — wrap with
/// `NodeId n.Id` where a wrapped value is needed); `State` / `Style` are
/// OPTIONS — `None` is the canonical empty-state / default-style shape (the
/// encoder omitted an empty `StateBehaviour` / default `SemanticStyle` and
/// the decoder restored the defaults, so absence-as-`None` is byte-identical
/// on the wire). `Accessibility` (per-Node ARIA metadata), `Motion` (the
/// 8-token animation vocabulary) and `ExtraAttributes` (the AI-opaque
/// consumer-side `data-*` hatch) carry their prior semantics unchanged.
///
/// **`Tooltip` (Phase 1112) — the node-level hint, and the wire spelling for
/// one.** A `TextSource option` beside `Accessibility`: supplementary text
/// ABOUT this node, revealed by the renderer's own hover / focus / long-press
/// affordance and wired to the node's semantic element with
/// `aria-describedby`. Two properties are load-bearing and easy to get wrong.
///
///  * It is a DESCRIPTION, never a NAME. `Accessibility.Label` names the
///    element; the tooltip supplements a name that already exists. An
///    icon-only button therefore needs BOTH — the label so the control is
///    announced at all, the tooltip for the sentence that explains it — and a
///    host that mapped the tooltip onto `aria-label` would make the two slots
///    fight over one announcement.
///  * The GESTURE is not on the wire. Nothing here names hover, focus, press,
///    placement or delay; a document says what the hint is, and the renderer
///    owns how it appears (`docs/SSR.md` records what each tier delivers).
type Node<'Msg> = Generated.Node<'Msg>

/// The a11y record is the generated one. Note (Phase 743 doc correction, carried
/// from the pre-swap hand-written definition): when `Label` is `None` NO `aria-label`
/// is emitted and there is no per-Kind structural-label fallback — the element's
/// accessible name then comes from its text content, which is where the renderer puts
/// the Node's structural label field (e.g. `ButtonSpec.Label`).
and Accessibility = Generated.Accessibility

// Phase 692: the vocabulary is FLAT — the four behavioural categories
// (Layout / Display / Input / Visualisation) were a host-side envelope over
// these cases; `WIRE_FORMAT.md` §3.2 already called them "a host-side
// classification recovered on decode". Each is still recoverable from the
// case (see `Kind.category`), which is all the renderer and AiTools ever
// used them for.
//
// Stage 4b of the 692-694 swap: NodeKind IS the generated union. Case-payload
// deltas vs the pre-swap hand DU (per-case semantics live on the spec types
// below and in the IDL):
//   - `Filters of FiltersSpec<'Msg>` (was a bare `FilterSpec<'Msg> list`) —
//     the list is the record's `Items` field.
//   - `Custom of CustomSpec` (was 5 inline fields) — `ExposedNodeIds` is
//     `string list option` (`None` ≡ the old `[]`; the `NodeId` wrapper
//     erases inside the record).
//   - `DataGrid of DataGridSpec<'Msg>` (`GridSpec` survives as an alias).
and [<RequireQualifiedAccess>] NodeKind<'Msg> = Generated.NodeKind<'Msg>

and ErrorBoundarySpec<'Msg> = Generated.ErrorBoundarySpec<'Msg>

/// See `NodeKind.Switch` (Phase 392). The state-bound conditional-child spec.
/// `StateKey` names the reactive StateStore key whose value selects the case;
/// `Cases` is an ordered list of `SwitchCase` records — the renderer
/// resolves the state value's string form and renders the first case whose
/// `Match` equals it (first-match-wins, mirroring `FragmentDecl`'s
/// first-declaration-wins on name collision); `Default` renders when no case
/// matches (and is the SSR/first-paint surface before any `SetState`). Each
/// case encodes on the wire as a `{ "child": <Node>, "match": <string> }`
/// object (the generated `SwitchCase` record IS that wire object — the old
/// `(matchValue, child)` tuple shape); the whole kind is `{ "$type":"Switch",
/// "cases":[…], "default":<Node>, "stateKey":<string> }`. Duplicate `Match`es
/// are a validator error (FUARAN082) — the decoder accepts them
/// (first-match-wins keeps decode structural), the validator flags them.
and SwitchSpec<'Msg> = Generated.SwitchSpec<'Msg>

/// One `Switch` case — `{ Child; Match }` (generated; the old
/// `(matchValue, child)` tuple).
and SwitchCase<'Msg> = Generated.SwitchCase<'Msg>

/// The stable wire-shaped name a fragment is
/// addressed by. The string is opaque to the renderer + apply engine —
/// no parsing, no dotted-path semantics. The validator (FUARAN056)
/// enforces non-empty + no whitespace so the namespaced node-id
/// (`<refId>.<innerId>`) the renderer produces stays unambiguous.
and FragmentId = FragmentId of string

/// See `NodeKind.FragmentDecl`. Phase 180 — the wire-coupled artifact-function
/// carrier. `Holes` declares typed parameters (value params + tree slots) and
/// `Effect` the two-axis effect class. A zero-hole decl with a pure-deterministic
/// `Effect` is exactly the Phase 61 fixed-body fragment (the degenerate case) —
/// both fields are omitted on the wire so that shape stays byte-identical. The
/// `ParamFragment<'Msg>` alias in `Fuaran.UI.Fragment` names this same record.
/// Generated deltas: `Name` is a bare `string` (the `FragmentId` wrapper
/// survives above — wrap/unwrap at boundaries); `Holes` / `Effect` are OPTIONS
/// (`None` ≡ the old `[]` / pure-deterministic degenerate shape, matching the
/// wire omission).
and FragmentDeclSpec<'Msg> = Generated.FragmentDeclSpec<'Msg>

/// One bound argument at a `FragmentRef` / `Mount` (generated): a typed scalar
/// (`Int` / `Float` / `Bool` / `Str` — validated against its hole's value-space
/// at apply time) or a `SlotArg` subtree the resolver substitutes hygienically.
/// (The pre-swap hand DU carried `Value of obj | Slot`; the generated union
/// types the scalar cases and names the subtree case `SlotArg`.)
and FragmentArg<'Msg> = Generated.FragmentArg<'Msg>

/// See `NodeKind.FragmentRef`. Phase 180 — `Args` binds holes by name (value
/// scalars + slot subtrees). An empty `Args` is the Phase 61 name-only ref (the
/// degenerate case), omitted on the wire so that shape stays byte-identical.
/// Generated deltas: `Name` is a bare `string`; `Args` is an OPTION (`None` ≡
/// the old empty map, matching the wire omission).
and FragmentRefSpec<'Msg> = Generated.FragmentRefSpec<'Msg>

/// See `NodeKind.Mount`. Phase 265 — the isolation/embedding boundary carrier (§4o). The runtime,
/// *stateful*, *scoped* counterpart to `FragmentRefSpec`: `Inputs` reuses the parameterised-fragment
/// hole-binding shape (`FragmentArg` — the config + initial host→guest state), `ScopeId` names the
/// guest runtime scope, `Channel` declares the out-channel (host↔guest coupling + optional message
/// shape), `OnBubble` is the host handler for a guest-bubbled `Action<obj>` (a closure — it renders
/// the `"<closure>"` sentinel on the wire and decodes to a no-op action), and `Capabilities` are the
/// per-mount default-deny policy tags the boundary's gate consults. The guest's own render tree is
/// NOT carried here — only a scope reference + serialised hole bindings (opaque interior, like
/// `Custom`); the guest `Node<obj>` is produced host-side by the orchestration guest loader.
/// Generated deltas: `Inputs` / `OnBubble` are OPTIONS (`None` ≡ the old empty
/// map / no-op decoded closure); `Capabilities` is a bare `string list` (the
/// `CapabilityTag` wrapper survives below — wrap/unwrap at boundaries).
and MountSpec<'Msg> = Generated.MountSpec<'Msg>

/// The DECLARED out-channel of a `Mount` (§4o.4). `Direction` states which way messages may cross;
/// the optional `MessageShape` names the guest's message shape for validation + the capability gate.
/// "Declared" is load-bearing — see `ChannelDirection` below for what the renderer actually honours.
and GuestChannel = Generated.GuestChannel
/// `OutOnly` lets the guest bubble to the host but forbids the host pushing messages into the guest;
/// `TwoWay` additionally permits host→guest push (which couples the two lifecycles — memo open Q2,
/// resolved: OutOnly default, TwoWay opt-in per-mount).
///
/// **This field is a REQUEST, not a grant (Phase 783).** `direction` is a required WIRE field, so a
/// decoded tree writes whichever value it likes; `OutOnly` is only the default of the *authoring*
/// smart constructor (`Fuaran.guestOutChannel`), which made the previous "OutOnly, the default, safe
/// for untrusted guests" gloss true of hand-authored trees and false of wire ones. The renderer
/// therefore CLAMPS every rendered mount to `OutOnly` and records the downgrade; `TwoWay` is granted
/// host-side through `Render.GuestSeam.GrantTwoWay`, never by the tree declaring it. The codec still
/// round-trips the declared value verbatim — the clamp is a render-time policy, not a wire narrowing.
and ChannelDirection = Generated.ChannelDirection
// Phase 694 — the `CapabilityTag` wrapper is DELETED: `MountSpec.Capabilities`
// is a bare `string list` since the swap and nothing constructed or matched the
// wrapper any more (its last reference was a comment). A per-`Mount` capability
// tag (§4o.4) is the bare string, e.g. `"notify"`, `"call:reports.*"`; an empty
// list is default-deny of every host-affecting action.

// ─── Layout — semantic intent, not pixel-pushing ────────────────────
//
// Per Defect (3) resolution: each LayoutKind case carries its own spec
// record with `Children: Node<'Msg> list` as a regular record field.

/// §4b (Phase 390) — the unified container spec. `Layout` names how children
/// arrange; `Role` names what the container means (drives the emitted element,
/// ARIA landmark, and `fuaran-*` chrome). `Heading` carries the retired `Card`
/// heading (emitted only when `Some`). See `docs/BOX-CONTAINER-UNIFICATION.md`.
///
/// **`KeepTogether` / `BreakBefore` (Phase 1473) declare COHESION ACROSS A PAGE
/// BOUNDARY, not a medium.** Both are `bool`, both omit at `false`, and neither
/// names a page size, a margin, a sheet number or a running header — the paged
/// medium is the host's, and the ratified vocabulary-charter row keeps it out of
/// the language. What the tree declares is the one fact the host cannot recover
/// from a rendering: *this subtree is one thing*. A host laying out pages sees
/// boxes, and no rendering carries back that the totals block reads wrong when
/// halved. That is the `SortStateKey` shape — a behaviour the host performs,
/// keyed by something only the document can name.
///
/// They are on `Box` and on no other layout kind, deliberately: a `SplitPanel`,
/// a `Disclosure` or a `Tabs` that must stay whole is reachable by wrapping it
/// in a `Box`, so a slot on each of those would be composition-reducible. There
/// is likewise no break-AFTER counterpart — a break after this box is a break
/// before the next one.
///
/// Both are realised in CSS inside a `@media print` block, so they hold with no
/// script at all and a screen rendering is completely unchanged.
and BoxSpec<'Msg> = Generated.BoxSpec<'Msg>

/// How a `Box` arranges its children (generated — `BoxLayout`; `LayoutMode`
/// survives as a compatibility alias for the same union). Cases are
/// POSITIONAL since the swap (the hand `FlexLayout` / `GridTemplate` payload
/// records are retired):
///  - `Flex(direction, wrap, gap)` — flex flow, the retired `Stack`. `gap`
///    (`None` ⇒ omitted on the wire ⇒ byte-identical for existing trees) is
///    the mechanism that obsoleted the retired `Spacer` node (Phase 459).
///  - `Grid(cols, templateColumns, gap)` — explicit grid, the retired
///    `GridLayout`. `Some templateColumns` emits verbatim and `cols` is ignored.
///  - `Auto` — responsive auto-tile, the retired `Dashboard` behaviour.
and BoxLayout = Generated.BoxLayout

/// The retired name for `BoxLayout`, kept as a compatibility alias so no
/// consumer source breaks (both names are the same union). The IDL named this
/// union `LayoutMode` until Phase 1555's two-surface parity test pinned it as
/// the one place the artefact disagreed with every host — the F# type, the
/// JSON schema, `WIRE_FORMAT.md` and the TypeScript / Python / Rust type
/// models all said `BoxLayout` — so the artefact followed the hosts.
and LayoutMode = Generated.BoxLayout

/// What a `Box` means — drives the emitted HTML landmark element (`Group` omits
/// on wire and renders `<div>`; landmark cases emit their matching semantic tags).
and BoxRole = Generated.BoxRole

/// Closed key allowlist a focusable `Box` may bind to typed `Action`s
/// via `BoxSpec.KeyBindings` (D81, Phase 3180).
and BoxKey = Generated.BoxKey

/// A bounded keyboard binding pairing a closed `BoxKey` with a typed `Action`
/// on a focusable `Box` (D81, Phase 3180).
and KeyBinding<'Msg> = Generated.KeyBinding<'Msg>

/// A horizontal or vertical divider rule (`<hr>` or `role="separator"`) with an
/// optional centred text label (Phase 3159 — promoted out of `BoxRole.Separator`).
and DividerSpec = Generated.DividerSpec

/// Phase 2055 — the five retired-kind convenience records below
/// (`DashboardSpec`, `StackSpec`, `GridLayoutSpec`, `MasonryLayoutSpec`,
/// `CardSpec`) all lower to `Box` and are OBSOLETE in favour of building the
/// `Box` directly from `Defaults.box` with a `BoxLayout` case. They are not
/// removed, and the convenience constructors that take them (`Fuaran.dashboard`,
/// `Fuaran.stack`, …) are not obsolete: `Fuaran.dashboard "id" { Defaults.dashboard
/// with Children = … }` names no obsolete type, so it raises no warning.
and [<System.Obsolete("A retired-kind convenience record that lowers to Box (Phase 2055, D78). Build the Box directly: Fuaran.box id { Defaults.box with Layout = BoxLayout.Auto; Role = BoxRole.Section; Children = … }. Fuaran.dashboard stays and need not name this type.")>] DashboardSpec<'Msg>
    = { Children: Node<'Msg> list }

and [<System.Obsolete("A retired-kind convenience record that lowers to Box (Phase 2055). Build the Box directly: Fuaran.box id { Defaults.box with Layout = BoxLayout.Flex(orientation, wrap, gap); Children = … }. Fuaran.stack stays and need not name this type.")>] StackSpec<'Msg>
    =
    {
        Orientation: Orientation
        Children: Node<'Msg> list
        /// Feliz-parity additive: when `true`, the
        /// renderer emits the `fuaran-stack-wrap` class so children wrap at
        /// narrow viewport widths (CSS `flex-wrap: wrap`). Defaults to
        /// `false` so existing `Stack` authors see no behavioural change.
        /// Use for horizontal stacks whose child count × intrinsic width
        /// can exceed the viewport (chip strips, button rows, badge clusters).
        Wrap: bool
    }

and [<System.Obsolete("A retired-kind convenience record that lowers to Box (Phase 2055). Build the Box directly: Fuaran.box id { Defaults.box with Layout = BoxLayout.Grid(cols, templateColumns, gap); Children = … }. Fuaran.gridLayout stays and need not name this type.")>] GridLayoutSpec<'Msg>
    =
    {
        Cols: int
        Children: Node<'Msg> list
        /// Typed escape hatch for arbitrary
        /// `grid-template-columns` sizing functions. When `Some s`, the
        /// renderer emits `s` verbatim and `Cols` is ignored; when `None`
        /// (the default), the renderer emits
        /// `repeat({Cols}, 1fr)` as before. Use this only when the typed
        /// `Cols: int` shape can't express the required sizing — irregular
        /// columns (`1fr 2fr`), fixed-plus-flex mixes
        /// (`100px repeat(5, 1fr)`), content-driven sizing
        /// (`min-content max-content`), or auto-fit
        /// (`repeat(auto-fit, minmax(150px, 1fr))`). The string is emitted
        /// without parsing — authors are responsible for valid CSS. The
        /// FUARAN046 advisory catches the most common
        /// equivalent-to-Cols-int regression. Validator's structural
        /// detection is intentionally conservative; the migration doc
        /// covers the rule-of-thumb decision tree.
        TemplateColumns: string option
    }

/// Column-FILL container spec (Phase 1082) — the masonry
/// hang, where `GridLayoutSpec` is the row-aligned one. Children flow DOWN
/// each column in turn rather than across each row, so a short child does
/// not leave whitespace beneath it waiting for its row's tallest sibling.
/// That is the whole of the difference, and it is why this is a separate
/// layout mode rather than a flag: no arrangement of `Cols` or
/// `TemplateColumns` can change a grid's fill direction.
///
/// Reach for it when the children have GENUINELY DIFFERENT intrinsic
/// heights — a picture wall mixing portraits and landscapes, a note board,
/// a card feed of unequal bodies. For similarly-proportioned children the
/// row-aligned `gridLayout` reads as a considered hang and is the better
/// choice; masonry's ragged bottom edge is a cost it only earns back when
/// the heights actually vary.
///
/// **Reading order changes, and it is a real consequence.** The CSS
/// multi-column family that realises this fills column 1 top-to-bottom
/// before starting column 2, so document order runs down each column. For
/// a gallery, where each child stands alone, that is invisible; for
/// content meant to be read in sequence across the page, it is not — use
/// `gridLayout` there.
///
/// There is deliberately **no** `TemplateColumns` twin: that field is a
/// verbatim `grid-template-columns` sizing function, and the multi-column
/// model has no track list for one to name.
and [<System.Obsolete("A retired-kind convenience record that lowers to Box (Phase 2055). Build the Box directly: Fuaran.box id { Defaults.box with Layout = BoxLayout.Masonry(cols, gap); Children = … }. Fuaran.masonryLayout stays and need not name this type.")>] MasonryLayoutSpec<'Msg>
    =
    {
        /// The number of columns to fill. Must be POSITIVE — the
        /// decoder and the published schema both refuse zero and
        /// negatives, because a masonry with no columns names a layout no
        /// renderer can realise.
        Cols: int
        Children: Node<'Msg> list
    }

and SplitPanelSpec<'Msg> = Generated.SplitPanelSpec<'Msg>

/// Tabbed container spec (generated). `ActiveIndex` is the currently-active
/// tab binding (typically `binding.state "tabIndex" 0` for model-driven
/// deep-linkable tabs). `OnSelect` is the optional click dispatch (Phase 426
/// — `None`, the decoded / AI-authored shape, arms the write-back default:
/// an `ActiveIndex` bound directly to `Binding.State`/`Binding.Filter` has
/// the clicked index written to that slot). `TabHeaders` (optional,
/// FUARAN047 1:1 with `Children`) drives label / icon / disabled emission;
/// when `None` the Card-heading-inference path runs. `TabTags` / `ActiveTag`
/// / `OnSelectTag` are the typed tag overlay (FUARAN048 / FUARAN049; the
/// tag-channel write-back default when `OnSelectTag` is `None`). Generated
/// delta: the hand record's `Orientation` field is gone — the wire never
/// carried it, and the generated record follows the wire.
and TabsSpec<'Msg> = Generated.TabsSpec<'Msg>

/// Per-tab header declaration consumed by the tabs
/// renderer when `TabsSpec.TabHeaders` is populated. `Label` is the visible
/// tab text (resolves through the usual `TextSource` path — Literal / Bound /
/// I18n). `Icon` is an optional leading icon. `Disabled` is an optional
/// per-tab disabled binding (the renderer emits `aria-disabled` + skips
/// keyboard activation when resolved to `true`). Non-generic — the disabled
/// binding's resolution path does not need to flow `'Msg` through.
and TabHeader = Generated.TabHeader

and [<System.Obsolete("A retired-kind convenience record that lowers to Box (Phase 2055, D78). Build the Box directly: Fuaran.box id { Defaults.box with Role = BoxRole.Section; Heading = …; Children = … } |> Node.withSurface SurfaceRole.Region |> Node.withAppearance Appearance.Outline. Fuaran.card stays and need not name this type.")>] CardSpec<'Msg>
    =
    { Heading: TextSource option
      Children: Node<'Msg> list }

/// Step-sequence container spec (generated). `ActiveStep` is the
/// model-driven active-step binding; `OnSelect` fires with the clicked step
/// index. Generated delta: `OnSelect` is an OPTION — `None` (≡ the old no-op
/// `Action.Chain []` default) renders steps whose active styling tracks
/// `ActiveStep` with no dispatch on click. Mirrors `TabsSpec.OnSelect`.
and StepperSpec<'Msg> = Generated.StepperSpec<'Msg>

/// See `NodeKind.SummaryList`.
and SummaryListSpec<'Msg> = Generated.SummaryListSpec<'Msg>

/// See `NodeKind.Disclosure`.
///
/// `Open` is the controlled-state binding: when it resolves, the renderer
/// reflects its value onto the `<details>` element's `open` attribute. Hosts
/// that want pure renderer-side state pass `Binding.Static false` (or omit
/// the field — `Defaults.disclosure` ships a `Binding.Static false`); hosts
/// that want model-driven state (e.g. URL deep-linkable open-by-default)
/// pass `binding.state "additionalEntitlementsOpen" false` and pair it with
/// an `OnToggle` that dispatches into the consumer's `update`.
///
/// `OnToggle` fires when the user toggles the `<details>` element. The
/// renderer passes the new open value (true when the user just expanded it,
/// false when they just collapsed it). Optional since Phase 426 (the control
/// write-back default): `Some` dispatches as before (an
/// `"onToggle":"<closure>"` sentinel on the wire); `None` — the default, and
/// the decoded / AI-authored shape — arms the write-back default, so an
/// `Open` bound directly to `Binding.State`/`Binding.Filter` has the new
/// open value written to that slot (the HTML-native toggle still works
/// either way).
///
/// `DefaultOpen` is the initial-mount open value: independent of the `Open`
/// binding (which may resolve to either shape on first render). The
/// renderer uses this only for the initial mount before the binding
/// resolves — it maps to the `<details>` element's `defaultOpen` React
/// prop, which controls the uncontrolled-mode initial state.
and DisclosureSpec<'Msg> = Generated.DisclosureSpec<'Msg>

/// See `NodeKind.Modal` (Phase 289). `Open` is the controlled visibility
/// binding; `OnDismiss` is the action fired when the user dismisses (backdrop
/// click / close button / Esc) — wire-survivable like `FormSpec.OnSubmit`.
/// Optional since Phase 426 (the control write-back default): `Some action`
/// dispatches as before (encoded as the action value); `None` — the default,
/// and the decoded shape when the wire omits it — arms the write-back
/// default, so an `Open` bound directly to `Binding.State`/`Binding.Filter`
/// has `false` written to that slot on dismiss (a decoded dismissable modal
/// closes itself with zero host code). `Heading` is an optional dialog
/// title; `Dismissable` toggles the close affordance.
///
/// **`Modality` (Phase 1119) selects WHICH overlay this is** — see
/// `ModalityKind` for the `Tooltip` ↔ `Popover` ↔ `Modal` teaching line. It is
/// omitted on the wire at `Modal`, so a document written before 1119 decodes to
/// a blocking dialog exactly as it always did.
///
/// **`Anchor` is a NodeId and is meaningful for `Popover` only.** It names the
/// node the popover is positioned against; nothing on the wire names a pixel,
/// an edge or an offset — placement, flipping at viewport edges and the offset
/// are renderer-owned and bounded, on the affordance→op charter's terms. A
/// `Modal` carrying an `Anchor` is a DEAD declaration (FUARAN123) and a
/// `Popover` without one is unanchored (FUARAN122); both are Warnings, because
/// both decode and render, and neither is a wire defect.
and ModalSpec<'Msg> = Generated.ModalSpec<'Msg>

/// See `NodeKind.ScrollArea` (Phase 289, Phase 3180). `Orientation` selects the
/// scroll axis; `MaxHeight` / `MaxWidth` (pixels, optional) bound the scroll
/// viewport — the renderer emits the matching `max-height` / `max-width` inline
/// style when set. `FollowEnd` (default `false`, omitted on wire when false)
/// declaratively pins scroll position to the end unless the user scrolls up.
and ScrollAreaSpec<'Msg> = Generated.ScrollAreaSpec<'Msg>

// ─── Display — pure presentation, no Msg ────────────────────────────

/// `Emphasis` bolds the row when it represents a total / highlight; `Help`
/// renders as small-print under the label when set.
and LabelValueRowSpec = Generated.LabelValueRowSpec

/// See `NodeKind.Fact`. `Emphasis` gives the value KPI-tile prominence
/// (inside a `Dashboard` role it tiles like a `Metric` card); `Help` is
/// small-print under the label, mirroring `LabelValueRow`.
and FactSpec = Generated.FactSpec

/// Heading variants beyond
/// the `<h{Level}>` Standard. Use `Node.Style.Role` (`Eyebrow` / `Caption` /
/// `Lede`) so the renderer emits `fuaran-heading-{variant}` without overriding
/// `<h1..h6>` semantics.
and HeadingSpec = Generated.HeadingSpec

and MarkdownSpec = Generated.MarkdownSpec
and MarkdownCitation = Generated.MarkdownCitation
and TextSpec = Generated.TextSpec

and BadgeSpec = Generated.BadgeSpec

/// §4b — `NodeKind.Link`'s typed spec (Phase 139). `Href` is a
/// `Binding<string>` so the destination can be static or data-bound;
/// the renderer routes it through `Sanitize.sanitizeUrlOrBlank` (blocks
/// `javascript:` / `vbscript:` / raw `data:` before it reaches the DOM).
/// `Rel` / `Target` emit the matching anchor attributes when set
/// (`rel="noopener"`, `target="_blank"`, …); `Download` emits a bare
/// `download` attribute. All but `Href` / `Label` default off in
/// `Defaults.link`, so the AI emits only what differs.
and LinkSpec = Generated.LinkSpec

/// Phase 812 — anti-scraper render strategy for a `Link` (`Email` = protected
/// mailto emission; see the renderers).
and LinkProtection = Generated.LinkProtection

/// §4b — `NodeKind.Image`'s typed spec (Phase 287). `Src` is a
/// `Binding<string>` routed through `Sanitize.sanitizeUrlOrBlank` at render
/// time (blocks `javascript:` / `vbscript:` / `file:` and unknown schemes).
/// `Alt` is mandatory — the accessibility floor for a non-decorative image
/// (pass an empty `Literal ""` only for a purely decorative one). `Variant`
/// defaults to `Default` in `Defaults.image`.
///
/// Phase 1077 adds the three presentation slots — `Fit`, `AspectRatio` and
/// `Loading` — each omitted-at-default on both wire boundaries, so a document
/// carrying none of them decodes and renders byte-identically to the
/// pre-phase output. Together they close the two real defects of an
/// image-heavy page: the layout shift when an undeclared box learns its shape
/// late (`AspectRatio`, with `Fit` deciding how the pixels fill the reserved
/// box), and eager-loading everything below the fold (`Loading`).
///
/// Phase 1078 adds `Caption` — a `TextSource option`, omitted from the wire
/// when `None`. It is the one slot on this record that is CONTENT rather than
/// presentation, which is why it is an ordinary optional field and not an
/// identity default: there is no "default caption" the way there is a default
/// fit. Present, the renderers wrap the `<img>` in `<figure>` /
/// `<figcaption>`, which is the binding an ad-hoc `Text` sibling never had —
/// an assistive technology reads the caption AS the image's caption rather
/// than as the next paragraph. Absent, the emission is the bare `<img>` it
/// always was, byte for byte. Being a `TextSource` rather than a `string`, a
/// caption is i18n-capable on exactly the terms every other authored string
/// is; nothing about captions is special-cased in text resolution.
///
/// Phase 1080 adds `SrcSet` — a `SrcSetEntry list`, defaulting to `[]` and
/// omitted from the wire at that default. It is the first REPEATED slot on the
/// record: alternate renditions of the same picture at declared pixel widths,
/// from which a client picks. `Src` remains the one every host can serve, so a
/// host that ignores `SrcSet` entirely is still correct. Every entry's `Src`
/// goes through the same URL-scheme floor as the primary one — a srcset entry
/// is not a sanitisation bypass — and an entry that fails it is dropped from
/// the emitted candidate list rather than served.
///
/// Phase 1079 adds `Expandable` — a `bool` defaulting to `false` and omitted
/// from the wire at that default. It is the only slot on this record that
/// declares an INTERACTION rather than a picture, and the whole of its design
/// is in what it makes the renderers emit. `true` wraps the `<img>` in a real
/// `<a href>` pointing at the resolved, sanitised primary `Src` — so with no
/// JavaScript at all the reader still reaches the full-size asset — and marks
/// that anchor `data-fuaran-expandable` for the client enhancement tier, which
/// upgrades it in place into an in-page overlay meeting the Modal a11y
/// contract (`role="dialog"` + `aria-modal`, focus trap, `Escape`, focus
/// restoration). Nothing crosses the dispatch gate: the expansion is
/// presentation, so it declares no `Action` and adds no handler slot. When the
/// primary `Src` fails the egress floor the anchor is NOT emitted, on the same
/// reasoning that drops a refused `SrcSet` candidate — an affordance that
/// cannot be honoured is worse than no affordance. It composes with `Caption`
/// (`<figure>` wraps the anchor, so the caption is not inside the link target)
/// and with `SrcSet` (the candidates are the thumbnail, the primary `Src`
/// behind the link is the full asset).
and ImageSpec = Generated.ImageSpec

/// §4b — one candidate rendition in an `ImageSpec.SrcSet` (Phase 1080).
/// `Width` is the intrinsic pixel width of THIS candidate (the `w` descriptor);
/// it must be positive, a floor the policy decoder and the published schema
/// both state because the type system cannot. `Src` is a full `Binding<string>`
/// for the same reason the primary `Src` is — a candidate can come from a query
/// or a computed value, not only a literal path.
///
/// The list is authored in whatever order the author wrote it: the wire
/// preserves array order, because a JSON array is ordered data and a codec that
/// silently re-sorted one would be normalising authored content. The renderers
/// sort ascending by width at emission, which is where the determinism the SSR
/// output needs actually has to hold.
and SrcSetEntry = Generated.SrcSetEntry

/// §4b — one timed-text track of a `Media` node (Phase 1110). The
/// list-of-records shape follows `SrcSetEntry` above, and for the same reason: a
/// repeated structured slot is a record list, never a parallel family of flat
/// fields.
///
/// `SrcLang` is REQUIRED for every kind, where HTML makes `srclang` mandatory
/// only on a subtitles track. The extra strictness costs an author one value and
/// buys a track menu a user agent can order, a speech engine can pronounce, and
/// a reader can tell apart; a track with no language is one nothing downstream
/// can route.
///
/// `Label` is a `TextSource` because it is CONTENT — the text a user agent puts
/// in its track menu — so it is i18n-capable on the same terms as
/// `ImageSpec.Caption`. It is required for the reason `MediaSpec.Label` is: an
/// unlabelled track is offered by its kind alone, which tells a reader that a
/// captions track exists and nothing about which one it is. FUARAN113 refuses
/// the empty literal.
///
/// `Src` routes through the same render-time URL floor `MediaSpec.Src` and
/// `MediaKind.Video`'s poster do — a track file is fetched by the browser with
/// no user act, which is the whole of the `Media` egress class — and a refused
/// track is DROPPED, on the poster's rule rather than the source's: an element
/// must have a source, but it need not have this track, and a `<track>` pointing
/// at the refusal URL is a caption menu entry that opens onto nothing.
///
/// `Default` omits at `false`. It is a per-KIND election, and the constraint is
/// a RENDER obligation rather than a decode rule: a document electing two
/// default captions tracks is legal bytes no user agent can honour, so a host
/// resolves it deterministically (first wins) instead of the decoder refusing a
/// shape a lenient host would render anyway.
and TrackEntry = Generated.TrackEntry

/// §4b — what a `Media` timed-text track IS (Phase 1110): `Subtitles` (dialogue
/// translated for a reader who cannot follow the language), `Captions` (dialogue
/// AND the non-speech sound a reader who cannot hear it would lose — which is
/// why the two are separate kinds and not one kind with a flag), `Descriptions`
/// (what is visible, narrated), `Chapters` (the navigable sections).
///
/// Four kinds, closed. There is deliberately no `Metadata` case: its cues are
/// rendered by no user agent and read only by script, so a declarative document
/// naming it would state an intent no host can honour without leaving the
/// vocabulary.
and TrackKind = Generated.TrackKind

/// §4b — `NodeKind.Media`'s typed spec (Phase 1076). ONE media kind carrying a
/// `MediaKind` variant, never a `Video` kind beside an `Audio` kind: the
/// vocabulary charter's Appendix A pre-ruled the shape and this record honours
/// it. Everything a video and an audio surface share sits here — `Src` (the
/// asset, a `Binding<string>` routed through the render-time URL floor exactly
/// as `ImageSpec.Src` is), `Label`, `Controls`, `Loop` — and the only slots
/// that differ are video-only and live in the `MediaKind.Video` payload.
///
/// `Label` is MANDATORY and has no decorative case, which is where it parts
/// company with `ImageSpec.Alt`. A decorative image can honestly declare
/// `alt=""` and disappear from the accessibility tree; a media element is a
/// TRANSPORT, so it is always an interactive control, and an interactive
/// control with no accessible name is announced as "video" and nothing more.
/// It is emitted as `aria-label` on the element itself.
///
/// `Controls` defaults to `true` and is omitted from the wire AT that default —
/// the `ToastSpec.Dismissable` polarity rather than `ImageSpec.Expandable`'s,
/// and for a reason worth stating: a media element without a transport cannot
/// be paused, seeked or muted by a keyboard user at all, so the accessible
/// value is the default and switching it OFF is the deviation the wire has to
/// spell out. `Loop` takes the ordinary polarity, omitted at `false`.
///
/// See `MediaKind` for the autoplay rule, which is the only part of this kind
/// whose design lives in the renderers rather than in the type.
and MediaSpec = Generated.MediaSpec

/// §4b — which media surface a `MediaSpec` is (Phase 1076): `Video`, carrying
/// the two video-only slots, or `Audio`, carrying nothing.
///
/// `Audio` has no fields, and that is the design rather than a stub. The two
/// slots `Video` adds are both meaningless for audio — a poster frame is a
/// still image of a moving picture, and an audio surface that starts itself is
/// a defect shape, not a variant. So the autoplay knob DOES NOT EXIST on this
/// case rather than existing and defaulting to off: a slot that defaults to off
/// is one a caller can switch on, and there is no document this language wants
/// to be able to state in which a page begins making sound unbidden.
///
/// `Video.Autoplay` is bounded by construction on the render side, and the rule
/// is normative in the spec rather than advisory: a host emits `autoplay` ONLY
/// together with a muted attribute. There is no independent `Muted` slot to get
/// out of step with it — the pairing is not a default a caller can override,
/// it is what `Autoplay` MEANS. `Video.Poster` is a full `Binding<string>` for
/// the same reason `Src` is, and it goes through the same `Media`-class egress
/// floor: a poster frame is a URL the browser fetches with no user act. A
/// refused poster drops the attribute rather than neutering it — a `<video>`
/// with no poster shows its first frame, which is a working rendering, whereas
/// a poster pointing at the refusal URL is a broken image over the player.
and MediaKind = Generated.MediaKind

/// §4b — `NodeKind.Embed`'s typed spec (Phase 1111): a third-party document
/// rendered inside a maximally-sandboxed browsing context.
///
/// A NEW kind rather than a `Mount` variant, and the vocabulary charter's
/// Appendix A row moved from "Covered by `Mount`" to ADMITTED on exactly that
/// point. `Mount` composes a COOPERATING guest — a scope id, a declared message
/// channel, a capability request list, a host-side loader that produced the
/// guest tree — and a third-party page has none of those and could not acquire
/// them. Widening `Mount` to admit an uncooperative third party would weaken
/// every guarantee `Mount` makes, so the two contracts (bidirectional
/// cooperation; default-deny isolation) stay two kinds. It is equally not a
/// `Media` variant: `Media` fetches an asset and DISPLAYS it, `Embed` fetches a
/// document and lets it EXECUTE.
///
/// `Title` is MANDATORY and is the a11y floor, on `MediaSpec.Label`'s argument
/// one kind over: a frame with no accessible name is announced as "frame" and
/// nothing else, and there is no decorative embed, because a frame is a focus
/// container a reader tabs into. FUARAN115 refuses the empty literal that
/// satisfies the requirement while meaning nothing.
///
/// `Permissions` is the closed `EmbedPermission` list, omitted at EMPTY — and
/// empty is TOTAL DENIAL, so the wire-cheapest document is also the safest one.
/// That polarity is the point rather than an accident of the omit rule: the
/// default a careless author gets is the locked one.
///
/// `AspectRatio` REUSES `ImageAspect` rather than minting a parallel enum whose
/// cases would be identical and would have to be kept in step; the cases are
/// pure layout ratios with nothing image-specific about them, and the wire
/// carries bare strings, so the type's name reaches no document. It is
/// omit-at-`Natural` rather than an option because an option over an enum that
/// already contains `Natural` would give one fact two spellings.
///
/// `Src` does NOT ride the ordinary §19 accept set. The spec names a separate
/// `embed` egress class admitting `https` and NOTHING else — no other scheme,
/// and no schemeless reference either, because a relative reference names a
/// same-origin document, which is precisely the shape where `AllowSameOrigin`
/// together with `AllowScripts` lets the framed document reach its own sandbox
/// attribute. A host composing its own content has `Mount`. One accepted scheme
/// and no positional tests, so the class cannot inherit §19 rule 5's evasion
/// surface. A refused source drops the `src` attribute entirely: an `<iframe>`
/// with no source is a well-defined empty frame that fetches nothing.
and EmbedSpec = Generated.EmbedSpec

/// §4b — one deliberate relaxation of an `Embed`'s sandbox (Phase 1111).
/// `AllowScripts` (the framed document runs script), `AllowSameOrigin` (it keeps
/// its own origin rather than being given an opaque one), `AllowForms` (it may
/// submit forms), `AllowFullscreen` (it may enter fullscreen).
///
/// Four cases, closed, each jointly necessary for one of the three embed classes
/// a page actually asks for: a video player, a map, an embedded form. Three map
/// to HTML `sandbox` tokens and the fourth to a permissions-policy directive —
/// the case names the RELAXATION, never the attribute, so a host maps each onto
/// whatever its own surface expresses it with.
///
/// The exclusions are the design. A top-level-navigation relaxation would let a
/// framed document navigate the page that framed it, which is the drive-by
/// redirect, and a downloads relaxation would put a file-save prompt in a third
/// party's hands; neither is admitted and neither is reserved. Popups, modals,
/// pointer lock, presentation and orientation lock have no recorded demand and
/// are RESERVED as names a later admission would take — which is why this is an
/// enum rather than a bag of booleans.
///
/// `AllowScripts` together with `AllowSameOrigin` is the documented sandbox
/// escape on a SAME-ORIGIN frame (the framed document can then remove the
/// sandbox attribute from its own frame element). It is nonetheless the pair
/// every real cross-origin embed needs, so it is permitted and FUARAN116 warns
/// rather than the vocabulary refusing it.
and EmbedPermission = Generated.EmbedPermission

/// §4b — `NodeKind.List`'s typed spec (Phase 287). `Items` is the ordered
/// list of item texts; `Ordered` selects `<ol>` (true) vs `<ul>` (false).
and ListSpec = Generated.ListSpec

/// §4b — `NodeKind.Tree`'s typed spec (Phase 1120): a hierarchy the reader walks
/// with one focus, opening and closing rows as they go.
///
/// **Admitted on the SEMANTICS ground, and the depth argument is struck.** The
/// vocabulary charter's Appendix A row stood undecided for a year — Kind
/// reserved *or* Composition — with "recursive disclosure *may* be irreducible;
/// first attempt is a `List` + `Disclosure` composition". The obvious
/// irreducibility claim was arbitrary DEPTH, and it does not hold: a
/// depth-forcing probe found neither vendor reaching for a container to express
/// unbounded nesting, and a finite literal nesting IS a static composition. That
/// argument is struck rather than left standing weakly, because a claim nobody
/// re-examines is one the next proposal inherits.
///
/// What breaks the composition is BEHAVIOUR. A `List` of `Disclosure`s is N
/// independent toggles: every row is its own tab stop, there is no focus that
/// walks the structure, Left does not close the row you are in and move to its
/// parent, Home does not go to the first row of the whole hierarchy, and no row
/// announces its depth or its position among its siblings. The WAI-ARIA tree
/// pattern is one composite widget with a ROVING TABINDEX — the whole tree is a
/// single tab stop and the arrow keys move a focus within it — and that is not a
/// property any arrangement of independently-focusable containers has.
///
/// **The NavBar counter-precedent is the case to answer, and this is how it
/// differs.** The Navigation cluster declined a nav kind *because*
/// `AriaRole.Navigation` already carried the landmark: the fact needing to be
/// said was an attribute, and an attribute is expressible as data on a `Box`. No
/// projection can do the same here. `role="tree"`, `aria-level`, `aria-expanded`
/// and `aria-setsize` are attributes and could be carried that way; the roving
/// focus, the six key bindings and the expand-collapse-traverse semantics are
/// not attributes at all — they are a behaviour the host performs over rows it
/// has not yet expanded. That is the `sortStateKey` shape, and it is the reason
/// the row moves to ADMITTED rather than to Composition.
///
/// **Scope is deliberately NARROW.** Static recursive items only. Finite static
/// nesting stays with `Disclosure`, so this kind sits BESIDE the composition
/// rather than swallowing it — the discriminator a reader (and an emitter) is
/// taught is *keyboard traversal over a hierarchy* and not *nesting*. A
/// bound or lazily-fetched children source is RESERVED and out: it needs the
/// shared-data-source charter's machinery and its own walk.
///
/// Both reader-driven behaviours are named State keys —`ExpandedStateKey`
/// carries the set of open row ids, `SelectionStateKey` the focused/selected id
/// — per the grid-behaviour cluster's governing ruling. The key IS the
/// affordance: there is no `expandable` boolean, because a flag with no key
/// behind it is a decorative control writing state nothing reads, and no
/// per-item `expanded` flag, because a node-local shadow copy is free to
/// disagree with the key.
and TreeSpec<'Msg> = Generated.TreeSpec<'Msg>

/// §4b — one row of a `Tree` (Phase 1120), and the wire vocabulary's first
/// self-referential record: `Children` is a `TreeItem list`.
///
/// `Id` is required because it is what the two State keys NAME — the expanded
/// set is a set of ids and the selection is an id — so a row without one is a
/// row that cannot be expanded, selected or restored. Uniqueness within one
/// tree is FUARAN126 rather than a decode rule, on `NodeId`'s own §8.1
/// precedent: the decoder judges shape, the pre-emit gate judges sense.
///
/// `Label` is a `TextSource`, not a bare string, because it is content —
/// authored, translated, bindable. FUARAN127 refuses the empty literal that
/// satisfies the requirement while meaning nothing, on FUARAN108's argument.
///
/// `Children` omits at the empty list, so a leaf carries no `children` key at
/// all — which matters here more than for any other list slot, because a tree is
/// mostly leaves. `Icon` is presentational and optional.
and TreeItem = Generated.TreeItem

/// §4n — `NodeKind.Toast`'s typed spec (Phase 289). The declarative,
/// in-tree, SSR-rendered notification surface. `Open` is the controlled
/// visibility binding (resolves `true` → shown); `Tone` selects the status
/// colour; `Dismissable` adds a close affordance. Renders inline (no portal),
/// positioned by CSS, with `role="status"` + an `aria-live` region — see the
/// overlay render-fidelity contract (docs/SSR.md). Defaults in `Defaults.toast`.
and ToastSpec = Generated.ToastSpec

/// §4b — `NodeKind.CodeBlock`'s typed spec (Phase 290). `Code` is the raw
/// source (HTML-escaped at render, never markdown-parsed); `Language` is the
/// highlight hint emitted as `language-{Language}` on the `<code>` element;
/// `LineNumbers` toggles a CSS-counter gutter; `HighlightLines` is the set of
/// 1-based line numbers to mark (emitted as a deterministic
/// `data-highlight-lines` attribute the client enhancement reads); `Copyable`
/// renders a copy affordance. All default in `Defaults.codeBlock`.
and CodeBlockSpec = Generated.CodeBlockSpec

/// §4b — `NodeKind.Math`'s typed spec (Phase 293). `Source` is the LaTeX
/// string (escaped in the deterministic fallback render); `Display` selects an
/// inline `<span>` vs a block `<div>`. Defaults in `Defaults.math`.
and MathSpec = Generated.MathSpec

and SparklineSpec = Generated.SparklineSpec

/// §4b — a 2-D user-space coordinate box for `NodeKind.Drawing` (Phase
/// 524). Mirrors SVG's `viewBox` (`minX minY width height`); the renderer
/// (Phase 525) maps it to the rendered `<svg viewBox>`. Plain floats — a
/// `Drawing` is a *resolved* geometric artefact (a chart lowers to concrete
/// coordinates), so geometry is static; only `DrawStyle` carries bindings.
and ViewBox = Generated.ViewBox
/// A point in a `Drawing`'s user-space coordinate system (Phase 524).
and DrawPoint = Generated.DrawPoint

/// A typed drawing command for `Shape.Curve` (Phase 524) — the closed, typed
/// replacement for a raw SVG `d` path string. There is deliberately NO `Path`
/// shape and NO `d` string: `path` collides with the apply engine's
/// path-addressing and with binding paths, and a raw `d` string would
/// reintroduce an untyped escape hatch. A curve is an ordered list of these
/// typed commands instead. See docs/CHARTS-DRAWING-PRIMITIVE-DESIGN.md §3.
and CurveCommand = Generated.CurveCommand
/// §4b — the fill/stroke style bindings shared by every `Shape` (Phase 524).
/// Each field is optional and omitted from the wire when `None` (rule 4), so a
/// shape emits only what differs from the renderer's inherited default. `Fill`
/// / `Stroke` are colour strings (theme tokens or literals) carried as
/// `Binding<string>` so a chart re-themes without re-lowering; `StrokeWidth` /
/// `Opacity` are `Binding<float>`. Bindings (not plain values) are the one
/// place a `Drawing` stays reactive — geometry is static, colour is bindable.
/// §4b — text alignment for `Shape.Label` (Phase 528.1). Maps to SVG
/// `text-anchor`: `Start` (left) / `Middle` (centred) / `End` (right). Chosen
/// for real chart labels — right-aligned y-tick columns, centred x-categories,
/// left-aligned titles. Bare-string enum on the wire.
and TextAnchor = Generated.TextAnchor
/// §4b — the fill/stroke (+ text) style shared by every `Shape` (Phase 524; text
/// fields Phase 528.1). Each field is optional and omitted from the wire when
/// `None` (rule 4), so a shape emits only what differs from the renderer's
/// inherited default. `Fill` / `Stroke` are colour strings carried as
/// `Binding<string>` so a chart re-themes without re-lowering; `StrokeWidth` /
/// `Opacity` are `Binding<float>`. `TextAnchor` / `FontSize` / `Emphasis` /
/// `FontFamily` apply only to `Label` text (ignored on other shapes): the
/// alignment, the size in user-space px, the weight (reusing the `Emphasis`
/// vocabulary — `Loud` → bold, `Quiet` → light), and the font-family stack (so a
/// chart carries its own font — self-contained, no host CSS needed).
/// `Rotation` (Phase 877) is the clockwise text rotation in DEGREES about the
/// label's own anchor point (`Shape.Label`'s `x` / `y`) — the renderer emits
/// `transform="rotate(θ x y)"` on the `<text>` element, so the anchor is the
/// pivot and `TextAnchor` keeps its meaning in the rotated frame. Like the
/// other text fields it applies only to `Label` and is ignored on every other
/// shape (the emitter never writes it elsewhere, so a rotation on a `Rectangle`
/// is inert rather than silently transforming geometry). Omitted from the wire
/// when `None` (rule 4) — a drawing that does not rotate is byte-unchanged.
/// Authors set it through `drawStyle.rotate`, which applies the canonical 2-dp
/// rounding; the wire value is taken as-authored, so no host re-rounds on
/// decode. Bindings (colour) are the one place a `Drawing` stays reactive —
/// geometry + text metrics are static.
/// `Tip` (Phase 883) is the shape's hover-readable text, emitted by the
/// renderer as an SVG `&lt;title&gt;` CHILD of the shape's own element — the
/// native browser tooltip and the element's accessible name, in one field and
/// with no script. Unlike the text cluster above it applies to EVERY shape (a
/// bar, a wedge, a point — the marks a reader hovers), which is why it is the
/// one style field the emitter honours off `Label`. `DrawingSpec.Title` names
/// the whole picture; `Tip` names one mark inside it. Omitted from the wire
/// when `None` (rule 4), so a drawing that carries no tips is byte-unchanged
/// and every shape keeps its self-closing element.
and DrawStyle = Generated.DrawStyle
/// §4b — the closed, typed vector-graphics shape vocabulary for
/// `NodeKind.Drawing` (Phase 524). Every case is wire-survivable and
/// introspectable — the opposite of `NodeKind.Custom`: no raw SVG markup, no
/// arbitrary attribute bag, no `Path`/`d` escape hatch (see `CurveCommand`).
/// Coordinates are user-space floats in the drawing's `ViewBox`; `Group` nests
/// shapes under a shared style. Naming is chosen for the data-science
/// audience: `Rectangle` (not the abbreviated `Rect`), `Label` (not `Text`,
/// which overloads `FormFieldKind.Text` / `TextSource`).
and Shape = Generated.Shape

/// Phase 3076 — one delta- or factor-driven numeric surface manipulation channel
/// bound to a reactive `StateStore` key on `DrawingSpec.Manipulation`.
and DrawingAxisBinding = Generated.DrawingAxisBinding

/// Phase 3077 — one named draggable 2D control point inside a `Drawing`'s
/// `ViewBox`, binding its `x` and/or `y` coordinates to reactive numeric state keys.
and DrawingHandle = Generated.DrawingHandle

/// Phase 3129 (D94) — how a handle's axis turns a place into a value and back.
and DrawingScale = Generated.DrawingScale

/// Phase 3129 (D94) — what a `DrawingScale` runs along, and how its values are held.
and DrawingScaleKind = Generated.DrawingScaleKind

/// Phase 3076 — declarative 2D surface manipulation slot on `DrawingSpec`
/// binding primary drag (`X`, `Y`), secondary pan (`PanX`, `PanY`), bounded
/// strictly-positive `Zoom`, and optional `Reset` to numeric state keys.
and DrawingManipulation = Generated.DrawingManipulation

/// §4b — `NodeKind.Drawing`'s typed spec (Phase 524). `ViewBox` is the
/// user-space coordinate box; `Shapes` is the ordered draw list (painter's
/// order); `Style` is the root style inherited by shapes that omit their own;
/// `Title` / `Description` are the optional accessible name / long description
/// the renderer (Phase 525) emits as `role="img"` + `<title>` / `<desc>`;
/// `Manipulation` (Phase 3076) is the optional declarative 2D drag/pan/zoom/reset
/// slot (strictly omitted on the wire when `None`); `Handles` (Phase 3077) is
/// the optional bounded list (max 64) of named draggable 2D control points
/// (strictly omitted on the wire when `[]`). This is the shared render target
/// every chart lowers to (Phase 526). Defaults in `Defaults.drawing`.
and DrawingSpec = Generated.DrawingSpec

and SkeletonSpec = Generated.SkeletonSpec

/// Phase 821 — size class for the standalone `Icon` display kind (generated).
and IconSize = Generated.IconSize

/// Phase 821 — the standalone icon-only display kind: a decorative
/// (`Label = None`, `aria-hidden`) or labelled (`role="img"`) glyph with no
/// Button / Image envelope (generated).
and IconSpec = Generated.IconSpec

/// §4b lines 473–487 — Metric's typed spec record. All fields default in
/// `Defaults.metric`; AI emits only what differs.
and MetricSpec = Generated.MetricSpec

/// Phase 2472 — one further comparison on a Metric (label, value, format,
/// polarity), rendered as one more trend line under the primary `Trend`
/// (generated).
and MetricComparison = Generated.MetricComparison

/// §4k Q3.4 — tier/mode/status banner; sized for content blocks.
/// Toasts are separate (§4n overlay surfaces, session 3+).
and CalloutSpec<'Msg> = Generated.CalloutSpec<'Msg>

/// §4k Q3.4 — long-running async indicator. Use `Indeterminate = true`
/// with a `Caveat` when no honest 0..1 bound exists, per the §4k indeterminate-progress guidance.
and ProgressSpec = Generated.ProgressSpec

// ─── Input — interactive, carries Msg via Action<'Msg> ──────────────

/// Phase 2538 (D104) — visual presentation and semantic ARIA role of a
/// standalone `NodeKind.Toggle` input control (generated).
and ToggleAppearance = Generated.ToggleAppearance

/// Phase 2538 (D104) — standalone boolean input control outside `Form` /
/// `Filters` (generated).
and ToggleSpec<'Msg> = Generated.ToggleSpec<'Msg>

/// §4c — the button spec record (generated).
///
/// **`ButtonSpec.Tooltip` is SUPERSEDED as of Phase 1112, and kept compiling.**
/// It is host-only typed surface (`WIRE_FORMAT.md` §10.1): the canonical
/// encoder never emits it and the decoder restores `None`, so a hint written
/// here reaches an in-process Feliz render and nothing else — no decoding host
/// has ever seen one, on any tier, in any language. The wire spelling for a
/// hint is the node-level `Node.Tooltip` trait, which every kind carries and
/// which round-trips.
///
/// It is not removed, for the reason a superseded slot usually is not: it is a
/// shipped public field on a stable surface, it renders correctly for the
/// single-process authoring path it was built for, and deleting it would break
/// that path's consumers to buy nothing the node-level trait does not already
/// give a new one. Where both are set the renderers take the node-level trait
/// as the described hint and leave this slot as the native `title` it always
/// was; new authoring should use `Node.withTooltip`.
and ButtonSpec<'Msg> = Generated.ButtonSpec<'Msg>

/// Phase 3341 (D118) — one secondary action item in `ButtonSpec.Menu` (generated).
and ButtonMenuItem<'Msg> = Generated.ButtonMenuItem<'Msg>

/// §4c idiom — filtered pickers. Authors filter inside the binding accessor,
/// not via a `Filter` field on the spec. The component is shape-stable across
/// "tier ≥ 1" / "recently active" / "owned by me" use cases.
and SelectSpec<'Msg> = Generated.SelectSpec<'Msg>

/// A single Select option. `Value` is the wire id (stable, ASCII-safe);
/// `Label` is the displayed text.
and SelectOption = Generated.SelectOption

/// Phase 2571 — a named group of a `Select`'s options: `Values` names options of
/// the same `Select` by their `Value`. Options no group names render after the
/// groups, ungrouped (WIRE_FORMAT §3.6.30).
and SelectOptionGroup = Generated.SelectOptionGroup

/// Phase 2517 — the operability affordance a field-bearing node (`Select`,
/// `Button`, a `Form` field) may declare: the set / read phrasings an
/// agent-initiated instruction may use, the spoken aliases of its options, a
/// description, whether it may be cleared, and the `NeverControllable` opt-out.
/// Every member is omit-at-default on the wire (WIRE_FORMAT §31); what a node
/// already says — its name, label and value space — is read by
/// `Fuaran.UI.Operability.derive`, never restated here.
and Affordance = Generated.Affordance

/// Phase 2517 — one spoken alias of an option value: `Alias` resolves to the
/// canonical option `Value`.
and AffordanceAlias = Generated.AffordanceAlias

/// Minimal viable FormSpec for session 3b. Per the §4k worked example: a
/// Form is an ordered list of fields + a submit Action. `FormField` carries
/// per-field `Kind` rather than a stringly-typed cell-type discriminator —
/// the renderer pattern-matches Kind to choose the input element + wire the
/// `onChange` handler back into typed `Action<'Msg>`.
and FormSpec<'Msg> = Generated.FormSpec<'Msg>

and FormField<'Msg> = Generated.FormField<'Msg>

/// Phase 864 — a field's declared constraint: the ACCEPTED SET, where
/// `FormFieldKind` names the CONTROL. Every slot is optional and the whole
/// record is optional on `FormField`, so a form authored before the addition is
/// byte-identical on the wire.
///
/// **It carries no numeric or temporal bound.** `RangedNumber` already carries
/// `Min`/`Max` and `Date` already carries `Min`/`Max`; the vocabulary charter's
/// reuse rule is that the rule slot never duplicates a bound the control
/// already carries, because two sources for one bound are free to disagree
/// (FUARAN101 warns where an author writes both).
///
/// What a declared rule OBLIGES is a normative host obligation stated as a
/// semantic invariant rather than DOM parity (`WIRE_FORMAT.md` §22's pattern): a
/// host that draws a submit affordance must not submit while a rule is unmet,
/// and must show which field is unmet. It is **not** a security boundary —
/// client enforcement is an affordance, and the declared constraints are
/// re-checked server-side by the runtime form validator, which is where the
/// trust floor actually sits.
and FieldRule = Generated.FieldRule

/// Phase 864 — the cross-field predicate, and the reason it needed almost no
/// new vocabulary. `Against` is a `Binding`, per the reactive-derivation rule
/// that any read slot may take one; the Phase 596 auto-bind already stores every
/// form field's value in State under the field's own id, so
/// `Binding.State("hireStartDate", None)` reads the sibling field with no
/// addressing syntax of its own.
///
/// Six operators, one operand, and deliberately nothing else — no boolean
/// combinators, no arithmetic, no nesting. Ordering follows the `DateRange`
/// precedent: same-variant ISO-8601 strings compare lexicographically in
/// chronological order, so a date comparison is an ordinal string compare with
/// no parsing and no locale. A comparison between values of different shapes is
/// UNMET rather than an error — a half-filled form is a normal state.
and CompareRule = Generated.CompareRule

/// Phase 864 + D81 (Phase 3180) — the named input format a `FieldRule` accepts,
/// lower-case on the wire (`email`, `url`, `tel`, `password`).
///
/// Distinct from `Format`, which is a `Binding` case about OUTPUT presentation.
/// This is about which values are ACCEPTED / masked on input.
and TextFormat = Generated.TextFormat

/// Phase 864 — the comparison a cross-field `CompareRule` makes.
and CompareOp = Generated.CompareOp
// Every value-carrying event handler is optional (Phase 426 — the control write-back
// default, generalising the Phase 423 filter-chip mechanics (a chip's control is a
// `FormFieldKind`). A `Some` closure dispatches on change exactly as before (F#-authored
// apps unchanged; `"<closure>"` sentinel on the wire, byte-identical). `None` — the shape an
// AI author emits, and the shape a decoded field takes when the wire omits the handler —
// arms the renderer's write-back default: when the field's `value` binding is directly
// `Binding.State(key,_)` the renderer writes the changed value to the reactive `StateStore` under `key`
// (`Binding.Filter(name, None)` ⇒ `FilterStore`); any other binding shape means no write (the
// FUARAN069 inert-control check covers it). Wire: `Some` → `"onChange":"<closure>"`
// (byte-stable); `None` → the field is omitted.
//
// Phase 1113 — `Choice` vs `Combobox`, the one line an emitter has to hold, and
// the pair this vocabulary most has to keep apart: a BOUNDED KNOWN set the
// reader scans is `Choice`; a LARGE, SEARCHABLE or ASYNCHRONOUS set, or one that
// admits a value not on the list, is `Combobox`. The failure mode this exists to
// name is not an invalid document but a valid one — a `Choice` over two hundred
// options renders perfectly and is unusable, which is the class no reactive
// demand channel can report.
//
// Phase 1130 — `Rating` vs `RangedNumber`, the second pair this vocabulary has
// to keep apart, and the one its own charter row names as the risk: a SUBJECTIVE
// SCORE on a small ordinal scale is `Rating`; a NUMERIC QUANTITY the reader
// types or drags is `RangedNumber`. The test is who the number belongs to — a
// rating is a judgement a person GIVES, a ranged number is a measurement they
// REPORT. Both carry a `Binding<float>` and a ceiling, which is exactly why the
// sentence has to be written down rather than inferred from the shapes.
//
// Phase 1121 — the TRIANGLE, the third and largest of these, and the one an
// emitter meets most often. `Select` with `multiple` is a CLOSED set of a size
// a reader can scan; `Combobox` is a searchable set the reader picks ONE from;
// `Tokens` is SEVERAL values accumulated as removable chips, over a set that
// may be open, searchable, asynchronous, or absent entirely. The two axes are
// how many values (one / several) and whether the set is closed — and the
// mistake the triangle exists to prevent is reaching for a `Combobox` per item,
// which is not a smaller version of this control but a different one.
//
// Note the case is `Tokens` and not `Tags`: `Tags` is a reserved union-case
// name in F# (the compiler generates a nested `Tags` class in every union for
// its case-tag constants), so no F# host can spell it. The vocabulary charter's
// reserved NAME is still `Tags`, which is what a reader searches for.
//
// Phase 2177 — every case carries its value as `value: Binding<JVal> option`
// (the payload in its wire spelling) and ONE handler, `onChange:
// (JVal -> Action<'Msg>) option`, so `Generated.FormFieldKind.value` /
// `.onChange` reach every case and a walk over a field's binding or handler
// matches none. Typed authoring and typed reading go through `FieldValue`,
// `FieldChange` and `FieldView` below.
and FormFieldKind<'Msg> = Generated.FormFieldKind<'Msg>

/// Optional date/time-field bounds (Phase 288). `Min` / `Max` are ISO-8601
/// strings (matching the field's bound value); `Step` is in seconds. All
/// default to `None` (`Defaults.dateFieldConstraints`); an absent field means
/// the renderer omits the corresponding HTML attribute.
and DateFieldConstraints =
    { Min: string option
      Max: string option
      Step: float option }

/// Optional numeric-field bounds. All three fields default to
/// `None` (see `Defaults.numberFieldConstraints`); an absent field means
/// the renderer omits the corresponding HTML attribute and the validator
/// skips the corresponding range check.
and NumberFieldConstraints =
    { Min: float option
      Max: float option
      Step: float option }

/// A single filter chip (0.2.0 filters-unification): the control is an
/// ordinary `FormFieldKind` — ONE control vocabulary for forms and filter
/// strips (the retired parallel `FilterKind` family measurably confused
/// AI authors: Select-vs-ChoiceFilter was a top judge-failure class).
/// The declarative floor extends here: a control whose `value` binding is
/// omitted on the wire decodes to `Binding.Filter(Name, None)` — the item's
/// declared `Name` IS the filter-store key, so control, store and every
/// `dependsOn` edge agree by construction (the old dual-write of the name
/// could silently diverge). An explicit binding is still honoured.
and FilterSpec<'Msg> = Generated.FilterSpec<'Msg>
/// Requested encoding for `Action.ReadFileBody` (Phase 136; generated). The
/// renderer's default browser impl maps `Text` → `readAsText`, `Base64` → the
/// data-URL payload with the header stripped, `DataUrl` → the full
/// `data:<mime>;base64,…` string. Encodes as a bare-string enum on the wire (§3.5).
and FileReadEncoding = Generated.FileReadEncoding

/// Which browsing context an `Action.Navigate` lands in (Phase 1536;
/// generated). `Self` is the default and is omitted on the wire, so every
/// document written before this release keeps its bytes. `Blank` opens a fresh
/// context, and the renderer — not a host seam — is what guarantees it carries
/// `noopener,noreferrer`.
///
/// A closed enum where `LinkSpec.Target` is a free string, and the difference is
/// deliberate: `_parent` / `_top` are frame-busting gestures a hosted tree must
/// not be able to ask for, and a named frame is an addressing scheme this
/// language does not have. Encodes as a bare-string enum on the wire (§3.5).
and NavigateTarget = Generated.NavigateTarget

/// An opaque, host-held reference to a user-selected file's blob (Phase 136).
/// `Id` is a renderer-assigned stable token — the **only** part that
/// serialises (a blob cannot cross the wire). `Handle` carries the actual
/// browser `File` object (boxed) on browser hosts so `Action.ReadFileBody`
/// can read it without the consumer hand-rolling `FileReader`; it is `None`
/// on non-browser hosts and on every decoded tree. Boxing the host blob
/// behind `obj option` keeps `Fuaran.UI` standalone (FGP 2 — no `Browser.*`
/// dependency leaks into the typed-tree package); the `box`/`unbox` round-trip
/// is a sanctioned host-blob boundary (the renderer's `FileReader` arm
/// unboxes it), in the same family as the Custom-renderer prop bag.
and FileRef = HostPrelude.FileRef

/// FileSelection is the metadata the browser exposes for an `<input type=file>`
/// change event. The actual `File` blob stays browser-side; `Ref` carries an
/// opaque handle to it (Phase 136) so `OnSelect` can chain
/// `Action.ReadFileBody` to ingest the body — the metadata + handle, never
/// the blob, are what the spec hands the author.
///
/// **`DropTarget` / `AcceptPaste` (Phase 1115) name INGRESS, not gestures.**
/// Both are `bool`, both omit at `false`, and neither adds an event name, a
/// drag vocabulary or a clipboard capability: the drag-over, the drop, the
/// paste, the visible drop state and the keyboard equivalent are the
/// renderer's affordance under the affordance→op charter's governing sentence
/// — *the wire names a capability on the node that hosts the gesture and
/// consumes its effect.* A dropped or pasted file resolves through the SAME
/// `OnSelect` / `FileSelection` path a picked one does, filtered by `Accept`
/// exactly as a picked one is, so a host that already implements selection
/// implements these by widening what reaches that path. The click-to-pick
/// route is unchanged and is the affordance's required keyboard-accessible
/// equivalent: a drop zone is an ADDITIONAL route to the picker, never a
/// replacement for it.
///
/// **`Capture` (Phase 1116) is the HTML `capture` attribute and nothing more.**
/// `Some Camera` / `Some Microphone` asks the platform to open the reader's own
/// camera or recorder in place of the file browser; `None` — the default — is
/// the ordinary picker, so every upload written before this release means what
/// it always did. It is a REQUEST, not a grant: the user agent decides, the same
/// picker permission mediates it, and a desktop with no such device simply shows
/// the file browser, which is a working control and not a dead affordance. There
/// is no stream, no live preview, no recording surface and no standing
/// permission anywhere in it — those are the reserved follow-on and are Host
/// chrome under the charter's `ScreenCapture` / `CameraInput` ruling.
///
/// The device is what the document knows; whether the `Accept` list can actually
/// admit that device's output is a question about the two members TOGETHER, and
/// the renderer answers it by projecting both exactly as declared rather than
/// repairing either. FUARAN134 reports the incoherent pair.
///
/// **`Destination` (Phase 1117) is a NAME the host registered, never a URL.**
/// `Some id` says this upload streams its selection to the host's own upload
/// sink under that id; `None` — the default — is the pre-1117 control, where
/// the selection reaches `OnSelect` and nothing leaves the client. The string
/// is resolved against `IFuaranUploadSink.Destinations` and refused when the
/// sink does not name it, with no fallback of any kind: it is not tried as a
/// path, a URL or a default destination. That is the member's whole purpose — a
/// URL here would let a decoded tree from an arbitrary emitter choose where a
/// reader's file goes.
///
/// What comes back is an `UploadedRef` (id, content hash, accepted size,
/// recorded type) and never the bytes, which is what keeps a video out of the
/// op stream. `Action.ReadFileBody` remains the SMALL-payload path and is the
/// wrong tool above a few hundred kilobytes: it inflates the body by a third
/// into a base64 string and puts it through the message loop and into the
/// durable authoring record.
and FileUploadSpec<'Msg> = Generated.FileUploadSpec<'Msg>

and FileSelection = HostPrelude.FileSelection

/// AG Charts-shaped chart spec. `Source` resolves to a row sequence; `XField`
/// and `YFields` name the row's property keys to plot. AG Charts adapter
/// (session 3b) feeds typed `Action<'Msg>` callbacks back; falling back to
/// plain `<canvas>` rendering for the demo when no adapter is wired.
and ChartSpec<'Msg> = Generated.ChartSpec<'Msg>

and ChartKind = Generated.ChartKind

/// Phase 880 — which edge the series legend occupies, or `None` to suppress it.
/// A wire vocabulary (`ChartSpec.LegendPosition`); the geometry that realises it
/// lives in `Fuaran.UI.Charts.ChartStyle`, which also carries the default.
and ChartLegendPosition = Generated.ChartLegendPosition

/// Phase 881 — whether the chart writes its values onto the picture, and where.
/// A wire vocabulary (`ChartSpec.DataLabels`) with exactly two states: `Off`
/// (the default, and what an absent field means) and `Ends` — bar caps and line
/// endpoints only. There is deliberately no all-points case, so no shape of the
/// API can ask for a number on every interior point.
and ChartDataLabels = Generated.ChartDataLabels

/// Phase 882 — what a chart's x column MEANS: discrete `Category` bands (the
/// default, and what an absent field means) or `Temporal` dates on a continuous
/// day-scale. A wire vocabulary (`ChartSpec.XScale`) that is DECLARED rather
/// than inferred, so the pre-emit validator can ground it against the column
/// type (FUARAN097) instead of the lowering guessing from cell strings.
and ChartXScale = Generated.ChartXScale

/// Phase 1490 — a chart's data-addressed annotations (§4l of
/// `docs/CHARTS-DRAWING-PRIMITIVE-DESIGN.md`): one closed union carried in
/// `ChartSpec.Annotations`, so a further member is a case rather than a fourth
/// widening of `ChartSpec`.
///
/// An annotation names a place in the DATA's coordinates and, optionally, a
/// label. It carries no geometry and no ink — no pixel, no offset, no anchor,
/// no colour, no opacity, no font: the geometry is the lowering's (derived from
/// the plot rectangle, the text metrics and `niceDomain`) and the ink is
/// `ChartStyle`'s at a per-role opacity. That is what makes it survive a data
/// change, a theme flip, a restyle and a resize.
///
/// `ReferenceLine(value, label)` is a horizontal line at `value` in the VALUE
/// axis's own units; the value ENTERS the value domain before `niceDomain`
/// runs, so a threshold above every bar is still drawn and the axis says so.
/// The label rides the Phase 1143 text contract — carried, never resolved.
/// `EventMarker(at, label)` is a VERTICAL line at an x address — a policy
/// change, a launch, a shock — and it is the mirror of `ReferenceLine` across
/// the axes. §4l rule 2 is why there is exactly one of each: a vertical line at
/// a date has ONE spelling, so the near-synonym pair that would otherwise be
/// this family's worst confusion risk does not exist to be taught against.
/// `RangeBand(range, label)` is a shaded interval on either axis — a recession,
/// a tolerance band, a forecast window — addressed by a PAIR
/// (`ChartAnnotationRange`, which carries the axis). It is the one member that
/// draws BEHIND every series, which is what makes §4l's z-order a
/// corpus-pinned lowering rule rather than a stylesheet accident.
and ChartAnnotation = Generated.ChartAnnotation

/// Phase 1491 — an annotation's X ADDRESS (§4l "The three addressing forms"),
/// in the two forms the x axis already distinguishes: a `Category` key naming a
/// band on a band axis, or an ISO-8601 `Date` naming an instant under
/// `XScale = Temporal`.
///
/// DECLARED, never sniffed — §4h's posture one level down. A `Category` address
/// under a temporal scale, and a `Date` address under a band axis, are
/// MISMATCHES the pre-emit validator refuses (FUARAN139) rather than coercions;
/// a category key not among the rows, or among them twice, is ungrounded
/// (FUARAN138); an unparseable date is refused outright (FUARAN140), because a
/// lowering reads one as 1970-01-01 and — since an address participates in the
/// domain it addresses — a typo would silently rescale the whole axis.
///
/// Its own type rather than two inline fields, because
/// [Phase 1492](the range band) addresses an x-axis band with a PAIR of these.
and ChartAnnotationX = Generated.ChartAnnotationX

/// Phase 1492 — a `RangeBand`'s PAIR (§4l "The three addressing forms", third
/// row): two of the same address form, on one axis.
///
/// THE AXIS IS THE CASE. §4l requires a band to declare which axis it sits on;
/// carrying that as a separate `axis` field beside an untyped pair would admit
/// a document declaring the value axis and addressing it with two category
/// keys — a contradiction some rule would then have to refuse. A union tag
/// declares the axis AND types the pair with it, so that document cannot be
/// written, on this host or on any conformant one.
///
/// `ValueRange(from, to)` is two floats in the VALUE axis's own units — a
/// tolerance band, a forecast window; both ends enter the value domain before
/// `niceDomain` runs, on §4l rule 3's terms. `XRange(from, to)` is two
/// `ChartAnnotationX` — a recession, a government's term; a category pair spans
/// from the FIRST key's band start to the LAST key's band end (Phase 903's
/// boundaries), and a temporal pair's days enter the extent before the ticks
/// are chosen.
///
/// An UNORDERED pair (`from` after `to`, once both are mapped) is refused
/// pre-emit (FUARAN141) rather than silently normalised: a band written
/// backwards is an author's mistake about their own data, and swapping the ends
/// would draw a picture they did not describe.
and ChartAnnotationRange = Generated.ChartAnnotationRange

/// Phase 2655 — a chart's DECLARED colour scale (`ChartSpec.Scale`), closing the
/// 2026-05-28 "Gap 6" deferral as a scale rather than a per-cell colour.
/// `Sequential` runs light to dark from `min` to `max`; `Diverging` meets at a
/// light neutral `midpoint` (absent: zero). Every absent bound is the data's own
/// extent. No colour crosses the wire: the lowering picks the ramp from the
/// installed `ChartStyle`, whose ramps are gated at install. Meaningful on
/// `Heatmap` or `Choropleth` only; any other kind carrying it is refused pre-emit (FUARAN169).
and ChartScale = Generated.ChartScale

/// Phase 3127 (D91) — how a value axis is SCALED (`ChartSpec.YScale`, and
/// `Y2Scale` for the right one): `IncludeZero` (the default), `FitData`, `Log10`
/// or `SymLog` with its linear threshold. Any but the first is for lines and
/// scatter points; a bar or an area read against one is refused pre-emit
/// (FUARAN212).
and ChartYScale = Generated.ChartYScale

/// Phase 3129 (D94) — one thing a reader may drag on a chart (`ChartSpec.Handles`): a
/// threshold, a marker or one plotted value, held under one `State` key.
and ChartHandle = Generated.ChartHandle

/// Phase 3129 (D94) — what a `ChartHandle` moves, where it rests and its two ends.
and ChartHandleMove = Generated.ChartHandleMove

/// Phase 3131 (D96) — one region of a `Choropleth` map (`ChartSpec.Regions`): its key,
/// and its outline as rings of numbers. y runs down, and nothing is projected.
and ChartRegion = Generated.ChartRegion

/// Phase 2656 (D106) — what denominator a `NestedFunnel` measures and draws its
/// stages against (`ChartSpec.FunnelBase`): `Reach` (default) or `Conversion`.
and FunnelBase = Generated.FunnelBase

/// Phase 2656 (D106) — the role one step plays in a `Waterfall` bridge
/// (`Start`, `Delta`, `Subtotal`, `Total`).
and WaterfallStepKind = Generated.WaterfallStepKind

/// Phase 2656 (D106) — one declared step role of a `Waterfall` (`ChartSpec.Steps`).
and WaterfallStep = Generated.WaterfallStep

/// Phase 2654 (D39) — a chart's INTERVAL channel (`ChartSpec.Interval`): the
/// columns holding each datum's low and high ends, on the single series.
and ChartInterval = Generated.ChartInterval

/// Phase 2654 (D39) — a chart's declared row ORDER (`ChartSpec.SortBy`): the
/// column whose numeric value orders the rows before layout, and the direction.
and ChartSort = Generated.ChartSort

/// Phase 3126 (D90) — one series of a `Bar`, `Line` or `Area` chart, stated in
/// `ChartSpec.Series` with its own mark, axis, stack, interval, role and fact.
and ChartSeriesSpec = Generated.ChartSeriesSpec

/// Phase 3126 (D90) — a series' mark: `Bar`, `Line` or `Area`.
and ChartSeriesKind = Generated.ChartSeriesKind

/// Phase 3126 (D90) — a series' value axis: `Primary` (left) or `Secondary`.
and ChartSeriesAxis = Generated.ChartSeriesAxis

/// Phase 3126 (D90) — what a series' values are: `Actual`, `Forecast` or
/// `Comparison`.
and ChartSeriesRole = Generated.ChartSeriesRole

/// Author-facing carrier for a **static read-only table** (Phase 393). No longer a
/// `VisKind` case of its own — `Fuaran.table` lowers it into the read-only mode of
/// `NodeKind.DataGrid` (`GridSpec.StaticRows`), so one tabular kind owns both the
/// static and the data-bound surface. Use it for static reference tables, glossary
/// definitions, structured help content; cells carry `TextSource` so i18n +
/// binding-substitution still apply. `OnRowClick` is retained for source
/// compatibility but the read-only mode is non-interactive (it was host-only on the
/// wire — see [[Fuaran.UI.WireSurvivability]]).
///
/// Phase 801 adds the two declarative sort-intent slots. `Sortable = Some true`
/// says the table INVITES interactive column sorting — it is a declaration of
/// intent, not a behaviour guarantee: a host honours it with whatever sorting
/// affordance it has (the reference table enhancement shipped beside
/// `fuaran-reference.css` is the first implementation). `DefaultSort` declares
/// the table's INITIAL order — configuration, and deliberately distinct from the
/// transform pipeline's one-shot data `sort`, which re-orders the data itself.
/// Both `None` ⇒ the pre-801 wire, byte-for-byte.
///
/// Phase 2592 adds `Citations`: the cells whose figures name their Facts, by zero-based
/// row and column into `Rows`. Empty ⇒ no member on the wire.
///
/// Phase 2549 (D105) adds `RowAction`: optional per-row action buttons (one entry per row
/// in `Rows`), rendered as the table's trailing column. `None` ⇒ byte-identical to pre-2549.
and TableSpec<'Msg> =
    { Headers: TextSource list
      Rows: TextSource list list
      OnRowClick: (int -> Action<'Msg>) option
      Sortable: bool option
      DefaultSort: DefaultSort option
      Citations: TableCitation list
      RowAction: RowAction<'Msg> list option }

/// Minimal viable Map spec for session 3b. Coordinates are WGS-84 latitude /
/// longitude in decimal degrees. The renderer defers to a host-provided map
/// library (Leaflet via Fable interop); falls back to a labelled placeholder
/// when no adapter is wired.
and MapSpec<'Msg> = Generated.MapSpec<'Msg>

and MapMarker = Generated.MapMarker
// ─── Visualisation — data-bound, complex ─────────────────────────────

/// Per Defect (1) resolution: row-typed fields are `obj`-erased at the
/// tree level. Authors construct a typed `GridSpecOf<'row,'Msg>` facade
/// (below) and `Fuaran.grid` boxes it into this shape. The renderer trusts
/// the per-Kind type-tag invariant.
///
/// Generated (the IDL name is `DataGridSpec`; `GridSpec` survives as the
/// established host alias). `RowKey` is the optional closure *override*
/// (Phase 425); `RowKeyField` names the row property a decoded grid projects
/// as the key. `StaticRows` (Phase 393 — the static read-only mode folded in
/// from the retired `NodeKind.Table`) is the generated `StaticRows` record
/// (`{ Headers: TextSource list; Rows: TextSource list list }` — full
/// `TextSource` cells, same fidelity as the old tuple shape).
///
/// **`KeepRowsTogether` / `RepeatHeader` (Phase 1473) are the print-break half
/// no wrapper reaches.** A `Box.KeepTogether` around the grid keeps the WHOLE
/// grid together — which is why there is no grid-level keep-together slot here —
/// but nothing outside the grid knows where a row ends or which row group is the
/// header, so those two boundaries can only be declared on the grid itself. Both
/// are `bool`, both omit at `false`, and both are realised in CSS inside a
/// `@media print` block: `break-inside: avoid` on the rows, and the header row
/// group projected as a table header group, which is the one construct that
/// makes the repetition the paged formatter's own job rather than script's.
///
/// **`Exportable` (Phase 1125) declares that this grid's ROWS ARE THE READER'S
/// TO TAKE.** The renderer draws the control and performs the act: the rows the
/// client holds are serialised to RFC 4180 CSV and handed over as a file.
/// Nothing is written back to the tree, and nothing round-trips — so unlike
/// every other grid behaviour it names no State key, and that is the whole
/// reason a plain `bool` is admissible here where a grid-level `sortable` /
/// `pageable` flag is refused by name: those write state the grid reads back,
/// so the key IS the affordance; this writes nothing, so there is no key it
/// could name.
///
/// It sits under the affordance charter's governing sentence unamended — the
/// wire names a capability on the node that both hosts the gesture and consumes
/// its effect. The grid is both ends: only it holds its resolved rows, its
/// columns, its declared formats and the order the reader has sorted them into,
/// so a free-standing export button beside it would reach none of that and
/// would be the decorative-pager shape at another slot.
///
/// **What it exports is what the CLIENT HOLDS** — the fully resolved, sorted
/// set, never the page on screen. Where the source is host-paged that set is
/// one page, and the control says so rather than implying a total the tree
/// cannot substantiate. A full-dataset export over a paged `Query` is host
/// chrome and stays out of the language.
and GridSpec<'Msg> = Generated.DataGridSpec<'Msg>

/// The generated name for `GridSpec` (both names are the same record).
and DataGridSpec<'Msg> = Generated.DataGridSpec<'Msg>

/// `NodeKind.Filters`' payload record (generated) — `Items` carries what was
/// the case's bare `FilterSpec<'Msg> list`.
and FiltersSpec<'Msg> = Generated.FiltersSpec<'Msg>

/// `NodeKind.Custom`'s payload record (generated) — the old 5 inline case
/// fields. `ExposedNodeIds` is `string list option` (`None` ≡ the old `[]`;
/// the `NodeId` wrapper erases inside the record — wrap at consumers).
and CustomSpec = Generated.CustomSpec

/// The static read-only rows of a `DataGrid` (generated — Phase 393's folded
/// `Table`): `TextSource` header / cell text (the old `(headers, rows)` tuple
/// as a record), plus the Phase 801 optional sort-intent slots `Sortable` and
/// `DefaultSort` (both `None` ⇒ the pre-801 wire, byte-for-byte), Phase 2592
/// `Citations`, and Phase 2549 (D105) optional `RowAction` per row.
and RowAction<'Msg> = Generated.RowAction<'Msg>
and StaticRows<'Msg> = Generated.StaticRows<'Msg>
and TableCitation = Generated.TableCitation

/// A static table's declared INITIAL order (generated — Phase 801): `Column` is
/// an index into `StaticRows.Headers`, `Direction` the two-value closed enum.
/// Configuration, not data movement — see `TableSpec` for the distinction from
/// the transform pipeline's `sort`.
and DefaultSort = Generated.DefaultSort

/// Sort direction on a `DefaultSort` (generated — Phase 801). Lower-case on the
/// wire: `"asc"` / `"desc"`.
and SortDirection = Generated.SortDirection

/// A single grid / chart / table row — the *open* name→value map the wire
/// carries (fuaran#665; Core's `Fuaran.Core.Row` alias until Core 0.37.0 removed it).
/// Cells are boxed scalars;
/// the decoded path and `Binding.Transform` resolution have always produced
/// exactly this shape, so naming it moves signatures, not representations.
and Row = Map<string, obj>

/// Typed author-facing facade for GridSpec. Smart-ctor `Fuaran.grid` projects
/// the `'row` source through its required `toRow: 'row -> Row` argument and
/// stores a `GridSpec<'Msg>` in the tree (fuaran#665). `'row` types ONLY the
/// source binding — every closure accessor takes the name-addressable `Row`
/// the renderer actually resolves (the original `'row` value no longer exists
/// past the projection).
and GridSpecOf<'row, 'Msg> =
    {
        Source: Binding<'row seq>
        RowKey: Row -> string
        Columns: Column<'Msg> list
        OnRowClick: (Row -> Action<'Msg>) option
        Editable: bool
        /// Phase 861 — the State key carrying the sort descriptor
        /// `{"column": <index>, "direction": "asc"|"desc"}`. Declaring it is what
        /// makes the header affordance appear; a grid without it renders no
        /// sortable headers at all. Erases to `DataGridSpec.SortStateKey`.
        SortStateKey: string option
        /// Phase 861 — the declared INITIAL order on the BOUND path, the same
        /// `DefaultSort` record `StaticRows` carries (Phase 801). It applies while
        /// `SortStateKey` carries nothing; once the user has sorted, the state
        /// wins. Legal with no `SortStateKey` at all — an opening order without
        /// interactive re-sorting.
        DefaultSort: DefaultSort option
        /// Phase 862 — how many rows a page holds. Paging is on only when this and
        /// `PageStateKey` are BOTH set; the pager itself is renderer-owned, so a
        /// decorative pager cannot be authored.
        PageSize: int option
        /// Phase 862 — the State key carrying `{"page": <1-based int>}`, both
        /// written and read by the grid.
        PageStateKey: string option
        /// Phase 863 — the DECLARED edit destination: the State key an edited
        /// cell's whole updated rows value commits to. Absent keeps the Phase 663
        /// behaviour (write back to the grid's own `Source` when that source is a
        /// direct `Binding.State`, display-only otherwise).
        EditStateKey: string option
        /// Phase 1473 — a ROW is one thing: when the rendering is paged, no row is
        /// split across the page boundary. Erases to
        /// `DataGridSpec.KeepRowsTogether`; omitted on the wire at `false`.
        KeepRowsTogether: bool
        /// Phase 1473 — the column headers repeat at the top of every page the grid
        /// continues onto. Erases to `DataGridSpec.RepeatHeader`; omitted on the
        /// wire at `false`.
        RepeatHeader: bool
        /// Phase 1123 — this grid may RELEASE rows onto the named State key.
        /// Paired with `TransferInKey` below, which is the same key declared from
        /// the accepting side; a grid declaring both does each. Erases to
        /// `DataGridSpec.TransferOutKey`; omitted on the wire when absent.
        TransferOutKey: string option
        /// Phase 1123 — this grid ACCEPTS rows arriving on the named State key.
        /// The drop writes `{"itemId","from","to","index"}` there, and the
        /// renderer also commits each half through that end's own `EditStateKey`
        /// destination. Erases to `DataGridSpec.TransferInKey`; omitted on the
        /// wire when absent.
        TransferInKey: string option
        /// Phase 1125 — this grid's rows are the reader's to take: the renderer
        /// draws an export control that serialises the rows the client holds to
        /// RFC 4180 CSV. Nothing is written back to the tree, so unlike every
        /// other grid behaviour it names no State key. Erases to
        /// `DataGridSpec.Exportable`; omitted on the wire at `false`.
        ///
        /// LAST in declaration order, deliberately: this record has a positional
        /// constructor the language veneers use, so a slot inserted anywhere but
        /// the end would silently move an existing argument.
        Exportable: bool
        /// Phase 934 — declarative row reorder, surfaced on the typed facade by
        /// Phase 1646. The reordered rows commit to `EditStateKey`: a reorder IS
        /// a write of the whole updated rows value, so it needs no destination
        /// of its own. Erases to `DataGridSpec.Reorderable`; omitted on the wire
        /// at `false`.
        ///
        /// It shipped on the wire in 934 with no slot here at all, so
        /// `Fuaran.grid` pinned it off and the one behaviour of this record an
        /// `UpdateProp` could not reach was also the one a typed author could
        /// not declare. Appended, per the positional-constructor rule above.
        Reorderable: bool
        /// Phase 425 — the row property a decoded grid projects as its row key,
        /// surfaced on the typed facade by Phase 1646. The declarative floor
        /// beside `RowKey`, which is the closure OVERRIDE: a key derived from a
        /// named field survives the wire, and a closure does not.
        ///
        /// Its absence is what made `TransferInKey` / `TransferOutKey` above
        /// unusable from this facade — FUARAN130 requires a transferring grid to
        /// name the field a moved row is identified by, and until this slot
        /// existed there was no way to say it without reaching past the facade
        /// into the erased record. Erases to `DataGridSpec.RowKeyField`; omitted
        /// on the wire when absent. Appended, for the same reason.
        RowKeyField: string option
        /// Phase 1892 — the row window: the State key carrying
        /// `{"offset": <int >= 0>, "count": <int >= 1>}`, written by the renderer
        /// as the viewport moves and read back by the grid. Erases to
        /// `DataGridSpec.WindowStateKey`; omitted on the wire when absent.
        /// Appended, per the positional-constructor rule above.
        WindowStateKey: string option
        /// Phase 1892 — the declared size of the whole result set, read where
        /// the host slices (a `Query` whose `dependsOn` names the window or page
        /// key). Erases to `DataGridSpec.RowTotal`; omitted on the wire when
        /// absent. Appended, for the same reason.
        RowTotal: Binding<int> option
        /// Phase 2750 — the edit RECORD: the State key to which the renderer
        /// writes each committed cell edit as its `GridEdit` payload, beside the
        /// whole-rows write, which does not change. Written only where the edit
        /// destination is the grid's own `State` source. Erases to
        /// `DataGridSpec.EditOpKey`; omitted on the wire when absent. APPENDED, last,
        /// because the C# veneer constructs this record positionally.
        EditOpKey: string option
        /// Phase 3340 (D117) — hierarchical expandable multi-column treegrid:
        /// names the row column pointing at a row's parent's `RowKeyField`.
        /// Requires `RowKeyField` and must differ from it. Erases to
        /// `DataGridSpec.ParentKeyField`; omitted on the wire when absent.
        /// Appended after `EditOpKey` per the positional-constructor rule.
        ParentKeyField: string option
        /// Phase 3340 (D117) — the non-`host.` State key holding the JSON
        /// string array of currently expanded parent row keys on a hierarchical
        /// `DataGrid`. When present, client renderers emit interactive expand /
        /// collapse chevrons and `ArrowRight` / `ArrowLeft` keyboard handlers;
        /// when absent or unset in state, all parent rows render statically
        /// expanded. Erases to `DataGridSpec.ExpandedStateKey`; omitted on the
        /// wire when absent. Appended last.
        ExpandedStateKey: string option
    }

/// §4k Q3.2 — Column carries a typed `Kind`, not a nullable `OnEdit`.
/// Row accessors take `Row` (fuaran#665) — the declarative `Field` floor is
/// preferred; a closure is the override.
and Column<'Msg> =
    {
        Label: string
        Value: Row -> CellValue
        Format: CellFormat
        Kind: CellKind<'Msg>
        Width: ColumnWidth
        /// Phase 861 — per-column sort NARROWING (Phase 860's charter rule: a
        /// column flag narrows a behaviour, never widens it). `None` inherits —
        /// sortable iff the grid declares `SortStateKey`. `Some false` opts this
        /// column out. `Some true` is the inherited default made explicit and is
        /// an ERROR (FUARAN094) under a grid declaring no `SortStateKey`.
        Sortable: bool option
        /// Phase 863 — per-column EDITABILITY narrowing, the same rule on the
        /// write side. `None` inherits the grid-level `Editable`; `Some false`
        /// makes this column read-only under a grid-level `true`; `Some true` is
        /// an ERROR where the grid is not editable. Distinct from
        /// `CellKind.Editable`, which supplies the edit HANDLER — this flag says
        /// whether the cell may be edited at all.
        Editable: bool option
    }

/// Tree-level row-erased Column (generated). `Fuaran.grid` boxes a
/// `Column<'row,'Msg>` into this shape via `Column.erase`. `Value` is the
/// optional closure *override* (Phase 425); `Field` names the row property a
/// decoded grid projects to the cell. `Value` returns the typed `CellValue`
/// (a host-prelude DU since stage 4b — no box/unbox ceremony survives).
and ColumnErased<'Msg> = Generated.ColumnErased<'Msg>

/// What a single cell of data is, after the `Value` projection runs.
/// Pre-formatted strings break AG Grid's numeric sort (§4c idiom 3) — use
/// `Numeric` + a `CellFormat.Percent` / `Currency` / `Number` instead.
/// Declared in the host prelude (stage 4b) so the generated closure slots
/// (`ColumnErased.Value`, `CellKindErased.Editable`, `CellFormat.Custom`)
/// keep the typed surface; this alias is the author-facing name.
and CellValue = HostPrelude.CellValue

/// §4k Q3.2 — typed cell-shape enum. Non-interactive kinds (Text / Numeric /
/// Date) have no action surface; `Custom` is the last-resort escape for
/// bespoke cell renderers.
and [<RequireQualifiedAccess>] CellKind<'Msg> =
    | Text
    | Numeric
    | Date
    | Editable of ((Row * CellValue) -> Action<'Msg>)
    | Checkbox of get: (Row -> bool) * onToggle: (Row * bool -> Action<'Msg>)
    | Button of label: TextSource * onClick: (Row -> Action<'Msg>)
    | ButtonGroup of (TextSource * (Row -> Action<'Msg>)) list
    /// Phase 3363 — a row-varying single action button carrying declarative row-field
    /// predicates (`whenField`, `whenEquals`, `disabledField`, `labelField`).
    | RowButton of button: ButtonGroupItem<'Msg>
    /// Phase 3363 — a row-varying button group whose items carry declarative row-field
    /// predicates (`whenField`, `whenEquals`, `disabledField`, `labelField`).
    | RowButtonGroup of buttons: ButtonGroupItem<'Msg> list
    | Link of href: (Row -> string) * label: (Row -> TextSource)
    | Pill of label: (Row -> TextSource) * tone: (Row -> ToneVariant)
    /// Phase 750 — the declarative twin of `Pill`, and the only cell kind with no
    /// closure in it: `field` names the row property that is both the pill's label
    /// and the tone-map key, `map` carries value → tone, `defaultTone` covers a
    /// value the map does not mention. Row-type-free by construction, which is why
    /// it survives the wire where `Pill` erases to two sentinels.
    | TonedPill of field: string * map: Map<string, ToneVariant> * defaultTone: ToneVariant
    | Progress of fraction: (Row -> float) * label: ((Row -> TextSource) option)
    | Custom of ((Row -> JVal) -> Node<'Msg>)

/// Row-erased twin of CellKind (generated). Smart-ctor `Column.erase` boxes
/// the row accessors before placing into the tree. Generated deltas vs the
/// pre-swap hand DU:
///  - `Editable of onEdit: (obj * CellValue -> Action<'Msg>) option` — the
///    closure is optional; its `CellValue` argument stays typed (the
///    host-prelude DU, stage 4b);
///  - `Checkbox` / `Button` carry OPTIONAL `onToggle` / `onClick`;
///  - `ButtonGroup of ButtonGroupItem<'Msg> list` — the old
///    `(TextSource * (obj -> Action<'Msg>)) list` tuples are
///    `{ Label; OnClick: option }` records;
///  - `Pill` / `Link` / `Progress` unchanged apart from field-name spelling
///    (`Progress.labelFn` keeps its option).
and CellKindErased<'Msg> = Generated.CellKindErased<'Msg>

/// One `CellKindErased.ButtonGroup` button (generated) — carries `Label`, optional
/// `OnClick` closure, and optional declarative row-field predicates (`WhenField`,
/// `WhenEquals`, `DisabledField`, `LabelField`; Phase 3363).
and ButtonGroupItem<'Msg> = Generated.ButtonGroupItem<'Msg>

/// Phase 3363 — author-facing alias for a row-varying action button (`ButtonGroupItem<'Msg>`),
/// usable with `RowButton.*`, `Column.rowButton`, and `Column.rowButtons`.
and RowButton<'Msg> = ButtonGroupItem<'Msg>

/// §4k Q3.3 — typed formatters; compound / derived strings stay in
/// `Column.Value`. Keeps numeric sort intact when a column displays numbers.
and CellFormat = Generated.CellFormat
// ─── State behaviours ────────────────────────────────────────────────
//
// Generated. Since the swap the Node envelope carries `State` as an OPTION —
// `None` is the canonical empty shape (all three slots absent; the encoder
// omitted an empty record and the decoder restored it, so `None` is the
// byte-identical successor of the old always-present empty record).

and StateBehaviour<'Msg> = Generated.StateBehaviour<'Msg>

and ErrorPayload = HostPrelude.ErrorPayload

// ─── Style — semantic, not CSS ───────────────────────────────────────

and SemanticStyle = Generated.SemanticStyle

/// §4b (Phase 147) — the bounded, additive-only semantic content-role
/// vocabulary. The AI emits a role as *intent*; the renderer projects a
/// stable `fuaran-role-{role}` class and the host CSS owns the pixels — no
/// raw style escape reaches the typed tree. Phase 3160 (D79) retired
/// `HeadingVariant` in favour of `StyleRole` on `Node.Style`.
/// **Additive-only post-ship** (like `LayoutFlag`/`StyleFlag`): adding a case
/// is a minor bump (existing matches gain an `FS0025` warning); redefining a
/// case breaks every prompt cache that pattern-matched it.
and StyleRole = Generated.StyleRole
/// §4b (Phase 147) — the bounded, additive-only font-voice vocabulary: the
/// display-vs-structural split. Projects a `fuaran-voice-{voice}` class.
/// Additive-only post-ship, same discipline as `StyleRole`.
and FontVoice = Generated.FontVoice
and ToneVariant = Generated.ToneVariant
and StyleWeight = Generated.StyleWeight
and Emphasis = Generated.Emphasis
/// §4b (Phase 3158) — bounded visual surface treatment (`Auto` emits no class
/// and omits on the wire).
and Appearance = Generated.Appearance
/// §4b (Phase 3158) — bounded hierarchical ground context (`Auto` emits no
/// class and omits on the wire).
and SurfaceRole = Generated.SurfaceRole

/// Phase 1472 — the base direction of ONE authored value, and the only
/// direction vocabulary the language has. `Auto` is the identity and is
/// omitted on the wire: the value declares nothing and the bidirectional
/// algorithm resolves it from its own characters, which is what every
/// pre-1472 document said.
///
/// `Ltr` / `Rtl` declare that this value reads in that direction WHATEVER
/// surrounds it, and a renderer therefore isolates the run so the surrounding
/// prose cannot reorder it. That is a correctness statement rather than a
/// presentational one: an account or reference number declared `Ltr` inside
/// right-to-left prose is reordered by the bidirectional algorithm unless it
/// is isolated, and the reader reads the digits back wrong (WCAG 1.3.2,
/// Meaningful Sequence). It is also a statement only the document can make —
/// a host is handed a string and cannot know which substring is an opaque
/// identifier rather than prose.
///
/// It names NOTHING about the document's own direction, the reader's locale,
/// or which side the layout runs from. Mirroring the frame is host chrome and
/// has no vocabulary here, deliberately.
and TextDirection = Generated.TextDirection

/// Phase 867 — which direction of a `Metric`'s measured quantity is GOOD.
/// A property of the QUANTITY (permanent, every reading), where `tone` is a
/// property of THIS READING — so the two are never the same statement, and a
/// host derives neither from the other. Defaults to `HigherIsBetter` and is
/// omitted on the wire at that default, so every pre-867 document keeps the
/// reading it already had. `Neutral` is reserved, not admitted.
and TrendPolarity = Generated.TrendPolarity
// ─── Bindings — typed at author, stringly-typed at wire ──────────────
//
// §4k Q3.1 — `Binding.Query` names are MODULE-SCOPED (unqualified name
// resolves against the current module's typed API surface). Cross-module
// reads use the fully-qualified `ModuleId.name` form.
//
// Per Defect (2) resolution: `Query` / `Selection` payloads stay obj-erased
// at the tree level; typed entry points (`binding.query`, `binding.selection`
// in Fuaran.fs) wrap typed accessors in obj-erasing closures.
//
// Stage 1 of the 692-694 swap: `Binding<'T>` IS the IDL-generated union now
// (full case parity since the Phase 692 gap-closure; case-field order matches
// the old hand-written positional order, so sites read unchanged). The deltas
// against the pre-swap type, recorded in DECISIONS.md D3 and the swap plan:
// `Static`/`State` payloads are `option` (absence is structural), `Query.dependsOn`
// is `string list option`, `Selection.nodeId` is a bare `string` (the `NodeId`
// wrapper erases at this seam), `Local` is positional (the `LocalBinding` record
// is retired; order: flushOn, format, initialFrom, onCommit option, parse),
// `I18n` args / `Transform` params carry `Binding<JVal>` sources, and
// `Invoke`/`Transform` tuple lists became `InvokeArg` / `TransformParam` records.

and Binding<'T> = Generated.Binding<'T>

/// The async value envelope of a `Binding.Invoke` (Phase 283). Rendered through the existing
/// `StateBehaviour` surface — `Pending` → `onLoading`, `Error` → `onError`, `Ready` → the value —
/// so it adds no new node concept. A runtime value (the resolver produces it); not wire-serialised.
and [<RequireQualifiedAccess>] Deferred<'T> =
    | Pending
    | Ready of 'T
    | Error of message: string

/// When a `Binding<'T>.Local` flushes its buffered value back
/// to the model. Free-text inputs typically use `OnBlur` (the canonical
/// Salary-style shape); form-scoped flushing uses `OnSubmit`; live-
/// validating inputs use `OnDebounce` with a millisecond delay; explicit
/// "Apply" buttons use `OnCommitAction` paired with `Action.CommitLocal`.
and LocalFlushTrigger = Generated.LocalFlushTrigger

// _(The `LocalBinding<'T>` record is retired with the swap — `Binding.Local` is
// positional in the generated union: flushOn, format, initialFrom, onCommit
// option, parse. The renderer dispatches `onCommit` when the buffer flushes;
// `format`/`parse` are the display-format hook + reverse-format pair.)_

/// One `Binding.Transform` parameter — binds a pipeline `ColExpr.Param` name to a
/// scalar binding source (generated; `From` carries `Binding<JVal>`).
and TransformParam = Generated.TransformParam

/// Phase 818 — a `Binding.Transform`'s source slot (generated). `Data` is the
/// canonical columnar / `ref` `Fuaran.Core.DataSource` (the pre-818 shape);
/// `Live` preserves a binding-shaped wire source (State / Selection / Query)
/// for subscription-semantics re-evaluation, carrying the decode-time initial
/// snapshot the SSR / diagnostic evaluation reads (never encoded). This is the
/// reactive-derivation charter's O1: the Phase-815 snapshot leniency upgraded
/// to live semantics without re-encoding anything.
and TransformSource = Generated.TransformSource

/// A capability-invoke argument (generated; `Addr`/`Value` — was `(string * string)`).
and InvokeArg = Generated.InvokeArg

/// The `{max, min}` payload of a `Range` control's value (generated; the old
/// `float * float` pair — the record IS the wire object).
and RangePair = Generated.RangePair

/// The `{from, to}` payload of a `DateRange` control's value (Phase 725,
/// generated; the old `string * string` ordered ISO-8601 pair — the record IS
/// the wire object, exactly as `RangePair` is for `Range`).
and DateTimeRangePair = Generated.DateTimeRangePair

// ─── Actions — effect-typed ──────────────────────────────────────────
//
// Per Defect (2) resolution: `Call`'s onResult payload stays obj-erased
// at the tree level; typed `Action.call` in Fuaran.fs wraps `'a -> 'Msg`
// in an obj-erasing closure.
//
// Stage 2 of the 692-694 swap: `Action<'Msg>` IS the IDL-generated union now.
// Deltas against the pre-swap type (D3 + the swap plan): `Call` carries a bare
// `endpoint: string` (the `ApiEndpoint` wrapper erases at this seam);
// `ReadFileBody` splits the old `FileRef` record into the wire `fileRef: string`
// + a HOST-ONLY `fileHandle: obj option` (never encoded — the boxed browser
// `File` blob the runtime reads), and `onRead` is an option; `Invoke` args are
// `InvokeArg` records; `CallResultTarget`'s case names are the WIRE tags
// (`State` / `Query`, the old `IntoState` / `IntoQuery`).

and Action<'Msg> = Generated.Action<'Msg>

/// `Action.Call`'s declarative result target (Phase 428): where the endpoint
/// response lands so consumers can read it (generated — case names are the
/// wire tags `State` / `Query`). `State` writes the reactive `$state.<key>`
/// slot (`Binding.State` readers); `Query` writes the `queryResults` slot
/// `<name>` (`Binding.Query` readers). Omitted from the wire when `None`.
and CallResultTarget = Generated.CallResultTarget

// ─── Text sources — bindable, i18n-aware ────────────────────────────

and TextSource = Generated.TextSource
// ─── Theme ──────────────────────────────────────────────────────────
//
// `Theme` is the typed F# record consumers compose to drive the
// renderer's CSS-variable bundle. The bundle was once emitted as
// a static reference stylesheet (`fuaran-reference.css`) and
// consumers re-bound `--fuaran-*` variables at their app shell — a
// convention, not a contract. Promoting the bundle into a typed
// record lets apps compose Themes the way they compose Nodes, Portal-
// emitted apps get themable shapes by construction, and the eval suite
// can assert visual output against a known Theme.
//
// Shape coverage rationale: every record field below mirrors a variable
// in `fuaran-reference.css`'s `:root` block (the byte-for-byte
// target).
//
// `ColorVar` is the DU consumers use to write a colour value. `Hex` is
// the common case (matches the reference CSS verbatim); `OKLCH` is
// preferred for new theme authoring; `CssRaw` is the escape hatch for
// arbitrary CSS expressions (gradients, `color-mix(...)`, etc.). The
// renderer (`Fuaran.UI.Renderer.Theme.colorVarToCss`) projects each case
// to its CSS string form.

and [<RequireQualifiedAccess>] ColorVar =
    /// Hex colour literal, e.g. `Hex "#ffffff"`. The string is emitted
    /// verbatim — authors include the `#` prefix.
    | Hex of string
    /// OKLCH colour space — perceptually-uniform. Emitted as
    /// `oklch(L C H / alpha)`. Use `1.0` for fully opaque.
    | OKLCH of l: float * c: float * h: float * alpha: float
    /// Escape hatch for arbitrary CSS — gradients, `color-mix(...)`,
    /// `currentColor`, custom calc expressions. Emitted verbatim, so
    /// authors are responsible for the value being a valid CSS
    /// expression.
    | CssRaw of string

/// Surface-level baseline colour and selection tokens matching the resolved
/// 10-variable `SurfaceBaselines` surface (`--fuaran-surface-*`,
/// `--fuaran-focus-ring-color`, `--fuaran-selection-*`).
and SurfaceBaselines =
    { SurfaceBg: ColorVar
      SurfaceInk: ColorVar
      SurfaceSecondaryInk: ColorVar
      SurfaceMutedInk: ColorVar
      SurfaceRule: ColorVar
      SurfaceControlBorder: ColorVar
      FocusRingColor: ColorVar
      SelectionBg: ColorVar
      SelectionFg: ColorVar
      SelectionIndicator: ColorVar }

/// One tone's six idle slots — background, foreground, border, outline border,
/// solid fill background, and on-solid ink. The same shape applies to every
/// tone in [[Tones]].
and ToneStops =
    { Background: ColorVar
      Foreground: ColorVar
      Border: ColorVar
      OutlineBorder: ColorVar
      SolidBackground: ColorVar
      OnSolid: ColorVar }

/// The 7-tone palette, mirroring the `--fuaran-tone-{name}-{slot}` surface
/// from `fuaran-reference.css` (`7 × 6 = 42` variables).
/// `Default` = neutral surface, `Subdued` = muted surface, `Brand` =
/// primary accent, `Success` / `Warning` / `Critical` = state colours,
/// `Info` = informational accent.
and Tones =
    { Default: ToneStops
      Subdued: ToneStops
      Brand: ToneStops
      Success: ToneStops
      Warning: ToneStops
      Critical: ToneStops
      Info: ToneStops }

/// Typography voice font-family stacks (`--fuaran-font-{display|sans|mono}`).
and Fonts =
    { Display: string
      Sans: string
      Mono: string }

/// Spacing scale — padding / gap / margin (xs..xl). Values are CSS
/// dimension strings so consumers can pick units (`"4px"`, `"0.25rem"`,
/// `"4mm"`). Mirrors `--fuaran-space-{xs..xl}`.
and Spacing =
    { Xs: string
      Sm: string
      Md: string
      Lg: string
      Xl: string }

/// Typography size scale. Mirrors `--fuaran-text-{xs..3xl}`. Values are
/// CSS dimension strings.
and FontScale =
    { Xs: string
      Sm: string
      Base: string
      Lg: string
      Xl: string
      XXl: string
      XXXl: string }

/// Font-weight values (400 / 500 / 600 / 700 by convention). Mirrors
/// `--fuaran-font-weight-{regular..bold}`.
and FontWeight =
    { Regular: int
      Medium: int
      Semibold: int
      Bold: int }

/// Line-height multipliers (unitless). Mirrors
/// `--fuaran-line-height-{tight,normal,relaxed}`.
and LineHeight =
    { Tight: float
      Normal: float
      Relaxed: float }

/// Border-radius scale. Mirrors `--fuaran-radius-{sm,md,lg,full}`. CSS
/// dimension strings; `Full` is typically `"9999px"` for pill / badge
/// rounding.
and Radius =
    { Sm: string
      Md: string
      Lg: string
      Full: string }

/// Button vertical-padding × horizontal-padding × font-size — the
/// Critical-C-ii axis closing the gap where a compact-
/// chip button couldn't be expressed without monkey-patching
/// `.fuaran-button`. Reference defaults route through the spacing /
/// font-scale variables (`var(--fuaran-space-sm)`, etc.).
and ButtonSize =
    { PadY: string
      PadX: string
      FontSize: string }

/// Ten interaction-state token slots per semantic tone:
/// subtle hover/active fill & ink, focus border, solid fill hover/active, and
/// disabled background/ink/border. Seven tones × ten slots = 70 `:root`
/// variables (`--fuaran-tone-{tone}-{slot}`).
and ToneStateStops =
    { HoverBg: ColorVar
      ActiveBg: ColorVar
      HoverFg: ColorVar
      ActiveFg: ColorVar
      FocusBorder: ColorVar
      HoverSolidBg: ColorVar
      ActiveSolidBg: ColorVar
      DisabledBg: ColorVar
      DisabledFg: ColorVar
      DisabledBorder: ColorVar }

/// Per-tone interaction-state matrix across all 7 tones (`7 × 10 = 70` vars).
and ToneStates =
    { Default: ToneStateStops
      Subdued: ToneStateStops
      Brand: ToneStateStops
      Success: ToneStateStops
      Warning: ToneStateStops
      Critical: ToneStateStops
      Info: ToneStateStops }

/// Focus-ring geometry (`width`, `offset`) plus fallback `Style`. Ring colour
/// rides `--fuaran-focus-ring-color` on `SurfaceBaselines`. The reference CSS
/// uses `:focus-visible` so keyboard navigation gets the ring without cluttering
/// pointer clicks.
and FocusRing =
    { Width: string
      Offset: string
      Style: string }

/// Secondary accent token group (`--fuaran-accent-{subtle-bg,fg,graphical,outline-border,solid-bg,on-solid}`).
and AccentTokens =
    { SubtleBg: ColorVar
      Fg: ColorVar
      Graphical: ColorVar
      OutlineBorder: ColorVar
      SolidBg: ColorVar
      OnSolid: ColorVar }

/// Syntax highlighting palette for code blocks (`--fuaran-code-{bg,fg,keyword,string,number,comment,type,punctuation}`).
and CodeSyntaxTokens =
    { Bg: ColorVar
      Fg: ColorVar
      Keyword: ColorVar
      String: ColorVar
      Number: ColorVar
      Comment: ColorVar
      Type: ColorVar
      Punctuation: ColorVar }

/// Resolved vertical control-height ladder (`--fuaran-control-height-{sm,md,lg}`).
and ControlHeights = { Sm: string; Md: string; Lg: string }

/// Design-studio `Section` and `Aside` `Auto`-lowering CSS custom properties
/// (`--fuaran-section-auto-*`, `--fuaran-aside-auto-rule-start`).
and SectionAutoTokens =
    { SectionAutoBg: string
      SectionAutoBorderWidth: string
      SectionAutoBorderColor: string
      SectionAutoRuleTop: string
      SectionAutoShadow: string
      SectionAutoRadius: string
      SectionAutoPadding: string
      AsideAutoRuleStart: string }

/// Tab-bar extension tokens (non-`:root`, consumed via `var(--fuaran-tab-*, fallback)`).
and TabBar =
    { PaddingY: string
      PaddingX: string
      IndicatorColor: ColorVar
      IndicatorHeight: string
      TextColor: ColorVar
      TextActiveColor: ColorVar
      TextHoverColor: ColorVar }

/// Segmented-control / radio-group extension tokens (non-`:root`, consumed via
/// `var(--fuaran-segmented-*, fallback)`).
and Segmented =
    { Background: ColorVar
      ActiveBackground: ColorVar
      ActiveForeground: ColorVar
      DividerColor: ColorVar }

/// Responsive breakpoint thresholds (Phase 58, non-`:root`). Media queries
/// mirror these thresholds literally because `@media` conditions cannot read
/// CSS custom properties. See `docs/migrations/phase-58-mobile-responsive.md`.
and Breakpoints = { Sm: string; Md: string; Lg: string }

/// Phase 2482 — the chart token group: the categorical series palette a
/// lowered chart draws, and the reserved status triple beside it.
///
/// Unlike every other colour in this record, these do NOT reach a chart
/// through inherited CSS. The chart lowering bakes literal hex into the
/// drawing (the colours must stay distinct for every reader on a light or a
/// dark surface, which is a property of the SET, measured over adjacent
/// pairs), so a house palette reaches a chart by INSTALLATION: the host
/// derives a chart style from its theme once, at boot, and the gate in
/// `Fuaran.UI.ChartPalette` refuses — by slot or by pair — a palette a
/// reader could not tell apart, installing the shipped default instead.
/// `Theme.toCss` emits them as `--fuaran-chart-*` variables, matching `:root`
/// as a read-only projection a host page can match (an HTML legend, a table
/// swatch); overriding a variable in CSS does not recolour a chart.
///
/// The default ([[Defaults.charts]]) is the Phase 875 validated 8-slot set,
/// so a theme that sets nothing draws exactly what it drew before.
and ChartTokens =
    {
        /// The categorical series palette, in ASSIGNMENT order (series i
        /// draws slot i modulo the length). The order is load-bearing: the
        /// colour-vision gates are measured over adjacent pairs. Each slot
        /// must be a `ColorVar.Hex "#rrggbb"` literal to pass the gate.
        Series: ColorVar list
        /// Reserved — favourable variance / gain. Never drawn from the
        /// series rotation.
        Positive: ColorVar
        /// Reserved — adverse variance / loss.
        Negative: ColorVar
        /// Reserved — no-change / baseline.
        Neutral: ColorVar
    }

/// The full theme record, bijective over `:root` with `Fuaran.UI.ColourDesigner`
/// and `fuaran-reference.css` across all 191 `--fuaran-*` CSS custom properties
/// (`122` surface/tone/state + `42` scale/typography/geometry/charts + `27`
/// design-studio tokens). Apps construct one and pass it to
/// `Fuaran.UI.Renderer.Render.render` via `?theme` (default: [[Defaults.theme]]).
///
/// `Fuaran.UI.Renderer.Theme.toCss` projects this record to the
/// `:root { --fuaran-...: ...; ... }` block. `Fuaran.UI.Renderer.Theme.toJson`
/// / `fromJson` serialise it cleanly across .NET and Fable.
and Theme =
    {
        Surfaces: SurfaceBaselines
        Tones: Tones
        ToneStates: ToneStates
        Fonts: Fonts
        Spacing: Spacing
        FontScale: FontScale
        FontWeight: FontWeight
        LineHeight: LineHeight
        Radius: Radius
        ButtonSize: ButtonSize
        BorderWidth: string
        FocusRing: FocusRing
        Accent: AccentTokens
        CodeSyntax: CodeSyntaxTokens
        ControlHeight: ControlHeights
        Measure: string
        Gutter: string
        SectionAuto: SectionAutoTokens
        /// Tab-bar shape tokens (non-`:root` host extension surface).
        TabBar: TabBar
        /// Segmented-control / radio-group tokens (non-`:root` host extension surface).
        Segmented: Segmented
        /// Responsive breakpoint thresholds (Phase 58, non-`:root`).
        Breakpoints: Breakpoints
        /// Phase 2482 — the chart series palette + reserved status triple (`--fuaran-chart-*` in `:root`).
        Charts: ChartTokens
    }

/// Companion helpers for `Binding<'T>`. Merges with the RequireQualifiedAccess
/// DU under the `Binding.` prefix (the Option-module pattern), so call sites
/// read `Binding.projectSelectionField` beside `Binding.Selection`.
module Binding =

    /// Phase 632 — the declarative row-field projection a decoded `Selection`
    /// carries when its wire form names a `field`. The grid's default
    /// row-click writes the FULL row (a `Map<string, obj>`, the
    /// Transform-produced shape) to the SelectionStore; this accessor projects
    /// the named field off it so the binding stays scalar after a real click
    /// (the pre-632 identity accessor yielded the row itself — a loud
    /// non-scalar mismatch in scalar slots and Transform params). A missing
    /// field or a non-row value THROWS with a didactic — surfaced as the
    /// resolver's loud `Selection … accessor threw` (the Phase-427 mismatch
    /// posture, never a silent wrong value).
    ///
    /// Fable erases the `Map<_,_>` instantiation, so the Fable leg unboxes +
    /// reads directly (on the decoded path the row is always the
    /// Transform-produced `Map<string, obj>` — the same reasoning as the
    /// renderer's `projectRowFieldValue`); the .NET leg type-tests, and
    /// coerces the projected cell to `'T` via invariant `Convert.ChangeType`
    /// when the boxed representation differs (an `int` cell read into a
    /// `Binding<float>` slot, a numeric field shown in a text slot).
    ///
    /// The Fable leg's `isNull raw` is an obj-erasure null test the F# 10
    /// nullness checker rejects on a bare `obj` (FS3261) — and it sits inside
    /// `#if FABLE_COMPILER`, so no .NET build ever reaches it. Scoped to this
    /// module, per the `Fuaran.fs` obj-erasure precedents.
    #nowarn "3261"

#if FABLE_COMPILER

    /// The projected cell, COERCED to the slot's own type or refused.
    ///
    /// This is the Fable half of a parity obligation, and it exists because
    /// `unbox` is a NO-OP under Fable. The .NET leg type-tests and, where the
    /// boxed representation differs from the slot's type, coerces through an
    /// invariant `Convert.ChangeType` — so `Binding<float>` over a text cell
    /// either gets a number or THROWS, and the resolver reports `Errored`. The
    /// Fable leg used to hand the string straight through, and the first
    /// arithmetic downstream turned it into `NaN`: the same tree, the same
    /// data, one host refusing loudly and the other rendering a nonsense value.
    ///
    /// `inline` is what makes the target type available at all. Fable erases a
    /// non-inline function's generic parameter, so `typeof<'T>` inside one has
    /// nothing to resolve; inlining puts the call site's own instantiation
    /// here. Every call site writes the type argument explicitly: the decoder
    /// passes each concrete instantiation into `bindingGeneric`
    /// (`projectSelectionField<float>`, `<int>`, `<string>`, `<bool>` and the
    /// list and record shapes; Phase 2174), the typed authoring surface passes
    /// `projectSelectionField<'T>` through its own `inline`, and the renderers
    /// that project an untyped cell ask for `projectSelectionField<obj>`.
    ///
    /// The coercions mirror `Convert.ChangeType`'s and no more: a numeric
    /// string becomes a number, anything becomes its own string form, and
    /// "true"/"false" become booleans. A string that is not a number does not
    /// become `NaN` — it throws, with the same didactic the .NET leg raises,
    /// because the whole point is that the two hosts answer alike.
    ///
    /// `'T = obj` — which is what the renderers' untyped projection asks for —
    /// wants no coercion at all and takes the value as it is.
    let inline private coerceCell<'T> (field: string) (v: obj) : 'T =
        let target = typeof<'T>

        if target = typeof<obj> then
            unbox<'T> v
        else
            let jsType: string = emitJsExpr v "typeof $0"

            let numeric =
                target = typeof<float>
                || target = typeof<float32>
                || target = typeof<int>
                || target = typeof<int64>
                || target = typeof<decimal>

            if numeric then
                if jsType = "number" then
                    unbox<'T> v
                else
                    // `Number("")` is 0 and `Number(null)` is 0, so the empty
                    // and absent spellings are rejected before the parse rather
                    // than silently becoming a zero the reader never entered.
                    let asText: string = emitJsExpr v "String($0)"
                    let parsed: float = emitJsExpr asText "Number($0)"
                    let isNan: bool = emitJsExpr parsed "Number.isNaN($0)"

                    if asText.Trim() = "" || isNan then
                        failwithf "Selection field '%s': '%s' is not a number" field asText
                    else
                        unbox<'T> (box parsed)
            elif target = typeof<string> then
                if jsType = "string" then
                    unbox<'T> v
                else
                    let asText: string = emitJsExpr v "String($0)"
                    unbox<'T> (box asText)
            elif target = typeof<bool> then
                if jsType = "boolean" then
                    unbox<'T> v
                else
                    let asText: string = emitJsExpr v "String($0)"

                    match asText.ToLowerInvariant() with
                    | "true" -> unbox<'T> (box true)
                    | "false" -> unbox<'T> (box false)
                    | other -> failwithf "Selection field '%s': '%s' is not a boolean" field other
            else
                // A slot type this projection has no coercion for — a date, a
                // domain record. `Convert.ChangeType` on .NET would refuse most
                // of these too, and inventing a conversion here would be the
                // silent-wrong-value failure this whole function exists to
                // remove. The value passes through, which is exactly what
                // happened before, and the divergence is named rather than
                // hidden.
                unbox<'T> v

#endif

    let inline projectSelectionField<'T> (field: string) : obj -> 'T =
        fun (raw: obj) ->
#if FABLE_COMPILER
            if isNull raw then
                failwithf "Selection field '%s': the selected value is null, not a row" field
            else
                match Map.tryFind field (unbox<Map<string, obj>> raw) with
                | Some v -> coerceCell<'T> field v
                | None -> failwithf "Selection field '%s' is not present on the selected row" field
#else
            match raw with
            | :? Map<string, obj> as row ->
                match Map.tryFind field row with
                | Some v ->
                    // Phase 2006: a Transform row's decimal cell is read by a typed slot as
                    // the canonical text it carries, so a text slot sees the digits and a
                    // numeric slot converts them invariantly, exactly as before the row
                    // kept the type. An untyped (`obj`) reader keeps the exact carrier.
                    let v =
                        match v with
                        | :? HostPrelude.DecimalCell as d when typeof<'T> <> typeof<obj> -> box d.Text
                        | _ -> v

                    (try
                        unbox<'T> v
                     with :? System.InvalidCastException ->
                         unbox<'T> (
                             System.Convert.ChangeType(v, typeof<'T>, System.Globalization.CultureInfo.InvariantCulture)
                         ))
                | None -> failwithf "Selection field '%s' is not present on the selected row" field
            | _ -> failwithf "Selection field '%s': the selected value is not a row (Map<string, obj>)" field
#endif

/// Phase 2177 — typed views over a `FormFieldKind` value slot.
///
/// Every `FormFieldKind` case carries its value as `Binding<JVal>` and its
/// handler as `onChange: JVal -> Action`, one type each, so the generated
/// `Generated.FormFieldKind.value` / `.onChange` projections reach every case and
/// a walk that only reads the binding's SHAPE (its key, its source, whether it
/// is writable) never matches the cases. The payload is the value as the wire
/// carries it — a string for the text-shaped controls, a number for the numeric
/// ones, a bool for Checkbox / Toggle, `{"max","min"}` for Range,
/// `{"from","to"}` for DateTimeRange, a string array for Tokens and an array of
/// `[x, y]` pairs for Curve — exactly the
/// JVal the typed slot's encoder wrote before the reshape, so no wire byte moved.
///
/// The typed side lives HERE, once: an author's typed binding is erased with
/// `ofText` / `ofNumber` / …, a reader that needs the typed value views the slot
/// back with `text` / `number` / … (a `Static` payload of the wrong JSON type
/// views as absent; the decoder refuses that shape on the wire, so only a
/// hand-built tree can carry one), and a typed handler is adapted with the
/// `FieldChange` module below.
[<RequireQualifiedAccess>]
module FieldValue =

    /// Erase a typed binding to the wire-value binding a `FormFieldKind` case
    /// carries. `enc` writes a payload as the wire does; `dec` reads one back,
    /// for the binding positions that CONSUME a payload (a `Local`'s formatter
    /// and commit callback), which see the erased value.
    let rec erase<'T> (enc: 'T -> JVal) (dec: JVal -> 'T option) (b: Binding<'T>) : Binding<JVal> =
        match b with
        | Binding.Static v -> Binding.Static(Option.map enc v)
        | Binding.Query(name, accessor, dependsOn) -> Binding.Query(name, accessor >> enc, dependsOn)
        | Binding.Filter(name, dv) -> Binding.Filter(name, Option.map enc dv)
        | Binding.Selection(nodeId, accessor, dv, field) ->
            Binding.Selection(nodeId, accessor >> enc, Option.map enc dv, field)
        | Binding.State(key, dv) -> Binding.State(key, Option.map enc dv)
        | Binding.Now(accessor, grain) -> Binding.Now(accessor >> enc, grain)
        | Binding.Computed fn -> Binding.Computed(fn >> enc)
        | Binding.Local(flushOn, format, initialFrom, onCommit, parse, codec, commitTo) ->
            Binding.Local(
                flushOn,
                (fun j ->
                    match dec j with
                    | Some v -> format v
                    | None -> ""),
                erase enc dec initialFrom,
                onCommit
                |> Option.map (fun oc ->
                    fun j ->
                        match dec j with
                        | Some v -> oc v
                        | None -> box j),
                (fun s -> parse s |> Result.map enc),
                codec,
                commitTo
            )
        | Binding.Format(source, format, locale) -> Binding.Format(source, format, locale)
        | Binding.I18n(key, args) -> Binding.I18n(key, args)
        | Binding.Transform(source, pipeline, parameters) -> Binding.Transform(source, pipeline, parameters)
        | Binding.Expr(expr, parameters) -> Binding.Expr(expr, parameters)
        | Binding.Invoke(capabilityId, args) -> Binding.Invoke(capabilityId, args)

    /// View a wire-value binding back at its typed payload — the inverse of
    /// `erase`. A payload `dec` cannot read views as absent where the position
    /// is optional, and as `fallback` where the binding must produce a value
    /// (an accessor, a parse).
    let rec view<'T> (dec: JVal -> 'T option) (enc: 'T -> JVal) (fallback: 'T) (b: Binding<JVal>) : Binding<'T> =
        let read j = dec j |> Option.defaultValue fallback

        match b with
        | Binding.Static v -> Binding.Static(Option.bind dec v)
        | Binding.Query(name, accessor, dependsOn) -> Binding.Query(name, accessor >> read, dependsOn)
        | Binding.Filter(name, dv) -> Binding.Filter(name, Option.bind dec dv)
        | Binding.Selection(nodeId, accessor, dv, field) ->
            Binding.Selection(nodeId, accessor >> read, Option.bind dec dv, field)
        | Binding.State(key, dv) -> Binding.State(key, Option.bind dec dv)
        | Binding.Now(accessor, grain) -> Binding.Now(accessor >> read, grain)
        | Binding.Computed fn -> Binding.Computed(fn >> read)
        | Binding.Local(flushOn, format, initialFrom, onCommit, parse, codec, commitTo) ->
            Binding.Local(
                flushOn,
                enc >> format,
                view dec enc fallback initialFrom,
                onCommit |> Option.map (fun oc -> enc >> oc),
                (fun s ->
                    parse s
                    |> Result.bind (fun j ->
                        match dec j with
                        | Some v -> Ok v
                        | None -> Error "the parsed value is not of this control's type")),
                codec,
                commitTo
            )
        | Binding.Format(source, format, locale) -> Binding.Format(source, format, locale)
        | Binding.I18n(key, args) -> Binding.I18n(key, args)
        | Binding.Transform(source, pipeline, parameters) -> Binding.Transform(source, pipeline, parameters)
        | Binding.Expr(expr, parameters) -> Binding.Expr(expr, parameters)
        | Binding.Invoke(capabilityId, args) -> Binding.Invoke(capabilityId, args)

    // ── The six payload codecs — each the wire's own spelling ─────────────────

    /// A string payload (Text, TextArea, Choice, SegmentedChoice, DateTime,
    /// Combobox, Color).
    let encodeText (s: string) : JVal = JStr s

    let decodeText (j: JVal) : string option =
        match j with
        | JStr s -> Some s
        | _ -> None

    /// A number payload (Number, RangedNumber, Rating). A non-finite value rides
    /// as its quoted sentinel, as every float slot spells it (WIRE_FORMAT §7).
    let encodeNumber (f: float) : JVal =
        if System.Double.IsNaN f then
            JStr "NaN"
        elif System.Double.IsPositiveInfinity f then
            JStr "Infinity"
        elif System.Double.IsNegativeInfinity f then
            JStr "-Infinity"
        else
            JFloat f

    let decodeNumber (j: JVal) : float option =
        match j with
        | JFloat f -> Some f
        | JInt i -> Some(float i)
        | JStr "NaN" -> Some System.Double.NaN
        | JStr "Infinity" -> Some System.Double.PositiveInfinity
        | JStr "-Infinity" -> Some System.Double.NegativeInfinity
        | _ -> None

    /// A bool payload (Checkbox, Toggle).
    let encodeBool (b: bool) : JVal = JBool b

    let decodeBool (j: JVal) : bool option =
        match j with
        | JBool b -> Some b
        | _ -> None

    /// A numeric pair (Range) — the `{"max","min"}` object.
    let encodeRange (p: RangePair) : JVal =
        JObj [ "max", encodeNumber p.Max; "min", encodeNumber p.Min ]

    let decodeRange (j: JVal) : RangePair option =
        match j with
        | JObj fields ->
            let num k =
                fields
                |> List.tryFind (fun (n, _) -> n = k)
                |> Option.bind (snd >> decodeNumber)

            match num "max", num "min" with
            | Some mx, Some mn -> Some { Max = mx; Min = mn }
            | _ -> None
        | _ -> None

    /// A date pair (DateTimeRange) — the `{"from","to"}` object.
    let encodeDateRange (p: DateTimeRangePair) : JVal =
        JObj [ "from", JStr p.From; "to", JStr p.To ]

    let decodeDateRange (j: JVal) : DateTimeRangePair option =
        match j with
        | JObj fields ->
            let str k =
                fields |> List.tryFind (fun (n, _) -> n = k) |> Option.bind (snd >> decodeText)

            match str "from", str "to" with
            | Some f, Some t -> Some { From = f; To = t }
            | _ -> None
        | _ -> None

    // Phase 3255 (D93) — a pair as a range control stores it. A reader fills and empties
    // its two ends one at a time, so a stored pair may lack either; a declared one may
    // not, and `decodeRange` / `decodeDateRange` above keep to that. In the control's own
    // record an end nobody has given is NaN, or the empty text.

    /// The object a numeric pair is stored as: the ends it has.
    let writeRange (p: RangePair) : JVal =
        JObj
            [ if not (System.Double.IsNaN p.Max) then
                  "max", encodeNumber p.Max
              if not (System.Double.IsNaN p.Min) then
                  "min", encodeNumber p.Min ]

    /// `writeRange` for a date pair.
    let writeDateRange (p: DateTimeRangePair) : JVal =
        JObj
            [ if not (System.String.IsNullOrEmpty p.From) then
                  "from", JStr p.From
              if not (System.String.IsNullOrEmpty p.To) then
                  "to", JStr p.To ]

    /// A token list (Tokens) — a string array.
    let encodeTokens (ts: string list) : JVal = JArr(List.map JStr ts)

    let decodeTokens (j: JVal) : string list option =
        match j with
        | JArr items ->
            let strs = items |> List.choose decodeText

            if List.length strs = List.length items then
                Some strs
            else
                None
        | _ -> None

    /// A knot list (Curve, Phase 2755) — an array of `[x, y]` pairs, the
    /// `Interpolate` literal's own `knots` spelling.
    let encodeKnots (knots: (float * float) list) : JVal =
        JArr(knots |> List.map (fun (x, y) -> JArr [ encodeNumber x; encodeNumber y ]))

    let decodeKnots (j: JVal) : (float * float) list option =
        match j with
        | JArr items ->
            let pairs =
                items
                |> List.choose (fun item ->
                    match item with
                    | JArr [ a; b ] ->
                        match decodeNumber a, decodeNumber b with
                        | Some x, Some y -> Some(x, y)
                        | _ -> None
                    | _ -> None)

            if List.length pairs = List.length items then
                Some pairs
            else
                None
        | _ -> None

    // ── Erasing a typed binding (authoring) ───────────────────────────────────

    let ofText (b: Binding<string>) : Binding<JVal> = erase encodeText decodeText b
    let ofNumber (b: Binding<float>) : Binding<JVal> = erase encodeNumber decodeNumber b
    let ofBool (b: Binding<bool>) : Binding<JVal> = erase encodeBool decodeBool b
    let ofRange (b: Binding<RangePair>) : Binding<JVal> = erase encodeRange decodeRange b

    let ofDateRange (b: Binding<DateTimeRangePair>) : Binding<JVal> = erase encodeDateRange decodeDateRange b

    let ofTokens (b: Binding<string list>) : Binding<JVal> = erase encodeTokens decodeTokens b

    let ofKnots (b: Binding<(float * float) list>) : Binding<JVal> = erase encodeKnots decodeKnots b

    // ── Viewing a slot at its typed payload (reading) ─────────────────────────

    let text (b: Binding<JVal>) : Binding<string> = view decodeText encodeText "" b
    let number (b: Binding<JVal>) : Binding<float> = view decodeNumber encodeNumber 0.0 b
    let bool (b: Binding<JVal>) : Binding<bool> = view decodeBool encodeBool false b

    let range (b: Binding<JVal>) : Binding<RangePair> =
        view decodeRange encodeRange { Min = 0.0; Max = 0.0 } b

    let dateRange (b: Binding<JVal>) : Binding<DateTimeRangePair> =
        view decodeDateRange encodeDateRange { From = ""; To = "" } b

    let tokens (b: Binding<JVal>) : Binding<string list> = view decodeTokens encodeTokens [] b

    let knots (b: Binding<JVal>) : Binding<(float * float) list> = view decodeKnots encodeKnots [] b

/// Phase 2177 — adapting a typed change handler to the one `onChange` shape
/// every `FormFieldKind` case carries (`JVal -> Action`), and back. The argument
/// is the new value in its wire spelling (`FieldValue`'s codecs). A cleared
/// selection — Choice, SegmentedChoice, Combobox, DateTime — is the empty array
/// `noSelection`: the wire has no null, and "zero values chosen" is what the
/// empty list says.
[<RequireQualifiedAccess>]
module FieldChange =

    /// The argument a choice-shaped handler receives when the selection clears.
    let noSelection: JVal = JArr []

    let private readOr (dec: JVal -> 'T option) (fallback: 'T) (j: JVal) : 'T = dec j |> Option.defaultValue fallback

    // ── Typed handler → the carried shape (authoring) ─────────────────────────

    let ofText (h: string -> Action<'Msg>) : JVal -> Action<'Msg> =
        fun j -> h (readOr FieldValue.decodeText "" j)

    let ofNumber (h: float -> Action<'Msg>) : JVal -> Action<'Msg> =
        fun j -> h (readOr FieldValue.decodeNumber 0.0 j)

    let ofBool (h: bool -> Action<'Msg>) : JVal -> Action<'Msg> =
        fun j -> h (readOr FieldValue.decodeBool false j)

    /// A choice-shaped handler: a string selects, `noSelection` clears.
    let ofChoice (h: string option -> Action<'Msg>) : JVal -> Action<'Msg> = fun j -> h (FieldValue.decodeText j)

    let ofRange (h: float * float -> Action<'Msg>) : JVal -> Action<'Msg> =
        fun j ->
            let p = readOr FieldValue.decodeRange { Min = 0.0; Max = 0.0 } j
            h (p.Min, p.Max)

    let ofDateRange (h: string * string -> Action<'Msg>) : JVal -> Action<'Msg> =
        fun j ->
            let p = readOr FieldValue.decodeDateRange { From = ""; To = "" } j
            h (p.From, p.To)

    let ofTokens (h: string list -> Action<'Msg>) : JVal -> Action<'Msg> =
        fun j -> h (readOr FieldValue.decodeTokens [] j)

    let ofKnots (h: (float * float) list -> Action<'Msg>) : JVal -> Action<'Msg> =
        fun j -> h (readOr FieldValue.decodeKnots [] j)

    // ── The carried shape → a typed call (a renderer invoking the handler) ────

    let text (h: JVal -> Action<'Msg>) : string -> Action<'Msg> = fun v -> h (FieldValue.encodeText v)

    let number (h: JVal -> Action<'Msg>) : float -> Action<'Msg> = fun v -> h (FieldValue.encodeNumber v)

    let bool (h: JVal -> Action<'Msg>) : bool -> Action<'Msg> = fun v -> h (FieldValue.encodeBool v)

    let choice (h: JVal -> Action<'Msg>) : string option -> Action<'Msg> =
        fun v ->
            match v with
            | Some s -> h (JStr s)
            | None -> h noSelection

    let range (h: JVal -> Action<'Msg>) : float * float -> Action<'Msg> =
        fun (mn, mx) -> h (FieldValue.encodeRange { Min = mn; Max = mx })

    let dateRange (h: JVal -> Action<'Msg>) : string * string -> Action<'Msg> =
        fun (f, t) -> h (FieldValue.encodeDateRange { From = f; To = t })

    let tokens (h: JVal -> Action<'Msg>) : string list -> Action<'Msg> = fun v -> h (FieldValue.encodeTokens v)

    let knots (h: JVal -> Action<'Msg>) : (float * float) list -> Action<'Msg> = fun v -> h (FieldValue.encodeKnots v)

/// Phase 2177 — total active patterns that view a `FormFieldKind` slot at its
/// typed payload inside a pattern, for the code that genuinely works per
/// control (a renderer drawing a number input, a harvest writing a bool):
///
///     | FormFieldKind.Checkbox(FieldView.Bool value, FieldView.OnBool onChange) -> …
///
/// binds `value: Binding<bool> option` and `onChange: (bool -> Action) option`.
/// Each is a single-case total pattern, so wrapping a slot never makes a match
/// partial. A walk that only reads the binding's shape or the handler's
/// presence uses `Generated.FormFieldKind.value` / `.onChange` instead and
/// matches no case at all.
[<RequireQualifiedAccess>]
module FieldView =

    let (|Text|) (b: Binding<JVal> option) : Binding<string> option = Option.map FieldValue.text b
    let (|Number|) (b: Binding<JVal> option) : Binding<float> option = Option.map FieldValue.number b
    let (|Bool|) (b: Binding<JVal> option) : Binding<bool> option = Option.map FieldValue.bool b
    let (|Range|) (b: Binding<JVal> option) : Binding<RangePair> option = Option.map FieldValue.range b

    let (|DateRange|) (b: Binding<JVal> option) : Binding<DateTimeRangePair> option = Option.map FieldValue.dateRange b

    let (|Tokens|) (b: Binding<JVal> option) : Binding<string list> option = Option.map FieldValue.tokens b

    let (|Knots|) (b: Binding<JVal> option) : Binding<(float * float) list> option = Option.map FieldValue.knots b

    let (|OnText|) (h: (JVal -> Action<'Msg>) option) : (string -> Action<'Msg>) option = Option.map FieldChange.text h

    let (|OnNumber|) (h: (JVal -> Action<'Msg>) option) : (float -> Action<'Msg>) option =
        Option.map FieldChange.number h

    let (|OnBool|) (h: (JVal -> Action<'Msg>) option) : (bool -> Action<'Msg>) option = Option.map FieldChange.bool h

    let (|OnChoice|) (h: (JVal -> Action<'Msg>) option) : (string option -> Action<'Msg>) option =
        Option.map FieldChange.choice h

    let (|OnRange|) (h: (JVal -> Action<'Msg>) option) : (float * float -> Action<'Msg>) option =
        Option.map FieldChange.range h

    let (|OnDateRange|) (h: (JVal -> Action<'Msg>) option) : (string * string -> Action<'Msg>) option =
        Option.map FieldChange.dateRange h

    let (|OnTokens|) (h: (JVal -> Action<'Msg>) option) : (string list -> Action<'Msg>) option =
        Option.map FieldChange.tokens h

    let (|OnKnots|) (h: (JVal -> Action<'Msg>) option) : ((float * float) list -> Action<'Msg>) option =
        Option.map FieldChange.knots h

/// The behavioural category a kind belongs to. Phase 692 unnested these from
/// `NodeKind` — they were a host-side envelope over a wire that has never had
/// them (`WIRE_FORMAT.md` §3.2: "a host-side classification recovered on decode").
/// What the renderer, AiTools and the theme bridge actually wanted was the
/// classification, not the nesting, so it is derived here instead.
[<RequireQualifiedAccess>]
type NodeCategory =
    | Layout
    | Display
    | Input
    | Visualisation
    /// `Custom` / `ErrorBoundary` / `Switch` / `FragmentDecl` / `FragmentRef` /
    /// `Mount` — the cases that never had a behavioural category.
    | Structural

/// Kind-tag introspection over `NodeKind` — the canonical bare-string name of
/// a node's kind ("Heading", "Stack", "Metric", …). Lives in the base package
/// (alongside `NodeKind`) so every tier can name a kind without a downstream
/// dependency: `Fuaran.UI.Ops.Introspect.kindName` delegates here, the renderer's
/// fragment applier enforces `HoleDecl.Slot` kind-constraints with it, and the AI
/// tool surface reads it. The tag vocabulary is a contract — `HoleDecl.Slot`'s
/// `kindConstraint` string is matched against exactly these names.
///
/// **It is the KIND-CONSTRAINT vocabulary, not the wire discriminator** — a
/// separate vocabulary that coincides with `kind.$type` for every kind but one
/// (`DataGrid` → `"Grid"`, where the wire says `"DataGrid"`). Since Phase 2039 the
/// coincidence is by construction: `Kind.name` is the generated wire tag
/// (`Kind.wireTag`, read from `Generated.wireTag`) with that single documented
/// divergence, so a new `NodeKind` takes its wire tag as its constraint name in
/// the regeneration that admits it, and no second divergence can arise silently.
/// A caller that needs the wire token reads `Kind.wireTag` (or
/// `Fuaran.UI.Renderer.Relay.wireKindName`, the relay boundary's name for it per
/// the relay contract §1.4) rather than this. Moving `"Grid"` to match the wire
/// would be a BREAKING change to every published `kindConstraint`, which is why
/// the divergence is kept here rather than resolved.
/// RequireQualifiedAccess: `Kind` is a very generic module name whose bare
/// `name` would otherwise leak into scope on `open Fuaran.UI.Types`.
[<RequireQualifiedAccess>]
module Kind =
    /// The WIRE discriminator of a kind — `kind.$type`, exactly as the encoder
    /// writes it. Phase 2039: read from the generated `Generated.wireTag` (which
    /// takes a node, so the kind is carried in an otherwise empty envelope; only
    /// `Kind` is read), so no hand enumeration of the kinds remains here.
    let wireTag (kind: NodeKind<'Msg>) : string =
        Generated.wireTag
            { Id = ""
              Kind = kind
              Accessibility = None
              ExtraAttributes = None
              KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
              Fallback = None
              Motion = None
              State = None
              Style = None
              Tooltip = None
              Visible = None }

    /// The canonical kind-tag string of a node's kind. Total over `NodeKind`;
    /// `DataGrid` intentionally tags as `"Grid"`, which is NOT its wire name
    /// (`kind.$type` is `"DataGrid"`) — see the module note above. Every other
    /// kind's tag IS its wire discriminator, so this is `wireTag` with that one
    /// documented divergence (Phase 2039 — previously a 43-arm hand copy of the
    /// generated tag).
    let name (kind: NodeKind<'Msg>) : string =
        match kind with
        | NodeKind.DataGrid _ -> "Grid"
        | other -> wireTag other

    /// A category name as the vocabulary spells it, read as the host's category. The host's
    /// `Structural` is the vocabulary's `Meta`; the other four are spelt alike. `None` for a
    /// name the host does not have a case for.
    let private ofDeclaredName (name: string) : NodeCategory option =
        match name with
        | "Layout" -> Some NodeCategory.Layout
        | "Display" -> Some NodeCategory.Display
        | "Input" -> Some NodeCategory.Input
        | "Visualisation" -> Some NodeCategory.Visualisation
        | "Meta" -> Some NodeCategory.Structural
        | _ -> None

    /// Every kind's category by wire tag, read once from the table the vocabulary declares
    /// (each IDL kind's `category`, emitted as `Generated.kindCategories`).
    let private declaredCategories: Map<string, NodeCategory> =
        [ for KeyValue(name, tags) in Generated.kindCategories do
              match ofDeclaredName name with
              | Some category ->
                  for tag in tags do
                      yield tag, category
              | None -> () ]
        |> Map.ofList

    /// The behavioural category of a kind — derived, not stored (Phase 692).
    ///
    /// Phase 2664 — read from the vocabulary's declared table rather than from a hand match
    /// over every kind: the category is a constant per kind, the IDL declares it on every kind,
    /// and the generator emits it. A new kind therefore takes its category from the declaration
    /// that admits it. A declared name the host has no case for is refused here, naming the
    /// kind, and `GeneratedLayerTests` pins that every declared kind has exactly one category
    /// the host reads, so the refusal is reached in the gate rather than by a caller.
    let category (kind: NodeKind<'Msg>) : NodeCategory =
        let tag = wireTag kind

        match Map.tryFind tag declaredCategories with
        | Some category -> category
        | None ->
            invalidOp (
                sprintf
                    "kind %s has no category this host reads: the vocabulary declares none for it, or one outside Layout, Display, Input, Visualisation and Meta"
                    tag
            )

// ─── Behind reader (Phase 1812) ───────────────────────────────────────────

/// What a reader BEHIND the producer's profile shows for one decoded node
/// (WIRE_FORMAT §15.3 + the Phase 1812 `fallback`). A current reader never
/// constructs one — it decodes every kind and renders the tree — so this is the
/// one place the language names the degraded case in its own vocabulary.
///
/// `Rendered` carries a node this reader CAN render: the node itself when its
/// kind was known, or the author-declared `fallback` lifted out of a transport-only
/// `Unknown`'s preserved payload (through the ordinary policy-gated node decoder,
/// so the same admission rules a top-level node meets apply to it — no relaxed
/// mediation, no new escape hatch). `Placeholder` is the labelled degrade the
/// section has always specified — "needs `core@1.4`" when the artifact declared a
/// `requiredProfile`, else the unknown kind by name — reached only when no
/// fallback was authored or the authored one was itself unreadable.
///
/// Lives here rather than beside the renderers so that the client renderer, which
/// takes no dependency on `Fuaran.UI.Ops`, can render one; the decode side that
/// produces it is `Fuaran.UI.Ops.JsonDecode.BehindReader`.
[<RequireQualifiedAccess>]
type BehindView<'Msg> =
    | Rendered of Node<'Msg>
    | Placeholder of kind: string * requiredProfile: string option
