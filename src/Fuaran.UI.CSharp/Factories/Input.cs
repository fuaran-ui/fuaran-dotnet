using System.Collections.Generic;
using System.Linq;
using FsFactory = global::Fuaran.UI.Fuaran;
using FsTypes = Fuaran.UI.Types;
using FsGen = Fuaran.UI.Generated;
using FsAction = Fuaran.UI.Generated.Action<object>;

namespace Fuaran.UI.CSharp;

// Phase 305 — the Input kinds (Button ships in the foundation). Change/submit
// handlers are opaque to the wire (§4), so they default to no-ops; the bound
// state (field values, select value) is what rides the wire.
//
// SPEC-CONSTRUCTION-TRIPWIRE — the `new FsGen.<X>(…)` calls below are positional on
// purpose. An additive spec slot lands here as CS7036, at the one site that decides
// whether the veneer exposes it or passes the F# default; that is the mechanism, not
// churn. See src/Fuaran.UI.Tests/SpecConstructionTests.fs ("The C# authoring veneer").
public static partial class Fuaran
{
    // Generated SelectSpec.Value is a `Binding<string>` (the old
    // `Binding<string option>` double option flattened): "no selection" is
    // `Static None`, a selection is `Static (Some v)`. Since Phase 1962 the slot
    // is OPTIONAL in the record — present on a single-select, absent on a
    // multi-select — and the binding below reaches it through F#'s implicit
    // `T -> FSharpOption<T>` conversion, so `Select` always carries one and
    // `MultiSelect` (via `multiSelect`) never does.
    //
    // Phase 1646 — the slot takes a BINDING now, not a bare string. It always
    // was one on the wire; the veneer narrowed it to a literal, and that
    // narrowing is what made a state-bound `<Select>` unauthorable from the VB
    // dialect while `<Disclosure>` and the grid had been given the `$state.<key>`
    // spelling. A null still means "no selection" and produces the same
    // `Static None` every earlier release wrote, so a caller that set nothing,
    // or set a plain string (which converts implicitly), emits unchanged bytes.
    internal static global::Fuaran.UI.Generated.Binding<string> OptStrValue(Binding<string>? selected) =>
        selected?.Inner
        ?? global::Fuaran.UI.Generated.Binding<string>.NewStatic(
            Microsoft.FSharp.Core.FSharpOption<string>.None);

    // F# `string option` projects to C# as the nullable-annotated `FSharpOption<string>?`
    // (F# 10 nullness); the no-op handler carries the matching annotation so the
    // smart-ctor call sites stay CS8620-clean.
    internal static Microsoft.FSharp.Core.FSharpFunc<Microsoft.FSharp.Core.FSharpOption<string>?, FsAction> NoOptStrHandler() =>
        Fs.Func<Microsoft.FSharp.Core.FSharpOption<string>?, FsAction>(_ => NoAction);

    internal static global::Fuaran.UI.Generated.Binding<Microsoft.FSharp.Collections.FSharpList<FsGen.SelectOption>> OptionSource(
        IEnumerable<(string Value, string Label)>? options) =>
        global::Fuaran.UI.Generated.Binding<Microsoft.FSharp.Collections.FSharpList<FsGen.SelectOption>>.NewStatic(
            Microsoft.FSharp.Core.FSharpOption<Microsoft.FSharp.Collections.FSharpList<FsGen.SelectOption>>.Some(
                Fs.List((options ?? Enumerable.Empty<(string, string)>())
                    // Generated SelectOption declares (Label, Value); Label is a TextSource
                    // (Phase 2811) and this facade writes the literal form.
                    .Select(o => new FsGen.SelectOption(FsGen.TextSource.NewLiteral(o.Label), o.Value)))));

    // FormFieldKind.Choice's value slot is a wire-value binding (Phase 2177 — every
    // field kind carries `Binding<JVal> option`): no selection is an absent binding,
    // not a binding of None.
    internal static Microsoft.FSharp.Core.FSharpOption<global::Fuaran.UI.Generated.Binding<global::Fuaran.Core.JVal>> ChoiceValue(
        string? selected) =>
        selected is null
            ? Microsoft.FSharp.Core.FSharpOption<global::Fuaran.UI.Generated.Binding<global::Fuaran.Core.JVal>>.None
            : FieldValue(global::Fuaran.Core.JVal.NewJStr(selected));

    // Phase 2177 — a FormFieldKind value slot is `Binding<JVal> option`: the payload is
    // the value in its wire spelling (FsTypes.FieldValue's codecs).
    internal static Microsoft.FSharp.Core.FSharpOption<global::Fuaran.UI.Generated.Binding<global::Fuaran.Core.JVal>> FieldValue(
        global::Fuaran.Core.JVal value) =>
        Fs.Some(global::Fuaran.UI.Generated.Binding<global::Fuaran.Core.JVal>.NewStatic(Fs.Some(value)));

    // Phase 2177 — every FormFieldKind carries ONE handler shape, `onChange: JVal -> Action`.
    internal static Microsoft.FSharp.Core.FSharpFunc<global::Fuaran.Core.JVal, FsAction> NoFieldHandler() =>
        Fs.Func<global::Fuaran.Core.JVal, FsAction>(_ => NoAction);

    // Phase 2177 — a filter chip's value slot is its own filter key, payload absent.
    internal static Microsoft.FSharp.Core.FSharpOption<global::Fuaran.UI.Generated.Binding<global::Fuaran.Core.JVal>> OwnFilter(
        string name) =>
        Fs.Some(global::Fuaran.UI.Generated.Binding<global::Fuaran.Core.JVal>.NewFilter(
            name,
            Microsoft.FSharp.Core.FSharpOption<global::Fuaran.Core.JVal>.None));

    /// <summary>A form — an ordered list of fields plus a submit action.
    /// <c>OnSubmit</c> takes a wire-representable <see cref="FuaranAction"/>
    /// (Phase 1153) — unset raises nothing.</summary>
    public static FuaranNode Form(FormOptions options) =>
        new(FsFactory.form<object>(
            options.Id,
            // Generated FormSpec ctor is Generated.fs declaration order (Fields,
            // OnSubmit, SubmitLabel, Disabled).
            new FsGen.FormSpec<object>(
                Fs.List((options.Fields ?? Enumerable.Empty<FormField>()).Select(f => f.Inner)),
                (options.OnSubmit ?? FuaranAction.Empty).Inner,
                options.SubmitLabel.Inner,
                Fs.None<global::Fuaran.UI.Generated.Binding<bool>>())));

    /// <summary>A standalone boolean toggle outside a form (default appearance: <see cref="ToggleAppearance.Switch"/>).</summary>
    public static FuaranNode Toggle(ToggleOptions options) =>
        new(FsFactory.toggle<object>(
            options.Id,
            // Generated ToggleSpec ctor is Generated.fs declaration order (Label,
            // Value, OnChange, Disabled, Appearance, Affordance).
            new FsGen.ToggleSpec<object>(
                options.Label.Inner,
                options.Value?.Inner
                    ?? global::Fuaran.UI.Generated.Binding<bool>.NewStatic(
                        Microsoft.FSharp.Core.FSharpOption<bool>.Some(false)),
                Fs.None<Microsoft.FSharp.Core.FSharpFunc<bool, FsAction>>(),
                options.Disabled is { } d
                    ? Fs.Some(d.Inner)
                    : Fs.None<global::Fuaran.UI.Generated.Binding<bool>>(),
                EnumMap.ToFs(options.Appearance),
                Fs.None<FsGen.Affordance>())));

    /// <summary>A standalone checkbox outside a form (<see cref="ToggleAppearance.Checkbox"/>).</summary>
    public static FuaranNode Checkbox(ToggleOptions options) =>
        Toggle(options with { Appearance = ToggleAppearance.Checkbox });

    /// <summary>A single-select dropdown.</summary>
    public static FuaranNode Select(SelectOptions options) =>
        new(FsFactory.select<object>(
            options.Id,
            // Generated SelectSpec ctor is Generated.fs declaration order (Label,
            // OnChange, OnChangeMulti, Source, Value, Placeholder, Disabled, Multiple,
            // Values); Multiple is a plain `bool` (Phase 2413: omit-at-default, single-select = false).
            new FsGen.SelectSpec<object>(
                options.Label.Inner,
                Fs.Some(NoOptStrHandler()),
                Fs.None<Microsoft.FSharp.Core.FSharpFunc<Microsoft.FSharp.Collections.FSharpList<string>, FsAction>>(),
                OptionSource(options.Options),
                OptStrValue(options.Value),
                options.Placeholder is { } p ? Fs.Some(p.Inner) : Fs.None<FsGen.TextSource>(),
                Fs.None<global::Fuaran.UI.Generated.Binding<bool>>(),
                false,
                Fs.None<global::Fuaran.UI.Generated.Binding<Microsoft.FSharp.Collections.FSharpList<string>>>(),
                Fs.None<FsGen.Affordance>(),
                // Phase 2571 — the option groups, in authored order (empty: one flat list).
                Fs.List((options.Groups ?? Enumerable.Empty<(string Label, IEnumerable<string> Values)>())
                    .Select(g => new FsGen.SelectOptionGroup(g.Label, Fs.List(g.Values ?? Enumerable.Empty<string>())))))));

    /// <summary>A multi-select (<c>&lt;select multiple&gt;</c>).</summary>
    public static FuaranNode MultiSelect(MultiSelectOptions options) =>
        new(FsFactory.multiSelect<object>(
            options.Id,
            options.Label.Inner,
            OptionSource(options.Options),
            global::Fuaran.UI.Generated.Binding<Microsoft.FSharp.Collections.FSharpList<string>>.NewStatic(
                Fs.Some(Fs.List(options.Values ?? Enumerable.Empty<string>()))),
            NoHandler<Microsoft.FSharp.Collections.FSharpList<string>>()));

    /// <summary>A filter strip.</summary>
    public static FuaranNode Filters(FiltersOptions options) =>
        new(FsFactory.filters<object>(
            options.Id,
            Fs.List((options.Filters ?? Enumerable.Empty<Filter>()).Select(f => f.Inner))));

    /// <summary>A file-upload control.</summary>
    public static FuaranNode FileUpload(FileUploadOptions options) =>
        new(FsFactory.fileUpload<object>(
            options.Id,
            // Generated FileUploadSpec ctor is Generated.fs declaration order (Accept,
            // Label, Multiple, OnSelect, Disabled, AcceptPaste, DropTarget, Capture,
            // Destination, MaxBytes, MaxFiles);
            // OnSelect is optional now and FileSelection lives in HostPrelude — the
            // facade keeps its no-op handler (Some-wrapped) so the wire shape is
            // unchanged.
            new FsGen.FileUploadSpec<object>(
                Fs.List(options.Accept ?? Enumerable.Empty<string>()),
                options.Label.Inner,
                options.Multiple,
                Fs.Some(
                    Fs.Func<Microsoft.FSharp.Collections.FSharpList<global::Fuaran.UI.HostPrelude.FileSelection>, FsAction>(
                        _ => NoAction)),
                Fs.None<global::Fuaran.UI.Generated.Binding<bool>>(),
                // Phase 1115 — both default false, so the shortest C# call is the
                // plain picker and each gesture is asked for by name.
                options.AcceptPaste,
                options.DropTarget,
                // Phase 1116 — absent by default, which is the plain picker and
                // the wire identity; a device is asked for by name.
                options.Capture is { } capture
                    ? Fs.Some(capture.ToFs())
                    : Fs.None<global::Fuaran.UI.Generated.CaptureSource>(),
                // Phase 1117 — absent by default: the shortest C# call is the
                // client-only upload, and a destination is asked for by name.
                options.Destination is { } destination
                    ? Fs.Some(destination)
                    : Fs.None<string>(),
                // Phase 1548 — both ceilings absent by default: the shortest C#
                // call declares no limit, which is the wire identity, and each
                // ceiling is asked for by name.
                options.MaxBytes is { } maxBytes ? Fs.Some(maxBytes) : Fs.None<int>(),
                options.MaxFiles is { } maxFiles ? Fs.Some(maxFiles) : Fs.None<int>())));
}

/// <summary>A form field — build with the static factories (<see cref="Text"/> / <see cref="Number"/> / …).</summary>
public sealed class FormField
{
    internal FsGen.FormField<object> Inner { get; }

    private FormField(FsGen.FormField<object> inner) => Inner = inner;

    private static FormField Make(string id, Text label, FsGen.FormFieldKind<object> kind, bool required, Text? help, FieldRule? rule = null) =>
        // Generated FormField declares (Id, Kind, Label, Required, Help, Rule) — ctor is
        // declaration order. Phase 864 added the Rule slot and recorded that no §11
        // step-6 gate binds a spec-record FIELD (Coverage.cs reflects NodeKind cases; the
        // VB analyzer pins Vocabulary.Kinds), so the veneer passed None and nothing was
        // red. Phase 873 is the follow-up that ruling named: a rule is DATA, so unlike
        // the field handlers beside it, it survives this veneer intact.
        new(new FsGen.FormField<object>(
            id,
            kind,
            label.Inner,
            required,
            help is { } h ? Fs.Some(h.Inner) : Fs.None<FsGen.TextSource>(),
            rule is { } r ? Fs.Some(r.Inner) : Fs.None<FsGen.FieldRule>(),
            Fs.None<FsGen.Affordance>(),
            Fs.None<FsGen.Binding<bool>>()));

    /// <summary>Return a copy of this field with a reactive <c>disabled</c> binding (Phase 3364, D108).</summary>
    public FormField WithDisabled(Binding<bool> disabled)
    {
        System.ArgumentNullException.ThrowIfNull(disabled);
        return new(new FsGen.FormField<object>(
            Inner.Id,
            Inner.Kind,
            Inner.Label,
            Inner.Required,
            Inner.Help,
            Inner.Rule,
            Inner.Affordance,
            Fs.Some(disabled.Inner)));
    }

    /// <summary>A text field. <paramref name="rule"/> declares a constraint the host
    /// must enforce at submit (Phase 864).</summary>
    public static FormField Text(string id, Text label, string initial = "", bool required = false, Text? help = null, FieldRule? rule = null) =>
        Make(id, label, FsGen.FormFieldKind<object>.NewText(Fuaran.FieldValue(global::Fuaran.Core.JVal.NewJStr(initial)), Fs.Some(Fuaran.NoFieldHandler())), required, help, rule);

    /// <summary>A number field. A numeric RANGE is <c>RangedNumber</c>'s
    /// job, not <paramref name="rule"/>'s — the rule vocabulary deliberately does not
    /// restate a bound that already had a spelling (FUARAN101 refuses one that does).</summary>
    public static FormField Number(string id, Text label, double initial = 0.0, bool required = false, Text? help = null, FieldRule? rule = null) =>
        Make(id, label, FsGen.FormFieldKind<object>.NewNumber(Fuaran.FieldValue(FsTypes.FieldValue.encodeNumber(initial)), Fs.Some(Fuaran.NoFieldHandler())), required, help, rule);

    /// <summary>A checkbox field.</summary>
    public static FormField Checkbox(string id, Text label, bool initial = false, bool required = false, Text? help = null, FieldRule? rule = null) =>
        Make(id, label, FsGen.FormFieldKind<object>.NewCheckbox(Fuaran.FieldValue(global::Fuaran.Core.JVal.NewJBool(initial)), Fs.Some(Fuaran.NoFieldHandler())), required, help, rule);

    /// <summary>A multi-line text-area field.</summary>
    public static FormField TextArea(string id, Text label, int rows = 4, string initial = "", bool required = false, Text? help = null, FieldRule? rule = null) =>
        Make(id, label, FsGen.FormFieldKind<object>.NewTextArea(Fuaran.FieldValue(global::Fuaran.Core.JVal.NewJStr(initial)), Fs.Some(Fuaran.NoFieldHandler()), rows), required, help, rule);

    /// <summary>A single-choice (dropdown) field.</summary>
    public static FormField Choice(string id, Text label, string? selected, IEnumerable<(string Value, string Label)> options, bool required = false, Text? help = null, FieldRule? rule = null) =>
        Make(
            id,
            label,
            FsGen.FormFieldKind<object>.NewChoice(
                Fuaran.OptionSource(options),
                Fuaran.ChoiceValue(selected),
                Fs.Some(Fuaran.NoFieldHandler())),
            required,
            help,
            rule);

    /// <summary>A typeahead / autocomplete field (Phase 1113) — the searchable form of
    /// <see cref="Choice"/>. Reach for it when the option set is large, searchable or
    /// arrives asynchronously, or when a value outside the list is admissible; reach for
    /// <see cref="Choice"/> for a bounded known set the reader can scan.
    /// <paramref name="allowFreeText"/> defaults to <c>false</c> — the constrained form —
    /// so the shortest call is the one that admits only the listed values.</summary>
    public static FormField Combobox(string id, Text label, string? selected, IEnumerable<(string Value, string Label)> options, bool allowFreeText = false, bool required = false, Text? help = null, FieldRule? rule = null) =>
        Make(
            id,
            label,
            FsGen.FormFieldKind<object>.NewCombobox(
                allowFreeText,
                Fs.Some(Fuaran.NoFieldHandler()),
                Fuaran.OptionSource(options),
                Fuaran.ChoiceValue(selected)),
            required,
            help,
            rule);

    /// <summary>A rating field (Phase 1130) — a subjective score on a small ordinal
    /// scale. Reach for it when the number is a judgement a person GIVES; reach for
    /// <c>RangedNumber</c> when it is a quantity they REPORT.
    /// <paramref name="max"/> defaults to 5, the conventional scale.
    /// <paramref name="allowHalf"/> admits half positions on ENTRY — the value is a
    /// <c>double</c> either way, because a displayed rating is routinely an average.</summary>
    public static FormField Rating(string id, Text label, double initial = 0.0, int max = 5, bool allowHalf = false, bool required = false, Text? help = null, FieldRule? rule = null) =>
        Make(
            id,
            label,
            FsGen.FormFieldKind<object>.NewRating(
                allowHalf,
                max,
                Fs.Some(Fuaran.NoFieldHandler()),
                Fuaran.FieldValue(FsTypes.FieldValue.encodeNumber(initial))),
            required,
            help,
            rule);

    /// <summary>A colour field (Phase 1130) — the platform's own colour picker. The
    /// value is the canonical <c>#rrggbb</c> hex form, which is the one shape a native
    /// colour input can hold; anything else is refused by the decoder and by the
    /// server-side submission floor rather than quietly narrowed.</summary>
    public static FormField Color(string id, Text label, string initial = "#000000", bool required = false, Text? help = null, FieldRule? rule = null) =>
        Make(
            id,
            label,
            FsGen.FormFieldKind<object>.NewColor(
                Fs.Some(Fuaran.NoFieldHandler()),
                Fuaran.FieldValue(global::Fuaran.Core.JVal.NewJStr(initial))),
            required,
            help,
            rule);

    /// <summary>A token field (Phase 1121) — several values accumulated as removable
    /// chips, over a suggestion set that may be open, searchable, asynchronous, or
    /// absent entirely. Recipients, labels, skills.
    /// <para>Which of the three to reach for: a closed set small enough to scan is a
    /// multi-<c>Select</c>; ONE value from a searchable set is <see cref="Combobox"/>;
    /// SEVERAL is this. A combobox per item is not a smaller version of this control.</para>
    /// <para><paramref name="allowFreeText"/> defaults to <c>true</c> here — the OPPOSITE
    /// of <see cref="Combobox"/>, and deliberately: a combobox always has an option set,
    /// so constrained is its resting state, while a token box with nothing to suggest is
    /// the commonest shape rather than a degenerate one. Passing <c>false</c> with no
    /// suggestions at all is refused by the decoder: the field could admit nothing.</para></summary>
    public static FormField Tokens(string id, Text label, IEnumerable<string>? initial = null, IEnumerable<(string Value, string Label)>? suggestions = null, bool allowFreeText = true, bool required = false, Text? help = null, FieldRule? rule = null) =>
        Make(
            id,
            label,
            FsGen.FormFieldKind<object>.NewTokens(
                allowFreeText,
                Fs.Some(Fuaran.NoFieldHandler()),
                // `null` suggestions is an ABSENT source, not an empty one — the two are
                // different facts on the wire and the renderer emits combobox ARIA only
                // for the first.
                suggestions is null
                    ? Microsoft.FSharp.Core.FSharpOption<global::Fuaran.UI.Generated.Binding<Microsoft.FSharp.Collections.FSharpList<FsGen.SelectOption>>>.None
                    : Fs.Some(Fuaran.OptionSource(suggestions)),
                Fuaran.FieldValue(FsTypes.FieldValue.encodeTokens(Fs.List(initial ?? Enumerable.Empty<string>())))),
            required,
            help,
            rule);

    /// <summary>A single-thumb continuous or stepped slider over required finite bounds (<c>min &lt; max</c>; Phase 3180, D81).</summary>
    public static FormField Slider(
        string id,
        Text label,
        double min,
        double max,
        double initial = 0.0,
        double? step = null,
        string? unit = null,
        bool required = false,
        Text? help = null,
        FieldRule? rule = null) =>
        Make(
            id,
            label,
            FsGen.FormFieldKind<object>.NewSlider(
                max,
                min,
                Fs.Some(Fuaran.NoFieldHandler()),
                Fs.OfNullable(step),
                Fs.OptStr(unit),
                Fuaran.FieldValue(FsTypes.FieldValue.encodeNumber(initial))),
            required,
            help,
            rule);
}

/// <summary>A filter chip — build with the static factories.</summary>
public sealed class Filter
{
    internal FsGen.FilterSpec<object> Inner { get; }

    private Filter(FsGen.FilterSpec<object> inner) => Inner = inner;

    // 0.2.0 filters-unification: a chip's control is an ordinary FormFieldKind
    // auto-bound to its own filter key (Binding.Filter(name, None)); the
    // declarative shape carries no handler — the renderer's write-back default
    // writes $filters.<name>. Mirror of the F# FilterField module.
    // Generated FilterSpec declares (Kind, Label, Name) — ctor is declaration order —
    // and the old `Field` slot is renamed `Kind`.

    /// <summary>Return a copy of this filter chip with a reactive <c>disabled</c> binding (Phase 3364, D108).</summary>
    public Filter WithDisabled(Binding<bool> disabled)
    {
        System.ArgumentNullException.ThrowIfNull(disabled);
        return new(new FsGen.FilterSpec<object>(
            Inner.Kind,
            Inner.Label,
            Inner.Name,
            Fs.Some(disabled.Inner)));
    }

    /// <summary>A free-text filter chip bound to its own filter key.</summary>
    public static Filter Text(string name, Text label) =>
        new(new FsGen.FilterSpec<object>(
            FsGen.FormFieldKind<object>.NewText(
                Fuaran.OwnFilter(name),
                null),
            label.Inner,
            name,
            Fs.None<FsGen.Binding<bool>>()));

    /// <summary>A typeahead filter chip bound to its own filter key (Phase 1113) — the
    /// searchable form of <c>Choice</c>.</summary>
    public static Filter Combobox(string name, Text label, IEnumerable<(string Value, string Label)> options, bool allowFreeText = false) =>
        new(new FsGen.FilterSpec<object>(
            FsGen.FormFieldKind<object>.NewCombobox(
                allowFreeText,
                null,
                Fuaran.OptionSource(options),
                Fuaran.OwnFilter(name)),
            label.Inner,
            name,
            Fs.None<FsGen.Binding<bool>>()));

    /// <summary>A rating filter chip bound to its own filter key (Phase 1130).</summary>
    public static Filter Rating(string name, Text label, int max = 5, bool allowHalf = false) =>
        new(new FsGen.FilterSpec<object>(
            FsGen.FormFieldKind<object>.NewRating(
                allowHalf,
                max,
                null,
                Fuaran.OwnFilter(name)),
            label.Inner,
            name,
            Fs.None<FsGen.Binding<bool>>()));

    /// <summary>A token filter chip bound to its own filter key (Phase 1121) — one
    /// filter key carries the whole multi-token selection, which is what makes
    /// "anything carrying any of these labels" a single declarative filter.</summary>
    public static Filter Tokens(string name, Text label, IEnumerable<(string Value, string Label)>? suggestions = null, bool allowFreeText = true) =>
        new(new FsGen.FilterSpec<object>(
            FsGen.FormFieldKind<object>.NewTokens(
                allowFreeText,
                null,
                suggestions is null
                    ? Microsoft.FSharp.Core.FSharpOption<global::Fuaran.UI.Generated.Binding<Microsoft.FSharp.Collections.FSharpList<FsGen.SelectOption>>>.None
                    : Fs.Some(Fuaran.OptionSource(suggestions)),
                Fuaran.OwnFilter(name)),
            label.Inner,
            name,
            Fs.None<FsGen.Binding<bool>>()));

    /// <summary>A colour filter chip bound to its own filter key (Phase 1130).</summary>
    public static Filter Color(string name, Text label) =>
        new(new FsGen.FilterSpec<object>(
            FsGen.FormFieldKind<object>.NewColor(
                null,
                Fuaran.OwnFilter(name)),
            label.Inner,
            name,
            Fs.None<FsGen.Binding<bool>>()));

    /// <summary>A choice filter chip bound to its own filter key.</summary>
    public static Filter Choice(string name, Text label, IEnumerable<(string Value, string Label)> options) =>
        new(new FsGen.FilterSpec<object>(
            FsGen.FormFieldKind<object>.NewChoice(
                Fuaran.OptionSource(options),
                // The Choice value slot is `Binding<string> option` now (double-option flattened).
                Fuaran.OwnFilter(name),
                null),
            label.Inner,
            name,
            Fs.None<FsGen.Binding<bool>>()));

    /// <summary>A single-thumb continuous or stepped slider filter chip bound to its own filter key (Phase 3180, D81).</summary>
    public static Filter Slider(string name, Text label, double min, double max, double? step = null, string? unit = null) =>
        new(new FsGen.FilterSpec<object>(
            FsGen.FormFieldKind<object>.NewSlider(
                max,
                min,
                null,
                Fs.OfNullable(step),
                Fs.OptStr(unit),
                Fuaran.OwnFilter(name)),
            label.Inner,
            name,
            Fs.None<FsGen.Binding<bool>>()));
}

/// <summary>Options for <see cref="Fuaran.Form"/>.</summary>
public sealed record FormOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The form fields.</summary>
    public IEnumerable<FormField>? Fields { get; init; }

    /// <summary>The submit-button label (default "Submit").</summary>
    public Text SubmitLabel { get; init; } = "Submit";

    /// <summary>
    /// What the form raises on submit (Phase 1153). Unset is an empty chain — the
    /// shape this veneer authored before the <see cref="FuaranAction"/> vocabulary
    /// existed, so it is byte-unchanged for an author who does not set it.
    /// </summary>
    public FuaranAction? OnSubmit { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Select"/>.</summary>
public sealed record SelectOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The select label.</summary>
    public required Text Label { get; init; }

    /// <summary>The (value, label) options.</summary>
    public IEnumerable<(string Value, string Label)>? Options { get; init; }

    /// <summary>
    /// The currently-selected value, or null for no selection. A plain string converts
    /// implicitly, so <c>Value = "b"</c> still reads as it always did.
    /// <para>A <see cref="Binding{T}"/> is what makes the control LIVE (Phase 1646): bind it to
    /// <see cref="Binding.State{T}(string)"/> and the renderer writes the chosen option straight
    /// back to that key under the write-back default, with no handler — which is the shape a
    /// handler-less select needs and the one FUARAN069 reports its absence of. A static value is
    /// an opening selection and nothing more.</para>
    /// </summary>
    public Binding<string>? Value { get; init; }

    /// <summary>An optional placeholder.</summary>
    public Text? Placeholder { get; init; }

    /// <summary>
    /// Optional option groups (Phase 2571): each a label and the <c>Value</c>s of the
    /// options it gathers, in order. Options no group names render after the groups,
    /// ungrouped. A value named by two groups, or naming no option, is refused on decode.
    /// </summary>
    public IEnumerable<(string Label, IEnumerable<string> Values)>? Groups { get; init; }
}

/// <summary>Options for <see cref="Fuaran.MultiSelect"/>.</summary>
public sealed record MultiSelectOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The select label.</summary>
    public required Text Label { get; init; }

    /// <summary>The (value, label) options.</summary>
    public IEnumerable<(string Value, string Label)>? Options { get; init; }

    /// <summary>The currently-selected values.</summary>
    public IEnumerable<string>? Values { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Filters"/>.</summary>
public sealed record FiltersOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The filter chips.</summary>
    public IEnumerable<Filter>? Filters { get; init; }
}

/// <summary>Options for <see cref="Fuaran.FileUpload"/>.</summary>
public sealed record FileUploadOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The control label.</summary>
    public required Text Label { get; init; }

    /// <summary>Accepted MIME types / extensions.</summary>
    public IEnumerable<string>? Accept { get; init; }

    /// <summary>Whether multiple files may be selected.</summary>
    public bool Multiple { get; init; }

    /// <summary>Whether the control renders a drop zone. Dropped files resolve
    /// through the same selection path as picked ones, filtered by
    /// <see cref="Accept"/>; the click-to-pick route is unchanged and remains the
    /// keyboard-accessible equivalent.</summary>
    public bool DropTarget { get; init; }

    /// <summary>Whether a paste carrying files or images, on the focused control,
    /// resolves through the same selection path as a pick.</summary>
    public bool AcceptPaste { get; init; }

    /// <summary>Which recording device the platform should open instead of the
    /// file browser (Phase 1116); <c>null</c> — the default — is the ordinary
    /// picker. Set it beside an <see cref="Accept"/> list that admits the
    /// device's own media type (<c>image/*</c> or <c>video/*</c> for a camera,
    /// <c>audio/*</c> for a microphone): the keyword asks for a capture, the
    /// accept list is what chooses which device, and a pair that disagrees is
    /// reported by the validator rather than repaired.</summary>
    public CaptureSource? Capture { get; init; }

    /// <summary>The host-registered destination this upload streams its files to
    /// (Phase 1117); <c>null</c> — the default — is the client-only control, where
    /// the selection reaches the handler and nothing leaves the browser. It is a
    /// NAME the host registered with its upload sink, never a URL: an id the sink
    /// does not serve is refused, with no fallback of any kind. What comes back is
    /// a reference (id, hash, size, type) and never the bytes.</summary>
    public string? Destination { get; init; }

    /// <summary>The largest single file this control accepts, in bytes (Phase
    /// 1548); <c>null</c> — the default — declares no ceiling, which is the
    /// pre-1548 control. It is PER FILE, not per selection: a multiple upload
    /// that wants a total bounds it as <c>MaxBytes × MaxFiles</c>. It must be
    /// positive, and it is a signed 32-bit integer like every typed integer slot
    /// on this wire, so the largest declarable ceiling is 2 147 483 647 bytes.</summary>
    public int? MaxBytes { get; init; }

    /// <summary>How many files this control accepts in one selection (Phase
    /// 1548); <c>null</c> — the default — declares no ceiling. Meaningful only
    /// alongside <see cref="Multiple"/>: a single-file upload admits one file by
    /// construction, so a ceiling there is inert rather than wrong. It must be
    /// positive.</summary>
    public int? MaxFiles { get; init; }
}

/// <summary>Options for <see cref="Fuaran.Toggle"/> and <see cref="Fuaran.Checkbox"/>.</summary>
public sealed record ToggleOptions
{
    /// <summary>The node id.</summary>
    public required string Id { get; init; }

    /// <summary>The toggle label.</summary>
    public required Text Label { get; init; }

    /// <summary>The boolean value binding; defaults to static <c>false</c>.</summary>
    public Binding<bool>? Value { get; init; }

    /// <summary>Optional disabled binding.</summary>
    public Binding<bool>? Disabled { get; init; }

    /// <summary>Visual presentation and semantic ARIA role; defaults to <see cref="ToggleAppearance.Switch"/>.</summary>
    public ToggleAppearance Appearance { get; init; } = ToggleAppearance.Switch;
}
