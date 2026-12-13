using System;
using System.Collections.Generic;
using System.Linq;
using FsCanonicalJson = Fuaran.UI.OpStream.Abstractions.CanonicalJson;
using FsGen = Fuaran.UI.Generated;
using FsNode = Fuaran.UI.Generated.Node<object>;

// SPEC-CONSTRUCTION-TRIPWIRE — the `new FsGen.<X>(…)` call in `WithDirection` below is
// positional on purpose, and must stay so. C# has no copy-and-update over an F# record, so
// an additive `SemanticStyle` slot lands here as CS7036 — at the one site that has to
// decide whether the veneer exposes the new slot or passes the F# default explicitly. That
// is the mechanism, not churn to be routed around; the VB tier authors through this veneer,
// so it is the tripwire for both languages. Pinned in both directions, this marker included,
// by src/Fuaran.UI.Tests/SpecConstructionTests.fs ("The C# authoring veneer").

namespace Fuaran.UI.CSharp;

/// <summary>
/// An authored Fuaran UI node — the opaque public handle a C# author works with.
/// It wraps the F# <c>Node&lt;obj&gt;</c> tree the factories build, keeping that
/// runtime type an implementation detail: no consumer signature names it, so the
/// engine can later swap from the F#-veneer to an IDL-generated host without
/// touching consumer code (Phase 304's IDL-bridge rule).
/// </summary>
/// <remarks>
/// The <c>Node&lt;obj&gt;</c> baseline is correct by construction: the wire carries
/// no <c>'Msg</c> (§4g), so a C# author never names a message type. Message
/// payloads are opaque to the encoder (the <c>"&lt;closure&gt;"</c> sentinel).
/// </remarks>
public sealed class FuaranNode
{
    internal FsNode Inner { get; }

    internal FuaranNode(FsNode inner) => Inner = inner;

    /// <summary>The node's id.</summary>
    public string Id => Inner.Id;

    /// <summary>
    /// Encode this node to its canonical wire JSON, via the shared F# encoder
    /// (<c>CanonicalJson.encodeNode</c>). There is no parallel C# encoder — the
    /// veneer is wire-faithful by construction because the same encoder produces
    /// the bytes the F# host produces.
    /// </summary>
    public string Encode() => FsCanonicalJson.encodeNode(Inner);

    /// <summary>
    /// Encode this node for TRANSPORT — the same canonical bytes as
    /// <see cref="Encode"/>, but throwing when the tree carries interaction that
    /// serialisation would lose.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Three <c>Action</c> cases carry host closures — <c>Dispatch</c>'s message,
    /// <c>Call</c>'s <c>onResult</c>, <c>ReadFileBody</c>'s <c>onRead</c>. The
    /// canonical encoder emits the case discriminator and DROPS the payload, and
    /// the decoder rebuilds it as the <c>"&lt;closure&gt;"</c> sentinel, so a
    /// decoding host receives an affordance that renders, fires, and does
    /// nothing. The emitted bytes carry no trace of the loss, which is why the
    /// encoding side is the last place the question is answerable.
    /// </para>
    /// <para>
    /// <see cref="Encode"/> is unchanged and does not refuse: its
    /// closure-blindness feeds the op-stream hash chain, where two ops differing
    /// only in an opaque message hash identically by design. Which method you
    /// call is how intent is declared.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The tree carries a closure-bearing action. The message names every
    /// offending node and slot, so the tree is repaired in one pass.
    /// </exception>
    public string EncodeForTransport()
    {
        if (TryEncodeForTransport(out var json, out var lossy))
        {
            return json!;
        }

        var slots = string.Join(", ", lossy.Select(p => $"{p.NodeId} ({p.Slot})"));

        throw new InvalidOperationException(
            $"This tree carries interaction that would not survive serialisation: {slots}. "
            + "Replace it with a wire-representable action, or render the tree in process "
            + "where the closure never crosses a wire.");
    }

    /// <summary>
    /// Encode this node for transport, reporting every lossy slot instead of
    /// throwing. <c>false</c> leaves <paramref name="json"/> null and fills
    /// <paramref name="lossy"/>.
    /// </summary>
    public bool TryEncodeForTransport(out string? json, out IReadOnlyList<LossySlot> lossy)
    {
        var result = FsCanonicalJson.encodeNodeForTransport(Inner);

        if (result.IsOk)
        {
            json = result.ResultValue;
            lossy = Array.Empty<LossySlot>();
            return true;
        }

        json = null;
        lossy = result.ErrorValue.Select(p => new LossySlot(p.NodeId, p.Slot)).ToArray();
        return false;
    }

    /// <summary>
    /// Attach the node-level tooltip trait (Phase 1112) — a supplementary hint
    /// ABOUT this node, revealed by the renderer's own hover / focus /
    /// long-press affordance and announced through <c>aria-describedby</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A hint DESCRIBES; it does not NAME. On a control whose own text is empty
    /// — an icon-only button is the case this was built for — the node still
    /// needs an accessible name of its own, or it reaches a screen reader with
    /// a description and nothing to attach it to.
    /// </para>
    /// <para>
    /// A decoration on a built node rather than an option on the factory that
    /// built it: the trait is uniform across every kind, so an
    /// <c>Options.Tooltip</c> on each of the forty-one option records would be
    /// forty-one spellings of one thing. Returns a new handle; the receiver is
    /// unchanged.
    /// </para>
    /// </remarks>
    public FuaranNode WithTooltip(Text hint) =>
        new(new FsNode(
            Inner.Id,
            Inner.Kind,
            Inner.Accessibility,
            Inner.ExtraAttributes,
            Inner.Fallback,
            Inner.KeptMembers,
            Inner.Motion,
            Inner.State,
            Inner.Style,
            Fs.Some(hint.Inner),
            Inner.Visible));

    /// <summary>
    /// Attach an author-declared <c>fallback</c> (Fuaran-UI Phase 1812) — a full
    /// node that a reader BEHIND this node's kind renders in place of its
    /// labelled placeholder (WIRE_FORMAT §3.1 / §15.3). A current reader decodes
    /// it, preserves it and never renders it.
    /// </summary>
    /// <remarks>
    /// Reach for it sparingly: it costs bytes on every reader and is shown by
    /// none that is current. Build it from kinds every reader has — the validator
    /// refuses a fallback that carries the kind it stands in for
    /// (<c>FUARAN156</c>) and a fallback nested inside a fallback
    /// (<c>FUARAN157</c>). Returns a new handle; the receiver is unchanged.
    /// </remarks>
    public FuaranNode WithFallback(FuaranNode fallback) =>
        new(new FsNode(
            Inner.Id,
            Inner.Kind,
            Inner.Accessibility,
            Inner.ExtraAttributes,
            Fs.Some(fallback.Inner),
            Inner.KeptMembers,
            Inner.Motion,
            Inner.State,
            Inner.Style,
            Inner.Tooltip,
            Inner.Visible));

    /// <summary>
    /// Attach the node-level visibility predicate (Fuaran-UI Phase 1535) — a
    /// <c>Binding&lt;bool&gt;</c> whose resolved <c>false</c> removes this node
    /// from the rendered output entirely.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Removal, not concealment: no element, no placeholder, no
    /// <c>aria-hidden</c>, nothing in the layout and nothing in the
    /// accessibility tree. It is NOT the same as
    /// <c>Accessibility.Hidden</c>, which is <c>aria-hidden</c> over a
    /// node that IS drawn and DOES occupy space — the right spelling for
    /// decorative content a screen reader should skip.
    /// </para>
    /// <para>
    /// A predicate that does not resolve renders the node. A missing source
    /// silently hiding content is the one failure a reader cannot see, cannot
    /// report and cannot work around.
    /// </para>
    /// <para>
    /// A decoration on a built node rather than an option on the factory that
    /// built it, for the reason <see cref="WithTooltip"/> gives: the slot is
    /// uniform across every kind. Returns a new handle; the receiver is
    /// unchanged.
    /// </para>
    /// </remarks>
    public FuaranNode WithVisible(Binding<bool> predicate) =>
        new(new FsNode(
            Inner.Id,
            Inner.Kind,
            Inner.Accessibility,
            Inner.ExtraAttributes,
            Inner.Fallback,
            Inner.KeptMembers,
            Inner.Motion,
            Inner.State,
            Inner.Style,
            Inner.Tooltip,
            Fs.Some(predicate.Inner)));

    /// <summary>Declare the base direction of the value this node carries
    /// (Fuaran-UI Phase 1472). Returns a new handle; the receiver is unchanged.</summary>
    /// <remarks>
    /// <para>
    /// A CORRECTNESS statement rather than a presentational one, which is why it
    /// is the one member of the style record this surface spells. An account or
    /// reference number declared <see cref="TextDirection.Ltr"/> inside
    /// right-to-left prose is otherwise reordered by the bidirectional
    /// algorithm and read back with its digits out of order; the renderer emits
    /// the matching <c>dir</c> and isolates the run.
    /// </para>
    /// <para>
    /// <see cref="TextDirection.Auto"/> clears the declaration, back to the
    /// byte-identical default. A decoration on a built node rather than an
    /// option on the factory that built it, for the reason
    /// <see cref="WithTooltip"/> gives: the slot is uniform across every kind.
    /// </para>
    /// </remarks>
    private FuaranNode WithStyle(Func<FsGen.SemanticStyle, FsGen.SemanticStyle> update)
    {
        var style = Fs.ToNullable(Inner.Style) ?? global::Fuaran.UI.Defaults.style;
        var updated = update(style);

        return new(new FsNode(
            Inner.Id,
            Inner.Kind,
            Inner.Accessibility,
            Inner.ExtraAttributes,
            Inner.Fallback,
            Inner.KeptMembers,
            Inner.Motion,
            Inner.State,
            updated.Equals(global::Fuaran.UI.Defaults.style)
                ? Fs.None<FsGen.SemanticStyle>()
                : Fs.Some(updated),
            Inner.Tooltip,
            Inner.Visible));
    }

    /// <summary>Declare the base direction of the value this node carries
    /// (Fuaran-UI Phase 1472). Returns a new handle; the receiver is unchanged.</summary>
    public FuaranNode WithDirection(TextDirection direction) =>
        WithStyle(s => new FsGen.SemanticStyle(
            s.Appearance,
            direction.ToFs(),
            s.Emphasis,
            s.Role,
            s.Surface,
            s.Tone,
            s.Voice,
            s.Weight));

    /// <summary>Set the node's semantic tone. Returns a new handle; the receiver is unchanged.</summary>
    public FuaranNode WithTone(Tone tone) =>
        WithStyle(s => new FsGen.SemanticStyle(
            s.Appearance,
            s.Direction,
            s.Emphasis,
            s.Role,
            s.Surface,
            tone.ToFs(),
            s.Voice,
            s.Weight));

    /// <summary>Set the node's density weight. Returns a new handle; the receiver is unchanged.</summary>
    public FuaranNode WithWeight(Weight weight) =>
        WithStyle(s => new FsGen.SemanticStyle(
            s.Appearance,
            s.Direction,
            s.Emphasis,
            s.Role,
            s.Surface,
            s.Tone,
            s.Voice,
            weight.ToFs()));

    /// <summary>Set the node's visual emphasis. Returns a new handle; the receiver is unchanged.</summary>
    public FuaranNode WithEmphasis(Emphasis emphasis) =>
        WithStyle(s => new FsGen.SemanticStyle(
            s.Appearance,
            s.Direction,
            emphasis.ToFs(),
            s.Role,
            s.Surface,
            s.Tone,
            s.Voice,
            s.Weight));

    /// <summary>Set the node's semantic content role. Returns a new handle; the receiver is unchanged.</summary>
    public FuaranNode WithRole(StyleRole role) =>
        WithStyle(s => new FsGen.SemanticStyle(
            s.Appearance,
            s.Direction,
            s.Emphasis,
            role.ToFs(),
            s.Surface,
            s.Tone,
            s.Voice,
            s.Weight));

    /// <summary>Set the node's font voice. Returns a new handle; the receiver is unchanged.</summary>
    public FuaranNode WithVoice(FontVoice voice) =>
        WithStyle(s => new FsGen.SemanticStyle(
            s.Appearance,
            s.Direction,
            s.Emphasis,
            s.Role,
            s.Surface,
            s.Tone,
            voice.ToFs(),
            s.Weight));

    /// <summary>Set the node's visual appearance treatment. Returns a new handle; the receiver is unchanged.</summary>
    public FuaranNode WithAppearance(Appearance appearance) =>
        WithStyle(s => new FsGen.SemanticStyle(
            appearance.ToFs(),
            s.Direction,
            s.Emphasis,
            s.Role,
            s.Surface,
            s.Tone,
            s.Voice,
            s.Weight));

    /// <summary>Set the node's hierarchical surface role. Returns a new handle; the receiver is unchanged.</summary>
    public FuaranNode WithSurface(SurfaceRole surface) =>
        WithStyle(s => new FsGen.SemanticStyle(
            s.Appearance,
            s.Direction,
            s.Emphasis,
            s.Role,
            surface.ToFs(),
            s.Tone,
            s.Voice,
            s.Weight));
}

/// <summary>
/// One place a tree would lose behaviour on the way to the wire — the node
/// carrying the closure, and which slot holds it.
/// </summary>
/// <param name="NodeId">The node the author must repair.</param>
/// <param name="Slot">
/// The slot, spelled as the estate spells it elsewhere:
/// <c>Action.Dispatch.msg</c>, <c>Action.Call.onResult</c>,
/// <c>Action.ReadFileBody.onRead</c>.
/// </param>
public sealed record LossySlot(string NodeId, string Slot);

/// <summary>Top-level convenience entry points on the veneer.</summary>
public static class Wire
{
    /// <summary>Encode a node to its canonical wire JSON.</summary>
    public static string Encode(FuaranNode node) => node.Encode();
}
