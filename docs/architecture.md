# MIS KPI Architecture

## 1. Request flow

```text
Browser
  ↓
Page model  ──→  CheckAccess()   (role gate, see §5)
  ↓
Service
  ↓
AppDbContext / SQL Server
  ↓
View Model
  ↓
Razor View + Tailwind
```

## 2. Import flow

```text
Excel workbook (uploaded, storage folder or shared link)
          ↓
ExcelImportService
          ↓
 ┌────────┴─────────┐
 │                  │
Known sheet      Unknown sheet
 │                  │
 ↓                  ↓
Typed EF table   DynamicSheetImportService
                    ↓
                Excel_* / Dyn_* SQL table
                    ↓
                DynamicTables catalog
                    ↓
                DataCatalogService
```

No workbook ships with the repository. A blank template is available on the
Templates page.

Importing a sheet again replaces the rows it produced last time
(`ImportedRowTracker` records which typed rows came from which sheet), so an
edited workbook never leaves old figures beside new ones. A row identical to one
from another workbook is not added twice. Deleting a dataset also removes its
rows from the dashboards.

Columns are matched by name. Percentages may be plain numbers (97) or Excel
percent cells (0.97); `PercentScale` converts each column to fractions.

## 3. KPI scoring flow

```text
SQL Server (imported data only)
   ↓
LiveKpiScoringService      ← computes all 12 marks on every request
   ↓
MisDashboardService        ← merges with dim_kpi_master, tags Live / no-data
   ↓
WorkbookDataPageService    ← page sheet allocation, metrics, charts
   ↓
View Models → Razor Views
```

**No business data is seeded.** Every page reads only what has actually been
imported. The one thing created at startup is the first administrator, from
configuration.

### No stale-data fallbacks

Each of these once fell back to older data and no longer does:

- KPI marks never substitute a stored `fact_kpi_score_snapshot` value when
  live data is missing. No data means no mark, with a stated reason.
- Charts and metric cards never widen to "all rows" when the selected fiscal
  year is empty.
- The dashboard's project, kaizen and recent-kaizen figures are all scoped to
  the selected fiscal year.

Consequence: clearing all data shows zero everywhere, and importing a new
dataset makes every page reflect only that dataset.

## 4. The seven pages

| Page | KPIs scored | Primary source |
|---|---|---|
| Dashboard | All 12 (summary) | `dim_kpi_master` + live scoring |
| IT Performance | 2 | `fact_mis_monthly` |
| IT Project | 5 | `MisStageGate` (entered on the KPI Data page) |
| Cybersecurity | 1 | `cyber_incident` |
| Sustainable | 3, 4, 6, 9, 10, 11, 12 | `dr_test`, `change_mgmt`, `governance`, `digitaladoption`, `opex`, `fact_mis_kaizen` |
| Safety | 7, 8 | `safety` |
| Management Committee | — (shows the framework) | Scoring rubric and reference tables |

Sheet-to-page allocation lives in one place: `PageSheets` in
`Services/Dashboards/WorkbookDataPageService.cs`.

## 5. Roles and page access

Access policy is a single table — `PagePolicy` in
`Helpers/AccessPolicy.cs`. Edit that table to change who sees what;
nothing else needs touching.

| Role | Access |
|---|---|
| **Admin** | Everything |
| **PIC** | All dashboards, plus the data tooling: imports, KPI data, widget builder, logs and system health. Deleting data and database relations stay with Admin |
| **User** | Dashboards, DataFlow Studio, Data Explorer and lineage (read-only) |

Enforced in two layers: `CheckAccess()` at the top of every page action
(so a typed URL is redirected, not merely hidden), and role-gated sidebar
links (so nobody clicks into a bounce). Controllers absent from the table
default to **signed-in only**, so adding a page never silently exposes
administration — add it to the table if it needs restricting.

API endpoints under `Pages/Api/` stay authentication-only by design;
gating them per page role would break charts for legitimate users.

## 6. Client-side modules

| File | Responsibility |
|---|---|
| `wwwroot/js/layout-editor/dashboard-widgets.js` | Drag-to-reorder and resize, gated behind the **Edit** toggle. Edit mode itself is session-only. |
| `wwwroot/js/analytics/report-analytics.js` | Slicers, live filtering, column sort, in-cell data bars, CSV export. Applies automatically to any table in a `.dash-widget`. |
| `wwwroot/js/data-model/model-view.js` | ERD model view — draggable table cards, click-to-link and drag-to-link relationships, inferred cardinality and match-quality scoring. |
| `wwwroot/js/site.js (font picker section)` | Swaps the single `--font-ui` custom property. Sizes and weights stay fixed to the type scale. |

## 7. Typography

One type scale, defined once in `_Layout.cshtml` and applied through the
`--font-ui` variable:

| Element | Weight | Size |
|---|---|---|
| Page title | 700 | 30px |
| Section title | 600 | 22px |
| Card title | 600 | 15px |
| Body | 400 | 14px |
| Labels | 500 | 13px |
| KPI numbers | 700 | 28–40px |
| Table text | 400–500 | 13.5px |
| Navigation | 500 | 14px |
| Buttons | 600 | 13.5px |

Users may switch font family (Inter, Segoe UI, IBM Plex Sans, Roboto,
Source Sans 3, Arial, Tahoma, Times New Roman); Inter is the base.

## 8. Maintenance rules

- Keep business calculations in `Services`, not in Razor views.
- Keep database queries in services/controllers, not JavaScript.
- **Never seed or hardcode business data.** If a figure is not imported, the
  page shows nothing and says why.
- **Never fall back to another fiscal year** when the selected one is empty.
- Scope every new query by fiscal year unless there is a stated reason not to.
- Use a view model when a page needs more than one related data source.
- One entity class per model file; one main responsibility per service.
- Register new pages in `PagePolicy` if they need restricting.
- Never hard-code SQL Server connection strings in C#.
