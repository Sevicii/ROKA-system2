# ROKA-Employee-Management.Tests — ELOMS automated tests (Playwright + NUnit)

One NUnit test per documented test case in test plan TP-001:

| Class | Tests | Feature |
|---|---|---|
| `Tests/LeaveRequestTests` | TC_01 – TC_08 | F-01 Leave Request (8) |
| `Tests/OvertimeRequestTests` | TC_09 – TC_16 | F-02 Overtime Request (8) |
| `Tests/UndertimeRequestTests` | TC_17 – TC_25 | F-03 Undertime Request (9) |

25 tests in total, matching the 25 documented test cases (Documents/ROKA_TESTQUA_Test_Plan_25_Test_Cases.docx).

Traits (Test Explorer > Group by Traits): feature (F-01…), feature name, requirement IDs (FR-01…), testing technique.

## Layout
- `Pages/` – page objects (all browser interaction: locators, filling forms, reading tables, `MyRequestsPage` drives the shared My Requests page: New Request / Edit / Delete pop-ups).
- `Tests/` – test logic and assertions only, step comments follow each test procedure.
- `Infrastructure/` – base class (browser/context per test, login as E-001, screenshot + trace on failure),
  test settings, and `TestDatabase` (creates the Section 4.4 test data and reads stored records for verification).

## Run in Visual Studio
1. MySQL running with the `roka_ems` database (Database/01_create_schema.sql, then 02_seed_data.sql).
   The tests do not need any seeded person: they add their own "ELOMS QA" department, manager E-000 and employee E-001,
   so re-run 01 + 02 afterwards if you want the clean demo database back.
   The tests create employee **E-001** (`e001.employee@roka.local` / `Password123!`, wage 800, Vacation Leave 10 days for last year, this year and the next two)
   and clear its earlier requests automatically at the start of every run.
2. Build the solution once, then install the Playwright browser one time (PowerShell, from the solution folder):
   `pwsh ROKA-Employee-Management.Tests/bin/Debug/net10.0/playwright.ps1 install chromium`
   (no PowerShell 7? `powershell -ExecutionPolicy Bypass -File ROKA-Employee-Management.Tests\bin\Debug\net10.0\playwright.ps1 install chromium`)
3. Start the web app **without debugging** (Ctrl+F5, `http` profile → http://localhost:5056).
4. Test Explorer → Run All.

Settings are in `test.runsettings` (base URL, headless). The database connection string is not stored in the repository: the tests use `ELOMS_DB` (environment variable or runsettings) if set, otherwise the web project's User Secrets value `ConnectionStrings:DefaultConnection` (set once with `dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost;Port=3306;Database=roka_ems;User=root;Password=..."` from the web project folder). Set `ELOMS_HEADLESS` to `false` to watch the browser.

Dates: the app refuses requests that start in the past, so the tests compute their dates from today (`Infrastructure/TestDates.cs`). Each test case keeps the shape of the test plan (one day, Thursday to Sunday, crossing midnight, 30 Dec to 2 Jan, 10 and 11 days), starting on the first Monday at least 7 days ahead. The "start in the past" cases (TC-06, TC-15, TC-23) use yesterday.
