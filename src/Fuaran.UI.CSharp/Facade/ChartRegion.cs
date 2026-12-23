using System.Collections.Generic;
using System.Linq;
using FsGen = Fuaran.UI.Generated;

namespace Fuaran.UI.CSharp;

// SPEC-CONSTRUCTION-TRIPWIRE — the `new FsGen.<X>(…)` calls below are positional on
// purpose: an additive slot on one of these records lands here as CS7036. See
// src/Fuaran.UI.Tests/SpecConstructionTests.fs ("The C# authoring veneer").

/// <summary>
/// One region of a <see cref="ChartKind.Choropleth"/> map (Phase 3131): the key a row names it
/// by, and its outline.
/// </summary>
/// <remarks>
/// The coordinates are the author's own, already projected, in any one unit all the regions
/// share, with y running down as a drawing's does. Nothing here projects a longitude and a
/// latitude.
/// </remarks>
public sealed record ChartRegion
{
    internal FsGen.ChartRegion Inner { get; }

    /// <param name="key">What a row's <c>XField</c> holds to be about this region.</param>
    /// <param name="outline">Its rings, each <c>x, y, x, y</c> and at least three points long. A
    /// ring inside another is a hole, and one apart from it an island.</param>
    /// <param name="label">Its name as a reader is told it. Unset is its key.</param>
    /// <param name="labelAt">Where the middle of its name stands, in the outline's units. Unset
    /// writes no name on the map.</param>
    public ChartRegion(
        string key,
        IEnumerable<IEnumerable<double>> outline,
        Text? label = null,
        (double X, double Y)? labelAt = null) =>
        Inner = new FsGen.ChartRegion(
            key,
            Fs.List(outline.Select(ring => Fs.List(ring))),
            label is { } l ? Fs.Some(l.Inner) : Fs.None<FsGen.TextSource>(),
            labelAt is { } at ? Fs.Some(new FsGen.DrawPoint(at.X, at.Y)) : Fs.None<FsGen.DrawPoint>());
}

/// <summary>
/// How a heatmap's or a map's values are coloured (Phase 2655): what the values mean, never
/// which colours they take.
/// </summary>
public sealed record ChartScale
{
    internal FsGen.ChartScale Inner { get; }

    private ChartScale(FsGen.ChartScale fs) => Inner = fs;

    private static Microsoft.FSharp.Core.FSharpOption<double> Bound(double? value) =>
        value is { } v ? Fs.Some(v) : Fs.None<double>();

    /// <summary>Light to dark, for an amount that has a low end. An unset bound is the least or
    /// the greatest value drawn.</summary>
    public static ChartScale Sequential(double? min = null, double? max = null) =>
        new(FsGen.ChartScale.NewSequential(Bound(min), Bound(max)));

    /// <summary>Two hues that meet at a midpoint, for a departure from it in either direction.
    /// An unset midpoint is zero.</summary>
    public static ChartScale Diverging(double? midpoint = null, double? min = null, double? max = null) =>
        new(FsGen.ChartScale.NewDiverging(Bound(midpoint), Bound(min), Bound(max)));
}
