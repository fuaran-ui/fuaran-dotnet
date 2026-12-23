using FsGen = Fuaran.UI.Generated;

namespace Fuaran.UI.CSharp;

// SPEC-CONSTRUCTION-TRIPWIRE — the `new FsGen.<X>(…)` calls below are positional on
// purpose: an additive slot on one of these records lands here as CS7036. See
// src/Fuaran.UI.Tests/SpecConstructionTests.fs ("The C# authoring veneer").

/// <summary>
/// What a place along one axis of a drawing means (Phase 3129), for a
/// <see cref="DrawingHandleOptions"/> that holds a value instead of a place.
/// </summary>
/// <remarks>Every factory takes the value at one place and the value at another; the scale runs
/// evenly between the two on its own terms.</remarks>
public readonly struct DrawingScale
{
    internal FsGen.DrawingScale Inner { get; }

    private DrawingScale(FsGen.DrawingScaleKind kind, double placeFrom, double placeTo, double valueFrom, double valueTo) =>
        Inner = new FsGen.DrawingScale(kind, placeFrom, placeTo, valueFrom, valueTo);

    /// <summary>Even steps are even differences.</summary>
    public static DrawingScale Linear(double placeFrom, double placeTo, double valueFrom, double valueTo) =>
        new(FsGen.DrawingScaleKind.Linear, placeFrom, placeTo, valueFrom, valueTo);

    /// <summary>Even steps are even ratios. Both values must be above zero.</summary>
    public static DrawingScale Log10(double placeFrom, double placeTo, double valueFrom, double valueTo) =>
        new(FsGen.DrawingScaleKind.Log10, placeFrom, placeTo, valueFrom, valueTo);

    /// <summary>Linear within <paramref name="linearThreshold"/> of zero, logarithmic beyond it.</summary>
    public static DrawingScale SymLog(double linearThreshold, double placeFrom, double placeTo, double valueFrom, double valueTo) =>
        new(FsGen.DrawingScaleKind.NewSymLog(linearThreshold), placeFrom, placeTo, valueFrom, valueTo);

    /// <summary>Whole days, counted since 1970-01-01. State holds <c>YYYY-MM-DD</c>.</summary>
    public static DrawingScale Day(double placeFrom, double placeTo, double valueFrom, double valueTo) =>
        new(FsGen.DrawingScaleKind.Day, placeFrom, placeTo, valueFrom, valueTo);

    /// <summary>Instants, in milliseconds since 1970-01-01 UTC. State holds ISO 8601 text, ending
    /// in <c>Z</c> where <paramref name="zoned"/>.</summary>
    public static DrawingScale Instant(double placeFrom, double placeTo, double valueFrom, double valueTo, bool zoned = false) =>
        new(FsGen.DrawingScaleKind.NewInstant(zoned), placeFrom, placeTo, valueFrom, valueTo);
}
