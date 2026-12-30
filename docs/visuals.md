# Visuals — every chart, card and table in MIS

What is on screen, where the number came from, how it was calculated, and
which file drew it.

There are **three families** of visual in this application, and they share
almost nothing except Chart.js and the layout layer:

| Family | Who creates it | Stored where | Built by |
|---|---|---|---|
| **A. Self-service visuals** | any user, in the Dashboard Widget Builder | `DashboardWidgets` table | `DashboardWidgetService` |
| **B. Built-in page visuals** | nobody — hard-coded per page | not stored, recomputed each request | `WorkbookDataPageService`, `MisDashboardService`, `LiveKpiScoringService` |
| **C. Table-layer visuals** | nobody — applied to any table on the page | not stored | `report-analytics.js` (browser only) |

---

# A. Self-service visuals (Dashboard Widget Builder)

**URL:** `/DashboardWidget/Builder?pageKey=<page>`

## A.1 Files

| File | Role |
|---|---|
| `Pages/DashboardWidget/Builder.cshtml` | the designer UI: dataset picker, field wells, live preview, saved-visual list |
| `Pages/DashboardWidget/Builder.cshtml.cs` | `OnGetAsync`, `OnPostSaveAsync`, `OnPostDeleteAsync`, `OnPostMoveAsync`, `OnGetDataAsync` — validation and persistence |
| `Models/Dashboard/DashboardWidgetEntity.cs` | the saved row (one per visual) |
| `Models/Dashboard/DashboardWidgetViewModels.cs` | `VisualTypeSpec`, `WidgetValueField`, `WidgetFormula`, `VisualExplanation`, `DashboardWidgetDataViewModel` |
| `Services/Dashboards/DashboardWidgetService.cs` | **the calculation engine** — `BuildAsync`, `BuildChart`, `BuildCard`, `BuildTable`, `ApplyFilter`, `AggregateField` |
| `Services/DataCatalog/DataCatalogService.cs` | reads the dataset(s); applies calculated columns |
| `Pages/Api/ChartDataController.cs` | `DataJson` / `ListJson` / `SheetsJson` / `WorkbooksJson` — feeds the builder's preview |
| `Pages/Shared/_DashboardWidget.cshtml` | **the renderer** — turns the view model into a table, a card or a Chart.js canvas |
| `Pages/Shared/_SelfServiceAnalytics.cshtml` | the strip at the bottom of every dashboard that hosts the saved visuals |
| `Helpers/DashboardPageModel.cs` | `AddCustomWidgetsAsync` — loads and builds every visual for a page |
| `Helpers/CardStatusEvaluator.cs` | decides green / amber / red for a KPI card |

## A.2 The pipeline, in order

```
DashboardWidgetEntity (saved row)
        │
        ▼
DataCatalogService.ReadManyAsync(DatasetKeys)     ← stack the chosen datasets
        │                                            + apply calculated columns
        ▼
DashboardWidgetService.ApplyFilter(rows, widget)  ← FilterField / Operator / Value
        │
        ▼
   switch (WidgetType)
        ├── "table" → BuildTable   (no aggregation at all)
        ├── "card"  → BuildCard    (one number over every filtered row)
        └── else    → BuildChart   (GroupBy XField, then aggregate per group)
        │
        ▼
DashboardWidgetDataViewModel { Headers, Rows, Labels, Series, CardValue, ... }
        │
        ▼
_DashboardWidget.cshtml  →  HTML table / HTML card / Chart.js canvas
```

Nothing is cached. Every page load re-reads the dataset and recomputes the
figure, which is why a fresh Excel import shows up immediately.

## A.3 Reading the data

**One dataset** → read as-is.
**Several datasets** → `ReadManyAsync` stacks them:

- rows appended in the order the datasets were chosen;
- columns are the **union** of all their headers;
- a cell a dataset does not have is **blank**, not missing;
- an extra **`Dataset`** column names each row's source (renamed `Dataset 2`
  if a sheet already has that column);
- hard ceiling of **250,000 rows** across the whole stack.

There is no join key available between arbitrary worksheets, so a union is
the only honest combination. Put the `Dataset` column on the X axis or in
the legend to compare one sheet against another.

Calculated columns (Data Explorer → Formulas) are applied inside
`ReadAsync`, so they arrive as ordinary columns and every picker, filter and
aggregation sees them without knowing they are formulas.

## A.4 Filtering

`ApplyFilter` runs before anything is grouped or summed. A visual with no
`FilterField` **or** no `FilterValue` keeps every row.

| Operator | Rule |
|---|---|
| `contains` | case-insensitive substring |
| `equals` | case-insensitive exact |
| `>` `>=` `<` `<=` | both sides parsed as numbers; **a row where either side is not a number is excluded** |

Number parsing (`TryParseNumber`) strips commas, `%` and a currency prefix or
suffix (`RM`, `MYR`, `USD`, `$` and similar), then parses with invariant
culture. The browser-side parser follows the same rules.

## A.5 Aggregation

Every entry in the **Values** well carries its **own** aggregation, so one
chart can plot a sum beside an average.

| Key | What it does |
|---|---|
| `sum` | adds the parseable numbers (**default**) |
| `average` | mean of the parseable numbers |
| `count` | counts **non-blank cells** — not parseable numbers, so counting a text column works |
| `min` / `max` | smallest / largest parseable number |

Two rules that matter:

- Cells that do not parse as numbers are **skipped**, not treated as zero.
  An average over `10, "n/a", 20` is `15`, not `10`.
- A group with no parseable values returns **null**, not `0`
  (`Aggregate` returns `null` when the list is empty).

`AggregateField` is the single entry point — cards and charts both use it,
so a card and the chart beside it cannot disagree.

## A.6 Composed calculations (`WidgetFormula`)

Stored in `FormulaJson`. Empty = "just apply the aggregation", which is what
every visual saved before this feature has.

| Operator | Result |
|---|---|
| `none` | A |
| `divide` | A ÷ B |
| `percent_of` | A ÷ B × 100 |
| `subtract` | A − B |
| `add` | A + B |
| `multiply` | A × B |
| `times_const` | A × *n* |
| `div_const` | A ÷ *n* |
| `pct_const` | A ÷ *n* × 100 |

A and B each have their own aggregation and their own column, so
`SUM(Resolved) ÷ SUM(Total) × 100` is expressible in one visual.

`Apply` returns **null** when the result is undefined (division by zero, a
missing operand) rather than substituting zero — "no tickets" and "0%
resolved" are different statements. `Unit` is appended to the printed figure
and `Decimals` (0–4) controls the rounding.

## A.7 The seven visual types

Defined once in `VisualTypeSpec.All`. Both the browser and `OnPostSaveAsync`
read that same table, so the two cannot drift apart.

### Bar chart (`bar`)

- **Needs:** X axis + at least one value.
- **Calculation:** `rows.GroupBy(XField)` → one label per distinct value
  (blank becomes `(Blank)`) → for each value field, aggregate within each
  group.
- **Series:** one per value field, named `"Sum of Budget"` etc.
- **Missing group value → `0`.** Deliberately, because that is how every bar
  chart saved before the null rules existed was drawn; changing it would
  silently redraw existing dashboards.
- **Drawn by:** Chart.js `type: 'bar'`, `borderWidth: 2`, category X axis,
  legend at the bottom, max 12 X ticks with auto-skip.

### Line graph (`line`)

Identical to bar, except Chart.js `type: 'line'` with `tension: 0.3`.
The X labels are sorted when they are recognisable as an order (numbers, for
example); otherwise points follow the order the values first appear.

### Scatter graph (`scatter`)

- **Calculation:** the same grouping as bar/line.
- **Rendering is different:** `_DashboardWidget.cshtml` converts each point
  to `{x, y}` by parsing the **group label** as a number (commas and `%`
  stripped). A label that will not parse falls back to **the row's index**.
  So a text X column produces a chart that looks plotted and is not — hence
  the warning on the type.
- X axis is `type: 'linear'`.

### Pie chart (`pie`) / Doughnut chart (`doughnut`)

- **Needs:** something to slice by + exactly **one** measure.
- Extra value fields are **dropped at save time**, not ignored at render
  time, and the save message says how many were dropped. Storing columns the
  screen never shows would be a record of something that never happened.
- No legend split (`AllowLegend = false`).
- One slice per distinct X value, sized by the aggregated measure.

### Data table (`table`)

- **Never aggregates.** `UsesAggregation = false`; the two field wells just
  pick columns.
- Column order: `XField` first (if set), then the Values well, de-duplicated,
  and any column not present in the data is dropped.
- **Nothing selected → every column in the dataset.**
- `TopN` caps the rows (it is a straight `Take`, not a ranking).
- Rendered as a plain HTML table inside a `max-h-[380px]` scroller with a
  sticky header.

### KPI card (`card`)

- **Needs:** one value column. No X axis, no grouping.
- **Calculation:** one aggregation (or one composed formula) over **every**
  filtered row.
- With no value field at all, the card falls back to the **row count**.
- **Label** is the calculation, not the column — `"Average of Uptime"`, not
  `"Uptime"` — because "Sum of Tickets" and "Average of Tickets" are
  different figures.
- A **grey formula line** under the label appears only for composed
  calculations; on a plain sum it would just repeat the label.
- **Colour** comes from `CardStatusEvaluator.Infer(label, value)` — green
  Good / amber Watch / red otherwise — and the verdict is also printed as a
  **word**, so it survives greyscale printing and colour-blind readers.

## A.8 Legend split

Set `LegendField` on a bar, line or scatter chart and the visual changes
shape: **one** measure is split into **one series per distinct value** of the
legend column. This is the "revenue by month, split by region" case.

A group with no rows for a legend value gets **null**, not zero — that
region did not report that month, and a zero bar would claim it reported
nothing.

Pie, doughnut, table and card ignore the legend entirely.

## A.9 Top N

Only applies when `TopN > 0` and there are more labels than that.

- **Normal charts:** ranked by the **first series**, descending.
- **Legend charts:** ranked by the **sum across all series**, because "the
  first series" would be an arbitrary legend value.
- **Tables:** no ranking, just the first N rows.

## A.10 Width, placement and ordering

- `Width` 1–4 maps to Tailwind column spans (`md:col-span-2 xl:col-span-4`
  for 4, down to `xl:col-span-1` for 1).
- `PageKeysCsv` lets one visual appear on **several** dashboard pages.
- `DisplayOrder` sets the order; the ▲▼ buttons on the Builder swap it.
- `IsShared` false = only the owner and admins see it.
- A visual that throws is **swallowed** by `AddCustomWidgetsAsync` — one
  broken visual must not take the whole dashboard down with it.

## A.11 The explanation panel

`VisualExplanation.For(model, calculatedColumns)` builds the "where did this
number come from" text shown when a visual is expanded. It reports the
datasets, the relationship (grouping, legend, filter, Top N), the variables,
findings read off the drawn numbers, and provenance (shared/personal, owner,
pages, saved time). It also names any column that is **calculated rather
than imported**, because a reader who goes looking for it in the source
sheet will not find it.

---

# B. Built-in page visuals

These are not configurable. Each page gets its own figures from its own
classified sheets — that is what keeps the pages meaningfully different
instead of all rendering "here are some tables".

## B.1 Files

| File | Role |
|---|---|
| `Services/Dashboards/WorkbookDataPageService.cs` | classifies sheets per page; builds metric cards, charts, exception rows |
| `Services/Dashboards/MisDashboardService.cs` | Main dashboard figures + `GetKpiCatalogAsync` |
| `Services/Kpi/LiveKpiScoringService.cs` | computes the 12 KPIs from live imported data |
| `Services/Kpi/ScoringService.cs`, `WeightedKpiService.cs` | marks and weighting |
| `Helpers/DashboardPageModel.cs` | `WorkbookDashboardPageModel.LoadAsync(fy, pageKey, kpiIds)` |
| `Models/Dashboard/WorkbookDataPageViewModel.cs` | `Metrics`, `Charts`, `Datasets`, `RelatedKpis`, `Exceptions` |
| `Pages/Shared/_StatCard.cshtml` | one KPI / metric card |
| `Pages/Shared/_WorkbookCategoryChart.cshtml` | renders `Model.Charts` for pages that use the partial |
| `Pages/Shared/_WorkbookDataSections.cshtml` | the raw dataset tables |
| `Pages/Shared/_RelatedKpiScorecard.cshtml` | the KPI scorecard table |
| `Pages/Dashboard/*.cshtml` + `.cshtml.cs` | the six dashboard pages |

Every page model is ~26 lines because the work is in the base class:

```csharp
await LoadAsync(fy, "ItPerformance", 2);   // KPI 2 = Critical IT Service Availability
```

## B.2 Main dashboard (`/Dashboard/Main`)

### Eight KPI tiles (`.pb-TILE`)

| Tile | Calculation | Bands |
|---|---|---|
| Weighted score | Σ (mark × weightage) over scored KPIs, out of 5 | from `CardStatusEvaluator` |
| KPIs scored | count with a mark ÷ total KPIs | Reference when no KPIs |
| Weightage covered | Σ weightage of scored KPIs × 100 | — |
| Projects complete | completed ÷ total projects | — |
| Kaizen logged | count of `fact_mis_kaizen` rows in the FY | Green ≥ 1, Red 0 |
| Security threats | count of `fact_mis_security_threat` rows in the FY (lower is better) | Green 0, Amber ≥ 1 |
| Helpdesk resolved | (Resolved + Closed) ÷ all tickets × 100 — **all imported tickets, not just this FY** | Green ≥ 95, Amber 80–94, Red < 80, Grey none |
| Latest scorecard | newest `fact_mis_scorecard` row's indicator (latest date; ties broken by highest record number) | Green ≥ 90, Amber 75–89, Red < 75 |

Each tile carries `data-tile-*` attributes holding a plain-language account
of how it was gathered and a **worked calculation with the real numbers** —
read by `report-editor.js` for the Edit panel.

Every tile has an explicit `id` (`TILE-<slug>`), because `report-editor.js`
falls back to a tag+index path from `<body>` when there is no id, and that
path shifts whenever an earlier sibling appears or disappears — such as the
"Welcome back" banner that only shows just after login.

### Three charts

| Canvas | Type | Data | Notes |
|---|---|---|---|
| `pbProjects` | doughnut | `ProjectStatusBreakdown` (count per status) | `cutout: '70%'`, `borderWidth: 8` |
| `pbTrend` | line | `MonthlyTrend` (average % per month) | filled area, `tension: .35` |
| `pbThreats` | bar | `TopThreats` (threat points) | **horizontal** (`indexAxis: 'y'`), no legend |

Palette: `#4f46e5 #0891b2 #7c3aed #059669 #d97706 #db2777 #0f766e #be123c`,
cycled by index.

## B.3 The five workbook dashboards

**IT Performance, IT Project, Cybersecurity, Sustainable, Safety** all use
the same layout: a left rail of `_StatCard`s, then exception rows, then raw
tables, then charts, then the self-service strip.

### KPI stat cards

`Data.RelatedKpis` → `StatCardViewModel.FromKpi` → `_StatCard.cshtml`.
Values come from `LiveKpiScoringService`, which computes each KPI from the
imported sheets rather than reading a stored mark:

| KPI | Page | Source |
|---|---|---|
| 1 Cyber Risk Incident | Cybersecurity | `cyber_incident` |
| 2 Critical IT Service Availability | IT Performance | `fact_mis_monthly` |
| 3 Resilience & Recoverability | Sustainable | `dr_test` |
| 4 Helpdesk + Change Management | Sustainable | `fact_helpdesk_ticket`, `change_mgmt` |
| 5 Roadmap on-time delivery | IT Project | `MisStageGate` (admin-updated milestone, not an import) |
| 6 Non-Conformance Report | Sustainable | `governance` |
| 7 Safety accidents | Safety | `safety` (Type = Accident) |
| 8 Hiyari-Hatto | Safety | `safety` (Type = HiyariHatto) |
| 9 Digital adoption | Sustainable | `digitaladoption` |
| 10 Kaizen | Sustainable | `objective_breakdown` |
| 11 Training | Sustainable | `governance` |
| 12 OPEX | Sustainable | `opex` |

A card scored live carries a **LIVE** badge. The colour is never the only
signal — the verdict is printed as a word in the corner.

Colour rule (`CardStatusEvaluator`): **three colours only** — green, amber,
red. A figure with **no target behind it is painted red**, not a neutral
colour. The known trade-off: on an empty database every tile turns red at
once, which reads as "everything is failing" when what happened is "nothing
was imported" — the word on the card still says *No data*, so the
distinction survives in the text.

### Built-in charts, by page

Built by `WorkbookDataPageService.BuildCharts(pageKey, datasets, fy)`.
Each returns `null` when its sheet is missing or has too little data, and the
page simply renders one chart fewer.

| Page | Chart | Type | Source and calculation |
|---|---|---|---|
| IT Performance | **Monthly uptime vs target** | line | `fact_mis_monthly` — average achieved % against average target % per month. Underlies KPI 2 |
| IT Performance | KPI FY results by status *(or)* Average achievement by KPI category | doughnut / bar | `kpi_fy_result` grouped by status / mean monthly achievement % per category |
| IT Project | Digitalization milestones by status *(or)* Projects by status | doughnut | `roadmap_digitalization` by delivery status / IT project records by status |
| Cybersecurity | Cybersecurity roadmap milestones by domain *(or)* Top threat types | bar | `roadmap_cybersecurity` by domain / 10 most frequent threat types |
| Cybersecurity | **Cyber incident: high/critical actions closed on time** | line | `cyber_incident`, monthly average closed-on-time %. Underlies KPI 1 |
| Cybersecurity | **Security posture vs target** | bar | `objective_breakdown` — Vulnerability Patch, Endpoint Protection, Security Scorecard |
| Sustainable | OPEX budget vs actual spend by category *(or)* OPEX budget vs estimated savings | bar | `opex_budget_quarterly` budget vs actual RM / budget and estimated savings |
| Sustainable | **DR drill results (all-time)** | doughnut | `dr_test` by outcome. Underlies KPI 3 |
| Sustainable | **Change request success rate** | line | `change_mgmt` monthly success %. Underlies half of KPI 4 |
| Sustainable | **Governance: target vs actual** | bar | `governance` — audit findings and training hours. Underlies KPI 6 and 11 |
| Sustainable | **ChatGPT monthly participation** | bar | `digitaladoption` — % of licensed users sending ≥ 10 messages that month. Underlies KPI 9 |
| Sustainable | **Controllable MIS OPEX: budget vs actual** | bar | `opex` monthly controllable spend (RM). Underlies KPI 12 |
| Safety | **Safety accidents by month** | bar | `safety` (Type = Accident) — lost-time + recordable injuries. Underlies KPI 7 |
| Safety | **Hiyari-Hatto monthly submission compliance** | line | `safety` (Type = HiyariHatto) — submissions vs headcount per month. Underlies KPI 8 |
| Management Committee | Planned KPI weightage by criticality group *(or)* KPI weightage by criticality group | bar | `kpi_plan` / total weightage % per criticality group |

*(or)* means the first is preferred and the second is the fallback when the
preferred sheet has not been imported.

Each chart is a `<canvas data-kd-type data-kd-labels data-kd-series>` and the
page's own `@section Scripts` builds it. Palette
`#6d28d9 #0891b2 #4f46e5 #059669 #d97706 #db2777`.
**Bars with more than one series stand side by side**, because the series are
target and actual and must not be added up.

### "Records below target" (IT Performance only)

`BuildExceptions` pulls the rows that missed target this fiscal year and
shows them **above** the raw tables, so the page leads with what needs
attention instead of a wall of every row. Every other page leaves this empty.

### Raw dataset tables

`Data.Datasets` → one `.kd-panel` per classified sheet, with the row and
column count in the header and an **Open** link into Data Explorer.

Sheets are matched by their **original Excel tab name**, never by the stored
table key — the key always carries a workbook-specific prefix
(`Excel_MIS__Roadmap__kpi_definition`), so matching on
the key never succeeded and every page silently fell back to dumping every
sheet from every workbook.

## B.4 Management Committee

The thinnest page (28 lines): `_WorkbookCategoryChart` +
`_WorkbookDataSections` + `_SelfServiceAnalytics`. Its table repaints from
JSON rather than static rows, so its filter row and pagination are
hand-integrated rather than coming from the shared toolkit.

---

# C. Table-layer visuals (`report-analytics.js`)

Applied automatically to **any** table inside a `.dash-widget` with a
`data-widget-id`. Client-side and additive — remove the file and the pages
still work.

| Feature | How |
|---|---|
| **Slicers** | a column with 2–12 distinct values that genuinely repeat (< 60% of the row count) becomes a dropdown filter; max 4 per table |
| **Cross-filtering** | selecting in one visual filters the others |
| **Sortable columns** | click a `<th>`; numeric detection strips commas, `%` and a leading `RM` |
| **In-cell data bars** | each numeric column gets an `hsla` background scaled between the **visible** min and max, alpha `0.10 → 0.55`; recomputed whenever rows are filtered or a group is expanded |
| **Grouping** | "Group by" on any text column with 2–20 distinct values; collapsible group rows |
| **Totals footer** | opt-in per page via `data-rpt-totals`; recomputed on any visibility change |
| **CSV export** | exports only the currently visible rows |
| **Collapse** | tables start collapsed; the arrow button at the left of the toolbar expands or hides them |

A column counts as numeric when ≥ 70% of its first 12 non-empty sample
values parse as numbers (minimum 2).

---

# D. Shared layer

| File | Role |
|---|---|
| `wwwroot/js/layout-editor/element-controls.js` | move / resize / reorder every card, column-span sizing, empty-cell drop targets, auto-tidy; saved server-side to `/api/report-edits` |
| `wwwroot/js/layout-editor/report-editor.js` | text and styling edits, the "where did this number come from" panel |
| `wwwroot/js/layout-editor/dashboard-widgets.js` | edit-mode toggle, per-page widget show/hide |
| `wwwroot/js/site.js` | expand overlay (`data-expand-widget`), sidebar, soft navigation |
| `wwwroot/css/site.css` | compiled Tailwind — built from `wwwroot/css/tailwind/` via `npm run css:build` |

**Chart.js** is the only charting library. It is configured three separate
times with three different option sets:

| Where | Legend | Notes |
|---|---|---|
| `_DashboardWidget.cshtml` (self-service) | bottom | `tension: 0.3`, `borderWidth: 2`, max 12 X ticks, `resizeDelay: 100` |
| `Pages/Dashboard/*.cshtml` (built-in) | top, left-aligned, point style | `tension: 0.35` |
| `Pages/Dashboard/Main.cshtml` | bottom, point style | per-chart overrides (`cutout`, `indexAxis`) |

`element-controls.js` sets `maintainAspectRatio = false` and calls
`chart.resize()` after a panel is resized — Chart.js watches its own canvas
box, not an ancestor panel, so without that an enlarged panel left the chart
the same size with blank space under it.

---

# E. Chart Builder (`/Dashboard/ChartBuilder`)

A **separate, older** surface from the Dashboard Widget Builder. It saves
chart configurations (`SavedChartController`, `SavedChartEntity`) shared
across everyone who opens that page, and offers charts only — no cards, no
data tables. The Dashboard Widget Builder is the one to extend; this page is
kept because existing saved charts depend on it.

---

# F. Known rough edges

- **Bar/line charts zero their gaps, legend charts null them.** Two
  different answers to the same question inside one file, kept deliberately
  so existing dashboards do not silently redraw — but it does mean a missing
  month looks like a real zero on a plain chart and a gap on a split one.
- **Scatter silently falls back to the row index** when the X label will not
  parse as a number, producing a chart that looks plotted and is not.
- **Three Chart.js configurations** means a styling change has to be made in
  three places.
