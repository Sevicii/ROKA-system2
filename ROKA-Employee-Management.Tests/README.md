# ROKA-Employee-Management.Tests — ELOMS automated tests (Playwright + NUnit)

One NUnit test per documented test case in test plan TP-001:

| Class | Tests | Feature |
|---|---|---|
| `Tests/LeaveRequestTests` | TC_01 – TC_05 | F-01 Leave Request |
| `Tests/OvertimeRequestTests` | TC_06 – TC_10 | F-02 Overtime Request |
| `Tests/UndertimeRequestTests` | TC_11 – TC_15 | F-03 Undertime Request |

Traits (Test Explorer > Group by Traits): feature (F-01…), feature name, requirement IDs (FR-01…), testing technique.

## Layout
- `Pages/` – page objects (all browser interaction: locators, filling forms, reading tables).
- `Tests/` – test logic and assertions only, step comments follow each test procedure.
- `Infrastructure/` – base class (browser/context per test, login as E-001, screenshot + trace on failure),
  test settings, and `TestDatabase` (creates the Section 4.4 test data and reads stored records for verification).

## Run in Visual Studio
1. MySQL running with the `roka_ems` database (Database/01_create_schema.sql, 02_seed_login_accounts.sql).
   The tests create employee **E-001** (`e001.employee@roka.local` / `Password123!`, wage 800, Vacation Leave 10 days for this year and the next two)
   and clear its earlier requests automatically at the start of every run.
2. Build the solution once, then install the Playwright browser one time (PowerShell, from the solution folder):
   `pwsh ROKA-Employee-Management.Tests/bin/Debug/net10.0/playwright.ps1 install chromium`
   (no PowerShell 7? `powershell -ExecutionPolicy Bypass -File ROKA-Employee-Management.Tests\bin\Debug\net10.0\playwright.ps1 install chromium`)
3. Start the web app **without debugging** (Ctrl+F5, `http` profile → http://localhost:5056).
4. Test Explorer → Run All.

Settings are in `test.runsettings` (base URL, headless). The database connection string is not stored in the repository: the tests use `ELOMS_DB` (environment variable or runsettings) if set, otherwise the web project's User Secrets value `ConnectionStrings:DefaultConnection` (set once with `dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost;Port=3306;Database=roka_ems;User=root;Password=..."` from the web project folder). Set `ELOMS_HEADLESS` to `false` to watch the browser.

Dates: the app refuses requests that start in the past, so the tests compute their dates from today (`Infrastructure/TestDates.cs`). Each test case keeps the shape of the test plan (one day, Thursday to Sunday, crossing midnight, 30 Dec to 2 Jan), starting on the first Monday at least 7 days ahead.
