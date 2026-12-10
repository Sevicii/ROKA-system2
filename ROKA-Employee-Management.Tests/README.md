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
   The tests create employee **E-001** (`e001.employee@roka.local` / `Password123!`, wage 800, Vacation Leave 10 days for 2026 and 2027)
   and clear its earlier requests automatically at the start of every run.
2. Build the solution once, then install the Playwright browser one time (PowerShell, from the solution folder):
   `pwsh ROKA-Employee-Management.Tests/bin/Debug/net10.0/playwright.ps1 install chromium`
   (no PowerShell 7? `powershell -ExecutionPolicy Bypass -File ROKA-Employee-Management.Tests\bin\Debug\net10.0\playwright.ps1 install chromium`)
3. Start the web app **without debugging** (Ctrl+F5, `http` profile → http://localhost:5056).
4. Test Explorer → Run All.

Settings are in `test.runsettings` (base URL, connection string, headless). Set `ELOMS_HEADLESS` to `false` to watch the browser.

Note: the app refuses requests that start in the past, and the test plan's dates start on 14 Dec 2026, so run the suite before then.
