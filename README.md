# I-Report: MIS KPI Dashboard

A web application that turns Excel workbooks into live KPI dashboards for an IT / MIS department. Import a workbook (or sync one from SharePoint/OneDrive), and the app stores it in SQL Server, scores the KPIs, and draws the dashboards.

Built with **ASP.NET Core 8 (Razor Pages)**, **Entity Framework Core**, **SQL Server**, **Tailwind CSS** and **Chart.js**.

> A portfolio version. It contains no company data, credentials or branding, and all demo data is invented.

![Main dashboard with invented demo data](docs/screenshots/dashboard.png)

## Features

- **Dashboards**: a main summary plus IT Performance, IT Project, Cybersecurity, Sustainable, Safety and Management Committee pages
- **Live KPI scoring**: 12 KPIs marked 1 to 5 from imported data, with the calculation behind each figure shown on screen
- **Excel import**: preview sheets, choose columns, then load. Unknown sheets get their own SQL table automatically
- **SharePoint / OneDrive sync**: from a shared link, on demand or on a schedule
- **DataFlow Studio**: filter, merge, append and calculate, with a model view for table relationships
- **Dashboard widget builder**: self-service charts, tables and KPI cards
- **Calculated fields and cross-database relations**
- **Role-based access** (Admin, PIC, User), optional Active Directory sign-in, and activity logs

## Getting started

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) and SQL Server (LocalDB or Express is enough).

```powershell
# 1. Create your local settings (this file is ignored by Git)
copy appsettings.example.json appsettings.json

# 2. Set a password for the first administrator (kept outside the project folder)
dotnet user-secrets set "SeedAdmin:Password" "<choose-a-strong-password>"

# 3. Run. The database and tables are created on first start
dotnet run --launch-profile https
```

Open <https://localhost:7200> and sign in as `admin` with the password you chose.

The dashboards are empty until you import data. For a quick look, load `samples/MIS_KPI_Demo_Data.xlsx` from **Import Data**; every value in it is invented. For your own data, download the blank workbook from **Templates**.

KPI 5 has no sheet: enter its milestone on the **KPI Data** page.

## Configuration

| Setting | Purpose |
|---|---|
| `ConnectionStrings:DefaultConnection` | SQL Server database |
| `SeedAdmin:Username`, `SeedAdmin:Password` | First administrator, created only while no administrator exists |
| `ActiveDirectory:*` | Optional domain sign-in (Windows only) |
| `SharePoint:AutoSyncMinutes` | Sync interval; `0` turns it off |
| `SharePoint:TenantId`, `ClientId`, `ClientSecret` | Only needed for files that cannot be shared by link |
| `Roadmap:MilestoneName`, `Roadmap:MilestoneDue` | The milestone KPI 5 is scored on |
| `ImportFiles:StoragePath` | Optional folder to import workbooks from |

Keep passwords and secrets in user secrets or environment variables (for example `SeedAdmin__Password`), not in a committed file.

## Project structure

```
Data/         EF Core DbContext
Helpers/      Base page models, roles and access policy
Migrations/   EF Core migrations
Models/       Entities and view models
Pages/        Razor Pages, shared partials and JSON endpoints (Pages/Api)
Services/     Import, KPI scoring, dashboards, data catalog, security, logging
docs/         Architecture notes, SQL schema and screenshots
samples/      Demo workbook with invented data
wwwroot/      CSS, JavaScript, images and the import template
```

| Data preparation | Sustainability dashboard |
|---|---|
| ![DataFlow Studio](docs/screenshots/dataflow.png) | ![Sustainable dashboard](docs/screenshots/sustainable.png) |

More detail: [architecture](docs/architecture.md), [visuals](docs/visuals.md), [cross-database relations](docs/global-relations.md).

## Security

- Local passwords are stored as salted PBKDF2-SHA256 hashes
- No default accounts or passwords
- Role changes take effect on the next page load
- Saved database connection strings are encrypted with ASP.NET Core Data Protection

## Styles

The built CSS is committed. To change the styling:

```
cd .config
npm install
npm run css:watch
```

Edit `wwwroot/css/tailwind/`, not `wwwroot/css/site.css`.
