using FsGen = Fuaran.UI.Generated;

namespace Fuaran.UI.CSharp;

// SPEC-CONSTRUCTION-TRIPWIRE — the `new FsGen.<X>(…)` calls below are positional on
// purpose: an additive slot on one of these records lands here as CS7036. See
// src/Fuaran.UI.Tests/SpecConstructionTests.fs ("The C# authoring veneer").

/// <summary>
/// Something a reader can drag on a chart (Phase 3129) — the authoring facade over the F#
/// <c>ChartHandle</c>. Each holds one value under one State key, in the data's own terms, so
/// a slider, a filter or a table on the same key reads and moves the same value.
/// </summary>
/// <remarks>
/// A handle draws its own line: a chart does not also need a
/// <see cref="ChartAnnotation"/> at the same value. The axis reaches both of its ends from the
/// first drawing, so it never moves under a drag.
/// </remarks>
public readonly struct ChartHandle
{
    internal FsGen.ChartHandle Inner { get; }

    private ChartHandle(FsGen.ChartHandle fs) => Inner = fs;

    private static ChartHandle Of(Text label, string stateKey, FsGen.ChartHandleMove moves, double? step) =>
        new(new FsGen.ChartHandle(
            label.Inner,
            moves,
            stateKey,
            step is { } s ? Fs.Some(s) : Fs.None<double>()));

    /// <summary>A horizontal line at a value of the value axis: a threshold, a target.</summary>
    /// <param name="label">Its accessible name and its label on the plot.</param>
    /// <param name="stateKey">The State key its value is held under.</param>
    /// <param name="value">Where it rests while that key holds nothing.</param>
    /// <param name="min">The least value it can be moved to.</param>
    /// <param name="max">The greatest value it can be moved to.</param>
    /// <param name="step">The steps it moves in, counted from <paramref name="min"/>.</param>
    public static ChartHandle Line(Text label, string stateKey, double value, double min, double max, double? step = null) =>
        Of(label, stateKey, FsGen.ChartHandleMove.NewReferenceLine(max, min, value), step);

    /// <summary>A line at a value of a numeric x axis, on a scatter chart or a histogram.</summary>
    /// <param name="label">Its accessible name and its label on the plot.</param>
    /// <param name="stateKey">The State key its value is held under.</param>
    /// <param name="value">Where it rests while that key holds nothing.</param>
    /// <param name="min">The least value it can be moved to.</param>
    /// <param name="max">The greatest value it can be moved to.</param>
    /// <param name="step">The steps it moves in, counted from <paramref name="min"/>.</param>
    public static ChartHandle LineX(Text label, string stateKey, double value, double min, double max, double? step = null) =>
        Of(label, stateKey, FsGen.ChartHandleMove.NewReferenceLineX(max, min, value), step);

    /// <summary>A marker on a time axis: a launch day, a cut-off.</summary>
    /// <param name="label">Its accessible name and its label on the plot.</param>
    /// <param name="stateKey">The State key its day or instant is held under.</param>
    /// <param name="at">Where it rests while that key holds nothing, as ISO 8601.</param>
    /// <param name="min">The earliest it can be moved to.</param>
    /// <param name="max">The latest it can be moved to.</param>
    /// <param name="step">The steps it moves in: days on a <see cref="ChartXScale.Temporal"/>
    /// axis, seconds on an instant one.</param>
    public static ChartHandle Marker(Text label, string stateKey, string at, string min, string max, double? step = null) =>
        Of(label, stateKey, FsGen.ChartHandleMove.NewEventMarker(at, max, min), step);

    /// <summary>One plotted value: a bar's cap, or a point of a line, a forecast or a scatter.
    /// It rests at the row's own value.</summary>
    /// <param name="label">Its accessible name.</param>
    /// <param name="stateKey">The State key its value is held under.</param>
    /// <param name="series">The value column that is moved.</param>
    /// <param name="x">The row's x cell.</param>
    /// <param name="min">The least value it can be moved to.</param>
    /// <param name="max">The greatest value it can be moved to.</param>
    /// <param name="step">The steps it moves in, counted from <paramref name="min"/>.</param>
    public static ChartHandle Point(Text label, string stateKey, string series, string x, double min, double max, double? step = null) =>
        Of(label, stateKey, FsGen.ChartHandleMove.NewPoint(max, min, series, x), step);
}
