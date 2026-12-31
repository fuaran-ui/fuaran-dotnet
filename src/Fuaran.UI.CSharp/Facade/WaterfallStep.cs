using FsGen = Fuaran.UI.Generated;

namespace Fuaran.UI.CSharp;

// SPEC-CONSTRUCTION-TRIPWIRE — the `new FsGen.<X>(…)` calls below are positional on
// purpose: an additive slot on one of these records lands here as CS7036. See
// src/Fuaran.UI.Tests/SpecConstructionTests.fs ("The C# authoring veneer").

/// <summary>
/// One step's role in a <see cref="ChartKind.Waterfall"/> bridge (Phase 2656, D106), matched
/// against <c>XField</c>. Unlisted steps default to <see cref="WaterfallStepKind.Delta"/>.
/// </summary>
public sealed record WaterfallStep
{
    internal FsGen.WaterfallStep Inner { get; }

    /// <param name="key">Step identifier matched against a row's <c>XField</c>.</param>
    /// <param name="kind">Whether the step opens (<c>Start</c>), floats (<c>Delta</c>), or
    /// grounds and reconciles (<c>Subtotal</c>, <c>Total</c>).</param>
    public WaterfallStep(string key, WaterfallStepKind kind = WaterfallStepKind.Delta) =>
        Inner = new FsGen.WaterfallStep(key, kind.ToFs());
}
