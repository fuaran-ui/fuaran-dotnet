# Fuaran UI profile: `publishing` [draft]

Present a self-contained data figure, statistical table or annotated summary over one or more named dataset handles using layout, headings, markdown, callouts, metrics, cited facts, charts and bound data grids.

## Envelope and wire rules

- Emit a single canonical Fuaran UI `Node` JSON object; every union branch object carries its `"$type"` discriminator and no undeclared properties are permitted.
- Admitted optional node-envelope traits: `accessibility`, `style`, `tooltip`, `visible`.

## Admitted node kinds

- **`Box`** — required: `children`, `layout`; optional: `breakBefore`, `heading`, `keepTogether`, `role`
- **`Callout`** — required: `body`; optional: `heading`, `icon`
- **`Chart`** — required: `kind`, `source`, `xField`, `yFields`; optional: `annotations`, `binEndField`, `centreLabel`, `columnField`, `curve`, `dataLabels`, `exportable`, `facetField`, `factField`, `funnelBase`, `groupField`, `inertia`, `innerRadius`, `interval`, `legendPosition`, `markers`, `moverThreshold`, `normalized`, `orientation`, `outlierField`, `pathField`, `rowField`, `scale`, `series`, `series2`, `sizeField`, `sortBy`, `stacked`, `stages`, `steps`, `subtitle`, `title`, `valueFormat`, `withheldField`, `xScale`, `xTitle`, `y2Format`, `y2Scale`, `y2Title`, `yScale`, `yTitle`
- **`DataGrid`** — required: `columns`, `source`; optional: `defaultSort`, `exportable`, `keepRowsTogether`, `repeatHeader`, `rowKeyField`
- **`Fact`** — required: `label`, `value`; optional: `help`, `icon`, `reference`
- **`Heading`** — required: `level`, `text`
- **`Markdown`** — required: `text`; optional: `citations`
- **`Metric`** — required: `label`, `value`; optional: `comparisons`, `format`, `icon`, `subtext`, `trend`, `trendFormat`, `trendPolarity`

## Admitted bindings and compute grammar

- **Binding forms:** `Expr`, `Query`, `Transform`
- **Data-source forms:** `ref`
- **Pipeline verbs:** `derive`, `distinct`, `except`, `filter`, `groupBy`, `intersect`, `join`, `limit`, `pivot`, `project`, `sort`, `union`, `unpivot`, `window`
- **Expression forms:** `apply`, `binary`, `case`, `cast`, `coalesce`, `col`, `convert`, `in`, `isNull`, `lit`, `not`, `param`, `quotient`, `rounded`

## Notes

Draft profile contents for presenting figures and tables from named dataset handles. Inline static bindings, inline table rows and interactive controls are excluded so every plotted or tabulated value derives from a resolved data handle or relational pipeline. The explicit pipelineVerbs list stands in for the relational compute profile until named compute profiles ship. Interactive applications, forms, maps and 3D scenes are outside this profile.
