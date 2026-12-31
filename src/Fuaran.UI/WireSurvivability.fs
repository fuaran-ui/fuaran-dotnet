module Fuaran.UI.WireSurvivability

// ============================================================================
//  The wire-survivability boundary (Phase 378) — named in code.
//
//  `Binding.Computed`, typed accessors, and callbacks erase to the `"<closure>"`
//  sentinel on the wire (and non-enumerated `Binding.Static` payloads to
//  `"<opaque>"`) — invisible to op-stream replay, structural diffing, AiTools
//  introspection, and the TypeScript / Python hosts. The boundary between
//  wire-survivable and host-only constructs already EXISTS (`WIRE_FORMAT.md`
//  §4/§10 define the sentinels; `SlotCapability` (Phase 430) declares each
//  closure SLOT's posture) — but nothing NAMED it across the whole author-facing
//  vocabulary where authors and orchestrators look.
//
//  This module is that name: a whole-vocabulary verdict for every author-facing
//  DU case. It is the single authoritative classification the survivability
//  table in `WIRE_FORMAT.md`, the `AI_AUTHORING_GUIDE.md` boundary section, and
//  the `Fuaran.UI.Validator` `WireSurvivabilityCheck` are projections of, and
//  the `WireSurvivabilityCoverage` test asserts it covers every union case — a
//  new DU case cannot ship unclassified (the forward-coupling seam, mirroring
//  `SlotCapability`'s completeness test).
//
//  Verdict semantics:
//    Survivable — round-trips value-faithfully through the canonical JSON wire.
//    HostOnly   — the whole case erases to a sentinel; a decoded / diffed /
//                 introspected tree sees an inert placeholder (dead on decode).
//    Partial    — a survivable skeleton with a closure/opaque SUB-field that
//                 erases (the field's posture is in `SlotCapability`).
//
//  Pure data (FSharp.Core only, Fable-safe) — no reflection here; the coverage
//  test does the reflection.
// ============================================================================

[<RequireQualifiedAccess>]
type Survivability =
    | Survivable
    | HostOnly
    | Partial

/// One classified author-facing DU case.
type Classification =
    {
        /// DU-qualified case name, e.g. `"Binding.Computed"`, `"NodeKind.Custom"`.
        Case: string
        Verdict: Survivability
        /// For `HostOnly` / `Partial`: the wire-survivable construct an author
        /// should prefer. `None` when survivable, or a sanctioned host-only
        /// escape whose closure has no declarative twin (a host-composition seam).
        Alternative: string option
    }

let private sv case =
    { Case = case
      Verdict = Survivability.Survivable
      Alternative = None }

let private ho case alt =
    { Case = case
      Verdict = Survivability.HostOnly
      Alternative = alt }

let private pt case alt =
    { Case = case
      Verdict = Survivability.Partial
      Alternative = alt }

// The write-back-default hint shared by the omittable value-handler slots (the
// Phase 423/426/427 family — omit the closure and the renderer writes the change
// back to the control's own writable `Binding.State` / `Binding.Filter` slot).
let private writeBack =
    Some
        "omit the handler — the renderer's write-back default writes the change to the control's writable Binding.State / Binding.Filter(value, None) slot"

/// The whole-vocabulary classification. One row per author-facing DU case.
let all: Classification list =
    [
      // ── NodeKind (structural cases; Phase 692 — the four category wrappers
      // are gone, their kinds are the flat rows below) ─────────────────────
      sv "NodeKind.Custom" // structural: props (Map<string,JVal>) round-trip; the rendered body is a host registry reference
      sv "NodeKind.ErrorBoundary"
      sv "NodeKind.Switch"
      sv "NodeKind.FragmentDecl"
      sv "NodeKind.FragmentRef"
      pt "NodeKind.Mount" None // scopeId/inputs/channel/capabilities survive; OnBubble closure + guest interior are host composition (§4o)

      // ── Layout kinds ─────────────────────────────────────────────────────
      sv "NodeKind.Box"
      sv "NodeKind.SplitPanel"
      pt "NodeKind.Tabs" writeBack // OnSelect / OnSelectTag closures erase
      pt "NodeKind.Stepper" None // OnSelect closure erases; ActiveStep write-back unshipped — host wiring
      sv "NodeKind.SummaryList"
      pt "NodeKind.Disclosure" writeBack // OnToggle closure erases
      sv "NodeKind.Modal" // OnDismiss is an Action (wire-survivable), not a closure
      sv "NodeKind.ScrollArea"

      // ── Display kinds (pure presentation — all survivable) ───────────────
      sv "NodeKind.Heading"
      sv "NodeKind.Markdown"
      sv "NodeKind.Text"
      sv "NodeKind.Metric"
      sv "NodeKind.Badge"
      sv "NodeKind.Sparkline"
      sv "NodeKind.Callout"
      sv "NodeKind.Progress"
      sv "NodeKind.Skeleton"
      sv "NodeKind.Icon" // Phase 821 — four scalar fields, no closures
      sv "NodeKind.LabelValueRow"
      sv "NodeKind.Fact"
      sv "NodeKind.Link"
      sv "NodeKind.Image"
      sv "NodeKind.Media" // Phase 1076 — scalars + Bindings, no closure slot
      sv "NodeKind.Embed" // Phase 1111 — two Bindings + two closed enums, no closure slot
      sv "NodeKind.List"
      // Phase 1120 — PARTIAL, and the alternative is not the write-back hint the
      // handler-bearing kinds carry. `OnSelect` erases like every closure, but a
      // decoded tree does not lose its selection behaviour with it: the renderer
      // writes `selectionStateKey` on its own account, so a document that names
      // the key keeps a working, selectable, keyboard-navigable tree after a
      // round trip and only a host-side side-effect is lost. The rows, the
      // hierarchy and both State keys are plain data and survive whole.
      pt "NodeKind.Tree" (Some "name selectionStateKey — the renderer writes the selected row id there with no handler")
      sv "NodeKind.Toast"
      sv "NodeKind.CodeBlock"
      sv "NodeKind.Math"
      sv "NodeKind.Drawing" // closed/typed Shape DU; geometry static, colours are survivable Bindings (Phase 524), Manipulation (Phase 3076) and Handles (Phase 3077) are pure wire-survivable data with zero closures
      sv "NodeKind.Divider" // Phase 3159 — optional TextSource label + Orientation enum, zero closures

      // ── Input kinds ──────────────────────────────────────────────────────
      sv "NodeKind.Form" // OnSubmit is an Action (wire-survivable)
      sv "NodeKind.Filters"
      sv "NodeKind.Button" // OnClick is an Action (wire-survivable)
      pt "NodeKind.Toggle" writeBack // OnChange closure erases; value writes back to State/Filter
      pt "NodeKind.FileUpload" None // OnSelect closure carries a non-scalar payload — host wiring
      pt "NodeKind.Select" writeBack // OnChange / OnChangeMulti closures erase

      // ── FormFieldKind (value survives; the onChange closure erases) ──
      pt "FormFieldKind.Text" writeBack
      pt "FormFieldKind.Number" writeBack
      pt "FormFieldKind.Checkbox" writeBack
      // Phase 766 — the switch affordance; identical survivability to Checkbox
      // (the bool value survives, the onChange closure erases).
      pt "FormFieldKind.Toggle" writeBack
      pt "FormFieldKind.Choice" writeBack
      pt "FormFieldKind.TextArea" writeBack
      pt "FormFieldKind.RangedNumber" writeBack
      pt "FormFieldKind.SegmentedChoice" writeBack
      // Phase 1113 — the typeahead control. The option source and the
      // free-text admission survive; the onChange closure erases, as everywhere.
      pt "FormFieldKind.Combobox" writeBack
      pt "FormFieldKind.DateTime" writeBack
      pt "FormFieldKind.DateTimeRange" writeBack // Phase 725 — the pair survives; the onChange closure erases
      // Phase 1130 — the scale, the granularity and the value all survive; the
      // onChange closure erases, as everywhere.
      pt "FormFieldKind.Rating" writeBack
      pt "FormFieldKind.Color" writeBack
      // Phase 1121 — the token list, the free-text declaration and the
      // suggestion source all survive; the onChange closure erases, as
      // everywhere. Note what survives is the ORDERED list: the write-back
      // default rewrites the whole slot on every add and remove, so a decoded
      // token field keeps the reader's own order with no host code at all.
      pt "FormFieldKind.Tokens" writeBack
      // Phase 2755 — the knots, the method and both scales survive; the
      // onChange closure erases, as everywhere.
      pt "FormFieldKind.Curve" writeBack

      // 0.2.0 filters-unification: chips carry FormFieldKind controls — the
      // FormFieldKind rows above cover them; Range is the absorbed range chip.
      pt "FormFieldKind.Range" writeBack
      // Phase 3180 (D81) — bounds, step, unit and numeric value survive; onChange erases.
      pt "FormFieldKind.Slider" writeBack

      // ── Visualisation kinds ──────────────────────────────────────────────
      pt
          "NodeKind.DataGrid"
          (Some
              "use Column.Field + CellFormat instead of a closure Value; RowKeyField instead of RowKey; the click write-back default for OnRowClick")
      pt "NodeKind.Chart" None // OnPointClick selection host-only
      pt "NodeKind.Map" None // OnMarkerClick host-only

      // ── CellKindErased (grid cells) ──────────────────────────────────────
      sv "CellKindErased.Text"
      sv "CellKindErased.Numeric"
      sv "CellKindErased.Date"
      ho "CellKindErased.Editable" (Some "Column.Field + CellFormat for display; interactive edit needs host wiring")
      ho "CellKindErased.Checkbox" None
      pt "CellKindErased.Button" None // label survives; onClick closure erases
      pt "CellKindErased.ButtonGroup" None // labels survive; per-entry onClick closures erase
      ho "CellKindErased.Link" (Some "Column.Field projecting the href row property + a Text cell")
      // Phase 750 — `Pill` finally HAS a declarative twin. Until now its
      // `Alternative` was honestly `None`: both its fields are closures, so the whole
      // case erased and no wire construct said the same thing. `TonedPill` does.
      ho "CellKindErased.Pill" (Some "CellKindErased.TonedPill (field + value→tone map, fully wire-expressible)")
      sv "CellKindErased.TonedPill"
      ho "CellKindErased.Progress" None
      ho "CellKindErased.Custom" None // last-resort host escape

      // ── CellFormat ───────────────────────────────────────────────────────
      sv "CellFormat.None"
      sv "CellFormat.Number"
      sv "CellFormat.Currency"
      sv "CellFormat.Percent"
      sv "CellFormat.SignificantDigits"
      sv "CellFormat.DateTime"
      sv "CellFormat.Duration" // Phase 819 — unit + style enums, fully declarative
      sv "CellFormat.RelativeTime" // Phase 819 — the cell-vocabulary parity case
      ho "CellFormat.Custom" (Some "one of the eight typed CellFormat cases — they are the declarative set")

      // ── Binding ──────────────────────────────────────────────────────────
      pt
          "Binding.Static"
          (Some
              "a language-enumerated slot payload round-trips; a non-enumerated value (host records, obj-seq grid/chart sources) erases to \"<opaque>\" — prefer a typed slot, Binding.State / Binding.Filter, or Binding.Transform")
      pt "Binding.Query" None // the dependency edge (name/dependsOn) survives; the accessor decodes to an identity projection
      sv "Binding.Filter"
      pt "Binding.Selection" None // nodeId survives; the accessor decodes to an identity projection
      sv "Binding.State"
      // Phase 765 — there are no wire fields to lose (`{"$type":"Now"}` is the
      // whole form); only the accessor closure erases, exactly as Query's and
      // Selection's do. The VALUE is host-furnished at resolve time by design,
      // not something the wire was supposed to carry.
      pt "Binding.Now" None
      // Fuaran-UI Phase 1534 — the alternative now NAMES `Binding.Expr`, and
      // that is the point of minting it. The remedy used to send an author
      // deriving a SCALAR (`a && b`, `first + " " + last`, `price * qty`, "is it
      // empty?") to `Binding.Transform`, which needs a source, a pipeline and a
      // 1×1 projection to say what one expression says — so the honest reading
      // of the old text was "there is no declarative spelling of this; here is
      // the nearest detour". `Expr` is the spelling. `Transform` keeps its place
      // in the list for the derivation that genuinely has rows.
      ho
          "Binding.Computed"
          (Some
              "Binding.Expr for scalar logic over bound values (AND/OR/NOT, concat, arithmetic, null tests, membership); Binding.State / Binding.Filter(for, None) reactive values; Binding.Transform for row derivation; Binding.Format for formatting")
      sv "Binding.I18n"
      // Fuaran-UI Phase 1538 — still PARTIAL, but for a much smaller reason than
      // before, and the alternative names what actually closes the gap rather
      // than the nearest neighbour. The three closure slots now have declared
      // twins on the wire: `format` / `parse` restore to the identity (so a
      // decoded buffer round-trips its value instead of emptying the field),
      // `codec` declares a locale-free edit-buffer codec, and `commitTo` names
      // the State key the flush writes. What is still host-only, and what keeps
      // the grade at `pt`, is an ARBITRARY format or parse function and an
      // arbitrary commit effect — a host closure still wins over the declaration
      // when the tree was built in process, and none of it crosses the wire.
      pt
          "Binding.Local"
          (Some
              "`codec` (a locale-free edit-buffer codec) and `commitTo` (the State key the flush writes) are the declarative twins of the format/parse/onCommit closures; a decoded Local without them uses the identity codec and commits nowhere")
      sv "Binding.Format"
      sv "Binding.Transform" // serialised as data via Fuaran.Core codecs — no closure on the wire
      // Fuaran-UI Phase 1534 — the expression and its params are data through
      // Fuaran.Core's own `ColExpr` codec; nothing about the case is a closure,
      // so there is nothing for the wire to lose. Survivable for the same reason
      // `Transform` is, and it is `Computed`'s declarative replacement.
      sv "Binding.Expr"
      sv "Binding.Invoke"

      // ── Action ───────────────────────────────────────────────────────────
      ho
          "Action.Dispatch"
          (Some
              "the substrate actions — Action.SetState / Action.Call / Action.Notify / Action.Navigate / Action.AiTool")
      pt "Action.Call" (Some "Action.Call with into: IntoState / IntoQuery is the declarative result target") // onResult closure erases
      sv "Action.Notify"
      sv "Action.Navigate"
      sv "Action.SetState"
      sv "Action.AiTool"
      sv "Action.Chain"
      sv "Action.CommitLocal"
      sv "Action.WriteToClipboard"
      sv "Action.Print" // Phase 1124 — payload-free: {"$type":"Print"} is the whole encoding, so nothing can be lost
      // Phase 1537 — survivable, but only as far as its own members: a `Confirm`
      // whose continuation is a `Dispatch` is host-only THERE, and the
      // continuation's own row is what says so. The classification is per case,
      // and a recursive case cannot be more survivable than what it carries.
      sv "Action.Confirm"
      sv "Action.Focus"
      // Phase 2107 — survivable as far as their members, on the `Confirm` rule:
      // the condition is a wire `Binding`, the arms are actions with rows of their own.
      sv "Action.Choose"
      sv "Action.Require"
      pt "Action.ReadFileBody" None // fileRef.Id + encoding survive; the blob + onRead continuation are host-side
      sv "Action.Invoke"

      // ── TextSource ───────────────────────────────────────────────────────
      sv "TextSource.Literal"
      sv "TextSource.Bound"
      sv "TextSource.I18n" ]

/// Lookup by DU-qualified case name.
let byCase: Map<string, Classification> =
    all |> List.map (fun c -> c.Case, c) |> Map.ofList

/// The host-only + partial cases an author should be steered away from in
/// orchestrated contexts (everything with a recoverable alternative).
///
/// Phase 2100 — a non-survivable case with NO alternative (a sanctioned
/// host-only escape, e.g. `Action.ReadFileBody`) is not steerable: there is
/// nothing to steer the author toward. It was included until this phase,
/// against this doc.
let steerable: Classification list =
    all
    |> List.filter (fun c -> c.Verdict <> Survivability.Survivable && Option.isSome c.Alternative)
