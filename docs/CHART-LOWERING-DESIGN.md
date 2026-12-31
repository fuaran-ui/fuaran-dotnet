# The chart lowering's design

What each stage of the reference chart lowering computes, and why it computes it that way. The
code is `src/Fuaran.UI.Charts/Charts.fs`. A comment there states a rule the code must keep; this
document holds the reasons behind the rules, the alternatives that were declined, and the history.

It is a companion to three other records, and repeats none of them:

- [`CHART-LOWERING-TEXT-CONTRACT.md`](CHART-LOWERING-TEXT-CONTRACT.md) says what a chart's
  `TextSource` slots do. It is host-neutral and normative.
- [`DECISIONS.md`](DECISIONS.md) holds the rulings cited here as `D38`, `D90` and so on.
- `WIRE_FORMAT.md` §3.6 holds the wire rules, and the `chart-lowering/*` goldens in the shared
  fixture corpus pin the bytes. Where this document and a golden disagree, the golden is right.

## The pipeline

The lowering is a pure, total function from a `ChartSpec`, its rows and a `ChartStyle` to a
canonical `Drawing`. It reads no host font, locale, time zone or clock. It is cut into stages,
each a pure function of the style, the spec, the rows and the records of the stages before it, and
each returning one typed record. They run in this order:

| Stage | Record | What it settles |
|---|---|---|
| [`seriesData`](#seriesdata) | `SeriesData` | the rows read once: categories, values, stacks, value-axis annotations, extents |
| [`valueAxis`](#valueaxis) | `ValueAxis` | the y domain, ticks, display unit and the one value formatter |
| [`categoryAxis`](#categoryaxis) | `CategoryAxis` | which x reading applies, its domain and ticks, x-anchored annotations |
| [`frame`](#frame) | `Frame` | titles, the top and left margins, the pie's shares |
| [`legendLayout`](#legendlayout) | `LegendLayout` | the entries, the placement used, the room it takes |
| [`plotArea`](#plotarea) | `PlotArea` | the label angle, the bottom margin, the plot rectangle and the pixel scales |
| [`axisChrome`](#axischrome) | `AxisChrome` | spines, gridlines, ticks, labels, axis titles, the unit slot |
| [`seriesMarks`](#seriesmarks) | `SeriesMarks` | the data marks and the slot geometry |
| [`dataLabels`](#datalabels) | shapes | the values written on the marks |
| [`annotationMarks`](#annotationmarks) | `AnnotationMarks` | reference lines, range bands, event markers and their labels |
| [`legendAndTitles`](#legendandtitles) | `LegendAndTitles` | the legend's shapes, the title and subtitle |
| [`pieMarks`](#piemarks) | deferred shapes | the wedges of a `Pie` or a `Donut` |
| [`accessibleSummaryOf`](#the-accessible-summary) | text | the drawing's `<desc>` |

`readRows` prepares the rows and runs `seriesData`; `lowerSortedWith` runs the two axes and the
frame; `lowerVertical` runs the rest and [assembles](#assembly) the shapes in painter's order.
`annotationMarks` runs before `dataLabels`, because the data labels yield to the annotation labels.

**The order is a dependency order.** The margins are derived from the text the chart is going to
print: the widest y tick decides the left margin, and the angle of the category labels decides the
bottom one. So everything measured from text is computed first, the margins next, and the plot
rectangle and every scale over it last. Nothing reads a value that depends on it, and that is what
keeps a layout with autosized margins from being circular.

**The lowering is total.** Two gates refuse a bad spec or value before it arrives: the decoder and
the pre-emit validator. A construction site may sit on neither, so the lowering drops or normalises what it cannot place and draws the chart it can. One non-finite reference line
would otherwise take the domain, every gridline and every mark to NaN.

**Coordinates are rounded once, at the end, to two decimals.** Rounding a centre and then
subtracting half a width would round twice, so the bar arms work from unrounded origins.

## seriesData

`SeriesData` is the rows read once: the category keys, one value array per series, which series
stack and in which bar slot, the span each value is drawn over, the fact ids and the mark channels,
the annotations that address the value axis, and the extents the axes must cover.

- **Arrays, not lists.** The marks loop over series and points, and indexing an F# list is linear in
  the index, so lists made a pie quadratic in its points. Array access keeps the lowering linear.
- **Missing and withheld are not zero (D38).** A missing cell and a withheld row are both `None`, so
  no domain, sum, share, peak or label reads them. Only the placeholder marks and the summary ask
  which of the two it was. A withheld row reads no channel value either: its interval and its size
  are values of the datum. Its path order is a position, so that is still read, and its missing
  point breaks the path rather than letting the line join across.
- **Stacks are plain cumulative sums.** A negative value lowers the running sum. Whether a
  mixed-sign stack makes sense is a question for validation, not for the lowering.
- **An address takes part in the domain it addresses.** A reference line above every bar is drawn
  where it was declared, and the axis reaches it. Clamping it to the data would draw a line at a
  value that is not the one declared, which is worse than not drawing it. The same holds for both
  ends of a value band, for an interval, and for a handle's two ends.
- **A band is dropped whole when one end is non-finite.** Half a band is not a smaller claim but a
  different one.
- **Annotations are numbered per case, in document order,** because `annotation|<case>|<n>` is a
  mark's identity. Range bands are numbered once over the whole case, since the value bands are
  resolved here and the x bands only when the axis form is known.
- **A pie has no value axis**, so its annotations are neutralised. A line across a pie would assert
  something about a space the picture does not have.

## valueAxis

`ValueAxis` is the y axis in data space: its nice domain and ticks, its display unit, and the one
formatter that every tick, data label and tooltip writes a value through. `Right` is a second axis,
where a series is read against one (D90). The scales other than the linear one from zero are D91's.

- **Bars and lines share a domain that includes zero** unless `yScale` says otherwise. For a bar
  that is the only honest reading. A stack's domain comes from the running sums, never from a single
  series' range, and an axis of shares runs from 0 to 1.
- **Number formatting has three owners.** The declared meaning (`ValueFormat`) chooses the form, the
  style chooses whether a large magnitude is stated once as a display unit, and the tick step chooses
  the precision. The unit is resolved from the printed magnitude, so a percent axis is measured
  after its ×100.
- **A tick says roughly where; a tooltip says exactly what.** A printed label more precise than its
  own axis is a chart disagreeing with itself, so labels take the axis's rounding and unit. The
  tooltip takes the opposite three decisions. It is unscaled, because it has no unit slot beside it
  and "1.2" on an axis in millions is easily misread. It is written with the fewest decimals that
  reproduce the value, at most six and tolerant of float noise, so `0.1 + 0.2` reads `0.3`; a
  declared precision still wins, since it is a statement about the data. And it keeps the currency
  symbol, which the ticks drop because the unit label states it.
- **A tooltip is as fine as the mark's identity.** A bar is one datum and names its value. A line is
  one element for the whole series, and SVG resolves a tooltip per element, so any one value would
  be reported for a hover anywhere along it. The line names its series instead. The series name is
  the legend's, because the legend is what a reader checks a colour against.

## The temporal calendar

The rules of the calendar a `Temporal` x axis runs on (the `Temporal` module). They are normative
for every host.

1. **The unit is the day.** A date is an integer, days since 1970-01-01 in the proleptic Gregorian
   calendar. A timestamp's time of day is discarded: the value is its UTC date. No host date type,
   locale, time zone or clock is read, because inheriting any of them would make the picture depend
   on where it was drawn. Integer division truncates toward zero.
2. **The domain is the data's own extent, unexpanded,** so the first and last points sit on the
   plot's edges. Rounding a 30-day domain out to whole months would add a month of empty plot at
   each end. A domain of one date becomes `[lo, lo + 1]`.
3. **The ticks are calendar-aligned instants inside the domain,** at a step from a fixed ladder: 1,
   2, 5 or 10 days; 1, 2, 3 or 6 months; and 1, 2 or 5 times a power of ten years. The rung is the
   first whose tick count fits `TargetTickCount + 1`. The ceiling is one above the value axis's
   target because a calendar rung jumps by a factor of two or three and cannot be tuned to hit it.
   Day rungs step from the domain's start, month rungs land where `(month - 1) mod k = 0`, and year
   rungs on 1 January of years where `year mod k = 0`.
4. **The label format follows the step's nominal length:** over 365 days `yyyy`, over 27 `mmm yy`,
   else `dd mmm yy`. Nominal lengths (a month is 30.436875 days, a year 365.2425) let the rung
   decide the format. Measured gaps would average exactly 365 over a run of non-leap years and flip
   a decade chart's labels.
5. **The month names are part of the specification:** English three-letter abbreviations, invariant,
   never a locale lookup.

An `Instant` axis, which holds the time of day, is D91's.

## categoryAxis

`CategoryAxis` says which of three readings the x axis has: a band per category, a linear axis over
numbers, or a time axis. It holds the domain, the ticks and their text, the annotations that address
x, and the window a reader has zoomed to (D92).

- **A numeric x is not zero-anchored.** A scatter's x range carries no baseline.
- **A time axis is declared, never inferred.** `xScale` is the author saying that the column is
  dates, and the validator grounds the claim where the column's type is known (FUARAN097).
  Inference is wrong twice over. The type is known only for an embedded table with no pipeline, so
  the same tree would draw a band axis or a temporal one depending on where its rows came from. And
  sniffing cell strings for an ISO shape is a guess dressed as a rule.
- **One address form a chart.** A category key names a band and a date names a place on a time axis,
  and no chart has both axes. A mismatched pair addresses no interval and yields no band. A
  duplicated key resolves to its first band, so the picture is well defined even though the validator
  is right to refuse it.
- **A date widens the axis; a category does not.** An event a month after the last datum is drawn at
  its own date, and a recession band that ends past the data is drawn to its end rather than cut at
  the plot's edge, where it would read as the recession ending. A band axis's domain is the set of
  keys in the rows, so a key outside it is an ungrounded reference, not a wider axis. The time axis is
  still not rounded outward: the address joins the data whose extent the domain is.
- **`ValueFormat` is not applied to a numeric x.** One declared meaning cannot be true of two
  measures: a chart of height against weight does not have pounds on both axes.
- **Continuity is one property.** Tick marks at the value, vertical gridlines and marks placed by
  value all follow from `IsContinuousX`, never from a list of kinds. That is how the time axis
  inherited them without a new decision.

## frame

`Frame` is what surrounds the plot, as far as it can be decided before the legend: text sizes, axis
titles, the subtitle's band, the top and left margins, and the pie's shares.

- **Every margin has a ceiling, and text is truncated to it.** The ceiling is a share of the canvas.
  The truncation budget comes from that constant and not from the margin being decided, so the two
  are not circular. A label with no bound is a data problem the layout reports by truncating, not
  one it absorbs by shrinking the picture.
- **A title takes a line, not a length.** The rotated y title takes one line of the left margin; its
  length runs vertically and is bounded against the plot's height later.
- **An axis is never nameless.** Each title falls back to the capitalised name of its field, where a
  fixed "Value" would name neither the measure nor its unit. On a chart of several measures the
  fallback names the first series, and the legend names every one; an author who needs better declares
  `YTitle`.
- **A date axis suppresses its default title.** "Jan Feb Mar" needs no "Date" beneath it. The rule
  touches only the fallback: an explicit `XTitle` always draws.
- **A refused pie draws no legend.** A legend for a picture that was refused would be a claim about
  data the drawing declined to show.
- **A subtitle moves everything below it by exactly one line,** and only when there is one.

## legendLayout

`LegendLayout` is the legend measured before it is drawn: its entries, the placement it takes, and
the column width or band height the plot gives up. It is resolved after the left margin, where a
band starts, and before the plot's right edge and bottom margin, which it moves.

- **One entry list for every arm.** A cartesian chart legends its series when there is more than one,
  since a title already names a single series. A pie legends its categories, with their shares.
- **A missing pie category has no entry,** because `0%` would be the zero D38 removes. A withheld one
  has the entry `name (withheld)`, and its outlined swatch is the datum's placeholder: a pie has no
  zero line to draw one on.
- **A band that does not fit becomes the column (decided 2026-08-18).** A band's width is the sum of
  its entries, so cutting one name cannot fix it. A column's width is the widest entry, bounded and
  truncated, and its height is one pitch per entry. The whole legend moves, never part of it. Two
  alternatives were declined. A second row would move the plot as the number of entries changed. A
  refusal past some count would lose a legend the author asked to see. So `Top` and `Bottom` mean "a
  band if it fits, a column if it cannot".
- **A legend with qualified names wraps first (D90).** Names that state a role or an axis are long,
  and a right axis has already taken the room a column would need.

## plotArea

`PlotArea` is the plot rectangle and the two pixel scales, with the band geometry, the angle of the
x labels and the bottom margin that angle needs.

- **The angle ladder.** The labels are flat while the widest fits its band, tilted when it does not,
  and vertical when the tilt does not pack either. One label decides for all of them, because an axis
  that mixes angles reads as a defect however right each label is alone. A rotated label's footprint
  along the axis is `w·cos θ + h·sin θ`. At 90° the width term vanishes and one label packs per line
  height, so there is no fourth rung.
- **The ladder reads the labels as authored.** The truncation budget is a function of the angle, so
  deciding on truncated text would be circular.
- **A tilt of zero means flat always.** A host that zeroes the angle has named the only rotation the
  ladder may use, and going on to vertical would override its choice.
- **A temporal axis uses the same ladder against its smallest tick gap,** since months are 28 to 31
  days long. A numeric tick is short by construction and stays flat. Times within a day are never
  turned or cut: labels are thinned instead (D91).
- **The bottom margin reserves the x title's own line,** because its offset is measured to a baseline
  and a long tilted label would otherwise run into the glyphs above it.
- **A right-hand legend's column comes off the plot, not off the right margin,** which stays the
  clearance to the canvas edge. A bottom legend's band is added outside the margin's ceiling: that
  ceiling stops labels eating the plot, and a legend is not a label.

## axisChrome

`AxisChrome` is everything that frames the data: spines, gridlines, the zero line, tick marks, tick
labels, axis titles and the display-unit slot.

- **Vertical gridlines need a continuous axis.** They let a reader trace a point back to an x value.
  A category is a label and not a magnitude, so a rule there would be decoration.
- **The zero line is drawn only where the domain crosses zero.** Elsewhere the spine already is the
  baseline, and a second rule at its strength would be noise.
- **A tick marks a value or delimits a group.** On a continuous axis it sits at its value. On a band
  axis the ticks sit on the boundaries and the label is centred between two of them: a category has an
  extent, and a mark under its centre would claim a coordinate the axis does not have.
- **A rotated label ends at its position,** so it reads up and to the right into the band it names.
  Turned the other way it would swing into the plot.
- **The unit has its own slot and is never composed into a title.** "Revenue (Millions of £)" can be
  built only from a `Literal`, so a bound or translated title would silently get another layout. A
  layout rule must not depend on which kind of text the author reached for.
- **A subtitle suppresses the unit slot.** The subtitle is the author's own place to say "£m". The
  test is whether there is one, not what it says, which keeps the rule total over every kind of text.
  A right axis's unit stays: a subtitle states one unit, and such a chart has two.
- **The right axis has no gridlines (D90).** Marks are traced on the left axis's, and the two sets of
  ticks are level.

## seriesMarks

`SeriesMarks` is the data marks of the cartesian kinds, with the slot geometry that the data labels
and annotations are placed against.

- **Position is one pair of expressions.** A datum sits at its band's index or at its date, and that
  difference lives in one place. A bar on a time axis keeps the average spacing as its slot, so a
  monthly chart looks like a bar chart and not a row of hairlines. Irregular dates can make two bars
  overlap. They stand at their true positions, so the overlap is the data's.
- **Bar geometry is stated once,** so a bar and its label cannot disagree about where the cap is.
- **A stack's gaps come off the side facing the next drawn segment.** The boundaries read as gaps and
  not colour changes, and the outer tip keeps its full height, so the total stays honest.
- **A stack segment's tooltip carries its own value.** The cap prints the total, and an interior
  number would be unreadable against the segment above it, so the tooltip is where it is found.
- **The withheld placeholder is an outlined square of a fixed size on the zero line (D38),** so that
  no height implies a value. It carries the datum's own mark identity, so a click on it finds the row.
- **A gap breaks a line** rather than dropping it to zero, and a point with no neighbour is always
  marked, since a line through it has no length.
- **One painter's order (D90):** areas, bars, lines, then the placeholders of series with no bar slot.
  A bar never hides a line and an area never washes over a bar, whatever order the series are in.
- **Mark channels (D39).** An error bar qualifies a mark drawn per datum and a band qualifies one
  drawn per series. A sized point's area, not its radius, is proportional to its size.

## dataLabels

The values written on the marks. `DataLabels` has two states, `Off` and `Ends`, and deliberately no
third: a number on every interior point is the clutter the vocabulary exists to prevent.

- **`Ends` names the placements that read on their own.** A bar is labelled at its cap, a stack at its
  total, and a line or an area's edge at its last point, which is the value a reader looks for and the
  one with clear air beside it.
- **A scatter gets none, by decision.** Its last row carries no meaning its first does not, so
  labelling by row order would present an accident of the feed as a reading of the chart. Extremes or
  a named subset would be a different rule.
- **No label moves a margin.** A label fits the room the picture already has or is suppressed. A value
  that cannot be written legibly is still on the axis and in the tooltip; a clipped or overlapping one
  is a wrong picture. There is no fallback inside the bar, where a number reads as part of its colour.
- **The rooms are D82's.** The room above a mark runs into the band above the plot, because the value
  axis rounds up to a neat maximum and the tallest mark always sits just under the plot's edge. The
  end labels share one side, and the grouped caps share one width decision: tested one at a time, the
  narrow numbers fitted and the wide ones did not, so the chart labelled its small values and hid its
  large ones.
- **Labels are written in label ink,** never in the series colour. A coloured number would compete with
  its mark, and would have to clear a contrast gate the palette is not chosen for.

## annotationMarks

`AnnotationMarks` is the reference lines, range bands and event markers, and their labels. An
annotation on the wire carries an address and a label. It never carries geometry and never carries
style, which is why it survives a restyle and a theme change where a placed overlay does not. Four
rules hold for the whole family:

1. An address has the form its axis has: a value, a category key, or a date.
2. An annotation has an ordinal identity within its case, `annotation|<case>|<n>`. A float has no
   canonical string form, and an ordinal is moved by no data change. Two markers may share a position.
3. An address takes part in the domain it addresses, as [`seriesData`](#seriesdata) and
   [`categoryAxis`](#categoryaxis) say.
4. The draw order is fixed: range bands behind everything, then the data, then lines and markers in
   front of it, then every annotation label. It is stated as data because no schema or validator could
   see a host that painted in another order.

The reasons for the placements:

- **A marker is a position and a band is an extent.** An event at "Q3" stands at the middle of that
  category's band. A band from "Q2" to "Q3" runs from the start of the first to the end of the last,
  since shading from centre to centre would leave half of each named quarter outside.
- **A band spans the other axis in full.** Its claim is about one axis, so stopping short of the
  plot's edge would assert something about the other.
- **An event's label sits at the top of the plot,** the one place on that column no series occupies by
  construction. A band's sits inside its top-left corner, the one point every band has whichever axis
  it spans.
- **A label that does not fit is suppressed and its annotation still draws.** Its width budget runs to
  the next line, or for a band to the band's own edge, so no name spills over the boundary of what it
  names. Markers close together are the normal case, and the successor order makes the outcome total
  and stable.
- **A label whose text is not known here is admitted unmeasured.** Measuring text that is not the text
  drawn would be silently wrong. It is the text contract's clauses 3 and 4.
- **Annotation labels are `Quiet`.** They name lines the picture has already drawn, so they should not
  compete with the values. The emphasis is also what tells one from an endpoint label in the drawing.

## legendAndTitles

`LegendAndTitles` is the legend at the position [`legendLayout`](#legendlayout) chose, and the title
and subtitle.

- **A column is aligned with the plot's top, not centred.** Centring would make every row's place
  depend on how many there are, so adding a series would move rows that were already there.
- **A band sits below the subtitle at the top,** and mirrors from the canvas's bottom edge below.
- **Names at the lines' ends (D91)** stand in one column beside the last points and are pooled where
  they would overlap. If they do not all fit whole, the ordinary legend has them.

## pieMarks

The wedges of a `Pie` or a `Donut`, deferred because no other kind needs them.

- **One series, no negative value.** Several series are refused by validation and never cut silently
  to the first. A pie with a negative value has no honest reading, so its geometry is refused.
- **Arcs are cubic curves,** in segments of at most 90 degrees, because the closed `CurveCommand`
  vocabulary has no arc. The last-digit differences between hosts' trigonometry are far below the
  two-decimal rounding, except exactly at a rounding boundary.
- **The separation between wedges is absent ink.** Half the padding comes off each end, so no surface
  colour is needed and the result holds in every theme. A wedge narrower than the padding is dropped:
  drawn, it would sweep the wrong way round.
- **A wedge's tooltip carries its value,** because the legend already states its share.

## The accessible summary

`accessibleSummaryOf` writes the drawing's description. The grammar is normative for every host.

**Why it exists.** A drawing's root has `role="img"`, so assistive technology presents it as one
graphic and does not read the names of the marks inside it. The per-mark `<title>`s serve a sighted
reader's pointer. The summary is what is announced.

**Its clauses, in order,** joined by `". "` and closed by a period. A clause with nothing to say is
absent.

1. The kind of chart.
2. The series: `3 series: Cost, Margin, Revenue`, or `2 of 3 series shown: …` when a reader has muted
   some.
3. The extent of the x axis: `6 categories: Jan to Jun`, or on a continuous axis
   `12 points: Jan 26 to Dec 26`, the ends of the axis's domain in its own tick text. A histogram
   counts its bins.
4. Any scale of a value axis other than the linear one from zero, before any value read on it.
5. The peak: `Peak Revenue at Mar, 120`, one for each value axis that has a value. It is the largest
   single value; ties go to the earliest category, then to the earliest series.
6. How many values are withheld.
7. The annotations, one clause a case: reference lines, events, bands, x reference lines. Each is
   `1 event: <address>` or `3 events: <address>, …`, an address followed by its label in brackets.
8. What each mark channel reads, what the layout members add, and that the axis is zoomed.

A list names four items and folds the rest into `, and 2 more`.

- **The title is not part of it.** A bound or translated title is resolved only when the drawing is
  rendered, so a summary that held it would say different things for different kinds of title. The
  renderer puts the title in front of the summary instead.
- **The peak is never a stacked total,** because the clause names one series at one category and a
  total belongs to neither. It takes the axis's rounding and unit. Its category is written verbatim,
  since "Mar 26" names a month where "2026-03-15" names the datum.
- **What is announced is what was drawn, and also what was suppressed.** The annotation clauses read
  the resolved annotations. One the lowering dropped is announced by nobody. One whose label did not
  fit is announced with its label, because the fit gate is a decision about ink and not about meaning.
- **It is bounded.** A name is cut at 32 characters and the summary at 320, never inside a surrogate
  pair, since the names come straight from the data.

## Assembly

In inline SVG the order of emission is the order of painting, so the list is part of the picture. A
host that emitted the same shapes in another order would produce a valid document showing another
chart. From back to front:

1. **Range bands,** behind the grid and the axes as well as the data. Chrome that a band covered would
   go missing exactly where the band drew attention.
2. **Gridlines, the zero line, axes, tick marks, tick labels and axis titles.**
3. **The data marks,** and the names at the lines' ends.
4. **Data labels,** over their own marks.
5. **Reference lines and event markers,** in front of the data. A threshold under the bars it measures
   could not be checked against them.
6. **The legend, the title and the subtitle.**
7. **Annotation labels,** last. They carry the author's words, and under the legend they would be lost
   on the busiest charts.

A pie draws its wedges, then the legend and the titles, and no axis chrome. On a chart zoomed to a
window (D92), whatever lies along the x axis is cut at the plot's edges.

## The heatmap

A heatmap is a grid of cells and not a series chart, so it has its own arm (`lowerHeatmap`). Its cell
and colour rules are normative and are stated in the source and in WIRE_FORMAT §3.6.35.

- **An absent cell shows the surface,** with an outline. A zero is a value and an absence is not.
- **The colour is a bin, not an interpolation.** Plain arithmetic in a fixed order picks one stop of
  the ramp, so every host writes the same literal colour.
- **Its frame follows the series charts.** The row labels take the left margin's rule, the column
  labels are cut to their columns, and the axis titles use the same fallbacks.
- **The legend is a ramp in a right-hand column,** with the highest bin on top, labelled with the
  scale's ends and, on a diverging scale, its midpoint. `None` drops it, and any other position is the
  column, because a ramp is one. A chart with a withheld cell keys it below the ramp.
- **`DataLabels = Ends` writes each present cell's value at its centre** where it fits.

## Orientation and facets

Both belong to the frame and not to a mark (D39, D86), and both are built from the stages above.

- **A horizontal bar chart is the vertical one transposed.** The marks stage runs unchanged over a plot
  whose category axis runs down the canvas, and each shape is then mirrored across the diagonal. The
  mirror swaps coordinates and computes none, so the bars, stack gaps, interval caps and placeholders
  follow the vertical rules exactly. Only the text is laid out afresh.
- **A facet grid is one lowering a panel, under shared scales,** so that panels can be compared. A
  panel with no row for a category draws the gap a missing value draws. One legend and one title serve
  the grid.

## Layout diagnostics

What a lowering gave up to fit its canvas is measured from the stage records it already holds, by a
closure that runs only when `tryLowerWithDiagnostics` asks (D88). No mark moves for a diagnostic.

## History

Which phase settled what. The decision records hold the full account from D38 onwards.

| Phase | What it settled | Stages |
|---|---|---|
| 533, 636, 637, 638 | the first arms: bar and line; scatter and its numeric x; stacks and areas; pie | all |
| 642 | stable mark identities | `seriesMarks`, `annotationMarks` |
| 790 | cost caps before the lowering, and arrays for linear access | `seriesData` |
| 875 | outside ticks, vertical gridlines, the zero line, stack and wedge gaps | `axisChrome`, `seriesMarks`, `pieMarks` |
| 876 | the canonical number formatter and display units | `valueAxis` |
| 878 | axis titles from field names, the subtitle, the unit's own slot | `frame`, `axisChrome` |
| 879 | text metrics, and margins derived from them | `frame`, `plotArea` |
| 880 | one legend with four placements; the band's fallback to the column followed on 2026-08-18 | `legendLayout`, `legendAndTitles` |
| 881 | data labels at the ends, fitted or suppressed | `dataLabels` |
| 882 | the declared temporal axis | `categoryAxis` |
| 883 | tooltips at full precision | `valueAxis` |
| 885 | every visual constant moved to `ChartStyle` | all |
| 903 | band ticks on the boundaries, and the angle ladder starting flat | `plotArea`, `axisChrome` |
| 921 | the accessible summary | the summary |
| 1143 | the text contract | all text |
| 1490, 1491, 1492, 1494 | reference lines, event markers, range bands, and their summary clauses | `annotationMarks`, the summary |
| 2068 | one function cut into the stages above | all |
| 2654 (D39) | intervals, sizes, paths, sort order, x reference lines | `seriesData`, `seriesMarks` |
| 2655, 2810 | the heatmap, and its withheld cells | the heatmap |
| 2777 (D87) | the compact layout, as a style | all |
| 2809 (D38) | missing values as gaps, withheld values as placeholders | `seriesData`, `seriesMarks` |
| 2843 (D86) | horizontal bars and facet grids | orientation and facets |
| 3059 | the rows read once for the drawing and all that is read beside it | `readRows` |
| 3124 (D88) | layout diagnostics | diagnostics |
| 3126 (D90) | series stated one by one, a second value axis, shares | `seriesData`, `valueAxis`, `legendLayout`, `seriesMarks` |
| 3127 (D91) | value scales, instants, curves, names at the lines' ends, donuts, histograms | most |
| 3128 (D92) | windows, muted series and the readout | `categoryAxis`, assembly |
| 3129 (D94) | handles a reader drags | `seriesData`, `annotationMarks` |
| 3130 (D95) | bars on a time axis stand inside the plot | `plotArea`, `seriesMarks` |
| 3194 (D82) | the rooms a data label is measured against | `dataLabels` |
